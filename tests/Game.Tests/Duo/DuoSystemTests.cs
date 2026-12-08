using Game.Server.World;
using Game.Server.World.Combat;
using Game.Server.World.Duo;
using Game.Server.World.Effects;
using Game.Server.World.Quests;
using Game.Shared.Definitions;
using Game.Shared.Effects;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.Server;

namespace Game.Tests.Duo;

/// <summary>
/// T-1019 on the tick, through the real combat system: affinity from a kill the two shared (once a kill, only when both are near and alive), the live events'
/// bonus carried with it, the check-in, every refusal of the teleport and the teleport itself (on the map and to another map the caster has reached), the revive
/// on the dead partner only, the shared-EXP status held and let go by distance with its EXP, the maps a player reached, and the <c>revive</c> effect by itself.
/// The numbers are <see cref="DuoTestKit.Rules"/>: range 5, levels at 0, 10, 30 and 40 (status, teleport, revive at 2, 3 and 4).
/// </summary>
public sealed class DuoSystemTests
{
    private const string OtherMapId = "map.other";
    private const long Bond = 7;

    private static readonly MonsterDef Mob = TestCombat.Monster("monster.t_duo", maxHp: 1, def: 0, baseExp: 100, jobExp: 40);
    private static readonly MonsterDef Tough = TestCombat.Monster("monster.t_duo_tough", maxHp: 1_000_000, def: 0, baseExp: 100, jobExp: 40, aspd: 0.001);

    private static MapGrid OtherMap() => MapGrid.Create(new MapGridFile
    {
        MapId = OtherMapId, Width = 8, Height = 8, Cells = Convert.ToBase64String(Enumerable.Repeat(CellFlagBits.Walkable, 64).ToArray()), Spawns = [],
    });

    private sealed class Field
    {
        public readonly DuoRoster Roster = new();
        public readonly CombatRig Rig;
        private readonly Dictionary<EntityId, Guid> _keys = new();

        public Field(bool otherMap = false)
        {
            Rig = new CombatRig(TestCombat.Open(60, 8), [Mob, Tough], duos: Roster, duo: DuoTestKit.Content, moreMaps: otherMap ? [OtherMap()] : null);
            Rig.Ticks();
        }

        public MapInstance Other => Rig.World.Instances.First(i => i.MapId == OtherMapId);

        public EntityId Player(int x, int y = 4, string? map = null)
        {
            var sheet = TestCombat.PlayerSheet(maxHp: 1000, hpRegen: 0, spRegen: 0);
            sheet.Modifiers.Add("test", DerivedStats.Atk, ModifierOp.Override, 1000);
            sheet.Modifiers.Add("test", DerivedStats.Hit, ModifierOp.Override, 1000);
            sheet.Modifiers.Add("test", DerivedStats.Crit, ModifierOp.Override, 0);
            EntityId id;
            if (map is null)
            {
                id = Rig.AddPlayer(new GridCell(x, y), sheet);
                Rig.Ticks();
            }
            else
            {
                id = Rig.World.Spawn(EntityKind.Player, map, new GridCell(x, y), Directions.S, e => e.Stats = sheet);
                Other.Tick();
            }
            _keys[id] = Guid.NewGuid();
            return id;
        }

        public Guid KeyOf(EntityId id) => _keys[id];

        public EntityId Monster(int x, MonsterDef? def = null)
        {
            var id = Rig.AddMonster(def ?? Mob, new GridCell(x, 4));
            Rig.Ticks();
            return id;
        }

        /// <summary>The two are bonded at <paramref name="level"/>, as the duo service would write it.</summary>
        public void Bonded(EntityId a, EntityId b, int level = 1, long bond = Bond)
        {
            Roster.Set(a, new DuoView(bond, _keys[a], b, level));
            Roster.Set(b, new DuoView(bond, _keys[b], a, level));
        }

        /// <summary>One landed hit by <paramref name="who"/> (a miss is tried again).</summary>
        public void Hit(EntityId who, EntityId monster)
        {
            while (true)
            {
                var before = Rig.Of<DamageDealt>().Count;
                Rig.Request(who, monster, range: 60);
                Rig.Ticks(2);
                if (Rig.Of<DamageDealt>().Skip(before).Single().Result != HitResults.Miss) return;
            }
        }

        public List<DuoEarned> Earned()
        {
            var list = new List<DuoEarned>();
            while (Roster.TryTakeEarned(out var earned)) list.Add(earned);
            return list;
        }

        public void Move(EntityId id, int x, int y = 4) => Rig.Get(id).Cell = new GridCell(x, y);

