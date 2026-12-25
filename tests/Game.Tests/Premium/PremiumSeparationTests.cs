using System.Reflection;
using System.Text;
using Game.Content.Loading;
using Game.Server.Net;
using Game.Shared.Definitions;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Tests.World;

namespace Game.Tests.Premium;

/// <summary>
/// T-1053 (ADR-008 R8, R10): the premium currency never meets pesos and never moves between players. No trade, stall, drop, storage, guild, inventory or shop code can reach it (it has no
/// type there to hold it), no client message can carry it, no reward type, bonus or formula names it, content cannot drop, sell, reward or price it, and the premium catalogue has no peso
/// price. Each door is checked by what it is made of, so a later change that opens one fails here.
/// </summary>
public class PremiumSeparationTests
{
    private static readonly Assembly Server = typeof(Game.Server.Premium.PremiumWallet).Assembly;
    private static readonly Assembly Shared = typeof(Game.Shared.Premium.PremiumBalance).Assembly;

    /// <summary>The top-level type a (possibly compiler-made, nested) type belongs to.</summary>
    private static Type Outer(Type type)
    {
        while (type.DeclaringType is { } outer) type = outer;
        return type;
    }

    private static bool IsPremium(Type? type)
    {
        while (type is not null)
        {
            if (type.Namespace is "Game.Server.Premium" or "Game.Shared.Premium") return true;
            if (type.IsGenericType && type.GetGenericArguments().Any(IsPremium)) return true;
            type = type.IsArray || type.IsByRef ? type.GetElementType() : null;
        }
        return false;
    }

