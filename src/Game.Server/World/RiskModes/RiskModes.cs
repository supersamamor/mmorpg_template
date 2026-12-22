using Game.Content.Registry;
using Game.Server.Events;
using Game.Shared.Definitions;
using Game.Shared.LiveEvents;
using Game.Shared.Protocol;
using Game.Shared.RiskModes;
using Game.Shared.Vocabulary;
using Game.Shared.World;

namespace Game.Server.World.RiskModes;

/// <summary>A player asks to switch the risk mode <c>ModeId</c> on or off (T-1023). Owned by <see cref="RiskModeSystem"/>.</summary>
public sealed record ToggleRiskMode(EntityId Entity, string ModeId, bool On) : IIntent;

/// <summary><c>RiskChanged</c> (T-1023): <c>Player</c>'s risk mode or pouch changed. The owner is sent exactly <c>Message</c>.</summary>
public sealed record RiskChanged(EntityId Player, RiskMessage Message) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.RiskChanged;
}

/// <summary><c>RiskModeRefused</c> (T-1023): <c>Player</c>'s toggle was refused for a "Risk reasons" term; nothing changed.</summary>
public sealed record RiskModeRefused(EntityId Player, string ModeId, string Reason) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.RiskModeRefused;
}

/// <summary>One risk mode as the tick reads it (T-1023): the definition, its bonuses per "Bonus kinds" term, and its times in milliseconds. Immutable.</summary>
public sealed class RiskMode
{
    private readonly int[] _percent = new int[BonusKinds.All.Count];

    internal RiskMode(RiskModeDef def, int cap, int maxStacks)
    {
        Def = def;
        Cap = cap;
        MaxStacks = def.StatusId is null ? 0 : Math.Max(1, maxStacks);
        foreach (var bonus in def.Bonuses)
            if (BonusKinds.IndexOf(bonus.Kind) is >= 0 and var index) _percent[index] = bonus.Percent;
        Record = new RiskModeRecord(def.Id, def.Name, def.Description, def.RiskText, def.PouchName);
    }

    /// <summary>The definition.</summary>
    public RiskModeDef Def { get; }

    /// <summary>The mode's id.</summary>
    public string Id => Def.Id;

    /// <summary><c>events.max_bonus_percent</c>: the cap the mode's bonuses share with the live events and a run bonus.</summary>
    public int Cap { get; }

    /// <summary>The most stacks its status grows to (the status's own <c>max_stacks</c>); 0 without a status.</summary>
    public int MaxStacks { get; }

    /// <summary>Milliseconds of the mode being on for each stack.</summary>
    public long IntervalMs => Def.StatusIntervalSeconds * 1000L;

    /// <summary>Milliseconds between two switches.</summary>
    public long CooldownMs => Def.ToggleCooldownSeconds * 1000L;

    /// <summary>What a client is told of it.</summary>
    public RiskModeRecord Record { get; }

    /// <summary>The mode's percent points of <paramref name="kind"/>; 0 for a kind it does not give.</summary>
    public int Percent(string kind) => BonusKinds.IndexOf(kind) is >= 0 and var index ? _percent[index] : 0;
}

/// <summary>The risk modes as the tick reads them (T-1023). Immutable, so shared by every instance.</summary>
public sealed class RiskContent
{
    private static readonly RiskPouchRecord[] EmptyPouch = [];
    private readonly Dictionary<string, RiskMode> _byId = new(StringComparer.Ordinal);
    private readonly RiskModeRecord[] _records;

