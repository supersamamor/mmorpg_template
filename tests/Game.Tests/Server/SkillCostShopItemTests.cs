using Game.Server.Events;
using Game.Server.World;
using Game.Server.World.Combat;
using Game.Server.World.Dialogue;
using Game.Server.World.Effects;
using Game.Server.World.Inventory;
using Game.Server.World.Monsters;
using Game.Shared.Autopilot;
using Game.Shared.Definitions;
using Game.Shared.Formulas;
using Game.Shared.Items;
using Game.Shared.Progression;
using Game.Shared.Protocol;
using Game.Shared.Shop;
using Game.Shared.Skills;
using Game.Shared.Stats;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.World;
using static Game.Tests.Server.TriggerFixture;

namespace Game.Tests.Server;

/// <summary>
/// One map with the real merchant running what the server runs for T-1009: movement, the spawner, optionally the monster AI, the dialogue system,
/// combat and the inventory (in the server's order: combat before the inventory), on the YAML of <see cref="TriggerFixture"/>, every event recorded
/// with its tick. Players are wanderers with 1000 HP, 200 SP, no regeneration, nothing in the bag and no currency unless a test gives some.
/// </summary>
public sealed class CostRig
{
    public static readonly GridCell MerchantCell = new(12, 9);
    public static readonly GridCell Beside = new(12, 11);
    public static readonly GridCell Far = new(20, 11);
    public static readonly MonsterDef Dummy = TestCombat.Monster("monster.g_dummy", maxHp: 1_000_000, aspd: 0.001);

    public readonly GameWorld World;
    public readonly ManualClock Clock = new();
    public readonly InMemoryInventoryStore Store = new();
    public readonly InMemoryProgressionStore Progressions = new();
    public readonly InMemorySavePointStore SavePoints = new();
    public readonly List<(long Tick, IGameEvent Event)> Events = new();
    public readonly BalanceDef Balance;
    public readonly MonsterCatalog Catalog;
    public readonly CombatContent Content;
    public readonly InventoryContent Items;
    public readonly ShopContent Shops;

    public CostRig(MonsterDef[]? monsters = null, bool ai = false)
    {
        var db = Db;
        var balance = TestCombat.Balance();
        Balance = balance with { NewCharacter = balance.NewCharacter with { StartItems = [] } };
        Catalog = new MonsterCatalog(monsters ?? [Dummy], TestMonsters.Catalog().CreateStats, Effects);
        Content = TestCombat.Content(Catalog, Balance, content: db);
        var items = db.Items.All.ToDictionary(i => i.Id, StringComparer.Ordinal);
        Items = new InventoryContent(items, Balance, db.Jobs.All.ToDictionary(j => j.Id, j => j.WeaponTypes, StringComparer.Ordinal), refine: db.Refine);
        Shops = new ShopContent(db.Shops.All, items, Balance.Shop, Balance.Dialogue.TalkRange);
        var dialogue = DialogueContent.From(db);
        var grid = DialogueRig.Grid(TestCombat.MapId, 30, 14, [new GridNpc { NpcId = "npc.merchant", Cell = MerchantCell, Facing = Directions.S }], null);
        var pipeline = new SystemPipeline()
            .Add(() => new MovementSystem(TestGrids.Roomy))
            .Add(() => new MonsterSpawnerSystem(Catalog, Balance.Death.CorpseMs));
        if (ai) pipeline.Add(() => new MonsterAiSystem(Catalog, TestMonsters.Ai, 4, 1));
        pipeline
            .Add(() => new DialogueSystem(dialogue, SavePoints, Progressions, Store))
            .Add(() => new CombatSystem(Content, Progressions, null, null))
            .Add(() => new InventorySystem(Items, Store, Clock, Progressions, Shops));
        World = new GameWorld([grid], pipeline, 1, Clock, new ListLog());
        Instance.Events.SubscribeAll(e => Events.Add((Instance.TickNumber, e)));
    }

    public MapInstance Instance => World.Instances[0];

    public CombatSystem Combat => Instance.Systems.OfType<CombatSystem>().Single();

    public long Now => Instance.TickNumber * TickRate.IntervalMs;

    public static StatSheet Sheet() => TestCombat.PlayerSheet(maxHp: 1000, hpRegen: 0, spRegen: 0, maxSp: 200);

    /// <summary>A player that has learned <paramref name="skills"/> before it enters, as a loaded character has.</summary>
    public EntityId AddPlayer(GridCell? cell = null, StatSheet? sheet = null, params (string Skill, int Level)[] skills)
    {
        var id = World.Spawn(EntityKind.Player, Instance.MapId, cell ?? Beside, Directions.S, e =>
        {
            e.Stats = sheet ?? Sheet();
            e.DefinitionId = "job.wanderer";
        });
        var state = Progressions.GetOrCreate(id, () => new ProgressionRules(Balance, Content.Progression).NewCharacter(Balance.NewCharacter.StartJobId));
        foreach (var (skill, level) in skills) state.Skills[skill] = level;
        return id;
    }

    /// <summary>A player in the map with <paramref name="currency"/> in its bag, known to the whole server (the inventory has told the entity).</summary>
    public EntityId Player(long currency = 0, StatSheet? sheet = null, params (string Skill, int Level)[] skills)
    {
        var player = AddPlayer(null, sheet, skills);
        Ticks(2);
        State(player).Currency = currency;
        Ticks(1);
        Get(player).Currency.ShouldBe(currency);
        return player;
    }

    public EntityId AddMonster(MonsterDef def, GridCell cell) =>
        World.Spawn(EntityKind.Monster, Instance.MapId, cell, Directions.S, e =>
        {
            e.DefinitionId = def.Id;
            e.Stats = Catalog.CreateStats(def);
        });

