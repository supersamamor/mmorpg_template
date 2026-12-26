using System.Collections.Generic;
using Game.Client.Core;
using Game.Client.Core.Net;
using Game.Client.Core.Ui;
using Game.Client.Core.Ui.Kit;
using Game.Client.Core.World;
using Game.Client.Scene.HudParts;
using Game.Shared.Vocabulary;
using Godot;

namespace Game.Client.Scene;

/// <summary>
/// T-1046: what the HUD's parts show, taken from the client's models once a frame. Each part is fed only when the version counter of what it shows moved, so a
/// frame with no news costs comparisons and allocates nothing.
/// </summary>
public sealed partial class Hud
{
    private int _statusVersion = -1;
    private int _statusSecond = -1;
    private int _statusCount;
    private int _marksWanted;
    private int _eventVersion = -1;
    private long _eventMinute = -1;
    private int _riskVersion = -1;
    private Game.Shared.Protocol.QueueBonusRecord? _eventBonus;
    private Game.Shared.Protocol.RiskModeRecord? _eventRisk;   // T-1023: the risk mode that is on
    private readonly List<string> _eventTexts = new();
    private int _partyVersion = -1;
    private int _menuCounts = -1;
    private long _shownTarget = -2;
    private int _shownTargetHp = -1, _targetPhase = -1, _targetStatus = -1;
    private int _guildTagsShown = -1;
    private Texture2D? _targetEmblem;
    private int _cardKey = -1;
    private string? _cardJob;
    private string? _mapShown;
    private int _mapChannel = -1;
    private int _hotbarStats = -1;
    private long _hotbarTarget = -2;
    private int _hotbarFrame;
    private readonly HotbarTextCache _slotText = new();
    private (int Sp, long Currency, bool Short)[] _costKeys = [];
    private string[] _costTexts = [];
    private readonly List<double> _ticks = new();
    private bool _footerDirty = true;

