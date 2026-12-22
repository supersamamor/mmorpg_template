using System.Collections.Generic;
using Game.Shared.Combat;
using Game.Shared.Definitions;
using Game.Shared.Stats;
using Game.Shared.World;

namespace Game.Shared.Effects
{
    /// <summary>
    /// What the <see cref="EffectRunner"/> knows of one entity: the numbers its formulas and the resolver read, and where it stands. A plain copy;
    /// <see cref="Stats"/> is the entity's live sheet. Statuses keep the copy of their applier as their source, so a caster that has left still
    /// has numbers for the ticks: an <c>on_tick</c> formula sees the applier's cell, <c>hp_percent</c> and <c>carried_weight</c> as they were when
    /// it applied the status.
    /// </summary>
    public readonly struct EffectActor
    {
        /// <summary>Creates an actor.</summary>
        public EffectActor(long id, StatSheet stats, GridCell cell, string facing, bool dead, bool player, string? attackElement = null,
            string? defenseElement = null, string? race = null, string? size = null, int weaponAtk = 0, int refine = 0,
            double hpPercent = AttackContext.FullHpPercent, int carriedWeight = 0, int hitRadius = 0, int team = 0)
        {
            Team = team < 0 ? 0 : team;
            HitRadius = hitRadius < 0 ? 0 : hitRadius;
            HpPercent = hpPercent;
            CarriedWeight = carriedWeight;
            Id = id;
            Stats = stats;
            Cell = cell;
            Facing = facing;
            Dead = dead;
            Player = player;
            AttackElement = attackElement;
            DefenseElement = defenseElement;
            Race = race;
            Size = size;
            WeaponAtk = weaponAtk;
            Refine = refine;
        }

        /// <summary>The entity id (the server's <c>EntityId</c> value).</summary>
        public long Id { get; }

        /// <summary>Its stat sheet (caster variables, or <c>t_</c> target variables).</summary>
        public StatSheet Stats { get; }

        /// <summary>Where it stands.</summary>
        public GridCell Cell { get; }

        /// <summary>
        /// Its body's radius in cells (T-1043: <c>MonsterDef.hit_radius</c>; 0 for a player): the distance between two actors is counted between
        /// their bodies' edges (<see cref="DistanceTo"/>).
        /// </summary>
        public int HitRadius { get; }

        /// <summary>The distance to <paramref name="other"/> in cells, edge to edge (<c>GridDistance.Reach</c>): the formula variable <c>distance</c> and what a status's range is compared with.</summary>
        public int DistanceTo(in EffectActor other) => GridDistance.Reach(Cell, HitRadius, other.Cell, other.HitRadius);

        /// <summary>
        /// Its facing (a <c>Directions</c> term): the push direction of a knockback from its own cell, and what "behind" and "away" mean for a
        /// teleport with a mode that has no other cell to go by (T-1005).
        /// </summary>
        public string Facing { get; }

        /// <summary>Dead: entity effects skip it.</summary>
        public bool Dead { get; }

        /// <summary>A player (the side of the friendly / hostile filter: players and monsters are enemies in v1).</summary>
        public bool Player { get; }

        /// <summary>Its team on a map where teams fight (T-1026): 1 or 2; 0 everywhere else, and for the monsters' side.</summary>
        public int Team { get; }

        /// <summary>
        /// The side the friendly / hostile filter compares (T-1026): 0 for the monsters' side; for the players' side 1 plus <see cref="Team"/>, so players
        /// with no team are one side and two teams are two.
        /// </summary>
        public int Side => Player ? 1 + Team : 0;

        /// <summary>Its own attack element (weapon or monster element), null for neutral.</summary>
        public string? AttackElement { get; }

        /// <summary>Its defending element (monsters), null for neutral.</summary>
        public string? DefenseElement { get; }

        /// <summary>Its race (monsters), for damage modifiers.</summary>
        public string? Race { get; }

        /// <summary>Its size (monsters), for damage modifiers.</summary>
        public string? Size { get; }

        /// <summary>The formula variable <c>weapon_atk</c>.</summary>
        public int WeaponAtk { get; }

        /// <summary>The formula variable <c>refine</c>.</summary>
        public int Refine { get; }

        /// <summary>The formula variable <c>hp_percent</c> (as a target: <c>t_hp_percent</c>): its HP as a percent of its maximum, 0–100.</summary>
        public double HpPercent { get; }

        /// <summary>The formula variable <c>carried_weight</c>: what a player carries, 0 for everything else.</summary>
        public int CarriedWeight { get; }

        /// <summary>True for a filled actor (a default one has no sheet).</summary>
        public bool IsSet => Stats != null;
    }