    /// <summary>
    /// Creates the content: the modes in id order, the stack limits from their statuses, and the cap <c>events.max_bonus_percent</c>. Throws for a definition
    /// <see cref="RiskRules.Problems"/> reports and for a status the content does not have.
    /// </summary>
    public RiskContent(IEnumerable<RiskModeDef> modes, IEnumerable<StatusDef> statuses, LiveEventBalanceDef balance)
    {
        ArgumentNullException.ThrowIfNull(modes);
        ArgumentNullException.ThrowIfNull(statuses);
        ArgumentNullException.ThrowIfNull(balance);
        var stacks = statuses.ToDictionary(s => s.Id, s => s.MaxStacks, StringComparer.Ordinal);
        var list = new List<RiskMode>();
        foreach (var def in modes.OrderBy(m => m.Id, StringComparer.Ordinal))
        {
            foreach (var problem in RiskRules.Problems(def))
                throw new ArgumentException($"{def.Id} {problem.Path}: {problem.Message}", nameof(modes));
            var max = 0;
            if (def.StatusId is { } status && !stacks.TryGetValue(status, out max))
                throw new ArgumentException($"{def.Id} status_id: no status '{status}'.", nameof(modes));
            var mode = new RiskMode(def, Math.Clamp(balance.MaxBonusPercent, 0, LiveEventRules.MaxPercent), max);
            list.Add(mode);
            _byId.Add(def.Id, mode);
            MostSlots = Math.Max(MostSlots, def.PouchSlots);
        }
        Modes = list;
        _records = list.Select(m => m.Record).ToArray();
    }

    /// <summary>The loaded database's modes.</summary>
    public static RiskContent From(ContentDatabase content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return new RiskContent(content.RiskModes.All, content.Statuses.All, content.Balance.Events);
    }

    /// <summary>No mode at all.</summary>
    public static RiskContent None { get; } = new([], [], new LiveEventBalanceDef());

    /// <summary>Every mode, in id order.</summary>
    public IReadOnlyList<RiskMode> Modes { get; }

    /// <summary>The largest pouch of any mode: the room of a pouch whose mode is off.</summary>
    public int MostSlots { get; }

    /// <summary>The mode <paramref name="id"/>, or null.</summary>
    public RiskMode? Find(string? id) => id is not null && _byId.TryGetValue(id, out var mode) ? mode : null;

    /// <summary>How many different items the pouch of <paramref name="state"/> holds now: its mode's, or with the mode off the largest of any mode.</summary>
    public int SlotsOf(RiskState? state) => Find(state?.ModeId)?.Def.PouchSlots ?? MostSlots;

    /// <summary>The owner's <c>risk</c> message for <paramref name="state"/> (null: never touched a mode) at <paramref name="nowMs"/> of the server's monotonic clock.</summary>
    public RiskMessage Message(RiskState? state, long nowMs, string? notice = null, string? reason = null)
    {
        var pouch = EmptyPouch;
        if (state is { Pouch.Count: > 0 })
        {
            pouch = new RiskPouchRecord[state.Pouch.Count];
            for (var i = 0; i < pouch.Length; i++) pouch[i] = new RiskPouchRecord(state.Pouch[i].ItemId, state.Pouch[i].Quantity);
        }
        return new RiskMessage(_records, state?.ModeId, state is null ? 0 : Math.Max(0, state.ReadyAtMs - nowMs), SlotsOf(state), pouch, notice, reason);
    }
}

/// <summary>
/// A player's risk mode and pouch (T-1023, ARCHITECTURE §6.17), on <see cref="Entity.Risk"/>: it travels with the entity across maps and is saved with the
/// character. Touched only on the tick thread of the instance the player stands on. The risk system writes the mode, the stacks and the times, and empties the pouch
/// when the player dies; the inventory, which alone moves items, adds pick-ups to the pouch and moves the pouch to the bag. Times are the server's monotonic clock.
/// </summary>
public sealed class RiskState
{
    /// <summary>The mode that is on (<c>risk_mode.*</c>), or null.</summary>
    public string? ModeId { get; set; }

    /// <summary>The status the stacks are of (<c>status.*</c>): the last mode's, kept while stacks are left after it went off. Null: none.</summary>
    public string? StatusId { get; set; }

    /// <summary>How many stacks of <see cref="StatusId"/> the character is owed. Kept here, not on the status, so a map change, a logout or a cleanse does not lose them.</summary>
    public int Stacks { get; set; }

    /// <summary>When the next stack is due while the mode is on.</summary>
    public long NextStackAtMs { get; set; }

    /// <summary>When the next switch is taken.</summary>
    public long ReadyAtMs { get; set; }