    /// <summary>Redraws what changed. Allocates only when something did.</summary>
    public void Refresh()
    {
        // The safe area can change without the window doing so (turning the phone over, left to right). A phone only: a desktop's is its monitor.
        if (_viewport.GetVisibleRect().Size != _lastCanvas || _window.Size != _lastWindow || ScreenProbe.OsSafeArea() != _lastSafe) ApplyLayout();
        if (_infoPlacePending) PlaceInfo();
        if (_session is null) return;
        var connection = _session.Connection;
        var ui = _session.Ui;
        var world = _session.World;

        var panelChanged = false;
        if (_connectionVersion != connection.Version)
        {
            _connectionVersion = connection.Version;
            panelChanged = true;
            var online = connection.Phase == ConnectionPhase.Online;
            if (online != _online)
            {
                _online = online;
                _layoutDirty = true;   // the parts show only while playing
            }
            RefreshBanner(connection);
            _channelShown = -1;   // T-1025: the line is the phase's word again; the channel's name goes back on it below
            _uiVersion = -1;
            if (!online)
            {
                SetMenu(false);
                _statusSheet.Close();
                _logoutConfirm.Close();
                _questPanel?.SetOpen(false);
                _bag?.SetOpen(false);
                _skillPanel?.SetOpen(false);
                _statsPanel?.SetOpen(false);
                _wardrobe?.SetOpen(false);
                _partyPanel?.SetOpen(false);
                _supportPanel?.SetOpen(false);
                _duoPanel?.SetOpen(false);
                _queuePanel?.SetOpen(false);
                _warPanel?.SetOpen(false);
                _riskPanel?.SetOpen(false);
                _channelPanel?.SetOpen(false);
                _stallPanel?.SetOpen(false);
                _guildPanel?.SetOpen(false);
                _guildStoragePanel?.SetOpen(false);
                _storagePanel?.SetOpen(false);
                _guildRanksPanel?.SetOpen(false);
            }
        }
        if (_uiVersion != ui.Version)
        {
            _uiVersion = ui.Version;
            panelChanged = true;
            if (_samples == HudSampleState.None) RefreshMessages(ui);
        }
        if ((_session.Accounts.AddressRefusal is not null) != _addressRefused)
        {
            _addressRefused = !_addressRefused;   // T-820: a world's address refused, or the refusal left
            panelChanged = true;
        }
        if (panelChanged) RefreshPanel();
        _accountPanel?.Refresh();
        if (_samples == HudSampleState.None)
        {
            RefreshTarget(ui, world);
            RefreshCard(world);
            RefreshStatusRow(world);
            RefreshParty(world);
            RefreshTracker();
            RefreshMenuCounts();
        }
        RefreshLevelFlash(ui);
        RefreshPortrait(world);
        TickDrag();
        TickRowDrag();
        _arc.Tick(Clocks.View());
        if (_hotbarModel is not null && _samples == HudSampleState.None && HotbarChanged(ui, world)) RefreshHotbar();
        _bag?.Refresh();
        _skillPanel?.Refresh();
        _statsPanel?.Refresh();
        _wardrobe?.Refresh(_host.GetProcessDeltaTime());
        _dialoguePanel?.Refresh();
        _shopPanel?.Refresh();
        _questPanel?.Refresh();
        if (_chatPanel is not null)
        {
            // The last chat lines wait while a message lies on the band they share with it.
            if (!SampleChatLines) _chatPanel.FlashShown = _layout.SharedLine && _message.Visible;
            _chatPanel.Refresh(connection.Phase);
            if (_chatButton is not null) _chatButton.Dot = _chatPanel.UnreadShown;
            _strip.BandShown = _chatPanel.RecentShown;
        }
        if (_session.Party.Tapped != 0 && _partyPanel is { Open: false } && _tappedShown != _session.Party.Tapped) _partyPanel.SetOpen(true);   // T-902: a player was tapped
        _tappedShown = _session.Party.Tapped;
        _partyPanel?.Refresh(connection.Phase);
        _supportPanel?.Refresh(connection.Phase);   // T-1097
        if (_duoPanel is not null)
        {
            _duoPanel.SetPromptTop(_partyPanel is { PromptShown: true } party ? party.PromptHeight : 0);   // T-1019: a duo ask's prompt goes under a party invite's
            _duoPanel.Refresh(connection.Phase);
        }
        if (_queuePanel is not null)
        {
            // T-1021: a found group's prompt goes under a party invite's and a duo ask's.
            _queuePanel.SetPromptTop((_partyPanel is { PromptShown: true } invited ? invited.PromptHeight : 0) + (_duoPanel is { PromptShown: true } asked ? asked.PromptHeight : 0));
            _queuePanel.Refresh(connection.Phase);
        }
        if (_warPanel is not null)
        {
            // T-1026: the score line goes under the prompts that ask for an answer (a party invite, a duo ask, a found group).
            _warPanel.SetStripTop((_partyPanel is { PromptShown: true } inviting ? inviting.PromptHeight : 0) + (_duoPanel is { PromptShown: true } asking ? asking.PromptHeight : 0));
            _warPanel.Refresh(connection.Phase);
        }
        _riskPanel?.Refresh(connection.Phase);
        _channelPanel?.Refresh(connection.Phase);
        // T-1025: on a map with channels the connection line names the channel while online ("Channel 2" in place of "Online"); one comparison a frame.
        var onChannel = connection.Phase == ConnectionPhase.Online ? _session.Channels.Current : 0;
        if (onChannel != _channelShown || _footerDirty)
        {
            _channelShown = onChannel;
            _footerDirty = false;
            _connectionText = onChannel > 0 ? UiText.ChannelName(onChannel) : UiText.Connection(connection.Phase);
            _menu.SetFooter(UiText.ConnectionLine(UiText.Connection(connection.Phase), _session.Accounts.World?.Name, onChannel));
        }
        if (_stallPanel is not null)
        {
            var stallWasOpen = _stallPanel.Open;
            _stallPanel.Refresh(connection.Phase);
            if (_stallPanel.Open && !stallWasOpen)   // T-1024: the stall window takes the place of the panels it would lie over
            {
                _bag?.SetOpen(false);
                _partyPanel?.SetOpen(false);
                _riskPanel?.SetOpen(false);
            }
        }
        _guildPanel?.Refresh(connection.Phase);
        _guildStoragePanel?.Refresh(connection.Phase);
        _storagePanel?.Refresh(connection.Phase);
        _guildRanksPanel?.Refresh(connection.Phase);
        var trading = _tradePanel?.Open ?? false;
        _tradePanel?.Refresh(connection.Phase);
        if (_tradePanel is { Open: true } && !trading)   // T-903: the trade window takes the place of the panels it would lie over when a trade opens
        {
            _partyPanel?.SetOpen(false);
            _duoPanel?.SetOpen(false);
            _queuePanel?.SetOpen(false);
            _warPanel?.SetOpen(false);
            _riskPanel?.SetOpen(false);
            _channelPanel?.SetOpen(false);
            _stallPanel?.SetOpen(false);
        }
        var indicator = _autopilot.Visible;
        RefreshAutopilot();
        if (_autopilot.Visible != indicator) PlaceBelow();
        RefreshMinimap(connection.Phase == ConnectionPhase.Online && !ui.Dead, world);
        if (_layoutDirty) Relayout();
    }

