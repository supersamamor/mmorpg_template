using Game.Server.Events;
using Game.Server.World.Combat;
using Game.Server.World.Dialogue;
using Game.Server.World.Quests;
using Game.Shared.Definitions;
using Game.Shared.Formulas;
using Game.Shared.Items;
using Game.Shared.Protocol;
using Game.Shared.Shop;
using Game.Shared.Stats;
using Game.Shared.Time;
using Game.Shared.Vocabulary;
using Game.Shared.World;

namespace Game.Server.World.Inventory;

/// <summary>
/// The server's inventory (ARCHITECTURE §6.8): picking up ground items, using consumables, equipping and unequipping, dropping items, socketing
/// cards, refining, the weight limit, and (T-603) buying from and selling to a shop. Owns <see cref="PickUp"/>, <see cref="UseItem"/>, <see cref="Equip"/>,
/// <see cref="Unequip"/>, <see cref="DropItem"/>, <see cref="InsertCard"/>, <see cref="RefineItem"/>, <see cref="ShopBuy"/> and <see cref="ShopSell"/>. Runs after combat, before the AOI.
/// </summary>
/// <remarks>
/// <para><b>Per tick</b>, in this order: the intents (in arrival order); pending pick-ups (in player id order); weight limits re-read from changed stat
/// sheets; dropped items whose lifetime is over. Every change goes through <see cref="InventoryRules"/>, which checks everything first, so an
/// operation applies fully or not at all within the tick; a refusal is an <see cref="ItemRefused"/> event and changes nothing.</para>
/// <para><b>What it sets on the player entity</b> for other systems to read (hard rule 7, no calls): the equipment modifiers on the stat sheet, each
/// with its source <c>equip:&lt;entry id&gt;</c>, evaluated with the entry's refine level, and each socketed card's with <c>card:&lt;entry id&gt;:&lt;socket&gt;</c>
/// (ARCHITECTURE §6.1); <see cref="Entity.Weapon"/> (combat's weapon inputs and range);
/// <see cref="Entity.Look"/> (what others see, the AOI); <see cref="Entity.Load"/> (combat stops regeneration and attacks); <see cref="Entity.Currency"/> (T-1009: combat's
/// check of a skill's <c>currency_cost</c>; the cost itself is taken here, on <see cref="Effects.SkillCostRequested"/>). Walks players to ground
/// items with <see cref="MoveTo"/> / <see cref="StopMove"/> and follows the movement events.</para>
/// <para><b>Shops (T-603).</b> <see cref="ShopBuy"/> and <see cref="ShopSell"/> work only while the player's <c>shop</c> service is open (<see cref="Entity.OpenService"/>,
/// <see cref="Entity.OpenShopId"/>) and its NPC is within <c>dialogue.talk_range</c>. A buy is refused unless the item is in the open shop's stock, the quantity is from 1 to
/// <c>shop.max_buy_quantity</c>, the total (price × quantity, guarded against overflow) is affordable and the bag takes the items; a sell unless the entry is carried (not worn),
/// its item is not a quest item and has a sell price, and the sale fits the currency. The price is the server's: the shop's own, else the item's <c>buy_price</c>; a sale pays the
/// item's <c>sell_price</c>; each through the player's <c>shop_buy_mod</c> / <c>shop_sell_mod</c> within their bounds (T-1009, <see cref="ShopRules.BuyPrice"/> rounds up,
/// <see cref="ShopRules.SellPrice"/> down), read when the purchase or sale is priced. Every check runs before anything changes, and the last one that can fail (the bag's) is the add or remove itself, which changes nothing when it
/// refuses; so the items and the currency move together or not at all, in one <see cref="InventoryChanged"/>. Opening a shop is answered with <see cref="ShopOpened"/> (its priced stock).</para>
/// <para><b>Time:</b> ground items use the instance's simulated time, like combat's drops; cooldowns use the injected server clock, so they hold
/// across maps. <b>Randomness:</b> a refine draws one value from the instance's seeded random source.</para>
/// <para><b>The risk mode's pouch (T-1023, ARCHITECTURE §6.17)</b> is in <c>InventorySystem.Pouch.cs</c>: a monster's drop picked up with a mode on, and pouch loot
/// always, goes to <see cref="RiskModes.RiskState.Pouch"/> instead of the bag; a pouch whose owner stands alive in a safe zone is moved to the bag.</para>
/// <para><b>Vending stalls (T-1024, ARCHITECTURE §6.18)</b> are in <c>InventorySystem.Stall.cs</c>: <see cref="Vending.OpenStall"/>, <see cref="Vending.CloseStall"/>,
/// <see cref="Vending.ViewStall"/>, <see cref="Vending.BuyFromStall"/> and <see cref="Vending.StallOwnerPresence"/>. A listed item stays in its seller's bag until it is sold;
/// while a stall is open every other bag intent of its owner is refused (<c>stall_open</c>); a sale is one step on one tick for both characters.</para>
/// <para><b>Refining through a skill (T-1022).</b> While the open <c>refine</c> service is the player's own skill's (<see cref="Entity.ServiceBySkill"/>), a refine's chance is the
/// step's plus the player's <c>refine_bonus</c> within <c>refine.yaml</c> <c>skill_bonus_cap</c> (<see cref="InventoryRules.SuccessPercent"/>), and a success stamps the entry
/// with <see cref="Entity.CrafterId"/>. Everything else is the NPC's refine: the same checks, material, failure outcomes and single roll.</para>
/// </remarks>
public sealed partial class InventorySystem : ITickSystem, Reload.IContentReloadable
{
    private static readonly IReadOnlyCollection<Type> Owned =
        [typeof(PickUp), typeof(UseItem), typeof(Equip), typeof(Unequip), typeof(DropItem), typeof(InsertCard), typeof(RefineItem), typeof(ShopBuy), typeof(ShopSell), typeof(Admin.StaffItemChange), typeof(Guild.GuildFoundingPayment), typeof(Guild.GuildStorageTransfer), typeof(Storage.StorageTransfer),
         typeof(Vending.OpenStall), typeof(Vending.CloseStall), typeof(Vending.ViewStall), typeof(Vending.BuyFromStall), typeof(Vending.StallOwnerPresence),   // T-1024
         typeof(Admin.StaffStallClose)];   // T-1050
    private static readonly int WeightLimitStat = StatIndex.IndexOf(DerivedStats.WeightLimit);
    private static readonly int ShopBuyModStat = StatIndex.IndexOf(DerivedStats.ShopBuyMod);
    private static readonly int RefineBonusStat = StatIndex.IndexOf(DerivedStats.RefineBonus);
    private static readonly int ShopSellModStat = StatIndex.IndexOf(DerivedStats.ShopSellMod);
    private static readonly int ItemCooldownModStat = StatIndex.IndexOf(DerivedStats.ItemCooldownMod);
    private const int PickupGraceTicks = 3;   // a pick-up whose walk never started within this many ticks has no way there

    private InventoryContent _content;
    private InventoryRules _rules;
    private readonly IInventoryStore _store;
    private readonly IClock _clock;
    private readonly IPlayerProgressionStore? _progressions;
    private ShopContent? _shops;
    private readonly List<ServiceOpened> _shopOpenings = new();   // shop services opened since the last tick: answered with the priced stock
    private readonly Func<long> _newId;
    private readonly Dictionary<long, Holder> _holders = new();
    private readonly List<long> _jobChanged = new();   // players whose job changed since the last tick: worn gear their new job cannot use comes off (row 219)
    private readonly List<Pending> _pending = new();                    // sorted by player id
    private readonly Queue<(EntityId Id, GroundItem Item)> _dropped = new();
    private List<DialogueItemsRequested> _dialogueItems = new();   // a choice's item actions, applied next tick (T-601)
    private List<DialogueItemsRequested> _dialogueItemsRunning = new();
    private List<QuestItemsRequested> _questItems = new();          // a quest step's turn-in, applied next tick (T-602)
    private List<QuestItemsRequested> _questItemsRunning = new();
    private readonly List<CurrencyRewardRequested> _currencyRewards = new();   // T-1021: a cleared dungeon's reward, added next tick
    private readonly List<Trade.TradeSwapRequested> _swaps = new();   // trades both sides confirmed last tick (T-903)
    private readonly List<Effects.SkillCostRequested> _skillCosts = new();   // currency costs of skills whose cast ended since the last tick (T-1009)
    private readonly InventoryDelta _otherDelta = new();
    private readonly InventoryDelta _delta = new();
    private readonly FormulaContext _equipContext = new();
    private List<Holder>? _stallsToKeep;
    private MapInstance? _instance;
    private long _tick;
    private long _nowMs;

