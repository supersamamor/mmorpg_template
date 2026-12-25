using Game.Shared.Definitions;
using Game.Shared.Premium;
using Game.Shared.Vocabulary;

namespace Game.Content.Validation.Rules;

/// <summary>
/// The premium catalogue is an allow-list (T-1053, ADR-008 R7, R8, R10, R15). An entry needs a name, a price in premium currency (1 to <see cref="PremiumBalance.MaxChange"/>) and at least
/// one grant; a grant is one of <see cref="PremiumGrantKinds"/> with only that kind's field: anything else (pesos, EXP, a status, a chance) is refused here, by name. An item is allowed only
/// when it can carry no power and reach no other player: no equipment (any tier: R7.2), no card (R7.3), no effects, no modifiers, no card slots, no refining, a <c>sell_price</c> of 0,
/// <c>tradeable: false</c>, and no other source in the content (a drop table, a quest or requisition, a shop, a reward, a dialogue). That ids exist is the reference rule's.
/// </summary>
public sealed class PremiumCatalogueRule : IValidationRule
{
    /// <inheritdoc />
    public string Name => "premium catalogue";

    /// <inheritdoc />
    public void Validate(ValidationContext context)
    {
        var db = context.Database;
        if (db.Premium.All.Count == 0) return;
        var premiumIds = db.Premium.All.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        var otherSources = ContentWalker.Refs(db).Where(r => r.Kind == RefKind.Item && !premiumIds.Contains(r.Owner)).ToLookup(r => r.Id, StringComparer.Ordinal);

        foreach (var entry in db.Premium.All)
        {
            void Error(string path, string message) => context.Error(entry.Id, path, ValidationCodes.PremiumInvalid, $"{entry.Id} {message}");

            if (string.IsNullOrWhiteSpace(entry.Name)) Error("name", "needs a name: the premium shop shows it");
            if (!PremiumBalance.IsValidAmount(entry.Price)) Error("price", $"costs {entry.Price}: a price is 1 to {PremiumBalance.MaxChange} premium currency (never pesos)");
            if (entry.Grants.Count == 0) Error("grants", "grants nothing: everything sold says exactly what it gives");

            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < entry.Grants.Count; i++)
            {
                var grant = entry.Grants[i];
                var path = $"grants[{i}]";
                switch (grant.Kind)
                {
                    case PremiumGrantKinds.Outfit:
                        if (string.IsNullOrEmpty(grant.OutfitId)) Error(path + ".outfit_id", "grants an outfit without naming it");
                        Unused(grant, path, outfit: true, item: false, amount: false, Error);
                        if (grant.OutfitId is { Length: > 0 } outfit && !seen.Add(outfit)) Error(path + ".outfit_id", $"grants '{outfit}' twice");
                        break;
                    case PremiumGrantKinds.PremiumCurrency:
                        if (!PremiumBalance.IsValidAmount(grant.Amount)) Error(path + ".amount", $"grants {grant.Amount} premium currency: 1 to {PremiumBalance.MaxChange}");
                        Unused(grant, path, outfit: false, item: false, amount: true, Error);
                        break;
                    case PremiumGrantKinds.Item:
                        Unused(grant, path, outfit: false, item: true, amount: false, Error);
                        if (grant.Count < 1) Error(path + ".count", $"grants {grant.Count} of an item: at least 1");
                        if (string.IsNullOrEmpty(grant.ItemId)) Error(path + ".item_id", "grants an item without naming it");
                        else
                        {
                            if (!seen.Add(grant.ItemId!)) Error(path + ".item_id", $"grants '{grant.ItemId}' twice");
                            if (db.Items.TryGet(grant.ItemId!, out var item))
                                foreach (var why in ItemRefusals(item, otherSources[item.Id])) Error(path + ".item_id", $"may not grant '{item.Id}': {why}");
                        }
                        break;
                    default:
                        Error(path + ".kind", $"grants '{grant.Kind}': a premium entry may grant only {string.Join(", ", PremiumGrantKinds.All.Ordered)} (ADR-008 R15; pesos never, R8)");
                        break;
                }
            }
        }
    }

    /// <summary>Why <paramref name="item"/> may not be sold for premium currency (ADR-008 R7, R10, R15); empty when it may. <paramref name="sources"/> are the other places that name it.</summary>
    internal static IEnumerable<string> ItemRefusals(ItemDef item, IEnumerable<IdRef> sources)
    {
        if (item.Kind == ItemKind.Equip || item.Equip is not null) yield return "it is equipment, and no equipment of any tier is sold (R7.2)";
        if (item.Kind == ItemKind.Card || item.Card is not null) yield return "it is a card, and cards are never sold (R7.3)";
        if (item.Equip?.Modifiers.Count > 0 || item.Card?.Modifiers.Count > 0) yield return "it has stat modifiers (R7.1)";
        if (item.Consumable?.Effects.Count > 0) yield return "it has effects (R7.1)";
        if (item.Equip?.CardSlots > 0) yield return "it has card slots (R15)";
        if (item.Equip?.Refinable == true) yield return "it can be refined (R7.4)";
        if (item.SellPrice > 0) yield return $"it sells for {item.SellPrice} pesos, which would turn premium currency into pesos (R8)";
        if (item.Tradeable) yield return "it is tradeable: whatever is bought must stay with the account (R10)";
        foreach (var source in sources.Select(s => $"{s.Owner} {s.Path}").Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
            yield return $"it can also be had from {source}, so it would be sold and found at once (R7.3, R15)";
    }

    private static void Unused(PremiumGrantDef grant, string path, bool outfit, bool item, bool amount, Action<string, string> error)
    {
        if (!outfit && !string.IsNullOrEmpty(grant.OutfitId)) error(path + ".outfit_id", $"names an outfit on a '{grant.Kind}' grant");
        if (!item && !string.IsNullOrEmpty(grant.ItemId)) error(path + ".item_id", $"names an item on a '{grant.Kind}' grant");
        if (!item && grant.Count != 1) error(path + ".count", $"has a count on a '{grant.Kind}' grant");
        if (!amount && grant.Amount != 0) error(path + ".amount", $"has an amount on a '{grant.Kind}' grant");
    }
}
