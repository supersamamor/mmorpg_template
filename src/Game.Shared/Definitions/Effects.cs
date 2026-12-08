using Game.Shared.Formulas;
using System.Collections.Generic;
using Game.Shared.Vocabulary;

namespace Game.Shared.Definitions
{
    /// <summary>
    /// One unit of gameplay behavior (ARCHITECTURE §6.3). Skills, consumables, cards and statuses are lists of effects.
    /// In content each effect is a map whose <c>type</c> key selects the concrete record; the
    /// discriminator → type table is <see cref="Discriminators.Effects"/>. <see cref="Type"/> is computed
    /// from the concrete record, so it can never disagree with the record's shape.
    /// </summary>
    public abstract record EffectDef
    {
        /// <summary>Effect type discriminator; one of <see cref="EffectTypes"/>.</summary>
        public abstract string Type { get; }
    }

    /// <summary>
    /// <c>damage</c>: physical or magic damage. The base amount comes from the physical or magic damage
    /// formula in <c>formulas.yaml</c>, scaled by <see cref="Multiplier"/>, then the element table applies.
    /// </summary>
    public sealed record DamageEffect : EffectDef
    {
        /// <inheritdoc />
        public override string Type => EffectTypes.Damage;

        /// <summary>True to use the magic damage formula; false (default) for physical.</summary>
        public bool Magic { get; init; }

        /// <summary>Formula scaling the base damage, e.g. <c>"1 + level * 0.3"</c>. Default <c>"1"</c>.</summary>
        [Formula]
        public string Multiplier { get; init; } = "1";

        /// <summary>Element id (<see cref="Elements"/>). Null uses the attacker's attack element.</summary>
        public string? Element { get; init; }

        /// <summary>Number of hits; the total is split visually only. Default 1.</summary>
        public int Hits { get; init; } = 1;

        /// <summary>
        /// Share of the target's defence this hit ignores (T-1001), as a formula from 0 (none, the default) to 1 (all of it): the damage formula sees
        /// the target's <c>def</c> and <c>mdef</c> scaled by 1 minus it. A constant outside 0–1 is a load error; a computed value is clamped.
        /// </summary>
        [Formula]
        public string IgnoreDef { get; init; } = "0";

        /// <summary>True for a hit that is critical whenever it lands (T-1001): no crit roll is drawn. Default false.</summary>
        public bool AlwaysCrit { get; init; }

        /// <summary>
        /// True for true damage (T-1001): the damage formula sees no <c>def</c> / <c>mdef</c> (as <c>ignore_def</c> 1) and the element table is
        /// skipped (multiplier 1, so no weakness, resistance or immunity). Default false.
        /// </summary>
        public bool TrueDamage { get; init; }

        /// <summary>
        /// Life leech (T-1003): the share of the HP this hit took from its target that is restored to the caster as HP, as a formula of 0 (none,
        /// the default) or more; floored, never above the caster's max HP. In a status's <c>on_tick</c> the caster is the status's applier, who
        /// gets it only while alive and on the same map instance. A constant below 0 is a load error; a computed value below 0 counts as 0.
        /// </summary>
        [Formula]
        public string LeechHp { get; init; } = "0";

        /// <summary>SP leech (T-1003): as <see cref="LeechHp"/>, restored to the caster as SP (never above its max SP).</summary>
        [Formula]
        public string LeechSp { get; init; } = "0";

        /// <summary>
        /// A status id (T-1003): the formulas of this effect then see how many stacks of it the target has as <c>t_stacks</c> and the caster as
        /// <c>stacks</c> (0 when absent). Null (default): both are 0.
        /// </summary>
        public string? StacksOf { get; init; }

        /// <summary>
        /// A fixed amount (T-1006), as a formula: the hit then deals exactly this many HP (floored, never above <c>combat.max_damage</c>; 0 or
        /// less does nothing at all) instead of going through the damage formula. It always lands, never crits and draws no roll; no defence,
        /// element table, <c>damage_dealt</c>, <c>damage_taken</c> or <c>combat.min_damage</c> applies. The target's statuses still act on it
        /// (the damage intake). Null (default): the damage formula. The other damage options may not stand beside it; <see cref="LeechHp"/>,
        /// <see cref="LeechSp"/> and <see cref="StacksOf"/> may. In a trigger, <c>amount: "event_amount * 0.15"</c> echoes 15% of the hit.
        /// </summary>
        [Formula]
        public string? Amount { get; init; }
    }