    /// <summary>The pouch: what was picked up at risk and not banked yet. Each item id once.</summary>
    public List<PouchStack> Pouch { get; } = new();

    /// <summary>The bag's revision and weight limit at the inventory's last try to bank a pouch that did not all fit: it tries again when either changed.</summary>
    internal long BankTriedRevision { get; set; } = -1;

    /// <summary>See <see cref="BankTriedRevision"/>.</summary>
    internal int BankTriedLimit { get; set; } = -1;

    /// <summary>Ticks until the risk system asks combat about the status again: a request is answered on the next tick.</summary>
    internal int AskWait { get; set; }

    /// <summary>The notice the risk system owes the owner for something that happened between its ticks (a death).</summary>
    internal string? Owed { get; set; }

    /// <summary>True when nothing is left to keep: no mode, no stacks, no pouch, no cooldown at <paramref name="nowMs"/>.</summary>
    public bool IsIdle(long nowMs) => ModeId is null && Stacks == 0 && StatusId is null && Pouch.Count == 0 && ReadyAtMs <= nowMs && Owed is null;
}

/// <summary>Where a risk mode's bonus joins the others (T-1023, ARCHITECTURE §6.13).</summary>
public static class RiskBonus
{
    /// <summary>
    /// The percent points of <paramref name="kind"/> for <paramref name="entity"/>: <paramref name="otherPercent"/> (the live events' and a run bonus, already
    /// within the cap) plus the bonus of the risk mode it has on, cut at the same cap. Without a mode on: <paramref name="otherPercent"/>.
    /// </summary>
    public static int Total(Entity? entity, RiskContent content, string kind, int otherPercent) =>
        entity?.Risk is { ModeId: { } id } && content.Find(id) is { } mode ? RiskRules.Total(otherPercent, mode.Percent(kind), mode.Cap) : otherPercent;
}

/// <summary>True for a cell inside one of the map's <c>safe</c> zones. A map has a handful of zones, so this walks them.</summary>
public static class SafeZones
{
    /// <summary>Whether <paramref name="cell"/> of <paramref name="grid"/> is in a safe zone.</summary>
    public static bool Contains(MapGrid grid, GridCell cell)
    {
        var zones = grid.Zones;
        for (var i = 0; i < zones.Count; i++)
            if (zones[i].Kind == ZoneKinds.Safe && zones[i].Area.Contains(cell.X, cell.Y)) return true;
        return false;
    }
}

/// <summary>What an instance answers about its players' risk modes outside a tick system (T-1023): the gateway's <c>risk</c> message with every fresh view.</summary>
public sealed class InstanceRisk
{
    internal Func<EntityId, RiskMessage?>? Source { get; set; }

    /// <summary>The player's <c>risk</c> message as it stands, or null when the content has no risk mode or the player is not here.</summary>
    public RiskMessage? MessageFor(EntityId player) => Source?.Invoke(player);
}

/// <summary>
/// Risk modes (T-1023, ARCHITECTURE §6.17): the toggle, the growing status and the loss on death. Owns <see cref="ToggleRiskMode"/>.
/// </summary>
/// <remarks>
/// <para><b>The toggle.</b> On: refused for an unknown mode (<c>unknown_mode</c>), while a mode is on (<c>already_on</c>), inside a safe zone
/// (<c>safe_zone</c>) and within <c>toggle_cooldown_seconds</c> of the last switch (<c>on_cooldown</c>). Off: refused when that mode is not on (<c>not_on</c>),
/// while the character is in combat (<c>in_combat</c>: it dealt or took damage within <c>regen.out_of_combat_delay_ms</c>) and within the cooldown. A dead
/// character's toggle never arrives (the router drops it). Switching off moves nothing: the pouch stays at risk until the inventory banks it in a safe zone.</para>
/// <para><b>The status.</b> While the mode is on the character is owed one more stack every <c>status_interval_seconds</c> of the server's clock, up to the
/// status's <c>max_stacks</c>. The count is kept on <see cref="RiskState"/> and combat is asked to hold the status at it (<see cref="Effects.StatusHoldRequested"/>)
/// whenever the status on the entity differs: after a map change (statuses end on one), a login, or a cleanse. The stacks go when the mode is off and the character
/// stands in a safe zone, and when it dies.</para>
/// <para><b>Death</b> (<see cref="EntityDied"/>, heard on the bus in the tick it happens): the pouch is destroyed, the mode goes off, the stacks go, and the
/// cooldown starts. Nothing is put on the ground.</para>
/// <para>It calls no other system (hard rule 7), draws no random number, and a tick with nobody in a mode costs one null check per player.</para>
/// </remarks>
public sealed class RiskModeSystem : ITickSystem, Reload.IContentReloadable
{
    private static readonly IReadOnlyCollection<Type> Owned = [typeof(ToggleRiskMode)];
    private const int AskEveryTicks = 2;   // a hold asked in tick N is done by combat in tick N + 1 and seen here in N + 1 or N + 2