    /// <summary>Creates the inventory system for one instance; <paramref name="store"/> is shared by every instance, <paramref name="clock"/> times cooldowns.</summary>
    public InventorySystem(InventoryContent content, IInventoryStore store, IClock clock, IPlayerProgressionStore? progressions = null, ShopContent? shops = null)
    {
        _progressions = progressions;
        _shops = shops;
        _content = content ?? throw new ArgumentNullException(nameof(content));
        _rules = content.Rules;
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _newId = store.NextEntryId;
    }

    /// <summary>
    /// T-801: the new items, inventory numbers and shops. The players left the map before this (their holders and pending pick-ups went with them) and
    /// come back after it, when their worn items' modifiers go on their new sheets. Item and quest turn-ins in flight run on with the new rules.
    /// </summary>
    public void Reload(Reload.ServerContent next)
    {
        _content = next.Items;
        _rules = _content.Rules;
        if (_shops is not null) _shops = next.Shops;
    }

    /// <inheritdoc />
    public string Name => "inventory";

    /// <inheritdoc />
    public IReadOnlyCollection<Type> IntentTypes => Owned;

    /// <summary>Players whose inventory this instance tracks.</summary>
    public int HolderCount => _holders.Count;

    /// <summary>Pick-ups waiting for their player to walk into range.</summary>
    public int PendingPickups => _pending.Count;

    /// <summary>The source id of an equipped entry's stat modifiers.</summary>
    public static string SourceOf(long entryId) => "equip:" + entryId.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The source id of the modifiers of the card in socket <paramref name="socket"/> (0-based) of an equipped entry: <c>card:&lt;entry id&gt;:&lt;socket&gt;</c>.</summary>
    public static string CardSourceOf(long entryId, int socket) =>
        "card:" + entryId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + socket.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <inheritdoc />
    public void Tick(TickContext context)
    {
        if (!ReferenceEquals(_instance, context.Instance)) Setup(context);
        _tick = context.TickNumber;
        _nowMs = context.SimTimeMs;

        AnnounceShops(context);
        RunSwaps(context);
        RunSkillCosts(context);
        RunStallNews(context);   // T-1024
        var intents = context.Intents;
        for (var i = 0; i < intents.Count; i++)
        {
            if (!_instance!.TryGetEntity(intents[i].Entity, out var entity) || !_holders.TryGetValue(entity.Id.Value, out var holder))
            {
                if (intents[i] is Admin.StaffItemChange lost && lost.TryStart()) lost.Complete(Admin.AdminStepResult.Refused(AdminErrors.UnknownTarget));   // T-806: say so at once
                if (intents[i] is Admin.StaffStallClose missing && missing.TryStart()) missing.Complete(Admin.AdminStepResult.Refused(AdminErrors.UnknownTarget));   // T-1050
                if (intents[i] is Guild.GuildFoundingPayment gone && gone.TryStart()) gone.Refuse(GuildReasons.Unavailable);   // T-904
                if (intents[i] is Guild.GuildStorageTransfer away && away.TryStart()) away.Refuse(GuildReasons.Unavailable);   // T-905
                if (intents[i] is Storage.StorageTransfer left && left.TryStart()) left.Refuse(StorageReasons.ServiceRequired);   // T-818: not here, so not at the NPC
                continue;
            }
            if (HeldByStall(context, holder, intents[i])) continue;   // T-1024: an open stall holds its owner's bag
            switch (intents[i])
            {
                case Vending.OpenStall open: OpenStallFor(context, holder, open); break;
                case Vending.CloseStall: CloseStallFor(context, holder); break;
                case Vending.ViewStall view: ShowStall(context, holder, view); break;
                case Vending.BuyFromStall buy: BuyAtStall(context, holder, buy); break;
                case Vending.StallOwnerPresence presence: SetStallPresence(context, holder, presence.Away); break;
                case Admin.StaffStallClose staffClose: StaffCloseStall(context, holder, staffClose); break;   // T-1050
                case Admin.StaffItemChange staff: StaffChange(context, holder, staff); break;
                case PickUp pick: StartPickup(context, holder, pick.Target); break;
                case UseItem use: Use(context, holder, use.EntryId); break;
                case Equip equip: PutOn(context, holder, equip.EntryId, equip.Slot); break;
                case Unequip off: TakeOff(context, holder, off.Slot); break;
                case DropItem drop: Drop(context, holder, drop.EntryId, drop.Quantity); break;
                case InsertCard card: Socket(context, holder, card.EntryId, card.CardEntryId); break;
                case RefineItem refine: TryRefine(context, holder, refine.EntryId); break;
                case ShopBuy buy: BuyFromShop(context, holder, buy.ItemId, buy.Quantity); break;
                case ShopSell sell: SellToShop(context, holder, sell.EntryId, sell.Quantity); break;
                case Guild.GuildFoundingPayment pay: PayFounding(context, holder, pay); break;
                case Guild.GuildStorageTransfer transfer: MoveStorage(context, holder, transfer); break;
                case Storage.StorageTransfer personal: MovePersonalStorage(context, holder, personal); break;
            }
        }
        UnequipForNewJob(context);
        RunDialogueItems(context);
        RunQuestItems(context);
        RunCurrencyRewards(context);
        RunPickups(context);
        foreach (var holder in _holders.Values)
        {
            SyncLimit(context, holder, publish: true);
            SyncShopPrices(context, holder);
            if (holder.Entity.Risk is { Pouch.Count: > 0 } risk) BankPouch(context, holder, risk);   // T-1023
            if (holder.Entity.Stall is { Open: true } stall) (_stallsToKeep ??= new()).Add(holder);       // T-1024: ending one changes nothing of this loop's
        }
        if (_stallsToKeep is { Count: > 0 })
        {
            foreach (var holder in _stallsToKeep)
                if (holder.Entity.Stall is { Open: true } stall) KeepStall(context, holder, stall);
            _stallsToKeep.Clear();
        }
        ExpireDropped(context);
        if (_stallBoardDirty) PublishStallBoard();   // T-1050: what staff list, as this tick left it
    }

    // ---- setup and tracking --------------------------------------------------------------------------------------------------------------

    private void Setup(TickContext context)
    {
        _instance = context.Instance;
        _equipContext[FormulaVariables.Refine] = 0;   // set to each entry's refine level before its modifiers are evaluated
        var events = _instance.Events;
        events.Subscribe<EntityEnteredMap>(e =>
        {
            if (_instance.TryGetEntity(e.Entity, out var entity)) Track(entity);
        });
        events.Subscribe<EntityLeftMap>(OnLeft);
        events.Subscribe<PlayerProgressed>(e =>
        {
            if (e.Change is Game.Shared.Progression.JobChanged && !_jobChanged.Contains(e.Player.Value)) _jobChanged.Add(e.Player.Value);
        });
        events.Subscribe<MovementStarted>(OnMovementStarted);
        events.Subscribe<MovementStopped>(OnMovementStopped);
        events.Subscribe<MoveRejected>(OnMoveRejected);
        events.Subscribe<DialogueItemsRequested>(e => _dialogueItems.Add(e));
        events.Subscribe<QuestItemsRequested>(e => _questItems.Add(e));
        events.Subscribe<CurrencyRewardRequested>(e => _currencyRewards.Add(e));
        events.Subscribe<Trade.TradeSwapRequested>(e => _swaps.Add(e));
        events.Subscribe<Effects.SkillCostRequested>(e => _skillCosts.Add(e));
        events.Subscribe<ServiceOpened>(e =>
        {
            if (e.ShopId is not null && string.Equals(e.Service, ServiceIds.Shop, StringComparison.Ordinal)) _shopOpenings.Add(e);
        });
        foreach (var entity in _instance.Entities) Track(entity);
        // T-1024: a player's own stall for the gateway's fresh views, answered on this instance's tick.
        _instance.Stalls.Source = id => _holders.TryGetValue(id.Value, out var holder) ? SnapshotOf(holder.Entity.Stall) : null;
    }