    /// <summary><c>heal</c>: restore HP.</summary>
    public sealed record HealEffect : EffectDef
    {
        /// <inheritdoc />
        public override string Type => EffectTypes.Heal;

        /// <summary>HP restored, as a formula.</summary>
        [Formula]
        public string Amount { get; init; } = "0";

        /// <summary>A status id (T-1003): <see cref="Amount"/> then sees its stacks on the target as <c>t_stacks</c> and on the caster as <c>stacks</c>.</summary>
        public string? StacksOf { get; init; }
    }

    /// <summary><c>restore_sp</c>: restore SP.</summary>
    public sealed record RestoreSpEffect : EffectDef
    {
        /// <inheritdoc />
        public override string Type => EffectTypes.RestoreSp;

        /// <summary>SP restored, as a formula.</summary>
        [Formula]
        public string Amount { get; init; } = "0";

        /// <summary>A status id (T-1003): <see cref="Amount"/> then sees its stacks on the target as <c>t_stacks</c> and on the caster as <c>stacks</c>.</summary>
        public string? StacksOf { get; init; }
    }

    /// <summary><c>apply_status</c>: apply a status with a chance and a duration.</summary>
    public sealed record ApplyStatusEffect : EffectDef
    {
        /// <inheritdoc />
        public override string Type => EffectTypes.ApplyStatus;

        /// <summary>Status id (<c>status.*</c>).</summary>
        public string StatusId { get; init; } = string.Empty;

        /// <summary>Probability 0–1 as a formula. Default <c>"1"</c> (always). The caller rolls with injected RNG.</summary>
        [Formula]
        public string Chance { get; init; } = "1";

        /// <summary>Duration in milliseconds, as a formula.</summary>
        [Formula]
        public string DurationMs { get; init; } = "0";
    }

    /// <summary>
    /// <c>remove_status</c>: cleanse statuses by id and/or tag, optionally only buffs or only debuffs (<see cref="Debuff"/>) and at most
    /// <see cref="MaxCount"/> of them (T-1003). A status matches when one of <see cref="StatusIds"/> or <see cref="Tags"/> names it (with neither
    /// list, <see cref="Debuff"/> alone selects) and it passes the <see cref="Debuff"/> filter.
    /// </summary>
    public sealed record RemoveStatusEffect : EffectDef
    {
        /// <inheritdoc />
        public override string Type => EffectTypes.RemoveStatus;

        /// <summary>Status ids to remove.</summary>
        public IReadOnlyList<string> StatusIds { get; init; } = Empty.List<string>();

        /// <summary>Remove every active status carrying any of these tags (<see cref="StatusDef.Tags"/>).</summary>
        public IReadOnlyList<string> Tags { get; init; } = Empty.List<string>();

        /// <summary>
        /// T-1003: true removes only debuffs, false only buffs (<see cref="StatusDef.Debuff"/>); null (default) does not filter. Without
        /// <see cref="StatusIds"/> and <see cref="Tags"/> it selects by itself: <c>debuff: false</c> is "any buff".
        /// </summary>
        public bool? Debuff { get; init; }

        /// <summary>
        /// T-1003: remove at most this many statuses, the newest first (the one that started last; a stack or a refresh does not make a status
        /// newer). At least 1 when given; null (default) removes every match.
        /// </summary>
        public int? MaxCount { get; init; }
    }

    /// <summary>
    /// <c>modify_stat</c>: a temporary stat modifier. Used in <see cref="StatusDef.OnApply"/>; it lasts
    /// as long as the status and is removed with it.
    /// </summary>
    public sealed record ModifyStatEffect : EffectDef
    {
        /// <inheritdoc />
        public override string Type => EffectTypes.ModifyStat;

        /// <summary>The modifier to apply.</summary>
        public ModifierDef Modifier { get; init; } = new ModifierDef();
    }

    /// <summary><c>knockback</c>: push the target away from the source.</summary>
    public sealed record KnockbackEffect : EffectDef
    {
        /// <inheritdoc />
        public override string Type => EffectTypes.Knockback;

