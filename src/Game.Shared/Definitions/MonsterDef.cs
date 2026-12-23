using System.Collections.Generic;
using Game.Shared.Vocabulary;

namespace Game.Shared.Definitions
{
    /// <summary>
    /// A monster. Server-only parts (<see cref="Ai"/>, <see cref="DropTableIds"/>) never go to the client bundle.
    /// Placement and respawn timing come from the map's logic grid, not from here.
    /// </summary>
    public sealed record MonsterDef : IDefinition
    {
        /// <summary>Id namespace for monsters.</summary>
        public const string IdPrefix = IdPrefixes.Monster;

        /// <summary>Monster id, e.g. <c>monster.slime</c>.</summary>
        public string Id { get; init; } = string.Empty;

        /// <summary>Display name.</summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>Base level (formula variable <c>t_level</c> / <c>base_level</c>).</summary>
        public int Level { get; init; } = 1;

        /// <summary>A boss (T-811): auto-battle fights it only when the player asked (<c>with_bosses</c>). The client bundle carries the flag, and only the flag, so the HUD draws the boss frame (T-1046).</summary>
        public bool Boss { get; init; }

        /// <summary>
        /// It cannot be moved by others (T-1005): a <c>knockback</c> and a <c>pull</c> do nothing to it. Its own moves (walking, its own
        /// <c>teleport</c>) are unaffected. Default false. Server only.
        /// </summary>
        public bool Immovable { get; init; }

        /// <summary>Race (<see cref="MonsterRaces"/>).</summary>
        public string Race { get; init; } = string.Empty;

        /// <summary>Size (<see cref="MonsterSizes"/>).</summary>
        public string Size { get; init; } = string.Empty;

        /// <summary>Defending element, also its attack element (<see cref="Elements"/>).</summary>
        public string Element { get; init; } = string.Empty;

        /// <summary>
        /// Stat values by stat id (<see cref="Vocabulary.Stats"/>). Primary stats feed the formulas; a derived stat
        /// listed here (e.g. <c>max_hp</c>, <c>move_speed</c>) replaces the formula result as the stat's base (a listed stat):
        /// flat and percent modifiers from statuses still count on top of it.
        /// </summary>
        public IReadOnlyDictionary<string, double> Stats { get; init; } = Empty.Dictionary<string, double>();

        /// <summary>Auto-attack range in cells. Default 1.</summary>
        public int AttackRange { get; init; } = 1;

        /// <summary>
        /// The body's radius in cells (T-1043, VOCABULARY "Hit radius"): the monster's body is the square of cells within this many of its own cell
        /// (0: its one cell, 1: 3 x 3, 2: 5 x 5). Every range to or from the monster is counted to that square's edge: attack and skill ranges both
        /// ways, areas, ground zones and auras. It still stands on one cell for movement and nothing is blocked by it. 0 to
        /// <see cref="MaxHitRadius"/>; default 0. Server only.
        /// </summary>
        public int HitRadius { get; init; }

        /// <summary>The largest <see cref="HitRadius"/> (a 9 x 9 body).</summary>
        public const int MaxHitRadius = 4;

        /// <summary>Base EXP given on kill.</summary>
        public long BaseExp { get; init; }

        /// <summary>Job EXP given on kill.</summary>
        public long JobExp { get; init; }

        /// <summary>Drop tables rolled on death (<c>drop.*</c>).</summary>
        public IReadOnlyList<string> DropTableIds { get; init; } = Empty.List<string>();

        /// <summary>Behavior settings.</summary>
        public MonsterAiDef Ai { get; init; } = new MonsterAiDef();

        /// <summary>
        /// Phases (T-1018): what the monster does when its HP first falls to or below a share of its maximum. Listed from the highest
        /// <c>at_hp_percent</c> to the lowest; each fires once per fight (ARCHITECTURE §6.6 "Phases"). Empty: none. Server only.
        /// </summary>
        public IReadOnlyList<MonsterPhaseDef> Phases { get; init; } = Empty.List<MonsterPhaseDef>();