    public Entity Get(EntityId id) => Instance.TryGetEntity(id, out var e) ? e : throw new InvalidOperationException($"{id} is gone");

    public EntityId Merchant => Instance.Entities.First(e => e.Kind == EntityKind.Npc && e.DefinitionId == "npc.merchant").Id;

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
        for (var i = 0; i < n; i++) Instance.Tick();
    }

    public void TickUntil(Func<bool> done, int max = 100, string? what = null)
    {
        for (var i = 0; i < max; i++)
        {
            Instance.Tick();
            if (done()) return;
        }
        throw new ShouldAssertException($"not reached after {max} ticks: {what}");
    }

    public List<T> Of<T>() where T : IGameEvent => Events.Select(e => e.Event).OfType<T>().ToList();

    public List<(long Tick, T Event)> TimedOf<T>() where T : IGameEvent => Events.Where(e => e.Event is T).Select(e => (e.Tick, (T)e.Event)).ToList();

    /// <summary>Talks to the merchant, picks "Show me your wares" and ticks until the shop is announced.</summary>
    public ShopOpened Shop(EntityId player)
    {
        Send(new TalkTo(player, Merchant));
        Ticks(2);
        Send(new DialogueChoose(player, 0));
        Ticks(3);
        return Of<ShopOpened>().Last(o => o.Player == player);
    }

    public List<InventoryChanged> Changes(EntityId player, string cause) => Of<InventoryChanged>().Where(c => c.Player == player && c.Cause == cause).ToList();
}

/// <summary>
/// T-1009, part 1: <c>currency_cost</c> on a skill. Checked with the SP, taken by the inventory where the SP is taken, and the skill's effects run
/// only when it was taken. Everything runs on the YAML of <see cref="TriggerFixture"/> ("Petty Cash Liquidation" and its probes).
/// </summary>
public class SkillCurrencyCostTests
{
    private const string Jab = "skill.t_jab";

    private static EntityId Dummy(CostRig rig) => rig.AddMonster(CostRig.Dummy, CostRig.Far);

    private static List<SkillUsed> UsedBy(CostRig rig, EntityId caster) => rig.Of<SkillUsed>().Where(u => u.Caster == caster).ToList();

    [Fact]
    public void The_fixture_of_the_three_requested_mechanics_is_valid_content()
    {
        Report.Errors.ShouldBeEmpty(string.Join("\n", Report.Issues));

        Effects.TryGetSkill(PettyCash, out var petty).ShouldBeTrue();
        petty.HasCurrencyCost.ShouldBeTrue();
        petty.Def.CurrencyCost.ShouldBe("100 * level");
        Effects.TryGetSkill(Jab, out var jab).ShouldBeTrue();
        jab.HasCurrencyCost.ShouldBeFalse();   // the default "0": nothing is evaluated for it
        jab.Def.CurrencyCost.ShouldBe("0");
        Effects.TryGetSkill(TaxBreak, out var tax).ShouldBeTrue();
        tax.Def.PassiveModifiers.Select(m => m.Stat).ShouldBe([DerivedStats.ShopBuyMod, DerivedStats.ShopSellMod]);
        Effects.TryGetSkill(WholesaleMaster, out var wholesale).ShouldBeTrue();
        wholesale.Def.PassiveModifiers.Select(m => m.Stat).ShouldBe([DerivedStats.ItemPower, DerivedStats.ItemCooldownMod]);
    }

    [Fact]
    public void A_currency_cost_reaches_the_client_bundle_as_numbers_by_level_and_never_as_its_formula()
    {
        // T-1046: the approved skill panel and skill slot show what a use costs ("16 · 22p", Now / Next), so the cost is display data now: whole numbers by
        // level, worked out when the bundle is built. Until then this test held the cost back altogether. What still never goes out is the formula.
        var json = System.Text.Encoding.UTF8.GetString(Game.Content.ClientExport.ClientBundleExporter.Export(Db).FileBytes);
        Effects.TryGetSkill(PettyCash, out var skill).ShouldBeTrue();

        json.ShouldContain(PettyCash);
        json.ShouldContain("\"currency_cost\":[");
        skill.Def.CurrencyCost.ShouldNotBe("0");
        json.ShouldNotContain(skill.Def.CurrencyCost);
    }

    [Theory]
    [InlineData("100 * level", 3, 300)]
    [InlineData("level * 0.5", 3, 1)]        // 1.5, floored
    [InlineData("0.99", 1, 0)]               // below 1: nothing
    [InlineData("-5", 1, 0)]                 // never below 0
    [InlineData("0 / 0", 1, 0)]              // not a number: nothing
    [InlineData("10 + base_level", 1, 11)]   // a caster variable: a new character is base level 1
    [InlineData("1000000000000000 * 1000000000000000", 1, SkillRules.MaxCurrencyCost)]
    public void The_cost_is_the_formula_at_the_level_with_the_casters_numbers_floored_and_never_below_0(string formula, int level, long cost)
    {
        SkillRules.CurrencyCost(CostRig.Sheet(), Formula.Compile(formula, FormulaSymbols.Standing), level, new FormulaContext(FormulaSymbols.Default)).ShouldBe(cost);
    }

