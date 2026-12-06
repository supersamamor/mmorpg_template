using Game.Content.Loading;
using Game.Content.Validation;
using Game.Server.Events;
using Game.Server.World;
using Game.Server.World.Combat;
using Game.Server.World.Effects;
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
/// T-1011: the four office jobs of the game's brief that tank, heal and support (Customer Service, Company Nurse, Project Accountant, Project Manager) as the real
/// <c>content/</c>: the job change, the skill trees, and each of the sixteen skills cast on the server doing what the brief says. Nothing here defines game
/// content: the few probe skills and statuses below are what a test needs around it (a monster's bolt of exactly 100, a skill with a cost and no cooldown, a root
/// and a slow for the cleanse, which no monster of the content applies yet).
/// </summary>
public class OfficeJobsSupportTests
{
    private const string CustomerService = "job.warden";
    private const string Nurse = "job.company_nurse";
    private const string Accountant = "job.project_accountant";
    private const string Manager = "job.project_manager";
    private const string Trainee = "job.wanderer";

    private const string Bolt = "skill.o_bolt";
    private const string Memo = "skill.o_memo";
    private const string Root = "status.o_root";
    private const string Slow = "status.o_slow";
    private const int BoltDamage = 100;
    private const int MemoSp = 10;
    private const int MaxHp = 1000;
    private const int MaxSp = 200;

    /// <summary>The four skills the brief gives each job, in tree order.</summary>
    private static readonly IReadOnlyDictionary<string, string[]> BriefSkills = new Dictionary<string, string[]>
    {
        [CustomerService] = ["skill.empathy_statement", "skill.hold_please", "skill.sup_call_takeover", "skill.thick_skin"],
        [Nurse] = ["skill.gamot_bless", "skill.iv_drip_tether", "skill.sick_leave", "skill.bedside_manner"],
        [Accountant] = ["skill.budget_cap", "skill.cost_reallocation", "skill.audit_trail", "skill.zero_variance"],
        [Manager] = ["skill.critical_path", "skill.scope_creep", "skill.clear_the_bottleneck", "skill.milestone_bonus"],
    };

    private static readonly IReadOnlyDictionary<string, string> ChangeQuests = new Dictionary<string, string>
    {
        [CustomerService] = "quest.warden_trial",
        [Nurse] = "quest.nurse_regularization",
        [Accountant] = "quest.accountant_regularization",
        [Manager] = "quest.manager_regularization",
    };

    public static TheoryData<string> Jobs => new() { CustomerService, Nurse, Accountant, Manager };

    public static TheoryData<string> NewJobs => new() { Nurse, Accountant, Manager };

    // ---- the rig: the real content's skills and statuses, plus the probes ----

    private static readonly MonsterDef Dummy = Caster(TestCombat.Monster("monster.o_dummy", maxHp: 1_000_000, atk: 1, def: 50, aspd: 0.001));

    private static MonsterDef Caster(MonsterDef def) =>
        def with { Stats = new Dictionary<string, double>(def.Stats) { [DerivedStats.Matk] = BoltDamage, [DerivedStats.Mdef] = 40 } };

    private static SkillDef Probe(string id, bool friendly, int range, string sp, params EffectDef[] effects) => new()
    {
        Id = id, Name = id, MaxLevel = 5, SpCost = sp, Target = new SkillTargetDef { Range = range, Friendly = friendly }, Effects = effects,
    };

    private static readonly SkillDef[] Probes =
    [
        Probe(Bolt, false, 30, "0", new DamageEffect { Magic = true, Multiplier = "1" }),
        Probe(Memo, true, 0, MemoSp.ToString(), new HealEffect { Amount = "1" }),
        Probe("skill.o_snare", false, 30, "0", TestEffects.Apply(Root, "60000")),
        Probe("skill.o_drag", false, 30, "0", TestEffects.Apply(Slow, "60000")),
        Probe("skill.o_daze", false, 30, "0", TestEffects.Apply("status.stun", "60000")),
        Probe("skill.o_park", false, 30, "0", TestEffects.Apply("status.on_hold", "60000")),
        Probe("skill.o_itch", false, 30, "0", TestEffects.Apply("status.poison", "60000")),
    ];

    private static readonly StatusDef[] ProbeStatuses =
    [
        new() { Id = Root, Name = "R", Debuff = true, Tags = ["control", "root"], PreventsMove = true },
        new()
        {
            Id = Slow, Name = "S", Debuff = true, Tags = ["slow"],
            OnApply = [new ModifyStatEffect { Modifier = new ModifierDef { Stat = DerivedStats.MoveSpeed, Op = ModifierOp.Percent, Value = "-30" } }],
        },
    ];

    private static Game.Content.Registry.ContentDatabase Db => TestGrids.SampleContent;

    private static readonly Lazy<EffectLibrary> Library = new(() =>
        new EffectLibrary(Db.Skills.All.Concat(Probes), Db.Items.All, Db.Statuses.All.Concat(ProbeStatuses), Db.Dialogue.All, Db.Quests.All));

    private static CombatRig Rig(PartyRoster? parties = null, bool ai = false, ulong seed = 1) =>
        new(TestCombat.Open(40, 12), [Dummy], TestCombat.Balance(), ai: ai, seed: seed, effects: Library.Value, parties: parties, triggers: true, content: Db,
            auras: true);