        /// <summary>Distance in cells. Stops early at unwalkable cells.</summary>
        public int Cells { get; init; } = 1;
    }

    /// <summary>
    /// <c>pull</c> (T-1005): draw the target toward the source (the caster; in an <c>area</c>, its center), the inverse of
    /// <see cref="KnockbackEffect"/>. One cell at a time along the nearest of the 8 directions to the source, with the wall and corner rules of a
    /// knockback; it stops on a cell next to the source and never enters the source's cell. A monster with <see cref="MonsterDef.Immovable"/> is
    /// not moved.
    /// </summary>
    public sealed record PullEffect : EffectDef
    {
        /// <inheritdoc />
        public override string Type => EffectTypes.Pull;

        /// <summary>The most cells it is pulled. Stops early next to the source, at unwalkable cells and at corners.</summary>
        public int Cells { get; init; } = 1;
    }

    /// <summary>
    /// <c>teleport</c>: move the caster. With <see cref="ToSavePoint"/> it goes to the save point;
    /// otherwise to <see cref="MapId"/> (or the current map) at <see cref="X"/>/<see cref="Y"/>
    /// (or a random walkable cell when they are omitted). With a <see cref="Mode"/> (T-1005) it is a blink on the caster's own map, relative to
    /// the skill's target, and the destination fields may not be given.
    /// </summary>
    public sealed record TeleportEffect : EffectDef
    {
        /// <inheritdoc />
        public override string Type => EffectTypes.Teleport;

        /// <summary>Go to the character's save point; other fields are ignored.</summary>
        public bool ToSavePoint { get; init; }

        /// <summary>Destination map id (<c>map.*</c>). Null means the current map.</summary>
        public string? MapId { get; init; }

        /// <summary>Destination cell X. Null (with <see cref="Y"/>) means a random walkable cell.</summary>
        public int? X { get; init; }

        /// <summary>Destination cell Y. Null (with <see cref="X"/>) means a random walkable cell.</summary>
        public int? Y { get; init; }

        /// <summary>
        /// A <see cref="TeleportModes"/> term (T-1005), or null for a teleport to a destination. <c>behind_target</c>: onto the cell behind the
        /// skill's entity target (the far side of it, seen from the caster); if that cell is not walkable, the first walkable neighbour of the
        /// target going round it from there (45 degrees clockwise, 45 counter-clockwise, 90 clockwise, and so on, the cell in front last); if none,
        /// or if that cell is the caster's own, the caster stays. <c>away</c>: <see cref="Cells"/> cells straight away from the target (a ground
        /// skill: from its cell; no target: opposite to the caster's facing), stopping before a cell that is not walkable or a diagonal that
        /// would cut a corner.
        /// </summary>
        public string? Mode { get; init; }

        /// <summary>How far an <c>away</c> blink goes at most, in cells (at least 1). Only with <c>mode: away</c>.</summary>
        public int Cells { get; init; }
    }

    /// <summary><c>summon</c>: spawn monsters near the caster.</summary>
    public sealed record SummonEffect : EffectDef
    {
        /// <inheritdoc />
        public override string Type => EffectTypes.Summon;

        /// <summary>Monster id (<c>monster.*</c>).</summary>
        public string MonsterId { get; init; } = string.Empty;

        /// <summary>How many to spawn. Default 1.</summary>
        public int Count { get; init; } = 1;

        /// <summary>Lifetime in milliseconds; null means until killed.</summary>
        public int? DurationMs { get; init; }
    }

    /// <summary>
    /// <c>area</c>: apply child effects to every valid entity within <see cref="Radius"/> cells
    /// (Chebyshev, i.e. a square) of the effect's target.
    /// </summary>
    public sealed record AreaEffect : EffectDef
    {
        /// <inheritdoc />
        public override string Type => EffectTypes.Area;

        /// <summary>Radius in cells (Chebyshev). 0 is the target cell only.</summary>
        public int Radius { get; init; }

        /// <summary>True to affect allies (heals, buffs); false (default) to affect enemies.</summary>
        public bool Friendly { get; init; }