    /// <summary>
    /// The message line and the announcement (T-806, T-1046), in the server's words. Where they have their own places both show: the announcement under the target
    /// frame, the toast or refusal above the chat strip. Where the layout shares one line, an announcement has it while it shows.
    /// </summary>
    private void RefreshMessages(UiState ui)
    {
        var announcement = _online ? ui.Announcement : string.Empty;
        var changed = announcement != _announcementShown;
        _announcementShown = announcement;
        if (!_layout.AnnouncementBelow)
        {
            var kind = MessageRules.Pick(announcement, ui.Flash, ui.FlashKind, out var text);
            SetMessage(kind, text);
            _announcement.Visible = false;
        }
        else
        {
            SetMessage(ui.FlashKind, ui.Flash);
            if (changed || _announcement.Visible != announcement.Length > 0)
            {
                _announcement.Set(MessageKind.Announcement, announcement);
                _announcement.Visible = announcement.Length > 0;
                PlaceBelow();
            }
        }
    }

    /// <summary>The banner line: how a connection is being got back.</summary>
    private void RefreshBanner(ConnectionMachine connection)
    {
        SetText(_banner, connection.Phase switch
        {
            ConnectionPhase.Backoff or ConnectionPhase.Connecting or ConnectionPhase.AwaitingWelcome when connection.Notice != ConnectionNotice.None => UiText.Notice(connection.Notice),
            _ => string.Empty,
        });
        PlaceBelow();
    }

    /// <summary>
    /// The target frame (ARCHITECTURE §7.4, ADR-002 row 139): only the share of HP the server sends, never a number, redrawn when the target changes or its
    /// <c>HpVersion</c> moves. T-1046: a boss gets the wide frame with its phase stamps, its statuses and its cast; a phase that begins while watching fires the cue.
    /// </summary>
    private void RefreshTarget(UiState ui, WorldView world)
    {
        var entity = ui.Target is { } id ? world.Find(id) : null;
        var shownId = entity?.Id ?? -1;
        if (shownId != _shownTarget)
        {
            _shownTarget = shownId;
            _shownTargetHp = _targetPhase = _targetStatus = int.MinValue;
            _guildTagsShown = -1;
            var has = entity is not null && _bundle!.NameOf(entity.DisplayKey).Length > 0;
            var boss = has && _bundle!.IsBoss(entity!.DisplayKey);
            if (boss != _bossTarget) _layoutDirty = true;
            _hasTarget = has;
            _bossTarget = boss;
            _target.Shown = _online && has;
            if (!has)
            {
                _cue.Clear();
                _target.SetCue(string.Empty, 0);
                _target.SetCast(false, 0);
            }
        }
        if (entity is null || !_hasTarget || _session is null) return;
        if (_guildTagsShown != _session.Guild.TagsVersion)
        {
            _guildTagsShown = _session.Guild.TagsVersion;   // T-904: the target's guild emblem before its name
            var key = _session.Guild.TagOf(entity.Id);
            _targetEmblem = key is null ? null : _iconLoader?.Invoke(key);
            _shownTargetHp = int.MinValue;
        }
        if (entity.HpVersion != _shownTargetHp || entity.PhaseVersion != _targetPhase)
        {
            _shownTargetHp = entity.HpVersion;
            _targetPhase = entity.PhaseVersion;
            _target.Set(_bundle!.NameOf(entity.DisplayKey), entity.Hp, _bossTarget ? entity.Phase : 0, _targetEmblem);
        }
        if (!_bossTarget) return;
        if (entity.StatusVersion != _targetStatus)
        {
            _targetStatus = entity.StatusVersion;
            var row = _target.Statuses;
            row.Begin();
            for (var i = 0; i < entity.Statuses.Count; i++)
            {
                var status = entity.Statuses[i];
                var display = _bundle!.Status(status.Id);
                row.Add(new StatusEntry { Id = status.Id, Name = display?.Name ?? status.Id, IconKey = display?.IconKey, Debuff = status.Debuff, Stacks = status.Stacks, Timer = string.Empty });
            }
            row.End();
            _shownTargetHp = int.MinValue;   // the frame's last row is arranged again around the statuses
        }
        var now = Clocks.View();
        var casting = false;
        var fraction = 0.0;
        var casts = world.Casts;
        for (var i = 0; i < casts.Count; i++)
            if (casts[i].Caster == entity.Id)
            {
                casting = true;
                fraction = casts[i].Fraction(now);
                break;
            }
        _target.SetCast(casting, fraction);
        if (_cue.Update(entity.Id, entity.Phase, entity.PhaseBeganCount, now)) _cueWords = UiText.BossPhase(_cue.Phase).ToUpperInvariant();
        var alpha = (float)_cue.Alpha(now);
        if (alpha > 0 || _target.CueShown) _target.SetCue(alpha > 0 ? _cueWords : string.Empty, alpha);
    }