        /// <summary>Dead where it stands, as a killing hit leaves a player.</summary>
        public void Fall(EntityId id)
        {
            var entity = Rig.Get(id);
            entity.Vitals!.Hp = 0;
            entity.Dead = true;
        }

        public DuoRefused Refusal(IIntent intent)
        {
            var before = Rig.Of<DuoRefused>().Count;
            Rig.Send(intent);
            Rig.Ticks(2);
            var refusals = Rig.Of<DuoRefused>().Skip(before).ToList();
            refusals.Count.ShouldBe(1, "one refusal for " + intent);
            return refusals[0];
        }

        public bool Has(EntityId id, string status) => Rig.Get(id).Statuses?.Find(status) is not null;
    }

    // ---- affinity from kills ----

    [Fact]
    public void A_kill_with_both_near_earns_the_bonds_points_once_whoever_was_credited()
    {
        var field = new Field();
        var a = field.Player(9);
        var b = field.Player(13);
        field.Bonded(a, b);

        field.Hit(a, field.Monster(10));
        field.Earned().ShouldBe([new DuoEarned(Bond, 0, 2, 0, false, a)], "per_kill is 2; the game day is 0 without a calendar, the bonus 0 without an event");

        // Both hit the same monster: one kill, one earning.
        var tough = field.Monster(11, Tough);
        field.Hit(a, tough);
        field.Hit(b, tough);
        field.Rig.Get(tough).Vitals!.Hp = 1;
        field.Hit(b, tough);
        field.Rig.Of<MonsterKilled>().Last().Credited.ShouldBe([a, b], ignoreOrder: true);
        field.Earned().Count.ShouldBe(1);
    }

    [Fact]
    public void A_kill_earns_nothing_when_the_partner_is_far_dead_elsewhere_or_there_is_no_bond()
    {
        var field = new Field(otherMap: true);
        var a = field.Player(9);
        var b = field.Player(16);   // 6 cells from the death cell: the range is 5
        var loner = field.Player(8);
        field.Bonded(a, b);

        field.Hit(a, field.Monster(10));
        field.Earned().ShouldBeEmpty("the partner is too far from the kill");
        field.Move(b, 15);
        field.Hit(a, field.Monster(10));
        field.Earned().Count.ShouldBe(1, "five cells is near");

        field.Fall(b);
        field.Hit(a, field.Monster(10));
        field.Earned().ShouldBeEmpty("a dead partner shares nothing");

        field.Hit(loner, field.Monster(10));
        field.Earned().ShouldBeEmpty("no bond, no affinity");

        var away = field.Player(2, 2, OtherMapId);
        field.Bonded(a, away, bond: 8);
        field.Hit(a, field.Monster(10));
        field.Earned().ShouldBeEmpty("the partner is on another map");
        field.Roster.Set(a, new DuoView(8, field.KeyOf(a), null, 1));   // the partner does not play
        field.Hit(a, field.Monster(10));
        field.Earned().ShouldBeEmpty();
    }

    [Fact]
    public void A_live_events_affinity_bonus_goes_with_the_points()
    {
        var field = new Field();
        var a = field.Player(9);
        var b = field.Player(11);
        field.Bonded(a, b);
        var surge = new LiveEventDef { Id = "event.t_surge", ScheduleId = "schedule.t", Name = "Surge", Bonuses = [new LiveEventBonusDef { Kind = BonusKinds.Affinity, Percent = 50 }] };
        field.Rig.Instance.BonusState.Set([surge], 100);
        field.Rig.Instance.Bonuses.Percent(BonusKinds.Affinity).ShouldBe(50);

        field.Hit(a, field.Monster(10));
        field.Earned().ShouldBe([new DuoEarned(Bond, 0, 2, 50, false, a)]);
        field.Rig.Send(new DuoCheckIn(b));
        field.Rig.Ticks(2);
        field.Earned().ShouldBe([new DuoEarned(Bond, 0, 0, 50, true, b)]);
    }

    // ---- the check-in ----