    /// <summary>
    /// What the damage intake (<see cref="EffectRunner.TakeDamage"/>, T-1002) made of one resolved hit on one bearer: what reaches its HP, and what
    /// its statuses did with the rest. A value type: the intake allocates nothing.
    /// </summary>
    public readonly struct DamageIntake
    {
        /// <summary>An intake result.</summary>
        public DamageIntake(int damage, int absorbed = 0, int redirected = 0, bool immune = false, ActiveStatus? prevented = null)
        {
            Damage = damage;
            Absorbed = absorbed;
            Redirected = redirected;
            Immune = immune;
            Prevented = prevented;
        }

        /// <summary>The damage that reaches the bearer's HP (the resolver's damage when no status acted).</summary>
        public int Damage { get; }

        /// <summary>What <c>absorb</c> pools soaked.</summary>
        public int Absorbed { get; }

        /// <summary>What <c>redirect</c> statuses sent to their appliers.</summary>
        public int Redirected { get; }

        /// <summary>An <c>immune</c> status took all of it.</summary>
        public bool Immune { get; }

        /// <summary>
        /// The status whose <c>on_lethal</c> keeps the bearer at 1 HP (<see cref="Damage"/> is already lowered to its HP minus 1 and the cooldown
        /// started), or null. The caller applies the HP, then calls <see cref="EffectRunner.RunLethal"/>.
        /// </summary>
        public ActiveStatus? Prevented { get; }
    }

    /// <summary>
    /// The world an <see cref="EffectRunner"/> acts on (the server's map instance, or a tool's duel). The runner decides every number; the world
    /// applies the outcome and raises its events (hard rule 7: the effects never call other systems; the world publishes, they listen).
    /// </summary>
    public interface IEffectWorld
    {
        /// <summary>Simulated time now, in ms (the instance's tick clock).</summary>
        long NowMs { get; }

        /// <summary>The logic grid for forced moves, or null where there is no geometry (a duel): knockback, pull and a teleport with a mode then do nothing.</summary>
        MapGrid? Grid { get; }

        /// <summary>The entity <paramref name="id"/> if it is in this world and can be affected (has stats).</summary>
        bool TryGetActor(long id, out EffectActor actor);

        /// <summary>The entity's statuses; created when <paramref name="create"/> and it has none. Null when it cannot have any.</summary>
        StatusSet? StatusesOf(long id, bool create);

        /// <summary>
        /// Fills <paramref name="into"/> (cleared first) with the living entities an <c>area</c> of <paramref name="radius"/> cells (Chebyshev)
        /// around <paramref name="center"/> affects for <paramref name="caster"/>: its side (<paramref name="friendly"/>, the caster included) or the
        /// other side, ordered by distance from the center, then entity id.
        /// </summary>
        void CollectArea(in EffectActor caster, GridCell center, int radius, bool friendly, List<long> into);