    /// <summary>1000 HP, 200 SP, no regeneration and no magic defence, so the probe bolt takes exactly 100. Attack speed and movement speed keep their formulas.</summary>
    private static StatSheet Sheet()
    {
        var sheet = TestCombat.PlayerSheet(aspd: null, speed: null, maxHp: MaxHp, hpRegen: 0, spRegen: 0, maxSp: MaxSp);
        sheet.Modifiers.Add("test", DerivedStats.Mdef, ModifierOp.Override, 0);
        sheet.Modifiers.Add("test:gear", DerivedStats.Def, ModifierOp.Flat, 20);   // a new character has no DEF to lose a share of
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

    /// <summary>A player's own order, through the intent queue: learned level, SP, cast time and cooldown all count. Runs until the skill resolved.</summary>
    private static void Use(CombatRig rig, EntityId player, string skill, EntityId? target = null, GridCell? cell = null)
    {
        var used = rig.Of<SkillUsed>().Count(u => u.Caster == player && u.SkillId == skill);
        rig.Send(new UseSkill(player, skill, 0, target, cell));
        rig.TickUntil(() => rig.Of<SkillUsed>().Count(u => u.Caster == player && u.SkillId == skill) > used, 60, skill + " resolved");
        rig.Ticks(2);
        rig.Of<SkillRefused>().ShouldBeEmpty();
    }

    /// <summary>A monster's skill as the monster AI would ask for it: dispatched, resolved, and what it set off (triggers) run.</summary>
    private static void MonsterCast(CombatRig rig, EntityId monster, string skill, EntityId target, int ticks = 4)
    {
        rig.Instance.Events.Publish(new SkillRequested(monster, skill, 1, target, null, rig.Now));
        rig.Ticks(ticks);
        rig.Of<SkillRefused>().ShouldBeEmpty();
    }

    private static ActiveStatus? Status(CombatRig rig, EntityId id, string status) => rig.Get(id).Statuses?.Find(status);

    private static bool Has(CombatRig rig, EntityId id, string status) => Status(rig, id, status) is not null;

    private static double Stat(CombatRig rig, EntityId id, string stat) => rig.Get(id).Stats!.Get(stat);

    private static void SetVitals(CombatRig rig, EntityId id, int? hp = null, int? sp = null)
    {
        if (hp is { } h) rig.Get(id).Vitals!.Hp = h;
        if (sp is { } s) rig.Get(id).Vitals!.Sp = s;
    }

    private static int Floor(double value) => (int)Math.Floor(value + 1e-9);

    // ---- the content itself ----

    [Fact]
    public void The_content_with_the_four_jobs_is_valid_against_the_default_theme()
    {
        var root = RepoRoot();
        var keys = AssetManifest.LoadKeys(AssetManifest.PathFor(Path.Combine(root, "themes"), "default"));
        var report = ContentValidator.Validate(Db, Path.Combine(root, "content"), keys, ContentValidator.DefaultRules);

        report.Issues.ShouldBeEmpty(string.Join("\n", report.Issues));
    }

    [Theory]
    [MemberData(nameof(Jobs))]
    public void Each_job_has_its_four_brief_skills_complete_and_customer_service_keeps_its_older_four(string jobId)
    {
        var job = Db.Jobs.Get(jobId);
        job.ParentJobId.ShouldBe(Trainee);
        job.Requirements!.RequiresUnlock.ShouldBeTrue();
        job.Requirements.QuestIds.ShouldBe([ChangeQuests[jobId]]);
        job.StatBonuses.ShouldNotBeEmpty();
        job.WeaponTypes.ShouldContain(WeaponTypes.Unarmed);
        job.Look!.ClothColor.ShouldNotBeNullOrEmpty();

        var tree = job.Skills.Select(s => s.SkillId).ToArray();
        var expected = jobId == CustomerService
            ? new[] { "skill.twin_strike", "skill.shockwave", "skill.iron_guard", "skill.tough_body" }.Concat(BriefSkills[jobId]).ToArray()
            : BriefSkills[jobId];
        tree.ShouldBe(expected);

        foreach (var entry in job.Skills.Where(s => BriefSkills[jobId].Contains(s.SkillId)))
        {
            var skill = Db.Skills.Get(entry.SkillId);
            skill.Name.ShouldNotBeNullOrWhiteSpace(skill.Id);
            skill.Description.ShouldNotBeNullOrWhiteSpace(skill.Id);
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
                skill.AnimationId.ShouldBe(AnimationIds.Cast, skill.Id);
            }
        }
        Db.Skills.All.Select(s => s.Name).ShouldBeUnique();
        Db.Statuses.All.Select(s => s.Name).Where(n => Db.Skills.All.Any(s => s.Passive && s.Name == n)).ShouldBe(["Zero Variance"], "a passive and the status it holds may share a name; no other status reads like a passive");
    }

    [Theory]
    [MemberData(nameof(NewJobs))]
    public void A_support_job_has_no_damage_skill_so_it_cannot_out_damage_the_fighting_jobs(string jobId)
    {
        foreach (var id in BriefSkills[jobId])
        {
            Library.Value.TryGetSkill(id, out var skill).ShouldBeTrue(id);
            Flatten(Db.Skills.Get(id).Effects).OfType<DamageEffect>().ShouldBeEmpty(id);
            skill.Id.ShouldBe(id);
        }
    }

    private static IEnumerable<EffectDef> Flatten(IEnumerable<EffectDef> effects) =>
        effects.SelectMany(e => e is AreaEffect area ? Flatten(area.Effects).Prepend(e) : [e]);