    private readonly Game.Shared.Time.IClock _clock;
    private RiskContent _content;
    private MapInstance? _instance;

    /// <summary>Creates the system for one instance; <paramref name="clock"/> is the server's monotonic clock, which times the stacks and the cooldown across maps.</summary>
    public RiskModeSystem(RiskContent content, Game.Shared.Time.IClock clock)
    {
        _content = content ?? throw new ArgumentNullException(nameof(content));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    /// <inheritdoc />
    public string Name => "risk_modes";

    /// <inheritdoc />
    public IReadOnlyCollection<Type> IntentTypes => Owned;

    /// <summary>T-801: the reloaded modes. A mode that is gone goes off for whoever had it on (<c>ended</c>); its pouch stays.</summary>
    public void Reload(Reload.ServerContent next) => _content = next.Risk;

    /// <inheritdoc />
    public void Tick(TickContext context)
    {
        if (!ReferenceEquals(_instance, context.Instance))
        {
            _instance = context.Instance;
            _instance.RiskView.Source = MessageFor;
            _instance.Events.Subscribe<EntityDied>(OnDied);
        }
        var now = _clock.NowMilliseconds;
        var intents = context.Intents;
        for (var i = 0; i < intents.Count; i++)
            if (intents[i] is ToggleRiskMode toggle && _instance.TryGetEntity(toggle.Entity, out var entity) && entity.Kind == EntityKind.Player) Toggle(context, entity, toggle, now);

        var players = _instance.Players;
        for (var i = 0; i < players.Count; i++)
            if (players[i].Risk is { } risk) Keep(context, players[i], risk, now);
    }

    private RiskMessage? MessageFor(EntityId player) =>
        _content.Modes.Count > 0 && _instance is not null && _instance.TryGetEntity(player, out var entity) && entity.Kind == EntityKind.Player
            ? _content.Message(entity.Risk, _clock.NowMilliseconds)
            : null;

    private void Toggle(TickContext context, Entity player, ToggleRiskMode toggle, long now)
    {
        var risk = player.Risk;
        if (toggle.On)
        {
            var mode = _content.Find(toggle.ModeId);
            var reason = mode is null ? RiskReasons.UnknownMode
                : risk?.ModeId is not null ? RiskReasons.AlreadyOn
                : SafeZones.Contains(_instance!.Grid, player.Cell) ? RiskReasons.SafeZone
                : player.Team != Game.Shared.Vocabulary.WarTeams.None ? RiskReasons.NotHere   // T-1026: not inside a guild war's match
                : risk is not null && now < risk.ReadyAtMs ? RiskReasons.OnCooldown
                : null;
            if (reason is not null)
            {
                context.Publish(new RiskModeRefused(player.Id, toggle.ModeId, reason));
                return;
            }
            risk = player.Risk ??= new RiskState();
            risk.ModeId = mode!.Id;
            risk.ReadyAtMs = now + mode.CooldownMs;
            if (!string.Equals(risk.StatusId, mode.Def.StatusId, StringComparison.Ordinal))
            {
                // Stacks left of another mode's status do not become this one's.
                if (risk.StatusId is { } old) context.Publish(new Auras.AuraUncovered(player.Id, old));
                risk.StatusId = mode.Def.StatusId;
                risk.Stacks = 0;
            }
            risk.NextStackAtMs = now + mode.IntervalMs;
            context.Publish(new RiskChanged(player.Id, _content.Message(risk, now, RiskNotices.On)));
            return;
        }

        var off = risk?.ModeId is null || !string.Equals(risk.ModeId, toggle.ModeId, StringComparison.Ordinal) ? RiskReasons.NotOn
            : player.InCombatUntilMs > context.SimTimeMs ? RiskReasons.InCombat
            : now < risk.ReadyAtMs ? RiskReasons.OnCooldown
            : null;
        if (off is not null)
        {
            context.Publish(new RiskModeRefused(player.Id, toggle.ModeId, off));
            return;
        }
        risk!.ReadyAtMs = now + (_content.Find(risk.ModeId)?.CooldownMs ?? 0);
        risk.ModeId = null;
        context.Publish(new RiskChanged(player.Id, _content.Message(risk, now, RiskNotices.Off)));
    }

    private void Keep(TickContext context, Entity player, RiskState risk, long now)
    {
        if (risk.Owed is { } owed)
        {
            risk.Owed = null;
            context.Publish(new RiskChanged(player.Id, _content.Message(risk, now, owed)));
        }
        if (player.Dead) return;   // what a death takes was taken when it was heard

        var mode = _content.Find(risk.ModeId);
        if (risk.ModeId is not null && mode is null)
        {
            risk.ModeId = null;   // the content lost the mode
            context.Publish(new RiskChanged(player.Id, _content.Message(risk, now, RiskNotices.Ended)));
        }
        if (mode is { MaxStacks: > 0 })
        {
            while (risk.Stacks < mode.MaxStacks && now >= risk.NextStackAtMs)
            {
                risk.Stacks++;
                risk.NextStackAtMs += mode.IntervalMs;
            }
            if (risk.Stacks >= mode.MaxStacks) risk.NextStackAtMs = now + mode.IntervalMs;   // full: no time is banked toward a stack that cannot come
        }
        else if (risk.Stacks > 0 && SafeZones.Contains(_instance!.Grid, player.Cell))
        {
            risk.Stacks = 0;   // off and safe: rested
        }

        if (risk.StatusId is { } status)
        {
            var held = HeldStacks(player, status);
            if (held == risk.Stacks)
            {
                risk.AskWait = 0;
                if (risk.Stacks == 0 && mode is null) risk.StatusId = null;
            }
            else if (risk.AskWait > 0) risk.AskWait--;
            else
            {
                risk.AskWait = AskEveryTicks;
                if (risk.Stacks > 0) context.Publish(new Effects.StatusHoldRequested(player.Id, status, risk.Stacks));
                else context.Publish(new Auras.AuraUncovered(player.Id, status));
            }
        }
        if (risk.IsIdle(now)) player.Risk = null;
    }

    private void OnDied(EntityDied e)
    {
        if (e.Kind != EntityKind.Player || !_instance!.TryGetEntity(e.Entity, out var player) || player.Risk is not { } risk) return;
        if (risk.ModeId is null && risk.Pouch.Count == 0 && risk.Stacks == 0) return;
        var now = _clock.NowMilliseconds;
        if (_content.Find(risk.ModeId) is { } mode) risk.ReadyAtMs = now + mode.CooldownMs;
        risk.ModeId = null;
        risk.Stacks = 0;        // the status itself ended with the death, like every status
        risk.Pouch.Clear();     // destroyed: nothing lands on the ground for anyone
        risk.BankTriedRevision = -1;
        risk.Owed = RiskNotices.Lost;
    }

    private static int HeldStacks(Entity entity, string statusId) =>
        entity.Statuses is { IsEmpty: false } set && string.Equals(set.MapId, entity.MapId, StringComparison.Ordinal) && set.Find(statusId) is { Held: true } active ? active.Stacks : 0;
}
