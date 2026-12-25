using Game.Content.Loading;
using Game.Content.Validation;
using Game.Server.Events;
using Game.Server.World;
using Game.Server.World.Combat;
using Game.Server.World.Effects;
using Game.Server.World.GroundZones;
using Game.Server.World.Inventory;
using Game.Server.World.Monsters;
using Game.Server.World.Party;
using Game.Server.World.Quests;
using Game.Server.World.Triggers;
using Game.Shared.Definitions;
using Game.Shared.Effects;
using Game.Shared.Progression;
using Game.Shared.Protocol;
using Game.Shared.Stats;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.Server;
using Game.Tests.World;

namespace Game.Tests.Content;

/// <summary>
/// T-1013: the last five office jobs of the game's brief (Software Developer, Billing and Collection, Human Resource, Business Analyst, Network Engineer) as
/// the real <c>content/</c>: the job change, the skill trees, the regularization quests, and each of the twenty skills cast on the server doing what the brief
/// says within the engine's stated limits. Nothing here defines game content: the probes below are what a test needs around it (a bolt, a fixed hit, a gust
/// that meets a weakness, a monster skill with a cast time).
/// The numbers are made round on purpose: every player has an ATK and a MATK of exactly 100, always hits and never crits by chance; the dummy has a DEF of 50
/// and no MDEF, so a magic hit is 100 before its skill's multiplier (<c>magic_damage</c>: 100 * 100 / (100 + 0)) and a physical one 40.
/// A physical skill still rolls to hit and <c>formulas.yaml</c> caps that chance at 95%, so a test that needs the blow itself asks for one that landed
/// (<see cref="Landed"/>): a miss is cast again, past the cooldown.
/// </summary>
public class OfficeJobsMagicTests
{
    private const string Developer = "job.spellbinder";
    private const string Billing = "job.billing_collection";
    private const string Hr = "job.human_resources";
    private const string Analyst = "job.business_analyst";
    private const string Network = "job.network_engineer";
    private const string Trainee = "job.wanderer";
    private const string LampMoth = "monster.duskwing_moth";

    private const string Bolt = "skill.m_bolt";
    private const string Poke = "skill.m_poke";
    private const string Gust = "skill.m_gust";
    private const string SlowBolt = "skill.m_slow_bolt";
    private const string Duck = "monster.rubber_duck";
    private const int MaxHp = 1000;
    private const int MaxSp = 200;
    private const int DummyDef = 50;
    private const int MagicHit = 100;    // 100 * 100 / (100 + 0 * 3)
    private const int PlainHit = 40;     // 100 * 100 / (100 + 50 * 3)

    /// <summary>The four skills the brief gives each job, in tree order.</summary>
    private static readonly IReadOnlyDictionary<string, string[]> BriefSkills = new Dictionary<string, string[]>
    {
        [Developer] = ["skill.deploy_on_friday", "skill.infinite_loop", "skill.hard_reboot", "skill.stack_overflow"],
        [Billing] = ["skill.thirty_day_past_due", "skill.garnish_assets", "skill.final_demand_letter", "skill.compound_interest"],
        [Hr] = ["skill.notice_to_explain", "skill.performance_improvement_plan", "skill.mandatory_seminar", "skill.compliance_aura"],
        [Analyst] = ["skill.requirement_gathering", "skill.gap_analysis", "skill.user_acceptance_testing", "skill.root_cause_analysis"],
        [Network] = ["skill.firewall", "skill.ping_spike", "skill.cat6_whip_lash", "skill.redundant_routing"],
    };

    /// <summary>The template's four skills of the caster, which the Software Developer keeps (tests, golden files and the scripted client runs name them).</summary>
    private static readonly string[] TemplateDeveloperSkills = ["skill.ember_bolt", "skill.mana_font", "skill.cleanse", "skill.call_seedling"];

    private static readonly IReadOnlyDictionary<string, string> ChangeQuests = new Dictionary<string, string>
    {
        [Developer] = "quest.dev_regularization",   // T-1076: "Bug Bash", like every other office job
        [Billing] = "quest.billing_regularization",
        [Hr] = "quest.hr_regularization",
        [Analyst] = "quest.analyst_regularization",
        [Network] = "quest.network_regularization",
    };

    /// <summary>Each new job's starter weapon with its type, and its second piece of gear with the slots it fits.</summary>
    private static readonly IReadOnlyDictionary<string, (string Item, string Type, string Second, string[] Slots)> Gear = new Dictionary<string, (string, string, string, string[])>
    {
        [Developer] = ("item.oak_staff", WeaponTypes.Staff, "item.dual_monitor_cape", [EquipSlots.Accessory1, EquipSlots.Accessory2]),   // the template's "Loud Keyboard"
        [Billing] = ("item.invoice_chains", WeaponTypes.Knuckle, "item.barcode_scanner", [EquipSlots.Accessory1, EquipSlots.Accessory2]),
        [Hr] = ("item.employee_handbook", WeaponTypes.Staff, "item.red_ink_pen", [EquipSlots.Accessory1, EquipSlots.Accessory2]),
        [Analyst] = ("item.process_flowchart", WeaponTypes.Staff, "item.laser_stylus", [EquipSlots.Accessory1, EquipSlots.Accessory2]),
        [Network] = ("item.cat6_whip", WeaponTypes.Spear, "item.router_shield", [EquipSlots.Shield]),
    };

    public static TheoryData<string> Jobs => new() { Developer, Billing, Hr, Analyst, Network };

    public static TheoryData<string> NewJobs => new() { Billing, Hr, Analyst, Network };

    /// <summary>T-1076: the jobs earned through a regularization quest; since then the Software Developer is one of them.</summary>
    public static TheoryData<string> RegularizedJobs => new() { Developer, Billing, Hr, Analyst, Network };

    // ---- the rig: the real content's skills and statuses, plus the probes ----

    private static MonsterDef NoMdef(MonsterDef def) =>
        def with { Stats = new Dictionary<string, double>(def.Stats) { [DerivedStats.Matk] = 100, [DerivedStats.Mdef] = 0 } };

    private static readonly MonsterDef Dummy = NoMdef(TestCombat.Monster("monster.m_dummy", maxHp: 1_000_000, atk: 1, def: DummyDef, aspd: 0.001));
    private static readonly MonsterDef Fixed = Dummy with { Id = "monster.m_fixed", Immovable = true };
    private static readonly MonsterDef Earthen = Dummy with { Id = "monster.m_earthen", Element = Elements.Earth };
    private static readonly MonsterDef Slugger = NoMdef(TestCombat.Monster("monster.m_slugger", maxHp: 1_000_000, atk: 100, def: DummyDef, aspd: 1));
    private static readonly MonsterDef Biter = NoMdef(TestCombat.Monster("monster.m_biter", maxHp: 1_000_000, atk: 30, aspd: 2, aggressive: true, aggroRange: 6));

    private static readonly MonsterDef Channeler = NoMdef(TestCombat.Monster("monster.m_channeler", maxHp: 1_000_000, atk: 1, aspd: 2, aggressive: true, aggroRange: 5)) with
    {
        Ai = new MonsterAiDef { Aggressive = true, AggroRange = 5, ChaseRange = 30, Skills = [new MonsterSkillDef { SkillId = SlowBolt, Chance = 1 }] },
    };

    private static SkillDef Probe(string id, params EffectDef[] effects) => new()
    {
        Id = id, Name = id, MaxLevel = 5, SpCost = "0", Target = new SkillTargetDef { Range = 30, Friendly = false }, Effects = effects,
    };

    private static readonly SkillDef[] Probes =
    [
        Probe(Bolt, new DamageEffect { Magic = true, Multiplier = "1" }),
        Probe(Poke, new DamageEffect { Amount = "50" }),
        Probe(Gust, new DamageEffect { Magic = true, Multiplier = "1", Element = Elements.Wind }),
        Probe(SlowBolt, new DamageEffect { Magic = true, Multiplier = "0.01" }) with { CastTimeMs = "2000", CooldownMs = "3000" },
    ];

    private static Game.Content.Registry.ContentDatabase Db => TestGrids.SampleContent;

    private static readonly Lazy<EffectLibrary> Library = new(() =>
        new EffectLibrary(Db.Skills.All.Concat(Probes), Db.Items.All, Db.Statuses.All, Db.Dialogue.All, Db.Quests.All));

    private static CombatRig Rig(PartyRoster? parties = null, bool ai = false, ulong seed = 1) =>
        new(TestCombat.Open(40, 12), [Dummy, Fixed, Earthen, Slugger, Biter, Channeler, Db.Monsters.Get(Duck)], TestCombat.Balance(), ai: ai, seed: seed,
            effects: Library.Value, parties: parties, triggers: true, content: Db, auras: true, zones: true);

    /// <summary>
    /// 1000 HP, 200 SP, no regeneration; an ATK and a MATK of exactly 100, a HIT at the formulas' cap of 95% and a CRIT of exactly 0, all as flat modifiers so
    /// that a buff's percent still shows. Attack speed and movement speed keep their formulas.
    /// </summary>
    private static StatSheet Sheet()
    {
        var sheet = TestCombat.PlayerSheet(aspd: null, speed: null, maxHp: MaxHp, hpRegen: 0, spRegen: 0, maxSp: MaxSp);
        sheet.Modifiers.Add("test", DerivedStats.Atk, ModifierOp.Flat, 100 - sheet.Get(DerivedStats.Atk));
        sheet.Modifiers.Add("test", DerivedStats.Matk, ModifierOp.Flat, 100 - sheet.Get(DerivedStats.Matk));
        sheet.Modifiers.Add("test", DerivedStats.Hit, ModifierOp.Flat, 1000);
        sheet.Modifiers.Add("test", DerivedStats.Crit, ModifierOp.Flat, -sheet.Get(DerivedStats.Crit));
        sheet.Get(DerivedStats.Atk).ShouldBe(100);
        sheet.Get(DerivedStats.Matk).ShouldBe(100);
        sheet.Get(DerivedStats.Crit).ShouldBe(0);
        return sheet;
    }

    /// <summary>A player of <paramref name="job"/> that has learned <paramref name="skills"/> before it enters, as a loaded character has.</summary>
    private static EntityId Player(CombatRig rig, int x, int y, string job = Trainee, params (string Skill, int Level)[] skills)
    {
        var id = rig.AddPlayer(new GridCell(x, y), Sheet());
        var state = rig.Progressions.GetOrCreate(id, () => new ProgressionRules(rig.Content.Balance, rig.Content.Progression).NewCharacter(rig.Content.Balance.NewCharacter.StartJobId));
        state.JobId = job;
        foreach (var (skill, level) in skills) state.Skills[skill] = level;
        return id;
    }