    [Fact]
    public void Each_new_job_has_a_starter_weapon_of_a_type_it_may_hold_that_the_shop_sells_and_its_quest_gives()
    {
        var weapons = new Dictionary<string, (string Item, string Type)>
        {
            [CustomerService] = ("item.steel_clipboard", WeaponTypes.Mace),
            [Nurse] = ("item.giant_thermometer", WeaponTypes.Staff),
            [Accountant] = ("item.giant_calculator", WeaponTypes.Sword2h),
            [Manager] = ("item.blueprint_tube", WeaponTypes.Spear),
        };
        var stock = Db.Shops.Get("shop.meadow_goods").Stock.Select(s => s.ItemId).ToArray();
        foreach (var (jobId, (itemId, type)) in weapons)
        {
            var item = Db.Items.Get(itemId);
            item.Equip!.WeaponType.ShouldBe(type);
            item.Equip.JobIds.ShouldBe([jobId]);
            Db.Jobs.Get(jobId).WeaponTypes.ShouldContain(type);
            stock.ShouldContain(itemId);
            if (jobId != CustomerService)
                Db.Quests.Get(ChangeQuests[jobId]).Rewards.OfType<ItemReward>().Select(r => r.ItemId).ShouldBe([itemId]);
        }
        Db.Items.Get("item.noise_headset").Equip!.Slots.ShouldBe([EquipSlots.Shield]);
        stock.ShouldContain("item.noise_headset");
    }

    // ---- the job change ----

    [Theory]
    [MemberData(nameof(Jobs))]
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

