using System.Collections.Generic;
using Game.Shared.Vocabulary;

namespace Game.Shared.Definitions
{
    /// <summary>
    /// A premium catalogue entry (T-1053, ADR-008 R1, R7, R10, R15): something the account buys with premium currency (<c>premium_currency</c>, never pesos) at <see cref="Price"/>, and
    /// what it grants. The catalogue is an <b>allow-list checked at load</b>: a grant may only be one of <see cref="PremiumGrantKinds"/>, and an item only one that cannot carry power or
    /// reach another player (see <see cref="PremiumGrantKinds.Item"/>). There is no field for a peso price, a modifier, an effect, a chance or a drop, and none may be added: an unknown key
    /// is a load error. Server only until the premium shop (T-1055) shows it.
    /// </summary>
    public sealed record PremiumEntryDef : IDefinition
    {
        /// <summary>Id namespace for premium catalogue entries.</summary>
        public const string IdPrefix = IdPrefixes.Premium;

        /// <summary>Entry id, e.g. <c>premium.rain_cloak</c>.</summary>
        public string Id { get; init; } = string.Empty;

        /// <summary>Display name.</summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>Display description: exactly what it gives (ADR-008 R7.6: no mystery).</summary>
        public string? Description { get; init; }

        /// <summary>Its price in premium currency: 1 or more. Never pesos (R8).</summary>
        public long Price { get; init; }

        /// <summary>What it grants, every one of them, always (no chance): at least one.</summary>
        public IReadOnlyList<PremiumGrantDef> Grants { get; init; } = Empty.List<PremiumGrantDef>();
    }

    /// <summary>One thing a premium catalogue entry grants: a <see cref="PremiumGrantKinds"/> term and the field that kind uses.</summary>
    public sealed record PremiumGrantDef
    {
        /// <summary>What it is: <c>outfit</c>, <c>premium_currency</c> or <c>item</c>.</summary>
        public string Kind { get; init; } = string.Empty;

        /// <summary>The outfit (<c>outfit.*</c>), for <c>outfit</c>.</summary>
        public string? OutfitId { get; init; }

        /// <summary>The item (<c>item.*</c>), for <c>item</c>.</summary>
        public string? ItemId { get; init; }

        /// <summary>How many of the item, for <c>item</c>. Default 1.</summary>
        public int Count { get; init; } = 1;

        /// <summary>How much premium currency, for <c>premium_currency</c>.</summary>
        public long Amount { get; init; }
    }
}