    private static ProgressionState State(CombatRig rig, EntityId player) =>
        rig.Progressions.TryGet(player, out var state) ? state : throw new InvalidOperationException("no progression");

    /// <summary>A player's own order, through the intent queue: learned level, weapon, SP, cast time and cooldown all count. Runs until the skill resolved.</summary>
    private static void Use(CombatRig rig, EntityId player, string skill, EntityId? target = null, GridCell? cell = null)
    {
        var used = rig.Of<SkillUsed>().Count(u => u.Caster == player && u.SkillId == skill);
        rig.Send(new UseSkill(player, skill, 0, target, cell));
        rig.TickUntil(() => rig.Of<SkillUsed>().Count(u => u.Caster == player && u.SkillId == skill) > used, 60, skill + " resolved");
        rig.Ticks(2);
        rig.Of<SkillRefused>().ShouldBeEmpty();
    }

    /// <summary>A skill as combat is asked for it, past the intent's checks (cooldown, SP): for a second cast at once, and for the probes nobody learned.</summary>
    private static void Request(CombatRig rig, EntityId caster, string skill, EntityId? target, int level = 1, int ticks = 3, GridCell? cell = null)
    {
        rig.Instance.Events.Publish(new SkillRequested(caster, skill, level, target, cell, rig.Now));
        rig.Ticks(ticks);
        rig.Of<SkillRefused>().ShouldBeEmpty();
    }

    /// <summary>A status put on <paramref name="target"/> by <paramref name="source"/> through the one effect runner, as a skill's <c>apply_status</c> would.</summary>
    private static void Apply(CombatRig rig, EntityId source, EntityId target, string status, int ms, int level = 1) =>
        rig.Combat.Runner!.Run(CompiledEffect.CompileList([TestEffects.Apply(status, ms.ToString())]), Actor(rig, source), target.Value, null, level);

    private static EffectActor Actor(CombatRig rig, EntityId id)
    {
        var e = rig.Get(id);
        return new EffectActor(id.Value, e.Stats!, e.Cell, e.Facing, e.Dead, e.OnPlayerSide);
    }

    private static ActiveStatus? Status(CombatRig rig, EntityId id, string status) => rig.Get(id).Statuses?.Find(status);

    private static bool Has(CombatRig rig, EntityId id, string status) => Status(rig, id, status) is not null;

    private static int Stacks(CombatRig rig, EntityId id, string status) => Status(rig, id, status)?.Stacks ?? 0;

    private static double Stat(CombatRig rig, EntityId id, string stat) => rig.Get(id).Stats!.Get(stat);

    private static int Floor(double value) => (int)Math.Floor(value + 1e-9);

    /// <summary>The hits of skills and attacks (not the ticks of statuses, zones and triggers) of <paramref name="source"/> on <paramref name="target"/>.</summary>
    private static List<DamageDealt> Hits(CombatRig rig, EntityId source, EntityId target) =>
        rig.Of<DamageDealt>().Where(d => d.Source == source && d.Target == target && d.Result != HitResults.Status).ToList();

    /// <summary>The status damage (a tick of a status or a zone, an echo) credited to <paramref name="source"/> on <paramref name="target"/>.</summary>
    private static List<DamageDealt> Ticks(CombatRig rig, EntityId source, EntityId target, int from = 0) =>
        rig.Events.Skip(from).Select(e => e.Event).OfType<DamageDealt>().Where(d => d.Source == source && d.Target == target && d.Result == HitResults.Status).ToList();

    /// <summary>
    /// The blow of <paramref name="skill"/> on <paramref name="target"/> that landed, among the events from <paramref name="from"/> on: the one already there
    /// (a player's own cast), else the skill is asked for again until one lands (5% of the blows miss).
    /// </summary>
    private static DamageDealt Landed(CombatRig rig, EntityId caster, string skill, EntityId target, int level, int from = 0)
    {
        for (var attempt = 0; attempt < 20; attempt++)
        {
            var hit = rig.Events.Skip(from).Select(e => e.Event).OfType<DamageDealt>()
                .LastOrDefault(d => d.Source == caster && d.Target == target && d.Result is HitResults.Hit or HitResults.Crit);
            if (hit is not null) return hit;
            Request(rig, caster, skill, target, level);
        }
        throw new ShouldAssertException(skill + " never landed");
    }

    /// <summary>A monster the AI knows of: <c>AddMonster</c> has no spawner to announce it.</summary>
    private static EntityId Brained(CombatRig rig, MonsterDef def, GridCell cell)
    {
        var id = rig.AddMonster(def, cell);
        rig.Ticks();
        rig.Instance.Events.Publish(new EntitySpawned(id, EntityKind.Monster, def.Id, cell, -1));
        rig.Ticks();
        return id;
    }

    // ---- the content itself ----

    [Fact]
    public void The_content_with_the_five_jobs_is_valid_against_the_default_theme()
    {
        var root = RepoRoot();
        var keys = AssetManifest.LoadKeys(AssetManifest.PathFor(Path.Combine(root, "themes"), "default"));
        var report = ContentValidator.Validate(Db, Path.Combine(root, "content"), keys, ContentValidator.DefaultRules);

        report.Issues.ShouldBeEmpty(string.Join("\n", report.Issues));
    }

    [Fact]
    public void With_these_five_the_trainee_has_the_thirteen_jobs_of_the_brief_to_choose_from()
    {
        var office = Db.Jobs.All.Where(j => j.ParentJobId == Trainee).Select(j => j.Id).ToArray();
        office.Length.ShouldBe(13);
        foreach (var job in new[] { Developer, Billing, Hr, Analyst, Network }) office.ShouldContain(job);
        Db.Jobs.All.Count.ShouldBe(14, "the thirteen and the Trainee");
        Db.Jobs.All.Select(j => j.Name).ShouldBeUnique();
    }

    [Theory]
    [MemberData(nameof(NewJobs))]
    public void Each_new_job_hangs_under_the_trainee_with_its_brief_skills_complete(string jobId)
    {
        var job = Db.Jobs.Get(jobId);
        job.ParentJobId.ShouldBe(Trainee);
        (job.Requirements!.MinBaseLevel, job.Requirements.MinJobLevel, job.Requirements.RequiresUnlock).ShouldBe((10, 8, true));
        job.Requirements.QuestIds.ShouldBe([ChangeQuests[jobId]]);
        job.StatBonuses.ShouldNotBeEmpty();
        job.StatBonuses.Select(b => b.Stat).ShouldNotContain(DerivedStats.MaxHp, "only the tank gets HP from its job");
        job.WeaponTypes.ShouldContain(WeaponTypes.Unarmed);
        job.Look!.ClothColor.ShouldNotBeNullOrEmpty();
        job.IconAssetKey.ShouldBe("icon." + jobId);
        job.Description!.Length.ShouldBeLessThanOrEqualTo(82, "ADR-005 point 6");
        job.Skills.Select(s => s.SkillId).ShouldBe(BriefSkills[jobId]);
        Db.Jobs.All.Select(j => j.Look!.ClothColor).ShouldBeUnique();

        BriefSkillsAreComplete(job);
    }

    [Fact]
    public void The_Software_Developer_asks_what_every_office_job_asks_keeps_its_four_template_skills_and_gains_the_four_of_the_brief()
    {
        var job = Db.Jobs.Get(Developer);
        job.Name.ShouldBe("Software Developer");
        job.ParentJobId.ShouldBe(Trainee);
        // T-1076 (D-1067 §5): base 10, job 8, its regularization quest and an unlock, as the other twelve; it asked for base 5, job 5 and no quest before.
        (job.Requirements!.MinBaseLevel, job.Requirements.MinJobLevel, job.Requirements.RequiresUnlock).ShouldBe((10, 8, true));
        job.Requirements.QuestIds.ShouldBe([ChangeQuests[Developer]]);
        job.Skills.Select(s => s.SkillId).ShouldBe([.. TemplateDeveloperSkills, .. BriefSkills[Developer]]);
        job.Skills.Take(4).Select(s => s.MaxLevel).ShouldBe([10, 5, 1, 3]);

        BriefSkillsAreComplete(job);

        // Its second piece of gear; the keyboard staff it had already (item.oak_staff, "Loud Keyboard").
        var cape = Db.Items.Get("item.dual_monitor_cape");
        cape.Equip!.JobIds.ShouldBe([Developer]);
        cape.Equip.Slots.ShouldBe([EquipSlots.Accessory1, EquipSlots.Accessory2]);
        Db.Shops.Get("shop.meadow_goods").Stock.Select(s => s.ItemId).ShouldContain(cape.Id);
        Db.Items.Get("item.oak_staff").Equip!.JobIds.ShouldBe([Developer]);
    }

    private static void BriefSkillsAreComplete(JobDef job)
    {
        foreach (var entry in job.Skills.Where(s => BriefSkills[job.Id].Contains(s.SkillId)))
        {
            var skill = Db.Skills.Get(entry.SkillId);
            skill.Name.ShouldNotBeNullOrWhiteSpace(skill.Id);
            skill.Name.Length.ShouldBeLessThanOrEqualTo(14, skill.Id + ": ADR-005 point 6");
            skill.Name.Split(' ').ShouldAllBe(word => word.Length <= 9, skill.Id + ": ADR-005 point 6");
            skill.Description.ShouldNotBeNullOrWhiteSpace(skill.Id);
            skill.Description!.Length.ShouldBeLessThanOrEqualTo(85, skill.Id + ": ADR-005 point 6");
            skill.IconAssetKey.ShouldBe("icon." + skill.Id, "its own icon key");
            entry.MaxLevel.ShouldBe(skill.MaxLevel, skill.Id);
            if (skill.Passive)
            {
                (skill.PassiveModifiers.Count + skill.Triggers.Count + skill.Auras.Count).ShouldBeGreaterThan(0, skill.Id);
            }
            else
            {
                skill.Effects.ShouldNotBeEmpty(skill.Id);
                skill.SpCost.ShouldNotBe("0", skill.Id);
                skill.CooldownMs.ShouldNotBe("0", skill.Id);
                skill.AnimationId.ShouldBeOneOf(AnimationIds.Cast, AnimationIds.Attack);
                foreach (var type in skill.WeaponTypes) job.WeaponTypes.ShouldContain(type, skill.Id + ": the job can hold what its skill needs");
            }
        }
        Db.Skills.All.Select(s => s.Name).ShouldBeUnique();
        Db.Statuses.All.Select(s => s.Name).ShouldBeUnique();
        Db.Statuses.All.ShouldAllBe(s => s.Description == null || s.Description.Length <= 68, "ADR-005 point 6");
    }