    [Theory]
    [MemberData(nameof(Jobs))]
    public void The_four_brief_skills_are_learned_in_tree_order_up_to_their_max_level_and_a_gated_one_not_before_its_prerequisite(string jobId)
    {
        var rig = Rig();
        var player = Player(rig, 2, 2, jobId);
        rig.Ticks();
        var state = State(rig, player);
        var tree = Db.Jobs.Get(jobId).Skills.Where(s => BriefSkills[jobId].Contains(s.SkillId)).ToArray();
        state.SkillPoints = tree.Sum(s => s.MaxLevel!.Value) + 1;

        var gated = tree.First(s => s.Requires.Count > 0);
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
    [MemberData(nameof(NewJobs))]
    public void A_trainee_earns_the_job_through_its_regularization_quest_given_by_the_team_lead(string jobId)
    {
        var quest = ChangeQuests[jobId];
        var rig = new QuestRig();
        var player = rig.Join();
        var state = rig.Progress(player);

        // Below base level 5 the packets are not on offer.
        rig.Talk(player, "npc.trainer");
        rig.Choose(player, "other teams");
        rig.Of<Game.Server.World.Dialogue.DialogueShown>().Last(e => e.Player == player).Choices.Select(c => c.Text).ShouldBe(["Not today."]);
        rig.Close(player);
        rig.Owe(player, 1400, 0);
        rig.TickUntil(() => state.BaseLevel >= 5, 10, "base level 5");

        rig.Talk(player, "npc.trainer");
        rig.Choose(player, "other teams");
        rig.Choose(player, jobId switch { Nurse => "The clinic", Accountant => "Finance", _ => "The PMO" });
        rig.Close(player);
        rig.TickUntil(() => state.ActiveQuests.ContainsKey(quest), 10, "the quest");

        rig.Owe(player, 100_000, 100_000);
        rig.TickUntil(() => state.ActiveQuests[quest].Step == 1, 10, "the level step");

        switch (jobId)
        {
            case Nurse:
                rig.PickUp(player, "item.antidote", 3);
                break;
            case Accountant:
                rig.PickUp(player, "item.beetle_shell", 2);
                break;
            default:
                rig.Boost(player);   // the walk passes monsters
                rig.Send(new MoveTo(player, new GridCell(40, 12)));
                rig.TickUntil(() => state.ActiveQuests[quest].Step == 2, 400, "the site walk");
                for (var i = 0; i < 4; i++) rig.Kill(player, "monster.mossling");
                rig.Send(new MoveTo(player, QuestRig.Start));
                rig.TickUntil(() => rig.Get(player).Cell.Equals(QuestRig.Start), 400, "the walk back");
                break;
        }
        rig.Ticks(3);

        rig.Send(new ChangeJob(player, jobId));
        rig.Ticks(2);
        rig.Of<JobChangeRefused>().Last().Reason.ShouldBe(SkillReasons.QuestNotCompleted);

        rig.Talk(player, "npc.trainer");
        rig.TickUntil(() => rig.Of<QuestCompleted>().Any(c => c.QuestId == quest), 10, "the completion");
        rig.Ticks(3);
        state.UnlockedJobs.ShouldContain(jobId);
        var weapon = Db.Quests.Get(quest).Rewards.OfType<ItemReward>().Single().ItemId;
        rig.Count(player, weapon).ShouldBe(1);
        rig.Count(player, "item.antidote").ShouldBe(0);
        rig.Count(player, "item.beetle_shell").ShouldBe(0);

        rig.Send(new ChangeJob(player, jobId));
        rig.TickUntil(() => state.JobId == jobId, 10, "the job change");
    }

    // ---- Customer Service ----

    private static EntityId Brained(CombatRig rig, GridCell cell)
    {
        var id = rig.AddMonster(Dummy, cell);
        rig.Ticks();
        rig.Instance.Events.Publish(new EntitySpawned(id, EntityKind.Monster, Dummy.Id, cell, -1));
        rig.Ticks();
        return id;
    }

    [Fact]
    public void Empathy_Statement_pulls_the_monsters_around_the_caster_onto_it_and_its_shield_soaks_the_hit()
    {
        var rig = Rig(ai: true);
        var tank = Player(rig, 4, 4, CustomerService, ("skill.empathy_statement", 5));
        var ally = Player(rig, 4, 6);
        rig.Ticks();
        var monster = Brained(rig, new GridCell(6, 5));
        var far = Brained(rig, new GridCell(20, 5));
        var caster = rig.AddMonster(Dummy, new GridCell(8, 4));   // no brain: it only casts what the test asks for
        rig.Ticks();
        rig.Instance.Events.Publish(new SkillRequested(ally, Bolt, 1, monster, null, rig.Now));
        rig.Instance.Events.Publish(new SkillRequested(ally, Bolt, 1, far, null, rig.Now));
        rig.Ticks(3);
        rig.Of<AggroGained>().Select(a => (a.Monster, a.Target, a.Reason)).ShouldBe([(monster, ally, AggroReasons.Attacked), (far, ally, AggroReasons.Attacked)], ignoreOrder: true);

        Use(rig, tank, "skill.empathy_statement");
        rig.Ticks(2);

        // The taunt: the monster within 3 cells turns on the tank, the far one does not; level 5 holds it 6 seconds.
        rig.Of<AggroGained>().Where(a => a.Reason == AggroReasons.Taunted).ShouldBe([new AggroGained(monster, tank, AggroReasons.Taunted)]);
        rig.Of<TauntRequested>().Single().DurationMs.ShouldBe(6000);

        // The shield: a quarter of the tank's max HP at level 5, for 8 seconds; a bolt of 100 does not reach its HP.
        var shield = Status(rig, tank, "status.empathy_shield")!;
        shield.AbsorbLeft.ShouldBeInRange(MaxHp / 4 - 5, MaxHp / 4);   // the taunted monster may have landed a hit of 1 on it
        (shield.EndsAtMs - shield.StartedAtMs).ShouldBe(8000);
        MonsterCast(rig, caster, Bolt, tank, ticks: 2);
        rig.Hp(tank).ShouldBe(MaxHp);
        rig.Of<DamageAbsorbed>().Single(a => a.Source == caster).Amount.ShouldBe(BoltDamage);
        Has(rig, ally, "status.empathy_shield").ShouldBeFalse();
    }

    [Fact]
    public void Hold_Please_holds_one_enemy_for_its_duration_after_a_cast_time()
    {
        var rig = Rig();
        var tank = Player(rig, 4, 4, CustomerService, ("skill.hold_please", 5));
        var monster = rig.AddMonster(Dummy, new GridCell(7, 4));
        rig.Ticks();

        rig.Send(new UseSkill(tank, "skill.hold_please", 0, monster, null));
        rig.Ticks(2);
        rig.Of<SkillCastStarted>().Single().CastMs.ShouldBe(Floor(600 * Stat(rig, tank, DerivedStats.CastTimeMod)));
        Has(rig, monster, "status.on_hold").ShouldBeFalse("it lands when the cast ends");
        rig.TickUntil(() => Has(rig, monster, "status.on_hold"), 20, "the hold");

        var hold = Status(rig, monster, "status.on_hold")!;
        (hold.EndsAtMs - hold.StartedAtMs).ShouldBe(1500 + 5 * 300);
        var statuses = rig.Get(monster).Statuses!;
        (statuses.PreventsMove, statuses.PreventsAttack, statuses.PreventsSkills).ShouldBe((true, true, true));
        rig.Of<SkillCooldownStarted>().Single().ShouldBe(new SkillCooldownStarted(tank, "skill.hold_please", 15000));
        rig.Get(tank).Vitals!.Sp.ShouldBe(MaxSp - 22);

        rig.Ticks(25);
        Has(rig, monster, "status.on_hold").ShouldBeTrue("2.5 s in");
        rig.Ticks(8);
        Has(rig, monster, "status.on_hold").ShouldBeFalse("3 s are over");
        rig.Of<StatusExpired>().Single().ShouldBe(new StatusExpired(monster, "status.on_hold"));
    }

    [Fact]
    public void Sup_Call_Takeover_moves_a_share_of_an_allys_damage_onto_the_caster()
    {
        var rig = Rig();
        var tank = Player(rig, 4, 4, CustomerService, ("skill.sup_call_takeover", 3));
        var ally = Player(rig, 6, 4);
        var monster = rig.AddMonster(Dummy, new GridCell(9, 4));
        rig.Ticks();

        Use(rig, tank, "skill.sup_call_takeover", ally);
        var link = Status(rig, ally, "status.sup_call")!;
        link.RedirectShare.ShouldBe(0.6, 1e-9);   // 0.3 + level * 0.1
        (link.EndsAtMs - link.StartedAtMs).ShouldBe(10000);

        MonsterCast(rig, monster, Bolt, ally);

        rig.Hp(ally).ShouldBe(MaxHp - 40);
        rig.Hp(tank).ShouldBe(MaxHp - 60);
        rig.Of<DamageRedirected>().Single().ShouldBe(new DamageRedirected(monster, ally, tank, "status.sup_call", 60));
    }

    [Fact]
    public void Thick_Skin_raises_max_hp_and_stacks_defence_with_every_hit_taken()
    {
        const int Level = 4;
        var plain = TestCombat.PlayerSheet(hpRegen: 0);
        var learned = TestCombat.PlayerSheet(hpRegen: 0);
        Game.Shared.Skills.SkillRules.ApplyPassive(learned, Db.Skills.Get("skill.thick_skin"), Level, new Game.Shared.Formulas.FormulaContext());
        learned.Get(DerivedStats.MaxHp).ShouldBe(plain.Get(DerivedStats.MaxHp) * 1.08, 1e-9);   // + level * 2 percent

        var rig = Rig();
        var tank = Player(rig, 4, 4, CustomerService, ("skill.thick_skin", Level));
        var other = Player(rig, 4, 6);
        var monster = rig.AddMonster(Dummy, new GridCell(7, 4));
        rig.Ticks();
        var def = Stat(rig, tank, DerivedStats.Def);

        for (var hit = 1; hit <= 6; hit++)
        {
            MonsterCast(rig, monster, Bolt, tank);
            Status(rig, tank, "status.thicker_skin")!.Stacks.ShouldBe(Math.Min(hit, 5));
        }

        Stat(rig, tank, DerivedStats.Def).ShouldBe(def + 5 * 2);   // ceil(level / 2) a stack
        Has(rig, other, "status.thicker_skin").ShouldBeFalse();
        rig.Ticks(65);
        Has(rig, tank, "status.thicker_skin").ShouldBeFalse("six seconds without a hit");
    }

    // ---- Company Nurse ----

    [Fact]
    public void The_blessing_heals_the_allies_around_the_nurse_a_quarter_more_below_forty_percent_and_cures_the_itch()
    {
        var rig = Rig();
        var nurse = Player(rig, 4, 4, Nurse, ("skill.gamot_bless", 3));
        var hurt = Player(rig, 6, 4);
        var low = Player(rig, 4, 6);
        var away = Player(rig, 12, 4);
        var monster = rig.AddMonster(Dummy, new GridCell(8, 8));
        rig.Ticks();
        MonsterCast(rig, monster, "skill.o_itch", low);
        Has(rig, low, "status.poison").ShouldBeTrue();
        SetVitals(rig, nurse, hp: 500);
        SetVitals(rig, hurt, hp: 400);   // exactly 40%: not below
        SetVitals(rig, low, hp: 390);
        SetVitals(rig, away, hp: 500);
        var amount = 15 + 3 * 10 + (int)Stat(rig, nurse, PrimaryStats.Int);

        Use(rig, nurse, "skill.gamot_bless");

        var healed = rig.Of<HpRestored>().Where(h => h.Source == nurse).ToDictionary(h => h.Target, h => h.Amount);
        healed.Keys.ShouldBe([nurse, hurt, low], ignoreOrder: true);   // 3 cells around the nurse
        healed[nurse].ShouldBe(amount);
        healed[hurt].ShouldBe(amount);
        healed[low].ShouldBe(Floor(amount * 1.25));
        Has(rig, low, "status.poison").ShouldBeFalse();
        rig.Of<StatusRemoved>().Single().ShouldBe(new StatusRemoved(low, "status.poison", StatusEndReasons.Removed));
        rig.Hp(away).ShouldBe(500);
        rig.Get(nurse).Vitals!.Sp.ShouldBe(MaxSp - 28);
    }

    [Fact]
    public void Sick_Leave_makes_one_ally_take_no_damage_for_three_seconds()
    {
        var rig = Rig();
        var nurse = Player(rig, 4, 4, Nurse, ("skill.sick_leave", 3));
        var ally = Player(rig, 6, 4);
        var monster = rig.AddMonster(Dummy, new GridCell(9, 4));
        rig.Ticks();

        Use(rig, nurse, "skill.sick_leave", ally);
        var leave = Status(rig, ally, "status.sick_leave")!;
        (leave.EndsAtMs - leave.StartedAtMs).ShouldBe(3000);
        rig.Get(ally).Statuses!.Immune.ShouldBeTrue();
        rig.Of<SkillCooldownStarted>().Single().ShouldBe(new SkillCooldownStarted(nurse, "skill.sick_leave", 60000));

        MonsterCast(rig, monster, Bolt, ally, ticks: 2);
        MonsterCast(rig, monster, Bolt, nurse, ticks: 2);
        rig.Hp(ally).ShouldBe(MaxHp);
        rig.Hp(nurse).ShouldBe(MaxHp - BoltDamage, "the leave is the ally's, not the nurse's");

        rig.TickUntil(() => !Has(rig, ally, "status.sick_leave"), 40, "the leave ends");
        (rig.Now - leave.StartedAtMs).ShouldBeInRange(3000, 3200);
        MonsterCast(rig, monster, Bolt, ally, ticks: 2);
        rig.Hp(ally).ShouldBe(MaxHp - BoltDamage);
    }

    [Fact]
    public void IV_Drip_Tether_heals_its_bearer_every_second_for_ten_seconds_a_quarter_more_below_forty_percent()
    {
        var rig = Rig();
        var first = Player(rig, 4, 4, Nurse, ("skill.iv_drip_tether", 5));
        var second = Player(rig, 4, 8, Nurse, ("skill.iv_drip_tether", 5));
        var hurt = Player(rig, 8, 4);
        var low = Player(rig, 8, 8);
        rig.Ticks();
        SetVitals(rig, hurt, hp: 500);
        SetVitals(rig, low, hp: 100);
        var tick = 3 + 5 * 2 + (int)Stat(rig, first, PrimaryStats.Int) / 4;

        Use(rig, first, "skill.iv_drip_tether", hurt);
        Use(rig, second, "skill.iv_drip_tether", low);
        var drip = Status(rig, hurt, "status.iv_drip")!;
        (drip.EndsAtMs - drip.StartedAtMs).ShouldBe(10000);
        rig.Send(new MoveTo(first, new GridCell(30, 2)));   // the drip is not a leash: the nurse may walk off
        rig.TickUntil(() => !Has(rig, hurt, "status.iv_drip") && !Has(rig, low, "status.iv_drip"), 120, "both drips end");

        rig.Of<HpRestored>().Where(h => h.Target == hurt).Select(h => (h.Source, h.Amount)).ShouldBe(Enumerable.Repeat((first, tick), 10));
        rig.Of<HpRestored>().Where(h => h.Target == low).Select(h => (h.Source, h.Amount)).ShouldBe(Enumerable.Repeat((second, Floor(tick * 1.25)), 10));
        rig.Hp(hurt).ShouldBe(500 + 10 * tick);
    }

    [Fact]
    public void Bedside_Manner_shields_the_nurse_when_it_uses_a_skill_at_most_once_in_ten_seconds()
    {
        var rig = Rig();
        var nurse = Player(rig, 4, 4, Nurse, ("skill.bedside_manner", 5), (Memo, 1));
        var plain = Player(rig, 4, 8, Nurse, (Memo, 1));
        var monster = rig.AddMonster(Dummy, new GridCell(9, 4));
        rig.Ticks();

        Use(rig, nurse, Memo);
        Use(rig, plain, Memo);
        rig.Ticks(2);

        var calm = Status(rig, nurse, "status.bedside_calm")!;
        calm.AbsorbLeft.ShouldBe(MaxHp * 14 / 100);   // 4 + level * 2 percent of max HP
        (calm.EndsAtMs - calm.StartedAtMs).ShouldBe(6000);
        Has(rig, plain, "status.bedside_calm").ShouldBeFalse("only who learned it");
        MonsterCast(rig, monster, Bolt, nurse, ticks: 2);
        rig.Hp(nurse).ShouldBe(MaxHp);
        calm.AbsorbLeft.ShouldBe(MaxHp * 14 / 100 - BoltDamage);

        Use(rig, nurse, Memo);
        rig.Ticks(2);
        rig.Of<TriggerFired>().Count(f => f.Owner == nurse).ShouldBe(1, "its internal cooldown");
        rig.Ticks(100);
        Use(rig, nurse, Memo);
        rig.Ticks(2);
        rig.Of<TriggerFired>().Count(f => f.Owner == nurse).ShouldBe(2);
    }

    // ---- Project Accountant ----

    [Fact]
    public void Budget_Cap_shields_the_allies_around_the_accountant_and_the_shield_soaks_damage_until_it_is_empty()
    {
        var rig = Rig();
        var accountant = Player(rig, 4, 4, Accountant, ("skill.budget_cap", 2));
        var ally = Player(rig, 7, 4);
        var away = Player(rig, 12, 4);
        var monster = rig.AddMonster(Dummy, new GridCell(9, 6));
        rig.Ticks();
        var pool = 20 + 2 * 10 + (int)Stat(rig, accountant, PrimaryStats.Int);
        pool.ShouldBeLessThan(BoltDamage);

        Use(rig, accountant, "skill.budget_cap");

        foreach (var id in new[] { accountant, ally })
        {
            var cap = Status(rig, id, "status.budget_cap")!;
            cap.AbsorbLeft.ShouldBe(pool);
            (cap.EndsAtMs - cap.StartedAtMs).ShouldBe(10000);
        }
        Has(rig, away, "status.budget_cap").ShouldBeFalse("beyond 4 cells");

        MonsterCast(rig, monster, Bolt, ally);
        rig.Of<DamageAbsorbed>().Single().ShouldBe(new DamageAbsorbed(monster, ally, "status.budget_cap", pool, 0));
        rig.Hp(ally).ShouldBe(MaxHp - (BoltDamage - pool));
        rig.Of<StatusRemoved>().Single().ShouldBe(new StatusRemoved(ally, "status.budget_cap", StatusEndReasons.Depleted));
    }

    [Fact]
    public void Cost_Reallocation_moves_sp_to_an_ally_and_raises_its_magic_attack()
    {
        var rig = Rig();
        var accountant = Player(rig, 4, 4, Accountant, ("skill.cost_reallocation", 3));
        var ally = Player(rig, 7, 4);
        rig.Ticks();
        SetVitals(rig, ally, sp: 50);
        var matk = Stat(rig, ally, DerivedStats.Matk);
        matk.ShouldBeGreaterThan(0);

        Use(rig, accountant, "skill.cost_reallocation", ally);

        rig.Get(accountant).Vitals!.Sp.ShouldBe(MaxSp - 45);   // 15 + level * 10
        rig.Get(ally).Vitals!.Sp.ShouldBe(50 + 36);            // 12 + level * 8
        rig.Of<SpRestored>().Single().ShouldBe(new SpRestored(accountant, ally, 36, 86));
        Stat(rig, ally, DerivedStats.Matk).ShouldBe(matk * 1.14, 1e-9);   // 5 + level * 3 percent
        var budget = Status(rig, ally, "status.extra_budget")!;
        (budget.EndsAtMs - budget.StartedAtMs).ShouldBe(15000);
        Stat(rig, accountant, DerivedStats.Matk).ShouldBe(matk);
    }

    [Fact]
    public void Audit_Trail_shreds_the_def_and_mdef_of_the_enemies_in_its_area()
    {
        var rig = Rig();
        var accountant = Player(rig, 4, 4, Accountant, ("skill.audit_trail", 5));
        var ally = Player(rig, 8, 5);
        var inside = rig.AddMonster(Dummy, new GridCell(8, 4));
        var edge = rig.AddMonster(Dummy, new GridCell(10, 6));
        var outside = rig.AddMonster(Dummy, new GridCell(11, 4));
        rig.Ticks();
        rig.Get(ally).Stats!.Modifiers.Add("test", DerivedStats.Matk, ModifierOp.Override, 1000);

        Use(rig, accountant, "skill.audit_trail", cell: new GridCell(8, 4));

        foreach (var monster in new[] { inside, edge })
        {
            // 10 + level * 8 percent off both, on the dummy's listed DEF 50 and MDEF 40 (T-1030: modifiers count on a monster's listed stats).
            Stat(rig, monster, DerivedStats.Def).ShouldBe(25);
            Stat(rig, monster, DerivedStats.Mdef).ShouldBe(20);
            Stat(rig, monster, DerivedStats.DamageTaken).ShouldBe(0);
            var audited = Status(rig, monster, "status.audited")!;
            (audited.EndsAtMs - audited.StartedAtMs).ShouldBe(10000);
        }
        Has(rig, outside, "status.audited").ShouldBeFalse("3 cells from the audited cell");
        Has(rig, ally, "status.audited").ShouldBeFalse("a hostile area spares the caster's side");
        rig.Of<DamageDealt>().ShouldBeEmpty("the audit itself hurts nobody");

        Stat(rig, outside, DerivedStats.Def).ShouldBe(50);
        Stat(rig, outside, DerivedStats.Mdef).ShouldBe(40);

        // Whoever hits an audited enemy deals more: the same bolt of 1000 on the one outside and on the one inside (magic_damage: matk * 100 / (100 + t_mdef * 3)).
        rig.Instance.Events.Publish(new SkillRequested(ally, Bolt, 1, outside, null, rig.Now));
        rig.Instance.Events.Publish(new SkillRequested(ally, Bolt, 1, inside, null, rig.Now));
        rig.Ticks(3);
        rig.Of<DamageDealt>().Single(d => d.Target == outside).Amount.ShouldBe(454);   // 100000 / 220
        rig.Of<DamageDealt>().Single(d => d.Target == inside).Amount.ShouldBe(625);    // 100000 / 160

        // It comes off with the status.
        rig.TickUntil(() => !Has(rig, inside, "status.audited"), 120, "the audit ran out");
        Stat(rig, inside, DerivedStats.Def).ShouldBe(50);
        Stat(rig, inside, DerivedStats.Mdef).ShouldBe(40);
    }

    [Fact]
    public void Zero_Variance_refunds_the_sp_of_a_party_members_skill_by_chance_and_only_near_the_accountant()
    {
        const int Casts = 60;
        var roster = new PartyRoster();
        var rig = Rig(roster);
        var accountant = Player(rig, 4, 4, Accountant, ("skill.zero_variance", 5));
        var member = Player(rig, 7, 4, Trainee, (Memo, 1));
        var stranger = Player(rig, 4, 7, Trainee, (Memo, 1));
        var distant = Player(rig, 30, 4, Trainee, (Memo, 1));
        rig.Ticks();
        roster.Set(new PartyView(1, accountant, [accountant, member, distant]));

        // The passive is an aura: it holds the status on the party within 8 cells, at the level it is learned at.
        rig.TickUntil(() => Has(rig, member, "status.zero_variance"), 20, "the aura covers the member");
        Status(rig, member, "status.zero_variance")!.Level.ShouldBe(5);
        Has(rig, accountant, "status.zero_variance").ShouldBeTrue();
        Has(rig, stranger, "status.zero_variance").ShouldBeFalse("not in the party");
        Has(rig, distant, "status.zero_variance").ShouldBeFalse("beyond 8 cells");

        for (var i = 0; i < Casts; i++)
        {
            SetVitals(rig, member, sp: 100);
            SetVitals(rig, stranger, sp: 100);
            rig.Send(new UseSkill(member, Memo, 0, null, null));
            rig.Send(new UseSkill(stranger, Memo, 0, null, null));
            rig.Ticks(5);
        }

        rig.Of<SkillUsed>().Count(u => u.Caster == member && u.SpCost == MemoSp).ShouldBe(Casts);
        var refunds = rig.Of<SpRestored>().Where(r => r.Target == member).ToList();
        refunds.ShouldAllBe(r => r.Amount == MemoSp && r.Source == member);
        refunds.Count.ShouldBeInRange(2, 20, "15% of 60 casts at level 5, on a fixed seed");
        rig.Of<SpRestored>().ShouldAllBe(r => r.Target == member);
    }

    // ---- Project Manager ----

    [Fact]
    public void Critical_Path_cuts_the_cooldowns_and_cast_times_of_the_allies_around_the_manager_by_a_quarter()
    {
        var rig = Rig();
        var manager = Player(rig, 4, 4, Manager, ("skill.critical_path", 3));
        var ally = Player(rig, 8, 4, Nurse, ("skill.second_wind", 1), ("skill.gamot_bless", 1));
        var away = Player(rig, 12, 4);
        rig.Ticks();
        var castMod = Stat(rig, ally, DerivedStats.CastTimeMod);

        Use(rig, manager, "skill.critical_path");

        foreach (var id in new[] { manager, ally })
        {
            var path = Status(rig, id, "status.critical_path")!;
            (path.EndsAtMs - path.StartedAtMs).ShouldBe(20000);   // 8 s + 4 s a level
            Stat(rig, id, DerivedStats.CooldownMod).ShouldBe(-25);
        }
        Stat(rig, ally, DerivedStats.CastTimeMod).ShouldBe(castMod * 0.75, 1e-9);
        Has(rig, away, "status.critical_path").ShouldBeFalse("beyond 6 cells");

        rig.Send(new UseSkill(ally, "skill.second_wind", 0, null, null));
        rig.Ticks(3);
        rig.Of<SkillCooldownStarted>().Single(c => c.Player == ally).ShouldBe(new SkillCooldownStarted(ally, "skill.second_wind", 5625));   // 7500 x 0.75
        rig.Send(new UseSkill(ally, "skill.gamot_bless", 0, null, null));
        rig.Ticks(2);
        rig.Of<SkillCastStarted>().Single().CastMs.ShouldBe(Floor(1000 * castMod * 0.75));
    }

    [Fact]
    public void Scope_Creep_gives_the_allies_around_the_manager_attack_and_speed_for_some_defence()
    {
        var rig = Rig();
        var manager = Player(rig, 4, 4, Manager, ("skill.scope_creep", 5));
        var ally = Player(rig, 8, 4);
        var away = Player(rig, 12, 4);
        rig.Ticks();
        string[] stats = [DerivedStats.Atk, DerivedStats.Aspd, DerivedStats.MoveSpeed, DerivedStats.Def];
        var before = stats.Select(s => Stat(rig, ally, s)).ToArray();
        before.ShouldAllBe(v => v > 0);

        Use(rig, manager, "skill.scope_creep");

        foreach (var id in new[] { manager, ally })
        {
            var creep = Status(rig, id, "status.scope_creep")!;
            (creep.EndsAtMs - creep.StartedAtMs).ShouldBe(12000);
        }
        Stat(rig, ally, DerivedStats.Atk).ShouldBe(before[0] * 1.3, 1e-9);         // +30% at level 5
        Stat(rig, ally, DerivedStats.Aspd).ShouldBe(before[1] * 1.3, 1e-9);
        Stat(rig, ally, DerivedStats.MoveSpeed).ShouldBe(before[2] * 1.3, 1e-9);
        Stat(rig, ally, DerivedStats.Def).ShouldBe(before[3] * 0.9, 1e-9);         // -10%
        Has(rig, away, "status.scope_creep").ShouldBeFalse("beyond 6 cells");

        rig.Ticks(125);
        stats.Select(s => Stat(rig, ally, s)).ShouldBe(before);
    }

    [Fact]
    public void Clear_the_Bottleneck_frees_the_allies_around_the_manager_from_stun_root_and_slow_and_speeds_them_up()
    {
        var rig = Rig();
        var manager = Player(rig, 4, 4, Manager, ("skill.clear_the_bottleneck", 3));
        var ally = Player(rig, 8, 4);
        var monster = rig.AddMonster(Dummy, new GridCell(10, 8));
        rig.Ticks();
        var speed = Stat(rig, ally, DerivedStats.MoveSpeed);
        foreach (var probe in new[] { "skill.o_daze", "skill.o_park", "skill.o_snare", "skill.o_drag", "skill.o_itch" }) MonsterCast(rig, monster, probe, ally, ticks: 2);
        string[] held = ["status.stun", "status.on_hold", Root, Slow];
        foreach (var status in held) Has(rig, ally, status).ShouldBeTrue(status);
        rig.Get(ally).Statuses!.PreventsMove.ShouldBeTrue();

        Use(rig, manager, "skill.clear_the_bottleneck");

        foreach (var status in held) Has(rig, ally, status).ShouldBeFalse(status);
        rig.Of<StatusRemoved>().Where(r => r.Target == ally && r.Reason == StatusEndReasons.Removed).Select(r => r.StatusId).ShouldBe(held, ignoreOrder: true);
        Has(rig, ally, "status.poison").ShouldBeTrue("the Itch is not a stun, a root or a slow");
        rig.Get(ally).Statuses!.PreventsMove.ShouldBeFalse();
        var lane = Status(rig, ally, "status.fast_lane")!;
        (lane.EndsAtMs - lane.StartedAtMs).ShouldBe(7000);                    // 4 s + 1 s a level
        Stat(rig, ally, DerivedStats.MoveSpeed).ShouldBe(speed * 1.3, 1e-9);   // 15 + level * 5 percent
    }

    [Fact]
    public void Milestone_Bonus_restores_eight_percent_hp_and_sp_to_the_party_when_a_boss_changes_phase()
    {
        var roster = new PartyRoster();
        var rig = Rig(roster);
        var manager = Player(rig, 4, 4, Manager, ("skill.milestone_bonus", 1));
        var member = Player(rig, 8, 4);
        var stranger = Player(rig, 4, 8);
        var boss = rig.AddMonster(Dummy, new GridCell(10, 4));
        rig.Ticks();
        roster.Set(new PartyView(1, manager, [manager, member]));
        foreach (var id in new[] { manager, member, stranger }) SetVitals(rig, id, hp: 500, sp: 50);

        rig.Triggers.BossPhaseChanged(boss);   // the reserved event's subscription point: nothing in the game raises it yet
        rig.Ticks(2);

        foreach (var id in new[] { manager, member })
        {
            rig.Hp(id).ShouldBe(500 + MaxHp * 8 / 100);
            rig.Get(id).Vitals!.Sp.ShouldBe(50 + MaxSp * 8 / 100);
        }
        rig.Hp(stranger).ShouldBe(500);
        rig.Of<TriggerFired>().Single().ShouldBe(new TriggerFired(manager, "skill.milestone_bonus", false, 0, 1, boss, 0, 0));
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Game.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Game.sln not found above " + AppContext.BaseDirectory);
    }
}
