using Game.Server.World.Dialogue;
using Game.Shared.Items;
using Game.Shared.Progression;
using Game.Shared.World;

namespace Game.Server.World.Saving;

/// <summary>One active quest as it is saved.</summary>
public sealed record SavedQuest(string QuestId, int Step, IReadOnlyList<int> Counters, long Token);

/// <summary>
/// One daily track's standing as it is saved (T-1016): the game day it is for, that day's points, completed entries and claimed milestones, the vouchers and the
/// game week of their last grant, the missed day and a claim being paid (null when there is none).
/// </summary>
public sealed record SavedTrack(string TrackId, long Day, long Week, int Points, IReadOnlyList<string> Done, IReadOnlyList<int> Claimed, int Vouchers,
    SavedMissedDay? Missed = null, SavedTrackClaim? Pending = null);

/// <summary>A track's missed day as it is saved: the game day, the points it ended with and the milestones claimed on it.</summary>
public sealed record SavedMissedDay(long Day, int Points, IReadOnlyList<int> Claimed);

/// <summary>A track's claim being paid as it is saved: its turn-in number, whether it is a voucher, and the milestone's points.</summary>
public sealed record SavedTrackClaim(long Token, bool Voucher, int Points);

/// <summary>One item of a risk mode's pouch as it is saved (T-1023).</summary>
public sealed record SavedPouchItem(string Item, int Quantity);

/// <summary>
/// A character's risk mode as it is saved (T-1023): the mode that is on (null: off), the status its stacks are of and how many, the milliseconds left until the
/// next stack (the mode's time only runs in the world) and until the next switch is taken (as of <see cref="CharacterState.TakenAt"/>), and the pouch.
/// </summary>
public sealed record SavedRisk(string? Mode, string? Status, int Stacks, long StackInMs, long CooldownMs, IReadOnlyList<SavedPouchItem> Pouch);

/// <summary>
/// A character's vending stall as it is saved (T-1024): the proceeds held for it, and why the stall closed if its owner has not been told yet (a "Stall ends" term;
/// <c>restart</c> in every copy taken while it was open, so a stop or a crash tells the owner at its next login). The listings are not saved: a listed item never
/// leaves the bag, and no stall is open after a restart.
/// </summary>
public sealed record SavedStall(long Proceeds, string? Ended);

/// <summary>An item the current content has no place for (ARCHITECTURE §3 "Loading"): kept with the character, not in its bag, until content has it again.</summary>
public sealed record SetAsideItem(InventoryEntry Entry, string Reason);

/// <summary>
/// Anything else the current content has no place for: a <see cref="SetAsideKinds"/> term, the content id, what is needed to put it back (or to look it up: levels, a step), and why.
/// </summary>
public sealed record SetAside(string Kind, string Id, IReadOnlyList<long> Data, string Reason);

/// <summary>What <see cref="SetAside.Kind"/> may be.</summary>
public static class SetAsideKinds
{
    /// <summary>An active quest: step, turn-in number, counters. Comes back with the quest.</summary>
    public const string ActiveQuest = "active_quest";

    /// <summary>A completed quest. Comes back with the quest.</summary>
    public const string CompletedQuest = "completed_quest";

    /// <summary>An unlocked job. Comes back with the job.</summary>
    public const string UnlockedJob = "unlocked_job";

    /// <summary>The job the character had: job level, job EXP. A record for support; the character goes on as the start job.</summary>
    public const string Job = "job";

    /// <summary>A learned skill, whose points were given back: its level. A record for support.</summary>
    public const string Skill = "skill";
}

/// <summary>
/// Everything about a character that is saved (T-702, ARCHITECTURE §3): ids and numbers, never content. Immutable: the tick thread makes one as a consistent copy, and any
/// thread may read it. One per save; <see cref="TakenAt"/> dates the times left.
/// </summary>
public sealed record CharacterState
{
    /// <summary>When the copy was made (UTC).</summary>
    public required DateTime TakenAt { get; init; }

    // ---- where it is ----

    /// <summary>The map.</summary>
    public required string MapId { get; init; }

    /// <summary>The cell.</summary>
    public required GridCell Cell { get; init; }

    /// <summary>The facing.</summary>
    public required string Facing { get; init; }

    /// <summary>Current HP; 0 for a dead character, which comes back as one that has respawned.</summary>
    public required int Hp { get; init; }

    /// <summary>Current SP.</summary>
    public required int Sp { get; init; }

    /// <summary>Its save point, if it has set one.</summary>
    public SavePoint? SavePoint { get; init; }

    // ---- progression ----

    /// <summary>Base level.</summary>
    public required int BaseLevel { get; init; }