    [Fact]
    public void Each_new_job_has_a_starter_weapon_of_a_type_it_may_hold_that_the_shop_sells_and_its_quest_gives()
    {
        var stock = Db.Shops.Get("shop.meadow_goods").Stock.Select(s => s.ItemId).ToArray();
        foreach (var (jobId, (itemId, type, secondId, slots)) in Gear)
        {
            var item = Db.Items.Get(itemId);
            item.Equip!.WeaponType.ShouldBe(type);
            item.Equip.JobIds.ShouldBe([jobId]);
            Db.Jobs.Get(jobId).WeaponTypes.ShouldContain(type);
            stock.ShouldContain(itemId);
            Db.Quests.Get(ChangeQuests[jobId]).Rewards.OfType<ItemReward>().Select(r => r.ItemId).ShouldBe([itemId]);
            Db.Quests.Get(ChangeQuests[jobId]).Rewards.OfType<UnlockJobReward>().Select(r => r.JobId).ShouldBe([jobId]);

            var second = Db.Items.Get(secondId);
            second.Equip!.Slots.ShouldBe(slots);
            second.Equip.JobIds.ShouldBe([jobId]);
            stock.ShouldContain(secondId);
        }
        // The cable whip is a spear held in one hand, so the router fits on the other arm; a staff takes both.
        Db.Balance.Inventory.TwoHandedWeaponTypes.ShouldNotContain(WeaponTypes.Spear);
        Db.Balance.Inventory.TwoHandedWeaponTypes.ShouldNotContain(WeaponTypes.Knuckle);
        Db.Balance.Inventory.TwoHandedWeaponTypes.ShouldContain(WeaponTypes.Staff);
        // The regularization quests leave the Mosquito Wing alone (one drop is its only use, which a validator test relies on).
        Db.Quests.All.SelectMany(q => q.Steps).SelectMany(s => s.Objectives).OfType<CollectObjective>().ShouldAllBe(o => o.ItemId != "item.wasp_stinger");
    }

    [Fact]
    public void The_rubber_duck_is_a_decoy_that_gives_nothing_and_no_map_spawns_it()
    {
        var duck = Db.Monsters.Get(Duck);
        (duck.BaseExp, duck.JobExp).ShouldBe((0L, 0L));
        duck.DropTableIds.ShouldBeEmpty();
        duck.Stats[DerivedStats.Atk].ShouldBe(1);
        duck.Ai.Skills.Select(s => s.SkillId).ShouldBe(["skill.rubber_duck_squeak"]);
        Db.Grids.Values.SelectMany(g => g.Spawns).ShouldAllBe(s => s.MonsterId != Duck);
        Db.Skills.Get("skill.hard_reboot").Effects.OfType<SummonEffect>().Single().MonsterId.ShouldBe(Duck);
    }

    // ---- the job change ----

    [Theory]
    [MemberData(nameof(RegularizedJobs))]
    public void A_trainee_that_meets_the_requirements_changes_job_and_one_that_was_not_unlocked_does_not(string jobId)
    {
        var rig = Rig();
        var player = Player(rig, 2, 2);
        rig.Ticks();
        var state = State(rig, player);
        var requirements = Db.Jobs.Get(jobId).Requirements!;
        state.BaseLevel = requirements.MinBaseLevel;
        state.JobLevel = requirements.MinJobLevel;

        rig.Send(new ChangeJob(player, jobId));
        rig.Ticks(2);
        rig.Of<JobChangeRefused>().Single().Reason.ShouldBe(SkillReasons.QuestNotCompleted);
        state.JobId.ShouldBe(Trainee);

        foreach (var quest in requirements.QuestIds) state.CompletedQuests.Add(quest);
        state.UnlockedJobs.Add(jobId);   // what the quest's unlock_job reward does
        rig.Send(new ChangeJob(player, jobId));
        rig.Ticks(2);

        state.JobId.ShouldBe(jobId);
        state.JobLevel.ShouldBe(1);
        rig.Of<JobChangeRefused>().Count.ShouldBe(1);
    }

    [Fact]
    public void A_trainee_becomes_a_Software_Developer_only_at_base_ten_and_job_eight_with_the_bug_bash_done_and_the_job_unlocked()
    {
        // T-1076: replaces "a trainee still becomes a Software Developer at level five without a quest"; each requirement is refused by its own reason, in order.
        var rig = Rig();
        var player = Player(rig, 2, 2);
        rig.Ticks();
        var state = State(rig, player);

        void Refused(string reason)
        {
            var before = rig.Of<JobChangeRefused>().Count;
            rig.Send(new ChangeJob(player, Developer));
            rig.Ticks(2);
            rig.Of<JobChangeRefused>().Count.ShouldBe(before + 1);
            rig.Of<JobChangeRefused>().Last().Reason.ShouldBe(reason);
            state.JobId.ShouldBe(Trainee);
        }

        (state.BaseLevel, state.JobLevel) = (5, 5);
        Refused(SkillReasons.BaseLevelTooLow);   // the old rule's level is no longer enough
        (state.BaseLevel, state.JobLevel) = (9, 8);
        Refused(SkillReasons.BaseLevelTooLow);
        (state.BaseLevel, state.JobLevel) = (10, 7);
        Refused(SkillReasons.JobLevelTooLow);
        state.JobLevel = 8;
        Refused(SkillReasons.QuestNotCompleted);
        state.CompletedQuests.Add(ChangeQuests[Developer]);
        Refused(SkillReasons.NotUnlocked);

        state.UnlockedJobs.Add(Developer);   // what the quest's unlock_job reward does
        var refusals = rig.Of<JobChangeRefused>().Count;
        rig.Send(new ChangeJob(player, Developer));
        rig.Ticks(2);
        state.JobId.ShouldBe(Developer);
        state.JobLevel.ShouldBe(1);
        rig.Of<JobChangeRefused>().Count.ShouldBe(refusals);
    }

    [Fact]
    public void The_bug_bash_is_the_regularization_of_the_others_with_five_lamp_moths_of_the_basement_parking()
    {
        var bash = Db.Quests.Get(ChangeQuests[Developer]);
        var other = Db.Quests.Get(ChangeQuests[Network]);
        bash.Name.ShouldBe("Bug Bash");
        bash.GiverNpcId.ShouldBe("npc.dev_lead");
        bash.Repeatable.ShouldBeFalse();
        bash.Prerequisites.MinBaseLevel.ShouldBe(other.Prerequisites.MinBaseLevel);
        bash.Prerequisites.JobIds.ShouldBe(other.Prerequisites.JobIds);
        bash.Steps[0].Objectives.OfType<LevelObjective>().Single().BaseLevel.ShouldBe(Db.Jobs.Get(Developer).Requirements!.MinBaseLevel);
        var kill = bash.Steps[^1].Objectives.OfType<KillObjective>().Single();
        (kill.MonsterId, kill.Count).ShouldBe((LampMoth, 5));
        Db.Monsters.Get(LampMoth).Name.ShouldBe("Lamp Moth");
        Db.GetGrid("map.thistle_hollow").Spawns.ShouldContain(s => s.MonsterId == LampMoth, "the moths are found in the Basement Parking");
        Db.Maps.Get("map.thistle_hollow").Name.ShouldBe("Basement Parking");
        bash.Rewards.OfType<ExpReward>().Select(r => (r.Base, r.Job)).ShouldBe(other.Rewards.OfType<ExpReward>().Select(r => (r.Base, r.Job)), "the same EXP as the other regularizations");
    }

    [Theory]
    [MemberData(nameof(Jobs))]
    public void The_skills_are_learned_in_tree_order_up_to_their_max_level_and_a_gated_one_not_before_its_prerequisite(string jobId)
    {
        var rig = Rig();
        var player = Player(rig, 2, 2, jobId);
        rig.Ticks();
        var state = State(rig, player);
        var tree = Db.Jobs.Get(jobId).Skills;
        state.SkillPoints = tree.Sum(s => s.MaxLevel!.Value) + 1;

        // The first gated skill of the brief's four (for the Software Developer the template's own gated skill comes earlier in the tree and is learned on the way).
        var gated = tree.First(s => s.Requires.Count > 0 && BriefSkills[jobId].Contains(s.SkillId));
        rig.Send(new LearnSkill(player, gated.SkillId));
        rig.Ticks(2);
        rig.Of<SkillLearnRefused>().Single().Reason.ShouldBe(SkillReasons.PrerequisiteNotMet);

        foreach (var entry in tree)
        {
            foreach (var need in entry.Requires) state.SkillLevel(need.SkillId).ShouldBeGreaterThanOrEqualTo(need.Level, entry.SkillId + ": the tree lists a prerequisite before what needs it");
            for (var level = 1; level <= entry.MaxLevel!.Value; level++)
            {
                rig.Send(new LearnSkill(player, entry.SkillId));
                rig.Ticks(2);
                state.SkillLevel(entry.SkillId).ShouldBe(level, entry.SkillId);
            }
        }
        rig.Of<SkillLearnRefused>().Count.ShouldBe(1);
        state.SkillPoints.ShouldBe(1);
    }

    [Theory]
    [MemberData(nameof(RegularizedJobs))]
    public void A_trainee_earns_the_job_through_its_regularization_quest_at_its_team_s_desk_on_the_office_floor(string jobId)
    {
        var quest = ChangeQuests[jobId];
        var rig = new QuestRig();
        var player = rig.Join();
        var state = rig.Progress(player);

        // T-1032: up the lift to the team's lead; below base level 5 the lead only says what it takes, at 5 the application starts the quest.
        OfficeFloor.Apply(rig, player, jobId, quest);
        rig.Owe(player, 100_000, 100_000);
        rig.TickUntil(() => state.ActiveQuests[quest].Step == 1, 10, "the level step");

        // The work is on the plaza: down the lift.
        OfficeFloor.GoDown(rig, player);
        var collected = jobId switch { Billing => "item.gel_glob", Network => "item.mossy_fiber", _ => null };
        if (jobId == Developer)
        {
            // T-1076: the bug bash, five Lamp Moths (their home is the Basement Parking; the kill counts wherever the moth falls).
            rig.Boost(player);
            rig.Send(new MoveTo(player, QuestRig.Field));   // outside the safe zone: attacks work there
            rig.TickUntil(() => rig.Get(player).Cell.Equals(QuestRig.Field), 400, "the walk out");
            for (var i = 0; i < 5; i++) rig.Kill(player, LampMoth);
        }
        else if (collected is not null)
        {
            rig.PickUp(player, collected, 3);
        }
        else
        {
            rig.Talk(player, jobId == Hr ? "npc.guide" : "npc.smith", OfficeFloor.WalkTicks);
            rig.Close(player);
            rig.TickUntil(() => state.ActiveQuests[quest].Step == 2, 10, "the visit");
        }
        rig.Ticks(3);

        // Back up: the job is refused until the lead has been seen, and the talk at the desk turns the quest in.
        OfficeFloor.TurnIn(rig, player, jobId, quest);
        rig.Count(player, Gear[jobId].Item).ShouldBe(1);
        if (collected is not null) rig.Count(player, collected).ShouldBe(0);

        rig.Send(new ChangeJob(player, jobId));
        rig.TickUntil(() => state.JobId == jobId, 10, "the job change");
    }

