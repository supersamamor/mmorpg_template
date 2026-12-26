using Game.Client.Core.Bundle;
using Game.Client.Core.Quests;
using Game.Client.Core.Skills;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;

namespace Game.Client.Core.Autopilot;

/// <summary>
/// The quest autopilot as the client sees it (T-605, ARCHITECTURE §6.4.2, §7.4): which active quests the player ticked and in what order, and the server's last word on the
/// run (<c>autopilot</c>: mode, quest, what it does, why it paused or ended). The ticks are this player's own wish and go nowhere until Start; they are never saved. The run state
/// is only ever what the server said: nothing here decides whether a run goes on, pauses or ends (CLAUDE.md rule 1). <see cref="Version"/> moves on every change, so the
/// HUD and the log redraw only then.
/// <para>T-811: the same run may be <b>auto-battle</b> (the HUD's Auto toggle): the server's status then names no quest (<see cref="Battle"/>). The fight choice
/// (<see cref="BattleFilter"/>) is the player's wish for the next start, like the ticks; the server checks it.</para>
/// <para>T-1097: or <b>support mode</b> (the party panel's Follow): the server follows a party member and heals and buffs the party. A running support run only ever says a
/// support activity (<see cref="Support"/>). Its options (<see cref="SupportLeader"/>, the skills switched off, <see cref="SupportHealBelow"/>, <see cref="SupportAssist"/>) are the
/// player's wish, sent with Start and again whenever one changes while it runs; the server checks every one and decides everything the run does.</para>
/// </summary>
public sealed class AutopilotModel
{
    private readonly List<string> _ticked = new();
    private readonly HashSet<string> _supportOff = new(StringComparer.Ordinal);

    /// <summary>
    /// T-1097: the heal shares the support sheet offers, in the order a tap goes through them; null is "the server's default" (<c>support.heal_below_percent</c>). Choices of the
    /// screen, not balance: the server refuses one outside its bounds (<c>heal_below_out_of_range</c>).
    /// </summary>
    public static readonly IReadOnlyList<int?> HealBelowChoices = [null, 30, 50, 70, 90];

    /// <summary>Moves on every change to the ticks or the run.</summary>
    public int Version { get; private set; }

    /// <summary>An "Autopilot modes" term; <c>off</c> until the server says otherwise (a fresh login gets no message: it is off).</summary>
    public string Mode { get; private set; } = AutopilotModes.Off;

    /// <summary>The quest it plays now, or null.</summary>
    public string? Quest { get; private set; }

    /// <summary>An "Autopilot activities" term while running, else null.</summary>
    public string? Doing { get; private set; }

    /// <summary>An "Autopilot pauses" term while paused, an "Autopilot stops" term from the last <c>off</c>, else null.</summary>
    public string? Reason { get; private set; }

    /// <summary>True while a run is running or paused.</summary>
    public bool On => Mode != AutopilotModes.Off;

    /// <summary>True while it plays.</summary>
    public bool Running => Mode == AutopilotModes.Running;

    /// <summary>True while it waits for the player.</summary>
    public bool Paused => Mode == AutopilotModes.Paused;

    /// <summary>
    /// True when the run that is on (or the last one that ended) is auto-battle (T-811): the server's running or paused status named no quest. Kept after the run ends, so its
    /// end is told as auto-battle's.
    /// </summary>
    public bool Battle { get; private set; }

    /// <summary>What the next auto-battle start asks to fight: an "Auto-battle filters" term (T-811). <c>nearby</c> until the player picks another.</summary>
    public string BattleFilter { get; private set; } = AutoBattleFilters.Nearby;

    /// <summary>True when the last start this client sent was auto-battle's, so a refusal is told as auto-battle's (T-811).</summary>
    public bool StartedBattle { get; private set; }

    /// <summary>T-1097: true when the run that is on (or the last one that ended) is support mode: the server's running status named a support activity. Kept after it ends.</summary>
    public bool Support { get; private set; }

    /// <summary>T-1097: true when the last start this client sent was support mode's, so a refusal is told as support mode's.</summary>
    public bool StartedSupport { get; private set; }

    /// <summary>T-1097: the party member the last support start asked to follow (0: none yet).</summary>
    public long SupportLeader { get; private set; }