    private string _cueWords = string.Empty;

    /// <summary>The ID card: redrawn when the vitals or EXP changed, or the job did.</summary>
    private void RefreshCard(WorldView world)
    {
        var job = _session!.Skills.JobId;
        if (_statsVersion == world.StatsVersion && _cardKey == 0 && ReferenceEquals(job, _cardJob)) return;
        _statsVersion = world.StatsVersion;
        _cardKey = 0;
        _cardJob = job;
        var vitals = world.Vitals;
        var exp = world.Exp;
        var jobName = _bundle?.Job(job)?.Name ?? (world.Own is { } own ? _bundle?.NameOf(own.DisplayKey) ?? string.Empty : string.Empty);
        _card.Set(_session.OwnName, jobName, exp?.BaseLevel ?? 1, vitals?.Hp ?? 0, vitals?.MaxHp ?? 0, vitals?.Sp ?? 0, vitals?.MaxSp ?? 0,
            exp is { BaseNext: > 0 } ? Math.Min(1.0, exp.BaseExp / (double)exp.BaseNext) : exp is null ? 0 : 1, _bundle?.Job(job)?.Icon);
        _hotbarStats = -1;   // the slots' "not enough SP" hint follows the SP
    }

    /// <summary>
    /// The portrait (T-1046): a still of the player's own character. The view renders once when the character or what it wears changes; a frame in which
    /// nothing changed costs a few comparisons and no render.
    /// </summary>
    private void RefreshPortrait(WorldView world)
    {
        if (_portraitView is null) return;
        var own = _online ? world.Own : null;
        if (own?.Appearance is null)
        {
            if (_card.Picture is null) return;
            _portraitView.Show(null, null);
            _card.Picture = null;
            return;
        }
        _portraitView.Dress(own.Weapon, own.Worn, own.Outfit, own.LookVersion);
        _portraitView.Show(own.DisplayKey, own.Appearance);
        _portraitView.Update(_host.GetProcessDeltaTime());
        if (_card.Picture is null && _portraitView.Settled) _card.Picture = _portraitView.Frame.Texture;
    }

    /// <summary>True while the portrait's view renders every frame (for measuring: a still never does).</summary>
    public bool PortraitRendering => _portraitView is { Rendering: true };

    /// <summary>The ID card's words (for the scripted runs).</summary>
    public string CardText => _card.Words;

    /// <summary>The own character's status icons shown now, and their texts (for the scripted run).</summary>
    public IReadOnlyList<string> StatusTexts
    {
        get
        {
            var texts = new List<string>();
            for (var i = 0; i < _statuses.Count; i++)
            {
                var entry = _statuses.Entry(i);
                if (!entry.Mark) texts.Add(entry.Id + " " + (entry.Stacks > 1 ? UiText.StatusStacks(entry.Stacks) + " " : string.Empty) + entry.Timer + (_statuses.HasPicture(i) ? " (icon)" : " (letter)"));
            }
            return texts;
        }
    }