    // ---- Software Developer ----

    [Fact]
    public void Deploy_on_Friday_lands_three_seconds_after_the_cast_on_the_enemies_that_are_in_the_spot_then()
    {
        var rig = Rig();
        var developer = Player(rig, 4, 6, Developer, ("skill.deploy_on_friday", 5));
        var ally = Player(rig, 11, 7);
        var inside = rig.AddMonster(Dummy, new GridCell(11, 6));
        var leaver = rig.AddMonster(Dummy, new GridCell(12, 7));
        var comer = rig.AddMonster(Dummy, new GridCell(17, 6));
        rig.Ticks();

        rig.Send(new UseSkill(developer, "skill.deploy_on_friday", 0, null, new GridCell(11, 6)));
        rig.TickUntil(() => rig.Of<ZonePlaced>().Count == 1, 30, "the deploy is under way");
        rig.Of<SkillCastStarted>().Single().CastMs.ShouldBe(Floor(1000 * Stat(rig, developer, DerivedStats.CastTimeMod)));
        var placed = rig.TimedOf<ZonePlaced>().Single();
        (placed.Event.Caster, placed.Event.Center, placed.Event.Radius, placed.Event.Side).ShouldBe((developer, new GridCell(11, 6), 2, GroundZoneSides.Enemies));

        // One walks out of the spot and one walks into it while the three seconds run.
        rig.Send(new MoveTo(leaver, new GridCell(16, 10)));
        rig.Send(new MoveTo(comer, new GridCell(13, 6)));
        rig.Ticks(24);
        rig.Of<DamageDealt>().ShouldBeEmpty("nothing happens before the time is up");
        rig.Get(leaver).Cell.ShouldBe(new GridCell(16, 10));
        rig.Get(comer).Cell.ShouldBe(new GridCell(13, 6));

        rig.TickUntil(() => rig.Of<DamageDealt>().Count > 0, 12, "the blast");
        rig.Ticks(3);

        // 2.7 times a magic hit at level 5 (1.2 + level * 0.3), on whoever of the other side stands within 2 cells when it lands.
        var blast = rig.TimedOf<DamageDealt>();
        blast.Select(b => b.Event.Target).ShouldBe([inside, comer], ignoreOrder: true);
        blast.ShouldAllBe(b => b.Event.Source == developer && b.Event.Result == HitResults.Status && b.Event.Amount == Floor(MagicHit * 2.7));
        ((blast[0].Tick - placed.Tick) * TickRate.IntervalMs).ShouldBeInRange(3000, 3300);
        rig.Hp(leaver).ShouldBe(1_000_000);
        rig.Hp(ally).ShouldBe(MaxHp);
        rig.Of<ZoneEnded>().Single().Reason.ShouldBe(GroundZoneEndReasons.Expired);
        rig.Of<SkillCooldownStarted>().Single().ShouldBe(new SkillCooldownStarted(developer, "skill.deploy_on_friday", 12000));
        rig.Get(developer).Vitals!.Sp.ShouldBe(MaxSp - 44);
    }

    [Fact]
    public void Infinite_Loop_hits_its_target_and_jumps_to_six_more_enemies_each_once_and_each_a_fifth_weaker()
    {
        var rig = Rig();
        var developer = Player(rig, 4, 6, Developer, ("skill.infinite_loop", 5));
        var ally = Player(rig, 9, 7);
        var row = Enumerable.Range(0, 9).Select(i => rig.AddMonster(Dummy, new GridCell(8 + i * 2, 6))).ToArray();   // nine in a row, two cells apart
        rig.Ticks();

        Use(rig, developer, "skill.infinite_loop", row[0]);

        // 1.55 times a magic hit at level 5 (0.8 + level * 0.15) on the first, then times 0.8 for each jump: seven distinct enemies, nearest first.
        var hits = rig.Of<DamageDealt>();
        hits.Select(h => h.Target).ShouldBe(row.Take(7));
        hits.ShouldAllBe(h => h.Source == developer);
        hits[0].Amount.ShouldBe(Floor(MagicHit * 1.55));
        for (var i = 1; i < hits.Count; i++)
        {
            hits[i].Amount.ShouldBeInRange(Floor(MagicHit * 1.55 * Math.Pow(0.8, i)) - 1, Floor(MagicHit * 1.55 * Math.Pow(0.8, i)) + 1);
            hits[i].Amount.ShouldBeLessThan(hits[i - 1].Amount);
        }
        hits[6].Amount.ShouldBeInRange(39, 41);
        rig.Hp(row[7]).ShouldBe(1_000_000, "six jumps, not seven");
        rig.Hp(row[8]).ShouldBe(1_000_000);
        rig.Hp(ally).ShouldBe(MaxHp, "a chain started on an enemy stays on enemies");
        rig.Of<SkillCooldownStarted>().Single().ShouldBe(new SkillCooldownStarted(developer, "skill.infinite_loop", 8000));
        rig.Get(developer).Vitals!.Sp.ShouldBe(MaxSp - 35);
    }

    [Fact]
    public void Hard_Reboot_blinks_the_caster_backward_removes_its_debuffs_and_leaves_a_duck_where_it_stood()
    {
        var rig = Rig();
        var developer = Player(rig, 10, 6, Developer, ("skill.hard_reboot", 3));
        var monster = rig.AddMonster(Dummy, new GridCell(20, 6));
        rig.Ticks();
        rig.Get(developer).Facing = Directions.E;
        Apply(rig, monster, developer, "status.poison", 60000);
        Apply(rig, monster, developer, "status.sticky_floor", 60000);
        Apply(rig, developer, developer, "status.swift", 60000);
        rig.Ticks();
        Has(rig, developer, "status.poison").ShouldBeTrue();
        Has(rig, developer, "status.sticky_floor").ShouldBeTrue();

        Use(rig, developer, "skill.hard_reboot");
        rig.Ticks(2);

        // Facing east, backward is west: four cells.
        rig.Get(developer).Cell.ShouldBe(new GridCell(6, 6));
        rig.Of<Teleported>().Single().ShouldBe(new Teleported(developer, TestCombat.MapId, new GridCell(6, 6)));
        Has(rig, developer, "status.poison").ShouldBeFalse("every debuff goes");
        Has(rig, developer, "status.sticky_floor").ShouldBeFalse();
        Has(rig, developer, "status.swift").ShouldBeTrue("a buff stays");

        // The decoy: one duck of the caster's side, within a cell of where the caster stood, for 8 seconds.
        var summoned = rig.TimedOf<MonsterSummoned>().Single();
        (summoned.Event.Owner, summoned.Event.MonsterId).ShouldBe((developer, Duck));
        GridDistance.Chebyshev(summoned.Event.Cell, new GridCell(10, 6)).ShouldBeLessThanOrEqualTo(1);
        var duck = rig.Get(summoned.Event.Monster);
        duck.OnPlayerSide.ShouldBeTrue();
        duck.Vitals!.MaxHp.ShouldBe(80);
        (summoned.Event.ExpiresAtMs - summoned.Tick * TickRate.IntervalMs).ShouldBeInRange(7900, 8100);
        rig.Of<SkillCooldownStarted>().Single().ShouldBe(new SkillCooldownStarted(developer, "skill.hard_reboot", 24000));   // 36 s - level * 4 s
        rig.Get(developer).Vitals!.Sp.ShouldBe(MaxSp - 24);

        rig.TickUntil(() => !rig.Has(summoned.Event.Monster), 90, "the duck is gone when its time is up");
        (rig.Now - summoned.Tick * TickRate.IntervalMs).ShouldBeInRange(7900, 8300);
    }

    [Fact]
    public void Hard_Reboots_duck_draws_the_enemy_that_was_on_the_caster()
    {
        var rig = Rig(ai: true);
        var developer = Player(rig, 10, 6, Developer, ("skill.hard_reboot", 3));
        rig.Ticks();
        var biter = Brained(rig, Biter, new GridCell(12, 6));
        rig.TickUntil(() => rig.Of<DamageDealt>().Any(d => d.Source == biter && d.Target == developer), 60, "the monster is on the developer");
        rig.Get(developer).Facing = Directions.E;

        Use(rig, developer, "skill.hard_reboot");
        var duck = rig.Of<MonsterSummoned>().Single().Monster;
        var from = rig.Events.Count;

        // The duck squeaks (its own skill, a taunt around itself) and the monster turns on it.
        rig.TickUntil(() => rig.Of<AggroGained>().Any(a => a.Monster == biter && a.Target == duck && a.Reason == AggroReasons.Taunted), 30, "the taunt");
        rig.Of<SkillUsed>().ShouldContain(u => u.Caster == duck && u.SkillId == "skill.rubber_duck_squeak");
        rig.TickUntil(() => rig.Of<DamageDealt>().Any(d => d.Source == biter && d.Target == duck && d.Amount > 0), 30, "the monster bites the duck");
        var bites = rig.Events.Skip(from).Select(e => e.Event).OfType<DamageDealt>().Where(d => d.Source == biter).ToList();
        var first = bites.FindIndex(d => d.Target == duck);
        bites.Skip(first).ShouldAllBe(d => d.Target == duck, "once it is on the duck it stays there while the duck lasts");
        rig.Of<DamageDealt>().Where(d => d.Source == duck).ShouldAllBe(d => d.Amount <= 1, "the duck itself barely scratches");
    }