        /// <summary>Effects applied to each entity in the area.</summary>
        public IReadOnlyList<EffectDef> Effects { get; init; } = Empty.List<EffectDef>();
    }

    /// <summary>
    /// <c>interrupt</c> (T-1003): ends the target's running cast (a cast with a cast time that has started) with the cast result
    /// <c>interrupted</c>: nothing is paid and no cooldown starts. Nothing happens to a target that is not casting.
    /// </summary>
    public sealed record InterruptEffect : EffectDef
    {
        /// <inheritdoc />
        public override string Type => EffectTypes.Interrupt;
    }

    /// <summary>
    /// <c>revive</c> (T-1019): the target, a dead player on the caster's map, comes back to life where it lies with <see cref="HpPercent"/> of its
    /// max HP (at least 1 HP) and no SP change. Nothing happens to a living target or to a monster. An ordinary cast cannot aim at the dead
    /// (<c>target_dead</c>), so it is reached through a list that is run on a dead target on purpose: the duo bond's revive skill.
    /// </summary>
    public sealed record ReviveEffect : EffectDef
    {
        /// <inheritdoc />
        public override string Type => EffectTypes.Revive;

        /// <summary>The share of the target's max HP it comes back with, in percent: 1 to 100.</summary>
        public int HpPercent { get; init; } = 100;
    }

    /// <summary>
    /// <c>open_service</c> (T-1022): opens <see cref="Service"/> for the caster, as an NPC's <c>open_service</c> dialogue action does, but with no NPC: the
    /// service stays open until the caster dies, leaves the map, talks to an NPC, closes it or casts again. Only a service that needs no NPC
    /// (<see cref="ServiceIds.BySkill"/>: <c>refine</c>), only directly in a skill the caster uses on itself, and only for a player. The service's own
    /// rules are unchanged and stay on the server; a refine opened this way counts the caster's <c>refine_bonus</c> and stamps the item (ARCHITECTURE §6.8).
    /// </summary>
    public sealed record OpenServiceEffect : EffectDef
    {
        /// <inheritdoc />
        public override string Type => EffectTypes.OpenService;

        /// <summary>The service to open: a "Service ids" term a skill can open (<c>refine</c>).</summary>
        public string Service { get; init; } = string.Empty;
    }

    /// <summary>
    /// <c>taunt</c> (T-1004): the target, a monster of the wild side, fights the caster for <see cref="DurationMs"/> however it would choose its
    /// target otherwise, then goes back to its own rule. The monster may resist (<see cref="MonsterAiDef.TauntResist"/>). The latest taunt
    /// that lands wins. It ends early when the taunter dies, leaves the map instance or stands farther from the monster's home than its
    /// <c>ai.chase_range</c>; the monster's own leash is unchanged. Nothing happens to a player or a player's summon (v1).
    /// </summary>
    public sealed record TauntEffect : EffectDef
    {
        /// <inheritdoc />
        public override string Type => EffectTypes.Taunt;

        /// <summary>
        /// How long the taunt holds, in milliseconds, as a formula (caster and <c>t_</c> target variables, <c>level</c>); floored. Below 1 the
        /// taunt does nothing; a constant below 1 is a load error.
        /// </summary>
        [Formula]
        public string DurationMs { get; init; } = "0";
    }

    /// <summary>
    /// <c>reduce_cooldown</c> (T-1006): shortens the skill cooldowns the target has running: of <see cref="SkillId"/>, or of every skill
    /// without it. First by <see cref="Percent"/> of the time left, then by <see cref="Ms"/>; never below 0, and a skill that is ready stays
    /// ready (nothing is banked). Players only: a monster's skill timers are the monster AI's, so a monster target is not affected.
    /// </summary>
    public sealed record ReduceCooldownEffect : EffectDef
    {
        /// <inheritdoc />
        public override string Type => EffectTypes.ReduceCooldown;

        /// <summary>The one skill (<c>skill.*</c>) whose cooldown is shortened; null (default) for every skill of the target.</summary>
        public string? SkillId { get; init; }

        /// <summary>Milliseconds taken off, as a formula (caster and <c>t_</c> target variables, <c>level</c>); floored, below 0 counts as 0. Default <c>"0"</c>.</summary>
        [Formula]
        public string Ms { get; init; } = "0";

