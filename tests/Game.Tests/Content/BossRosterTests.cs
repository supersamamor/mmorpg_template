using System.Text.Json;
using Game.Content.Loading;
using Game.Content.Registry;
using Game.Server.World;
using Game.Server.World.Autopilot;
using Game.Server.World.Calendar;
using Game.Server.World.Combat;
using Game.Server.World.Effects;
using Game.Server.World.GroundZones;
using Game.Server.World.Inventory;
using Game.Server.World.LiveEvents;
using Game.Server.World.Monsters;
using Game.Server.World.Quests;
using Game.Shared.Autopilot;
using Game.Shared.Definitions;
using Game.Shared.Effects;
using Game.Shared.Progression;
using Game.Shared.Protocol;
using Game.Shared.Stats;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.Autopilot;
using Game.Tests.Calendar;
using Game.Tests.Server;
using Game.Tests.World;

namespace Game.Tests.Content;

/// <summary>
/// The boss roster of T-1018 as the tests name it: ids, names, levels, phases. T-1020 moved the nine from the Sinag Skywalk into two party dungeons: a row's
/// <c>Map</c>, <c>X</c> and <c>Y</c> are the dungeon and the north-west cell of the boss's 2 x 2 cells there (<c>DungeonContentTests</c> has the dungeons' own rules).
/// The December horde stays on the skywalk's annex.
/// </summary>
internal static class Bosses
{
    public const string Map = "map.skywalk";
    public const string Trainee = "monster.ghosting_trainee", Marites = "monster.marites", Micromanager = "monster.unmuted_micromanager", Karen = "monster.karen",
        Email = "monster.per_my_last_email", Revision = "monster.urgent_revision", ScopeCreep = "monster.sudden_scope_creep", Leviathan = "monster.gridlock_leviathan",
        Dragon = "monster.tax_season_dragon", Inaanak = "monster.christmas_inaanak";
    public const string Manager = "monster.manager_on_duty", Rumor = "monster.loose_rumor", ChangeRequest = "monster.change_request";

    public const string AfterHours = "map.after_hours_floor", Underpass = "map.dagsa_underpass";

    /// <summary>The station annex, as <c>tools/mapgen/skywalk.py</c> plans it: the horde's.</summary>
    public static readonly GridRect Annex = new(1, 1, 12, 5);

    public sealed record Row(string Id, string Name, int Level, string Map, int X, int Y, int[] Phases, string Trophy, string Race, bool Aggressive);

    /// <summary>
    /// The nine that stand alone, by level. Map, X and Y: the dungeon and the north-west cell of the boss's 2 x 2 cells (<c>tools/mapgen/dungeons.py</c>).
    /// T-1043 moved every one of them: the rooms grew to at least 11 x 9 cells and a boss stands against its room's north wall (a wide one its hit radius off it).
    /// </summary>
    public static readonly Row[] Roster =
    [
        new(Trainee, "Ghosting Trainee, AWOL", 15, AfterHours, 13, 1, [60, 30], "item.unsent_resignation", MonsterRaces.Humanoid, false),
        new(Marites, "Marites, Pantry Queen", 17, AfterHours, 25, 1, [66, 33], "item.chipped_royal_mug", MonsterRaces.Humanoid, false),
        new(Micromanager, "Un-Muted Micromanager", 19, AfterHours, 23, 14, [60, 30], "item.broken_mute_button", MonsterRaces.Humanoid, false),
        new(Karen, "Karen, Destroyer of CSAT", 20, AfterHours, 11, 14, [70, 35], "item.one_star_survey", MonsterRaces.Humanoid, true),
        new(Email, "Mamser Per My Last Email", 22, AfterHours, 24, 27, [65, 30], "item.printed_email_thread", MonsterRaces.Humanoid, false),
        new(Revision, "4:59 PM Urgent Revision", 24, Underpass, 17, 2, [80, 60, 40, 20], "item.final_v9_printout", MonsterRaces.Formless, true),
        new(ScopeCreep, "The Sudden Scope Creep", 25, Underpass, 7, 15, [75, 50, 25], "item.signed_change_order", MonsterRaces.Plant, false),
        new(Leviathan, "Dagsa Gridlock Leviathan", 27, Underpass, 6, 2, [50, 25], "item.bent_license_plate", MonsterRaces.Beast, false),
        new(Dragon, "Tax-Season Dragon", 30, Underpass, 6, 29, [70, 40, 15], "item.official_receipt_scale", MonsterRaces.Dragon, true),
    ];

    public static IEnumerable<object[]> Ids => Roster.Select(r => new object[] { r.Id });
}

/// <summary>
/// T-1018: the ten bosses as the real content has them. First the roster as data: names within ADR-005's limits, people only as bosses, drawn by variants,
/// one trophy each, where each stands. Then on the server, with the real skills and statuses on the real combat pipeline: every boss changes phase from its
/// content, and each one's mechanic with the job tool that answers it. Then the rules around them: auto-battle leaves bosses alone, and the December horde
/// is there only while its schedule is on.
/// </summary>
public class BossRosterTests
{
    private static ContentDatabase Db => TestGrids.SampleContent;