    [Fact]
    public void Stack_Overflow_raises_matk_for_four_casts_and_the_fifth_stuns_the_caster_for_a_second_and_a_half()
    {
        var rig = Rig();
        var developer = Player(rig, 4, 4, Developer, ("skill.stack_overflow", 5));
        var plain = Player(rig, 4, 8, Developer);
        var monster = rig.AddMonster(Dummy, new GridCell(8, 4));
        rig.Ticks();

        for (var cast = 1; cast <= 4; cast++)
        {
            Request(rig, developer, Bolt, monster, ticks: 5);
            Request(rig, plain, Bolt, monster, ticks: 1);
            Stacks(rig, developer, "status.call_stack").ShouldBe(cast);
            Stat(rig, developer, DerivedStats.Matk).ShouldBe(100 + 6 * cast, 1e-9);   // 1 + level percent a stack
            Has(rig, developer, "status.blue_screen").ShouldBeFalse();
        }
        (Status(rig, developer, "status.call_stack")!.EndsAtMs - rig.Now).ShouldBeInRange(9000, 10000);

        Request(rig, developer, Bolt, monster, ticks: 5);

        var crash = Status(rig, developer, "status.blue_screen")!;
        (crash.EndsAtMs - crash.StartedAtMs).ShouldBe(1500);
        Has(rig, developer, "status.call_stack").ShouldBeFalse("the stacks are gone with the crash");
        Stat(rig, developer, DerivedStats.Matk).ShouldBe(100);
        var entity = rig.Get(developer);
        (entity.CannotMove, entity.CannotAttack, entity.CannotUseSkills).ShouldBe((true, true, true));
        Db.Statuses.Get("status.blue_screen").Tags.ShouldContain("stun");
        Has(rig, plain, "status.call_stack").ShouldBeFalse("only who learned it");
        Has(rig, plain, "status.blue_screen").ShouldBeFalse();

        rig.TickUntil(() => !Has(rig, developer, "status.blue_screen"), 20, "the restart is done");
        (rig.Now - crash.StartedAtMs).ShouldBeInRange(1500, 1700);
        Request(rig, developer, Bolt, monster, ticks: 5);
        Stacks(rig, developer, "status.call_stack").ShouldBe(1, "and it starts over");
    }

    // ---- Billing and Collection ----

    [Fact]
    public void Thirty_Day_Past_Due_is_a_shadow_bleed_that_stacks_five_times_and_ticks_once_a_second_for_each_stack()
    {
        var rig = Rig();
        var collector = Player(rig, 4, 4, Billing, ("skill.thirty_day_past_due", 5));
        var monster = rig.AddMonster(Dummy, new GridCell(8, 4));
        var other = rig.AddMonster(Dummy, new GridCell(8, 6));
        rig.Ticks();

        Use(rig, collector, "skill.thirty_day_past_due", monster);

        var due = Status(rig, monster, "status.past_due")!;
        (due.Stacks, due.EndsAtMs - due.StartedAtMs).ShouldBe((1, 6000L));
        rig.Of<SkillCooldownStarted>().Single().ShouldBe(new SkillCooldownStarted(collector, "skill.thirty_day_past_due", 2500));
        rig.Get(collector).Vitals!.Sp.ShouldBe(MaxSp - 18);
        var def = Db.Statuses.Get("status.past_due");
        (def.Debuff, def.MaxStacks).ShouldBe((true, 5));
        def.Tags.ShouldContain("bleed");
        def.OnTick.OfType<DamageEffect>().Single().Element.ShouldBe(Elements.Shadow);
        Hits(rig, collector, monster).ShouldBeEmpty("the skill itself does not hit");

        // One stack: 0.08 of a magic hit a second at level 5 (0.03 + level * 0.01).
        rig.TickUntil(() => Ticks(rig, collector, monster).Count == 1, 12, "the first tick");
        Ticks(rig, collector, monster).Single().Amount.ShouldBe(Floor(MagicHit * 0.08));

        // Five casts make five stacks; a sixth only refreshes. Each stack ticks on its own, so a second now takes five times as much.
        for (var cast = 2; cast <= 6; cast++)
        {
            Request(rig, collector, "skill.thirty_day_past_due", monster, level: 5, ticks: 2);
            Stacks(rig, monster, "status.past_due").ShouldBe(Math.Min(cast, 5));
        }
        var from = rig.Events.Count;
        rig.Ticks(10);
        var second = Ticks(rig, collector, monster, from);
        second.Count.ShouldBe(5);
        second.ShouldAllBe(t => t.Amount == Floor(MagicHit * 0.08));
        rig.Hp(other).ShouldBe(1_000_000);

        // Six seconds after the last cast it is over.
        var last = rig.Now;
        rig.TickUntil(() => !Has(rig, monster, "status.past_due"), 70, "the debt is written off");
        (rig.Now - last).ShouldBeInRange(5000, 6200);
    }

    [Fact]
    public void Garnish_Assets_drains_its_target_every_second_for_six_seconds_and_restores_the_casters_hp_and_sp()
    {
        var rig = Rig();
        var collector = Player(rig, 4, 4, Billing, ("skill.garnish_assets", 5));
        var monster = rig.AddMonster(Dummy, new GridCell(8, 4));
        rig.Ticks();
        rig.Get(collector).Vitals!.Hp = 500;

        Use(rig, collector, "skill.garnish_assets", monster);
        rig.Of<SkillCastStarted>().Single().CastMs.ShouldBe(Floor(500 * Stat(rig, collector, DerivedStats.CastTimeMod)));
        rig.Of<SkillCooldownStarted>().Single().ShouldBe(new SkillCooldownStarted(collector, "skill.garnish_assets", 12000));
        rig.Get(collector).Vitals!.Sp.ShouldBe(MaxSp - 24);
        var tether = Status(rig, monster, "status.garnished")!;
        (tether.EndsAtMs - tether.StartedAtMs).ShouldBe(6000);

        // The caster walks off: the engine's tether is a status on the target, so it goes on (the brief's "channeled" is not expressible).
        rig.Send(new MoveTo(collector, new GridCell(2, 10)));
        rig.TickUntil(() => !Has(rig, monster, "status.garnished"), 70, "the tether ran out");
        rig.Ticks(2);

        // Six ticks of 0.25 of a magic hit at level 5 (0.1 + level * 0.03); half of each comes back as HP and a tenth as SP.
        var drain = Ticks(rig, collector, monster);
        drain.Count.ShouldBe(6);
        drain.ShouldAllBe(t => t.Amount == 25);
        rig.Hp(monster).ShouldBe(1_000_000 - 150);
        rig.Of<HpRestored>().Count.ShouldBe(6);
        rig.Of<HpRestored>().ShouldAllBe(h => h.Source == collector && h.Target == collector && h.Amount == 12);
        rig.Of<SpRestored>().Count.ShouldBe(6);
        rig.Of<SpRestored>().ShouldAllBe(s => s.Source == collector && s.Target == collector && s.Amount == 2);
        rig.Hp(collector).ShouldBe(500 + 6 * 12);
        rig.Get(collector).Vitals!.Sp.ShouldBe(MaxSp - 24 + 6 * 2);
        rig.Get(collector).Cell.ShouldBe(new GridCell(2, 10));
    }

    [Fact]
    public void Final_Demand_Letter_hits_harder_for_each_stack_of_past_due_consumes_them_and_hits_harder_still_below_a_quarter_hp()
    {
        var rig = Rig();
        var collector = Player(rig, 4, 6, Billing, ("skill.final_demand_letter", 5));
        var clean = rig.AddMonster(Dummy, new GridCell(8, 2));
        var owing = rig.AddMonster(Dummy, new GridCell(8, 4));
        var atQuarter = rig.AddMonster(Dummy, new GridCell(8, 6));
        var below = rig.AddMonster(Dummy, new GridCell(8, 8));
        var owingBelow = rig.AddMonster(Dummy, new GridCell(8, 10));
        rig.Ticks();
        foreach (var monster in new[] { owing, owingBelow })
        {
            for (var stack = 0; stack < 5; stack++) Apply(rig, collector, monster, "status.past_due", 60000, level: 5);
            Stacks(rig, monster, "status.past_due").ShouldBe(5);
        }
        rig.Get(atQuarter).Vitals!.Hp = 250_000;   // exactly 25% of 1 000 000: not below
        rig.Get(below).Vitals!.Hp = 249_999;
        rig.Get(owingBelow).Vitals!.Hp = 200_000;

        Use(rig, collector, "skill.final_demand_letter", clean);
        rig.Of<SkillCastStarted>().Single().CastMs.ShouldBe(Floor(800 * Stat(rig, collector, DerivedStats.CastTimeMod)));
        rig.Of<SkillCooldownStarted>().Single().ShouldBe(new SkillCooldownStarted(collector, "skill.final_demand_letter", 10000));
        rig.Get(collector).Vitals!.Sp.ShouldBe(MaxSp - 31);
        foreach (var monster in new[] { owing, atQuarter, below, owingBelow }) Request(rig, collector, "skill.final_demand_letter", monster, level: 5);

        // Level 5: 1.3 times a magic hit, 0.28 more for each stack on the target (2.7 with five), and half as much again below 25% HP.
        Hits(rig, collector, clean).Single().Amount.ShouldBe(Floor(MagicHit * 1.3));
        Hits(rig, collector, owing).Single().Amount.ShouldBe(Floor(MagicHit * 2.7));
        Hits(rig, collector, atQuarter).Single().Amount.ShouldBe(Floor(MagicHit * 1.3));
        Hits(rig, collector, below).Single().Amount.ShouldBe(Floor(MagicHit * 1.3 * 1.5));
        Hits(rig, collector, owingBelow).Single().Amount.ShouldBe(Floor(MagicHit * 2.7 * 1.5));

        // The debt is called in: the stacks are gone, and a second letter finds none.
        Has(rig, owing, "status.past_due").ShouldBeFalse();
        Has(rig, owingBelow, "status.past_due").ShouldBeFalse();
        Request(rig, collector, "skill.final_demand_letter", owing, level: 5);
        Hits(rig, collector, owing).Last().Amount.ShouldBe(Floor(MagicHit * 1.3));
    }

    [Fact]
    public void Compound_Interest_stacks_matk_with_every_tick_of_the_casters_damage_over_time()
    {
        var rig = Rig();
        var collector = Player(rig, 4, 4, Billing, ("skill.compound_interest", 5), ("skill.thirty_day_past_due", 5));
        var plain = Player(rig, 4, 8, Billing, ("skill.thirty_day_past_due", 5));
        var monster = rig.AddMonster(Dummy, new GridCell(8, 4));
        var other = rig.AddMonster(Dummy, new GridCell(8, 8));
        rig.Ticks();

        Use(rig, collector, "skill.thirty_day_past_due", monster);
        Use(rig, plain, "skill.thirty_day_past_due", other);
        Stacks(rig, collector, "status.accrued_interest").ShouldBe(0, "no tick yet");

        // One stack a tick, up to five: 0.8% MATK a level each, 20% in all at level 5.
        rig.TickUntil(() => Stacks(rig, collector, "status.accrued_interest") == 1, 15, "the first tick's interest");
        Stat(rig, collector, DerivedStats.Matk).ShouldBe(104, 1e-9);
        var first = Status(rig, collector, "status.accrued_interest")!;
        (first.EndsAtMs - first.StartedAtMs).ShouldBe(5000);
        rig.TickUntil(() => Stacks(rig, collector, "status.accrued_interest") == 5, 50, "five ticks");
        Stat(rig, collector, DerivedStats.Matk).ShouldBe(120, 1e-9);
        Db.Statuses.Get("status.accrued_interest").MaxStacks.ShouldBe(5);

        Ticks(rig, plain, other).Count.ShouldBeGreaterThanOrEqualTo(4);
        Has(rig, plain, "status.accrued_interest").ShouldBeFalse("only who learned it");
        Stat(rig, plain, DerivedStats.Matk).ShouldBe(100);

        // The debt runs out, and five seconds after its last tick so does the interest.
        rig.TickUntil(() => !Has(rig, collector, "status.accrued_interest"), 80, "the interest ran out");
        Has(rig, monster, "status.past_due").ShouldBeFalse();
        Stat(rig, collector, DerivedStats.Matk).ShouldBe(100);
    }