    [Fact]
    public void Petty_Cash_Liquidation_takes_its_cost_once_where_the_SP_is_taken_and_then_strikes()
    {
        var rig = new CostRig();
        var dummy = Dummy(rig);
        var player = rig.Player(1000, null, (PettyCash, 5));
        var hp = rig.Get(dummy).Vitals!.Hp;

        rig.Send(new UseSkill(player, PettyCash, 2, dummy, null));
        rig.TickUntil(() => UsedBy(rig, player).Count > 0, what: "the strike");
        rig.Ticks(5);

        rig.Of<SkillRefused>().ShouldBeEmpty();
        rig.Of<SkillCostRequested>().ShouldBe([new SkillCostRequested(player, PettyCash, 2 * PettyCashPerLevel)]);
        rig.Of<SkillCostResolved>().ShouldBe([new SkillCostResolved(player, PettyCash, 2 * PettyCashPerLevel, null)]);
        var change = rig.Changes(player, InventoryChanges.SkillCost).ShouldHaveSingleItem();   // the owner's client hears of it through inventory_changed
        (change.Currency, change.ItemId, change.Upserted.Count, change.Removed.Count).ShouldBe((800L, null, 0, 0));
        rig.State(player).Currency.ShouldBe(800);
        rig.Get(player).Currency.ShouldBe(800);
        rig.Get(player).Vitals!.Sp.ShouldBe(200 - PettyCashSp);
        UsedBy(rig, player).ShouldHaveSingleItem().SpCost.ShouldBe(PettyCashSp);
        rig.Get(dummy).Vitals!.Hp.ShouldBeLessThan(hp);
        rig.Combat.CooldownLeftMs(player, PettyCash).ShouldBeGreaterThan(0);

        // The request and the cost are raised on the same tick, the cost first; the inventory answers one tick later, and the skill resolves on the tick after that.
        var requested = rig.TimedOf<SkillRequested>().Single();
        requested.Event.CurrencyCost.ShouldBe(2 * PettyCashPerLevel);
        rig.TimedOf<SkillCostRequested>().Single().Tick.ShouldBe(requested.Tick);
        rig.TimedOf<SkillCostResolved>().Single().Tick.ShouldBe(requested.Tick + 1);
        rig.TimedOf<SkillUsed>().Single().Tick.ShouldBe(requested.Tick + 2);
    }

    [Fact]
    public void A_skill_without_a_cost_resolves_on_the_tick_after_its_request_as_before_and_asks_the_inventory_nothing()
    {
        var rig = new CostRig();
        var dummy = Dummy(rig);
        var player = rig.Player(0, null, (Jab, 1));

        rig.Send(new UseSkill(player, Jab, 1, dummy, null));
        rig.TickUntil(() => UsedBy(rig, player).Count > 0, what: "the jab");
        rig.Ticks(3);

        rig.TimedOf<SkillUsed>().Single().Tick.ShouldBe(rig.TimedOf<SkillRequested>().Single().Tick + 1);
        rig.Of<SkillCostRequested>().ShouldBeEmpty();
        rig.Of<InventoryChanged>().ShouldNotContain(c => c.Cause == InventoryChanges.SkillCost);
    }

    [Theory]
    [InlineData(199, false)]   // one short
    [InlineData(200, true)]    // exactly the cost: the bag is empty afterwards
    [InlineData(0, false)]
    public void A_cast_is_refused_cannot_afford_when_the_bag_holds_less_than_the_cost_and_nothing_is_taken(long currency, bool cast)
    {
        var rig = new CostRig();
        var dummy = Dummy(rig);
        var player = rig.Player(currency, null, (PettyCash, 5));

        rig.Send(new UseSkill(player, PettyCash, 2, dummy, null));
        rig.Ticks(8);

        if (cast)
        {
            rig.Of<SkillRefused>().ShouldBeEmpty();
            UsedBy(rig, player).Count.ShouldBe(1);
            rig.State(player).Currency.ShouldBe(0);
            return;
        }
        rig.Of<SkillRefused>().ShouldBe([new SkillRefused(player, PettyCash, dummy, SkillReasons.CannotAfford)]);
        rig.Of<SkillCostRequested>().ShouldBeEmpty();
        rig.Of<SkillRequested>().ShouldBeEmpty();
        rig.Of<SkillCooldownStarted>().ShouldBeEmpty();
        rig.State(player).Currency.ShouldBe(currency);
        rig.Get(player).Vitals!.Sp.ShouldBe(200);
        rig.Get(dummy).Vitals!.Hp.ShouldBe(rig.Get(dummy).Vitals!.MaxHp);
    }

    [Fact]
    public void An_interrupted_cast_costs_nothing_like_its_SP()
    {
        var rig = new CostRig();
        var dummy = Dummy(rig);
        var player = rig.Player(500, null, (AuditFee, 1));

        rig.Send(new UseSkill(player, AuditFee, 1, dummy, null));
        rig.TickUntil(() => rig.Of<SkillCastStarted>().Count > 0, what: "the cast bar");
        rig.Instance.Events.Publish(new SkillRequested(dummy, Heckle, 1, player, null, rig.Now));   // what the monster AI raises for a monster's skill
        rig.Ticks(20);   // well past the cast time

        rig.Of<SkillInterrupted>().ShouldBe([new SkillInterrupted(dummy, player, AuditFee)]);
        rig.Of<SkillCastEnded>().ShouldBe([new SkillCastEnded(player, AuditFee, CastResults.Interrupted)]);
        rig.Of<SkillCostRequested>().ShouldBeEmpty();
        UsedBy(rig, player).ShouldBeEmpty();
        rig.State(player).Currency.ShouldBe(500);
        rig.Get(player).Vitals!.Sp.ShouldBe(200);
        rig.Of<InventoryChanged>().ShouldNotContain(c => c.Cause == InventoryChanges.SkillCost);
    }