        /// <summary>Percent of the time left taken off, 0 to 100, as a formula (clamped; a constant outside it is a load error). Default <c>"0"</c>.</summary>
        [Formula]
        public string Percent { get; init; } = "0";
    }

    /// <summary>
    /// <c>reset_stats</c> (T-503): every allocated primary stat goes back to the start value and exactly the points spent come back as unspent stat
    /// points. Only on a consumable (or, later, a service), and only on its user.
    /// </summary>
    public sealed record ResetStatsEffect : EffectDef
    {
        /// <inheritdoc />
        public override string Type => EffectTypes.ResetStats;
    }

    /// <summary>
    /// <c>reset_skills</c> (T-503): every learned skill goes back to 0, exactly the skill points spent come back, passives come off and running casts
    /// are cancelled; cooldowns are kept. Only on a consumable (or, later, a service), and only on its user.
    /// </summary>
    public sealed record ResetSkillsEffect : EffectDef
    {
        /// <inheritdoc />
        public override string Type => EffectTypes.ResetSkills;
    }

    /// <summary>
    /// <c>zone</c> (T-1008, ARCHITECTURE §6.3 "Ground zones"): leaves a <em>ground zone</em> on the map, a square of <see cref="Radius"/> cells
    /// around the skill's cell (a ground skill), its target's cell (a skill aimed at an entity) or its caster's (a skill on itself). The zone
    /// does nothing for <see cref="ArmDelayMs"/>, then is <em>armed</em> for <see cref="DurationMs"/>: it runs <see cref="OnEnter"/> on each
    /// entity of its <see cref="Side"/> that enters it (or is inside when it arms; once per stay), <see cref="OnTick"/> on each one inside every
    /// <see cref="TickIntervalMs"/>, and <see cref="OnExpire"/> on everybody inside when its time is up. All of them run through the effect runner
    /// with the zone's caster as caster, at the skill's level, as status effects (damage always lands and is <c>status</c> damage, credited to
    /// the caster). Only directly in a skill's <c>effects</c>. A ground zone is not a map zone (a safe zone), and the simulation has no
    /// projectiles for it to block.
    /// </summary>
    public sealed record ZoneEffect : EffectDef
    {
        /// <inheritdoc />
        public override string Type => EffectTypes.Zone;

        /// <summary>Radius in cells (Chebyshev) around the zone's cell. 0 is that cell only. At most <c>zones.max_radius</c>.</summary>
        public int Radius { get; init; }

        /// <summary>Whom it acts on: a <see cref="GroundZoneSides"/> term, relative to the caster's side. Default <c>enemies</c>.</summary>
        public string Side { get; init; } = GroundZoneSides.Enemies;

        /// <summary>Milliseconds of simulated time after it is placed during which it does nothing. Default 0: armed at once.</summary>
        public int ArmDelayMs { get; init; }

        /// <summary>
        /// How long it stays once armed, in milliseconds, as a formula (the caster's variables and <c>level</c>); floored, at most
        /// <c>zones.max_duration_ms</c>. Below 1 no zone is placed; a constant below 1 or above the cap is a load error.
        /// </summary>
        [Formula]
        public string DurationMs { get; init; } = "0";

        /// <summary>Milliseconds between two runs of <see cref="OnTick"/>, the first one interval after arming. Above 0 with <see cref="OnTick"/>, else 0.</summary>
        public int TickIntervalMs { get; init; }

        /// <summary>
        /// The zone ends (<c>spent</c>) when <see cref="OnEnter"/> has fired this many times, once per entity each time. At least 1 when given;
        /// null (default): no limit. Needs <see cref="OnEnter"/>.
        /// </summary>
        public int? MaxTriggers { get; init; }

        /// <summary>
        /// True for a zone the side it acts on must not see (a trap): it is never told to a client of that side (hard rule 11). Default false.
        /// </summary>
        public bool Hidden { get; init; }

        /// <summary>
        /// True: <see cref="OnEnter"/> and <see cref="OnTick"/> only take an entity that has a walk under way. With <see cref="OnlyCasting"/>
        /// too: one that is walking or casting. Default false.
        /// </summary>
        public bool OnlyMoving { get; init; }