    /// <summary>T-1097: the heal share the player chose (one of <see cref="HealBelowChoices"/>); null: the server's default.</summary>
    public int? SupportHealBelow { get; private set; }

    /// <summary>T-1097: whether the follower fights the leader's target while nobody needs a heal. Off until the player switches it on.</summary>
    public bool SupportAssist { get; private set; }

    /// <summary>T-1097: true when the skill-bar skill <paramref name="skill"/> is switched on for support mode (every one is, until the player switches it off).</summary>
    public bool SupportUses(string skill) => !_supportOff.Contains(skill);

    /// <summary>T-1097: switches a skill-bar skill on or off for support mode.</summary>
    public void ToggleSupportSkill(string skill)
    {
        if (!_supportOff.Remove(skill)) _supportOff.Add(skill);
        Version++;
    }

    /// <summary>T-1097: the next heal share of <see cref="HealBelowChoices"/>, round again after the last.</summary>
    public void CycleHealBelow()
    {
        var at = 0;
        for (var i = 0; i < HealBelowChoices.Count; i++)
            if (HealBelowChoices[i] == SupportHealBelow) at = i;
        SupportHealBelow = HealBelowChoices[(at + 1) % HealBelowChoices.Count];
        Version++;
    }

    /// <summary>T-1097: switches assist on or off.</summary>
    public void ToggleAssist()
    {
        SupportAssist = !SupportAssist;
        Version++;
    }

    /// <summary>T-1097: true while a support run is on (running) for <paramref name="leader"/>, as the server said.</summary>
    public bool Following(long leader) => On && Support && SupportLeader == leader;

    /// <summary>
    /// T-1097: the support start: <c>start_autopilot</c> with no quests, the leader, the skill bar's skills in slot order less the ones switched off, the heal share (left out for the
    /// server's default) and assist. Sent again with the same leader while it runs, it changes the options.
    /// </summary>
    public StartAutopilotMessage BuildSupportStart(long leader, SkillBook skills, int slotCount)
    {
        StartedSupport = true;
        StartedBattle = false;
        SupportLeader = leader;
        Version++;
        var bar = Bar(skills, slotCount);
        bar.RemoveAll(s => _supportOff.Contains(s.Skill));
        return new StartAutopilotMessage([], bar, null, leader, SupportHealBelow, SupportAssist);
    }

    /// <summary>The next fight choice, in the vocabulary's order, round again after the last (T-811).</summary>
    public void CycleBattleFilter()
    {
        var all = AutoBattleFilters.All.Ordered;
        var at = 0;
        for (var i = 0; i < all.Count; i++)
            if (all[i] == BattleFilter) at = i;
        BattleFilter = all[(at + 1) % all.Count];
        Version++;
    }

    /// <summary>The ticked quests in run order.</summary>
    public IReadOnlyList<string> Ticked => _ticked;

    /// <summary>The place of a ticked quest in the run, 1 for the first; 0 when it is not ticked.</summary>
    public int OrderOf(string quest) => _ticked.IndexOf(quest) + 1;

    /// <summary>True when the quest is ticked.</summary>
    public bool IsTicked(string quest) => _ticked.Contains(quest);

    /// <summary>
    /// Ticks or unticks an active quest; a newly ticked one goes to the end of the run. A quest the character does not have cannot be ticked (it would only be refused).
    /// Returns true when the ticks changed.
    /// </summary>
    public bool Toggle(string quest, QuestBook book)
    {
        var at = _ticked.IndexOf(quest);
        if (at >= 0) _ticked.RemoveAt(at);
        else if (book.Find(quest) is not null) _ticked.Add(quest);
        else return false;
        Version++;
        return true;
    }

    /// <summary>Moves a ticked quest one place earlier in the run. Returns true when it moved.</summary>
    public bool MoveEarlier(string quest) => Move(quest, -1);

    /// <summary>Moves a ticked quest one place later in the run. Returns true when it moved.</summary>
    public bool MoveLater(string quest) => Move(quest, 1);

    private bool Move(string quest, int step)
    {
        var at = _ticked.IndexOf(quest);
        var to = at + step;
        if (at < 0 || to < 0 || to >= _ticked.Count) return false;
        (_ticked[at], _ticked[to]) = (_ticked[to], _ticked[at]);
        Version++;
        return true;
    }