        /// <summary>
        /// A <c>damage</c> effect landed (or missed) on <paramref name="target"/>: pass it through the damage intake
        /// (<see cref="EffectRunner.TakeDamage"/>), change HP, raise <c>DamageDealt</c>, end the statuses that break on damage
        /// (<see cref="EffectRunner.BreakOnDamage"/>, T-1003: only when HP was lost and the target lives), handle a death, then the reactions
        /// (<see cref="EffectRunner.RunLethal"/>, <see cref="EffectRunner.RunStruck"/>). Returns the HP <paramref name="target"/> lost to it
        /// (0 for a miss, for a hit its statuses took whole, and for a target that is not here): what <c>leech_hp</c> / <c>leech_sp</c> take a share of.
        /// </summary>
        int Damage(in EffectActor caster, long target, AttackResult result, bool fromStatus);

        /// <summary>
        /// A <c>revive</c> by <paramref name="caster"/> on <paramref name="target"/>, a dead player (T-1019): it lives again on the cell it lies on
        /// with <paramref name="hpPercent"/> (1 to 100) of its max HP, at least 1 HP; raise <c>PlayerRespawned</c>. A world without death does nothing.
        /// </summary>
        void Revive(long caster, long target, int hpPercent);

        /// <summary>
        /// An <c>interrupt</c> by <paramref name="caster"/> on <paramref name="target"/> (T-1003): end the target's running cast with the cast
        /// result <c>interrupted</c> and raise <c>SkillInterrupted</c>; nothing when it is not casting. A world without casts does nothing.
        /// </summary>
        void Interrupt(long caster, long target);

        /// <summary>
        /// A <c>taunt</c> by <paramref name="caster"/> on <paramref name="target"/> for <paramref name="durationMs"/> (at least 1) of simulated
        /// time (T-1004): a monster of the other side fights the caster for that long, unless it resists; nothing for any other target. A world
        /// where nobody chooses a target (a duel) does nothing.
        /// </summary>
        void Taunt(long caster, long target, long durationMs);

        /// <summary>
        /// A <c>reduce_cooldown</c> by <paramref name="caster"/> on <paramref name="target"/> (T-1006): shorten the running cooldown of
        /// <paramref name="skillId"/> (null: of every skill of the target) by <paramref name="percent"/> (0–100) of the time left, then by
        /// <paramref name="ms"/>, never below 0, and raise <c>SkillCooldownStarted</c> with the time now left for each cooldown that changed.
        /// Nothing for a target without skill cooldowns here (a monster, a duel).
        /// </summary>
        void ReduceCooldown(long caster, long target, string? skillId, long ms, double percent);

        /// <summary>The current HP of <paramref name="id"/> (0 when it is dead or not here): the damage intake asks it to see whether damage would kill (T-1002).</summary>
        int HpOf(long id);

        /// <summary>
        /// A <c>redirect</c> status on <paramref name="bearer"/> sends <paramref name="amount"/> (above 0) of the damage <paramref name="attacker"/>
        /// dealt it to <paramref name="protector"/>, the status's applier (T-1002): raise <c>DamageRedirected</c> and land it there through the
        /// damage intake with <c>redirected</c> set (<see cref="EffectRunner.TakeDamage"/>). False when the protector may not take it here (a
        /// player in a safe zone): the bearer then keeps that damage.
        /// </summary>
        bool Redirect(long attacker, long bearer, long protector, ActiveStatus status, int amount, bool fromStatus);

        /// <summary>The <c>absorb</c> pool of <paramref name="status"/> on <paramref name="bearer"/> soaked <paramref name="amount"/> (above 0): raise <c>DamageAbsorbed</c> (T-1002).</summary>
        void Absorbed(long attacker, long bearer, ActiveStatus status, int amount);

        /// <summary>
        /// Damage by <paramref name="attacker"/> would have killed <paramref name="bearer"/>; the <c>on_lethal</c> of <paramref name="status"/> kept it
        /// at 1 HP and is ready again at <paramref name="readyAtMs"/>: raise <c>DeathPrevented</c> (T-1002). Its effects run right after.
        /// </summary>
        void DeathPrevented(long attacker, long bearer, ActiveStatus status, long readyAtMs);