    [Fact]
    public void A_check_in_needs_the_two_alive_and_near_and_counts_for_both()
    {
        var field = new Field();
        var a = field.Player(9);
        var b = field.Player(15);   // 6 apart
        var loner = field.Player(30);

        field.Refusal(new DuoCheckIn(loner)).ShouldBe(new DuoRefused(loner, MessageTypes.DuoCheckIn, DuoReasons.NotBonded));
        field.Bonded(a, b);
        field.Refusal(new DuoCheckIn(a)).Reason.ShouldBe(DuoReasons.TooFar);
        field.Rig.Of<DuoCheckedIn>().ShouldBeEmpty();

        field.Move(b, 14);
        field.Rig.Send(new DuoCheckIn(a));
        field.Rig.Ticks(2);
        field.Rig.Of<DuoCheckedIn>().ShouldBe([new DuoCheckedIn(a, b)]);
        field.Earned().ShouldBe([new DuoEarned(Bond, 0, 0, 0, true, a)], "the service gives the day's first its points");

        field.Fall(b);
        field.Refusal(new DuoCheckIn(a)).Reason.ShouldBe(DuoReasons.Dead);
        field.Refusal(new DuoCheckIn(b)).Reason.ShouldBe(DuoReasons.Dead, "a dead player's check-in is answered, not dropped");
        field.Roster.Set(a, new DuoView(Bond, field.KeyOf(a), null, 1));
        field.Refusal(new DuoCheckIn(a)).Reason.ShouldBe(DuoReasons.PartnerAway);
        field.Rig.Of<DuoCheckedIn>().Count.ShouldBe(1);
    }

    // ---- the teleport ----

    [Fact]
    public void The_teleport_takes_the_caster_to_its_partners_cell_and_then_waits_out_its_cooldown()
    {
        var field = new Field();
        var a = field.Player(9);
        var b = field.Player(40, 6);
        field.Bonded(a, b, level: 2);
        field.Refusal(new DuoTeleport(a)).Reason.ShouldBe(DuoReasons.Locked, "the teleport is level 3's");

        field.Bonded(a, b, level: 3);
        field.Rig.Send(new DuoTeleport(a));
        field.Rig.Ticks(2);
        field.Rig.Of<DuoRefused>().Count.ShouldBe(1);
        field.Rig.Get(a).Cell.ShouldBe(new GridCell(40, 6));
        field.Rig.Of<Teleported>().ShouldBe([new Teleported(a, field.Rig.Instance.MapId, new GridCell(40, 6))]);
        field.Roster.ReadyAt(field.KeyOf(a), DuoUnlocks.Teleport).ShouldBe(field.Rig.Clock.NowMilliseconds + 5_000);
        field.Roster.TryTakeTouched(out var touched).ShouldBeTrue();
        touched.ShouldBe(a);

        field.Refusal(new DuoTeleport(a)).ShouldBe(new DuoRefused(a, MessageTypes.DuoTeleport, DuoReasons.OnCooldown, 5_000));
        field.Rig.Clock.Advance(4_999);
        field.Refusal(new DuoTeleport(a)).RetryMs.ShouldBe(1);
        field.Rig.Clock.Advance(1);
        field.Refusal(new DuoTeleport(a)).Reason.ShouldBe(DuoReasons.AlreadyThere, "the cooldown is over; the two stand on one cell");

        // The cooldown is the character's, not the bond's side or the entity's: the partner has its own.
        field.Move(a, 9, 4);
        field.Rig.Send(new DuoTeleport(b));
        field.Rig.Ticks(2);
        field.Rig.Get(b).Cell.ShouldBe(new GridCell(9, 4));
    }

    [Fact]
    public void The_teleport_is_refused_in_combat_while_dead_without_a_bond_and_without_a_partner_who_plays()
    {
        var field = new Field();
        var a = field.Player(9);
        var b = field.Player(40);
        field.Refusal(new DuoTeleport(a)).Reason.ShouldBe(DuoReasons.NotBonded);
        field.Bonded(a, b, level: 3);

        field.Rig.Get(a).InCombatUntilMs = field.Rig.Now + 1_000;
        field.Refusal(new DuoTeleport(a)).Reason.ShouldBe(DuoReasons.InCombat);
        field.Rig.Get(a).InCombatUntilMs = 0;

        field.Fall(a);
        field.Refusal(new DuoTeleport(a)).Reason.ShouldBe(DuoReasons.Dead);
        field.Rig.Get(a).Dead = false;

        field.Roster.Set(a, new DuoView(Bond, field.KeyOf(a), null, 3));
        field.Refusal(new DuoTeleport(a)).Reason.ShouldBe(DuoReasons.PartnerAway);
        field.Rig.Get(a).Cell.ShouldBe(new GridCell(9, 4), "nothing moved it");
        field.Roster.ReadyAt(field.KeyOf(a), DuoUnlocks.Teleport).ShouldBe(0, "a refused teleport starts no cooldown");

        // To a dead partner it goes: that is how the revive gets there.
        field.Bonded(a, b, level: 3);
        field.Fall(b);
        field.Rig.Send(new DuoTeleport(a));
        field.Rig.Ticks(2);
        field.Rig.Get(a).Cell.ShouldBe(new GridCell(40, 4));
    }

