using Game.Server.Events;
using Game.Server.Net;
using Game.Server.World;
using Game.Server.World.Combat;
using Game.Server.World.Dialogue;
using Game.Server.World.Inventory;
using Game.Server.World.Monsters;
using Game.Shared.Autopilot;
using Game.Shared.Definitions;
using Game.Shared.Items;
using Game.Shared.Progression;
using Game.Shared.Protocol;
using Game.Shared.Stats;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.World;
using static Game.Tests.Server.TriggerFixture;

namespace Game.Tests.Server;

/// <summary>
/// Two maps running what the server runs for T-1022: movement, the dialogue system, combat and the inventory (in the server's order), on the YAML of
/// <see cref="TriggerFixture"/>, with the real smith (<c>npc.smith</c>, whose dialogue opens the <c>refine</c> service) on the first map and nothing on
/// the second. Refining needs an open service, as in the game. The refine table is the rig's own, so an outcome does not hang on a roll: every step
/// is 90% and keeps the level on a failure, and <c>skill_bonus_cap</c> is 10, so the fixture's skill at its top level never fails.
/// </summary>
public sealed class AppraisalRig
{
    public const string Vest = "item.padded_vest";
    public const string Shard = "item.temper_shard";
    public const string OtherMap = "map.t_other";
    public const int Steps = 40;
    public static readonly GridCell SmithCell = new(12, 9);
    public static readonly GridCell Beside = new(12, 11);
    public static readonly GridCell Far = new(25, 3);
    public static readonly Guid Mika = new("11111111-1111-1111-1111-111111111111");
    public static readonly Guid Tala = new("22222222-2222-2222-2222-222222222222");

    public readonly GameWorld World;
    public readonly ManualClock Clock = new();
    public readonly InMemoryInventoryStore Store = new();
    public readonly InMemoryProgressionStore Progressions = new();
    public readonly InMemorySavePointStore SavePoints = new();
    public readonly List<IGameEvent> Events = new();
    public readonly BalanceDef Balance;
    public readonly CombatContent Content;
    public readonly InventoryContent Items;

    public static RefineDef Table(int cap = 10) => new()
    {
        MaxLevel = Steps,
        SkillBonusCap = cap,
        Levels = Enumerable.Range(1, Steps)
            .Select(l => new RefineLevelDef { Level = l, SuccessPercent = 90, MaterialItemId = Shard, MaterialQuantity = 1, Failure = RefineFailures.Keep }).ToList(),
    };

    public AppraisalRig(RefineDef? refine = null)
    {
        var db = Db;
        var balance = TestCombat.Balance();
        Balance = balance with
        {
            NewCharacter = balance.NewCharacter with { StartItems = [] },
            Dialogue = balance.Dialogue with { RefineNeedsService = true },
        };
        var catalog = new MonsterCatalog([], TestMonsters.Catalog().CreateStats, Effects);
        Content = TestCombat.Content(catalog, Balance, content: db);
        var items = db.Items.All.ToDictionary(i => i.Id, StringComparer.Ordinal);
        Items = new InventoryContent(items, Balance, db.Jobs.All.ToDictionary(j => j.Id, j => j.WeaponTypes, StringComparer.Ordinal), refine: refine ?? Table());
        var dialogue = DialogueContent.From(db);
        var first = DialogueRig.Grid(TestCombat.MapId, 30, 14, [new GridNpc { NpcId = "npc.smith", Cell = SmithCell, Facing = Directions.S }], null);
        var second = DialogueRig.Grid(OtherMap, 10, 10, [], null);
        var pipeline = new SystemPipeline()
            .Add(() => new MovementSystem(TestGrids.Roomy))
            .Add(() => new MonsterSpawnerSystem(catalog, Balance.Death.CorpseMs))
            .Add(() => new DialogueSystem(dialogue, SavePoints, Progressions, Store))
            .Add(() => new CombatSystem(Content, Progressions, null, null))
            .Add(() => new InventorySystem(Items, Store, Clock, Progressions));
        World = new GameWorld([first, second], pipeline, 1, Clock, new ListLog());
        foreach (var instance in World.Instances) instance.Events.SubscribeAll(Events.Add);
    }