    // ---- Human Resource ----

    [Fact]
    public void Notice_to_Explain_ends_a_monsters_cast_and_keeps_it_from_casting_for_five_seconds()
    {
        var rig = Rig(ai: true);
        var hr = Player(rig, 4, 4, Hr, ("skill.notice_to_explain", 5));
        rig.Ticks();
        var monster = Brained(rig, Channeler, new GridCell(5, 4));
        rig.TickUntil(() => rig.Of<SkillCastStarted>().Any(c => c.Caster == monster), 60, "the monster's cast");
        rig.Of<SkillCastStarted>().Single().CastMs.ShouldBeGreaterThan(500);   // long enough for the notice to arrive

        rig.Send(new UseSkill(hr, "skill.notice_to_explain", 0, monster, null));
        rig.TickUntil(() => rig.Of<SkillInterrupted>().Count > 0, 8, "the interrupt");
        rig.Ticks();

        rig.Of<SkillCastEnded>().Single().ShouldBe(new SkillCastEnded(monster, SlowBolt, CastResults.Interrupted));
        rig.Of<SkillInterrupted>().Single().ShouldBe(new SkillInterrupted(hr, monster, SlowBolt));
        var silence = Status(rig, monster, "status.notice_served")!;
        (silence.EndsAtMs - silence.StartedAtMs).ShouldBe(5000);
        var entity = rig.Get(monster);
        (entity.CannotUseSkills, entity.CannotMove, entity.CannotAttack).ShouldBe((true, false, false));
        rig.Of<SkillCooldownStarted>().Single().ShouldBe(new SkillCooldownStarted(hr, "skill.notice_to_explain", 15000));   // 20 s - level * 1 s
        rig.Get(hr).Vitals!.Sp.ShouldBe(MaxSp - 22);

        // For the five seconds it does not start a cast; it still attacks. Then it casts again.
        rig.TickUntil(() => !Has(rig, monster, "status.notice_served"), 60, "the silence ran out");
        (rig.Now - silence.StartedAtMs).ShouldBeInRange(5000, 5200);
        rig.Of<SkillCastStarted>().Count(c => c.Caster == monster).ShouldBe(1, "no cast while silenced");
        rig.Of<SkillUsed>().ShouldNotContain(u => u.Caster == monster);
        rig.Of<DamageDealt>().ShouldContain(d => d.Source == monster && d.Target == hr, "a silence does not stop its attacks");
        rig.TickUntil(() => rig.Of<SkillCastStarted>().Count(c => c.Caster == monster) == 2, 20, "the next cast");
    }

    [Fact]
    public void Performance_Improvement_Plan_lowers_a_monsters_attack_attack_speed_and_movement_speed()
    {
        var rig = Rig();
        var hr = Player(rig, 4, 4, Hr, ("skill.performance_improvement_plan", 5));
        var monster = rig.AddMonster(Slugger, new GridCell(8, 4));
        var other = rig.AddMonster(Slugger, new GridCell(8, 6));
        rig.Ticks();
        string[] stats = [DerivedStats.Atk, DerivedStats.Aspd, DerivedStats.MoveSpeed];
        stats.Select(s => Stat(rig, monster, s)).ShouldBe([100, 1, 4]);   // the monster's listed numbers

        Use(rig, hr, "skill.performance_improvement_plan", monster);

        var plan = Status(rig, monster, "status.on_pip")!;
        (plan.EndsAtMs - plan.StartedAtMs).ShouldBe(10000);
        Stat(rig, monster, DerivedStats.Atk).ShouldBe(77, 1e-9);           // 8 + level * 3 percent less
        Stat(rig, monster, DerivedStats.Aspd).ShouldBe(0.77, 1e-9);
        Stat(rig, monster, DerivedStats.MoveSpeed).ShouldBe(2.8, 1e-9);    // 10 + level * 4 percent less
        Db.Statuses.Get("status.on_pip").Tags.ShouldContain("slow");
        Has(rig, other, "status.on_pip").ShouldBeFalse("one enemy");
        stats.Select(s => Stat(rig, other, s)).ShouldBe([100, 1, 4]);
        rig.Of<DamageDealt>().ShouldBeEmpty("the plan itself hurts nobody");
        rig.Of<SkillCooldownStarted>().Single().ShouldBe(new SkillCooldownStarted(hr, "skill.performance_improvement_plan", 15000));
        rig.Get(hr).Vitals!.Sp.ShouldBe(MaxSp - 26);

        rig.TickUntil(() => !Has(rig, monster, "status.on_pip"), 110, "the plan ends");
        stats.Select(s => Stat(rig, monster, s)).ShouldBe([100, 1, 4]);
    }

    [Fact]
    public void Mandatory_Seminar_puts_the_enemies_on_a_spot_to_sleep_and_damage_wakes_the_one_it_hits()
    {
        var rig = Rig();
        var hr = Player(rig, 4, 6, Hr, ("skill.mandatory_seminar", 5));
        var ally = Player(rig, 10, 7);
        var sleeper = rig.AddMonster(Dummy, new GridCell(10, 6));
        var woken = rig.AddMonster(Dummy, new GridCell(12, 8));
        var outside = rig.AddMonster(Dummy, new GridCell(13, 6));
        rig.Ticks();

        Use(rig, hr, "skill.mandatory_seminar", cell: new GridCell(10, 6));

        foreach (var monster in new[] { sleeper, woken })
        {
            var doze = Status(rig, monster, "status.seminar_doze")!;
            (doze.EndsAtMs - doze.StartedAtMs).ShouldBe(5000);   // 2 s + level * 0.6 s
            var entity = rig.Get(monster);
            (entity.CannotMove, entity.CannotAttack, entity.CannotUseSkills).ShouldBe((true, true, true));
        }
        Has(rig, outside, "status.seminar_doze").ShouldBeFalse("3 cells from the spot");
        Has(rig, ally, "status.seminar_doze").ShouldBeFalse("a hostile area spares the caster's side");
        rig.Of<DamageDealt>().ShouldBeEmpty("the seminar itself hurts nobody");
        rig.Of<SkillCooldownStarted>().Single().ShouldBe(new SkillCooldownStarted(hr, "skill.mandatory_seminar", 30000));
        rig.Get(hr).Vitals!.Sp.ShouldBe(MaxSp - 37);

        // A hit wakes the one it lands on, and only that one.
        Request(rig, ally, Poke, woken);
        Has(rig, woken, "status.seminar_doze").ShouldBeFalse();
        rig.Of<StatusRemoved>().Single().ShouldBe(new StatusRemoved(woken, "status.seminar_doze", StatusEndReasons.Broken));
        rig.Get(woken).CannotMove.ShouldBeFalse();
        Has(rig, sleeper, "status.seminar_doze").ShouldBeTrue();

        var started = Status(rig, sleeper, "status.seminar_doze")!.StartedAtMs;
        rig.TickUntil(() => !Has(rig, sleeper, "status.seminar_doze"), 60, "the seminar is over");
        (rig.Now - started).ShouldBeInRange(5000, 5200);
    }

    [Fact]
    public void Compliance_Aura_makes_only_a_debuffed_enemy_near_the_caster_take_twelve_percent_more_damage()
    {
        var rig = Rig();
        var hr = Player(rig, 4, 4, Hr, ("skill.compliance_aura", 5));
        var other = Player(rig, 4, 6);
        var debuffed = rig.AddMonster(Dummy, new GridCell(8, 4));
        var clean = rig.AddMonster(Dummy, new GridCell(8, 6));
        var distant = rig.AddMonster(Dummy, new GridCell(30, 4));
        rig.Ticks();
        Apply(rig, other, debuffed, "status.sticky_floor", 4000);
        Apply(rig, other, distant, "status.sticky_floor", 4000);

        rig.TickUntil(() => Has(rig, debuffed, "status.non_compliant"), 20, "the aura finds the debuffed enemy");

        Status(rig, debuffed, "status.non_compliant")!.Level.ShouldBe(5);
        Stat(rig, debuffed, DerivedStats.DamageTaken).ShouldBe(12);   // 2 + level * 2
        Has(rig, clean, "status.non_compliant").ShouldBeFalse("no debuff on it");
        Has(rig, distant, "status.non_compliant").ShouldBeFalse("beyond 5 cells");
        Stat(rig, clean, DerivedStats.DamageTaken).ShouldBe(0);

        // The bonus is on the enemy: whoever hits it deals 12% more, the caster's party or not.
        Request(rig, other, Bolt, debuffed);
        Request(rig, other, Bolt, clean);
        Hits(rig, other, debuffed).Single().Amount.ShouldBe(Floor(MagicHit * 1.12));
        Hits(rig, other, clean).Single().Amount.ShouldBe(MagicHit);

        // When the debuff is gone the aura lets go.
        rig.TickUntil(() => !Has(rig, debuffed, "status.sticky_floor"), 50, "the debuff ran out");
        rig.TickUntil(() => !Has(rig, debuffed, "status.non_compliant"), 10, "the aura lets go");
        rig.Of<StatusRemoved>().Where(r => r.StatusId == "status.non_compliant").ShouldAllBe(r => r.Reason == StatusEndReasons.AuraEnded);
        Stat(rig, debuffed, DerivedStats.DamageTaken).ShouldBe(0);
    }

    // ---- Business Analyst ----