    /// <summary>
    /// Starts tracking a player with stats: its inventory from the store (a new character gets <c>new_character.start_items</c>), its equipment
    /// modifiers on the sheet (once: they travel with the sheet across warps), its weapon, look and weight state.
    /// </summary>
    private void Track(Entity entity)
    {
        if (entity.Kind != EntityKind.Player || entity.Stats is not { } sheet || _holders.ContainsKey(entity.Id.Value)) return;
        var state = _store.GetOrCreate(entity.Id, () => new InventoryState(), out var created);
        var holder = new Holder(entity, state);
        _holders.Add(entity.Id.Value, holder);
        _rules.Refresh(state);
        SyncLimit(null, holder, publish: false);
        if (created) GiveStartItems(holder);
        foreach (var entry in state.Entries)
            if (entry.Slot is not null && !sheet.Modifiers.HasSource(SourceOf(entry.Id))) Apply(sheet, entry);
        Refresh(holder);
        SyncLimit(null, holder, publish: false);
        TrackStall(entity);   // T-1024: proceeds to collect, or the news of how its stall ended
    }

    private void GiveStartItems(Holder holder)
    {
        foreach (var start in _content.Balance.NewCharacter.StartItems)
        {
            _delta.Clear();
            var reason = _rules.TryAdd(holder.State, start.ItemId, start.Quantity, int.MaxValue, _newId, _delta);
            if (reason is not null)
            {
                _instance!.Log.Warn($"[{_instance.MapId}] start item {start.ItemId} x{start.Quantity} not given to {holder.Entity.Id}: {reason}.");
                continue;
            }
            if (!start.Equipped) continue;
            foreach (var entry in _delta.Upserted.ToArray())
            {
                if (!string.Equals(entry.ItemId, start.ItemId, StringComparison.Ordinal)) continue;
                _delta.Clear();
                var why = _rules.PlanEquip(holder.State, entry.Id, null, WearerOf(holder.Entity), out var plan);
                if (why is not null)
                {
                    _instance!.Log.Warn($"[{_instance.MapId}] start item {start.ItemId} not equipped on {holder.Entity.Id}: {why}.");
                    continue;
                }
                foreach (var off in plan!.Displaced) Remove(holder.Entity.Stats!, off);
                _rules.ApplyEquip(holder.State, plan, _delta);
            }
        }
        _delta.Clear();
    }

    /// <summary>
    /// ADR-002 row 219: after a job change, every worn item the new job cannot use (a weapon type it lacks, a <c>job_ids</c> list without it) goes back to the bag,
    /// like a player taking it off (the usual <see cref="ItemUnequipped"/> and inventory update). The level is not rechecked: a job change never lowers it.
    /// </summary>
    private void UnequipForNewJob(TickContext context)
    {
        if (_jobChanged.Count == 0) return;
        for (var i = 0; i < _jobChanged.Count; i++)
        {
            if (!_holders.TryGetValue(_jobChanged[i], out var holder)) continue;
            var wearer = WearerOf(holder.Entity);
            foreach (var entry in holder.State.Entries.Where(e => e.Slot is not null).ToArray())
                if (_content.TryGetItem(entry.ItemId, out var item) && _rules.JobCannotUse(item, wearer)) TakeOff(context, holder, entry.Slot!);
        }
        _jobChanged.Clear();
    }

    private void OnLeft(EntityLeftMap e)
    {
        if (_instance!.TryGetEntity(e.Entity, out _)) return;   // a same-map warp leaves and comes back at once
        if (!_holders.Remove(e.Entity.Value, out var gone)) return;
        LeaveStall(gone.Entity);   // T-1024: its stall is over; the items never left its bag
        var index = FindPending(e.Entity.Value);
        if (index >= 0) _pending.RemoveAt(index);
        if (_instance.World.LocationOf(e.Entity) is null) _store.Release(e.Entity);
    }

    // ---- use -----------------------------------------------------------------------------------------------------------------------------

    private void Use(TickContext context, Holder holder, long entryId)
    {
        var state = holder.State;
        var reason = _rules.CanUse(state, entryId, _clock.NowMilliseconds, out var entry, out var item);
        if (reason is null && entry!.Slot is not null) reason = ItemReasons.ItemEquipped;
        var free = false;
        if (reason is null) reason = CheckReset(holder.Entity, item!, out free);
        if (reason is not null)
        {
            Refuse(context, holder, MessageTypes.UseItem, reason, entryId: entryId);
            return;
        }
        // The effects are combat's: it runs the consumable's effects through the effect runner on its next tick, on ItemUsed (T-501).
        _delta.Clear();
        _rules.ApplyUse(state, entry!, item!, _clock.NowMilliseconds, _delta, free, holder.Entity.Stats?.Get(ItemCooldownModStat) ?? 0);   // the user's item_cooldown_mod (T-1009)
        context.Publish(new ItemUsed(holder.Entity.Id, item!.Id, item.Consumable!.Consumed && !free));
        Changed(context, holder, InventoryChanges.Used, item.Id);
    }

    /// <summary>
    /// The reset rules (T-503, <c>progression.reset</c>) for an item whose consumable effects include <c>reset_stats</c> or <c>reset_skills</c>, checked
    /// before anything is used up: refused while dead or in combat when the balance says so, and when it would change nothing. <paramref name="free"/>
    /// is true below <c>free_below_base_level</c>: the reset happens and the item is kept. Null reason for any other item.
    /// </summary>
    private string? CheckReset(Entity player, ItemDef item, out bool free)
    {
        free = false;
        var stats = false;
        var skills = false;
        foreach (var effect in item.Consumable!.Effects)
        {
            if (effect is ResetStatsEffect) stats = true;
            else if (effect is ResetSkillsEffect) skills = true;
        }
        if (!stats && !skills) return null;
        var rules = _content.Balance.Progression.Reset;
        if (rules.RefuseWhenDead && player.Dead) return ItemReasons.ResetDead;
        if (rules.RefuseInCombat && _nowMs < player.InCombatUntilMs) return ItemReasons.ResetInCombat;
        if (_progressions is null || !_progressions.TryGet(player.Id, out var state)) return null;
        var start = _content.Balance.Progression.StartingStatValue;
        var anything = false;
        if (stats) foreach (var value in state.Stats.Values) anything |= value > start;
        if (skills) anything |= state.Skills.Count > 0;
        if (!anything) return ItemReasons.NothingToReset;
        free = state.BaseLevel < rules.FreeBelowBaseLevel;
        return null;
    }

    // ---- equip ---------------------------------------------------------------------------------------------------------------------------

    private void PutOn(TickContext context, Holder holder, long entryId, string? slot)
    {
        var reason = _rules.PlanEquip(holder.State, entryId, slot, WearerOf(holder.Entity), out var plan);
        if (reason is not null)
        {
            Refuse(context, holder, MessageTypes.Equip, reason, entryId: entryId, slot: slot);
            return;
        }
        var sheet = holder.Entity.Stats!;
        _delta.Clear();
        var was = plan!.Entry.Slot;
        _rules.ApplyEquip(holder.State, plan, _delta);
        foreach (var off in _delta.TakenOff)
        {
            Remove(sheet, off);
            context.Publish(new ItemUnequipped(holder.Entity.Id, off.ItemId, off.Id, plan.Displaced.First(d => d.Id == off.Id).Slot!));
        }
        if (was is null || !sheet.Modifiers.HasSource(SourceOf(plan.Entry.Id))) Apply(sheet, plan.Entry);
        context.Publish(new ItemEquipped(holder.Entity.Id, plan.Item.Id, plan.Entry.Id, plan.Slot));
        Refresh(holder);
        Changed(context, holder, InventoryChanges.Equipped, plan.Item.Id);
    }

    private void TakeOff(TickContext context, Holder holder, string slot)
    {
        _delta.Clear();
        var reason = _rules.TryUnequip(holder.State, slot, _delta);
        if (reason is not null)
        {
            Refuse(context, holder, MessageTypes.Unequip, reason, slot: slot);
            return;
        }
        var off = _delta.TakenOff[0];
        Remove(holder.Entity.Stats!, off);
        context.Publish(new ItemUnequipped(holder.Entity.Id, off.ItemId, off.Id, slot));
        Refresh(holder);
        Changed(context, holder, InventoryChanges.Unequipped, off.ItemId);
    }

    /// <summary>
    /// The worn entry's equipment modifiers onto the sheet with its source, and each socketed card's with its own (<see cref="CardSourceOf"/>).
    /// Values are evaluated once, with <c>refine</c> = the entry's refine level (an item's modifiers may use it, e.g. armour DEF).
    /// </summary>
    private void Apply(StatSheet sheet, InventoryEntry entry)
    {
        if (!_content.TryGetItem(entry.ItemId, out var item)) return;
        _equipContext[FormulaVariables.Refine] = entry.Refine;
        sheet.Modifiers.AddRange(SourceOf(entry.Id), _content.Modifiers(item), _equipContext);
        for (var i = 0; i < entry.Cards.Count; i++)
            if (_content.TryGetItem(entry.Cards[i], out var card)) sheet.Modifiers.AddRange(CardSourceOf(entry.Id, i), _content.Modifiers(card), _equipContext);
        _equipContext[FormulaVariables.Refine] = 0;
    }

