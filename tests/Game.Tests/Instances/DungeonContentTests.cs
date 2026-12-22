using Game.Content.Registry;
using Game.Server.World;
using Game.Server.World.Combat;
using Game.Server.World.Instances;
using Game.Server.World.Monsters;
using Game.Shared.Definitions;
using Game.Shared.Tracks;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.Content;
using Game.Tests.World;

namespace Game.Tests.Instances;

/// <summary>
/// T-1020: the two party dungeons as the real content has them. First as data: both private with the brief's numbers, entered from the office floor's meeting
/// room and the skywalk's east landing, every boss of T-1018's roster in exactly one of them and none left on a shared map, the existing roster's monsters on
/// the way. Then on the server, with the real maps and the real pipeline: a party's instance, every boss changing phase and fighting back inside it, and the
/// last one's death clearing the dungeon and completing the daily task. Then the daily track with its sixth entry.
/// </summary>
public sealed class DungeonContentTests
{
    private const string AfterHours = "map.after_hours_floor", Underpass = "map.dagsa_underpass", Office = "map.office_floor", Skywalk = "map.skywalk";

    /// <summary>Which bosses each dungeon holds, in the order a party meets them, the last one clearing it.</summary>
    private static readonly (string Map, string[] Bosses)[] Dungeons =
    [
        (AfterHours, [Bosses.Trainee, Bosses.Marites, Bosses.Micromanager, Bosses.Karen, Bosses.Email]),
        (Underpass, [Bosses.Revision, Bosses.Leviathan, Bosses.ScopeCreep, Bosses.Dragon]),
    ];

    private static ContentDatabase Db => TestGrids.SampleContent;

    // ---- as data -------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Both_dungeons_are_private_maps_for_five_with_a_lifetime_a_grace_a_clear_rule_a_daily_lockout_and_an_exit()
    {
        Db.Maps.All.Where(m => m.Instance == MapInstanceModes.Party).Select(m => m.Id).ShouldBe([AfterHours, Underpass], ignoreOrder: true);
        // T-1021: the duo trial is a private map of another mode (instance: duo); DungeonQueue/QueueContentTests has its rules.
        Db.Maps.All.Where(m => m.Instance == MapInstanceModes.Duo).Select(m => m.Id).ShouldBe(["map.coffee_break"]);
        // T-1026: the guild war's map is a private map of a third mode (instance: war); War/WarRulesTests has its rules.
        Db.Maps.All.Where(m => m.Instance == MapInstanceModes.War).Select(m => m.Id).ShouldBe(["map.boardroom_floor"]);
        Db.Maps.All.Where(m => m.Instance != MapInstanceModes.Party && m.Instance != MapInstanceModes.Duo && m.Instance != MapInstanceModes.War)
            .ShouldAllBe(m => m.Instance == MapInstanceModes.Shared && m.Exit == null && m.ClearMonsterIds.Count == 0);
        foreach (var (map, bosses) in Dungeons)
        {
            var def = Db.Maps.Get(map);
            (def.MaxPlayers, def.LifetimeSeconds, def.EmptyGraceSeconds, def.ClearedGraceSeconds, def.Lockout).ShouldBe((5, 1800, 120, 60, InstanceLockouts.Daily), map);
            def.ClearMonsterIds.ShouldBe([bosses[^1]], map + ": the last boss clears it");
            def.Name.Length.ShouldBeLessThanOrEqualTo(24, map + ": ADR-005 point 6");
            var rules = InstanceRules.From(def);
            (rules.LifetimeTicks, rules.EmptyGraceTicks, rules.ClearedGraceTicks, rules.DailyLockout).ShouldBe((18_000L, 1_200L, 600L, true));
            Db.Maps.Get(rules.ExitMapId).Instance.ShouldBe(MapInstanceModes.Shared);
            Db.GetGrid(rules.ExitMapId).IsWalkable(rules.ExitCell.X, rules.ExitCell.Y).ShouldBeTrue();
            Db.GetGrid(rules.ExitMapId).Warps.ShouldNotContain(w => w.Cell.Equals(rules.ExitCell), map + ": whoever is put at the exit is not sent straight back in");
        }
        InstanceContent.From(Db).MapIds.ShouldBe([AfterHours, Underpass, "map.coffee_break", "map.boardroom_floor"], ignoreOrder: true);   // T-1021: and the duo trial; T-1026: and the guild war's map
        (Db.Maps.Get(AfterHours).Exit!.MapId, Db.Maps.Get(AfterHours).Exit!.X, Db.Maps.Get(AfterHours).Exit!.Y).ShouldBe((Office, 30, 5));
        (Db.Maps.Get(Underpass).Exit!.MapId, Db.Maps.Get(Underpass).Exit!.X, Db.Maps.Get(Underpass).Exit!.Y).ShouldBe((Skywalk, 58, 13));
    }