    [Fact]
    public void A_cancelled_cast_costs_nothing()
    {
        var rig = new CostRig();
        var dummy = Dummy(rig);
        var player = rig.Player(500, null, (AuditFee, 1));

        rig.Send(new UseSkill(player, AuditFee, 1, dummy, null));
        rig.TickUntil(() => rig.Of<SkillCastStarted>().Count > 0, what: "the cast bar");
        rig.Send(new MoveTo(player, new GridCell(5, 11)));   // walking away cancels the cast
        rig.Ticks(20);

        rig.Of<SkillCastEnded>().ShouldBe([new SkillCastEnded(player, AuditFee, CastResults.Cancelled)]);
        rig.Of<SkillCostRequested>().ShouldBeEmpty();
        UsedBy(rig, player).ShouldBeEmpty();
        rig.State(player).Currency.ShouldBe(500);
        rig.Get(player).Vitals!.Sp.ShouldBe(200);
    }

    [Fact]
    public void Currency_spent_during_the_cast_time_refuses_the_cast_when_it_ends_and_nothing_is_taken()
    {
        var rig = new CostRig();
        var dummy = Dummy(rig);
        var player = rig.Player(AuditFeeCost, null, (AuditFee, 1));

        rig.Send(new UseSkill(player, AuditFee, 1, dummy, null));
        rig.TickUntil(() => rig.Of<SkillCastStarted>().Count > 0, what: "the cast bar");
        rig.State(player).Currency = AuditFeeCost - 1;   // spent elsewhere while the bar fills; the inventory tells the entity on its next tick
        rig.Ticks(20);

        rig.Of<SkillCastEnded>().ShouldBe([new SkillCastEnded(player, AuditFee, CastResults.Interrupted)]);
        rig.Of<SkillRefused>().ShouldBe([new SkillRefused(player, AuditFee, dummy, SkillReasons.CannotAfford)]);
        rig.Of<SkillCostRequested>().ShouldBeEmpty();
        UsedBy(rig, player).ShouldBeEmpty();
        rig.State(player).Currency.ShouldBe(AuditFeeCost - 1);
        rig.Get(player).Vitals!.Sp.ShouldBe(200);
    }

    [Fact]
    public void When_the_currency_is_gone_by_the_time_the_inventory_looks_the_effects_do_not_run_and_the_cast_is_given_back()
    {
        var rig = new CostRig();
        var dummy = Dummy(rig);
        var player = rig.Player(1000, null, (PettyCash, 5));
        // Something spends it between combat's check (against what the inventory last told the entity) and the inventory's own tick: here, as the cost is asked for.
        rig.Instance.Events.Subscribe<SkillCostRequested>(_ => rig.State(player).Currency = 150);

        rig.Send(new UseSkill(player, PettyCash, 2, dummy, null));
        rig.TickUntil(() => rig.Of<SkillRefused>().Count > 0, what: "the refusal");
        rig.Ticks(5);

        rig.Of<SkillCostResolved>().ShouldBe([new SkillCostResolved(player, PettyCash, 200, SkillReasons.CannotAfford)]);
        rig.Of<SkillRefused>().ShouldBe([new SkillRefused(player, PettyCash, dummy, SkillReasons.CannotAfford)]);
        UsedBy(rig, player).ShouldBeEmpty();
        rig.Get(dummy).Vitals!.Hp.ShouldBe(rig.Get(dummy).Vitals!.MaxHp);
        rig.State(player).Currency.ShouldBe(150);                                 // nothing taken: all or nothing
        rig.Of<InventoryChanged>().ShouldNotContain(c => c.Cause == InventoryChanges.SkillCost);
        rig.Get(player).Vitals!.Sp.ShouldBe(200);                                 // the SP the cast took is back
        rig.Combat.CooldownLeftMs(player, PettyCash).ShouldBe(0);                 // and so is the cooldown it started,
        rig.Of<SkillCooldownStarted>().Select(c => c.Ms).ShouldBe([PettyCashCooldownMs, 1]);   // told to the owner as a cooldown that is over

        // With the money back the skill works again at once.
        rig.Instance.Events.Subscribe<SkillCostRequested>(_ => rig.State(player).Currency = 1000);
        rig.State(player).Currency = 1000;
        rig.Ticks(1);
        rig.Send(new UseSkill(player, PettyCash, 2, dummy, null));
        rig.TickUntil(() => UsedBy(rig, player).Count > 0, what: "the second try");
        rig.State(player).Currency.ShouldBe(800);
    }

    [Fact]
    public void Casting_as_fast_as_orders_go_never_spends_more_than_the_bag_holds()
    {
        var rig = new CostRig();
        var dummy = Dummy(rig);
        var player = rig.Player(TipCost + 10, null, (Tip, 1));

        for (var i = 0; i < 10; i++)
        {
            rig.Send(new UseSkill(player, Tip, 1, dummy, null));
            rig.Ticks(1);
            rig.State(player).Currency.ShouldBeGreaterThanOrEqualTo(0);
        }
        rig.Ticks(5);

        UsedBy(rig, player).Count.ShouldBe(1);
        rig.State(player).Currency.ShouldBe(10);
        rig.Of<SkillCostResolved>().Count(r => r.Reason is null).ShouldBe(1);
        rig.Changes(player, InventoryChanges.SkillCost).Count.ShouldBe(1);
        rig.Of<SkillRefused>().ShouldNotBeEmpty();
        rig.Of<SkillRefused>().ShouldAllBe(r => r.Reason == SkillReasons.CannotAfford);
    }

    [Fact]
    public void A_request_with_a_cost_nobody_paid_is_refused()
    {
        // Nothing but combat raises a request with a cost, and it asks the inventory first; a request that comes without an answer runs nothing.
        var rig = new CostRig();
        var dummy = Dummy(rig);
        var player = rig.Player(1000, null, (PettyCash, 5));

        rig.Instance.Events.Publish(new SkillRequested(player, PettyCash, 1, dummy, null, rig.Now, 0, 100));
        rig.Ticks(5);

        rig.Of<SkillRefused>().ShouldBe([new SkillRefused(player, PettyCash, dummy, SkillReasons.CannotAfford)]);
        UsedBy(rig, player).ShouldBeEmpty();
        rig.State(player).Currency.ShouldBe(1000);
    }