    /// <summary>
    /// The live events, the run's bonus and the risk mode that are on, as "letter left" each (for the scripted runs and the layout check): what the status row's
    /// marks say, and (T-1046) what the event chip and the risk chip stand for where the layout shows those instead.
    /// </summary>
    public IReadOnlyList<string> EventTexts => _eventTexts;

    /// <summary>The risk chip's words while it shows, else empty (for the scripted runs).</summary>
    public string RiskChipText => _riskChip.Shown ? _riskChip.Words : string.Empty;

    /// <summary>The party block's words while it shows, else empty (for the scripted runs).</summary>
    public string PartyBlockText => _party.Shown ? _party.Words : string.Empty;

    /// <summary>The daily track chip's words while it shows, else empty (for the scripted runs).</summary>
    public string DailyTrackText => _dtr.Shown ? _dtr.Words : string.Empty;

    /// <summary>The corner map band's words (for the scripted runs).</summary>
    public string MapBandText => _mapFrame.Shown ? _mapFrame.Words : string.Empty;

    /// <summary>What the message line shows now, or empty (for the scripted runs).</summary>
    public string MessageText => _message.Visible ? _messageShown : string.Empty;

    /// <summary>The kind of line the message line shows (for the scripted runs).</summary>
    public MessageKind MessageKindShown => _message.Kind;

    /// <summary>
    /// The status row (T-501, T-1015, T-1023, T-1046): the marks first (a risk mode with no room for its chip, the run's bonus, the live events where they have no
    /// chip), then the own statuses with their stacks and the time left, counted down on the view clock. Redrawn only when the statuses or the events change, or a
    /// second passes while some are shown: a quiet frame costs a few comparisons.
    /// </summary>
    private void RefreshStatusRow(WorldView world)
    {
        var own = world.Own;
        var statuses = own?.Statuses;
        var count = statuses?.Count ?? 0;
        var second = count > 0 ? (int)Math.Floor(Clocks.View()) : 0;
        var version = own?.StatusVersion ?? -2;
        var book = _session!.Events;
        var wallNow = book.Active.Count > 0 ? Clocks.Wall() : 0;
        var minute = (long)(wallNow / 60);
        var carried = _session.DungeonQueue.Bonus;   // T-1021: the bonus this character carries on its dungeon run
        var risked = _session.Risk.On;               // T-1023: the risk mode that is on
        if (version == _statusVersion && second == _statusSecond && _eventVersion == book.Version && _eventMinute == minute && ReferenceEquals(_eventBonus, carried) &&
            ReferenceEquals(_eventRisk, risked) && _riskVersion == _session.Risk.Version) return;
        _statusVersion = version;
        _statusSecond = second;
        _eventVersion = book.Version;
        _eventMinute = minute;
        _eventBonus = carried;
        _eventRisk = risked;
        _riskVersion = _session.Risk.Version;
        var events = book.Active.Count > 0;
        if (events != _eventsOn || (risked is not null) != _riskOn)
        {
            _eventsOn = events;
            _riskOn = risked is not null;
            _layoutDirty = true;
        }
        _eventTexts.Clear();
        _statuses.Begin();
        var marks = 0;
        if (risked is not null)
        {
            _eventTexts.Add(UiText.StatusLetter(risked.Name));
            if (_layout.RiskPlace == RiskPlace.Mark)
            {
                _statuses.Add(new StatusEntry { Id = risked.Name, Name = risked.Name, Timer = string.Empty, Mark = true });
                marks++;
            }
            _riskChip.Set(UiText.RiskChip(risked.Name), UiText.RiskChipPouch(risked.PouchName, _session.Risk.Pouch.Count, _session.Risk.PouchSlots));
        }
        if (carried is not null)
        {
            _eventTexts.Add(UiText.StatusLetter(carried.Name));
            _statuses.Add(new StatusEntry { Id = carried.Name, Name = carried.Name, Timer = string.Empty, Mark = true });
            marks++;
        }
        var chip = !_layout.EventChip.IsEmpty;
        var shown = Math.Min(book.Active.Count, Math.Max(0, Game.Client.Core.Events.EventBook.MaxShown - _eventTexts.Count));
        for (var i = 0; i < shown; i++)
        {
            var live = book.Active[i];
            var left = UiText.EventLeft(book.SecondsLeft(live, wallNow));
            _eventTexts.Add((UiText.StatusLetter(live.Name) + " " + left).TrimEnd());
            if (chip) continue;
            _statuses.Add(new StatusEntry { Id = live.Name, Name = live.Name, Timer = left, Mark = true });
            marks++;
        }
        if (events) _eventChip.Set(UiText.EventChip(book.Active[0].Name, book.Active.Count - 1), string.Empty);
        _marksWanted = marks;
        var now = Clocks.View();
        for (var i = 0; i < count; i++)
        {
            var status = statuses![i];
            var display = _bundle?.Status(status.Id);
            _statuses.Add(new StatusEntry
            {
                Id = status.Id, Name = display?.Name ?? status.Id, IconKey = display?.IconKey, Debuff = status.Debuff, Stacks = status.Stacks,
                Timer = StatusRules.TimerText(status.SecondsLeft(now)),
            });
        }
        _statuses.End();
        _statusCount = marks + count;
        _statuses.Shown = (_online || _samples != HudSampleState.None) && _statusCount > 0;
        if (_statusSheet.Open) FillStatusSheet();
    }