    /// <summary>Takes exactly what <see cref="Apply"/> put on for <paramref name="entry"/> off the sheet: its equipment source and every card source.</summary>
    private static void Remove(StatSheet sheet, InventoryEntry entry)
    {
        sheet.Modifiers.RemoveBySource(SourceOf(entry.Id));
        for (var i = 0; i < entry.Cards.Count; i++) sheet.Modifiers.RemoveBySource(CardSourceOf(entry.Id, i));
    }

    // ---- cards and refining --------------------------------------------------------------------------------------------------------------

    private void Socket(TickContext context, Holder holder, long entryId, long cardEntryId)
    {
        var reason = _rules.PlanInsertCard(holder.State, cardEntryId, entryId, out var plan);
        if (reason is not null)
        {
            Refuse(context, holder, MessageTypes.InsertCard, reason, entryId: entryId);
            return;
        }
        _delta.Clear();
        _rules.ApplyInsertCard(holder.State, plan!, _delta);
        if (plan!.Target.Slot is not null && holder.Entity.Stats is { } sheet && _content.TryGetItem(plan.CardItem.Id, out var card))
        {
            // Worn: the new card counts at once, with its own source; the equipment's own modifiers do not change.
            _equipContext[FormulaVariables.Refine] = plan.Target.Refine;
            sheet.Modifiers.AddRange(CardSourceOf(plan.Target.Id, plan.Socket), _content.Modifiers(card), _equipContext);
            _equipContext[FormulaVariables.Refine] = 0;
        }
        context.Publish(new CardInserted(holder.Entity.Id, plan.Target.Id, plan.TargetItem.Id, plan.CardItem.Id, plan.Socket));
        Changed(context, holder, InventoryChanges.CardInserted, plan.TargetItem.Id);
    }

    private void TryRefine(TickContext context, Holder holder, long entryId)
    {
        var state = holder.State;
        if (_content.Balance.Dialogue.RefineNeedsService && !string.Equals(holder.Entity.OpenService, ServiceIds.Refine, StringComparison.Ordinal))
        {
            Refuse(context, holder, MessageTypes.Refine, ItemReasons.ServiceRequired, entryId: entryId);
            return;
        }
        var reason = _rules.PlanRefine(state, entryId, out var plan);
        if (reason is not null)
        {
            Refuse(context, holder, MessageTypes.Refine, reason, entryId: entryId);
            return;
        }
        var worn = plan!.Entry.Slot is not null;
        var sheet = holder.Entity.Stats!;
        _delta.Clear();
        // T-1022: a service the player's own skill opened counts its refine_bonus and stamps the item; an NPC's (or none, when no service is needed) does neither.
        var bySkill = holder.Entity.ServiceBySkill && string.Equals(holder.Entity.OpenService, ServiceIds.Refine, StringComparison.Ordinal)
            ? new SkillRefine(sheet.GetInt(RefineBonusStat), holder.Entity.CrafterId)
            : null;
        var result = _rules.ApplyRefine(state, plan, context.Random, _delta, bySkill);
        var now = state.Find(plan.Entry.Id);
        if (worn)
        {
            // Re-evaluated with the new level (or gone with the item when it broke).
            Remove(sheet, plan.Entry);
            if (now is not null) Apply(sheet, now);
            Refresh(holder);
        }
        Changed(context, holder, InventoryChanges.Refined, plan.Item.Id);
        context.Publish(new ItemRefined(holder.Entity.Id, plan.Entry.Id, plan.Item.Id, result, now?.Refine ?? plan.Entry.Refine));
    }

    private Wearer WearerOf(Entity player) =>
        new(player.Stats?.Base.BaseLevel ?? 1, player.DefinitionId ?? string.Empty, _content.WeaponTypesOf(player.DefinitionId));

    /// <summary>Re-reads the weapon and the look from what is worn; a look equal to the last keeps its object (the AOI compares references).</summary>
    private void Refresh(Holder holder)
    {
        var state = holder.State;
        var entity = holder.Entity;
        EquippedWeapon? weapon = null;
        var worn = new List<string>();
        foreach (var slot in EquipSlots.All.Ordered)
        {
            if (state.InSlot(slot) is not { } entry || !_content.TryGetItem(entry.ItemId, out var item) || item.Equip is not { } equip) continue;
            if (string.Equals(slot, EquipSlots.Weapon, StringComparison.Ordinal) && equip.WeaponType is { } type)
                weapon = new EquippedWeapon(item.Id, type, equip.WeaponAtk, entry.Refine, Math.Max(1, equip.AttackRange), equip.Element);
            if (equip.VisualAssetKey is not null) worn.Add(item.Id);
        }
        entity.Weapon = weapon;
        var look = new WornLook(weapon?.WeaponType ?? WeaponTypes.Unarmed, worn);
        if (!look.Equals(entity.Look)) entity.Look = look;
    }

    // ---- drop ----------------------------------------------------------------------------------------------------------------------------

    private void Drop(TickContext context, Holder holder, long entryId, int quantity)
    {
        var state = holder.State;
        var player = holder.Entity;
        var reason = _rules.CanRemove(state, entryId, quantity, out var entry);
        if (reason is not null)
        {
            Refuse(context, holder, MessageTypes.DropItem, reason, entryId: entryId);
            return;
        }
        var equipment = _content.TryGetItem(entry!.ItemId, out var item) && item.Kind == ItemKind.Equip;
        _delta.Clear();
        _rules.TryRemove(state, entryId, quantity, _delta);
        var ground = new GroundItem(entry.ItemId, quantity, player.Id, null, _nowMs, _nowMs, _nowMs + _content.Balance.Inventory.DroppedLifetimeMs,
            equipment ? entry.Id : 0, equipment && entry.Cards.Count > 0 ? entry.Cards : null, equipment ? entry.Refine : 0, equipment ? entry.Crafter : null)
        {
            Source = player.Save?.PutDown(),   // T-702: this save goes before that of whoever picks it up
        };
        var id = context.Spawn(EntityKind.Item, player.Cell, Directions.S, e =>
        {
            e.DefinitionId = ground.ItemId;
            e.GroundItem = ground;
        });
        _dropped.Enqueue((id, ground));
        context.Publish(new ItemDiscarded(player.Id, id, ground.ItemId, quantity, player.Cell, ground.ExpiresAtMs));
        Changed(context, holder, InventoryChanges.Dropped, entry.ItemId);
    }

    /// <summary>Despawns items players dropped whose lifetime is over (one lifetime for all, so the queue is in expiry order).</summary>
    private void ExpireDropped(TickContext context)
    {
        while (_dropped.Count > 0 && _dropped.Peek().Item.ExpiresAtMs <= _nowMs)
        {
            var (id, item) = _dropped.Dequeue();
            if (!_instance!.TryGetEntity(id, out var entity) || !ReferenceEquals(entity.GroundItem, item)) continue;   // picked up meanwhile
            context.Despawn(id);
            context.Publish(new ItemExpired(id, item.ItemId, item.Quantity, entity.Cell));
        }
    }

    // ---- pick up -------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The item actions of dialogue choices raised last tick (T-601): each is one all-or-nothing exchange (<see cref="InventoryRules.TryExchange"/>), answered with
    /// <see cref="DialogueItemsResolved"/>. A player who left meanwhile gets nothing and no answer.
    /// </summary>
    private void RunDialogueItems(TickContext context)
    {
        if (_dialogueItems.Count == 0) return;
        (_dialogueItems, _dialogueItemsRunning) = (_dialogueItemsRunning, _dialogueItems);
        foreach (var request in _dialogueItemsRunning)
        {
            if (!_holders.TryGetValue(request.Player.Value, out var holder)) continue;
            var takes = request.Takes.Select(t => new KeyValuePair<string, int>(t.ItemId, t.Quantity)).ToList();
            var gives = request.Gives.Select(g => new KeyValuePair<string, int>(g.ItemId, g.Quantity)).ToList();
            // T-818: a service's fee comes first (the exchange changes nothing when it refuses, and nothing has changed yet when the fee does).
            var reason = request.Currency > holder.State.Currency ? DialogueReasons.CannotAfford : null;
            reason ??= _rules.TryExchange(holder.State, takes, gives, holder.State.WeightLimit, _newId, _delta);
            if (reason is null)
            {
                holder.State.Currency -= request.Currency;
                Changed(context, holder, InventoryChanges.Exchanged, null);
            }
            context.Publish(new DialogueItemsResolved(request.Player, request.Token, reason));
        }
        _dialogueItemsRunning.Clear();
    }