    [Fact]
    public void A_monster_casts_a_skill_with_a_currency_cost_for_nothing()
    {
        var caster = TestCombat.Monster("monster.g_spender", maxHp: 500, aspd: 2, aggressive: true, aggroRange: 5) with
        {
            Ai = new MonsterAiDef { Aggressive = true, AggroRange = 5, ChaseRange = 30, Skills = [new MonsterSkillDef { SkillId = PettyCash, Level = 3, Chance = 1 }] },
        };
        var rig = new CostRig([caster], ai: true);
        var player = rig.Player(0, TestCombat.PlayerSheet(maxHp: 50_000, hpRegen: 0, flee: 0));   // a player with an empty bag stands by: nobody pays
        var monster = rig.AddMonster(caster, new GridCell(13, 11));
        rig.Ticks();
        rig.Instance.Events.Publish(new EntitySpawned(monster, EntityKind.Monster, caster.Id, new GridCell(13, 11), -1));

        rig.TickUntil(() => UsedBy(rig, monster).Count > 0, 200, "the monster's strike");

        rig.Of<SkillRequested>().ShouldAllBe(r => r.Caster == monster && r.CurrencyCost == 0);
        rig.Of<SkillCostRequested>().ShouldBeEmpty();
        rig.Of<SkillRefused>().ShouldBeEmpty();
        rig.Of<DamageDealt>().ShouldContain(d => d.Target == player);
        rig.State(player).Currency.ShouldBe(0);
    }

    [Fact]
    public void The_autopilot_never_casts_a_skill_that_costs_currency()
    {
        Effects.TryGetSkill(PettyCash, out var petty).ShouldBeTrue();
        Effects.TryGetSkill(Tip, out var tip).ShouldBeTrue();
        Effects.TryGetSkill(Jab, out var jab).ShouldBeTrue();

        new AutopilotSkill(petty.Def).Use.ShouldBe(AutopilotSkillUse.Never);    // a formula
        new AutopilotSkill(tip.Def).Use.ShouldBe(AutopilotSkillUse.Never);      // a constant
        new AutopilotSkill(jab.Def).Use.ShouldBe(AutopilotSkillUse.OnTarget);   // the default "0": as before
        // The same skill without its cost is one the autopilot would cast: the cost alone keeps it away.
        new AutopilotSkill(petty.Def with { CurrencyCost = "0" }).Use.ShouldBe(AutopilotSkillUse.OnTarget);
        new AutopilotSkill(petty.Def with { CurrencyCost = "level +" }).Use.ShouldBe(AutopilotSkillUse.Never);   // unreadable counts as a cost
    }
}

/// <summary>
/// T-1009, part 2: the stats <c>shop_buy_mod</c> and <c>shop_sell_mod</c>. The server prices every purchase and sale with them, within the bounds of
/// <c>balance.yaml</c> <c>shop</c> (-50 .. +100 for a purchase, -50 .. +50 for a sale), and tells the client the same prices in the <c>shop</c> answer.
/// </summary>
public class ShopPriceStatTests
{
    private static readonly ShopBalanceDef Bounds = new() { BuyModMin = -50, BuyModMax = 100, SellModMin = -50, SellModMax = 50 };

    private static StatSheet Sheet(double buyMod = 0, double sellMod = 0)
    {
        var sheet = CostRig.Sheet();
        if (buyMod != 0) sheet.Modifiers.Add("test", DerivedStats.ShopBuyMod, ModifierOp.Flat, buyMod);
        if (sellMod != 0) sheet.Modifiers.Add("test", DerivedStats.ShopSellMod, ModifierOp.Flat, sellMod);
        return sheet;
    }

    private static long Price(IReadOnlyList<ShopStockRecord> rows, string item) => rows.Single(r => r.Item == item).Price;

    [Fact]
    public void The_sample_balance_has_the_bounds_the_tests_count_with()
    {
        new CostRig().Shops.Bounds.ShouldBe(Bounds with { MaxBuyQuantity = 99 });
    }

    [Theory]
    [InlineData(40, 0, 40)]         // neutral: the price itself
    [InlineData(40, -25, 30)]
    [InlineData(30, -25, 23)]       // 22.5: a buy price rounds up
    [InlineData(30, -0.1, 30)]      // 29.97: up
    [InlineData(40, 12.5, 45)]
    [InlineData(1, -50, 1)]         // 0.5: up, and never below 1
    [InlineData(40, -50, 20)]       // the bound
    [InlineData(40, -90, 20)]       // past the bound: the bound
    [InlineData(40, 100, 80)]
    [InlineData(40, 5000, 80)]
    [InlineData(40, double.NaN, 40)]
    [InlineData(0, -25, 0)]         // nothing is for sale at 0
    [InlineData(ShopRules.MaxUnitPrice, 100, ShopRules.MaxUnitPrice)]   // never above the highest price there is
    public void A_buy_price_is_the_price_times_the_stat_within_its_bounds_rounded_up(long price, double mod, long expected)
    {
        ShopRules.BuyPrice(price, mod, Bounds).ShouldBe(expected);
    }