    /// <summary>The status sheet's list: the risk mode, the run's bonus and the live events, then every status with its kind, stacks and time left.</summary>
    private void FillStatusSheet()
    {
        _statusSheet.Begin();
        if (_samples != HudSampleState.None)
        {
            for (var i = 0; i < _statuses.Count; i++)
            {
                var entry = _statuses.Entry(i);
                _statusSheet.Add(entry.Name, entry.Mark ? entry.Timer : UiText.StatusLine(entry.Debuff, entry.Stacks, 6 + i * 40));
            }
            _statusSheet.End();
            return;
        }
        if (_session is null)
        {
            _statusSheet.End();
            return;
        }
        var book = _session.Events;
        var wallNow = Clocks.Wall();
        if (_session.Risk.On is { } risked) _statusSheet.Add(risked.Name, UiText.RiskOn);
        if (_session.DungeonQueue.Bonus is { } carried) _statusSheet.Add(carried.Name, carried.Text ?? string.Empty);
        for (var i = 0; i < book.Active.Count; i++) _statusSheet.Add(book.Active[i].Name, UiText.EventLeft(book.SecondsLeft(book.Active[i], wallNow)));
        var now = Clocks.View();
        if (_session.World.Own is { } own)
            for (var i = 0; i < own.Statuses.Count; i++)
            {
                var status = own.Statuses[i];
                _statusSheet.Add(_bundle?.Status(status.Id)?.Name ?? status.Id, UiText.StatusLine(status.Debuff, status.Stacks, status.SecondsLeft(now)));
            }
        _statusSheet.End();
    }

    /// <summary>The party block: the other members, redrawn when the party's version moved.</summary>
    private void RefreshParty(WorldView world)
    {
        var book = _session!.Party;
        if (_partyVersion == book.Version) return;
        _partyVersion = book.Version;
        var members = book.Members;
        var others = 0;
        if (book.InParty)
            for (var i = 0; i < members.Count; i++)
                if (!members[i].Mine) others++;
        if (others != _partyOthers)
        {
            _partyOthers = others;
            _layoutDirty = true;
        }
        _party.Begin(book.InParty ? members.Count : 0);
        var ownFallen = false;
        for (var i = 0; book.InParty && i < members.Count; i++)
        {
            var member = members[i];
            if (member.Mine)
            {
                ownFallen = member.Dead;
                continue;
            }
            var elsewhere = member.Known && member.Map is not null && member.Map != world.MapId;
            _party.Add(new PartyEntry
            {
                Name = member.Name, Leader = member.Leader, Hp = member.Hp / 100.0, Sp = member.Sp / 100.0, Fallen = member.Dead,
                Where = member.Away ? UiText.PartyAway : elsewhere ? _bundle?.NameOf(member.Map) ?? string.Empty : string.Empty,
            });
        }
        _party.End(ownFallen);
    }