    public MapInstance Instance => World.GetInstance(TestCombat.MapId);

    public DialogueSystem Dialogue => Instance.Systems.OfType<DialogueSystem>().Single();

    /// <summary>A player with the fixture's appraisal at <paramref name="level"/> (0: not learned), learned before it enters as a loaded character has.</summary>
    public EntityId AddPlayer(int level, Guid? crafter, GridCell? cell = null)
    {
        var id = World.Spawn(EntityKind.Player, TestCombat.MapId, cell ?? Far, Directions.S, e =>
        {
            e.Stats = TestCombat.PlayerSheet(maxHp: 1000, hpRegen: 0, spRegen: 0, maxSp: 200);
            e.DefinitionId = "job.wanderer";
            e.CrafterId = crafter;
        });
        var state = Progressions.GetOrCreate(id, () => new ProgressionRules(Balance, Content.Progression).NewCharacter(Balance.NewCharacter.StartJobId));
        if (level > 0) state.Skills[Appraise] = level;
        Ticks(2);
        return id;
    }

    public Entity Get(EntityId id) => World.TryGetInstanceOf(id, out var instance) && instance.TryGetEntity(id, out var e) ? e : throw new InvalidOperationException($"{id} is gone");

    public EntityId Smith => Instance.Entities.First(e => e.Kind == EntityKind.Npc && e.DefinitionId == "npc.smith").Id;

    public InventoryState State(EntityId player) => Store.TryGet(player, out var s) ? s : throw new InvalidOperationException("no inventory");

    public long Give(EntityId player, string itemId, int quantity = 1)
    {
        var delta = new InventoryDelta();
        Items.Rules.TryAdd(State(player), itemId, quantity, int.MaxValue, Store.NextEntryId, delta).ShouldBeNull();
        return delta.Upserted.Last().Id;
    }

    public void Send(IIntent intent) => World.TryEnqueue(intent).ShouldBe(EnqueueResult.Accepted);

    public void Ticks(int n = 1)
    {
        for (var i = 0; i < n; i++)
            foreach (var instance in World.Instances) instance.Tick();
    }

    public List<T> Of<T>() where T : IGameEvent => Events.OfType<T>().ToList();

    /// <summary>Casts the appraisal and ticks until the dialogue system has answered the effect.</summary>
    public void Cast(EntityId player, int level = 1)
    {
        Send(new UseSkill(player, Appraise, level, null, null));
        Ticks(3);
    }

    /// <summary>Talks to the smith, picks "Refine my equipment." and ticks until the service is open.</summary>
    public void AskTheSmith(EntityId player)
    {
        Send(new TalkTo(player, Smith));
        Ticks(2);
        Send(new DialogueChoose(player, 0));
        Ticks(2);
    }

    /// <summary>Sends <paramref name="tries"/> refines of <paramref name="entry"/>, one a tick, with a shard for each.</summary>
    public void Refine(EntityId player, long entry, int tries)
    {
        Give(player, Shard, tries);
        for (var i = 0; i < tries; i++)
        {
            Send(new RefineItem(player, entry));
            Ticks();
        }
    }
}