    [Theory]
    [InlineData(12, 0, 12)]
    [InlineData(12, 25, 15)]
    [InlineData(9, 25, 11)]         // 11.25: a sell price rounds down
    [InlineData(9, 49.9, 13)]       // 13.49: down
    [InlineData(12, 50, 18)]        // the bound
    [InlineData(12, 400, 18)]
    [InlineData(12, -50, 6)]
    [InlineData(12, -99, 6)]
    [InlineData(1, -50, 1)]         // 0.5: down to 0, but an item a shop takes stays worth 1
    [InlineData(12, double.NaN, 12)]
    [InlineData(0, 25, 0)]          // not sellable stays not sellable
    public void A_sell_price_is_the_price_times_the_stat_within_its_bounds_rounded_down(long price, double mod, long expected)
    {
        ShopRules.SellPrice(price, mod, Bounds).ShouldBe(expected);
    }

    [Fact]
    public void Without_bounds_in_the_balance_neither_stat_counts()
    {
        var none = new ShopBalanceDef();

        ShopRules.BuyPrice(40, -90, none).ShouldBe(40);
        ShopRules.SellPrice(12, 500, none).ShouldBe(12);
    }

    [Theory]
    [InlineData(40, 12, true)]    // 20 against 18
    [InlineData(36, 12, true)]    // 18 against 18: equal is no gain
    [InlineData(35, 12, true)]    // 17.5 rounds up to 18: the guard counts with the rounded prices a player really meets
    [InlineData(34, 12, false)]   // 17 against 18
    [InlineData(30, 0, true)]     // not sellable
    public void The_arbitrage_guard_compares_the_lowest_buy_price_with_the_highest_sell_price(long buy, long sell, bool free)
    {
        ShopRules.ArbitrageFree(buy, sell, Bounds).ShouldBe(free);
        ShopRules.ArbitrageFree(buy, sell, Bounds).ShouldBe(sell < 1 || ShopRules.LowestBuyPrice(buy, Bounds) >= ShopRules.HighestSellPrice(sell, Bounds));
    }

    [Fact]
    public void The_tax_break_passive_is_a_discount_and_a_sell_bonus_the_server_charges_and_the_shop_answer_shows()
    {
        var rig = new CostRig();
        var player = rig.Player(100, null, (TaxBreak, 5));   // level 5: -25% on purchases, +25% on sales
        var sheet = rig.Get(player).Stats!;
        sheet.Get(StatIndex.IndexOf(DerivedStats.ShopBuyMod)).ShouldBe(-5 * TaxBreakPerLevel);
        sheet.Get(StatIndex.IndexOf(DerivedStats.ShopSellMod)).ShouldBe(5 * TaxBreakPerLevel);

        var opened = rig.Shop(player);

        Price(opened.Stock, "item.healing_draught").ShouldBe(30);   // 40
        Price(opened.Stock, "item.antidote").ShouldBe(23);          // 30 → 22.5, up
        Price(opened.Stock, "item.iron_blade").ShouldBe(525);       // 700
        Price(opened.Sell, "item.gel_glob").ShouldBe(5);            // 4
        Price(opened.Sell, "item.antidote").ShouldBe(11);           // 9 → 11.25, down
        Price(opened.Sell, "item.beetle_shell").ShouldBe(27);       // 22 → 27.5, down

        rig.Send(new ShopBuy(player, "item.antidote", 3));
        rig.Ticks(2);
        rig.Of<ItemRefused>().ShouldBeEmpty();
        rig.State(player).Currency.ShouldBe(100 - 3 * 23);
        rig.Changes(player, InventoryChanges.ShopBuy).ShouldHaveSingleItem().Currency.ShouldBe(31);   // the total it moved reaches the client

        var globs = rig.Give(player, "item.gel_glob", 4);
        rig.Send(new ShopSell(player, globs, 2));
        rig.Ticks(2);
        rig.Of<ItemRefused>().ShouldBeEmpty();
        rig.State(player).Currency.ShouldBe(31 + 2 * 5);
        rig.Changes(player, InventoryChanges.ShopSell).ShouldHaveSingleItem().Currency.ShouldBe(41);
    }

    [Theory]
    [InlineData(23, true)]    // exactly the discounted price
    [InlineData(22, false)]   // one short of it, though more than... nothing: the full price is 30
    public void What_a_buyer_can_afford_is_counted_with_the_discounted_price(long currency, bool bought)
    {
        var rig = new CostRig();
        var player = rig.Player(currency, null, (TaxBreak, 5));
        rig.Shop(player);

        rig.Send(new ShopBuy(player, "item.antidote", 1));
        rig.Ticks(2);

        rig.State(player).Currency.ShouldBe(bought ? 0 : currency);
        rig.Of<ItemRefused>().Select(r => r.Reason).ShouldBe(bought ? [] : [ItemReasons.CannotAfford]);
    }

    [Fact]
    public void A_neutral_player_is_shown_and_charged_the_content_prices_from_the_shared_lists()
    {
        var rig = new CostRig();
        var player = rig.Player(100);

        var opened = rig.Shop(player);

        rig.Shops.TryGet("shop.meadow_goods", out var shop).ShouldBeTrue();
        opened.Stock.ShouldBeSameAs(shop.Stock);            // nothing is built for a player without the stats
        opened.Sell.ShouldBeSameAs(rig.Shops.SellPrices);
        rig.Send(new ShopBuy(player, "item.healing_draught", 2));
        rig.Ticks(2);
        rig.State(player).Currency.ShouldBe(20);
    }