    /// <summary>The tracker and the daily track: redrawn when the quest log or the tracks changed.</summary>
    private void RefreshTracker()
    {
        if (_bundle is null) return;
        var quests = _session!.Quests;
        var tracks = _session.Tracks;
        if (_questVersion == quests.Version && _trackVersion == tracks.Version) return;
        _questVersion = quests.Version;
        _trackVersion = tracks.Version;
        var words = quests.TrackerText(_bundle);
        var cut = words.IndexOf('\n');
        var counter = quests.Tracked is { } tracked && quests.Find(tracked) is { Objectives.Count: > 0 } entry ? UiText.Count(entry.Objectives[0].Have, entry.Objectives[0].Need) : string.Empty;
        var track = tracks.Tracks.Count > 0 ? tracks.Tracks[0] : null;
        if ((track is not null) != _trackKnown)
        {
            _trackKnown = track is not null;
            _layoutDirty = true;
        }
        _tracker.Set(cut < 0 ? words : words[..cut], cut < 0 ? string.Empty : words[(cut + 1)..], counter, track is null ? string.Empty : UiText.TrackTag(track.Name, track.Points));
        if (track is null) return;
        _ticks.Clear();
        var claimed = 0;
        foreach (var milestone in track.Milestones)
        {
            if (milestone.Claimed) claimed++;
            if (track.Max > 0) _ticks.Add(milestone.Points / (double)track.Max);
        }
        _dtr.Set(track.Name, UiText.TrackPoints(track.Points, track.Max, track.PointsName), UiText.TrackClaimedOf(claimed, track.Milestones.Count), KitMarks.Fraction(track.Points, track.Max), _ticks);
    }

    /// <summary>The counts that say something waits behind Menu: unspent skill points and stat points.</summary>
    private void RefreshMenuCounts()
    {
        var skills = _session!.Skills.Points;
        var stats = _session.Stats.Points;
        var key = skills * 100_003 + stats;
        if (key == _menuCounts) return;
        _menuCounts = key;
        _menuButton.Count = MenuTiles.Total(skills, stats);
        foreach (var tile in MenuTiles.All) _menu.SetCount(tile, MenuTiles.Count(tile, skills, stats));
    }

    /// <summary>A level gained pulses the ID card for a moment; nothing runs when it is not pulsing.</summary>
    private void RefreshLevelFlash(UiState ui)
    {
        if (ui.LevelUpSerial != _levelUpSerial)
        {
            _levelUpSerial = ui.LevelUpSerial;
            _levelFlashEnds = Clocks.View() + _config.LevelUpFlashSeconds;
        }
        if (_levelFlashEnds == 0) return;
        var left = _levelFlashEnds - Clocks.View();
        if (left <= 0)
        {
            _levelFlashEnds = 0;
            _card.Pulse = 0;
            return;
        }
        _card.Pulse = (float)(0.5 + 0.5 * Math.Sin(left * 14));
    }

    /// <summary>
    /// T-812: the corner map shows where the layout has room for it, the player wants it, the character lives and the map has a picture. The minimap view draws it
    /// and takes its tap; the HUD frames it and names the map and (T-1025) the channel on its band.
    /// </summary>
    private void RefreshMinimap(bool online, WorldView world)
    {
        if (_minimap is null) return;
        _minimap.Refresh(online);   // first: a new map's picture decides whether there is a corner map at all
        var wanted = online && _prefs.Minimap && _minimap.HasPicture;
        if (wanted != _mapWanted && _samples == HudSampleState.None)
        {
            _mapWanted = wanted;
            _layoutDirty = true;
        }
        if (_chatPanel is not null && _chatPanel.MapButton.Disabled == _minimap.HasPicture) _chatPanel.MapButton.Disabled = !_minimap.HasPicture;
        _menu.SetOff(MenuTile.Map, !_minimap.HasPicture);
        var channel = online && _session is not null ? _session.Channels.Current : 0;
        if (_samples != HudSampleState.None || (ReferenceEquals(_mapShown, world.MapId) && channel == _mapChannel)) return;
        _mapShown = world.MapId;
        _mapChannel = channel;
        _mapFrame.Set(world.MapId is { } map && _bundle is not null && _bundle.TryGetMap(map, out var data) ? data!.Name : string.Empty, channel > 0 ? UiText.ChannelShort(channel) : string.Empty);
    }