/// <summary>
/// T-1022 in the running systems: the <c>open_service</c> effect opens the refine service for its caster only and with no NPC, the refine it allows
/// goes through the smith's own server path with the caster's <c>refine_bonus</c> added and the caster's id stamped on a success, the smith's refine
/// is what it was, the service ends where an NPC's would, and the stamp stays on an item that is dropped and picked up by someone else.
/// </summary>
public class SkillRefineTests
{
    [Fact]
    public void The_fixture_skill_is_valid_content_and_the_autopilot_never_casts_it()
    {
        Report.Errors.ShouldBeEmpty(string.Join("\n", Report.Issues));

        Effects.TryGetSkill(Appraise, out var skill).ShouldBeTrue();
        skill.Def.Passive.ShouldBeFalse();
        skill.Def.Effects.Single().ShouldBe(new OpenServiceEffect { Service = ServiceIds.Refine });
        skill.Def.PassiveModifiers.Single().Stat.ShouldBe(DerivedStats.RefineBonus);
        new AutopilotSkill(skill.Def).Use.ShouldBe(AutopilotSkillUse.Never, "a panel for its player, never a move in a fight");
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 2)]
    [InlineData(3, 6)]
    [InlineData(5, 10)]
    public void Learning_the_skill_puts_its_refine_bonus_on_the_sheet_by_level_though_it_is_an_active_skill(int level, int bonus)
    {
        var rig = new AppraisalRig();
        var player = rig.AddPlayer(level, AppraisalRig.Mika);

        rig.Get(player).Stats!.Get(DerivedStats.RefineBonus).ShouldBe(bonus);
    }

    [Fact]
    public void The_effect_opens_the_refine_service_for_the_caster_only_with_no_npc()
    {
        var rig = new AppraisalRig();
        var caster = rig.AddPlayer(1, AppraisalRig.Mika);
        var other = rig.AddPlayer(1, AppraisalRig.Tala, new GridCell(25, 4));   // right beside the caster
        var sp = rig.Get(caster).Vitals!.Sp;

        rig.Cast(caster);

        rig.Of<ServiceRequested>().ShouldBe([new ServiceRequested(caster, ServiceIds.Refine)]);
        rig.Of<ServiceOpened>().ShouldBe([new ServiceOpened(caster, ServiceOpened.NoNpc, ServiceIds.Refine)]);
        var entity = rig.Get(caster);
        (entity.OpenService, entity.ServiceBySkill, entity.OpenServiceNpc, entity.OpenShopId).ShouldBe((ServiceIds.Refine, true, null, null));
        entity.Vitals!.Sp.ShouldBe(sp - AppraiseSp);
        rig.Dialogue.SkillServiceCount.ShouldBe(1);
        rig.Dialogue.SessionCount.ShouldBe(0, "no dialogue, no NPC");

        var bystander = rig.Get(other);
        (bystander.OpenService, bystander.ServiceBySkill).ShouldBe((null, false));
        var vest = rig.Give(other, AppraisalRig.Vest);
        rig.Refine(other, vest, 1);
        rig.Of<ItemRefused>().ShouldBe([new ItemRefused(other, MessageTypes.Refine, ItemReasons.ServiceRequired, null, vest)]);
        rig.State(other).Find(vest)!.Refine.ShouldBe(0);

        // What the owner is sent: service_opened with no NPC (0), which is how the client knows the skill opened it.
        var opened = rig.Of<ServiceOpened>().Single();
        System.Text.Encoding.UTF8.GetString(ProtocolJson.ToBytes(new ServiceOpenedMessage(opened.Service, opened.Npc.Value)))
            .ShouldBe("""{"type":"service_opened","service":"refine","npc":0}""");
    }

    [Fact]
    public void Without_the_cast_a_refine_away_from_the_smith_is_refused_as_before()
    {
        var rig = new AppraisalRig();
        var player = rig.AddPlayer(5, AppraisalRig.Mika);
        var vest = rig.Give(player, AppraisalRig.Vest);

        rig.Refine(player, vest, 1);

        rig.Of<ItemRefused>().Single().Reason.ShouldBe(ItemReasons.ServiceRequired);
        rig.Of<ItemRefined>().ShouldBeEmpty();
    }

    [Fact]
    public void A_refine_through_the_skill_counts_the_bonus_and_stamps_the_item_and_the_smiths_does_neither()
    {
        // The same world seed, so the same rolls: every step is 90%. The skill at level 5 adds 10 (the cap): never a failure.
        var withSkill = new AppraisalRig();
        var crafter = withSkill.AddPlayer(AppraiseMaxLevel, AppraisalRig.Mika);
        var mine = withSkill.Give(crafter, AppraisalRig.Vest);
        withSkill.Cast(crafter);
        withSkill.Refine(crafter, mine, AppraisalRig.Steps);

        var atSmith = new AppraisalRig();
        var customer = atSmith.AddPlayer(AppraiseMaxLevel, AppraisalRig.Mika, AppraisalRig.Beside);   // the skill learned, the bonus on the sheet: not counted here
        var theirs = atSmith.Give(customer, AppraisalRig.Vest);
        atSmith.AskTheSmith(customer);
        atSmith.Get(customer).ServiceBySkill.ShouldBeFalse();
        atSmith.Refine(customer, theirs, AppraisalRig.Steps);

        withSkill.Of<ItemRefined>().Count.ShouldBe(AppraisalRig.Steps);
        withSkill.Of<ItemRefined>().ShouldAllBe(r => r.Result == RefineResults.Success);
        withSkill.State(crafter).Find(mine)!.Refine.ShouldBe(AppraisalRig.Steps);
        withSkill.State(crafter).Find(mine)!.Crafter.ShouldBe(AppraisalRig.Mika);
        withSkill.Of<InventoryChanged>().Last(c => c.Cause == InventoryChanges.Refined).Upserted.Single(e => e.Id == mine).Crafter.ShouldBe(AppraisalRig.Mika);

        var results = atSmith.Of<ItemRefined>().Select(r => r.Result).ToList();
        results.Count.ShouldBe(AppraisalRig.Steps);
        var failed = results.Count(r => r == RefineResults.Keep);
        failed.ShouldBeGreaterThan(0, "at 90% the smith fails some of 40 with this seed");
        results.Count(r => r == RefineResults.Success).ShouldBe(AppraisalRig.Steps - failed);
        atSmith.State(customer).Find(theirs)!.Refine.ShouldBe(AppraisalRig.Steps - failed);
        atSmith.State(customer).Find(theirs)!.Crafter.ShouldBeNull("the smith stamps nothing");

        // Both used a shard a try: the material is the step's, with or without the skill.
        withSkill.State(crafter).Entries.ShouldNotContain(e => e.ItemId == AppraisalRig.Shard);
        atSmith.State(customer).Entries.ShouldNotContain(e => e.ItemId == AppraisalRig.Shard);
    }

    [Fact]
    public void A_cap_of_zero_gives_the_skills_refine_the_smiths_outcomes_roll_for_roll()
    {
        var capped = new AppraisalRig(AppraisalRig.Table(cap: 0));
        var crafter = capped.AddPlayer(AppraiseMaxLevel, AppraisalRig.Mika);
        var mine = capped.Give(crafter, AppraisalRig.Vest);
        capped.Cast(crafter);
        capped.Refine(crafter, mine, AppraisalRig.Steps);

        var atSmith = new AppraisalRig(AppraisalRig.Table(cap: 0));
        var customer = atSmith.AddPlayer(0, AppraisalRig.Tala, AppraisalRig.Beside);
        var theirs = atSmith.Give(customer, AppraisalRig.Vest);
        atSmith.AskTheSmith(customer);
        atSmith.Refine(customer, theirs, AppraisalRig.Steps);

        capped.Of<ItemRefined>().Select(r => (r.Result, r.Level)).ShouldBe(atSmith.Of<ItemRefined>().Select(r => (r.Result, r.Level)));
        capped.Of<ItemRefined>().ShouldContain(r => r.Result == RefineResults.Keep);
    }

    [Fact]
    public void A_refine_by_a_character_without_a_crafter_id_succeeds_and_stamps_nothing()
    {
        var rig = new AppraisalRig();
        var player = rig.AddPlayer(AppraiseMaxLevel, crafter: null);
        var vest = rig.Give(player, AppraisalRig.Vest);
        rig.Cast(player);

        rig.Refine(player, vest, 1);

        rig.State(player).Find(vest)!.Refine.ShouldBe(1);
        rig.State(player).Find(vest)!.Crafter.ShouldBeNull();
    }

    [Theory]
    [InlineData("died", DialogueEndReasons.Died)]
    [InlineData("closed", DialogueEndReasons.Closed)]
    [InlineData("warped", DialogueEndReasons.Warped)]
    [InlineData("gone", DialogueEndReasons.Disconnected)]
    public void The_service_ends_when_the_caster_dies_closes_it_or_leaves_the_map(string how, string reason)
    {
        var rig = new AppraisalRig();
        var player = rig.AddPlayer(1, AppraisalRig.Mika);
        var entity = rig.Get(player);
        var vest = rig.Give(player, AppraisalRig.Vest);
        rig.Cast(player);
        entity.ServiceBySkill.ShouldBeTrue();

        switch (how)
        {
            case "died": entity.Dead = true; break;
            case "closed": rig.Send(new DialogueClose(player)); break;
            case "warped": rig.World.Warp(player, AppraisalRig.OtherMap, new GridCell(2, 2)).ShouldBeTrue(); break;
            case "gone": rig.World.Despawn(player).ShouldBeTrue(); break;
        }
        rig.Ticks(2);

        rig.Of<DialogueEnded>().ShouldBe([new DialogueEnded(player, ServiceOpened.NoNpc, reason)]);
        (entity.OpenService, entity.ServiceBySkill, entity.OpenServiceNpc).ShouldBe((null, false, null));
        rig.Dialogue.SkillServiceCount.ShouldBe(0);
        if (how is "closed" or "warped")
        {
            // Alive and in the world: the refine is refused again, as away from the smith.
            rig.Refine(player, vest, 1);
            rig.Of<ItemRefused>().Single().Reason.ShouldBe(ItemReasons.ServiceRequired);
            rig.State(player).Find(vest)!.Refine.ShouldBe(0);
        }
    }

    [Fact]
    public void A_caster_dead_before_the_service_opens_gets_none_as_at_an_npc()
    {
        var rig = new AppraisalRig();
        var player = rig.AddPlayer(1, AppraisalRig.Mika);
        rig.Send(new UseSkill(player, Appraise, 1, null, null));
        for (var i = 0; i < 5 && rig.Of<ServiceRequested>().Count == 0; i++) rig.Ticks();
        rig.Of<ServiceRequested>().Count.ShouldBe(1, "combat asked; the dialogue system answers on its next tick");
        rig.Of<ServiceOpened>().ShouldBeEmpty();

        rig.Get(player).Dead = true;
        rig.Ticks(3);

        rig.Of<ServiceOpened>().ShouldBeEmpty();
        rig.Get(player).OpenService.ShouldBeNull();
    }

    [Fact]
    public void A_request_for_a_service_that_needs_its_npc_or_from_what_is_no_player_opens_nothing()
    {
        var rig = new AppraisalRig();
        var player = rig.AddPlayer(1, AppraisalRig.Mika);

        rig.Instance.Events.Publish(new ServiceRequested(player, ServiceIds.Shop));
        rig.Instance.Events.Publish(new ServiceRequested(player, ServiceIds.Storage));
        rig.Instance.Events.Publish(new ServiceRequested(rig.Smith, ServiceIds.Refine));
        rig.Instance.Events.Publish(new ServiceRequested(new EntityId(987_654), ServiceIds.Refine));
        rig.Ticks(3);

        rig.Of<ServiceOpened>().ShouldBeEmpty();
        rig.Get(player).OpenService.ShouldBeNull();
        rig.Dialogue.SkillServiceCount.ShouldBe(0);
    }

    [Fact]
    public void Talking_to_the_smith_replaces_the_skills_service_and_the_refine_there_is_the_smiths()
    {
        var rig = new AppraisalRig();
        var player = rig.AddPlayer(AppraiseMaxLevel, AppraisalRig.Mika, AppraisalRig.Beside);
        var vest = rig.Give(player, AppraisalRig.Vest);
        rig.Cast(player);

        rig.AskTheSmith(player);

        rig.Of<DialogueEnded>().First().ShouldBe(new DialogueEnded(player, ServiceOpened.NoNpc, DialogueEndReasons.Replaced));
        var entity = rig.Get(player);
        (entity.OpenService, entity.ServiceBySkill, entity.OpenServiceNpc).ShouldBe((ServiceIds.Refine, false, rig.Smith));
        rig.Dialogue.SkillServiceCount.ShouldBe(0);

        rig.Refine(player, vest, 3);
        rig.State(player).Find(vest)!.Crafter.ShouldBeNull("the smith's refine stamps nothing, whoever learned what");
    }

    [Fact]
    public void Casting_at_the_smiths_counter_replaces_the_smiths_service_and_casting_again_keeps_the_one_service()
    {
        var rig = new AppraisalRig();
        var player = rig.AddPlayer(AppraiseMaxLevel, AppraisalRig.Mika, AppraisalRig.Beside);
        rig.AskTheSmith(player);
        rig.Get(player).OpenServiceNpc.ShouldBe(rig.Smith);

        rig.Cast(player);

        rig.Of<DialogueEnded>().ShouldContain(new DialogueEnded(player, rig.Smith, DialogueEndReasons.Replaced));
        var entity = rig.Get(player);
        (entity.OpenService, entity.ServiceBySkill, entity.OpenServiceNpc).ShouldBe((ServiceIds.Refine, true, null));
        rig.Dialogue.SessionCount.ShouldBe(0);

        var ended = rig.Of<DialogueEnded>().Count;
        rig.Cast(player);
        rig.Of<ServiceOpened>().Count(o => o.Npc == ServiceOpened.NoNpc).ShouldBe(2, "said again, so the panel opens again");
        rig.Of<DialogueEnded>().Count.ShouldBe(ended, "the open service was not ended");
        rig.Dialogue.SkillServiceCount.ShouldBe(1);
        entity.ServiceBySkill.ShouldBeTrue();
    }

    [Fact]
    public void A_stamped_item_dropped_and_picked_up_by_someone_else_keeps_its_stamp_and_their_next_success_replaces_it()
    {
        var rig = new AppraisalRig();
        var mika = rig.AddPlayer(AppraiseMaxLevel, AppraisalRig.Mika);
        var tala = rig.AddPlayer(AppraiseMaxLevel, AppraisalRig.Tala, new GridCell(25, 4));
        var vest = rig.Give(mika, AppraisalRig.Vest);
        rig.Cast(mika);
        rig.Refine(mika, vest, 1);
        rig.State(mika).Find(vest)!.Crafter.ShouldBe(AppraisalRig.Mika);

        rig.Send(new DropItem(mika, vest, 1));
        rig.Ticks(2);
        var ground = rig.Instance.Entities.Single(e => e.Kind == EntityKind.Item);
        ground.GroundItem!.Crafter.ShouldBe(AppraisalRig.Mika);
        rig.Send(new PickUp(tala, ground.Id));
        rig.Ticks(Math.Max(5, rig.Balance.Loot.PriorityMs / TickRate.IntervalMs + 5));
        if (rig.State(tala).Find(vest) is null)
        {
            rig.Send(new PickUp(tala, ground.Id));
            rig.Ticks(5);
        }

        var picked = rig.State(tala).Find(vest);
        picked.ShouldNotBeNull();
        (picked.Refine, picked.Crafter).ShouldBe((1, AppraisalRig.Mika));

        rig.Cast(tala);
        rig.Refine(tala, vest, 1);
        rig.State(tala).Find(vest)!.Crafter.ShouldBe(AppraisalRig.Tala);
        rig.State(tala).Find(vest)!.Refine.ShouldBe(2);
    }
}