    [Fact]
    public void Requirement_Gathering_strips_the_newest_buff_of_an_enemy_and_makes_it_take_twenty_percent_more_damage()
    {
        var rig = Rig();
        var analyst = Player(rig, 4, 4, Analyst, ("skill.requirement_gathering", 5));
        var other = Player(rig, 4, 6);
        var buffed = rig.AddMonster(Dummy, new GridCell(8, 4));
        var plain = rig.AddMonster(Dummy, new GridCell(8, 6));
        rig.Ticks();
        Apply(rig, buffed, buffed, "status.swift", 60000);
        rig.Ticks(2);
        Apply(rig, buffed, buffed, "status.overpromise", 60000);   // the newer of its two buffs
        Apply(rig, other, buffed, "status.sticky_floor", 60000);  // a debuff is no buff
        rig.Ticks();

        Use(rig, analyst, "skill.requirement_gathering", buffed);

        Has(rig, buffed, "status.overpromise").ShouldBeFalse("the buff that started last goes");
        Has(rig, buffed, "status.swift").ShouldBeTrue("one buff, not all");
        Has(rig, buffed, "status.sticky_floor").ShouldBeTrue();
        var scoped = Status(rig, buffed, "status.requirements_gathered")!;
        (scoped.EndsAtMs - scoped.StartedAtMs).ShouldBe(8000);
        Stat(rig, buffed, DerivedStats.DamageTaken).ShouldBe(20);   // level * 4
        rig.Of<DamageDealt>().ShouldBeEmpty("the skill itself hurts nobody");
        rig.Of<SkillCooldownStarted>().Single().ShouldBe(new SkillCooldownStarted(analyst, "skill.requirement_gathering", 20000));
        rig.Get(analyst).Vitals!.Sp.ShouldBe(MaxSp - 28);

        // 20% more from anybody, for 8 seconds.
        Request(rig, other, Bolt, buffed);
        Request(rig, other, Bolt, plain);
        Hits(rig, other, buffed).Single().Amount.ShouldBe(Floor(MagicHit * 1.2));
        Hits(rig, other, plain).Single().Amount.ShouldBe(MagicHit);
        rig.TickUntil(() => !Has(rig, buffed, "status.requirements_gathered"), 90, "the mark ran out");
        Stat(rig, buffed, DerivedStats.DamageTaken).ShouldBe(0);
        // What a client is told of the skill promises no look at the enemy's numbers (hard rule 11).
        Db.Skills.Get("skill.requirement_gathering").Description!.ShouldNotContain("scan", Case.Insensitive);
    }

    [Fact]
    public void Gap_Analysis_stuns_an_enemy_that_walks_in_its_circles_and_leaves_one_that_stands_still_alone()
    {
        var rig = Rig();
        var analyst = Player(rig, 4, 6, Analyst, ("skill.gap_analysis", 5));
        var ally = Player(rig, 12, 7);
        var stander = rig.AddMonster(Dummy, new GridCell(12, 6));
        var walker = rig.AddMonster(Dummy, new GridCell(17, 6));
        rig.Ticks();

        Use(rig, analyst, "skill.gap_analysis", cell: new GridCell(12, 6));
        var placed = rig.Of<ZonePlaced>().Single();
        (placed.Caster, placed.Center, placed.Radius, placed.Side).ShouldBe((analyst, new GridCell(12, 6), 2, GroundZoneSides.Enemies));
        rig.Ticks(20);
        Has(rig, stander, "status.stun").ShouldBeFalse("two seconds inside, standing still");
        rig.Of<ZoneTriggered>().ShouldBeEmpty();

        // One walks in from outside and is caught on its way; then the one inside takes a step and is caught too.
        rig.Send(new MoveTo(walker, new GridCell(12, 5)));
        rig.TickUntil(() => Has(rig, walker, "status.stun"), 30, "walking in sets it off");
        var stun = Status(rig, walker, "status.stun")!;
        (stun.EndsAtMs - stun.StartedAtMs).ShouldBe(2500);   // 1 s + level * 0.3 s
        rig.Get(walker).CannotMove.ShouldBeTrue();
        GridDistance.Chebyshev(rig.Get(walker).Cell, new GridCell(12, 6)).ShouldBeLessThanOrEqualTo(2);
        Has(rig, stander, "status.stun").ShouldBeFalse();
        rig.Send(new MoveTo(stander, new GridCell(13, 6)));
        rig.TickUntil(() => Has(rig, stander, "status.stun"), 10, "a step sets it off");

        rig.Of<ZoneTriggered>().Select(t => t.Target).ShouldBe([walker, stander]);
        Has(rig, ally, "status.stun").ShouldBeFalse();
        rig.Of<DamageDealt>().ShouldBeEmpty();
        rig.Of<SkillCooldownStarted>().Single().ShouldBe(new SkillCooldownStarted(analyst, "skill.gap_analysis", 25000));
        rig.Get(analyst).Vitals!.Sp.ShouldBe(MaxSp - 35);
        Db.Skills.Get("skill.gap_analysis").Effects.OfType<ZoneEffect>().Single().MaxTriggers.ShouldBe(3);
    }

    [Fact]
    public void User_Acceptance_Testing_makes_fifteen_percent_of_a_linked_allys_hit_land_again_on_what_it_hit()
    {
        var rig = Rig();
        var analyst = Player(rig, 4, 4, Analyst, ("skill.user_acceptance_testing", 5));
        var linked = Player(rig, 8, 4);
        var distant = Player(rig, 12, 8);
        var monster = rig.AddMonster(Dummy, new GridCell(10, 4));
        var second = rig.AddMonster(Dummy, new GridCell(14, 8));
        rig.Ticks();

        Use(rig, analyst, "skill.user_acceptance_testing");

        foreach (var id in new[] { analyst, linked })
        {
            var link = Status(rig, id, "status.uat_link")!;
            (link.EndsAtMs - link.StartedAtMs).ShouldBe(12000);
            link.Level.ShouldBe(5);
        }
        Has(rig, distant, "status.uat_link").ShouldBeFalse("beyond 6 cells");
        rig.Of<SkillCooldownStarted>().Single().ShouldBe(new SkillCooldownStarted(analyst, "skill.user_acceptance_testing", 45000));
        rig.Get(analyst).Vitals!.Sp.ShouldBe(MaxSp - 34);

        Request(rig, linked, Bolt, monster, ticks: 6);
        Request(rig, distant, Bolt, second, ticks: 6);

        // The hit of 100, then its echo of 15 (0.05 + level * 0.02) from the same ally on the same enemy; the echo is not echoed.
        Hits(rig, linked, monster).Single().Amount.ShouldBe(MagicHit);
        Ticks(rig, linked, monster).Single().Amount.ShouldBe(15);
        rig.Hp(monster).ShouldBe(1_000_000 - 115);
        Hits(rig, distant, second).Single().Amount.ShouldBe(MagicHit);
        Ticks(rig, distant, second).ShouldBeEmpty();
        rig.Hp(second).ShouldBe(1_000_000 - 100);

        rig.TickUntil(() => !Has(rig, linked, "status.uat_link"), 125, "the link ran out");
        var from = rig.Events.Count;
        Request(rig, linked, Bolt, monster, ticks: 6);
        Ticks(rig, linked, monster, from).ShouldBeEmpty();
    }

    [Fact]
    public void Root_Cause_Analysis_stacks_the_partys_crit_damage_when_the_caster_hits_a_weakness()
    {
        var roster = new PartyRoster();
        var rig = Rig(roster);
        var analyst = Player(rig, 4, 4, Analyst, ("skill.root_cause_analysis", 5));
        var member = Player(rig, 8, 4);
        var stranger = Player(rig, 4, 7);
        var earthen = rig.AddMonster(Earthen, new GridCell(10, 4));
        var neutral = rig.AddMonster(Dummy, new GridCell(10, 6));
        rig.Ticks();
        roster.Set(new PartyView(1, analyst, [analyst, member]));
        rig.Ticks(2);

        // Wind on earth is a weakness (the element table); wind on neutral is not. The analyst's flowchart swings wind.
        Db.Elements.Multipliers[Elements.Wind][Elements.Earth].ShouldBeGreaterThan(1);
        Db.Items.Get("item.process_flowchart").Equip!.Element.ShouldBe(Elements.Wind);
        Request(rig, analyst, Gust, neutral, ticks: 5);
        Has(rig, analyst, "status.insight").ShouldBeFalse("no weakness, no insight");

        Request(rig, analyst, Gust, earthen, ticks: 5);
        Hits(rig, analyst, earthen).Single().Weakness.ShouldBeTrue();
        foreach (var id in new[] { analyst, member })
        {
            var insight = Status(rig, id, "status.insight")!;
            (insight.Stacks, insight.EndsAtMs - insight.StartedAtMs).ShouldBe((1, 10000L));
            Stat(rig, id, DerivedStats.CritDamage).ShouldBe(5);   // level percent points a stack
        }
        Has(rig, stranger, "status.insight").ShouldBeFalse("not in the party");

        // A member's own weakness hit is not the analyst's.
        Request(rig, member, Gust, earthen, ticks: 5);
        Stacks(rig, analyst, "status.insight").ShouldBe(1);

        // Up to five stacks: 25 percent points.
        for (var hit = 0; hit < 6; hit++) Request(rig, analyst, Gust, earthen, ticks: 5);
        foreach (var id in new[] { analyst, member })
        {
            Stacks(rig, id, "status.insight").ShouldBe(5);
            Stat(rig, id, DerivedStats.CritDamage).ShouldBe(25);
        }
    }

    [Fact]
    public void Root_Cause_Analysis_stacks_crit_damage_when_the_casters_gap_analysis_interrupts_a_cast()
    {
        var rig = Rig(ai: true);
        var analyst = Player(rig, 4, 4, Analyst, ("skill.root_cause_analysis", 5), ("skill.gap_analysis", 5));
        rig.Ticks();
        var monster = Brained(rig, Channeler, new GridCell(5, 4));

        // The circles lie under the monster before it casts; standing still it is left alone, and the cast it then starts is what they catch.
        Request(rig, analyst, "skill.gap_analysis", null, level: 5, cell: new GridCell(5, 4));
        rig.TickUntil(() => rig.Of<SkillInterrupted>().Count > 0, 80, "the trap interrupts the cast");
        rig.Ticks(4);

        rig.Of<SkillInterrupted>().First().ShouldBe(new SkillInterrupted(analyst, monster, SlowBolt));
        rig.Of<SkillCastEnded>().First().ShouldBe(new SkillCastEnded(monster, SlowBolt, CastResults.Interrupted));
        Has(rig, monster, "status.stun").ShouldBeTrue();
        Stacks(rig, analyst, "status.insight").ShouldBe(1);
        Stat(rig, analyst, DerivedStats.CritDamage).ShouldBe(5);
        rig.Of<SkillUsed>().ShouldNotContain(u => u.Caster == monster);
    }

    // ---- Network Engineer ----