    [Fact]
    public void Each_dungeon_is_entered_through_one_door_arrives_in_a_safe_entry_room_and_has_its_way_out_there()
    {
        var doors = new[] { (From: Office, Cell: new GridCell(30, 1), To: AfterHours), (From: Skywalk, Cell: new GridCell(58, 15), To: Underpass) };
        Db.Grids.Values.SelectMany(g => g.Warps.Where(w => Db.Maps.Get(w.TargetMapId).Instance == MapInstanceModes.Party).Select(w => (g.MapId, w.Cell, w.TargetMapId)))
            .ShouldBe(doors.Select(d => (d.From, d.Cell, d.To)), ignoreOrder: true, "one way into each");
        foreach (var door in doors)
        {
            var grid = Db.GetGrid(door.To);
            var def = Db.Maps.Get(door.To);
            var arrival = Db.GetGrid(door.From).Warps.Single(w => w.TargetMapId == door.To).TargetCell;
            arrival.ShouldBe(new GridCell(def.Respawn!.X, def.Respawn.Y), door.To + ": a wipe comes back where the party came in");
            var safe = grid.Zones.Single(z => z.Kind == ZoneKinds.Safe).Area;
            safe.Contains(arrival.X, arrival.Y).ShouldBeTrue();
            var out_ = grid.Warps.ShouldHaveSingleItem();
            safe.Contains(out_.Cell.X, out_.Cell.Y).ShouldBeTrue(door.To + ": the way out is in the entry room");
            (out_.TargetMapId, out_.TargetCell).ShouldBe((def.Exit!.MapId, new GridCell(def.Exit.X, def.Exit.Y)), door.To + ": walking out and being put out end on the same cell");
            grid.Spawns.ShouldAllBe(s => !Overlap(s.Area, safe), door.To + ": nothing spawns in the entry room");
            grid.Npcs.ShouldBeEmpty();
            (grid.Width * grid.Height).ShouldBeLessThanOrEqualTo(Db.Balance.Movement.MaxNodesExpanded);
        }
        // The door on the office floor is at the back of meeting room A, a dead end; the one on the skywalk is a stair head one step off the east landing.
        var floor = Db.GetGrid(Office);
        new[] { new GridCell(29, 1), new GridCell(31, 1), new GridCell(30, 2) }.ShouldAllBe(c => floor.IsWalkable(c.X, c.Y));
        floor.IsWalkable(30, 0).ShouldBeFalse();
        var deck = Db.GetGrid(Skywalk);
        new[] { new GridCell(57, 15), new GridCell(59, 15), new GridCell(58, 16) }.ShouldAllBe(c => !deck.IsWalkable(c.X, c.Y), "open air on its other sides: nobody takes it in passing");
        deck.Zones.ShouldContain(z => z.Kind == ZoneKinds.Safe && z.Area.Contains(58, 14) && z.Area.Contains(58, 13), "it is stepped onto from a safe landing, and the way out arrives on it");
    }

    private static bool Overlap(GridRect a, GridRect b) => a.X < b.X + b.W && b.X < a.X + a.W && a.Y < b.Y + b.H && b.Y < a.Y + a.H;