        /// <summary>
        /// The schedule the monster keeps (<c>schedule.*</c>, T-1018): the map's spawn entries of it are filled only while the schedule is active on the
        /// server's calendar (ARCHITECTURE §6.12), and its living monsters leave when it ends. Absent: always there. Server only.
        /// </summary>
        public string? ScheduleId { get; init; }

        /// <summary>3D model (<c>model.*</c>); rig and animation library come from the manifest.</summary>
        public string? ModelAssetKey { get; init; }

        /// <summary>Optional sounds (<c>sfx.*</c>); a missing one falls back to the theme default (ARCHITECTURE §7.8).</summary>
        public MonsterSoundsDef? Sounds { get; init; }
    }

    /// <summary>Sounds of a monster, all optional. Asset keys only.</summary>
    public sealed record MonsterSoundsDef
    {
        /// <summary>Played when the monster notices a player (<c>sfx.*</c>).</summary>
        public string? Aggro { get; init; }

        /// <summary>Played when the monster is hit (<c>sfx.*</c>).</summary>
        public string? Hit { get; init; }

        /// <summary>Played when the monster dies (<c>sfx.*</c>).</summary>
        public string? Die { get; init; }
    }

    /// <summary>Monster behavior settings. Server only.</summary>
    public sealed record MonsterAiDef
    {
        /// <summary>True to attack players on sight; false waits until attacked.</summary>
        public bool Aggressive { get; init; }

        /// <summary>Distance in cells at which an aggressive monster notices players.</summary>
        public int AggroRange { get; init; }

        /// <summary>Distance in cells from its <b>home</b> cell (not from its target) beyond which the monster gives up and returns.</summary>
        public int ChaseRange { get; init; }

        /// <summary>
        /// The chance, 0 to 1, that a <c>taunt</c> effect does nothing to this monster (T-1004); each taunt rolls on its own. Default 0: every
        /// taunt lands. 1: it cannot be taunted (a boss).
        /// </summary>
        public double TauntResist { get; init; }

        /// <summary>Skills the monster may use.</summary>
        public IReadOnlyList<MonsterSkillDef> Skills { get; init; } = Empty.List<MonsterSkillDef>();
    }

    /// <summary>A skill a monster may use.</summary>
    public sealed record MonsterSkillDef
    {
        /// <summary>Skill id (<c>skill.*</c>).</summary>
        public string SkillId { get; init; } = string.Empty;

        /// <summary>Skill level used. Default 1.</summary>
        public int Level { get; init; } = 1;

        /// <summary>Probability 0–1 that the monster uses it when it may act and the skill is ready.</summary>
        public double Chance { get; init; }

        /// <summary>
        /// The monster uses it only once this many of its <see cref="MonsterDef.Phases"/> have fired (T-1018): 1 is "from the first phase on".
        /// Default 0: from the start. At most the number of phases.
        /// </summary>
        public int FromPhase { get; init; }
    }

    /// <summary>
    /// One phase of a monster (T-1018). When the monster's HP is first at or below <see cref="AtHpPercent"/> percent of its maximum, the phase fires:
    /// the monster uses each of <see cref="Skills"/> on itself at once (no cast time, no cooldown, not stopped by a silence), <c>BossPhaseChanged</c>
    /// is raised, and its <c>ai.skills</c> entries with that <c>from_phase</c> become usable. Server only.
    /// </summary>
    public sealed record MonsterPhaseDef
    {
        /// <summary>The threshold, in percent of the monster's max HP, from 1 to 99. Below the phase before it.</summary>
        public int AtHpPercent { get; init; }

        /// <summary>Skills used on itself when the phase fires, in order. Each is a skill on its caster (<c>target.range</c> 0, not a ground skill). May be empty.</summary>
        public IReadOnlyList<MonsterPhaseSkillDef> Skills { get; init; } = Empty.List<MonsterPhaseSkillDef>();
    }

    /// <summary>A skill a monster uses when a phase fires.</summary>
    public sealed record MonsterPhaseSkillDef
    {
        /// <summary>Skill id (<c>skill.*</c>).</summary>
        public string SkillId { get; init; } = string.Empty;

        /// <summary>Skill level used. Default 1.</summary>
        public int Level { get; init; } = 1;
    }
}