    /// <summary>Drops the ticks of quests that are no longer active (completed or abandoned). Returns true when any went.</summary>
    public bool Prune(QuestBook book)
    {
        var before = _ticked.Count;
        _ticked.RemoveAll(id => book.Find(id) is null);
        if (_ticked.Count == before) return false;
        Version++;
        return true;
    }

    /// <summary>
    /// Takes the server's <c>autopilot</c> message. Returns true when a run that was on is now off, so the caller can say why on the flash line.
    /// </summary>
    public bool Apply(AutopilotMessage message)
    {
        var ended = On && message.Mode == AutopilotModes.Off;
        if (message.Mode != AutopilotModes.Off)
        {
            Support = message.Mode == AutopilotModes.Running && AutopilotActivities.IsSupport(message.Doing);   // T-1097: a support run only ever says a support activity
            Battle = message.Quest is null && !Support;
        }
        Mode = message.Mode;
        Quest = message.Mode == AutopilotModes.Off ? null : message.Quest;
        Doing = message.Mode == AutopilotModes.Running ? message.Doing : null;
        Reason = message.Reason;
        Version++;
        return ended;
    }

    /// <summary>
    /// The level, job or item a pause waits for, taken from the first unmet objective of the matching type in the quest it plays (the server's pause carries only the reason);
    /// null when there is none to name.
    /// </summary>
    public string? PauseDetail(DisplayBundle bundle, QuestBook book)
    {
        if (!Paused || Quest is not { } id || book.Find(id) is not { } entry) return null;
        var type = Reason switch
        {
            AutopilotPauses.NeedsLevel => QuestObjectiveTypes.Level,
            AutopilotPauses.NeedsJob => QuestObjectiveTypes.Job,
            AutopilotPauses.NeedsEquip => QuestObjectiveTypes.Equip,
            AutopilotPauses.NeedsItemUse => QuestObjectiveTypes.UseItem,
            _ => null,
        };
        if (type is null) return null;
        foreach (var objective in entry.Objectives)
        {
            if (objective.Type != type || objective.Met) continue;
            return type == QuestObjectiveTypes.Level ? objective.Need.ToString(System.Globalization.CultureInfo.InvariantCulture) : objective.Target is { } target ? bundle.NameOf(target) : null;
        }
        return null;
    }

    /// <summary>Forgets the ticks and the run (a new login, or back on the login screen).</summary>
    public void Reset()
    {
        _ticked.Clear();
        Battle = false;
        StartedBattle = false;
        BattleFilter = AutoBattleFilters.Nearby;
        Support = false;
        StartedSupport = false;
        SupportLeader = 0;
        SupportHealBelow = null;
        SupportAssist = false;
        _supportOff.Clear();
        Mode = AutopilotModes.Off;
        Quest = null;
        Doing = null;
        Reason = null;
        Version++;
    }

    /// <summary>
    /// The <c>start_autopilot</c> to send: the ticked quests in run order and the skill bar's skills in slot order (empty slots left out, level 0 = the learned level).
    /// Null with nothing ticked. A passive or unlearned skill never reaches the bar, so none is sent (the server would refuse the whole start).
    /// </summary>
    public StartAutopilotMessage? BuildStart(SkillBook skills, int slotCount)
    {
        if (_ticked.Count == 0) return null;
        StartedBattle = false;
        StartedSupport = false;
        return new StartAutopilotMessage(_ticked.ToArray(), Bar(skills, slotCount));
    }

    /// <summary>
    /// The auto-battle start (T-811): <c>start_autopilot</c> with no quests, the skill bar as for a quest run, and the fight choice. The server fights around where the character
    /// stands when it arrives.
    /// </summary>
    public StartAutopilotMessage BuildBattleStart(SkillBook skills, int slotCount)
    {
        StartedBattle = true;
        StartedSupport = false;
        return new StartAutopilotMessage([], Bar(skills, slotCount), BattleFilter);
    }

    private static List<SkillLevelRecord> Bar(SkillBook skills, int slotCount)
    {
        var bar = new List<SkillLevelRecord>();
        for (var i = 0; i < slotCount; i++)
            if (skills.SkillAt(i) is { } skill) bar.Add(new SkillLevelRecord(skill, 0));
        return bar;
    }
}