    [Fact]
    public void Every_boss_of_the_roster_stands_in_exactly_one_dungeon_once_and_none_is_left_on_a_shared_map()
    {
        Dungeons.SelectMany(d => d.Bosses).ShouldBe(Bosses.Roster.Select(r => r.Id), ignoreOrder: true, "all nine, each in one dungeon");
        foreach (var (map, bosses) in Dungeons)
        {
            var grid = Db.GetGrid(map);
            var def = Db.Maps.Get(map);
            var travel = new TravelMap([grid]);
            var respawn = new GridCell(def.Respawn!.X, def.Respawn.Y);
            grid.Spawns.Where(s => Db.Monsters.Get(s.MonsterId).Boss).Select(s => s.MonsterId).ShouldBe(bosses, ignoreOrder: true, map);
            foreach (var boss in bosses)
            {
                var spawn = grid.Spawns.Single(s => s.MonsterId == boss);
                (spawn.Area.W, spawn.Area.H, spawn.Count).ShouldBe((2, 2, 1), boss);
                spawn.RespawnSeconds.ShouldBeGreaterThan(def.LifetimeSeconds, boss + ": a boss is fought once per instance");
                travel.Connected(map, respawn, new GridCell(spawn.Area.X, spawn.Area.Y)).ShouldBeTrue(boss);
                GridDistance.Chebyshev(new GridCell(spawn.Area.X, spawn.Area.Y), respawn).ShouldBeGreaterThanOrEqualTo(8, boss + ": well beyond any aggro range of the entry room");
            }
            foreach (var a in bosses)
                foreach (var b in bosses.Where(b => b != a))
                {
                    var (sa, sb) = (grid.Spawns.Single(s => s.MonsterId == a).Area, grid.Spawns.Single(s => s.MonsterId == b).Area);
                    GridDistance.Chebyshev(new GridCell(sa.X, sa.Y), new GridCell(sb.X, sb.Y)).ShouldBeGreaterThanOrEqualTo(5, a + " and " + b + ": each in a room of its own, beyond the three cells the other sees");
                }
            // Trash from the existing roster leads to them: ordinary monsters that also stand on a shared map, within a few levels of the dungeon's bosses.
            var trash = grid.Spawns.Where(s => !Db.Monsters.Get(s.MonsterId).Boss).ToList();
            trash.Count.ShouldBeGreaterThanOrEqualTo(5, map);
            var elsewhere = Db.Grids.Values.Where(g => Db.Maps.Get(g.MapId).Instance == MapInstanceModes.Shared).SelectMany(g => g.Spawns).Select(s => s.MonsterId).ToHashSet();
            trash.ShouldAllBe(s => elsewhere.Contains(s.MonsterId), map + ": no monster was made for the dungeons");
            var last = Db.Monsters.Get(bosses[^1]).Level;
            trash.ShouldAllBe(s => Db.Monsters.Get(s.MonsterId).Level <= last, map);
        }
        foreach (var grid in Db.Grids.Values.Where(g => Db.Maps.Get(g.MapId).Instance == MapInstanceModes.Shared))
            grid.Spawns.Select(s => s.MonsterId).ShouldNotContain(id => Bosses.Roster.Any(r => r.Id == id), grid.MapId + ": the roster's nine are dungeon bosses now");
        // What stays outside: the December horde on the skywalk's annex, as T-1018 placed it.
        Db.Grids.Values.SelectMany(g => g.Spawns.Where(s => s.MonsterId == Bosses.Inaanak).Select(s => (g.MapId, s.Area, s.Count))).ShouldBe([(Skywalk, Bosses.Annex, 15)]);
    }

    // ---- on the server -------------------------------------------------------------------------------------------------------------------------

    public static IEnumerable<object[]> DungeonMaps => Dungeons.Select(d => new object[] { d.Map });