    [Fact]
    public void Firewall_burns_the_enemies_that_stand_in_it_once_a_second_for_six_seconds()
    {
        var rig = Rig();
        var engineer = Player(rig, 4, 6, Network, ("skill.firewall", 5));
        var ally = Player(rig, 10, 7);
        var inside = rig.AddMonster(Dummy, new GridCell(10, 6));
        var edge = rig.AddMonster(Dummy, new GridCell(11, 5));
        var outside = rig.AddMonster(Dummy, new GridCell(12, 6));
        rig.Ticks();

        Use(rig, engineer, "skill.firewall", cell: new GridCell(10, 6));
        var placed = rig.Of<ZonePlaced>().Single();
        (placed.Caster, placed.Center, placed.Radius, placed.Side, placed.Hidden).ShouldBe((engineer, new GridCell(10, 6), 1, GroundZoneSides.Enemies, false));
        rig.Of<SkillCooldownStarted>().Single().ShouldBe(new SkillCooldownStarted(engineer, "skill.firewall", 15000));
        rig.Get(engineer).Vitals!.Sp.ShouldBe(MaxSp - 35);

        rig.TickUntil(() => rig.Of<ZoneEnded>().Count > 0, 70, "the wall burns out");
        rig.Ticks(3);

        // Six ticks of 0.4 of a magic hit at level 5 (0.15 + level * 0.05), as fire, on each enemy within a cell of the spot.
        foreach (var monster in new[] { inside, edge })
        {
            var burns = Ticks(rig, engineer, monster);
            burns.Count.ShouldBe(6);
            burns.ShouldAllBe(b => b.Amount == Floor(MagicHit * 0.4));
        }
        rig.Hp(outside).ShouldBe(1_000_000, "2 cells from the spot");
        rig.Hp(ally).ShouldBe(MaxHp, "it burns the other side only");
        rig.Of<ZoneEnded>().Single().Reason.ShouldBe(GroundZoneEndReasons.Expired);
        Db.Skills.Get("skill.firewall").Effects.OfType<ZoneEffect>().Single().OnTick.OfType<DamageEffect>().Single().Element.ShouldBe(Elements.Fire);
        Db.Skills.Get("skill.firewall").Description!.ShouldNotContain("block", Case.Insensitive);   // nothing flies in this simulation: it blocks nothing
    }

    [Fact]
    public void Ping_Spike_is_a_hidden_trap_that_roots_and_slows_the_first_enemy_to_step_in_and_no_second()
    {
        var rig = Rig();
        var engineer = Player(rig, 4, 6, Network, ("skill.ping_spike", 5));
        var first = rig.AddMonster(Dummy, new GridCell(16, 6));
        var second = rig.AddMonster(Dummy, new GridCell(16, 8));
        rig.Ticks();
        var (speed, aspd) = (Stat(rig, first, DerivedStats.MoveSpeed), Stat(rig, first, DerivedStats.Aspd));

        Use(rig, engineer, "skill.ping_spike", cell: new GridCell(11, 6));
        var placed = rig.Of<ZonePlaced>().Single();
        (placed.Caster, placed.Center, placed.Radius, placed.Hidden).ShouldBe((engineer, new GridCell(11, 6), 1, true));
        rig.Ticks(8);   // armed half a second after it is laid
        rig.Of<ZoneTriggered>().ShouldBeEmpty();

        rig.Send(new MoveTo(first, new GridCell(8, 6)));
        rig.TickUntil(() => Has(rig, first, "status.packet_loss"), 40, "the first one steps in");
        rig.Ticks(2);

        var root = Status(rig, first, "status.packet_loss")!;
        var lag = Status(rig, first, "status.lagging")!;
        (root.EndsAtMs - root.StartedAtMs, lag.EndsAtMs - lag.StartedAtMs).ShouldBe((3000L, 6000L));   // 1.5 s + level * 0.3 s, and 6 s
        var entity = rig.Get(first);
        (entity.CannotMove, entity.CannotAttack).ShouldBe((true, false));
        Stat(rig, first, DerivedStats.MoveSpeed).ShouldBe(speed * 0.6, 1e-9);   // 15 + level * 5 percent slower
        Stat(rig, first, DerivedStats.Aspd).ShouldBe(aspd * 0.6, 1e-9);
        Db.Statuses.Get("status.packet_loss").Tags.ShouldContain("root");
        Db.Statuses.Get("status.lagging").Tags.ShouldContain("slow");
        var held = rig.Get(first).Cell;
        GridDistance.Chebyshev(held, new GridCell(11, 6)).ShouldBeLessThanOrEqualTo(1);
        rig.Of<ZoneEnded>().Single().Reason.ShouldBe(GroundZoneEndReasons.Spent);

        // The trap is used up: the second walks through the same spot untouched. The first stays where it was caught while the root lasts.
        rig.Send(new MoveTo(second, new GridCell(11, 6)));
        rig.TickUntil(() => rig.Get(second).Cell.Equals(new GridCell(11, 6)), 40, "the second walks in");
        rig.Ticks(3);
        Has(rig, second, "status.packet_loss").ShouldBeFalse();
        Has(rig, second, "status.lagging").ShouldBeFalse();
        rig.Get(first).Cell.ShouldBe(held);
        rig.Of<ZoneTriggered>().Count.ShouldBe(1);
        rig.Of<DamageDealt>().ShouldBeEmpty();
        rig.Of<SkillCooldownStarted>().Single().ShouldBe(new SkillCooldownStarted(engineer, "skill.ping_spike", 10000));
    }

    [Fact]
    public void CAT6_Whip_Lash_pulls_its_target_next_to_the_caster_and_stuns_it_and_an_immovable_one_is_only_stunned()
    {
        var rig = Rig();
        var engineer = Player(rig, 4, 4, Network, ("skill.cat6_whip_lash", 5));
        var second = Player(rig, 4, 8, Network, ("skill.cat6_whip_lash", 5));
        var unarmed = Player(rig, 4, 10, Network, ("skill.cat6_whip_lash", 5));
        var monster = rig.AddMonster(Dummy, new GridCell(9, 4));
        var rooted = rig.AddMonster(Fixed, new GridCell(9, 8));
        rig.Ticks();
        foreach (var id in new[] { engineer, second }) rig.Get(id).Weapon = new EquippedWeapon(Gear[Network].Item, WeaponTypes.Spear, 0, 0, 2, null);

        Use(rig, engineer, "skill.cat6_whip_lash", monster);
        Use(rig, second, "skill.cat6_whip_lash", rooted);
        rig.Ticks(2);

        // From 5 cells away, 4 cells toward the caster: it ends on the cell next to it.
        rig.Get(monster).Cell.ShouldBe(new GridCell(5, 4));
        rig.Of<Pulled>().Single().ShouldBe(new Pulled(engineer, monster, new GridCell(9, 4), new GridCell(5, 4)));
        rig.Get(engineer).Cell.ShouldBe(new GridCell(4, 4));
        rig.Get(rooted).Cell.ShouldBe(new GridCell(9, 8), "an immovable monster stays");
        foreach (var target in new[] { monster, rooted })
        {
            var stun = Status(rig, target, "status.stun")!;
            (stun.EndsAtMs - stun.StartedAtMs).ShouldBe(1500);   // 0.8 s + level * 0.14 s
        }
        rig.Of<SkillCooldownStarted>().First().ShouldBe(new SkillCooldownStarted(engineer, "skill.cat6_whip_lash", 12000));
        rig.Get(engineer).Vitals!.Sp.ShouldBe(MaxSp - 24);

        // The lash itself: 1.5 times a physical hit at level 5 (0.8 + level * 0.14).
        Hits(rig, engineer, monster).Single().Amount.ShouldBeOneOf(Floor(PlainHit * 1.5), 0);   // 0: one of the 5% that miss
        Landed(rig, engineer, "skill.cat6_whip_lash", monster, 5).Amount.ShouldBe(Floor(PlainHit * 1.5));

        // It is a spear skill.
        rig.Send(new UseSkill(unarmed, "skill.cat6_whip_lash", 0, monster, null));
        rig.Ticks(3);
        rig.Of<SkillRefused>().Single().Caster.ShouldBe(unarmed);
    }

    [Fact]
    public void Redundant_Routing_leaves_the_caster_standing_at_fifteen_percent_once_and_not_again_within_its_cooldown()
    {
        var roster = new PartyRoster();
        var rig = Rig(roster);
        var engineer = Player(rig, 4, 4, Network, ("skill.redundant_routing", 5));
        var beside = Player(rig, 5, 4);
        var apart = Player(rig, 4, 6);
        var stranger = Player(rig, 3, 4);
        var monster = rig.AddMonster(Dummy, new GridCell(8, 4));
        rig.Ticks();
        roster.Set(new PartyView(1, engineer, [engineer, beside, apart]));

        // The passive keeps the status on its owner with an aura of one cell: a party member on the next cell has it too, nobody else.
        rig.TickUntil(() => Has(rig, engineer, "status.failover") && Has(rig, beside, "status.failover"), 20, "the aura");
        Status(rig, engineer, "status.failover")!.Level.ShouldBe(5);
        Has(rig, apart, "status.failover").ShouldBeFalse("two cells away");
        Has(rig, stranger, "status.failover").ShouldBeFalse("not in the party");

        // A blow that would kill: one without the status dies of it.
        rig.Get(stranger).Vitals!.Hp = 40;
        Request(rig, monster, Poke, stranger);
        rig.Get(stranger).Dead.ShouldBeTrue();

        rig.Get(engineer).Vitals!.Hp = 40;
        var at = rig.Now;
        Request(rig, monster, Poke, engineer);

        // 1 HP is left, then 15% of the maximum comes back (0.05 + level * 0.02), and the 180 seconds start.
        var saved = rig.Of<DeathPrevented>().Single();
        (saved.Entity, saved.Source, saved.StatusId).ShouldBe((engineer, monster, "status.failover"));
        saved.ReadyAtMs.ShouldBeInRange(at + 180000, at + 180300);
        rig.Of<HpRestored>().Single().ShouldBe(new HpRestored(engineer, engineer, 150, 151));
        rig.Get(engineer).Dead.ShouldBeFalse();
        rig.Hp(engineer).ShouldBe(151);
        Has(rig, engineer, "status.failover").ShouldBeTrue("the status stays; its cooldown is the bearer's");

        // A minute later the next such blow kills: the failover is not ready again.
        rig.Ticks(600);
        rig.Get(engineer).Vitals!.Hp = 40;
        Request(rig, monster, Poke, engineer);
        rig.Of<DeathPrevented>().Count.ShouldBe(1);
        rig.Get(engineer).Dead.ShouldBeTrue();
        Db.Statuses.Get("status.failover").LethalCooldownMs.ShouldBe(180000);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Game.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Game.sln not found above " + AppContext.BaseDirectory);
    }
}