    /// <summary>EXP toward the next base level.</summary>
    public long BaseExp { get; init; }

    /// <summary>Job id.</summary>
    public required string JobId { get; init; }

    /// <summary>Job level.</summary>
    public required int JobLevel { get; init; }

    /// <summary>EXP toward the next job level.</summary>
    public long JobExp { get; init; }

    /// <summary>Unspent stat points.</summary>
    public int StatPoints { get; init; }

    /// <summary>Unspent skill points.</summary>
    public int SkillPoints { get; init; }

    /// <summary>Primary stat → base value.</summary>
    public IReadOnlyDictionary<string, int> Stats { get; init; } = Empty<int>();

    /// <summary>Skill → learned level.</summary>
    public IReadOnlyDictionary<string, int> Skills { get; init; } = Empty<int>();

    /// <summary>Active quests.</summary>
    public IReadOnlyList<SavedQuest> ActiveQuests { get; init; } = [];

    /// <summary>Completed quests.</summary>
    public IReadOnlyList<string> CompletedQuests { get; init; } = [];

    /// <summary>Unlocked jobs.</summary>
    public IReadOnlyList<string> UnlockedJobs { get; init; } = [];

    /// <summary>The last quest turn-in number given out.</summary>
    public long TurnInSequence { get; init; }

    /// <summary>Quest rewards not paid yet.</summary>
    public IReadOnlyList<OwedQuestRewards> OwedRewards { get; init; } = [];

    /// <summary>The game day its daily quests' marks are for (T-1016); 0 before any, and in what was saved before daily quests existed.</summary>
    public long DailyQuestDay { get; init; }

    /// <summary>Its standing on each daily track it has met (T-1016), in track id order; empty in what was saved before tracks existed.</summary>
    public IReadOnlyList<SavedTrack> Tracks { get; init; } = [];

    /// <summary>The maps it has been on (T-1019), in id order; empty in what was saved before the set existed.</summary>
    public IReadOnlyList<string> ReachedMaps { get; init; } = [];

    /// <summary>The game day it last cleared each private map on (T-1020), by map id; empty in what was saved before the set existed.</summary>
    public IReadOnlyDictionary<string, long> DungeonClears { get; init; } = new Dictionary<string, long>();

    /// <summary>Its risk mode and pouch (T-1023); null for a character that has neither, and in what was saved before risk modes existed.</summary>
    public SavedRisk? Risk { get; init; }

    /// <summary>Its stall's held proceeds and untold end (T-1024); null for a character with neither, and in what was saved before stalls existed.</summary>
    public SavedStall? Stall { get; init; }

    // ---- how it looks ----

    /// <summary>Owned outfits (T-708), in id order, each once; ids the content has lost included.</summary>
    public IReadOnlyList<string> Outfits { get; init; } = [];

    /// <summary>Outfit slot → the outfit chosen for it (T-708).</summary>
    public IReadOnlyDictionary<string, string> OutfitSlots { get; init; } = Empty<string>();

    /// <summary>Every outfit is hidden (T-708).</summary>
    public bool OutfitsHidden { get; init; }

    // ---- what it owns ----

    /// <summary>Its items, worn ones included, in id order.</summary>
    public IReadOnlyList<InventoryEntry> Items { get; init; } = [];

    /// <summary>Its currency.</summary>
    public long Currency { get; init; }

    /// <summary>Quest turn-ins the bag has paid.</summary>
    public IReadOnlyList<long> SettledTurnIns { get; init; } = [];

    // ---- times ----

    /// <summary>Skill → milliseconds left on its cooldown.</summary>
    public IReadOnlyDictionary<string, long> SkillCooldowns { get; init; } = Empty<long>();

    /// <summary>Item → milliseconds left on its cooldown.</summary>
    public IReadOnlyDictionary<string, long> ItemCooldowns { get; init; } = Empty<long>();

    /// <summary>Autopilot time used in the day that began at <see cref="AutopilotDayStartedAt"/> (ADR-002 row 293).</summary>
    public long AutopilotUsedMs { get; init; }

    /// <summary>When the autopilot's day began (UTC), or null before any run.</summary>
    public DateTime? AutopilotDayStartedAt { get; init; }

    // ---- set aside ----

    /// <summary>Items the content had no place for when it was loaded.</summary>
    public IReadOnlyList<SetAsideItem> AsideItems { get; init; } = [];

    /// <summary>Anything else the content had no place for.</summary>
    public IReadOnlyList<SetAside> Aside { get; init; } = [];

    private static IReadOnlyDictionary<string, T> Empty<T>() => new Dictionary<string, T>();
}