        /// <summary>True: <see cref="OnEnter"/> and <see cref="OnTick"/> only take an entity that has a cast with a cast time running. Default false.</summary>
        public bool OnlyCasting { get; init; }

        /// <summary>
        /// Run on an entity of <see cref="Side"/> when it enters the armed zone, or is inside when it arms: once per stay (leaving and coming
        /// back fires again). With <see cref="OnlyMoving"/> / <see cref="OnlyCasting"/>: the first time during a stay that it walks or casts.
        /// </summary>
        public IReadOnlyList<EffectDef> OnEnter { get; init; } = Empty.List<EffectDef>();

        /// <summary>Run on every entity of <see cref="Side"/> inside the armed zone each <see cref="TickIntervalMs"/>.</summary>
        public IReadOnlyList<EffectDef> OnTick { get; init; } = Empty.List<EffectDef>();

        /// <summary>
        /// Run once, when the zone's time is up, on every entity of <see cref="Side"/> inside it, as an <c>area</c> of its radius would (by
        /// distance from its cell, then entity id). Not when it ends any other way. A zone with only this list is a delayed blast.
        /// </summary>
        public IReadOnlyList<EffectDef> OnExpire { get; init; } = Empty.List<EffectDef>();

        /// <summary>What shows the zone (<c>vfx.*</c>), for whoever may see it. Optional.</summary>
        public string? VfxAssetKey { get; init; }
    }

    /// <summary>
    /// <c>chain</c> (T-1008): runs <see cref="Effects"/> on the target, then <em>jumps</em> up to <see cref="Jumps"/> times: each time to the
    /// nearest living entity of the first target's side within <see cref="Range"/> cells of the entity hit last that this chain has not hit
    /// yet (ties: the lowest entity id), in line of sight of it, never a player standing in a safe zone for a hostile chain. It ends early
    /// when there is nobody to jump to. Each jump multiplies the damage of the effects by <see cref="Falloff"/>.
    /// </summary>
    public sealed record ChainEffect : EffectDef
    {
        /// <inheritdoc />
        public override string Type => EffectTypes.Chain;

        /// <summary>How many times it jumps after the first target, at most. At least 1.</summary>
        public int Jumps { get; init; } = 1;

        /// <summary>How far a jump reaches from the entity hit last, in cells (Chebyshev). At least 1.</summary>
        public int Range { get; init; }

        /// <summary>
        /// What each jump multiplies the chain's damage by, as a formula (caster variables, the entity jumped to as <c>t_</c> variables,
        /// <c>level</c>): the first target takes the full damage, the second that times the falloff, the third times the falloff again. Default
        /// <c>"1"</c> (no falloff). Below 0 counts as 0; a constant below 0 is a load error. Only <c>damage</c> is scaled, a fixed
        /// <c>amount</c> included.
        /// </summary>
        [Formula]
        public string Falloff { get; init; } = "1";

        /// <summary>Run on each entity the chain reaches, all of them on one entity before the jump to the next.</summary>
        public IReadOnlyList<EffectDef> Effects { get; init; } = Empty.List<EffectDef>();
    }

    /// <summary>
    /// <c>random</c> (T-1008): picks exactly one of <see cref="Choices"/> by weight, with the instance's random source (one draw), and runs
    /// its effects where the <c>random</c> stands: on the same target, with the same caster and level.
    /// </summary>
    public sealed record RandomEffect : EffectDef
    {
        /// <inheritdoc />
        public override string Type => EffectTypes.Random;

        /// <summary>What it picks from: at least two.</summary>
        public IReadOnlyList<RandomChoiceDef> Choices { get; init; } = Empty.List<RandomChoiceDef>();
    }

    /// <summary>One choice of a <see cref="RandomEffect"/>: it is picked with the probability its <see cref="Weight"/> has in the sum of all weights.</summary>
    public sealed record RandomChoiceDef
    {
        /// <summary>A whole number from 1 to 1000000. Default 1.</summary>
        public int Weight { get; init; } = 1;

        /// <summary>Run when this choice is picked. May be empty: a choice where nothing happens.</summary>
        public IReadOnlyList<EffectDef> Effects { get; init; } = Empty.List<EffectDef>();
    }
}