    /// <summary>
    /// Quest turn-ins raised last tick (T-602): each takes the step's consumed items, gives the item rewards and adds the currency as one all-or-nothing transaction
    /// (<see cref="InventoryRules.TryExchange"/>, then the currency, which cannot fail), answered with <see cref="QuestItemsResolved"/>. Refused (<c>missing_item</c>,
    /// <c>inventory_full</c>, <c>too_heavy</c>): nothing changed and the quest waits. A player who left meanwhile gets no answer (its quests ask again on arrival).
    /// </summary>
    private void RunQuestItems(TickContext context)
    {
        if (_questItems.Count == 0) return;
        (_questItems, _questItemsRunning) = (_questItemsRunning, _questItems);
        foreach (var request in _questItemsRunning)
        {
            if (!_holders.TryGetValue(request.Player.Value, out var holder)) continue;
            if (holder.State.SettledTurnIns.Contains(request.Token))
            {
                context.Publish(new QuestItemsResolved(request.Player, request.Token, null));   // asked twice: it is paid once (T-702)
                continue;
            }
            var takes = request.Takes.Select(t => new KeyValuePair<string, int>(t.ItemId, t.Quantity)).ToList();
            var gives = request.Gives.Select(g => new KeyValuePair<string, int>(g.ItemId, g.Quantity)).ToList();
            var reason = _rules.TryExchange(holder.State, takes, gives, holder.State.WeightLimit, _newId, _delta);
            if (reason is null)
            {
                Settle(request.Player, holder.State, request.Token);
                if (request.Currency > 0) holder.State.Currency = long.MaxValue - holder.State.Currency < request.Currency ? long.MaxValue : holder.State.Currency + request.Currency;
                Changed(context, holder, InventoryChanges.Quest, null);
            }
            context.Publish(new QuestItemsResolved(request.Player, request.Token, reason));
        }
        _questItemsRunning.Clear();
    }

    /// <summary>
    /// T-1021: the currency rewards raised last tick (a cleared dungeon's): added to the bag of each player still on the instance, stopping at the largest
    /// amount a bag holds, and told as one <c>reward</c> change.
    /// </summary>
    private void RunCurrencyRewards(TickContext context)
    {
        if (_currencyRewards.Count == 0) return;
        for (var i = 0; i < _currencyRewards.Count; i++)
        {
            var request = _currencyRewards[i];
            if (request.Amount <= 0 || !_holders.TryGetValue(request.Player.Value, out var holder)) continue;
            holder.State.Currency = long.MaxValue - holder.State.Currency < request.Amount ? long.MaxValue : holder.State.Currency + request.Amount;
            _delta.Clear();
            Changed(context, holder, InventoryChanges.Reward, null);
        }
        _currencyRewards.Clear();
    }

    /// <summary>Remembers that the turn-in is paid, in the step that pays it (T-702), and forgets those whose quests have gone on.</summary>
    private void Settle(EntityId player, InventoryState bag, long token)
    {
        if (_progressions is not null && bag.SettledTurnIns.Count > 0 && _progressions.TryGet(player, out var state))
            bag.SettledTurnIns.RemoveWhere(paid => !state.HoldsTurnIn(paid));   // T-1016: a track's claim being paid holds its number too
        bag.SettledTurnIns.Add(token);
    }

    // ---- trade (T-903) -------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The swaps both sides of a trade confirmed last tick, before any intent of this tick, each in one step for both characters (hard rule 10): <see cref="TradeRules.TrySwap"/> checks
    /// again that each side carries exactly what it offered and that the receiving side has room, weight and currency to spare, then moves all of it or nothing. A side that left or
    /// whose save was lost meanwhile refuses it (<c>left</c>). Done: each side gets one <c>traded</c> change; their saves are linked both ways (T-702), so they land in one
    /// transaction or not at all; <see cref="Trade.ItemsTraded"/> says what moved. Every request is answered with <see cref="Trade.TradeSwapResolved"/>.
    /// </summary>
    private void RunSwaps(TickContext context)
    {
        if (_swaps.Count == 0) return;
        foreach (var swap in _swaps)
        {
            if (!_holders.TryGetValue(swap.A.Value, out var a) || !_holders.TryGetValue(swap.B.Value, out var b) || a.Entity.Save is { IsLost: true } || b.Entity.Save is { IsLost: true })
            {
                context.Publish(new Trade.TradeSwapResolved(swap.Trade, TradeEnds.Left, _holders.ContainsKey(swap.A.Value) ? TradeSide.B : TradeSide.A));
                continue;
            }
            SyncLimit(null, a, publish: false);
            SyncLimit(null, b, publish: false);
            var (toB, toA) = (new long[swap.FromA.Lines.Count], new long[swap.FromB.Lines.Count]);
            var reason = TradeRules.TrySwap(_rules, a.State, swap.FromA, a.State.WeightLimit, b.State, swap.FromB, b.State.WeightLimit, _newId, _delta, _otherDelta, out var side, toB, toA);
            if (reason is not null)
            {
                _delta.Clear();
                _otherDelta.Clear();
                context.Publish(new Trade.TradeSwapResolved(swap.Trade, reason, side));
                continue;
            }
            // T-702: each gave something away and got something in this tick: its next save waits for the other's, or takes it along (one transaction).
            if (a.Entity.Save is { } ta && b.Entity.Save is { } tb)
            {
                var (fromA, fromB) = (ta.PutDown(), tb.PutDown());
                tb.DependOn(fromA);
                ta.DependOn(fromB);
            }
            var movedA = Moved(swap.FromA, toB);
            var movedB = Moved(swap.FromB, toA);
            Changed(context, a, InventoryChanges.Traded, null);   // takes _delta (A's changes)
            _delta.Upserted.AddRange(_otherDelta.Upserted);
            _delta.Removed.AddRange(_otherDelta.Removed);
            _otherDelta.Clear();
            Changed(context, b, InventoryChanges.Traded, null);
            context.Publish(new Trade.ItemsTraded(swap.Trade, a.Entity.Id, b.Entity.Id, a.Entity.Save?.CharacterId, b.Entity.Save?.CharacterId,
                movedA, swap.FromA.Currency, movedB, swap.FromB.Currency, _clock.NowMilliseconds));
            context.Publish(new Trade.TradeSwapResolved(swap.Trade, null, TradeSide.None));
        }
        _swaps.Clear();
    }

    /// <summary>What of <paramref name="offer"/> moved, and the entry id each line has on the receiving side (<paramref name="ids"/>, from <see cref="TradeRules.TrySwap"/>).</summary>
    private static List<Trade.TradedEntry> Moved(TradeOffer offer, long[] ids)
    {
        var moved = new List<Trade.TradedEntry>(offer.Lines.Count);
        for (var i = 0; i < offer.Lines.Count; i++)
            moved.Add(new Trade.TradedEntry(offer.Lines[i].Entry.Id, ids[i], offer.Lines[i].Entry.ItemId, offer.Lines[i].Quantity));
        return moved;
    }

    // ---- skill costs (T-1009) ------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The currency costs of skills whose cast ended last tick (<see cref="Effects.SkillCostRequested"/>, raised by combat where it takes the SP), before any
    /// intent of this tick: each is taken from the bag in one step or not at all, and answered with <see cref="Effects.SkillCostResolved"/>. Taken: the owner hears of it
    /// as one <c>skill_cost</c> change. The bag does not hold it (it did when combat checked the mirror on the entity, so something spent it in between): refused
    /// <c>cannot_afford</c>, nothing changed, and combat does not run the skill. A player who left meanwhile gets no answer, which combat reads as not paid.
    /// </summary>
    private void RunSkillCosts(TickContext context)
    {
        if (_skillCosts.Count == 0) return;
        foreach (var request in _skillCosts)
        {
            if (!_holders.TryGetValue(request.Player.Value, out var holder)) continue;
            var state = holder.State;
            if (request.Amount < 0 || !ShopRules.CanAfford(state.Currency, request.Amount))
            {
                context.Publish(new Effects.SkillCostResolved(request.Player, request.SkillId, request.Amount, SkillReasons.CannotAfford));
                continue;
            }
            state.Currency -= request.Amount;
            _delta.Clear();
            Changed(context, holder, InventoryChanges.SkillCost, null);
            context.Publish(new Effects.SkillCostResolved(request.Player, request.SkillId, request.Amount, null));
        }
        _skillCosts.Clear();
    }

