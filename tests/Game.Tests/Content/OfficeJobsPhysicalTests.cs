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
/// T-1012: the four office jobs of the game's brief that deal the damage (Sales and Marketing, Quality Assurance, Accounts Payable, Procurement) as the real
/// <c>content/</c>: the job change, the skill trees, the regularization quests, and each of the fifteen skills cast on the server doing what the brief says.
/// Nothing here defines game content: the probes below are what a test needs around it (a bolt that provokes, a fixed hit that kills, a hit that always crits).
/// The numbers are made round on purpose: every player has an ATK of exactly 100, always hits and never crits by chance, and the dummy has a DEF of 50, so an
/// ordinary hit is 40 before its skill's multiplier (<c>physical_damage</c>: 100 * 100 / (100 + 50 * 3)) and one that ignores 80% of the DEF is 76.
/// A physical skill still rolls to hit and <c>formulas.yaml</c> caps that chance at 95%, so a test that needs the blow itself asks for one that landed
/// (<see cref="Landed"/>): a miss is cast again, past the cooldown.
/// </summary>
public class OfficeJobsPhysicalTests
{
    private const string Sales = "job.sales_marketing";
    private const string Qa = "job.quality_assurance";
    private const string Payables = "job.accounts_payable";
    private const string Procurement = "job.procurement";
    private const string Trainee = "job.wanderer";

    private const string Bolt = "skill.p_bolt";
    private const string Poke = "skill.p_poke";
    private const string SureCrit = "skill.p_crit";
    private const int MaxHp = 1000;
    private const int MaxSp = 200;
    private const int DummyDef = 50;
    private const int PlainHit = 40;     // 100 * 100 / (100 + 50 * 3)
    private const int PiercingHit = 76;  // 100 * 100 / (100 + 50 * 0.2 * 3), floored

    /// <summary>The skills the brief gives each job, in tree order. Accounts Payable has three: Asset Appraisal waits for the player refine service.</summary>
    private static readonly IReadOnlyDictionary<string, string[]> BriefSkills = new Dictionary<string, string[]>
    {
        [Sales] = ["skill.cold_call", "skill.overpromise", "skill.viral_campaign", "skill.commission_driven"],
        [Qa] = ["skill.zero_tolerance_shot", "skill.defect_spotter", "skill.auto_fail_compliance", "skill.eagle_eyed_calibration"],
        [Payables] = ["skill.filing_cabinet_ram", "skill.petty_cash_liquidation", "skill.tax_exemption"],
        [Procurement] = ["skill.bulk_order_barrage", "skill.canvass_and_bid", "skill.emergency_restock", "skill.wholesale_master"],
    };

    private static readonly IReadOnlyDictionary<string, string> ChangeQuests = new Dictionary<string, string>
    {
        [Sales] = "quest.sales_regularization",
        [Qa] = "quest.qa_regularization",
        [Payables] = "quest.payables_regularization",
        [Procurement] = "quest.procurement_regularization",
    };

    private static readonly IReadOnlyDictionary<string, (string Item, string Type, string Accessory)> Gear = new Dictionary<string, (string, string, string)>
    {
        [Sales] = ("item.ring_light_daggers", WeaponTypes.Dagger, "item.megaphone"),
        [Qa] = ("item.laser_crossbow", WeaponTypes.Bow, "item.calibration_lens"),
        [Payables] = ("item.rubber_stamp_hammer", WeaponTypes.Mace, "item.rolling_cabinet"),
        [Procurement] = ("item.purchase_order_cannon", WeaponTypes.Bow, "item.crate_backpack"),
    };

    private static readonly string[] Flasks = ["status.scalded", "status.paper_cut", "status.sticky_floor", "status.dented"];

    public static TheoryData<string> Jobs => new() { Sales, Qa, Payables, Procurement };

    // ---- the rig: the real content's skills and statuses, plus the probes ----

    private static readonly MonsterDef Dummy = TestCombat.Monster("monster.p_dummy", maxHp: 1_000_000, atk: 1, def: DummyDef, aspd: 0.001);
    private static readonly MonsterDef Fixed = Dummy with { Id = "monster.p_fixed", Immovable = true };
    private static readonly MonsterDef Frail = TestCombat.Monster("monster.p_frail", maxHp: 10, atk: 1, aspd: 0.001);

    private static SkillDef Probe(string id, params EffectDef[] effects) => new()
    {
        Id = id, Name = id, MaxLevel = 5, SpCost = "0", Target = new SkillTargetDef { Range = 30, Friendly = false }, Effects = effects,
    };

    private static readonly SkillDef[] Probes =
    [
        Probe(Bolt, new DamageEffect { Magic = true, Multiplier = "1" }),
        Probe(Poke, new DamageEffect { Amount = "50" }),
        Probe(SureCrit, new DamageEffect { Multiplier = "1", AlwaysCrit = true }),
    ];

    private static Game.Content.Registry.ContentDatabase Db => TestGrids.SampleContent;

    private static readonly Lazy<EffectLibrary> Library = new(() =>
        new EffectLibrary(Db.Skills.All.Concat(Probes), Db.Items.All, Db.Statuses.All, Db.Dialogue.All, Db.Quests.All));

    private static CombatRig Rig(PartyRoster? parties = null, bool ai = false, ulong seed = 1) =>
        new(TestCombat.Open(40, 12), [Dummy, Fixed, Frail], TestCombat.Balance(), ai: ai, seed: seed, effects: Library.Value, parties: parties, triggers: true, content: Db,
            auras: true, zones: true);

