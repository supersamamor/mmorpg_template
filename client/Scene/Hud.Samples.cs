using System.Collections.Generic;
using Game.Client.Core;
using Game.Client.Core.Net;
using Game.Client.Core.Ui;
using Game.Client.Core.Ui.Kit;
using Game.Client.Scene.HudParts;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Godot;

namespace Game.Client.Scene;

/// <summary>A sample state of the HUD (T-1046), for the layout check and for pictures.</summary>
public enum HudSampleState
{
    /// <summary>No sample: the HUD shows the game.</summary>
    None,

    /// <summary>Walking about: a target, three buffs, a quest and the daily track, a toast.</summary>
    Quiet,

    /// <summary>A boss fight in a party of five with a risk mode on: the boss frame with a phase stamp and the cue, buffs and debuffs, every slot state, a refusal.</summary>
    Busy,

    /// <summary><see cref="Busy"/> with the longest names and the largest numbers everything can be asked to show.</summary>
    Worst,

    /// <summary><see cref="Quiet"/> with the Menu sheet open.</summary>
    Menu,

    /// <summary><see cref="Busy"/> with the status sheet open.</summary>
    StatusSheet,
}

/// <summary>
/// T-1046: the HUD filled with sample states. Names come from the bundle's own records where it has them (jobs, skills, statuses, a boss, the map) and from
/// <see cref="UiText.HudSample"/>'s neutral words where it has none; nothing here is content. <see cref="ForceRefresh"/> ends a sample.
/// </summary>
public sealed partial class Hud
{
    private HudSampleState _samples;
    private string _sampleLongName = string.Empty;

    /// <summary>For the layout check (T-806): <see cref="ShowSamples"/> shows the longest announcement.</summary>
    public bool SampleAnnouncement { get; set; }

    /// <summary>For the layout check (T-901): <see cref="ShowSamples"/> shows the longest chat lines, with no message over them.</summary>
    public bool SampleChatLines { get; set; }

    /// <summary>The sample state shown now.</summary>
    public HudSampleState SampleState => _samples;

    /// <summary>
    /// Fills the HUD with the longest words it has to show, so a layout check sees the worst case: <see cref="HudSampleState.Worst"/>, the reconnect banner and
    /// the info panel. <see cref="ForceRefresh"/> takes them away.
    /// </summary>
    public void ShowSamples(string longName)
    {
        _sampleLongName = longName;
        ShowHudSample(HudSampleState.Worst, longName);
        SetText(_banner, UiText.Notice(ConnectionNotice.Reconnecting));
        // The banner shows only while the connection is being got back, the indicator only online: these samples are the offline state, and ShowAutopilotSample
        // shows the online one (no banner, the paused indicator).
        _autopilot.Visible = false;
        HoldAutopilotRefresh();
        PlaceBelow();
        ShowInfo(longName, UiText.EntityKind(EntityKinds.Item, true), new Vector2((float)_metrics.CanvasWidth, (float)_metrics.CanvasHeight));
    }

    /// <summary>For the layout check (T-811): clears the message and announcement samples (true) or puts the longest message back (false).</summary>
    public void ClearFlashSample(bool clear)
    {
        SetMessage(MessageKind.Refusal, clear ? string.Empty : UiText.HitYou(_sampleLongName, 123456, HitResults.Crit));
        if (clear) _announcement.Visible = false;
    }