    // ---- shops (T-603) -------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Answers each shop service opened since the last tick with its stock, priced for that player (T-1009: its <c>shop_buy_mod</c> and <c>shop_sell_mod</c>); a player
    /// who closed it or left meanwhile gets nothing.
    /// </summary>
    private void AnnounceShops(TickContext context)
    {
        if (_shopOpenings.Count == 0) return;
        foreach (var opened in _shopOpenings)
        {
            if (_shops is null || !_shops.TryGet(opened.ShopId!, out var shop)) continue;
            if (!_instance!.TryGetEntity(opened.Player, out var player) || player.OpenShopId != opened.ShopId) continue;
            Announce(context, player, opened.Npc, shop);
        }
        _shopOpenings.Clear();
    }

    /// <summary>The <c>shop</c> answer with the prices this player is charged and paid now, and what it was told remembered (<see cref="SyncShopPrices"/>).</summary>
    private void Announce(TickContext context, Entity player, EntityId npc, ShopContent.Shop shop)
    {
        var (buyMod, sellMod) = (BuyModOf(player), SellModOf(player));
        if (_holders.TryGetValue(player.Id.Value, out var holder))
        {
            holder.ShopAnnounced = true;
            holder.ShopSheetVersion = player.Stats?.Version ?? -1;
            holder.ToldBuyMod = buyMod;
            holder.ToldSellMod = sellMod;
        }
        context.Publish(new ShopOpened(player.Id, npc, shop.Id, _shops!.MaxBuyQuantity, _shops.StockFor(shop, buyMod), _shops.SellPricesFor(sellMod)));
    }

    /// <summary>
    /// T-1009. While a player's shop is open and its stat sheet changed: when its <c>shop_buy_mod</c> or <c>shop_sell_mod</c> is no longer what the last <c>shop</c>
    /// answer was priced with (a buff ran out, an item came off), the answer is raised again with the prices it is charged now, so the list a client shows is the
    /// list the server charges by. Costs one comparison per holder and tick otherwise.
    /// </summary>
    private void SyncShopPrices(TickContext context, Holder holder)
    {
        var player = holder.Entity;
        if (player.OpenShopId is not { } shopId)
        {
            holder.ShopAnnounced = false;
            return;
        }
        if (!holder.ShopAnnounced || player.Stats is not { } sheet || sheet.Version == holder.ShopSheetVersion) return;
        holder.ShopSheetVersion = sheet.Version;
        if (BuyModOf(player) == holder.ToldBuyMod && SellModOf(player) == holder.ToldSellMod) return;
        if (_shops is null || !_shops.TryGet(shopId, out var shop) || player.OpenServiceNpc is not { } npc) return;
        Announce(context, player, npc, shop);
    }

    private static double BuyModOf(Entity player) => player.Stats?.Get(ShopBuyModStat) ?? 0;

    private static double SellModOf(Entity player) => player.Stats?.Get(ShopSellModStat) ?? 0;

    /// <summary>
    /// The checks every shop intent starts with: the player is alive, has a shop service open (<c>service_required</c>) and its NPC is still within talking range
    /// (<c>out_of_range</c>). Returns the reason, or null with the open shop.
    /// </summary>
    private string? OpenShop(Holder holder, out ShopContent.Shop? shop)
    {
        shop = null;
        var player = holder.Entity;
        if (player.Dead) return ItemReasons.Dead;
        if (_shops is null || !string.Equals(player.OpenService, ServiceIds.Shop, StringComparison.Ordinal) || player.OpenShopId is null
            || !_shops.TryGet(player.OpenShopId, out var open)) return ItemReasons.ServiceRequired;
        if (player.OpenServiceNpc is not { } npcId || !_instance!.TryGetEntity(npcId, out var npc)
            || GridDistance.Chebyshev(player.Cell, npc.Cell) > _shops.TalkRange) return ItemReasons.OutOfRange;
        shop = open;
        return null;
    }

    private void BuyFromShop(TickContext context, Holder holder, string itemId, int quantity)
    {
        var reason = BuyCheck(holder, itemId, quantity, out var total);
        if (reason is null)
        {
            // Everything but the bag has passed; the add checks weight and room itself and changes nothing when it refuses, so the currency is touched only after it.
            _delta.Clear();
            reason = _rules.TryAdd(holder.State, itemId, quantity, holder.State.WeightLimit, _newId, _delta);
            if (reason is null)
            {
                holder.State.Currency -= total;
                Changed(context, holder, InventoryChanges.ShopBuy, itemId);
                return;
            }
        }
        Refuse(context, holder, MessageTypes.ShopBuy, reason, itemId: itemId);
    }

    /// <summary>A buy's checks that need no change: the session, the stock, the quantity, the total and the money. Null when they pass.</summary>
    private string? BuyCheck(Holder holder, string itemId, int quantity, out long total)
    {
        total = 0;
        var reason = OpenShop(holder, out var shop);
        if (reason is not null) return reason;
        if (!shop!.Prices.TryGetValue(itemId, out var price)) return ItemReasons.NotInStock;
        price = ShopRules.BuyPrice(price, BuyModOf(holder.Entity), _shops!.Bounds);   // the buyer's shop_buy_mod (T-1009), rounded up
        if (quantity < 1) return ItemReasons.InvalidQuantity;
        if (quantity > _shops!.MaxBuyQuantity) return ItemReasons.QuantityLimit;
        if (!ShopRules.TryTotal(price, quantity, out total) || !ShopRules.CanAfford(holder.State.Currency, total)) return ItemReasons.CannotAfford;
        return null;
    }

    private void SellToShop(TickContext context, Holder holder, long entryId, int quantity)
    {
        var state = holder.State;
        var reason = OpenShop(holder, out _);
        InventoryEntry? entry = null;
        ItemDef? item = null;
        var gain = 0L;
        if (reason is null) reason = _rules.CanRemove(state, entryId, quantity, out entry);
        if (reason is null && (!_content.TryGetItem(entry!.ItemId, out item) || item.Kind == ItemKind.Quest || item.SellPrice < 1)) reason = ItemReasons.NotSellable;
        // The seller's shop_sell_mod (T-1009), rounded down.
        if (reason is null && (!ShopRules.TryTotal(ShopRules.SellPrice(item!.SellPrice, SellModOf(holder.Entity), _shops!.Bounds), quantity, out gain)
            || !ShopRules.TryCredit(state.Currency, gain, out _))) reason = ItemReasons.CurrencyFull;
        if (reason is not null)
        {
            Refuse(context, holder, MessageTypes.ShopSell, reason, entryId: entryId, itemId: entry?.ItemId);
            return;
        }
        _delta.Clear();
        _rules.TryRemove(state, entryId, quantity, _delta);   // checked above: this cannot refuse
        state.Currency += gain;
        Changed(context, holder, InventoryChanges.ShopSell, entry!.ItemId);
    }