    /// <summary>
    /// True when the skill slots have something new to draw: the bar or a cooldown moved, a skill started or stopped waiting, the SP changed, the target
    /// changed; and, while there is a target, every few frames for the "too far" hint (positions move without a version).
    /// </summary>
    private bool HotbarChanged(UiState ui, WorldView world)
    {
        var target = ui.Target ?? -1;
        if (_hotbarVersion != _hotbarModel!.Version || _pendingShown != ui.PendingSkill || _hotbarStats != world.StatsVersion || _hotbarTarget != target) return true;
        return target >= 0 && ++_hotbarFrame % 8 == 0;
    }

    /// <summary>
    /// The skill slots: the icon, the cooldown, the cost at the learned level, and the hints: not enough SP (the own SP against the bundle's cost) and too far
    /// (the target against the bundle's range, by the positions the client has). Hints only: a press is still sent and the server decides.
    /// </summary>
    private void RefreshHotbar()
    {
        if (_samples != HudSampleState.None)
        {
            RefreshRemoveTarget();   // a sample's slots stay as the sample drew them; only the drag's marks follow
            return;
        }
        var ui = _session!.Ui;
        var world = _session.World;
        _hotbarVersion = _hotbarModel!.Version;
        _arc.SetPage(_hotbarModel.Page, _hotbarModel.PageCount);   // T-1082: nothing to do unless the page changed
        _pendingShown = ui.PendingSkill;
        _hotbarStats = world.StatsVersion;
        _hotbarTarget = ui.Target ?? -1;
        var sp = world.Vitals?.Sp ?? int.MaxValue;
        double? distance = null;
        if (ui.Target is { } id && world.Find(id) is { Dead: false } target && world.Own is { } own) distance = SkillSlotRules.Cells(own.X, own.Z, target.X, target.Z);
        var slots = _arc.Slots.Count;
        if (_costTexts.Length != slots)
        {
            _costTexts = new string[slots];
            _costKeys = new (int, long, bool)[slots];
            for (var i = 0; i < slots; i++) _costTexts[i] = string.Empty;
        }
        for (var i = 0; i < slots; i++)
        {
            var view = _hotbarModel.Slot(_hotbarModel.BarIndex(i));   // T-1082: slot i of the page shown
            if (view.IsEmpty)
            {
                if (_slotText.Changed(i, null, 0)) HotbarTextWrites++;
                _arc.Set(i, new SlotView { State = SlotState.Empty, Cost = string.Empty });
                continue;
            }
            var skillId = view.DisplayKey!;
            var skill = _bundle!.Skill(skillId);
            var level = Math.Max(1, _session.Skills.Level(skillId));
            var cost = skill?.SpCostAt(level) ?? 0;
            var currency = skill?.CurrencyCostAt(level) ?? 0;
            var left = view.Cooldown > 0 ? _session.Skills.CooldownLeft(skillId) : 0;
            var hostile = skill is { Ground: false, Friendly: false };
            var state = SkillSlotRules.StateOf(false, skillId == _pendingShown, left, sp, cost, skill?.Range ?? 0, hostile ? distance : null);
            var key = (cost, currency, state == SlotState.NoSp);
            if (_costKeys[i] != key || _costTexts[i].Length == 0 && (cost > 0 || currency > 0))
            {
                _costKeys[i] = key;
                _costTexts[i] = SkillSlotRules.CostText(cost, currency, key.Item3, UiText.CurrencyLetter(_bundle.CurrencyName));
            }
            var name = _bundle.NameOf(skillId);
            var seconds = HotbarText.WholeSeconds(left);
            // T-222 (ADR-002 row 220): the words change only with the skill or a whole second of cooldown; the sweep moves in steps.
            if (_slotText.Changed(i, name, seconds)) HotbarTextWrites++;
            _arc.Set(i, new SlotView { Name = name, IconKey = skill?.Icon, State = state, Cooldown = view.Cooldown, Seconds = seconds, Cost = _costTexts[i] });
        }
        RefreshRemoveTarget();   // T-816
    }

    /// <summary>How many times a skill slot's words changed (for measuring: once a second during a cooldown, not once a frame).</summary>
    public int HotbarTextWrites { get; private set; }
}