    /// <summary>Shows a sample state at the current screen and scale. <paramref name="longName"/> is the longest name the layout check uses.</summary>
    public void ShowHudSample(HudSampleState state, string longName)
    {
        if (state == HudSampleState.None)
        {
            ForceRefresh();
            return;
        }
        _sampleLongName = longName;
        _samples = state;
        var busy = state is HudSampleState.Busy or HudSampleState.Worst or HudSampleState.StatusSheet;
        var worst = state == HudSampleState.Worst;
        // What decides the layout, then the layout, then the words.
        _partyOthers = busy ? 4 : 0;
        _riskOn = busy;
        _bossTarget = busy;
        _hasTarget = true;
        _trackKnown = true;
        _eventsOn = true;
        _mapWanted = _minimap is { HasPicture: true } && _prefs.Minimap;
        Relayout();

        var names = UiText.HudSample.Players;
        var longPlayer = new string('W', Game.Shared.Accounts.CharacterNameRules.LongestAllowed);
        var job = _bundle is null ? string.Empty : worst ? LongestJobName() : _bundle.Job(_session?.Skills.JobId)?.Name ?? LongestJobName();
        var emblem = _bundle?.Job(_session?.Skills.JobId)?.Icon;   // T-1061: the job emblem before the name
        if (worst) _card.Set(longPlayer, job, 99, 128_450, 128_450, 99_999, 99_999, 1, emblem);
        else if (busy) _card.Set(UiText.HudSample.Own, job, 24, 97, 301, 18, 96, 0.62, emblem);
        else _card.Set(UiText.HudSample.Own, job, 24, 214, 301, 74, 96, 0.62, emblem);

        // The status row: the marks the layout has no chip for, then buffs and (busy) debuffs with stacks.
        var statusIds = _bundle?.StatusIds ?? [];
        _eventTexts.Clear();
        _statuses.Begin();
        var marks = 0;
        var eventName = _session?.Events.Active.Count > 0 ? _session.Events.Active[0].Name : UiText.HudSample.Event;
        var mode = _session?.Risk.Shown;
        var modeName = mode?.Name ?? UiText.HudSample.Mode;
        if (busy)
        {
            _eventTexts.Add(UiText.StatusLetter(modeName));
            if (_layout.RiskPlace == RiskPlace.Mark)
            {
                _statuses.Add(new StatusEntry { Id = modeName, Name = modeName, Timer = string.Empty, Mark = true });
                marks++;
            }
            _riskChip.Set(UiText.RiskChip(modeName), UiText.RiskChipPouch(mode?.PouchName ?? UiText.HudSample.Pouch, worst ? 99 : 4, worst ? 99 : 20));
        }
        var eventCount = worst ? Game.Client.Core.Events.EventBook.MaxShown - _eventTexts.Count : 1;
        for (var i = 0; i < eventCount; i++)
        {
            var left = UiText.EventLeft(worst ? 30 * 86_400.0 : 5 * 3_600.0);
            _eventTexts.Add((UiText.StatusLetter(worst ? "W" : eventName) + " " + left).TrimEnd());
            if (!_layout.EventChip.IsEmpty) continue;
            _statuses.Add(new StatusEntry { Id = eventName, Name = worst ? "W" : eventName, Timer = left, Mark = true });
            marks++;
        }
        _eventChip.Set(UiText.EventChip(worst ? longName : eventName, worst ? 2 : 0), string.Empty);
        _marksWanted = marks;
        var statusCount = worst ? StatusRowPart.Max : busy ? 5 : 3;
        for (var i = 0; i < statusCount; i++)
        {
            var display = statusIds.Count > 0 ? _bundle!.Status(statusIds[i % statusIds.Count]) : null;
            var debuff = busy && i >= 3;
            _statuses.Add(new StatusEntry
            {
                Id = display?.Id ?? "status", Name = display?.Name ?? longName, IconKey = display?.IconKey, Debuff = debuff, Stacks = debuff ? worst ? 99 : 3 : 1,
                Timer = worst ? StatusRules.TimerText(59 * 60) : i == 0 ? StatusRules.TimerText(UiText.StatusNoTimerSeconds + 1) : StatusRules.TimerText(i == 1 ? 42 : i * 60 * 2),
            });
        }
        _statuses.End();
        _statusCount = marks + statusCount;

        // The party: four others, the first the leader, the third fallen; the worst case has the longest names and one away.
        _party.Begin(busy ? 5 : 0);
        for (var i = 0; busy && i < 4; i++)
            _party.Add(new PartyEntry
            {
                Name = worst ? longPlayer : names[i % names.Length], Leader = i == 0, Hp = i == 2 ? 0 : new[] { 0.78, 0.91, 0, 0.55 }[i], Sp = i == 2 ? 0 : new[] { 0.6, 0.34, 0, 0.82 }[i],
                Fallen = i == 2, Where = worst && i == 3 ? UiText.PartyAway : string.Empty,
            });
        _party.End(false);

        // The tracker and the daily track: the server's own where it has sent them.
        var track = _session?.Tracks.Tracks.Count > 0 ? _session.Tracks.Tracks[0] : null;
        var trackName = track?.Name ?? UiText.HudSample.Track;
        var points = track?.PointsName ?? UiText.HudSample.TrackPoints;
        if (worst)
        {
            _tracker.Set(longName + " of the Far Northern Reaches", UiText.QuestObjective(QuestObjectiveTypes.Kill, longName, 99999, 99999), UiText.Count(99999, 99999), UiText.TrackTag(trackName, 9999));
            _dtr.Set(longName, UiText.TrackPoints(9999, 9999, points), UiText.TrackClaimedOf(12, 12), 1, new[] { 0.25, 0.5, 0.75 });
        }
        else
        {
            _tracker.Set(UiText.HudSample.Quest, UiText.HudSample.Objective + " " + UiText.Count(12, 30), UiText.Count(12, 30), UiText.TrackTag(trackName, 55));
            _dtr.Set(trackName, UiText.TrackPoints(55, 100, points), UiText.TrackClaimedOf(2, 4), 0.55, new[] { 0.25, 0.5, 0.75 });
        }

        // The target: a boss of the bundle's own (busy), or a monster in view.
        var bossName = _bundle is { BossKeys.Count: > 0 } ? _bundle.NameOf(_bundle.BossKeys[0]) : UiText.HudSample.LongBoss;
        var monster = string.Empty;
        if (_session is not null && _bundle is not null)
            foreach (var entity in _session.World.Entities)
                if (entity.Kind == EntityKinds.Monster && !_bundle.IsBoss(entity.DisplayKey)) monster = _bundle.NameOf(entity.DisplayKey);
        if (monster.Length == 0) monster = bossName;
        _target.Set(worst ? UiText.HudSample.LongBoss : busy ? bossName : monster, worst ? 1 : busy ? 0.64 : 0.62, busy ? worst ? 9 : 2 : 0, null);
        var row = _target.Statuses;
        row.Begin();
        if (busy)
        {
            var display = statusIds.Count > 0 ? _bundle!.Status(statusIds[^1]) : null;
            row.Add(new StatusEntry { Id = display?.Id ?? "status", Name = display?.Name ?? longName, IconKey = display?.IconKey, Debuff = true, Stacks = 1, Timer = string.Empty });
        }
        row.End();
        _target.SetCast(busy, 0.45);
        _target.SetCue(busy ? UiText.BossPhase(worst ? 9 : 2).ToUpperInvariant() : string.Empty, busy ? 1 : 0);
        _target.Set(worst ? UiText.HudSample.LongBoss : busy ? bossName : monster, worst ? 1 : busy ? 0.64 : 0.62, busy ? worst ? 9 : 2 : 0, null);

        // The slots: skills of the bundle's own with their costs; busy, one in every state.
        var letter = UiText.CurrencyLetter(_bundle?.CurrencyName);
        var skills = new List<string>();
        foreach (var id in _bundle?.SkillIds ?? [])
            if (_bundle!.Skill(id) is { Passive: false }) skills.Add(id);
        var busyStates = new[] { SlotState.NoSp, SlotState.TooFar, SlotState.Cooldown, SlotState.Ready, SlotState.Waiting, SlotState.Empty };
        _arc.SetPage(_hotbarModel?.Page ?? 0, _hotbarModel?.PageCount ?? 1);   // T-1082: the page shown, with its own skills
        for (var i = 0; i < _arc.Slots.Count; i++)
        {
            var bar = _hotbarModel?.BarIndex(i) is >= 0 and var b ? b : i;
            var skill = skills.Count > 0 ? _bundle!.Skill(skills[bar % skills.Count]) : null;
            var slotState = busy ? busyStates[i % busyStates.Length] : SlotState.Ready;
            if (slotState == SlotState.Empty)
            {
                _arc.Set(i, new SlotView { State = SlotState.Empty, Cost = string.Empty });
                continue;
            }
            var sp = worst ? 999 : Math.Max(skill?.SpCostAt(1) ?? 0, 10 + i * 4);
            var currency = worst ? 999 : i % 3 == 1 ? 22 : skill?.CurrencyCostAt(1) ?? 0;
            _arc.Set(i, new SlotView
            {
                Name = worst ? longName : skill?.Name ?? longName, IconKey = skill?.Icon, State = slotState, Cooldown = slotState == SlotState.Cooldown ? 0.55 : 0,
                Seconds = slotState == SlotState.Cooldown ? worst ? 999 : 3 : 0, Cost = SkillSlotRules.CostText(sp, currency, slotState == SlotState.NoSp, letter),
            });
        }
        RefreshRemoveTarget();

        // The corner map's band, the counts, the lines.
        var mapName = _session?.World.MapId is { } map && _bundle is not null && _bundle.TryGetMap(map, out var data) ? data!.Name : UiText.HudSample.MapName;
        _mapFrame.Set(worst ? longName : mapName, worst ? UiText.ChannelShort(20) : UiText.ChannelShort(2));
        _menuButton.Count = worst ? 198 : 2;
        _menuCounts = -1;
        _menu.SetCount(MenuTile.Skills, worst ? 99 : 3);
        _menu.SetCount(MenuTile.Stats, worst ? 99 : 2);
        _menu.SetFooter(UiText.ConnectionLine(UiText.Connection(ConnectionPhase.Online), worst ? longName : _session?.Accounts.World?.Name ?? UiText.HudSample.World, worst ? 20 : 2));
        var announcement = worst && SampleAnnouncement ? UiText.LongestAnnouncement : string.Empty;
        var message = worst ? SampleAnnouncement || SampleChatLines ? string.Empty : UiText.HitYou(longName, 123456, HitResults.Crit) : busy ? UiText.HudSample.Refusal : UiText.HudSample.Toast;
        if (!_layout.AnnouncementBelow)
        {
            var kind = MessageRules.Pick(announcement, message, busy ? MessageKind.Refusal : MessageKind.Toast, out var text);
            SetMessage(kind, text);
            _announcement.Visible = false;
        }
        else
        {
            SetMessage(busy ? MessageKind.Refusal : MessageKind.Toast, message);
            _announcement.Set(MessageKind.Announcement, announcement);
            _announcement.Visible = announcement.Length > 0;
        }
        _banner.Visible = false;
        if (_chatPanel is not null)
        {
            _chatPanel.ShowStripSamples(worst ? SampleChatLines : !_message.Visible || !_layout.SharedLine, !worst);
            _chatPanel.FlashShown = _layout.SharedLine && _message.Visible;
            if (_chatButton is not null) _chatButton.Dot = true;
            _strip.BandShown = _chatPanel.RecentShown;
        }
        _menu.Visible = state == HudSampleState.Menu;
        if (state == HudSampleState.StatusSheet) OpenStatusSheet();
        else _statusSheet.Close();
        PlaceBelow();
        ApplyShown();
    }

    private string LongestJobName()
    {
        var longest = string.Empty;
        if (_bundle is null) return longest;
        foreach (var id in _bundle.JobIds)
            if (_bundle.Job(id)?.Name is { } name && name.Length > longest.Length) longest = name;
        return longest;
    }
}