    // ---- staff fixes (T-806) --------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A support fix through the admin API (<see cref="Admin.StaffItemChange"/>), with this system's rules: given items are new entries with new ids, never merged into a stack it had (so
    /// <c>source = admin</c> can mark them); a worn entry comes off before units of it are taken; weight is not checked. The owner hears of it like any change (<c>staff</c>). For a saved
    /// character the audit row goes with its next save (<see cref="Saving.StaffNote"/>).
    /// </summary>
    private void StaffChange(TickContext context, Holder holder, Admin.StaffItemChange staff)
    {
        if (!staff.TryStart()) return;   // the command gave up waiting: nothing happens
        try
        {
            var state = holder.State;
            var before = new Dictionary<string, object?> { ["online"] = true, ["map"] = holder.Entity.MapId };
            var after = new Dictionary<string, object?>();
            var made = new List<(long, string, int)>();
            string? itemId = null;
            _delta.Clear();
            if (staff.GiveItemId is { } give)
            {
                itemId = give;
                before["item_id"] = give;
                before["carried"] = Carried(state, give);
                var reason = _rules.TryAdd(state, give, staff.Quantity, int.MaxValue, _newId, _delta, separate: true);
                if (reason is not null)
                {
                    staff.Complete(Admin.AdminStepResult.Refused(reason == ItemReasons.InventoryFull ? AdminErrors.InventoryFull
                        : reason == ItemReasons.ItemGone ? AdminErrors.UnknownItem : AdminErrors.InvalidRequest));
                    return;
                }
                foreach (var entry in _delta.Upserted) made.Add((entry.Id, entry.ItemId, entry.Quantity));
                after["carried"] = Carried(state, give);
                after["entry_ids"] = string.Join(',', made.Select(m => m.Item1));
            }
            else if (staff.RemoveEntryId is { } entryId)
            {
                if (state.Find(entryId) is not { } entry)
                {
                    staff.Complete(Admin.AdminStepResult.Refused(AdminErrors.ItemGone));
                    return;
                }
                if (staff.Quantity > entry.Quantity)
                {
                    staff.Complete(Admin.AdminStepResult.Refused(AdminErrors.NotEnough));
                    return;
                }
                itemId = entry.ItemId;
                before["entry_id"] = entryId;
                before["item_id"] = entry.ItemId;
                before["quantity"] = entry.Quantity;
                before["worn"] = entry.Slot;
                if (entry.Slot is { } slot && _rules.TryUnequip(state, slot, _delta) is null && _delta.TakenOff.Count > 0)
                {
                    var off = _delta.TakenOff[0];
                    Remove(holder.Entity.Stats!, off);
                    context.Publish(new ItemUnequipped(holder.Entity.Id, off.ItemId, off.Id, slot));
                    Refresh(holder);
                }
                _rules.TryRemove(state, entryId, staff.Quantity, _delta);   // checked above, and it is carried now: this cannot refuse
                after["quantity"] = state.Find(entryId)?.Quantity ?? 0;
            }
            else
            {
                before["currency"] = state.Currency;
                var delta = staff.CurrencyDelta;
                if (delta < 0 && state.Currency + delta < 0)
                {
                    staff.Complete(Admin.AdminStepResult.Refused(AdminErrors.NotEnough));
                    return;
                }
                if (delta > 0 && !ShopRules.TryCredit(state.Currency, delta, out _))
                {
                    staff.Complete(Admin.AdminStepResult.Refused(AdminErrors.CurrencyLimit));
                    return;
                }
                state.Currency += delta;
                after["currency"] = state.Currency;
            }
            Changed(context, holder, InventoryChanges.Staff, itemId);
            var values = new Dictionary<string, object?>(after) { ["saved"] = holder.Entity.Save is not null };
            if (holder.Entity.Save is { } ticket)
            {
                staff.Note = new Saving.StaffNote(staff.Audit(before, after), made);
                ticket.Note(staff.Note);
            }
            staff.Complete(Admin.AdminStepResult.Ok(new Dictionary<string, object?> { ["before"] = before, ["after"] = after, ["values"] = values }));
        }
        catch (Exception e)
        {
            staff.Fail(e);
            throw;
        }
    }

    /// <summary>
    /// T-904: takes a guild's founding cost (currency, carried units of an item: worn pieces do not count), all or nothing, and puts the founding note on the save, so the guild and the cost
    /// land in one transaction. A character that is not saved (a dev login) cannot found: there is no guild without the database.
    /// </summary>
    private void PayFounding(TickContext context, Holder holder, Guild.GuildFoundingPayment pay)
    {
        if (!pay.TryStart()) return;   // the guild service gave up waiting: change nothing
        if (holder.Entity.Save is not { } ticket)
        {
            pay.Refuse(GuildReasons.Unavailable);
            return;
        }
        var state = holder.State;
        var cost = pay.Cost;
        var currency = cost?.Currency ?? 0;
        if (currency > state.Currency)
        {
            pay.Refuse(GuildReasons.CannotAfford);
            return;
        }
        _delta.Clear();
        if (cost?.ItemId is { } item)
        {
            if (_rules.TryExchange(state, [new KeyValuePair<string, int>(item, cost.Quantity)], [], int.MaxValue, _newId, _delta) is not null)
            {
                pay.Refuse(GuildReasons.CannotAfford);
                return;
            }
        }
        state.Currency -= currency;
        if (currency > 0 || cost?.ItemId is not null) Changed(context, holder, InventoryChanges.GuildFounded, cost?.ItemId);
        var note = Saving.StaffNote.ForGuild(pay.Guild);
        ticket.Note(note);
        pay.Paid(note);
    }

    /// <summary>
    /// T-905: the bag's side of a guild storage move, all or nothing (<see cref="Game.Shared.Guild.GuildStorageRules"/>), and the note that lands the storage's side with the save. A character
    /// that is not saved has no guild storage.
    /// </summary>
    private void MoveStorage(TickContext context, Holder holder, Guild.GuildStorageTransfer transfer)
    {
        if (!transfer.TryStart()) return;   // the guild service gave up waiting: change nothing
        if (holder.Entity.Save is not { } ticket)
        {
            transfer.Refuse(GuildReasons.Unavailable);
            return;
        }
        _delta.Clear();
        InventoryEntry? entry;
        string? reason;
        if (transfer.Move == GuildStorageMoves.Deposit)
            reason = Game.Shared.Guild.GuildStorageRules.TryTake(_rules, holder.State, transfer.EntryId, transfer.Quantity, transfer.Currency, _newId, _delta, out entry);
        else
        {
            entry = transfer.Entry;
            reason = Game.Shared.Guild.GuildStorageRules.TryGive(_rules, holder.State, entry, transfer.Currency, holder.State.WeightLimit, _delta);
        }
        if (reason is not null)
        {
            transfer.Refuse(reason);
            return;
        }
        Changed(context, holder, InventoryChanges.GuildStorage, entry?.ItemId);
        var note = Saving.StaffNote.ForStorage(transfer.ToMove(entry));
        ticket.Note(note);
        transfer.Moved(note);
    }

    /// <summary>
    /// T-818: the bag's side of a personal storage move. The character's <c>storage</c> service must be open and its NPC within <c>dialogue.talk_range</c>, as for a shop; then the guild
    /// storage's rules move the bag's side all or nothing (<see cref="Game.Shared.Guild.GuildStorageRules"/>: one rule for both storages), and the note lands the storage's side with the save.
    /// A character that is not saved has no storage.
    /// </summary>
    private void MovePersonalStorage(TickContext context, Holder holder, Storage.StorageTransfer transfer)
    {
        if (!transfer.TryStart()) return;   // the storage service gave up waiting: change nothing
        var player = holder.Entity;
        if (player.Dead || !string.Equals(player.OpenService, ServiceIds.Storage, StringComparison.Ordinal))
        {
            transfer.Refuse(StorageReasons.ServiceRequired);
            return;
        }
        if (player.OpenServiceNpc is not { } npcId || !_instance!.TryGetEntity(npcId, out var npc) || GridDistance.Chebyshev(player.Cell, npc.Cell) > _content.Balance.Dialogue.TalkRange)
        {
            transfer.Refuse(StorageReasons.OutOfRange);
            return;
        }
        if (player.Save is not { } ticket)
        {
            transfer.Refuse(StorageReasons.Unavailable);
            return;
        }
        _delta.Clear();
        InventoryEntry? entry;
        string? reason;
        if (transfer.Move == GuildStorageMoves.Deposit)
            reason = Game.Shared.Guild.GuildStorageRules.TryTake(_rules, holder.State, transfer.EntryId, transfer.Quantity, transfer.Currency, _newId, _delta, out entry);
        else
        {
            entry = transfer.Entry;
            reason = Game.Shared.Guild.GuildStorageRules.TryGive(_rules, holder.State, entry, transfer.Currency, holder.State.WeightLimit, _delta);
        }
        if (reason is not null)
        {
            transfer.Refuse(reason);
            return;
        }
        Changed(context, holder, InventoryChanges.Storage, entry?.ItemId);
        var note = Saving.StaffNote.ForPersonalStorage(transfer.ToMove(entry));
        ticket.Note(note);
        transfer.Moved(note);
    }

    private static long Carried(InventoryState state, string itemId)
    {
        long carried = 0;
        foreach (var entry in state.Entries)
            if (string.Equals(entry.ItemId, itemId, StringComparison.Ordinal)) carried += entry.Quantity;
        return carried;
    }