    [Fact]
    public void The_teleport_reaches_another_map_only_when_the_caster_has_been_there()
    {
        var field = new Field(otherMap: true);
        var a = field.Player(9);
        var b = field.Player(3, 5, OtherMapId);
        field.Bonded(a, b, level: 3);
        field.Other.Tick();   // b's instance says where b is
        field.Roster.StatusOf(b).ShouldBe(new DuoStatus(OtherMapId, new GridCell(3, 5), false));
        field.Rig.Ticks();
        field.Rig.Progressions.TryGet(a, out var state).ShouldBeTrue();
        state.ReachedMaps.ShouldBe([field.Rig.Instance.MapId], "the map a player stands on is one it has reached");

        field.Refusal(new DuoTeleport(a)).Reason.ShouldBe(DuoReasons.UnreachedMap);
        field.Rig.Has(a).ShouldBeTrue();

        state.ReachedMaps.Add(OtherMapId);   // it walked there once
        field.Rig.Send(new DuoTeleport(a));
        field.Rig.Ticks(2);
        field.Rig.Has(a).ShouldBeFalse("it left this map");
        field.Rig.World.LocationOf(a).ShouldBe(OtherMapId);
        field.Other.Tick();
        field.Other.TryGetEntity(a, out var arrived).ShouldBeTrue();
        arrived.Cell.ShouldBe(new GridCell(3, 5));
    }

    // ---- the revive ----

    [Fact]
    public void The_revive_brings_the_dead_partner_back_where_it_lies_and_nobody_else()
    {
        var field = new Field();
        var a = field.Player(9);
        var b = field.Player(13);       // 4 away: the skill reaches 3
        var bystander = field.Player(10);
        field.Bonded(a, b, level: 3);
        field.Refusal(new DuoRevive(a)).Reason.ShouldBe(DuoReasons.Locked, "the revive is level 4's");
        field.Bonded(a, b, level: 4);
        field.Refusal(new DuoRevive(a)).Reason.ShouldBe(DuoReasons.NotDead);

        field.Fall(b);
        field.Fall(bystander);
        field.Refusal(new DuoRevive(a)).Reason.ShouldBe(DuoReasons.TooFar);
        field.Move(a, 10);
        field.Rig.Send(new DuoRevive(a));
        field.Rig.Ticks(1);
        field.Rig.Of<DuoSkillRequested>().ShouldBe([new DuoSkillRequested(a, b, DuoTestKit.ReviveSkill)]);
        field.Rig.Ticks(3);

        var revived = field.Rig.Get(b);
        (revived.Dead, revived.Vitals!.Hp, revived.Cell).ShouldBe((false, 300, new GridCell(13, 4)), "30% of 1000 max HP, where it lay");
        field.Rig.Of<PlayerRespawned>().ShouldBe([new PlayerRespawned(b, field.Rig.Instance.MapId, new GridCell(13, 4), 300)]);
        field.Rig.Of<SkillUsed>().Single().ShouldBe(new SkillUsed(a, DuoTestKit.ReviveSkill, 1, b, null));
        field.Rig.Get(bystander).Dead.ShouldBeTrue("the revive is for the partner only");

        field.Refusal(new DuoRevive(a)).ShouldBe(new DuoRefused(a, MessageTypes.DuoRevive, DuoReasons.OnCooldown, 7_000));
        field.Fall(a);
        field.Refusal(new DuoRevive(a)).Reason.ShouldBe(DuoReasons.OnCooldown, "the cooldown is said first");
        field.Rig.Clock.Advance(7_000);
        field.Refusal(new DuoRevive(a)).Reason.ShouldBe(DuoReasons.Dead, "the dead revive nobody");
    }