    [Theory]
    [MemberData(nameof(DungeonMaps))]
    public void A_party_gets_the_dungeon_to_itself_its_bosses_change_phase_and_fight_back_and_the_last_ones_death_clears_it(string map)
    {
        var bosses = Dungeons.Single(d => d.Map == map).Bosses;
        var def = Db.Maps.Get(map);
        var rig = new InstanceRig(Db);
        var entry = Db.Grids.Values.SelectMany(g => g.Warps.Where(w => w.TargetMapId == map).Select(w => (g.MapId, w.Cell, w.TargetCell))).Single();
        var (lead, second) = (rig.Join(new GridCell(def.Exit!.X, def.Exit.Y), entry.MapId), rig.Join(new GridCell(def.Exit.X, def.Exit.Y), entry.MapId));
        rig.Party(1, lead, second);
        rig.Accept(lead, "quest.dtr_dungeon_run");
        rig.Enter(lead, map, entry.TargetCell).ShouldBeNull();
        rig.Enter(second, map, entry.TargetCell).ShouldBeNull();
        var instance = rig.InstanceOf(lead);
        instance.ShouldBeSameAs(rig.InstanceOf(second));
        (instance.Private!.Rules.MapId, instance.Private.Rules.LifetimeTicks, instance.Private.Rules.MaxPlayers).ShouldBe((map, def.LifetimeSeconds * (long)TickRate.Hz, def.MaxPlayers));
        rig.Ticks(3);
        instance.Entities.Where(e => e.Kind == EntityKind.Monster && Db.Monsters.Get(e.DefinitionId!).Boss).Select(e => e.DefinitionId).ShouldBe(bosses, ignoreOrder: true);
        Tough(rig, lead);
        Tough(rig, second);

        foreach (var id in bosses)
        {
            var boss = instance.Entities.Single(e => e.DefinitionId == id);
            var phases = Db.Monsters.Get(id).Phases;
            var before = rig.Events.Count;
            var turn = 0;
            // The lead stays on the boss for the whole fight (put beside it again every second: a blink, a pull or a chase moves either of them).
            void Engage()
            {
                if (rig.Get(lead).Dead) Stand(rig, lead);
                if (turn++ % 10 != 0) return;
                rig.Get(lead).Cell = Beside(instance, boss.Cell);
                rig.Send(new AttackTarget(lead, boss.Id));
            }
            IEnumerable<Game.Server.Events.IGameEvent> Since() => rig.Events.Skip(before).Select(e => e.Event);

            // It fights back: honest hits, and the boss answers with damage of its own or a skill.
            rig.TickUntil(() =>
            {
                Engage();
                return Since().OfType<DamageDealt>().Any(d => d.Source == boss.Id && d.Amount > 0) || Since().OfType<Game.Server.World.Effects.SkillUsed>().Any(u => u.Caster == boss.Id);
            }, 1_200, id + " fighting back");
            // Its phases, from the real definition: the HP is held at each threshold in turn until the phase fires, once each and in order.
            for (var p = 0; p < phases.Count; p++)
            {
                var phase = p + 1;
                var hp = Math.Max(1, (int)((long)boss.Vitals!.MaxHp * phases[p].AtHpPercent / 100));
                rig.TickUntil(() =>
                {
                    Engage();
                    boss.Vitals.Hp = Math.Min(boss.Vitals.Hp, hp);
                    return Since().OfType<BossPhaseChanged>().Any(e => e.Boss == boss.Id && e.Phase == phase);
                }, 1_200, $"{id} phase {phase}");
            }
            Since().OfType<BossPhaseChanged>().Where(e => e.Boss == boss.Id).Select(e => e.AtHpPercent).ShouldBe(phases.Select(p => p.AtHpPercent), id);
            rig.Of<DungeonCleared>().ShouldBeEmpty(id + " is still alive");
            // Then it dies. A shield, an untouchable moment, a blink away or a heal only make this take longer: its HP is held at 1 and the lead keeps at it.
            rig.TickUntil(() =>
            {
                if (boss.Dead) return true;
                Engage();
                boss.Vitals!.Hp = 1;
                return false;
            }, 3_000, "the death of " + id);
        }

        rig.Ticks(5);
        var cleared = rig.Of<DungeonCleared>().ShouldHaveSingleItem();
        cleared.MapId.ShouldBe(map);
        cleared.Players.ShouldBe([lead, second]);
        rig.Progress(lead).CompletedQuests.ShouldContain("quest.dtr_dungeon_run");
        rig.Progress(second).DungeonClears.ShouldContainKey(map);
        rig.Seconds(def.ClearedGraceSeconds + 1);
        rig.Calm();
        rig.InstanceOf(lead).MapId.ShouldBe(def.Exit.MapId);
        rig.Get(lead).Cell.ShouldBe(new GridCell(def.Exit.X, def.Exit.Y));
        rig.Dropped.ShouldBe([instance]);
        rig.Enter(lead, map, entry.TargetCell).ShouldBe(InstanceReasons.LockedOut);
    }