    [Fact]
    public void Past_the_bounds_the_stats_count_as_the_bounds_and_buying_never_gets_cheaper_than_selling()
    {
        var rig = new CostRig();
        var player = rig.Player(100, Sheet(buyMod: -500, sellMod: 500));

        var opened = rig.Shop(player);

        Price(opened.Stock, "item.healing_draught").ShouldBe(20);   // -50%, the bound
        Price(opened.Sell, "item.healing_draught").ShouldBe(18);    // +50%, the bound
        foreach (var row in opened.Stock)
        {
            var sell = opened.Sell.SingleOrDefault(s => s.Item == row.Item);
            if (sell is not null) row.Price.ShouldBeGreaterThanOrEqualTo(sell.Price, row.Item);
        }

        // Buying and selling back loses currency, with the best stats there can be.
        rig.Send(new ShopBuy(player, "item.healing_draught", 5));
        rig.Ticks(2);
        rig.State(player).Currency.ShouldBe(0);
        var entry = rig.State(player).Entries.Single(e => e.ItemId == "item.healing_draught").Id;
        rig.Send(new ShopSell(player, entry, 5));
        rig.Ticks(2);
        rig.Of<ItemRefused>().ShouldBeEmpty();
        rig.State(player).Currency.ShouldBe(90);
    }

    [Fact]
    public void A_surcharge_and_a_worse_sell_price_work_the_same_way()
    {
        var rig = new CostRig();
        var player = rig.Player(100, Sheet(buyMod: 12.5, sellMod: -25));

        var opened = rig.Shop(player);

        Price(opened.Stock, "item.healing_draught").ShouldBe(45);
        Price(opened.Sell, "item.antidote").ShouldBe(6);   // 9 → 6.75, down
        rig.Send(new ShopBuy(player, "item.healing_draught", 2));
        rig.Ticks(2);
        rig.State(player).Currency.ShouldBe(10);
    }

    [Fact]
    public void When_the_stat_changes_while_the_shop_is_open_the_prices_are_told_again_and_charged_at_once()
    {
        var rig = new CostRig();
        var player = rig.Player(100);
        rig.Shop(player);
        rig.Ticks(5);
        rig.Of<ShopOpened>().Count.ShouldBe(1);

        rig.Get(player).Stats!.Modifiers.Add("status:test", DerivedStats.ShopBuyMod, ModifierOp.Flat, -20);
        rig.Ticks(1);

        rig.Of<ShopOpened>().Count.ShouldBe(2);
        var again = rig.Of<ShopOpened>().Last();
        (again.Player, again.Npc, again.ShopId, again.MaxQuantity).ShouldBe((player, rig.Merchant, "shop.meadow_goods", 99));
        Price(again.Stock, "item.healing_draught").ShouldBe(32);
        again.Sell.ShouldBeSameAs(rig.Shops.SellPrices);

        rig.Get(player).Stats!.Modifiers.Add("status:other", DerivedStats.Atk, ModifierOp.Flat, 5);   // a change that moves no price: nothing is told
        rig.Ticks(3);
        rig.Of<ShopOpened>().Count.ShouldBe(2);

        rig.Get(player).Stats!.Modifiers.RemoveBySource("status:test");   // the buff ran out: the old prices, told and charged
        rig.Ticks(1);
        rig.Of<ShopOpened>().Count.ShouldBe(3);
        rig.Send(new ShopBuy(player, "item.healing_draught", 1));
        rig.Ticks(2);
        rig.State(player).Currency.ShouldBe(60);
    }

    [Fact]
    public void Shop_content_that_would_let_anyone_buy_below_the_sell_price_does_not_boot()
    {
        var db = Db;
        var items = db.Items.All.ToDictionary(i => i.Id, StringComparer.Ordinal);
        var cheap = new ShopDef { Id = "shop.t_cheap", Stock = [new ShopStockDef { ItemId = "item.healing_draught", Price = 30 }] };   // 15 at the bound, sold back for 18

        var error = Should.Throw<ArgumentException>(() => new ShopContent([cheap], items, Bounds, 2));
        error.Message.ShouldContain("shop.t_cheap");
        error.Message.ShouldContain("item.healing_draught");
        Should.NotThrow(() => new ShopContent([cheap with { Stock = [new ShopStockDef { ItemId = "item.healing_draught", Price = 36 }] }], items, Bounds, 2));
        Should.NotThrow(() => new ShopContent([cheap], items, new ShopBalanceDef(), 2));   // without the stats 30 is above 12, and the backstop does not look at all
        Should.Throw<ArgumentOutOfRangeException>(() => new ShopContent([], items, Bounds with { BuyModMin = -100 }, 2));
        Should.Throw<ArgumentOutOfRangeException>(() => new ShopContent([], items, Bounds with { SellModMax = ShopRules.MaxModPercent + 1 }, 2));
    }
}

/// <summary>
/// T-1009, part 3: the stats <c>item_power</c> and <c>item_cooldown_mod</c>. "Wholesale Master" as a passive: the consumables its bearer uses restore
/// half as much again and are ready in half the time.
/// </summary>
public class ItemEffectStatTests
{
    private const string Draught = "item.healing_draught";   // heal 80, cooldown 1000 ms
    private const string Tonic = "item.focus_tonic";         // restore_sp 40, cooldown 1000 ms
    private const string SecondWind = "skill.second_wind";

    private static EntityId Wounded(CostRig rig, StatSheet? sheet = null, params (string Skill, int Level)[] skills)
    {
        var player = rig.Player(0, sheet, skills);
        rig.Get(player).Vitals!.Hp = 100;
        rig.Get(player).Vitals!.Sp = 50;
        return player;
    }

    private static StatSheet Sheet(params (string Stat, double Value)[] stats)
    {
        var sheet = CostRig.Sheet();
        foreach (var (stat, value) in stats) sheet.Modifiers.Add("test", stat, ModifierOp.Flat, value);
        return sheet;
    }

    private static void Use(CostRig rig, EntityId player, long entry)
    {
        rig.Send(new UseItem(player, entry));
        rig.Ticks(3);
    }