    private static MapGrid Grid => Db.GetGrid(Bosses.Map);

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Game.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Game.sln not found above " + AppContext.BaseDirectory);
    }

    // ---- the roster as data ----

    [Fact]
    public void The_nine_bosses_and_the_horde_load_with_their_names_levels_and_phases()
    {
        foreach (var row in Bosses.Roster)
        {
            var boss = Db.Monsters.Get(row.Id);
            (boss.Name, boss.Level, boss.Boss, boss.Race, boss.Ai.Aggressive).ShouldBe((row.Name, row.Level, true, row.Race, row.Aggressive), row.Id);
            boss.Phases.Select(p => p.AtHpPercent).ShouldBe(row.Phases, row.Id);
            boss.Phases.ShouldAllBe(p => p.Skills.Count >= 1, row.Id + ": every phase does something");
            boss.ScheduleId.ShouldBeNull(row.Id);
            boss.Ai.AggroRange.ShouldBe(row.Aggressive ? 3 : 0, row.Id + ": those that attack on sight see three cells");
            boss.Ai.TauntResist.ShouldBeInRange(0.3, 0.85, row.Id + ": a taunt is never certain on a boss and never useless");
        }
        Bosses.Roster.Select(r => r.Level).ShouldBe([15, 17, 19, 20, 22, 24, 25, 27, 30], "spread over levels 15 to 30");

        var inaanak = Db.Monsters.Get(Bosses.Inaanak);
        (inaanak.Name, inaanak.Level, inaanak.Boss, inaanak.Race, inaanak.ScheduleId, inaanak.Phases.Count).ShouldBe(("Christmas Inaanak", 15, true, MonsterRaces.Humanoid, "schedule.december", 0));
        (Db.Monsters.Get(Bosses.Micromanager).Ai.TauntResist, Db.Monsters.Get(Bosses.Leviathan).Immovable).ShouldBe((0.85, true));
        Db.Monsters.All.Where(m => m.Immovable).Select(m => m.Id)
            .ShouldBe(["monster.broken_turnstile", "monster.stuck_escalator", Bosses.Leviathan, "monster.server_rack", "monster.ups_battery", "monster.ticket_machine",
                "monster.derailed_coach"], ignoreOrder: true);   // T-1065: the rack and the bank; T-1069: the ticket machine and the coach car

        // Thirteen new monsters: the nine, the inaanak, and three that are only ever summoned in a boss fight.
        Db.Monsters.All.Where(m => m.Boss).Select(m => m.Id).ShouldBe([.. Bosses.Roster.Select(r => r.Id), Bosses.Inaanak, Bosses.Manager], ignoreOrder: true);
        foreach (var add in new[] { Bosses.Manager, Bosses.Rumor, Bosses.ChangeRequest })
        {
            var monster = Db.Monsters.Get(add);
            (monster.BaseExp, monster.JobExp, monster.DropTableIds.Count).ShouldBe((0L, 0L, 0), add + ": nobody farms a boss for its adds");
            Db.Grids.Values.SelectMany(g => g.Spawns).ShouldNotContain(s => s.MonsterId == add, add + " is summoned only");
        }
    }

    /// <summary>ADR-005 point 4 as amended by T-1018: bosses may be people (archetypes), ordinary monsters stay things and pests.</summary>
    [Fact]
    public void People_are_fought_only_as_bosses_and_every_ordinary_monster_is_a_thing_or_a_pest()
    {
        var people = Db.Monsters.All.Where(m => m.Race == MonsterRaces.Humanoid).ToList();
        people.Select(m => m.Id).ShouldBe([Bosses.Trainee, Bosses.Marites, Bosses.Micromanager, Bosses.Karen, Bosses.Email, Bosses.Inaanak, Bosses.Manager], ignoreOrder: true);
        people.ShouldAllBe(m => m.Boss);
        Db.Monsters.All.Where(m => !m.Boss).ShouldAllBe(m => m.Race != MonsterRaces.Humanoid);
        // Four of the nine are things: a document, a creeper, the traffic and a dragon.
        Bosses.Roster.Count(r => r.Race != MonsterRaces.Humanoid).ShouldBe(4);
        // No real place or agency in any text of the roster (the brief's "EDSA" and "BIR" are an invented avenue and an invented bureau).
        var texts = Db.Monsters.All.Select(m => m.Name)
            .Concat(Db.Items.All.SelectMany(i => new[] { i.Name, i.Description ?? "" }))
            .Concat(Db.Skills.All.SelectMany(s => new[] { s.Name, s.Description ?? "" }))
            .Concat(Db.Statuses.All.SelectMany(s => new[] { s.Name, s.Description ?? "" }))
            .Concat(Db.LiveEvents.All.SelectMany(e => new[] { e.Name, e.Description ?? "", e.StartAnnouncement ?? "", e.EndAnnouncement ?? "" }));
        foreach (var text in texts)
            foreach (var word in text.Split(' ', ',', '.', ':', '(', ')', '\'', '"'))
                word.ShouldNotBeOneOf("EDSA", "BIR");
    }

    [Fact]
    public void Their_texts_fit_the_layout_and_they_are_drawn_by_variants_of_the_placeholder_rigs()
    {
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "themes", "default", "asset-manifest.json")));
        var all = Bosses.Roster.Select(r => r.Id).Concat([Bosses.Inaanak, Bosses.Manager, Bosses.Rumor, Bosses.ChangeRequest]).ToList();
        var statuses = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in all)
        {
            var monster = Db.Monsters.Get(id);
            monster.Name.Length.ShouldBeLessThanOrEqualTo(24, monster.Name);
            monster.Name.Split(' ', '-').ShouldAllBe(word => word.Length <= 15, monster.Name);

            // No new model file: an existing rig, recoloured and scaled (THEMES.md §2). People are the NPC model; a boss is bigger than a player.
            var entry = manifest.RootElement.GetProperty(monster.ModelAssetKey!);
            entry.TryGetProperty("file", out _).ShouldBeFalse(monster.ModelAssetKey);
            var of = entry.GetProperty("variant_of").GetString()!;
            manifest.RootElement.GetProperty(of).TryGetProperty("file", out _).ShouldBeTrue(of);
            of.StartsWith("model.npc.", StringComparison.Ordinal).ShouldBe(monster.Race == MonsterRaces.Humanoid, id);
            if (Bosses.Roster.Any(r => r.Id == id)) entry.GetProperty("scale").GetDouble().ShouldBeGreaterThanOrEqualTo(1.3, id + ": a boss reads as one by its size");

            foreach (var use in monster.Ai.Skills.Select(s => (s.SkillId, s.Level)).Concat(monster.Phases.SelectMany(p => p.Skills).Select(s => (s.SkillId, s.Level))))
            {
                var skill = Db.Skills.Get(use.SkillId);
                skill.Name.Length.ShouldBeLessThanOrEqualTo(14, skill.Name);
                skill.Name.Split(' ').ShouldAllBe(word => word.Length <= 9, skill.Name);
                skill.Description!.Length.ShouldBeLessThanOrEqualTo(85, skill.Description);
                use.Level.ShouldBeInRange(1, skill.MaxLevel, skill.Id);
                Applied(skill.Effects, statuses);
            }
            foreach (var table in monster.DropTableIds.Take(1))
                foreach (var drop in Db.Drops.Get(table).Entries)
                {
                    var item = Db.Items.Get(drop.ItemId);
                    item.Name.Length.ShouldBeLessThanOrEqualTo(24, item.Name);
                    item.Description!.Length.ShouldBeLessThanOrEqualTo(147, item.Description);
                }
        }
        foreach (var id in statuses.Append("status.watched"))
        {
            var status = Db.Statuses.Get(id);
            status.Name.Length.ShouldBeLessThanOrEqualTo(24, status.Name);
            status.Description!.Length.ShouldBeLessThanOrEqualTo(68, status.Description);
        }
        Db.Monsters.All.Select(m => m.Name).ShouldBeUnique();
        Db.Skills.All.Select(s => s.Name).ShouldBeUnique();
    }

    /// <summary>The statuses an effect list applies, through the lists it wraps (an area, a chain, a zone, a random pick).</summary>
    private static void Applied(IEnumerable<EffectDef> effects, HashSet<string> into)
    {
        foreach (var effect in effects)
            switch (effect)
            {
                case ApplyStatusEffect apply: into.Add(apply.StatusId); break;
                case AreaEffect area: Applied(area.Effects, into); break;
                case ChainEffect chain: Applied(chain.Effects, into); break;
                case ZoneEffect zone: Applied(zone.OnEnter.Concat(zone.OnTick).Concat(zone.OnExpire), into); break;
                case RandomEffect random: Applied(random.Choices.SelectMany(c => c.Effects), into); break;
            }
    }

    [Fact]
    public void Each_boss_drops_one_trophy_to_sell_and_the_shared_supplies_and_no_equipment()
    {
        long lastPrice = 0, lastExp = 0;
        foreach (var row in Bosses.Roster)
        {
            var boss = Db.Monsters.Get(row.Id);
            boss.DropTableIds.ShouldBe(["drop." + row.Id["monster.".Length..], "drop.tier3_supplies"], row.Id);
            var own = Db.Drops.Get(boss.DropTableIds[0]);
            (own.Entries[0].ItemId, own.Entries[0].Chance, own.Entries[0].Min, own.Entries[0].Max).ShouldBe((row.Trophy, 1.0, 1, 1), row.Id + ": the trophy, every time, one");
            var trophy = Db.Items.Get(row.Trophy);
            (trophy.Kind, trophy.BuyPrice).ShouldBe((ItemKind.Material, 0L), row.Trophy + ": a material to sell, in no shop");
            trophy.SellPrice.ShouldBeGreaterThan(lastPrice, row.Trophy + ": worth more the higher its boss");
            lastPrice = trophy.SellPrice;
            Db.Drops.All.Where(d => d.Entries.Any(e => e.ItemId == row.Trophy)).Select(d => d.Id).ShouldBe([own.Id]);
            own.Entries.Select(e => e.ItemId).ShouldAllBe(i => Db.Items.Get(i).Kind != ItemKind.Equip, row.Id + ": no new equipment tier");
            own.Entries.Skip(1).Select(e => e.ItemId).ShouldBe(["item.temper_shard", "item.healing_draught"]);

            boss.BaseExp.ShouldBeGreaterThan(lastExp, row.Id + ": EXP rises with the level");
            lastExp = boss.BaseExp;
            boss.JobExp.ShouldBe((long)Math.Round(boss.BaseExp * 0.65 / 5) * 5, row.Id + ": job EXP keeps its ratio to base EXP (about 0.65)");
            // Conservative: no more EXP per HP than the skywalk's ladder gives (6.6 to 10.5), and one kill is less than the level the boss stands at.
            (boss.BaseExp / boss.Stats["max_hp"]).ShouldBeLessThanOrEqualTo(9.0, row.Id);
            boss.BaseExp.ShouldBeLessThan(Db.ExpTables.Get(Db.Balance.Progression.BaseExpTableId).Exp[row.Level - 1], row.Id + ": less than the level it stands at, before it is shared by a party");
        }
        lastPrice.ShouldBeLessThanOrEqualTo(800);
        var inaanak = Db.Monsters.Get(Bosses.Inaanak);
        (inaanak.BaseExp, inaanak.DropTableIds.Count).ShouldBe((500L, 2));
        (Db.Items.Get("item.thank_you_drawing").Kind, Db.Items.Get("item.thank_you_drawing").SellPrice).ShouldBe((ItemKind.Material, 40L));
    }

    /// <summary>
    /// T-1020 changed this test with the bosses' move: it pinned each boss to a bay of the skywalk's loading bay with a respawn in minutes; now each stands once,
    /// on its row's cells, in its row's dungeon and on no other map, and comes back only with a new instance. The horde's part is as T-1018 wrote it.
    /// </summary>
    [Fact]
    public void Each_boss_stands_once_in_its_dungeon_and_the_horde_has_the_skywalk_s_annex()
    {
        var travel = new TravelMap(Db.Grids.Values);
        var respawn = new GridCell(Db.Maps.Get(Bosses.Map).Respawn!.X, Db.Maps.Get(Bosses.Map).Respawn!.Y);
        GridCell[] arrivals = [new(2, 13), new(61, 13), new(58, 13)];   // T-1020: and where the Dagsa Underpass lets out
        foreach (var row in Bosses.Roster)
        {
            var dungeon = Db.GetGrid(row.Map);
            var spawn = dungeon.Spawns.Single(s => s.MonsterId == row.Id);
            (spawn.Area, spawn.Count).ShouldBe((new GridRect(row.X, row.Y, 2, 2), 1), row.Id);
            spawn.RespawnSeconds.ShouldBeGreaterThan(Db.Maps.Get(row.Map).LifetimeSeconds, row.Id + ": once per instance");
            Db.Grids.Values.Where(g => g.MapId != row.Map).SelectMany(g => g.Spawns).ShouldNotContain(s => s.MonsterId == row.Id);
            for (var y = spawn.Area.Y; y < spawn.Area.Y + 2; y++)
            for (var x = spawn.Area.X; x < spawn.Area.X + 2; x++)
            {
                dungeon.IsWalkable(x, y).ShouldBeTrue($"{row.Id} at {x},{y}");
                dungeon.Zones.ShouldNotContain(z => z.Kind == ZoneKinds.Safe && z.Area.Contains(x, y));
            }
        }
        Grid.Spawns.ShouldNotContain(s => Bosses.Roster.Any(r => r.Id == s.MonsterId), "the skywalk is a hunting map again");

        var horde = Grid.Spawns.Single(s => s.MonsterId == Bosses.Inaanak);
        (horde.Area, horde.Count).ShouldBe((Bosses.Annex, 15));
        Enumerable.Range(0, 60).ShouldAllBe(i => Grid.IsWalkable(Bosses.Annex.X + i % 12, Bosses.Annex.Y + i / 12), "four cells of annex an inaanak");
        for (var i = 0; i < 60; i++)
        {
            var cell = new GridCell(Bosses.Annex.X + i % 12, Bosses.Annex.Y + i / 12);
            Grid.Zones.ShouldNotContain(z => z.Kind == ZoneKinds.Safe && z.Area.Contains(cell.X, cell.Y));
            travel.Connected(Bosses.Map, respawn, cell).ShouldBeTrue($"the annex at {cell}");
            // An arriving character is beyond what an inaanak sees even after it has strolled as far as a monster strolls from its spawn cell.
            foreach (var arrival in arrivals)
                GridDistance.Chebyshev(cell, arrival).ShouldBeGreaterThan(Db.Monsters.Get(Bosses.Inaanak).Ai.AggroRange + Db.Balance.Ai.WanderRadius, $"the annex at {cell}");
        }
    }

    // ---- on the server ----

    private const string Trainee = "job.wanderer";
    private const int MaxHp = 1000, MaxSp = 200;

    private static readonly Lazy<EffectLibrary> Library = new(() => new EffectLibrary(Db.Skills.All, Db.Items.All, Db.Statuses.All, Db.Dialogue.All, Db.Quests.All));

    /// <summary>An open field with the real monsters, skills and statuses on the real combat pipeline; <paramref name="ai"/> lets the monsters think.</summary>
    private static CombatRig Rig(bool ai = false, ulong seed = 1) =>
        new(TestCombat.Open(40, 16), Db.Monsters.All, TestCombat.Balance(), ai: ai, seed: seed, effects: Library.Value, triggers: true, content: Db, auras: true, zones: true);

    private static MonsterAiSystem Ai(CombatRig rig) => rig.Instance.Systems.OfType<MonsterAiSystem>().Single();

    /// <summary>A player of <paramref name="job"/> with 1000 HP, 200 SP and no regeneration, that has learned <paramref name="skills"/> before it enters.</summary>
    private static EntityId Player(CombatRig rig, int x, int y, string job = Trainee, params (string Skill, int Level)[] skills)
    {
        var id = rig.AddPlayer(new GridCell(x, y), TestCombat.PlayerSheet(aspd: null, speed: null, maxHp: MaxHp, hpRegen: 0, spRegen: 0, maxSp: MaxSp));
        var state = rig.Progressions.GetOrCreate(id, () => new ProgressionRules(rig.Content.Balance, rig.Content.Progression).NewCharacter(rig.Content.Balance.NewCharacter.StartJobId));
        state.JobId = job;
        foreach (var (skill, level) in skills) state.Skills[skill] = level;
        return id;
    }

    /// <summary>A player's own order, through the intent queue. Runs until the skill resolved.</summary>
    private static void Use(CombatRig rig, EntityId player, string skill, EntityId? target = null)
    {
        var used = rig.Of<SkillUsed>().Count(u => u.Caster == player && u.SkillId == skill);
        rig.Send(new UseSkill(player, skill, 0, target, null));
        rig.TickUntil(() => rig.Of<SkillUsed>().Count(u => u.Caster == player && u.SkillId == skill) > used, 80, skill + " resolved");
        rig.Ticks(2);
    }

    /// <summary>The monster's own skill, as combat is asked for it when a cast ends: on <paramref name="target"/>, on <paramref name="cell"/> or on itself.</summary>
    private static void Cast(CombatRig rig, EntityId monster, string skill, int level = 1, EntityId? target = null, GridCell? cell = null, int ticks = 3)
    {
        rig.Instance.Events.Publish(new SkillRequested(monster, skill, level, target, cell, rig.Now));
        rig.Ticks(ticks);
    }

    private static ActiveStatus? Status(CombatRig rig, EntityId id, string status) => rig.Get(id).Statuses?.Find(status);

    private static bool Has(CombatRig rig, EntityId id, string status) => Status(rig, id, status) is not null;

    private static int Stacks(CombatRig rig, EntityId id, string status) => Status(rig, id, status)?.Stacks ?? 0;

    private static double Stat(CombatRig rig, EntityId id, string stat) => rig.Get(id).Stats!.Get(stat);

    private static List<DamageDealt> Damage(CombatRig rig, EntityId source, EntityId target, int from = 0) =>
        rig.Events.Skip(from).Select(e => e.Event).OfType<DamageDealt>().Where(d => d.Source == source && d.Target == target && d.Amount > 0).ToList();

    /// <summary>A monster the AI knows of: <c>AddMonster</c> has no spawner to announce it.</summary>
    private static EntityId Brained(CombatRig rig, string monster, GridCell cell)
    {
        var id = rig.AddMonster(Db.Monsters.Get(monster), cell);
        rig.Ticks();
        rig.Instance.Events.Publish(new EntitySpawned(id, EntityKind.Monster, monster, cell, -1));
        rig.Ticks();
        return id;
    }

    private static void Hp(CombatRig rig, EntityId monster, int percent, int ticks = 4)
    {
        var vitals = rig.Get(monster).Vitals!;
        vitals.Hp = (int)((long)vitals.MaxHp * percent / 100);
        rig.Ticks(ticks);
    }

    /// <summary>Done when: every boss changes phase in a test, from content. One blow from full HP to 1%: every phase fires, in order, and every skill of every phase runs.</summary>
    [Theory]
    [MemberData(nameof(Bosses.Ids), MemberType = typeof(Bosses))]
    public void Every_boss_fires_all_its_phases_in_order_and_runs_every_phase_skill(string id)
    {
        var def = Db.Monsters.Get(id);
        var rig = Rig(ai: true);
        var boss = Brained(rig, id, new GridCell(20, 8));
        rig.Ticks(5);
        rig.Of<BossPhaseChanged>().ShouldBeEmpty();

        Hp(rig, boss, 1);

        rig.Of<BossPhaseChanged>().ShouldBe(def.Phases.Select((p, i) => new BossPhaseChanged(boss, id, i + 1, p.AtHpPercent)));
        Ai(rig).PhaseOf(boss).ShouldBe(def.Phases.Count);
        rig.Of<SkillRefused>().ShouldBeEmpty();
        rig.Of<SkillUsed>().Where(u => u.Caster == boss).Select(u => (u.SkillId, u.Level)).ToList()
            .ShouldBe(def.Phases.SelectMany(p => p.Skills).Select(s => (s.SkillId, s.Level)).ToList(), "each phase's skills, in phase order");
        rig.Get(boss).Dead.ShouldBeFalse();
        rig.Log.Lines.ShouldNotContain(l => l.StartsWith("ERROR", StringComparison.Ordinal));
    }

    // ---- each boss's mechanic, and the job tool that answers it ----

    [Fact]
    public void The_ghosting_trainee_blinks_away_untouchable_comes_back_behind_its_target_and_a_strip_or_an_interrupt_answers_it()
    {
        var rig = Rig();
        var analyst = Player(rig, 8, 12, "job.business_analyst", ("skill.requirement_gathering", 1));
        var victim = Player(rig, 10, 8);
        var trainee = rig.AddMonster(Db.Monsters.Get(Bosses.Trainee), new GridCell(11, 8));
        rig.Ticks();
        rig.Get(trainee).Facing = Directions.W;   // it looks at its target
        var hp = rig.Hp(trainee);

        // Seen-Zone: five cells straight back from where it looks, and no damage for three seconds.
        Cast(rig, trainee, "skill.seen_zone");
        rig.Get(trainee).Cell.ShouldBe(new GridCell(16, 8));
        rig.Of<Teleported>().ShouldContain(t => t.Entity == trainee);
        var read = Status(rig, trainee, "status.left_on_read")!;
        (read.EndsAtMs - read.StartedAtMs, Db.Statuses.Get("status.left_on_read").Immune).ShouldBe((3000, true));
        Cast(rig, victim, "skill.ember_bolt", 5, trainee);
        rig.Hp(trainee).ShouldBe(hp, "left on read: nothing reaches it");

        // The Analyst's strip takes the newest buff, which is the window; the next bolt lands.
        Use(rig, analyst, "skill.requirement_gathering", trainee);
        Has(rig, trainee, "status.left_on_read").ShouldBeFalse();
        Cast(rig, victim, "skill.ember_bolt", 5, trainee);
        rig.Hp(trainee).ShouldBeLessThan(hp);

        // Sudden Reply: from six cells away it stands behind its target (the far side from where it came) and its hit is critical.
        var from = rig.Events.Count;
        Cast(rig, trainee, "skill.sudden_reply", 1, victim);
        rig.Get(trainee).Cell.ShouldBe(new GridCell(9, 8), "directly behind the target");
        Damage(rig, trainee, victim, from).ShouldHaveSingleItem().Result.ShouldBe(HitResults.Crit);
        (Db.Monsters.Get(Bosses.Trainee).AttackRange, Db.Skills.Get("skill.sudden_reply").Target.Range).ShouldBe((6, 6));
    }

    [Fact]
    public void Hr_s_notice_stops_the_trainee_s_seen_zone_during_its_wind_up()
    {
        var rig = Rig(ai: true);
        var hr = Player(rig, 6, 6, "job.human_resources", ("skill.notice_to_explain", 5));
        var tank = Player(rig, 10, 8);
        rig.Ticks();
        var trainee = Brained(rig, Bosses.Trainee, new GridCell(11, 8));
        rig.Send(new AttackTarget(tank, trainee));   // it minds its own business until somebody bothers it

        rig.TickUntil(() => rig.Of<SkillCastStarted>().Any(c => c.Caster == trainee && c.SkillId == "skill.seen_zone"), 3000, "the wind-up of Seen-Zone");
        rig.Of<SkillCastStarted>().First(c => c.Caster == trainee && c.SkillId == "skill.seen_zone").CastMs.ShouldBe(800);
        var teleports = rig.Of<Teleported>().Count(t => t.Entity == trainee);
        rig.Send(new UseSkill(hr, "skill.notice_to_explain", 0, trainee, null));
        rig.TickUntil(() => rig.Of<SkillInterrupted>().Any(i => i.Target == trainee), 8, "the interrupt");
        rig.Ticks(10);

        rig.Of<SkillInterrupted>().First(i => i.Target == trainee).ShouldBe(new SkillInterrupted(hr, trainee, "skill.seen_zone"));
        Has(rig, trainee, "status.left_on_read").ShouldBeFalse("no window");
        rig.Of<Teleported>().Count(t => t.Entity == trainee).ShouldBe(teleports, "and no blink");
    }

    [Fact]
    public void Marites_s_chismis_jumps_between_players_who_stand_close_the_nurse_cures_it_and_spilling_the_tea_brings_two_rumors()
    {
        var rig = Rig();
        var nurse = Player(rig, 9, 9, "job.company_nurse", ("skill.gamot_bless", 1));
        var first = Player(rig, 10, 8);
        var second = Player(rig, 12, 8);     // within three cells of the first
        var third = Player(rig, 14, 10);     // within three of the second
        var apart = Player(rig, 22, 8);      // eight cells from anybody: the chain does not reach
        var marites = rig.AddMonster(Db.Monsters.Get(Bosses.Marites), new GridCell(10, 7));
        rig.Ticks();

        Cast(rig, marites, "skill.chismis", 2, first);
        foreach (var id in new[] { first, second, third }) Has(rig, id, "status.burning_ears").ShouldBeTrue();
        Has(rig, nurse, "status.burning_ears").ShouldBeTrue("the nurse stands close too");
        Has(rig, apart, "status.burning_ears").ShouldBeFalse("standing apart ends the chain");
        Db.Statuses.Get("status.burning_ears").Tags.ShouldContain("burn");
        var hits = new[] { first, nurse, second, third }.Select(id => Damage(rig, marites, id).First(d => d.Result != HitResults.Status).Amount).ToList();
        hits[0].ShouldBeGreaterThan(hits[^1], "each jump is weaker than the one before");
        var from = rig.Events.Count;
        rig.Ticks(21);
        Damage(rig, marites, second, from).ShouldAllBe(d => d.Result == HitResults.Status);
        Damage(rig, marites, second, from).Count.ShouldBeInRange(1, 3, "the ears burn once a second");

        Use(rig, nurse, "skill.gamot_bless");
        foreach (var id in new[] { nurse, first, second }) Has(rig, id, "status.burning_ears").ShouldBeFalse("cured: within three cells of the nurse");

        // Spill the Tea: two Loose Rumors of its own side, for twenty seconds.
        Cast(rig, marites, "skill.spill_the_tea", ticks: 4);
        var rumors = rig.Of<MonsterSummoned>().Where(s => s.Owner == marites).ToList();
        rumors.Count.ShouldBe(2);
        rumors.ShouldAllBe(r => r.MonsterId == Bosses.Rumor && r.ExpiresAtMs - rig.Now <= 20000 && rig.Get(r.Monster).OnPlayerSide == false);
        rig.Ticks(205);
        rumors.ShouldAllBe(r => !rig.Has(r.Monster), "gone when their time is up");
    }

    [Fact]
    public void The_micromanager_s_hovering_stacks_micromanaged_on_everyone_near_it_and_the_manager_and_the_analyst_answer_it()
    {
        var def = Db.Monsters.Get(Bosses.Micromanager);
        def.Ai.Skills.Select(s => (s.SkillId, s.Chance)).First().ShouldBe(("skill.hover", 1.0), "the first thing it does in a fight");
        var rig = Rig();
        var manager = Player(rig, 12, 9, "job.project_manager", ("skill.clear_the_bottleneck", 1));
        var analyst = Player(rig, 16, 13, "job.business_analyst", ("skill.requirement_gathering", 1));
        var near = Player(rig, 11, 8);       // beside it
        var micromanager = rig.AddMonster(def, new GridCell(10, 8));
        rig.Ticks();
        var speed = Stat(rig, near, DerivedStats.MoveSpeed);

        Cast(rig, micromanager, "skill.hover");
        Has(rig, micromanager, "status.hovering").ShouldBeTrue();
        rig.TickUntil(() => Has(rig, near, "status.watched"), 12, "the aura covers those within three cells");
        Has(rig, manager, "status.watched").ShouldBeTrue("two cells away");
        Has(rig, analyst, "status.watched").ShouldBeFalse("six cells away");

        // Every two seconds near it, one more stack; five at most. Each slows attacks and steps by 6%.
        rig.TickUntil(() => Stacks(rig, near, "status.micromanaged") >= 2, 60, "two stacks in about four seconds");
        Stat(rig, near, DerivedStats.MoveSpeed).ShouldBe(speed * 0.88, 1e-6);
        rig.Ticks(100);
        Stacks(rig, near, "status.micromanaged").ShouldBe(5, "max_stacks");
        Stacks(rig, analyst, "status.micromanaged").ShouldBe(0);
        Db.Statuses.Get("status.micromanaged").Tags.ShouldContain("slow");

        // The Manager's Clear Blocker takes every stack off the party near (the watching goes on, so they come back).
        Use(rig, manager, "skill.clear_the_bottleneck");
        Stacks(rig, near, "status.micromanaged").ShouldBeLessThanOrEqualTo(1);
        Has(rig, near, "status.watched").ShouldBeTrue();

        // The Analyst's strip ends the hovering itself: nobody is watched until it hovers again.
        Use(rig, analyst, "skill.requirement_gathering", micromanager);
        Has(rig, micromanager, "status.hovering").ShouldBeFalse();
        rig.TickUntil(() => !Has(rig, near, "status.watched"), 12, "the aura is gone");
        rig.Of<StatusRemoved>().ShouldContain(r => r.Target == near && r.StatusId == "status.watched" && r.Reason == StatusEndReasons.AuraEnded);
    }

    [Fact]
    public void The_micromanager_s_quick_sync_is_a_zone_that_hurts_and_stacks_whoever_stays_in_it()
    {
        var rig = Rig();
        var inside = Player(rig, 14, 8);
        var outside = Player(rig, 17, 8);
        var micromanager = rig.AddMonster(Db.Monsters.Get(Bosses.Micromanager), new GridCell(10, 8));
        rig.Ticks();

        Cast(rig, micromanager, "skill.quick_sync", 2, cell: new GridCell(14, 8));
        var zone = rig.Of<ZonePlaced>().ShouldHaveSingleItem();
        (zone.Caster, zone.Center, zone.Radius).ShouldBe((micromanager, new GridCell(14, 8), 1));
        rig.Ticks(75);

        var ticks = Damage(rig, micromanager, inside);
        ticks.Count.ShouldBe(6, "armed after 0.8 s, then once a second for six");
        ticks.ShouldAllBe(d => d.Amount == 22 && d.Result == HitResults.Status);
        Stacks(rig, inside, "status.micromanaged").ShouldBeGreaterThanOrEqualTo(1);
        Damage(rig, micromanager, outside).ShouldBeEmpty("three cells from its middle: step out of it");
        Has(rig, outside, "status.micromanaged").ShouldBeFalse();
    }

    [Fact]
    public void Karen_escalated_hits_back_whoever_strikes_her_from_close_by_and_not_from_a_distance_and_a_strip_ends_it()
    {
        var rig = Rig();
        var analyst = Player(rig, 6, 12, "job.business_analyst", ("skill.requirement_gathering", 1));
        var fighter = Player(rig, 11, 8);
        var caster = Player(rig, 15, 8);
        var karen = rig.AddMonster(Db.Monsters.Get(Bosses.Karen), new GridCell(10, 8));
        rig.Ticks();

        Cast(rig, karen, "skill.escalate", 2);
        Has(rig, karen, "status.escalated").ShouldBeTrue();
        rig.Send(new AttackTarget(fighter, karen));
        rig.TickUntil(() => Damage(rig, fighter, karen).Count >= 2, 100, "two hits that land");
        var back = Damage(rig, karen, fighter);
        back.Count.ShouldBeGreaterThanOrEqualTo(2, "every hit from one cell away is answered");
        back.ShouldAllBe(d => d.Amount == 10 && d.Result == HitResults.Status, "6 + 2 a level, at the level she casts it");

        Cast(rig, caster, "skill.ember_bolt", 3, karen);
        Damage(rig, caster, karen).ShouldNotBeEmpty();
        Damage(rig, karen, caster).ShouldBeEmpty("five cells away: out of her reach");

        rig.Send(new StopAttack(fighter));
        rig.Ticks(3);
        Use(rig, analyst, "skill.requirement_gathering", karen);
        Has(rig, karen, "status.escalated").ShouldBeFalse();
        var from = rig.Events.Count;
        rig.Send(new AttackTarget(fighter, karen));
        rig.TickUntil(() => Damage(rig, fighter, karen, from).Count >= 1, 100, "a hit after the strip");
        Damage(rig, karen, fighter, from).ShouldBeEmpty();
    }

    [Fact]
    public void Karen_demands_the_manager_at_each_phase_and_the_manager_heals_her_until_it_is_interrupted()
    {
        var rig = Rig(ai: true);
        var hr = Player(rig, 6, 6, "job.human_resources", ("skill.notice_to_explain", 5));
        var tank = Player(rig, 11, 8);
        rig.Ticks();
        var karen = Brained(rig, Bosses.Karen, new GridCell(10, 8));
        rig.TickUntil(() => rig.Of<AggroGained>().Any(a => a.Monster == karen), 20, "she attacks on sight, from three cells");

        Hp(rig, karen, 69);
        var summoned = rig.Of<MonsterSummoned>().ShouldHaveSingleItem();
        (summoned.Owner, summoned.MonsterId).ShouldBe((karen, Bosses.Manager));
        var manager = summoned.Monster;
        (Db.Monsters.Get(Bosses.Manager).Boss, rig.Get(manager).OnPlayerSide).ShouldBe((true, false));

        // The manager goes for the nearest player and, in reach of it, casts Store Credit: 1.5 s, then 70 HP to everything of its side within four cells.
        rig.TickUntil(() => rig.Of<SkillCastStarted>().Any(c => c.Caster == manager), 200, "Store Credit's wind-up");
        rig.Of<SkillCastStarted>().First(c => c.Caster == manager).ShouldBe(new SkillCastStarted(manager, "skill.store_credit", 1, null, null, 1500));
        rig.TickUntil(() => rig.Of<HpRestored>().Any(h => h.Source == manager && h.Target == karen), 40, "the heal");
        rig.Of<HpRestored>().First(h => h.Source == manager && h.Target == karen).Amount.ShouldBe(70);

        // HR's notice ends the next cast, and no skills come from the manager for five seconds.
        var casts = rig.Of<SkillCastStarted>().Count(c => c.Caster == manager);
        rig.TickUntil(() => rig.Of<SkillCastStarted>().Count(c => c.Caster == manager) > casts, 200, "the next wind-up");
        var heals = rig.Of<HpRestored>().Count(h => h.Source == manager);
        rig.Send(new UseSkill(hr, "skill.notice_to_explain", 0, manager, null));
        rig.TickUntil(() => rig.Of<SkillInterrupted>().Any(i => i.Target == manager), 8, "the interrupt");
        rig.Ticks(30);
        rig.Of<HpRestored>().Count(h => h.Source == manager).ShouldBe(heals, "no store credit while the notice lasts");

        // The second phase: the manager again (the one still there counts, so one more only if the first is gone) and Escalate at once.
        Hp(rig, karen, 34);
        Has(rig, karen, "status.escalated").ShouldBeTrue();
        rig.Of<SkillUsed>().ShouldContain(u => u.Caster == karen && u.SkillId == "skill.escalate" && u.Level == 3, "the second phase escalates at once, a level above her own cast");
        rig.Of<BossPhaseChanged>().Select(p => p.Phase).ShouldBe([1, 2]);
    }

    [Fact]
    public void Mamser_s_casts_are_long_and_interruptible_and_cc_everyone_waits_for_the_first_phase_and_chains()
    {
        var def = Db.Monsters.Get(Bosses.Email);
        def.Ai.Skills.Select(s => (s.SkillId, s.FromPhase)).ToList().ShouldBe([("skill.cc_everyone", 1), ("skill.per_my_last", 0)]);
        var rig = Rig(ai: true);
        var hr = Player(rig, 8, 12, "job.human_resources", ("skill.notice_to_explain", 5));
        var tank = Player(rig, 11, 8);
        var near = Player(rig, 13, 10);      // within four cells of the tank
        var apart = Player(rig, 24, 14);     // far from everybody
        rig.Ticks();
        var email = Brained(rig, Bosses.Email, new GridCell(10, 8));
        rig.Send(new AttackTarget(tank, email));

        // Before any phase only Per My Last is cast: 1.8 s on the cast bar, and HR's notice ends it.
        rig.TickUntil(() => rig.Of<SkillCastStarted>().Any(c => c.Caster == email), 600, "its first cast");
        rig.Of<SkillCastStarted>().First(c => c.Caster == email).ShouldBe(new SkillCastStarted(email, "skill.per_my_last", 1, tank, null, 1800));
        rig.Send(new UseSkill(hr, "skill.notice_to_explain", 0, email, null));
        rig.TickUntil(() => rig.Of<SkillInterrupted>().Any(i => i.Target == email), 8, "the interrupt");
        rig.Of<SkillInterrupted>().First(i => i.Target == email).SkillId.ShouldBe("skill.per_my_last");
        rig.Ticks(120);
        rig.Of<SkillCastStarted>().Where(c => c.Caster == email).ShouldAllBe(c => c.SkillId == "skill.per_my_last", "CC Everyone is not unlocked yet");

        // The first phase forwards the thread (magic damage around it) and unlocks CC Everyone: 2.5 s, the longest cast of the roster.
        var from = rig.Events.Count;
        Hp(rig, email, 64);
        rig.Of<SkillUsed>().ShouldContain(u => u.Caster == email && u.SkillId == "skill.fwd_fwd_fwd");
        Damage(rig, email, tank, from).ShouldNotBeEmpty();
        rig.TickUntil(() => rig.Of<SkillCastStarted>().Any(c => c.Caster == email && c.SkillId == "skill.cc_everyone"), 900, "CC Everyone's wind-up");
        rig.Of<SkillCastStarted>().First(c => c.Caster == email && c.SkillId == "skill.cc_everyone").CastMs.ShouldBe(2500);
        from = rig.Events.Count;
        rig.TickUntil(() => rig.Of<SkillUsed>().Any(u => u.Caster == email && u.SkillId == "skill.cc_everyone"), 40, "it lands");
        rig.Ticks(2);
        Damage(rig, email, tank, from).ShouldNotBeEmpty();
        Damage(rig, email, near, from).ShouldNotBeEmpty("it jumps to who stands within four cells");
        Damage(rig, email, apart).ShouldBeEmpty("and not to who stands apart");
    }

    [Fact]
    public void The_urgent_revision_gains_a_stack_of_final_final_at_each_of_four_phases_and_a_strip_takes_them_all()
    {
        var rig = Rig(ai: true);
        var analyst = Player(rig, 9, 13, "job.business_analyst", ("skill.requirement_gathering", 1));   // beyond the three cells it sees, wherever it strolls
        var revision = Brained(rig, Bosses.Revision, new GridCell(20, 8));
        var (aspd, atk, speed) = (Stat(rig, revision, DerivedStats.Aspd), Stat(rig, revision, DerivedStats.Atk), Stat(rig, revision, DerivedStats.MoveSpeed));

        foreach (var (percent, stacks) in new[] { (79, 1), (59, 2), (39, 3) })
        {
            Hp(rig, revision, percent);
            Stacks(rig, revision, "status.final_final").ShouldBe(stacks);
            Stat(rig, revision, DerivedStats.Aspd).ShouldBe(aspd * (1 + 0.12 * stacks), 1e-6, "faster with every phase");
        }
        Hp(rig, revision, 19);
        Stacks(rig, revision, "status.final_final").ShouldBe(4);
        Stat(rig, revision, DerivedStats.Atk).ShouldBe(Math.Floor(atk * 1.4), 1, "and harder");
        Stat(rig, revision, DerivedStats.MoveSpeed).ShouldBe(speed * 1.4, 1e-6);
        Db.Statuses.Get("status.final_final").MaxStacks.ShouldBe(4);

        // Req Gathering strips the newest buff: the whole status, every stack.
        Use(rig, analyst, "skill.requirement_gathering", revision);
        Stacks(rig, revision, "status.final_final").ShouldBe(0);
        Stat(rig, revision, DerivedStats.Aspd).ShouldBe(aspd, 1e-6);
        rig.Ticks(20);
        Stacks(rig, revision, "status.final_final").ShouldBe(0, "a phase fires once: the stacks do not come back");
    }

    [Fact]
    public void The_scope_creep_grows_mends_and_brings_two_change_requests_at_each_phase()
    {
        var rig = Rig(ai: true);
        var creep = Brained(rig, Bosses.ScopeCreep, new GridCell(20, 6));
        var (atk, def, maxHp) = (Stat(rig, creep, DerivedStats.Atk), Stat(rig, creep, DerivedStats.Def), rig.Get(creep).Vitals!.MaxHp);

        Hp(rig, creep, 74);
        Stacks(rig, creep, "status.scope_grown").ShouldBe(1);
        Stat(rig, creep, DerivedStats.Def).ShouldBe(def + 5);
        rig.Of<HpRestored>().Single(h => h.Target == creep).Amount.ShouldBe(maxHp * 4 / 100, "it mends 4% of its HP");
        var requests = rig.Of<MonsterSummoned>().Where(s => s.Owner == creep).ToList();
        requests.Count.ShouldBe(2);
        requests.ShouldAllBe(r => r.MonsterId == Bosses.ChangeRequest);

        Hp(rig, creep, 49);
        Hp(rig, creep, 24);
        Stacks(rig, creep, "status.scope_grown").ShouldBe(3);
        Stat(rig, creep, DerivedStats.Atk).ShouldBe(Math.Floor(atk * 1.36), 1);
        Stat(rig, creep, DerivedStats.Def).ShouldBe(def + 15);
        rig.Of<MonsterSummoned>().Count(s => s.Owner == creep).ShouldBeInRange(2, 6, "two at a time: a phase only tops up the two that are still there");
        rig.Of<MonsterSummoned>().Where(s => s.Owner == creep).ShouldAllBe(r => r.MonsterId == Bosses.ChangeRequest);
    }

    [Fact]
    public void The_scope_creep_s_feature_creep_roots_and_the_manager_frees_the_root()
    {
        var rig = Rig();
        var manager = Player(rig, 12, 10, "job.project_manager", ("skill.clear_the_bottleneck", 1));
        var victim = Player(rig, 12, 8);
        var creep = rig.AddMonster(Db.Monsters.Get(Bosses.ScopeCreep), new GridCell(10, 8));
        rig.Ticks();

        for (var attempt = 0; attempt < 20 && !Has(rig, victim, "status.packet_loss"); attempt++) Cast(rig, creep, "skill.feature_creep", 1, victim);   // the blow can miss
        var root = Status(rig, victim, "status.packet_loss")!;
        (root.EndsAtMs - root.StartedAtMs).ShouldBe(2500);
        rig.Get(victim).CannotMove.ShouldBeTrue();
        Use(rig, manager, "skill.clear_the_bottleneck");
        rig.Get(victim).CannotMove.ShouldBeFalse();
    }

    [Fact]
    public void The_leviathan_cannot_be_moved_pulls_everyone_within_six_cells_to_itself_and_slows_the_ground()
    {
        var rig = Rig();
        const string whip = "skill.cat6_whip_lash";
        var engineer = Player(rig, 10, 3, "job.network_engineer", (whip, 5));   // five cells north
        // T-1043: the leviathan's body is 3 x 3 (hit_radius 1) and Rush Hour's six cells count from its edge, so seven cells from its cell is in reach now
        // (it was out); eight is not.
        var manager = Player(rig, 17, 12, "job.project_manager", ("skill.clear_the_bottleneck", 1));   // seven cells from its cell: six from its body
        var east = Player(rig, 16, 8);       // six cells east
        var far = Player(rig, 18, 8);        // eight cells: out of reach
        var leviathan = rig.AddMonster(Db.Monsters.Get(Bosses.Leviathan), new GridCell(10, 8));
        rig.Ticks();
        rig.Get(engineer).Weapon = new EquippedWeapon("item.cat6_whip", WeaponTypes.Spear, 0, 0, 2, null);

        // A hook does not move it (the rest of the hook still runs: it is stunned for a moment).
        Use(rig, engineer, whip, leviathan);
        rig.Get(leviathan).Cell.ShouldBe(new GridCell(10, 8), "immovable");
        rig.Of<Pulled>().ShouldBeEmpty();
        rig.TickUntil(() => !rig.Get(leviathan).CannotUseSkills, 100, "the hook's stun is over");

        // Rush Hour: a pull of four cells inside an area draws toward the area's middle, the leviathan.
        Cast(rig, leviathan, "skill.rush_hour");
        rig.Of<SkillRefused>().ShouldBeEmpty();
        rig.Get(east).Cell.ShouldBe(new GridCell(12, 8), "four cells toward it");
        rig.Get(engineer).Cell.ShouldBe(new GridCell(10, 6), "it stops at the edge of the body, not inside it (T-1043: it was 10,7, the cell next to the leviathan's own)");
        rig.Get(far).Cell.ShouldBe(new GridCell(18, 8), "eight cells from its cell, seven from its body: out of reach");
        GridDistance.Chebyshev(rig.Get(manager).Cell, new GridCell(10, 8)).ShouldBe(3, "four cells toward it, from seven");
        rig.Of<Pulled>().Select(p => p.Target).ShouldBe([engineer, east, manager], ignoreOrder: true);

        // Bumper Jam: a slow field of two cells round the spot for eight seconds, a little damage every second in it.
        var speed = Stat(rig, far, DerivedStats.MoveSpeed);
        Cast(rig, leviathan, "skill.bumper_jam", 2, cell: new GridCell(12, 10), ticks: 6);
        var zone = rig.Of<ZonePlaced>().ShouldHaveSingleItem();
        (zone.Center, zone.Radius).ShouldBe((new GridCell(12, 10), 2));
        Has(rig, east, "status.sticky_floor").ShouldBeTrue("east stands at 12,8: inside");
        Stat(rig, east, DerivedStats.MoveSpeed).ShouldBeLessThan(speed);
        Has(rig, far, "status.sticky_floor").ShouldBeFalse();
        rig.Ticks(30);
        Damage(rig, leviathan, east).Count(d => d.Result == HitResults.Status && d.Amount == 16).ShouldBeGreaterThanOrEqualTo(2, "8 + 4 a level every second in the jam");

        // The Manager's Clear Blocker takes the slow off (the jam puts it back within a second while it lasts); once the jam is over it drops by itself.
        Use(rig, manager, "skill.clear_the_bottleneck");
        rig.Of<StatusRemoved>().ShouldContain(r => r.Target == east && r.StatusId == "status.sticky_floor" && r.Reason == StatusEndReasons.Removed);
        rig.Ticks(80);
        Has(rig, east, "status.sticky_floor").ShouldBeFalse("the jam is over");
        Stat(rig, east, DerivedStats.MoveSpeed).ShouldBeGreaterThanOrEqualTo(speed);
    }

    [Fact]
    public void The_leviathan_s_phase_drags_the_party_in_and_holds_it_there()
    {
        var rig = Rig(ai: true);
        var manager = Player(rig, 25, 8, "job.project_manager", ("skill.clear_the_bottleneck", 1));
        var ranged = Player(rig, 20, 13);
        var leviathan = Brained(rig, Bosses.Leviathan, new GridCell(20, 8));

        Hp(rig, leviathan, 49, 6);

        // T-1043: dragged to the edge of its 3 x 3 body (two cells from its own cell), not onto the cell next to it.
        GridDistance.Chebyshev(rig.Get(ranged).Cell, new GridCell(20, 8)).ShouldBe(2, "five cells pulled in, as far as the body's edge");
        GridDistance.Chebyshev(rig.Get(manager).Cell, new GridCell(20, 8)).ShouldBe(2);
        Has(rig, ranged, "status.packet_loss").ShouldBeTrue("and rooted");
        Use(rig, manager, "skill.clear_the_bottleneck");
        Has(rig, ranged, "status.packet_loss").ShouldBeFalse("Clear Blocker frees the party");
    }

    [Fact]
    public void The_dragon_s_red_tape_soaks_a_tenth_of_its_hp_until_stripped_and_its_surcharge_stacks_until_the_nurse_cures_it()
    {
        var def = Db.Monsters.Get(Bosses.Dragon);
        def.Ai.Skills.Select(s => (s.SkillId, s.Chance)).ToList().ShouldBe([("skill.red_tape", 1.0), ("skill.late_penalty", 0.6)]);
        var rig = Rig();
        // T-1043: the dragon's body is 5 x 5 (hit_radius 2) and Late Penalty's three cells count from its edge: five cells from its own cell. The analyst stood
        // four cells away (out of the breath then) and stands six away now, still inside Req Gathering's range of 7, which also counts to the body.
        var analyst = Player(rig, 4, 12, "job.business_analyst", ("skill.requirement_gathering", 1));
        var nurse = Player(rig, 13, 9, "job.company_nurse", ("skill.gamot_bless", 1));
        var tank = Player(rig, 11, 8);
        var dragon = rig.AddMonster(def, new GridCell(10, 8));
        rig.Ticks();
        var maxHp = rig.Get(dragon).Vitals!.MaxHp;

        Cast(rig, dragon, "skill.red_tape");
        var tape = Status(rig, dragon, "status.red_tape")!;
        (tape.AbsorbLeft, tape.EndsAtMs - tape.StartedAtMs).ShouldBe((maxHp / 10L, 15000L));
        rig.Send(new AttackTarget(tank, dragon));
        rig.TickUntil(() => rig.Of<DamageAbsorbed>().Any(a => a.Target == dragon), 100, "a soaked hit");
        rig.Hp(dragon).ShouldBe(maxHp);
        Use(rig, analyst, "skill.requirement_gathering", dragon);
        Has(rig, dragon, "status.red_tape").ShouldBeFalse("a buff: the strip cuts it");
        rig.TickUntil(() => rig.Hp(dragon) < maxHp, 100, "a hit on its HP");
        rig.Send(new StopAttack(tank));

        // Late Penalty: fire on everyone within three cells, and a stack of Surcharge each time, five at most; a tick runs once per stack.
        Cast(rig, dragon, "skill.late_penalty");
        Stacks(rig, tank, "status.surcharge").ShouldBe(1);
        Stacks(rig, nurse, "status.surcharge").ShouldBe(1, "three cells from its cell, one from its body");
        Has(rig, analyst, "status.surcharge").ShouldBeFalse("out of the breath: four cells from its body");
        for (var i = 0; i < 6; i++) Cast(rig, dragon, "skill.late_penalty", 2);
        Stacks(rig, tank, "status.surcharge").ShouldBe(5);
        Db.Statuses.Get("status.surcharge").Tags.ShouldContain("burn");
        var from = rig.Events.Count;
        rig.Ticks(11);
        Damage(rig, dragon, tank, from).Count(d => d.Result == HitResults.Status).ShouldBeGreaterThanOrEqualTo(5, "five stacks tick in one second");

        Use(rig, nurse, "skill.gamot_bless");
        Has(rig, tank, "status.surcharge").ShouldBeFalse("every stack");
        Has(rig, nurse, "status.surcharge").ShouldBeFalse();
    }

    [Fact]
    public void The_dragon_has_three_phases_the_shield_twice_and_the_fury_last()
    {
        var rig = Rig(ai: true);
        var dragon = Brained(rig, Bosses.Dragon, new GridCell(20, 8));
        var (atk, aspd) = (Stat(rig, dragon, DerivedStats.Atk), Stat(rig, dragon, DerivedStats.Aspd));

        Hp(rig, dragon, 69);
        Has(rig, dragon, "status.red_tape").ShouldBeTrue("the first phase wraps it in forms at once, no cast");
        Has(rig, dragon, "status.deadline_fury").ShouldBeFalse();
        Hp(rig, dragon, 39);
        Hp(rig, dragon, 14);
        rig.Of<BossPhaseChanged>().Select(p => (p.Phase, p.AtHpPercent)).ShouldBe([(1, 70), (2, 40), (3, 15)]);
        Has(rig, dragon, "status.deadline_fury").ShouldBeTrue();
        Stat(rig, dragon, DerivedStats.Aspd).ShouldBe(aspd * 1.25, 1e-6);
        Stat(rig, dragon, DerivedStats.Atk).ShouldBe(Math.Floor(atk * 1.2), 1);
    }

    [Fact]
    public void An_inaanak_s_tug_stacks_kulit_which_slows_and_the_manager_frees_a_party_of_it()
    {
        var rig = Rig();
        var manager = Player(rig, 12, 10, "job.project_manager", ("skill.clear_the_bottleneck", 1));
        var victim = Player(rig, 11, 8);
        var inaanak = rig.AddMonster(Db.Monsters.Get(Bosses.Inaanak), new GridCell(10, 8));
        rig.Ticks();
        var speed = Stat(rig, victim, DerivedStats.MoveSpeed);

        for (var attempt = 0; attempt < 40 && Stacks(rig, victim, "status.kulit") < 3; attempt++) Cast(rig, inaanak, "skill.namamasko", 1, victim);   // a tug can miss
        Stacks(rig, victim, "status.kulit").ShouldBe(3);
        Stat(rig, victim, DerivedStats.MoveSpeed).ShouldBe(speed * 0.85, 1e-6, "5% a stack");
        (Db.Statuses.Get("status.kulit").MaxStacks, Db.Statuses.Get("status.kulit").Tags.Contains("slow")).ShouldBe((10, true));

        Use(rig, manager, "skill.clear_the_bottleneck");
        Has(rig, victim, "status.kulit").ShouldBeFalse();
        Stat(rig, victim, DerivedStats.MoveSpeed).ShouldBeGreaterThanOrEqualTo(speed);
    }

    // ---- the rules around them ----

    [Fact]
    public void Auto_battle_leaves_a_boss_alone_unless_the_player_asks_for_bosses()
    {
        var leviathan = Db.Monsters.Get(Bosses.Leviathan);
        foreach (var boss in Db.Monsters.All.Where(m => m.Boss))
        {
            AutopilotRules.Fights(Db.Balance.AutoBattle, AutoBattleFilters.Nearby, 99, boss.Level, boss.Boss, false).ShouldBeFalse(boss.Id);
            AutopilotRules.Fights(Db.Balance.AutoBattle, AutoBattleFilters.Attackers, 99, boss.Level, boss.Boss, true).ShouldBeFalse(boss.Id + ": not even one that hit the character");
            AutopilotRules.Fights(Db.Balance.AutoBattle, AutoBattleFilters.WithBosses, boss.Level, boss.Level, boss.Boss, false).ShouldBeTrue(boss.Id);
        }

        // On a real map. T-1020 changed this part: it stood a character beside the leviathan's bay on the skywalk, and the nine now stand in private instances,
        // where auto-battle does not run at all (InstanceTests). The bosses left on a shared map are the December horde, so the same rule is shown on them: in
        // December, in the annex, at their level, auto-battle fights none of them, although they attack; asked for bosses, it does.
        var december = Cal.Mnl(2026, 12, 7, 14);
        var anchor = new GridCell(6, 3);
        var rig = new Game.Tests.Instances.InstanceRig(Db, utcNowMs: december);
        var player = rig.Join(anchor, Bosses.Map);
        rig.Progress(player).BaseLevel = Db.Monsters.Get(Bosses.Inaanak).Level;
        Sturdy(rig, player);
        var horde = rig.World.GetInstance(Bosses.Map).Entities.Where(e => e.Kind == EntityKind.Monster && e.DefinitionId == Bosses.Inaanak).ToList();
        horde.Count.ShouldBe(15);
        horde.Count(e => GridDistance.Chebyshev(e.Cell, anchor) <= Db.Balance.AutoBattle.RadiusCells).ShouldBeGreaterThanOrEqualTo(1, "a boss is inside the run's area");
        rig.Send(new StartAutopilot(player, [], [], AutoBattleFilters.Nearby));
        rig.Ticks(400);
        var hordeIds = horde.Select(e => e.Id).ToHashSet();
        rig.Of<AttackStarted>().Where(a => a.Attacker == player).ShouldAllBe(a => !hordeIds.Contains(a.Target), "it may fight the concourse's ordinary monsters that come near, never an inaanak");
        rig.Of<MonsterKilled>().ShouldNotContain(k => k.MonsterId == Bosses.Inaanak);
        horde.ShouldAllBe(e => !e.Dead && e.Vitals!.Hp == e.Vitals.MaxHp);

        // Asked for bosses, the same character fights the one in its area.
        var asked = new Game.Tests.Instances.InstanceRig(Db, utcNowMs: december);
        var second = asked.Join(anchor, Bosses.Map);
        asked.Progress(second).BaseLevel = Db.Monsters.Get(Bosses.Inaanak).Level;
        Sturdy(asked, second);
        asked.Send(new StartAutopilot(second, [], [], AutoBattleFilters.WithBosses));
        var askedHorde = asked.World.GetInstance(Bosses.Map).Entities.Where(e => e.Kind == EntityKind.Monster && e.DefinitionId == Bosses.Inaanak).Select(e => e.Id).ToHashSet();
        asked.TickUntil(() => asked.Of<AttackStarted>().Any(a => a.Attacker == second && askedHorde.Contains(a.Target)), 1_200, "the fight with a boss it was asked for");
    }

    /// <summary>Enough HP that fifteen inaanaks do not end the run by killing or nearly killing the character.</summary>
    private static void Sturdy(Game.Tests.Instances.InstanceRig rig, EntityId player)
    {
        rig.Get(player).Stats!.Modifiers.Add("test:sturdy", DerivedStats.MaxHp, ModifierOp.Flat, 5_000_000);
        rig.Ticks();
        rig.Get(player).Vitals!.Hp = rig.Get(player).Vitals!.MaxHp;
    }

    private static QuestRig At(long? utcMs, out WorldTime time)
    {
        time = new WorldTime();
        if (utcMs is { } now) time.Advance(now);
        var rig = new QuestRig(worldTime: time);
        rig.Ticks(3);
        return rig;
    }

    private static List<Entity> Horde(QuestRig rig) =>
        rig.World.GetInstance(Bosses.Map).Entities.Where(e => e.Kind == EntityKind.Monster && e.DefinitionId == Bosses.Inaanak && !e.Dead).ToList();

    private static int Others(QuestRig rig) =>
        rig.World.GetInstance(Bosses.Map).Entities.Count(e => e.Kind == EntityKind.Monster && e.DefinitionId != Bosses.Inaanak);

    [Fact]
    public void The_horde_of_fifteen_is_on_the_skywalk_only_in_december_with_its_event()
    {
        var pamasko = Db.LiveEvents.Get("event.pamasko_rush");
        (pamasko.ScheduleId, pamasko.Name, pamasko.Bonuses.Count).ShouldBe(("schedule.december", "Pamasko Rush", 0));
        Db.Monsters.Get(Bosses.Inaanak).ScheduleId.ShouldBe(pamasko.ScheduleId, "the horde and its event keep one schedule");
        new[] { pamasko.StartAnnouncement!, pamasko.EndAnnouncement! }.ShouldAllBe(a => a.Length <= 80);

        // The last minute of November: nobody. The first of December: fifteen at once, in the annex, and the event is announced.
        var rig = At(Cal.Mnl(2026, 11, 30, 23, 59), out var time);
        Horde(rig).ShouldBeEmpty();
        var others = Others(rig);
        others.ShouldBe(41, "the map's 41 are there in every month (T-1020: the nine bosses are in the dungeons now)");
        rig.Of<LiveEventStarted>().ShouldBeEmpty();

        time.Advance(Cal.Mnl(2026, 12, 1, 0));
        rig.Ticks(4);
        var horde = Horde(rig);
        horde.Count.ShouldBe(15);
        horde.ShouldAllBe(e => Bosses.Annex.Contains(e.Cell.X, e.Cell.Y));
        rig.Of<LiveEventStarted>().Select(e => e.EventId).ShouldContain("event.pamasko_rush");
        rig.Of<EntitySpawned>().Count(e => e.DefinitionId == Bosses.Inaanak).ShouldBe(15);

        // One that is killed comes back after its three minutes, while December lasts; the area never holds more than fifteen.
        time.Advance(Cal.Mnl(2026, 12, 25, 12));
        rig.Ticks(4);
        Horde(rig).Count.ShouldBe(15);
        Others(rig).ShouldBe(others);

        // The first of January: they are gone, slots and all, and the event says so. Next December they are back.
        time.Advance(Cal.Mnl(2027, 1, 1, 0));
        rig.Ticks(4);
        Horde(rig).ShouldBeEmpty();
        Others(rig).ShouldBe(others, "nobody else left with them");
        rig.Of<LiveEventEnded>().Select(e => e.EventId).ShouldContain("event.pamasko_rush");
        rig.Of<MonsterKilled>().ShouldBeEmpty("sent home, not killed: no credit and no drops");
        time.Advance(Cal.Mnl(2027, 12, 1, 0));
        rig.Ticks(4);
        Horde(rig).Count.ShouldBe(15);
        rig.Log.Lines.ShouldNotContain(l => l.StartsWith("ERROR", StringComparison.Ordinal));

        // A server that starts in December has them from its first ticks; one that does not know the time has none.
        Horde(At(Cal.Mnl(2026, 12, 7, 14), out _)).Count.ShouldBe(15);
        Horde(At(null, out _)).ShouldBeEmpty();
    }

    /// <summary>
    /// The horde's slots draw no random number while its schedule is off: every other monster of the skywalk spawns on the same cell, facing the same way,
    /// whether the map's grid has the horde's spawn entry or not (the entry is the fourth of the list, so most of the others come after it).
    /// </summary>
    [Fact]
    public void Out_of_season_the_horde_s_spawn_entry_draws_no_random_number()
    {
        static List<(string?, GridCell, string)> Spawned(MapGrid grid)
        {
            var world = new GameWorld([grid], Game.Server.Hosting.ServerPipeline.Create(Db), 99, new ManualClock(), new ListLog());
            var instance = world.GetInstance(Bosses.Map);
            instance.Tick();
            instance.Tick();
            return instance.Entities.Where(e => e.Kind == EntityKind.Monster).Select(e => (e.DefinitionId, e.Cell, e.Facing)).ToList();
        }

        var grid = Db.GetGrid(Bosses.Map);
        grid.Spawns.Select(s => s.MonsterId).ToList().IndexOf(Bosses.Inaanak).ShouldBe(3);
        var file = GridFileJson.Read(File.ReadAllText(Path.Combine(RepoRoot(), "content", "maps", "skywalk.grid.json")));
        var without = MapGrid.Create(file with { Spawns = file.Spawns.Where(s => s.MonsterId != Bosses.Inaanak).ToList() });

        var with = Spawned(grid);
        with.Count.ShouldBe(41);   // T-1020: 50 while the nine bosses stood here
        with.ShouldNotContain(m => m.Item1 == Bosses.Inaanak);
        with.ShouldBe(Spawned(without));
    }
}