    private static void Tough(InstanceRig rig, EntityId player)
    {
        var sheet = rig.Get(player).Stats!;
        sheet.Modifiers.Add("test:tough", DerivedStats.MaxHp, ModifierOp.Flat, 5_000_000);
        sheet.Modifiers.Add("test:tough", DerivedStats.Hit, ModifierOp.Flat, 100_000);
        sheet.Modifiers.Add("test:tough", DerivedStats.Atk, ModifierOp.Flat, 500);
        rig.Ticks();
        rig.Get(player).Vitals!.Hp = rig.Get(player).Vitals!.MaxHp;
    }

    private static void Stand(InstanceRig rig, EntityId player)
    {
        var entity = rig.Get(player);
        entity.Dead = false;
        entity.Vitals!.Hp = entity.Vitals.MaxHp;
    }

    private static GridCell Beside(MapInstance instance, GridCell cell)
    {
        foreach (var (dx, dy) in new[] { (-1, 0), (1, 0), (0, 1), (0, -1) })
            if (instance.Grid.IsWalkable(cell.X + dx, cell.Y + dy)) return new GridCell(cell.X + dx, cell.Y + dy);
        throw new InvalidOperationException("no walkable cell beside " + cell);
    }

    [Fact]
    public void Two_parties_in_the_same_dungeon_each_fight_their_own_bosses()
    {
        var rig = new InstanceRig(Db);
        var (a, b) = (rig.Join(new GridCell(30, 5), Office), rig.Join(new GridCell(30, 5), Office));
        rig.Enter(a, AfterHours, new GridCell(3, 2)).ShouldBeNull();
        rig.Enter(b, AfterHours, new GridCell(3, 2)).ShouldBeNull();
        rig.Ticks(3);

        var (first, second) = (rig.InstanceOf(a), rig.InstanceOf(b));
        first.ShouldNotBeSameAs(second);
        foreach (var instance in new[] { first, second })
            instance.Entities.Count(e => e.Kind == EntityKind.Monster && Db.Monsters.Get(e.DefinitionId!).Boss).ShouldBe(5);
        first.Entities.Select(e => e.Id).Intersect(second.Entities.Select(e => e.Id)).ShouldBeEmpty();
    }

    // ---- the daily track -----------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_dtr_has_six_entries_that_add_up_to_100_and_the_dungeon_run_is_one_clear_of_any_dungeon()
    {
        var dtr = Db.Tracks.Get("track.dtr");
        dtr.Entries.Select(e => (e.QuestId, e.Points)).ShouldBe([("quest.dtr_time_in", 25), ("quest.dtr_coffee_run", 25), ("quest.dtr_clear_inbox", 25), ("quest.dtr_upgrade", 10),
            ("quest.dtr_duo_check_in", 5), ("quest.dtr_dungeon_run", 10)]);
        TrackRules.MaxPoints(dtr).ShouldBe(100);
        dtr.Entries[0].Points.ShouldBe(dtr.Milestones[0].Points, "the time-in alone still opens the first chest");
        dtr.Entries.Where(e => e.QuestId is not ("quest.dtr_duo_check_in" or "quest.dtr_dungeon_run" or "quest.dtr_upgrade")).Sum(e => e.Points)
            .ShouldBe(75, "a player alone, without a duo and without a dungeon run, still reaches the third chest without spending an Upgrade Chip");
        dtr.Entries.Where(e => e.QuestId is not ("quest.dtr_duo_check_in" or "quest.dtr_dungeon_run")).Sum(e => e.Points).ShouldBe(85);

        var run = Db.Quests.Get("quest.dtr_dungeon_run");
        (run.Name, run.Reset, run.GiverNpcId, run.Prerequisites.MinBaseLevel).ShouldBe(("Dungeon Run", QuestResets.Daily, "npc.timekeeper", 1));
        var objective = run.Steps.ShouldHaveSingleItem().Objectives.ShouldHaveSingleItem().ShouldBeOfType<ClearDungeonObjective>();
        (objective.MapId, objective.Count).ShouldBe((null, 1));
        run.Name.Length.ShouldBeLessThanOrEqualTo(24);
        run.Description!.Length.ShouldBeLessThanOrEqualTo(66);
    }
}