    /// <summary>Every type of the server that holds, takes or returns a premium type, by its top-level type.</summary>
    private static HashSet<string> Reaching()
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (var type in Server.GetTypes())
        {
            var reaches = type.GetFields(all).Any(f => IsPremium(f.FieldType))
                          || type.GetProperties(all).Any(p => IsPremium(p.PropertyType))
                          || type.GetConstructors(all).Any(c => c.GetParameters().Any(p => IsPremium(p.ParameterType)))
                          || type.GetMethods(all).Any(m => IsPremium(m.ReturnType) || m.GetParameters().Any(p => IsPremium(p.ParameterType)));
            if (reaches) found.Add(Outer(type).FullName!);
        }
        return found;
    }

    [Fact]
    public void No_trade_stall_drop_storage_guild_inventory_or_shop_code_can_reach_the_premium_currency()
    {
        var reaching = Reaching();
        reaching.ShouldContain("Game.Server.Net.Gateway", "the gateway sends the balance (display only)");
        foreach (var name in reaching)
        {
            name.ShouldNotStartWith("Game.Server.Trade", Case.Sensitive);
            name.ShouldNotStartWith("Game.Server.World.Trade", Case.Sensitive);
            name.ShouldNotStartWith("Game.Server.Vending", Case.Sensitive);
            name.ShouldNotStartWith("Game.Server.World.Vending", Case.Sensitive);
            name.ShouldNotStartWith("Game.Server.Storage", Case.Sensitive);
            name.ShouldNotStartWith("Game.Server.World.Storage", Case.Sensitive);
            name.ShouldNotStartWith("Game.Server.Guild", Case.Sensitive);
            name.ShouldNotStartWith("Game.Server.World.Inventory", Case.Sensitive);
            name.ShouldNotStartWith("Game.Server.World.Shop", Case.Sensitive);
            name.ShouldNotStartWith("Game.Server.World.Saving", Case.Sensitive);
        }
        // What may reach it, all of it: the premium service itself, its store, the staff commands and reads, the gateway's display, and the server's wiring.
        var allowed = new[]
        {
            "Game.Server.Premium.", "Game.Server.Persistence.PostgresPremiumStore", "Game.Server.Persistence.GameDb", "Game.Server.Admin.PremiumGrantCommand",
            "Game.Server.Admin.PremiumRevokeCommand", "Game.Server.Admin.PremiumChanges", "Game.Server.Admin.AdminRoad", "Game.Server.Admin.AdminApi", "Game.Server.Net.Gateway", "Program",
        };
        reaching.Where(name => !allowed.Any(a => name == a || name.StartsWith(a, StringComparison.Ordinal))).ShouldBeEmpty();
    }

    [Fact]
    public void No_client_message_can_carry_premium_currency_and_only_premium_balance_tells_it()
    {
        var messages = Shared.GetTypes().Where(t => !t.IsAbstract && (typeof(ClientMessage).IsAssignableFrom(t) || typeof(ServerMessage).IsAssignableFrom(t))).ToList();
        messages.Count.ShouldBeGreaterThan(100);
        foreach (var message in messages.Where(t => typeof(ClientMessage).IsAssignableFrom(t)))
            message.GetProperties().Where(p => p.Name.Contains("Premium", StringComparison.OrdinalIgnoreCase)).ShouldBeEmpty(message.Name);
        messages.Where(t => t.GetProperties().Any(p => p.Name.Contains("Premium", StringComparison.OrdinalIgnoreCase)) || t.Name.Contains("Premium", StringComparison.Ordinal))
            .Select(t => t.Name).ShouldBe([nameof(PremiumBalanceMessage)]);
        MessageTypes.ClientToServer.Where(t => t.Contains("premium", StringComparison.Ordinal)).ShouldBeEmpty();
    }

    public static TheoryData<string> PesoMessages => new()
    {
        """{"type":"trade_currency","amount":5,"premium_currency":500}""",
        """{"type":"storage_deposit","currency":5,"premium_currency":500}""",
        """{"type":"storage_withdraw","currency":5,"premium_currency":500}""",
        """{"type":"guild_deposit","currency":5,"premium_currency":500}""",
        """{"type":"drop_item","entry":1,"quantity":1,"premium_currency":500}""",
        """{"type":"shop_buy","item":"item.knife","quantity":1,"premium_currency":500}""",
        """{"type":"stall_buy","stall":1,"listing":1,"quantity":1,"premium_currency":500}""",
    };

    [Theory]
    [MemberData(nameof(PesoMessages))]
    public void A_peso_message_that_names_premium_currency_is_refused_or_carries_none_of_it(string json)
    {
        var read = ProtocolJson.ReadClient(Encoding.UTF8.GetBytes(json));
        if (read.Message is not { } message) return;   // refused as malformed: nothing moves
        foreach (var property in message.GetType().GetProperties())
            if (property.GetValue(message) is long value) value.ShouldNotBe(500, $"{message.Type}.{property.Name} took the premium amount");
    }

    [Fact]
    public void Content_cannot_reward_price_bonus_or_compute_premium_currency()
    {
        RewardTypes.All.Contains(Currencies.PremiumCurrency).ShouldBeFalse("no quest, track or war pays it");
        BonusKinds.All.Contains(Currencies.PremiumCurrency).ShouldBeFalse("no live event or risk mode boosts it");
        FormulaVariables.All.Contains(Currencies.PremiumCurrency).ShouldBeFalse("no formula reads it");
        InventoryChanges.All.Contains(Currencies.PremiumCurrency).ShouldBeFalse("the bag never holds it");
        Currencies.PremiumCurrency.ShouldNotStartWith(IdPrefixes.Item, Case.Sensitive);   // no item form
        TestGrids.SampleContent.Items.Contains(Currencies.PremiumCurrency).ShouldBeFalse();
        // The premium catalogue prices in premium currency only: no field holds pesos, a peso price, a chance or a drop.
        typeof(PremiumEntryDef).GetProperties().Select(p => p.Name).ShouldBe(["Id", "Name", "Description", "Price", "Grants"], ignoreOrder: true);
        typeof(PremiumGrantDef).GetProperties().Select(p => p.Name).ShouldBe(["Kind", "OutfitId", "ItemId", "Count", "Amount"], ignoreOrder: true);
        PremiumGrantKinds.All.Contains(Currencies.Currency).ShouldBeFalse("pesos are never granted for premium currency (R8)");
    }

    [Theory]
    [InlineData("quests/first_hunt.yaml", "rewards:", "rewards:\n  - { type: premium_currency, amount: 5 }")]
    [InlineData("drops/gel_slime.yaml", "item_id: item.gel_glob", "item_id: premium_currency")]
    [InlineData("shops/meadow_goods.yaml", "item_id: item.antidote", "item_id: premium_currency")]
    public void A_quest_reward_drop_or_shop_entry_of_premium_currency_is_a_load_error(string file, string from, string to)
    {
        var root = Path.Combine(Path.GetTempPath(), "t1053s_" + Guid.NewGuid().ToString("N"), "content");
        try
        {
            var source = Path.Combine(TestGrids.RepoRoot(), "content");
            foreach (var path in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(root, Path.GetRelativePath(source, path));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(path, target);
            }
            var edited = Path.Combine(root, file);
            var text = File.ReadAllText(edited).Replace("\r\n", "\n");
            text.ShouldContain(from);
            var at = text.IndexOf(from, StringComparison.Ordinal);
            File.WriteAllText(edited, text[..at] + to + text[(at + from.Length)..]);
            var load = ContentLoader.Load(root);
            if (load.Errors.Count > 0)   // the loader refused it (an unknown reward type)
            {
                load.Errors.ShouldContain(e => e.Message.Contains(Currencies.PremiumCurrency, StringComparison.Ordinal), string.Join("\n", load.Errors));
                return;
            }
            var report = Game.Content.Validation.ContentValidator.Validate(load.Database!, root, new HashSet<string>(),
                [new Game.Content.Validation.Rules.ReferenceRule()]);
            report.Issues.ShouldContain(i => i.Code == Game.Content.Validation.ValidationCodes.RefMissing && i.Message.Contains(Currencies.PremiumCurrency, StringComparison.Ordinal),
                string.Join("\n", report.Issues));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(root)!, recursive: true);
        }
    }
}