        /// <summary>A <c>heal</c> of <paramref name="amount"/> (≥ 0): restore HP up to max, raise <c>HpRestored</c>.</summary>
        void Heal(long caster, long target, int amount);

        /// <summary>A <c>restore_sp</c> of <paramref name="amount"/> (≥ 0): restore SP up to max, raise <c>SpRestored</c>.</summary>
        void RestoreSp(long caster, long target, int amount);

        /// <summary>A status started, stacked or was refreshed on <paramref name="target"/>: raise <c>StatusApplied</c>.</summary>
        void StatusStarted(long caster, long target, ActiveStatus status, StatusChange change);

        /// <summary>A status ended: <paramref name="reason"/> null when it ran out (<c>StatusExpired</c>), else a <c>StatusEndReasons</c> term.</summary>
        void StatusEnded(long target, ActiveStatus status, string? reason);

        /// <summary>
        /// A <c>knockback</c> moves <paramref name="target"/> from <paramref name="from"/> to <paramref name="to"/>: raise <c>KnockedBack</c>. The
        /// world may refuse it (a monster that is <c>immovable</c>, a player in a safe zone moved by the other side; T-1005).
        /// </summary>
        void Knockback(long caster, long target, GridCell from, GridCell to);

        /// <summary>
        /// A <c>pull</c> (T-1005) moves <paramref name="target"/> from <paramref name="from"/> to <paramref name="to"/>, toward its source: raise
        /// <c>Pulled</c>. The world refuses it where it refuses a knockback.
        /// </summary>
        void Pull(long caster, long target, GridCell from, GridCell to);

        /// <summary>
        /// A <c>teleport</c> with a <c>mode</c> (T-1005) moves its caster from <paramref name="from"/> to the walkable cell <paramref name="to"/>
        /// of the same map: raise <c>Teleported</c>. The caster's own move: it may enter a safe zone.
        /// </summary>
        void Blink(long caster, GridCell from, GridCell to);

        /// <summary>A <c>teleport</c> of its caster without a <c>mode</c>: to its save point, a cell or a random cell.</summary>
        void Teleport(long caster, TeleportEffect effect);

        /// <summary>A <c>summon</c> near <paramref name="near"/>, owned by <paramref name="caster"/>.</summary>
        void Summon(long caster, SummonEffect effect, GridCell near);

        /// <summary>
        /// An <c>open_service</c> (T-1022) of <paramref name="caster"/>: raise <c>ServiceRequested</c> so the dialogue system opens
        /// <paramref name="service"/> (a <c>ServiceIds.BySkill</c> term) for it. A world without services (a duel) does nothing.
        /// </summary>
        void OpenService(long caster, string service);

        /// <summary>A <c>reset_stats</c> on <paramref name="target"/> (always the item's user): reset its allocated stats and refund the points.</summary>
        void ResetStats(long caster, long target);

        /// <summary>A <c>reset_skills</c> on <paramref name="target"/> (always the item's user): reset its learned skills and refund the points.</summary>
        void ResetSkills(long caster, long target);

        /// <summary>
        /// A <c>zone</c> effect of <paramref name="caster"/> ran (T-1008): leave <paramref name="zone"/> on the ground around
        /// <paramref name="center"/> at skill level <paramref name="level"/>, to stay <paramref name="durationMs"/> (at least 1) once armed.
        /// The world keeps it, decides when it acts and calls <see cref="EffectRunner.RunZone"/> / <see cref="EffectRunner.RunZoneArea"/> then.
        /// A world without ground (a duel) does nothing.
        /// </summary>
        void PlaceZone(in EffectActor caster, CompiledZone zone, GridCell center, int level, long durationMs);

        /// <summary>An <c>area</c> ran its children on <paramref name="targets"/> entities.</summary>
        void AreaApplied(long caster, GridCell center, int radius, int targets);
    }
}
