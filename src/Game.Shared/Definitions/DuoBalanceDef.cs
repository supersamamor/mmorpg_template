using System.Collections.Generic;

namespace Game.Shared.Definitions
{
    /// <summary>
    /// The duo bond (T-1019, ARCHITECTURE §6.16): the <c>duo</c> section of <c>balance.yaml</c>. Everything a player meets of it is here: what a profile card may
    /// say, how a bond is asked for and broken, how affinity is earned and capped, the levels and what each unlocks. How often an account may ask or look is server
    /// configuration (<c>--duo-</c>).
    /// </summary>
    public sealed record DuoBalanceDef
    {
        /// <summary>What a card may say about how its owner plays (<c>playstyle.*</c>). One or none per card.</summary>
        public IReadOnlyList<DuoOptionDef> Playstyles { get; init; } = Empty.List<DuoOptionDef>();

        /// <summary>What a card may say about when its owner plays (<c>shift.*</c>). One or none per card.</summary>
        public IReadOnlyList<DuoOptionDef> Shifts { get; init; } = Empty.List<DuoOptionDef>();

        /// <summary>What a card may say about voice chat (<c>voice.*</c>). One or none per card.</summary>
        public IReadOnlyList<DuoOptionDef> Voices { get; init; } = Empty.List<DuoOptionDef>();

        /// <summary>The department tags a card may carry (<c>dept.*</c>). Up to <see cref="MaxTags"/> per card.</summary>
        public IReadOnlyList<DuoOptionDef> Tags { get; init; } = Empty.List<DuoOptionDef>();

        /// <summary>Most tags on one card. 0 or more.</summary>
        public int MaxTags { get; init; } = 3;

        /// <summary>How long an ask waits for an answer, in milliseconds; then it expires and both are told. Above 0.</summary>
        public int AskTimeoutMs { get; init; } = 30_000;

        /// <summary>How long after a bond was broken either of the two must wait before it bonds again (with anyone), in milliseconds. 0 or more.</summary>
        public long RebondCooldownMs { get; init; }

        /// <summary>
        /// "Near each other": the two are alive, on one map instance and at most this many cells apart (Chebyshev). For shared kills (both that near the death cell), the
        /// check-in and the shared-EXP status. 0 or more.
        /// </summary>
        public int Range { get; init; } = 12;

        /// <summary>How many cards one page of the discover list holds. 1 to 20.</summary>
        public int DiscoverPageSize { get; init; } = 8;

        /// <summary>How affinity is earned.</summary>
        public DuoAffinityDef Affinity { get; init; } = new DuoAffinityDef();

        /// <summary>The bond's levels, lowest first: level 1 is the first entry and starts at affinity 0. Affinity never passes the last entry's.</summary>
        public IReadOnlyList<DuoLevelDef> Levels { get; init; } = Empty.List<DuoLevelDef>();

        /// <summary>The shared-EXP status, or null for none.</summary>
        public DuoStatusUnlockDef? ExpStatus { get; init; }

        /// <summary>The teleport to the partner, or null for none.</summary>
        public DuoTeleportDef? Teleport { get; init; }

        /// <summary>The revive of the partner, or null for none.</summary>
        public DuoReviveDef? Revive { get; init; }
    }

    /// <summary>One choice of a profile card's field (T-1019): its id and the words a player sees.</summary>
    public sealed record DuoOptionDef
    {
        /// <summary>The option's id, with its list's prefix (<c>playstyle.</c>, <c>shift.</c>, <c>voice.</c>, <c>dept.</c>); unique in its list.</summary>
        public string Id { get; init; } = string.Empty;

        /// <summary>Display name.</summary>
        public string Name { get; init; } = string.Empty;
    }

    /// <summary>How a bond earns affinity (T-1019). Points are counted before a live event's <c>affinity</c> bonus; the cap counts those points, so a bonus is always on top.</summary>
    public sealed record DuoAffinityDef
    {
        /// <summary>Points for a monster either of the two has kill credit for, while both are near the death cell. 0 or more.</summary>
        public int PerKill { get; init; } = 1;

        /// <summary>Points for the day's first check-in together. 0 or more.</summary>
        public int CheckIn { get; init; } = 20;

        /// <summary>Most points a bond counts in one game day (kills and the check-in together). Above 0.</summary>
        public int DailyCap { get; init; } = 60;
    }

    /// <summary>One level of a bond (T-1019).</summary>
    public sealed record DuoLevelDef
    {
        /// <summary>The affinity the level starts at. The first level's is 0; each next one's is higher.</summary>
        public long Affinity { get; init; }

        /// <summary>Display name.</summary>
        public string Name { get; init; } = string.Empty;
    }

    /// <summary>The shared-EXP status of a bond (T-1019): held on each of the two while they are near each other, through the aura's hold (T-1007).</summary>
    public sealed record DuoStatusUnlockDef
    {
        /// <summary>The level (1-based) that unlocks it.</summary>
        public int Level { get; init; } = 1;

        /// <summary>The status held (<c>status.*</c>): one that can be held without a timer.</summary>
        public string StatusId { get; init; } = string.Empty;
    }

    /// <summary>The teleport to the partner (T-1019): to the partner's cell, on any map of the world the caster has reached before.</summary>
    public sealed record DuoTeleportDef
    {
        /// <summary>The level (1-based) that unlocks it.</summary>
        public int Level { get; init; } = 1;

        /// <summary>Display name.</summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>How long after a teleport the caster waits for the next, in milliseconds. 0 or more.</summary>
        public long CooldownMs { get; init; }
    }

    /// <summary>The revive of the partner (T-1019): a skill's effects run on the dead partner.</summary>
    public sealed record DuoReviveDef
    {
        /// <summary>The level (1-based) that unlocks it.</summary>
        public int Level { get; init; } = 1;

        /// <summary>
        /// The skill whose effects run, at level 1, with the caster as caster and the dead partner as target (<c>skill.*</c>): a skill aimed at a friendly entity.
        /// Its name is shown; its <c>target.range</c> is how near the caster must stand. Its SP cost, cast time and own cooldown are not read.
        /// </summary>
        public string SkillId { get; init; } = string.Empty;

        /// <summary>How long after a revive the caster waits for the next, in milliseconds. 0 or more.</summary>
        public long CooldownMs { get; init; }
    }
}