    /// <summary>
    /// 1000 HP, 200 SP, no regeneration; an ATK of exactly 100, a HIT at the formulas' cap of 95% and a CRIT of exactly 0, all as flat modifiers so that a
    /// buff's percent still shows. Attack speed and movement speed keep their formulas.
    /// </summary>
    private static StatSheet Sheet()
    {
        var sheet = TestCombat.PlayerSheet(aspd: null, speed: null, maxHp: MaxHp, hpRegen: 0, spRegen: 0, maxSp: MaxSp);
        sheet.Modifiers.Add("test", DerivedStats.Atk, ModifierOp.Flat, 100 - sheet.Get(DerivedStats.Atk));
        sheet.Modifiers.Add("test", DerivedStats.Hit, ModifierOp.Flat, 1000);
        sheet.Modifiers.Add("test", DerivedStats.Crit, ModifierOp.Flat, -sheet.Get(DerivedStats.Crit));
        sheet.Get(DerivedStats.Atk).ShouldBe(100);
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

    /// <summary>Puts the job's weapon type in the player's hand with a weapon attack of 0 (the ATK stays 100), as the inventory would tell the entity.</summary>
    private static void Arm(CombatRig rig, EntityId player, string job) =>
        rig.Get(player).Weapon = new EquippedWeapon(Gear[job].Item, Gear[job].Type, 0, 0, 1, null);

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

    private static ActiveStatus? Status(CombatRig rig, EntityId id, string status) => rig.Get(id).Statuses?.Find(status);

    private static bool Has(CombatRig rig, EntityId id, string status) => Status(rig, id, status) is not null;

    private static double Stat(CombatRig rig, EntityId id, string stat) => rig.Get(id).Stats!.Get(stat);

    private static int Floor(double value) => (int)Math.Floor(value + 1e-9);

    private static List<DamageDealt> Hits(CombatRig rig, EntityId source, EntityId target) =>
        rig.Of<DamageDealt>().Where(d => d.Source == source && d.Target == target && d.Result != HitResults.Status).ToList();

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

    private static EntityId Brained(CombatRig rig, GridCell cell)
    {
        var id = rig.AddMonster(Dummy, cell);
        rig.Ticks();
        rig.Instance.Events.Publish(new EntitySpawned(id, EntityKind.Monster, Dummy.Id, cell, -1));
        rig.Ticks();
        return id;
    }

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
    public void Each_job_hangs_under_the_trainee_with_its_brief_skills_complete(string jobId)
    {
        var job = Db.Jobs.Get(jobId);
        job.ParentJobId.ShouldBe(Trainee);
        (job.Requirements!.MinBaseLevel, job.Requirements.MinJobLevel, job.Requirements.RequiresUnlock).ShouldBe((10, 8, true));
        job.Requirements.QuestIds.ShouldBe([ChangeQuests[jobId]]);
        job.StatBonuses.ShouldNotBeEmpty();
        job.StatBonuses.Select(b => b.Stat).ShouldNotContain(DerivedStats.MaxHp, "a damage job is more fragile than the tank: no HP from the job");
        job.WeaponTypes.ShouldContain(WeaponTypes.Unarmed);
        job.Look!.ClothColor.ShouldNotBeNullOrEmpty();
        job.IconAssetKey.ShouldBe("icon." + jobId);
        job.Skills.Select(s => s.SkillId).ShouldBe(BriefSkills[jobId]);

        foreach (var entry in job.Skills)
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
    }

    [Fact]
    public void Each_job_has_a_starter_weapon_of_a_type_it_may_hold_that_the_shop_sells_and_its_quest_gives()
    {
        var stock = Db.Shops.Get("shop.meadow_goods").Stock.Select(s => s.ItemId).ToArray();
        foreach (var (jobId, (itemId, type, accessoryId)) in Gear)
        {
            var item = Db.Items.Get(itemId);
            item.Equip!.WeaponType.ShouldBe(type);
            item.Equip.JobIds.ShouldBe([jobId]);
            Db.Jobs.Get(jobId).WeaponTypes.ShouldContain(type);
            stock.ShouldContain(itemId);
            Db.Quests.Get(ChangeQuests[jobId]).Rewards.OfType<ItemReward>().Select(r => r.ItemId).ShouldBe([itemId]);
            Db.Quests.Get(ChangeQuests[jobId]).Rewards.OfType<UnlockJobReward>().Select(r => r.JobId).ShouldBe([jobId]);

            var accessory = Db.Items.Get(accessoryId);
            accessory.Equip!.Slots.ShouldBe([EquipSlots.Accessory1, EquipSlots.Accessory2]);
            accessory.Equip.JobIds.ShouldBe([jobId]);
            stock.ShouldContain(accessoryId);
        }
        // A bow shoots from a distance and takes both hands; it asks for no ammunition (no content item is of the kind "ammo").
        Db.Items.Get("item.laser_crossbow").Equip!.AttackRange.ShouldBe(5);
        Db.Items.Get("item.purchase_order_cannon").Equip!.AttackRange.ShouldBe(4);
        Db.Balance.Inventory.TwoHandedWeaponTypes.ShouldContain(WeaponTypes.Bow);
        Db.Items.All.ShouldAllBe(i => i.Kind != ItemKind.Ammo);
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
    public void The_brief_skills_are_learned_in_tree_order_up_to_their_max_level_and_a_gated_one_not_before_its_prerequisite(string jobId)
    {
        var rig = Rig();
        var player = Player(rig, 2, 2, jobId);
        rig.Ticks();
        var state = State(rig, player);
        var tree = Db.Jobs.Get(jobId).Skills;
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
    [MemberData(nameof(Jobs))]
    public void A_trainee_earns_the_job_through_its_regularization_quest_given_by_the_team_lead(string jobId)
    {
        var quest = ChangeQuests[jobId];
        var rig = new QuestRig();
        var player = rig.Join();
        var state = rig.Progress(player);

        // Below base level 5 the team lead does not even mention the four packets.
        rig.Talk(player, "npc.trainer");
        rig.Choose(player, "other teams");
        rig.Of<Game.Server.World.Dialogue.DialogueShown>().Last(e => e.Player == player).Choices.Select(c => c.Text).ShouldBe(["Not today."]);
        rig.Close(player);
        rig.Owe(player, 1400, 0);
        rig.TickUntil(() => state.BaseLevel >= 5, 10, "base level 5");

        rig.Talk(player, "npc.trainer");
        rig.Choose(player, "other teams");
        rig.Choose(player, "Any other teams");
        rig.Choose(player, jobId switch { Sales => "Sales.", Qa => "QA.", Payables => "Payables.", _ => "Procurement." });
        rig.Close(player);
        rig.TickUntil(() => state.ActiveQuests.ContainsKey(quest), 10, "the quest");

        rig.Owe(player, 100_000, 100_000);
        rig.TickUntil(() => state.ActiveQuests[quest].Step == 1, 10, "the level step");

        switch (jobId)
        {
            case Sales or Qa:
                rig.Boost(player);
                rig.Send(new MoveTo(player, QuestRig.Field));   // outside the safe zone: attacks work there
                rig.TickUntil(() => rig.Get(player).Cell.Equals(QuestRig.Field), 400, "the walk out");
                for (var i = 0; i < (jobId == Sales ? 5 : 3); i++) rig.Kill(player, jobId == Sales ? "monster.gel_slime" : "monster.rock_beetle");
                rig.Send(new MoveTo(player, QuestRig.Start));
                rig.TickUntil(() => rig.Get(player).Cell.Equals(QuestRig.Start), 400, "the walk back");
                break;
            case Payables:
                rig.Talk(player, "npc.merchant");
                rig.Close(player);
                rig.TickUntil(() => state.ActiveQuests[quest].Step == 2, 10, "the visit to the store");
                break;
            default:
                rig.PickUp(player, "item.focus_tonic", 3);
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
        rig.Count(player, Gear[jobId].Item).ShouldBe(1);
        rig.Count(player, "item.focus_tonic").ShouldBe(0);

        rig.Send(new ChangeJob(player, jobId));
        rig.TickUntil(() => state.JobId == jobId, 10, "the job change");
    }

    // ---- Sales and Marketing ----

    [Fact]
    public void Cold_Call_puts_the_caster_behind_its_target_and_its_strike_is_always_a_crit()
    {
        var rig = Rig();
        var sales = Player(rig, 4, 4, Sales, ("skill.cold_call", 5));
        var unarmed = Player(rig, 4, 8, Sales, ("skill.cold_call", 5));
        var monster = rig.AddMonster(Dummy, new GridCell(7, 4));
        rig.Ticks();
        Arm(rig, sales, Sales);

        Use(rig, sales, "skill.cold_call", monster);

        // The caster came from the west: behind the target is its east side. The target does not move.
        rig.Get(sales).Cell.ShouldBe(new GridCell(8, 4));
        rig.Of<Teleported>().Single().ShouldBe(new Teleported(sales, TestCombat.MapId, new GridCell(8, 4)));
        rig.Get(monster).Cell.ShouldBe(new GridCell(7, 4));

        // No crit roll: the caster's CRIT is 0 and the hit is a crit all the same, at the balance's 1.5.
        rig.Of<SkillCooldownStarted>().Single().ShouldBe(new SkillCooldownStarted(sales, "skill.cold_call", 8000));
        rig.Get(sales).Vitals!.Sp.ShouldBe(MaxSp - 22);
        Hits(rig, sales, monster).Single().Result.ShouldBeOneOf(HitResults.Crit, HitResults.Miss);   // never an ordinary hit
        var hit = Landed(rig, sales, "skill.cold_call", monster, 5);
        hit.Result.ShouldBe(HitResults.Crit);
        hit.Amount.ShouldBe(Floor(PlainHit * (1.1 + 5 * 0.15) * 1.5));
        Hits(rig, sales, monster).ShouldAllBe(h => h.Result != HitResults.Hit);

        // It is a dagger skill.
        rig.Send(new UseSkill(unarmed, "skill.cold_call", 0, monster, null));
        rig.Ticks(3);
        rig.Of<SkillRefused>().Single().Caster.ShouldBe(unarmed);
        Hits(rig, unarmed, monster).ShouldBeEmpty();
        rig.Get(unarmed).Cell.ShouldBe(new GridCell(4, 8));
    }

    [Fact]
    public void Overpromise_is_ten_seconds_of_attack_and_attack_speed_and_then_three_seconds_of_slowdown()
    {
        var rig = Rig();
        var sales = Player(rig, 4, 4, Sales, ("skill.overpromise", 5));
        var other = Player(rig, 5, 4);
        rig.Ticks();
        string[] stats = [DerivedStats.Atk, DerivedStats.Aspd, DerivedStats.MoveSpeed];
        var before = stats.Select(s => Stat(rig, sales, s)).ToArray();
        before.ShouldAllBe(v => v > 0);

        Use(rig, sales, "skill.overpromise");

        var boost = Status(rig, sales, "status.overpromise")!;
        var bill = Status(rig, sales, "status.underdeliver")!;
        (boost.EndsAtMs - boost.StartedAtMs).ShouldBe(10000);
        (bill.EndsAtMs - bill.StartedAtMs).ShouldBe(13000);
        Stat(rig, sales, DerivedStats.Atk).ShouldBe(before[0] * 1.25, 1e-9);         // 10 + level * 3 percent
        Stat(rig, sales, DerivedStats.Aspd).ShouldBe(before[1] * 1.25, 1e-9);
        Stat(rig, sales, DerivedStats.MoveSpeed).ShouldBe(before[2], 1e-9);          // the boost makes up for the bill while both last
        Has(rig, other, "status.overpromise").ShouldBeFalse("the caster only");
        Has(rig, other, "status.underdeliver").ShouldBeFalse();

        rig.TickUntil(() => !Has(rig, sales, "status.overpromise"), 110, "the promise runs out");
        (rig.Now - boost.StartedAtMs).ShouldBeInRange(10000, 10200);
        Has(rig, sales, "status.underdeliver").ShouldBeTrue("the bill comes after the promise");
        Stat(rig, sales, DerivedStats.Atk).ShouldBe(before[0], 1e-9);
        Stat(rig, sales, DerivedStats.Aspd).ShouldBe(before[1] * 0.75, 1e-9);
        Stat(rig, sales, DerivedStats.MoveSpeed).ShouldBe(before[2] * 0.75, 1e-9);

        rig.TickUntil(() => !Has(rig, sales, "status.underdeliver"), 40, "the slowdown ends");
        (rig.Now - bill.StartedAtMs).ShouldBeInRange(13000, 13200);
        stats.Select(s => Stat(rig, sales, s)).ShouldBe(before);
        rig.Of<SkillCooldownStarted>().Single().ShouldBe(new SkillCooldownStarted(sales, "skill.overpromise", 40000));
    }

    [Fact]
    public void Viral_Campaign_lowers_the_hit_of_the_enemies_around_the_caster_and_raises_its_own_flee()
    {
        var rig = Rig();
        var sales = Player(rig, 4, 4, Sales, ("skill.viral_campaign", 5));
        var ally = Player(rig, 4, 6);
        var near = rig.AddMonster(Dummy, new GridCell(6, 5));
        var edge = rig.AddMonster(Dummy, new GridCell(7, 7));
        var far = rig.AddMonster(Dummy, new GridCell(8, 4));
        rig.Ticks();
        var hit = Stat(rig, near, DerivedStats.Hit);
        var flee = Stat(rig, sales, DerivedStats.Flee);

        Use(rig, sales, "skill.viral_campaign");

        foreach (var monster in new[] { near, edge })
        {
            var blind = Status(rig, monster, "status.ad_fatigue")!;
            (blind.EndsAtMs - blind.StartedAtMs).ShouldBe(6000);
            Stat(rig, monster, DerivedStats.Hit).ShouldBe(hit - 20);   // 5 + level * 3
        }
        Has(rig, far, "status.ad_fatigue").ShouldBeFalse("beyond 3 cells");
        Stat(rig, far, DerivedStats.Hit).ShouldBe(hit);
        Has(rig, ally, "status.ad_fatigue").ShouldBeFalse("a hostile area spares the caster's side");
        Db.Statuses.Get("status.ad_fatigue").Tags.ShouldContain("blind");

        var trending = Status(rig, sales, "status.trending")!;
        (trending.EndsAtMs - trending.StartedAtMs).ShouldBe(6000);
        Stat(rig, sales, DerivedStats.Flee).ShouldBe(flee + 20);       // 5 + level * 3
        Has(rig, ally, "status.trending").ShouldBeFalse("the caster only");
        rig.Of<DamageDealt>().ShouldBeEmpty("the campaign itself hurts nobody");

        rig.Ticks(65);
        Stat(rig, near, DerivedStats.Hit).ShouldBe(hit);
        Stat(rig, sales, DerivedStats.Flee).ShouldBe(flee);
    }

    [Fact]
    public void Commission_Driven_a_crit_shortens_the_running_cooldowns_and_a_kill_restores_sp()
    {
        var rig = Rig();
        var sales = Player(rig, 4, 4, Sales, ("skill.commission_driven", 5), ("skill.cold_call", 5));
        var plain = Player(rig, 4, 8, Sales, ("skill.cold_call", 5));
        var monster = rig.AddMonster(Dummy, new GridCell(7, 4));
        var other = rig.AddMonster(Dummy, new GridCell(7, 8));
        var frail = rig.AddMonster(Frail, new GridCell(12, 4));
        rig.Ticks();
        Arm(rig, sales, Sales);
        Arm(rig, plain, Sales);

        Use(rig, sales, "skill.cold_call", monster);   // a crit when it lands, and it starts its own 8 s cooldown
        Use(rig, plain, "skill.cold_call", other);
        Landed(rig, sales, "skill.cold_call", monster, 5).Result.ShouldBe(HitResults.Crit);
        Landed(rig, plain, "skill.cold_call", other, 5).Result.ShouldBe(HitResults.Crit);
        rig.Ticks(3);

        var cooldowns = rig.TimedOf<SkillCooldownStarted>().Where(c => c.Event.Player == sales).ToList();
        cooldowns.Count.ShouldBe(2, "the cast's own, then what the crit left of it");
        cooldowns[0].Event.Ms.ShouldBe(8000);
        cooldowns[1].Event.Ms.ShouldBe(8000 - (int)(cooldowns[1].Tick - cooldowns[0].Tick) * TickRate.IntervalMs - 1500);   // 300 ms a level
        rig.Of<SkillCooldownStarted>().Count(c => c.Player == plain).ShouldBe(1, "only who learned it");
        rig.Combat.CooldownLeftMs(plain, "skill.cold_call").ShouldBeGreaterThan(rig.Combat.CooldownLeftMs(sales, "skill.cold_call") + 1000);

        rig.Get(sales).Vitals!.Sp = 50;
        rig.Get(plain).Vitals!.Sp = 50;
        Request(rig, sales, Poke, frail, ticks: 5);
        rig.Get(frail).Dead.ShouldBeTrue();
        rig.Of<SpRestored>().Single().ShouldBe(new SpRestored(sales, sales, 14, 64));   // 4 + level * 2
        rig.Get(plain).Vitals!.Sp.ShouldBe(50);
    }

    // ---- Quality Assurance ----

    [Fact]
    public void Zero_Tolerance_Shot_is_a_long_aimed_shot_that_ignores_most_of_the_defence_and_hits_harder_from_afar()
    {
        var rig = Rig();
        var far = Player(rig, 2, 4, Qa, ("skill.zero_tolerance_shot", 5));
        var close = Player(rig, 8, 8, Qa, ("skill.zero_tolerance_shot", 5));
        var monster = rig.AddMonster(Dummy, new GridCell(10, 4));
        var second = rig.AddMonster(Dummy, new GridCell(10, 8));
        rig.Ticks();
        Arm(rig, far, Qa);
        Arm(rig, close, Qa);

        rig.Send(new UseSkill(far, "skill.zero_tolerance_shot", 0, monster, null));
        rig.Ticks(2);
        rig.Of<SkillCastStarted>().Single().CastMs.ShouldBe(Floor(1200 * Stat(rig, far, DerivedStats.CastTimeMod)));
        Hits(rig, far, monster).ShouldBeEmpty("it lands when the aim is taken");
        rig.TickUntil(() => Hits(rig, far, monster).Count > 0, 20, "the shot");
        rig.Get(far).Cell.ShouldBe(new GridCell(2, 4), "8 cells is within its range of 9: no step was taken");
        Use(rig, close, "skill.zero_tolerance_shot", second);

        // Level 5 ignores 80% of the DEF of 50 (76 where an ordinary hit is 40) at 2.55 times, and 4% more for each cell between the two.
        var multiplier = 1.3 + 5 * 0.25;
        rig.Of<SkillCooldownStarted>().First().ShouldBe(new SkillCooldownStarted(far, "skill.zero_tolerance_shot", 8000));
        rig.Get(far).Vitals!.Sp.ShouldBe(MaxSp - 31);
        var shot = Landed(rig, far, "skill.zero_tolerance_shot", monster, 5);
        shot.Result.ShouldBe(HitResults.Hit);
        shot.Amount.ShouldBe(Floor(PiercingHit * multiplier * 1.32));               // 8 cells
        Landed(rig, close, "skill.zero_tolerance_shot", second, 5).Amount.ShouldBe(Floor(PiercingHit * multiplier * 1.08));   // 2 cells
        shot.Amount.ShouldBeGreaterThan(Floor(PlainHit * multiplier * 1.32) * 3 / 2, "far more than the same shot against the whole DEF");
    }

    [Fact]
    public void Defect_Spotter_flags_an_enemy_and_whoever_fights_near_it_crits_more_often_while_the_flag_lasts()
    {
        var rig = Rig();
        var qa = Player(rig, 4, 4, Qa, ("skill.defect_spotter", 5));
        var ally = Player(rig, 10, 6);
        var away = Player(rig, 30, 4);
        var monster = rig.AddMonster(Dummy, new GridCell(12, 4));
        var other = rig.AddMonster(Dummy, new GridCell(12, 8));
        rig.Ticks();
        var crit = Stat(rig, ally, DerivedStats.Crit);
        var monsterCrit = Stat(rig, monster, DerivedStats.Crit);

        Use(rig, qa, "skill.defect_spotter", monster);

        // The flag is on the enemy; what it does is hold the crit bonus on the players within 8 cells of it.
        var flag = Status(rig, monster, "status.defect_flagged")!;
        (flag.EndsAtMs - flag.StartedAtMs).ShouldBe(12000);
        flag.Level.ShouldBe(5);
        Has(rig, other, "status.defect_flagged").ShouldBeFalse("one enemy");
        rig.TickUntil(() => Has(rig, ally, "status.defect_spotted"), 20, "the aura covers the ally");
        foreach (var id in new[] { qa, ally })
        {
            Status(rig, id, "status.defect_spotted")!.Level.ShouldBe(5);
            Stat(rig, id, DerivedStats.Crit).ShouldBe(crit + 20);   // level * 4: the brief's +20% crit rate
        }
        Has(rig, away, "status.defect_spotted").ShouldBeFalse("18 cells from the flagged enemy");
        Stat(rig, away, DerivedStats.Crit).ShouldBe(crit);
        Has(rig, monster, "status.defect_spotted").ShouldBeFalse("the bonus is for those who fight it");
        Stat(rig, monster, DerivedStats.Crit).ShouldBe(monsterCrit);
        rig.Of<DamageDealt>().ShouldBeEmpty("the flag itself hurts nobody");

        // It goes with the flag.
        rig.TickUntil(() => !Has(rig, monster, "status.defect_flagged"), 130, "the flag ran out");
        (rig.Now - flag.StartedAtMs).ShouldBeInRange(12000, 12200);
        rig.TickUntil(() => !Has(rig, ally, "status.defect_spotted") && !Has(rig, qa, "status.defect_spotted"), 10, "the bonus goes with it");
        rig.Of<StatusRemoved>().Where(r => r.StatusId == "status.defect_spotted").ShouldAllBe(r => r.Reason == StatusEndReasons.AuraEnded);
        Stat(rig, ally, DerivedStats.Crit).ShouldBe(crit);
    }

    [Fact]
    public void Auto_Fail_Compliance_deals_triple_damage_to_a_target_below_twenty_percent_hp()
    {
        var rig = Rig();
        var qa = Player(rig, 4, 4, Qa, ("skill.auto_fail_compliance", 5));
        var healthy = rig.AddMonster(Dummy, new GridCell(6, 4));
        var atTwenty = rig.AddMonster(Dummy, new GridCell(6, 2));
        var below = rig.AddMonster(Dummy, new GridCell(6, 6));
        rig.Ticks();
        Arm(rig, qa, Qa);
        rig.Get(atTwenty).Vitals!.Hp = 200_000;   // exactly 20% of 1 000 000: not below
        rig.Get(below).Vitals!.Hp = 199_999;

        Use(rig, qa, "skill.auto_fail_compliance", healthy);
        rig.Of<SkillCooldownStarted>().Single().ShouldBe(new SkillCooldownStarted(qa, "skill.auto_fail_compliance", 10000));
        rig.Get(qa).Vitals!.Sp.ShouldBe(MaxSp - 24);

        // 1.3 times at level 5, and 4% for each of the 2 cells between them.
        var ordinary = Floor(PlainHit * 1.3 * 1.08);
        Landed(rig, qa, "skill.auto_fail_compliance", healthy, 5).Amount.ShouldBe(ordinary);
        Landed(rig, qa, "skill.auto_fail_compliance", atTwenty, 5).Amount.ShouldBe(ordinary);
        Landed(rig, qa, "skill.auto_fail_compliance", below, 5).Amount.ShouldBe(Floor(PlainHit * 1.3 * 3 * 1.08));
        rig.Get(below).Vitals!.Hp.ShouldBeLessThan(199_999);
    }

    [Fact]
    public void Eagle_Eyed_Calibration_adds_range_to_the_skills_and_damage_to_the_crits()
    {
        foreach (var (level, range, critDamage) in new[] { (1, 1, 4), (3, 2, 12), (5, 3, 20) })
        {
            var learned = TestCombat.PlayerSheet();
            Game.Shared.Skills.SkillRules.ApplyPassive(learned, Db.Skills.Get("skill.eagle_eyed_calibration"), level, new Game.Shared.Formulas.FormulaContext());
            learned.Get(DerivedStats.SkillRange).ShouldBe(range);          // ceil(level / 2) cells
            learned.Get(DerivedStats.CritDamage).ShouldBe(critDamage);     // level * 4 percent points
        }

        var rig = Rig();
        var eagle = Player(rig, 2, 4, Qa, ("skill.eagle_eyed_calibration", 5), ("skill.zero_tolerance_shot", 1));
        var plain = Player(rig, 2, 8, Qa, ("skill.zero_tolerance_shot", 1));
        var monster = rig.AddMonster(Dummy, new GridCell(14, 4));
        var second = rig.AddMonster(Dummy, new GridCell(14, 8));
        rig.Ticks();
        Arm(rig, eagle, Qa);
        Arm(rig, plain, Qa);

        // 12 cells: the shot's range of 9 plus the passive's 3. The one without it has to walk first.
        rig.Send(new UseSkill(eagle, "skill.zero_tolerance_shot", 0, monster, null));
        rig.Send(new UseSkill(plain, "skill.zero_tolerance_shot", 0, second, null));
        rig.Ticks(3);
        rig.Of<SkillCastStarted>().Select(c => c.Caster).ShouldBe([eagle]);
        rig.Get(eagle).Cell.ShouldBe(new GridCell(2, 4));
        rig.TickUntil(() => rig.Of<SkillCastStarted>().Any(c => c.Caster == plain), 40, "the other one walked into range");
        rig.Get(plain).Cell.X.ShouldBeGreaterThanOrEqualTo(5);
        rig.TickUntil(() => Hits(rig, eagle, monster).Count > 0 && Hits(rig, plain, second).Count > 0, 40, "both shots");

        // A crit of 100 against the DEF of 50: 40 * 1.5 without the passive, 40 * (1.5 + 0.2) with it.
        var from = rig.Events.Count;
        Landed(rig, eagle, SureCrit, monster, 1, from).ShouldSatisfyAllConditions(h => h.Result.ShouldBe(HitResults.Crit), h => h.Amount.ShouldBe(Floor(PlainHit * 1.7)));
        Landed(rig, plain, SureCrit, second, 1, from).Amount.ShouldBe(Floor(PlainHit * 1.5));
    }

    // ---- Accounts Payable ----

    private static readonly MonsterDef ArmouredDummy = TestCombat.Monster("monster.p_armoured", maxHp: 1_000_000, atk: 1, def: DummyDef, flee: -1000, aspd: 0.001);

    private static StatSheet CostSheet()
    {
        var sheet = CostRig.Sheet();
        sheet.Modifiers.Add("test", DerivedStats.Atk, ModifierOp.Flat, 100 - sheet.Get(DerivedStats.Atk));
        sheet.Modifiers.Add("test", DerivedStats.Hit, ModifierOp.Flat, 1000);
        sheet.Modifiers.Add("test", DerivedStats.Crit, ModifierOp.Flat, -sheet.Get(DerivedStats.Crit));
        return sheet;
    }

    [Fact]
    public void Petty_Cash_Liquidation_takes_its_pesos_and_its_blow_ignores_most_of_the_defence()
    {
        var rig = new CostRig([ArmouredDummy]);
        var monster = rig.AddMonster(ArmouredDummy, new GridCell(13, 11));
        var payables = rig.Player(100, CostSheet(), ("skill.petty_cash_liquidation", 5));
        var broke = rig.Player(29, CostSheet(), ("skill.petty_cash_liquidation", 5));
        foreach (var id in new[] { payables, broke }) rig.Get(id).Weapon = new EquippedWeapon(Gear[Payables].Item, WeaponTypes.Mace, 0, 0, 1, null);

        rig.Send(new UseSkill(broke, "skill.petty_cash_liquidation", 0, monster, null));
        rig.Ticks(4);
        rig.Of<SkillRefused>().Single().ShouldBe(new SkillRefused(broke, "skill.petty_cash_liquidation", monster, SkillReasons.CannotAfford));
        rig.Of<DamageDealt>().ShouldBeEmpty();

        rig.Send(new UseSkill(payables, "skill.petty_cash_liquidation", 0, monster, null));
        rig.TickUntil(() => rig.Of<SkillUsed>().Any(u => u.Caster == payables), what: "the blow");
        rig.Ticks(3);

        rig.Of<SkillCostResolved>().Single().ShouldBe(new SkillCostResolved(payables, "skill.petty_cash_liquidation", 30, null));   // 10 + level * 4
        rig.State(payables).Currency.ShouldBe(70);
        rig.State(broke).Currency.ShouldBe(29);
        rig.Get(payables).Vitals!.Sp.ShouldBe(200 - 20);
        var blow = rig.Of<DamageDealt>().Single(d => d.Source == payables);
        blow.Result.ShouldBe(HitResults.Hit, "CostRig keeps the sample's 95% hit cap: on its fixed seed this blow lands");
        blow.Amount.ShouldBe(Floor(PiercingHit * (0.9 + 5 * 0.25)));   // 80% of the DEF of 50 ignored: 76 where an ordinary hit is 40
        blow.Amount.ShouldBeGreaterThan(Floor(PlainHit * (0.9 + 5 * 0.25)) * 3 / 2);
        rig.Combat.CooldownLeftMs(payables, "skill.petty_cash_liquidation").ShouldBeInRange(9000, 10000);
    }

    [Fact]
    public void Filing_Cabinet_Ram_hits_and_pushes_back_everyone_around_the_caster_harder_the_more_it_carries()
    {
        var rig = Rig();
        var payables = Player(rig, 10, 6, Payables, ("skill.filing_cabinet_ram", 5));
        var ally = Player(rig, 10, 7);
        var east = rig.AddMonster(Dummy, new GridCell(11, 6));
        var corner = rig.AddMonster(Dummy, new GridCell(12, 8));
        var outside = rig.AddMonster(Dummy, new GridCell(13, 6));
        rig.Ticks();
        Arm(rig, payables, Payables);

        Use(rig, payables, "skill.filing_cabinet_ram");

        // Empty-handed: 1.45 times at level 5, on the enemies within 2 cells; each is pushed 2 cells away from the caster.
        Hits(rig, payables, east).Single().Amount.ShouldBeOneOf(Floor(PlainHit * 1.45), 0);     // 0: one of the 5% that miss
        Hits(rig, payables, corner).Single().Amount.ShouldBeOneOf(Floor(PlainHit * 1.45), 0);
        Hits(rig, payables, outside).ShouldBeEmpty("3 cells away");
        rig.Of<DamageDealt>().ShouldAllBe(d => d.Target != ally);
        rig.Get(east).Cell.ShouldBe(new GridCell(13, 6));
        rig.Get(corner).Cell.ShouldBe(new GridCell(14, 10));
        rig.Of<KnockedBack>().Select(k => k.Target).ShouldBe([east, corner], ignoreOrder: true);
        rig.Get(payables).Cell.ShouldBe(new GridCell(10, 6));
        rig.Of<SkillCooldownStarted>().Single().ShouldBe(new SkillCooldownStarted(payables, "skill.filing_cabinet_ram", 10000));
    }

    [Theory]
    [InlineData(0, 100)]
    [InlineData(49, 100)]       // 1% for every full 50
    [InlineData(1000, 120)]
    [InlineData(2500, 150)]
    [InlineData(9000, 150)]     // never more than half as much again
    public void Filing_Cabinet_Ram_scales_with_the_weight_carried_up_to_half_as_much_again_and_can_stun(int weight, int percent)
    {
        const int Casts = 40;
        var rig = Rig();
        var payables = Player(rig, 10, 6, Payables, ("skill.filing_cabinet_ram", 5));
        var monster = rig.AddMonster(Fixed, new GridCell(11, 6));   // immovable, so it is still there for the next ram
        rig.Ticks();
        rig.Get(payables).CarriedWeight = weight;   // what the inventory tells the entity

        for (var i = 0; i < Casts; i++) Request(rig, payables, "skill.filing_cabinet_ram", null, level: 5, ticks: 2);
        rig.Ticks(2);

        var hits = Hits(rig, payables, monster);
        hits.Count.ShouldBe(Casts);
        var landed = hits.Where(h => h.Result != HitResults.Miss).ToList();
        landed.Count.ShouldBeGreaterThanOrEqualTo(Casts * 3 / 4);
        landed.ShouldAllBe(h => h.Result == HitResults.Hit && h.Amount == Floor(PlainHit * 1.45 * percent / 100));
        rig.Get(monster).Cell.ShouldBe(new GridCell(11, 6));

        // The stun: 30% a ram at level 5 (0.1 + level * 0.04), for 1.5 seconds.
        var stuns = rig.Of<StatusApplied>().Where(s => s.Target == monster && s.StatusId == "status.stun").ToList();
        stuns.Count.ShouldBeInRange(4, 24, "30% of 40 rams, on a fixed seed");
        stuns.ShouldAllBe(s => s.Caster == payables);
    }

    [Fact]
    public void Tax_Exemption_makes_shops_charge_less_and_pay_more()
    {
        var rig = new CostRig();
        var payables = rig.Player(100, null, ("skill.tax_exemption", 5));   // level 5: a fifth off purchases, a fifth more on sales
        var sheet = rig.Get(payables).Stats!;
        sheet.Get(DerivedStats.ShopBuyMod).ShouldBe(-20);
        sheet.Get(DerivedStats.ShopSellMod).ShouldBe(20);
        sheet.Get(DerivedStats.ShopBuyMod).ShouldBeGreaterThanOrEqualTo(rig.Balance.Shop.BuyModMin);
        sheet.Get(DerivedStats.ShopSellMod).ShouldBeLessThanOrEqualTo(rig.Balance.Shop.SellModMax);

        var opened = rig.Shop(payables);
        long Buy(string item) => opened.Stock.Single(r => r.Item == item).Price;
        long Sell(string item) => opened.Sell.Single(r => r.Item == item).Price;

        Buy("item.healing_draught").ShouldBe(32);        // 40
        Buy("item.antidote").ShouldBe(24);               // 30
        Buy("item.rubber_stamp_hammer").ShouldBe(600);   // 750
        Sell("item.gel_glob").ShouldBe(4);               // 4 -> 4.8, down
        Sell("item.antidote").ShouldBe(10);              // 9 -> 10.8, down
        Sell("item.beetle_shell").ShouldBe(26);          // 22 -> 26.4, down

        rig.Send(new ShopBuy(payables, "item.antidote", 3));
        rig.Ticks(2);
        rig.Of<ItemRefused>().ShouldBeEmpty();
        rig.State(payables).Currency.ShouldBe(100 - 3 * 24);
        var shells = rig.Give(payables, "item.beetle_shell", 2);
        rig.Send(new ShopSell(payables, shells, 2));
        rig.Ticks(2);
        rig.Of<ItemRefused>().ShouldBeEmpty();
        rig.State(payables).Currency.ShouldBe(28 + 2 * 26);
    }

    [Fact]
    public void Tax_Exemption_gives_the_party_near_the_caster_attack()
    {
        var roster = new PartyRoster();
        var rig = Rig(roster);
        var payables = Player(rig, 4, 4, Payables, ("skill.tax_exemption", 5));
        var member = Player(rig, 8, 4);
        var stranger = Player(rig, 4, 7);
        var distant = Player(rig, 30, 4);
        rig.Ticks();
        roster.Set(new PartyView(1, payables, [payables, member, distant]));

        rig.TickUntil(() => Has(rig, member, "status.tax_savings"), 20, "the aura covers the member");

        foreach (var id in new[] { payables, member })
        {
            Status(rig, id, "status.tax_savings")!.Level.ShouldBe(5);
            Stat(rig, id, DerivedStats.Atk).ShouldBe(100 + 10);   // level * 2
        }
        Has(rig, stranger, "status.tax_savings").ShouldBeFalse("not in the party");
        Has(rig, distant, "status.tax_savings").ShouldBeFalse("beyond 6 cells");
        Stat(rig, stranger, DerivedStats.Atk).ShouldBe(100);
    }

    // ---- Procurement ----

    [Fact]
    public void Bulk_Order_Barrage_hits_the_enemies_on_a_spot_and_slows_them_so_they_walk_fewer_cells()
    {
        var rig = Rig(ai: true);
        var procurement = Player(rig, 4, 6, Procurement, ("skill.bulk_order_barrage", 5));
        rig.Ticks();
        Arm(rig, procurement, Procurement);
        var buried = Brained(rig, new GridCell(11, 6));
        var spared = Brained(rig, new GridCell(11, 10));   // as far from the caster, 4 cells from the spot
        var speed = Stat(rig, buried, DerivedStats.MoveSpeed);
        speed.ShouldBe(4);

        rig.Send(new UseSkill(procurement, "skill.bulk_order_barrage", 0, null, new GridCell(11, 6)));
        rig.Ticks(2);
        rig.Of<SkillCastStarted>().Single().CastMs.ShouldBe(Floor(800 * Stat(rig, procurement, DerivedStats.CastTimeMod)));
        rig.Instance.Events.Publish(new SkillRequested(procurement, Bolt, 1, spared, null, rig.Now));   // what provokes the other one
        rig.TickUntil(() => Hits(rig, procurement, buried).Count > 0, 20, "the barrage");

        Hits(rig, procurement, buried).Single().Amount.ShouldBe(Floor(PlainHit * (0.9 + 5 * 0.25)), "on this rig's seed the barrage lands (5% miss)");
        rig.Of<DamageDealt>().Where(d => d.Target == spared).ShouldAllBe(d => d.Amount < 10, "the provoking bolt only: it stood outside the 2 cells");
        var slow = Status(rig, buried, "status.bulk_buried")!;
        (slow.EndsAtMs - slow.StartedAtMs).ShouldBe(4000);
        Db.Statuses.Get("status.bulk_buried").Tags.ShouldContain("slow");
        Stat(rig, buried, DerivedStats.MoveSpeed).ShouldBe(speed * 0.6, 1e-9);   // 20 + level * 4 percent slower, on the monster's listed speed (T-1030)
        Has(rig, spared, "status.bulk_buried").ShouldBeFalse();

        // Both come for the caster from 7 cells away. Counted from each one's own first step, the buried one covers fewer cells in a second.
        var from = new Dictionary<EntityId, GridCell> { [buried] = rig.Get(buried).Cell, [spared] = rig.Get(spared).Cell };
        var path = new Dictionary<EntityId, List<GridCell>> { [buried] = [], [spared] = [] };
        for (var tick = 0; tick < 40; tick++)
        {
            rig.Ticks();
            foreach (var id in path.Keys) path[id].Add(rig.Get(id).Cell);
        }
        int Walked(EntityId id)
        {
            var first = path[id].FindIndex(c => !c.Equals(from[id]));
            first.ShouldBeGreaterThanOrEqualTo(0, "it came for the caster");
            first.ShouldBeLessThan(20);
            var after = path[id][first + 10];
            return Math.Max(Math.Abs(after.X - from[id].X), Math.Abs(after.Y - from[id].Y));
        }
        Walked(spared).ShouldBeGreaterThanOrEqualTo(4);
        Walked(buried).ShouldBeLessThan(Walked(spared));
        Walked(buried).ShouldBeInRange(1, 3);
    }

    [Fact]
    public void Emergency_Restock_drops_a_crate_that_restores_hp_and_sp_and_strengthens_the_first_three_allies_to_reach_it()
    {
        var rig = Rig();
        var procurement = Player(rig, 4, 4, Procurement, ("skill.emergency_restock", 5));
        var first = Player(rig, 8, 4);
        var second = Player(rig, 9, 5);
        var third = Player(rig, 12, 4);
        var late = Player(rig, 12, 6);
        var monster = rig.AddMonster(Dummy, new GridCell(8, 5));
        rig.Ticks();
        foreach (var id in new[] { procurement, first, second, third, late })
        {
            rig.Get(id).Vitals!.Hp = 500;
            rig.Get(id).Vitals!.Sp = 50;
        }

        Use(rig, procurement, "skill.emergency_restock", cell: new GridCell(8, 4));
        rig.Ticks(3);

        // The two who stand within a cell of the crate are served when it lands: 30 + level * 15 HP, 10 + level * 5 SP, and 14% ATK and MATK for 15 seconds.
        var placed = rig.Of<ZonePlaced>().Single();
        (placed.Caster, placed.Center, placed.Radius, placed.Side).ShouldBe((procurement, new GridCell(8, 4), 1, GroundZoneSides.Allies));
        foreach (var id in new[] { first, second })
        {
            rig.Hp(id).ShouldBe(500 + 105);
            rig.Get(id).Vitals!.Sp.ShouldBe(50 + 35);
            var restocked = Status(rig, id, "status.restocked")!;
            (restocked.EndsAtMs - restocked.StartedAtMs).ShouldBe(15000);
            Stat(rig, id, DerivedStats.Atk).ShouldBe(100 * 1.14, 1e-9);
        }
        rig.Hp(procurement).ShouldBe(500, "the caster stands 4 cells from its crate");
        rig.Hp(monster).ShouldBe(1_000_000);
        Has(rig, monster, "status.restocked").ShouldBeFalse("the crate is for the caster's side");
        rig.Of<ZoneEnded>().ShouldBeEmpty("one helping is left");

        // The third to walk up takes the last helping; the crate is spent and the fourth finds nothing.
        rig.Send(new MoveTo(third, new GridCell(9, 4)));
        rig.TickUntil(() => rig.Hp(third) > 500, 40, "the third helping");
        rig.Ticks(2);
        rig.Hp(third).ShouldBe(605);
        rig.Of<ZoneEnded>().Single().Reason.ShouldBe(GroundZoneEndReasons.Spent);
        rig.Send(new MoveTo(late, new GridCell(9, 5)));
        rig.TickUntil(() => rig.Get(late).Cell.Equals(new GridCell(9, 5)), 40, "the fourth arrives");
        rig.Ticks(5);
        rig.Hp(late).ShouldBe(500);
        Has(rig, late, "status.restocked").ShouldBeFalse();
        rig.Of<HpRestored>().Select(h => h.Target).ShouldBe([first, second, third], ignoreOrder: true);
        rig.Of<HpRestored>().ShouldAllBe(h => h.Source == procurement && h.Amount == 105);
        rig.Of<SkillCooldownStarted>().Single().ShouldBe(new SkillCooldownStarted(procurement, "skill.emergency_restock", 45000));
    }

    /// <summary>Forty casts on one seed: which of the four debuffs each cast applied.</summary>
    private static List<string> Samples(ulong seed)
    {
        const int Casts = 40;
        var rig = Rig(seed: seed);
        var procurement = Player(rig, 4, 5, Procurement, ("skill.canvass_and_bid", 5));
        var monster = rig.AddMonster(Dummy, new GridCell(9, 5));
        rig.Ticks();
        for (var i = 0; i < Casts; i++) Request(rig, procurement, "skill.canvass_and_bid", monster, level: 5);

        Hits(rig, procurement, monster).Count.ShouldBe(Casts);
        Hits(rig, procurement, monster).Where(h => h.Result != HitResults.Miss)
            .ShouldAllBe(h => h.Amount >= Floor(PlainHit * 1.3) && h.Amount <= Floor(100 * 1.3), "0.7 + level * 0.12 times; a dented DEF lets more through");
        var applied = rig.Of<StatusApplied>().Where(s => s.Target == monster).Select(s => s.StatusId).ToList();
        applied.Count.ShouldBe(Casts);   // exactly one of the four per cast
        applied.ShouldAllBe(id => Flasks.Contains(id));
        return applied;
    }

    [Fact]
    public void Canvass_and_Bid_applies_exactly_one_of_its_four_debuffs_per_cast_the_same_ones_on_the_same_seed()
    {
        var picks = Samples(7);

        picks.Distinct().ShouldBe(Flasks, ignoreOrder: true);
        Samples(7).ShouldBe(picks);
        Samples(8).ShouldNotBe(picks);

        // What the four are: two that hurt every second, two that weaken; each has the tag a cleanse looks for.
        Flasks.Select(id => string.Join(",", Db.Statuses.Get(id).Tags)).ShouldBe(["burn", "bleed", "slow", "shred"]);
        Flasks.Select(id => Db.Statuses.Get(id)).ShouldAllBe(s => s.Debuff);
    }

    [Theory]
    [InlineData("status.scalded")]
    [InlineData("status.paper_cut")]
    [InlineData("status.sticky_floor")]
    [InlineData("status.dented")]
    public void Each_sample_of_Canvass_and_Bid_does_what_its_name_says(string status)
    {
        var rig = Rig();
        var procurement = Player(rig, 4, 5, Procurement);
        var monster = rig.AddMonster(Dummy, new GridCell(9, 5));
        rig.Ticks();
        var (speed, def) = (Stat(rig, monster, DerivedStats.MoveSpeed), Stat(rig, monster, DerivedStats.Def));

        rig.Combat.Runner!.Run(CompiledEffect.CompileList([TestEffects.Apply(status, "6000")]), Actor(rig, procurement), monster.Value, null, 5);
        rig.Ticks(35);

        var ticks = rig.Of<DamageDealt>().Where(d => d.Target == monster).ToList();
        switch (status)
        {
            case "status.scalded":      // 0.1 + level * 0.03 of an ordinary hit a second, as fire
                ticks.Count.ShouldBe(3);
                ticks.ShouldAllBe(d => d.Result == HitResults.Status && d.Source == procurement && d.Amount == Floor(PlainHit * 0.25));
                break;
            case "status.paper_cut":    // 0.08 + level * 0.02 a second, through the whole DEF
                ticks.Count.ShouldBe(3);
                ticks.ShouldAllBe(d => d.Result == HitResults.Status && d.Source == procurement && d.Amount == Floor(100 * 0.18));
                break;
            case "status.sticky_floor": // 15 + level * 5 percent slower
                ticks.ShouldBeEmpty();
                Stat(rig, monster, DerivedStats.MoveSpeed).ShouldBe(speed * 0.6, 1e-9);
                break;
            default:                    // 10 + level * 4 percent less DEF
                ticks.ShouldBeEmpty();
                Stat(rig, monster, DerivedStats.Def).ShouldBe(def * 0.7, 1e-9);
                break;
        }
        rig.Ticks(30);
        Has(rig, monster, status).ShouldBeFalse();
        (Stat(rig, monster, DerivedStats.MoveSpeed), Stat(rig, monster, DerivedStats.Def)).ShouldBe((speed, def));
    }

    private static EffectActor Actor(CombatRig rig, EntityId id)
    {
        var e = rig.Get(id);
        return new EffectActor(id.Value, e.Stats!, e.Cell, e.Facing, e.Dead, e.OnPlayerSide);
    }

    [Fact]
    public void Wholesale_Master_makes_snacks_restore_half_as_much_again_and_ready_in_half_the_time()
    {
        const string Pandesal = "item.healing_draught";
        const string Coffee = "item.focus_tonic";
        var rig = new CostRig();
        var procurement = rig.Player(0, null, ("skill.wholesale_master", 5));
        var plain = rig.Player(0);
        foreach (var id in new[] { procurement, plain })
        {
            rig.Get(id).Vitals!.Hp = 100;
            rig.Get(id).Vitals!.Sp = 50;
        }
        var sheet = rig.Get(procurement).Stats!;
        sheet.Get(DerivedStats.ItemPower).ShouldBe(50);
        sheet.Get(DerivedStats.ItemCooldownMod).ShouldBe(-50);
        sheet.Get(DerivedStats.ItemCooldownMod).ShouldBeGreaterThanOrEqualTo(rig.Balance.Inventory.ItemCooldownModMin);
        var (pandesal, coffee, other) = (rig.Give(procurement, Pandesal, 5), rig.Give(procurement, Coffee, 5), rig.Give(plain, Pandesal, 5));
        rig.Clock.NowMilliseconds = 10_000;

        foreach (var (player, entry) in new[] { (procurement, pandesal), (procurement, coffee), (plain, other) })
        {
            rig.Send(new UseItem(player, entry));
            rig.Ticks(3);
        }

        rig.Of<HpRestored>().ShouldBe([new HpRestored(procurement, procurement, 120, 220), new HpRestored(plain, plain, 80, 180)]);   // 80 x 1.5, and 80
        rig.Of<SpRestored>().ShouldBe([new SpRestored(procurement, procurement, 60, 110)]);                                           // 40 x 1.5
        rig.State(procurement).CooldownUntilMs[Pandesal].ShouldBe(10_500);   // 1000 ms x 0.5
        rig.State(procurement).CooldownUntilMs[Coffee].ShouldBe(10_500);
        rig.State(plain).CooldownUntilMs[Pandesal].ShouldBe(11_000);

        rig.Clock.NowMilliseconds = 10_500;
        rig.Send(new UseItem(procurement, pandesal));
        rig.Send(new UseItem(plain, other));
        rig.Ticks(3);
        rig.Of<HpRestored>().Count(h => h.Target == procurement).ShouldBe(2);
        rig.Of<ItemRefused>().Single().ShouldBe(new ItemRefused(plain, MessageTypes.UseItem, ItemReasons.Cooldown, EntryId: other));
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Game.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Game.sln not found above " + AppContext.BaseDirectory);
    }
}
