using Game.Shared.Stats;
using Game.Shared.Vocabulary;

namespace Game.Server.World.Combat;

/// <summary>
/// Current HP and SP of one combat-capable entity, kept on <see cref="Entity.Vitals"/> next to its <see cref="StatSheet"/>. Starts full when
/// combat first sees the entity, never goes below 0, and is clamped to the new <c>max_hp</c> / <c>max_sp</c> whenever the sheet changes
/// (a lower maximum lowers the current value; a higher one leaves it). SP is tracked but nothing spends it yet. Changed by combat and by the
/// inventory's item effects (<c>heal</c>, <c>restore_sp</c>), on the instance's tick.
/// </summary>
public sealed class Vitals
{
    private bool _restoring;
    private int _wantedHp;
    private int _wantedPercent;
    private int _wantedSp;

    private static readonly int MaxHpStat = StatIndex.IndexOf(DerivedStats.MaxHp);
    private static readonly int MaxSpStat = StatIndex.IndexOf(DerivedStats.MaxSp);

    internal Vitals(StatSheet stats)
    {
        StatsVersion = stats.Version;
        MaxHp = Math.Max(0, stats.GetInt(MaxHpStat));
        MaxSp = Math.Max(0, stats.GetInt(MaxSpStat));
        Hp = MaxHp;
        Sp = MaxSp;
    }

    /// <summary>
    /// A loaded character's HP and SP (T-702): they stand until the sheet has its equipment and passives, which raise the maximums in steps as the character enters
    /// (<see cref="EndRestore"/>). With <paramref name="hpPercent"/> above 0 the HP is that share of the maximum instead, at least 1.
    /// </summary>
    internal static Vitals Restore(StatSheet stats, int hp, int sp, int hpPercent = 0)
    {
        var vitals = new Vitals(stats) { _restoring = true, _wantedHp = hp, _wantedSp = sp, _wantedPercent = hpPercent };
        vitals.Want();
        return vitals;
    }

    /// <summary>The first tick of a loaded character begins: its maximums are final, and so are its HP and SP.</summary>
    internal void EndRestore() => _restoring = false;

    private void Want()
    {
        Hp = Math.Clamp(_wantedPercent > 0 ? (int)Math.Max(1, (long)MaxHp * _wantedPercent / 100) : Math.Max(1, _wantedHp), 0, MaxHp);
        Sp = Math.Clamp(_wantedSp, 0, MaxSp);
    }

    /// <summary>Current HP, 0..<see cref="MaxHp"/>. 0 means dead (combat sets <see cref="Entity.Dead"/> in the same step).</summary>
    public int Hp { get; internal set; }

    /// <summary>HP as a percent of <see cref="MaxHp"/>, 0 to 100: the formula variables <c>hp_percent</c> / <c>t_hp_percent</c> (T-1001).</summary>
    public double HpPercent => MaxHp <= 0 ? 0 : Math.Clamp(Game.Shared.Combat.AttackContext.FullHpPercent * Hp / MaxHp, 0, Game.Shared.Combat.AttackContext.FullHpPercent);

    /// <summary>Current SP, 0..<see cref="MaxSp"/>.</summary>
    public int Sp { get; internal set; }

    /// <summary><c>max_hp</c> of the sheet as of the last sync.</summary>
    public int MaxHp { get; private set; }

    /// <summary><c>max_sp</c> of the sheet as of the last sync.</summary>
    public int MaxSp { get; private set; }

    /// <summary>The sheet's <see cref="StatSheet.Version"/> at the last sync.</summary>
    internal long StatsVersion { get; private set; }

    /// <summary>Re-reads the maxima when the sheet changed and clamps the current values to them. Allocates nothing.</summary>
    internal void Sync(StatSheet stats)
    {
        if (stats.Version == StatsVersion) return;
        StatsVersion = stats.Version;
        MaxHp = Math.Max(0, stats.GetInt(MaxHpStat));
        MaxSp = Math.Max(0, stats.GetInt(MaxSpStat));
        if (_restoring) Want();
        if (Hp > MaxHp) Hp = MaxHp;
        if (Sp > MaxSp) Sp = MaxSp;
    }
}

/// <summary>
/// What an <see cref="EntityKind.Item"/> entity holds: the item, how many, who has loot priority until when, and when it disappears. Times
/// are the instance's simulated milliseconds. Immutable; picking it up despawns the entity (the inventory clears <see cref="Entity.GroundItem"/> first).
/// </summary>
/// <param name="ItemId">The item (<c>item.*</c>); also the entity's <see cref="Entity.DefinitionId"/>.</param>
/// <param name="Quantity">How many, at least 1.</param>
/// <param name="Monster">The monster that dropped it (or the player, for an item a player put down).</param>
/// <param name="Owner">The player with loot priority (the top damager), or null when anyone may take it at once.</param>
/// <param name="DroppedAtMs">When it was dropped.</param>
/// <param name="OwnerUntilMs">Until when only <paramref name="Owner"/> may take it (<c>loot.priority_ms</c> after the drop).</param>
/// <param name="ExpiresAtMs">When it disappears (<c>loot.lifetime_ms</c> after the drop, or <c>inventory.dropped_lifetime_ms</c> for a player's).</param>
/// <param name="InstanceId">An equipment item a player dropped: its entry id, which it keeps when picked up again; 0 for a new item.</param>
/// <param name="Cards">An equipment item a player dropped: its socketed cards, which it keeps (null for none). Never sent to clients.</param>
/// <param name="Refine">An equipment item a player dropped: its refine level, which it keeps. Never sent to clients.</param>
/// <param name="Crafter">An equipment item a player dropped: its crafter's stamp (T-1022), which it keeps (null for none). Never sent to clients.</param>
public sealed record GroundItem(string ItemId, int Quantity, EntityId Monster, EntityId? Owner, long DroppedAtMs, long OwnerUntilMs, long ExpiresAtMs,
    long InstanceId = 0, IReadOnlyList<string>? Cards = null, int Refine = 0, Guid? Crafter = null)
{
    /// <summary>
    /// An item a saved character put down (T-702): the save of that character without the item, which must land before any save of whoever picks it up. Null for anything else.
    /// </summary>
    public Saving.SaveLink? Source { get; init; }

    /// <summary>True for a monster's drop (T-1023), false for an item a player put down: a player with a risk mode on takes a monster's drop into its pouch.</summary>
    public bool Loot { get; init; }

    /// <summary>
    /// True for pouch loot (T-1023): a drop of the extra roll a risk mode's <c>drop_rate</c> bonus gave. Only <c>Owner</c> may take it, for its whole lifetime
    /// (<c>OwnerUntilMs</c> is <c>ExpiresAtMs</c>), and it goes to the owner's pouch even when its mode is off by then.
    /// </summary>
    public bool Pouch { get; init; }
}

/// <summary>The loot rules as pure functions, so the pickup system (T-401) and the tests use the same answer.</summary>
public static class LootRules
{
    /// <summary>
    /// May <paramref name="picker"/> pick <paramref name="item"/> up at <paramref name="nowMs"/>? Not once it has expired; otherwise yes when it
    /// has no owner, when the picker is the owner, or when the priority time is over.
    /// </summary>
    public static bool MayPickUp(GroundItem item, EntityId picker, long nowMs)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (nowMs >= item.ExpiresAtMs) return false;
        return item.Owner is not { } owner || owner == picker || nowMs >= item.OwnerUntilMs;
    }
}