    [Fact]
    public void Wholesale_Master_makes_potions_restore_half_as_much_again_and_ready_in_half_the_time()
    {
        var rig = new CostRig();
        var player = Wounded(rig, null, (WholesaleMaster, 1));
        var draught = rig.Give(player, Draught, 5);
        var tonic = rig.Give(player, Tonic, 5);
        rig.Clock.NowMilliseconds = 10_000;

        Use(rig, player, draught);
        Use(rig, player, tonic);

        rig.Of<HpRestored>().ShouldBe([new HpRestored(player, player, 120, 220)]);   // 80 × 1.5
        rig.Of<SpRestored>().ShouldBe([new SpRestored(player, player, 60, 110)]);    // 40 × 1.5
        rig.State(player).CooldownUntilMs[Draught].ShouldBe(10_500);                 // 1000 ms × 0.5
        rig.State(player).CooldownUntilMs[Tonic].ShouldBe(10_500);

        rig.Clock.NowMilliseconds = 10_499;
        Use(rig, player, draught);
        rig.Of<ItemRefused>().ShouldBe([new ItemRefused(player, MessageTypes.UseItem, ItemReasons.Cooldown, EntryId: draught)]);
        rig.Clock.NowMilliseconds = 10_500;
        Use(rig, player, draught);
        rig.Of<HpRestored>().Count.ShouldBe(2);
        rig.State(player).Entries.Single(e => e.ItemId == Draught).Quantity.ShouldBe(3);
    }

    [Fact]
    public void Without_the_stats_a_potion_is_what_its_item_says()
    {
        var rig = new CostRig();
        var player = Wounded(rig);
        var draught = rig.Give(player, Draught);
        rig.Clock.NowMilliseconds = 10_000;

        Use(rig, player, draught);

        rig.Of<HpRestored>().ShouldBe([new HpRestored(player, player, 80, 180)]);
        rig.State(player).CooldownUntilMs[Draught].ShouldBe(11_000);
    }

    [Theory]
    [InlineData(50, 0, 0, 120)]
    [InlineData(50, 10, 0, 132)]     // item_power first, then heal_power: 80 × 1.5 × 1.1
    [InlineData(50, 10, -50, 66)]    // then heal_taken
    [InlineData(12.5, 0, 0, 90)]
    [InlineData(1.9, 0, 0, 81)]      // 81.52: one flooring, at the end
    [InlineData(-25, 0, 0, 60)]
    [InlineData(-200, 0, 0, 0)]      // never below nothing
    public void Item_power_scales_a_consumables_heal_before_heal_power_and_heal_taken(double itemPower, double healPower, double healTaken, int restored)
    {
        var rig = new CostRig();
        var player = Wounded(rig, Sheet((DerivedStats.ItemPower, itemPower), (DerivedStats.HealPower, healPower), (DerivedStats.HealTaken, healTaken)));

        Use(rig, player, rig.Give(player, Draught));

        rig.Of<HpRestored>().ShouldHaveSingleItem().Amount.ShouldBe(restored);
    }

    [Fact]
    public void Item_power_does_not_touch_a_skills_heal()
    {
        var rig = new CostRig();
        var plain = Wounded(rig, null, (SecondWind, 1));
        var stocked = Wounded(rig, Sheet((DerivedStats.ItemPower, 300)), (SecondWind, 1));

        rig.Send(new UseSkill(plain, SecondWind, 1, null, null));
        rig.Send(new UseSkill(stocked, SecondWind, 1, null, null));
        rig.TickUntil(() => rig.Of<HpRestored>().Count == 2, what: "both second winds");

        var amounts = rig.Of<HpRestored>().ToDictionary(h => h.Target, h => h.Amount);
        amounts[plain].ShouldBeGreaterThan(0);
        amounts[stocked].ShouldBe(amounts[plain]);
    }

    [Theory]
    [InlineData(0, 1000)]
    [InlineData(-50, 500)]
    [InlineData(-33.3, 667)]     // 667.0: floored
    [InlineData(-75, 250)]       // the bound of the sample balance
    [InlineData(-500, 250)]      // past it: the bound, never no cooldown at all
    [InlineData(100, 2000)]
    [InlineData(300, 4000)]      // the upper bound
    [InlineData(9999, 4000)]
    public void An_item_cooldown_is_the_items_number_times_the_stat_within_its_bounds(double mod, long cooldownMs)
    {
        var rig = new CostRig();
        (rig.Balance.Inventory.ItemCooldownModMin, rig.Balance.Inventory.ItemCooldownModMax).ShouldBe((-75, 300));
        var player = Wounded(rig, Sheet((DerivedStats.ItemCooldownMod, mod)));
        var draught = rig.Give(player, Draught, 2);
        rig.Clock.NowMilliseconds = 50_000;

        Use(rig, player, draught);

        rig.State(player).CooldownUntilMs[Draught].ShouldBe(50_000 + cooldownMs);
        rig.Items.Rules.ItemCooldown(1000, mod).ShouldBe(cooldownMs);
        rig.Clock.NowMilliseconds = 50_000 + cooldownMs - 1;
        Use(rig, player, draught);
        rig.Of<ItemRefused>().ShouldHaveSingleItem().Reason.ShouldBe(ItemReasons.Cooldown);
        rig.Clock.NowMilliseconds = 50_000 + cooldownMs;
        Use(rig, player, draught);
        rig.Of<HpRestored>().Count.ShouldBe(2);
    }

    [Fact]
    public void An_item_without_a_cooldown_has_none_whatever_the_stat()
    {
        var rules = new CostRig().Items.Rules;

        rules.ItemCooldown(0, 300).ShouldBe(0);
        rules.ItemCooldown(-5, -50).ShouldBe(0);
        rules.ItemCooldown(1000, double.NaN).ShouldBe(1000);
    }
}