    private void StartPickup(TickContext context, Holder holder, EntityId targetId)
    {
        var player = holder.Entity;
        var existing = FindPending(player.Id.Value);
        if (existing >= 0) _pending.RemoveAt(existing);   // a new pick-up replaces the old one
        if (!_instance!.TryGetEntity(targetId, out var target) || target.Kind != EntityKind.Item || target.GroundItem is not { } item)
        {
            Refuse(context, holder, MessageTypes.PickUp, ItemReasons.ItemGone, target: targetId.Value);
            return;
        }
        if (!LootRules.MayPickUp(item, player.Id, _nowMs))
        {
            Refuse(context, holder, MessageTypes.PickUp, ItemReasons.NotYours, target: targetId.Value);
            return;
        }
        if (InRange(player, target))
        {
            Take(context, holder, target);
            return;
        }
        var pending = new Pending(holder, targetId, target.Cell, _tick);
        var index = ~FindPending(player.Id.Value);
        _pending.Insert(index, pending);
        context.Instance.TryEnqueue(new MoveTo(player.Id, target.Cell));
    }

    private void RunPickups(TickContext context)
    {
        for (var i = 0; i < _pending.Count;)
        {
            var p = _pending[i];
            var player = p.Holder.Entity;
            string? reason = null;
            var done = false;
            if (player.Dead) reason = ItemReasons.Cancelled;
            else if (p.EndReason is { } ended) reason = ended;
            else if (!_instance!.TryGetEntity(p.Target, out var target) || target.GroundItem is null) reason = ItemReasons.ItemGone;
            else if (InRange(player, target))
            {
                if (p.Walking) context.Instance.TryEnqueue(new StopMove(player.Id));
                _pending.RemoveAt(i);
                Take(context, p.Holder, target);
                continue;
            }
            else if (!p.Walking && _tick - p.IssuedTick > PickupGraceTicks) reason = ItemReasons.Unreachable;
            else done = true;

            if (done)
            {
                i++;
                continue;
            }
            _pending.RemoveAt(i);
            Refuse(context, p.Holder, MessageTypes.PickUp, reason!, target: p.Target.Value);
        }
    }

    private void Take(TickContext context, Holder holder, Entity target)
    {
        var player = holder.Entity;
        if (target.GroundItem is not { } item)
        {
            Refuse(context, holder, MessageTypes.PickUp, ItemReasons.ItemGone, target: target.Id.Value);
            return;
        }
        if (!LootRules.MayPickUp(item, player.Id, _nowMs))
        {
            Refuse(context, holder, MessageTypes.PickUp, ItemReasons.NotYours, target: target.Id.Value);
            return;
        }
        if (item.Source is { IsLost: true })
        {
            // T-702: whoever put it down can no longer be saved without it, so it still has it: this one does not exist.
            target.GroundItem = null;
            context.Despawn(target.Id);
            Refuse(context, holder, MessageTypes.PickUp, ItemReasons.ItemGone, target: target.Id.Value);
            return;
        }
        if (GoesToPouch(player, item))
        {
            TakeToPouch(context, holder, target, item);   // T-1023
            return;
        }
        _delta.Clear();
        var reason = _rules.TryAdd(holder.State, item.ItemId, item.Quantity, holder.State.WeightLimit, _newId, _delta, item.InstanceId, item.Cards, item.Refine, crafter: item.Crafter);
        if (reason is not null)
        {
            Refuse(context, holder, MessageTypes.PickUp, reason, target: target.Id.Value);
            return;
        }
        if (item.Source is { } source) player.Save?.DependOn(source);
        target.GroundItem = null;   // taken: nobody else can pick it up this tick, and combat's expiry skips it
        context.Despawn(target.Id);
        context.Publish(new ItemAcquired(player.Id, item.ItemId, item.Quantity, target.Id));
        Changed(context, holder, InventoryChanges.PickedUp, item.ItemId);
    }

    private bool InRange(Entity player, Entity target) => GridDistance.Chebyshev(player.Cell, target.Cell) <= _content.Balance.Inventory.PickupRange;

    private int FindPending(long playerId)
    {
        int lo = 0, hi = _pending.Count - 1;
        while (lo <= hi)
        {
            var mid = (lo + hi) >> 1;
            var value = _pending[mid].Holder.Entity.Id.Value;
            if (value == playerId) return mid;
            if (value < playerId) lo = mid + 1;
            else hi = mid - 1;
        }
        return ~lo;
    }

    private Pending? PendingOf(EntityId player)
    {
        var index = FindPending(player.Value);
        return index >= 0 ? _pending[index] : null;
    }

    // A pick-up's own MoveTo comes back as a MovementStarted to its goal; any other walk, or a stop, is the player's new order and ends it.

    private void OnMovementStarted(MovementStarted e)
    {
        if (PendingOf(e.Entity) is not { } p) return;
        if (e.Goal.X == p.Goal.X && e.Goal.Y == p.Goal.Y) p.Walking = true;
        else p.EndReason ??= ItemReasons.Cancelled;
    }

    private void OnMovementStopped(MovementStopped e)
    {
        if (PendingOf(e.Entity) is not { } p) return;
        p.Walking = false;
        if (e.Reason != MovementReasons.Arrived) p.EndReason ??= ItemReasons.Cancelled;
    }

    private void OnMoveRejected(MoveRejected e)
    {
        if (PendingOf(e.Entity) is { } p && e.Target.X == p.Goal.X && e.Target.Y == p.Goal.Y) p.EndReason ??= ItemReasons.Unreachable;
    }

    // ---- weight and messages -------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Re-reads <c>weight_limit</c> when the sheet changed and keeps the weight state on the entity. With <paramref name="publish"/>, a new limit or
    /// state is told to the owner (<c>weight</c>). Allocates nothing when nothing changed.
    /// </summary>
    private void SyncLimit(TickContext? context, Holder holder, bool publish)
    {
        var state = holder.State;
        if (holder.Entity.Stats is not { } sheet) return;
        if (sheet.Version != holder.SheetVersion)
        {
            holder.SheetVersion = sheet.Version;
            state.WeightLimit = Math.Max(0, sheet.GetInt(WeightLimitStat));
        }
        var load = _rules.LoadOf(state.Weight, state.WeightLimit);
        var changed = state.WeightLimit != holder.ToldLimit || !string.Equals(load, state.Load, StringComparison.Ordinal);
        state.Load = load;
        holder.Entity.Load = load;
        holder.Entity.CarriedWeight = state.Weight;
        holder.Entity.Currency = state.Currency;
        if (!changed) return;
        if (publish && context is not null)
        {
            _delta.Clear();
            Changed(context, holder, InventoryChanges.Weight, null);
        }
        else holder.ToldLimit = state.WeightLimit;
    }

    private void Changed(TickContext context, Holder holder, string cause, string? itemId)
    {
        var state = holder.State;
        if (holder.Entity.Stats is { } sheet && sheet.Version != holder.SheetVersion)
        {
            holder.SheetVersion = sheet.Version;
            state.WeightLimit = Math.Max(0, sheet.GetInt(WeightLimitStat));
        }
        state.Load = _rules.LoadOf(state.Weight, state.WeightLimit);
        holder.Entity.Load = state.Load;
        holder.Entity.CarriedWeight = state.Weight;
        holder.Entity.Currency = state.Currency;
        holder.ToldLimit = state.WeightLimit;
        state.Revision++;
        context.Publish(new InventoryChanged(holder.Entity.Id, state.Revision, cause, itemId, _delta.Upserted.ToArray(), _delta.Removed.ToArray(),
            state.Weight, state.WeightLimit, state.Load, state.Currency));
        _delta.Clear();
    }

    private void Refuse(TickContext context, Holder holder, string intent, string reason, long? target = null, long? entryId = null, string? slot = null, string? itemId = null) =>
        context.Publish(new ItemRefused(holder.Entity.Id, intent, reason, target, entryId, slot, itemId));

    private sealed class Holder(Entity entity, InventoryState state)
    {
        public readonly Entity Entity = entity;
        public readonly InventoryState State = state;
        public long SheetVersion = -1;
        public int ToldLimit = -1;   // the weight limit the owner was last told (or will be, in the full message)
        public bool ShopAnnounced;     // T-1009: the open shop's prices were told, with the two stats below
        public long ShopSheetVersion = -1;
        public double ToldBuyMod;
        public double ToldSellMod;
    }

    private sealed class Pending(Holder holder, EntityId target, GridCell goal, long issuedTick)
    {
        public readonly Holder Holder = holder;
        public readonly EntityId Target = target;
        public readonly GridCell Goal = goal;
        public readonly long IssuedTick = issuedTick;
        public bool Walking;
        public string? EndReason;
    }
}