    [Fact]
    public void The_revive_effect_does_nothing_to_the_living_and_to_monsters()
    {
        var field = new Field();
        var a = field.Player(9);
        var b = field.Player(10);
        var monster = field.Monster(11, Tough);
        var revive = CompiledEffect.CompileList([new ReviveEffect { HpPercent = 50 }]);
        EffectActor Actor()
        {
            var e = field.Rig.Get(a);
            return new EffectActor(a.Value, e.Stats!, e.Cell, e.Facing, e.Dead, e.OnPlayerSide);
        }

        field.Rig.Get(b).Vitals!.Hp = 10;
        field.Rig.Combat.Runner!.Run(revive, Actor(), b.Value, null, 1);
        field.Rig.Get(b).Vitals!.Hp.ShouldBe(10, "alive: not a heal");
        field.Rig.Get(monster).Dead = true;
        field.Rig.Combat.Runner.Run(revive, Actor(), monster.Value, null, 1);
        field.Rig.Get(monster).Dead.ShouldBeTrue();
        field.Rig.Of<PlayerRespawned>().ShouldBeEmpty();

        field.Fall(b);
        field.Rig.Ticks();   // the runner's host needs a tick's context
        field.Rig.Combat.Runner.Run(revive, Actor(), b.Value, null, 1);
        field.Rig.Ticks(2);
        (field.Rig.Get(b).Dead, field.Rig.Get(b).Vitals!.Hp).ShouldBe((false, 500));
    }

    // ---- the shared-EXP status ----

    [Fact]
    public void The_shared_exp_status_is_on_while_the_two_are_near_and_gives_its_exp()
    {
        var field = new Field();
        var a = field.Player(9);
        var b = field.Player(12);
        field.Bonded(a, b, level: 1);
        field.Rig.Ticks(4);
        field.Has(a, DuoTestKit.Tandem).ShouldBeFalse("level 1 has not unlocked it");

        field.Bonded(a, b, level: 2);
        field.Rig.Ticks(4);
        (field.Has(a, DuoTestKit.Tandem), field.Has(b, DuoTestKit.Tandem)).ShouldBe((true, true));
        field.Rig.Get(a).Statuses!.Find(DuoTestKit.Tandem)!.Held.ShouldBeTrue("no timer: it lasts as long as they are near");
        field.Rig.Get(a).Stats!.Get(DerivedStats.ExpGain).ShouldBe(5);
        field.Rig.Of<StatusApplied>().Count(s => s.StatusId == DuoTestKit.Tandem).ShouldBe(2, "held once each, not again every look");

        field.Hit(a, field.Monster(10));
        var gain = field.Rig.Of<ExpGained>().Single();
        (gain.Player, gain.BaseExp, gain.JobExp).ShouldBe((a, 105L, 42L), "100 and 40, 5% more each");

        field.Move(b, 15);   // 6 apart
        field.Rig.Ticks(4);
        (field.Has(a, DuoTestKit.Tandem), field.Has(b, DuoTestKit.Tandem)).ShouldBe((false, false));
        field.Rig.Of<StatusRemoved>().Where(s => s.StatusId == DuoTestKit.Tandem).Select(s => s.Reason).ShouldBe([StatusEndReasons.AuraEnded, StatusEndReasons.AuraEnded]);
        field.Rig.Get(a).Stats!.Get(DerivedStats.ExpGain).ShouldBe(0);
        field.Hit(a, field.Monster(10));
        field.Rig.Of<ExpGained>().Last().BaseExp.ShouldBe(100);

        field.Move(b, 12);
        field.Rig.Ticks(4);
        field.Has(a, DuoTestKit.Tandem).ShouldBeTrue("near again");
    }

    [Fact]
    public void The_shared_exp_status_ends_with_the_bond_and_with_a_death()
    {
        var field = new Field();
        var a = field.Player(9);
        var b = field.Player(12);
        field.Bonded(a, b, level: 2);
        field.Rig.Ticks(4);
        field.Has(a, DuoTestKit.Tandem).ShouldBeTrue();

        field.Fall(b);
        field.Rig.Ticks(4);
        field.Has(a, DuoTestKit.Tandem).ShouldBeFalse("the partner fell");
        field.Rig.Get(b).Dead = false;
        field.Rig.Get(b).Vitals!.Hp = 10;
        field.Rig.Ticks(4);
        field.Has(a, DuoTestKit.Tandem).ShouldBeTrue();

        field.Roster.Remove(a);   // Break Bond
        field.Roster.Remove(b);
        field.Rig.Ticks(4);
        (field.Has(a, DuoTestKit.Tandem), field.Has(b, DuoTestKit.Tandem)).ShouldBe((false, false));
    }

    [Fact]
    public void A_tick_with_nobody_bonded_asks_nothing_of_anybody()
    {
        var field = new Field();
        field.Player(9);
        field.Player(10);
        field.Rig.Ticks(20);
        field.Rig.Of<Game.Server.World.Auras.AuraCovered>().ShouldBeEmpty();
        field.Rig.Of<DuoRefused>().ShouldBeEmpty();
        field.Earned().ShouldBeEmpty();
        field.Roster.Any.ShouldBeFalse();
    }
}
