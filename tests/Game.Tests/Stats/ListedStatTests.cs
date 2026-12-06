using Game.Shared.Definitions;
using Game.Shared.Formulas;
using Game.Shared.Stats;
using Game.Shared.Vocabulary;

namespace Game.Tests.StatPipeline; // not Game.Tests.Stats: that would shadow Vocabulary.Stats in sibling test namespaces

/// <summary>
/// T-1030: a <b>listed</b> derived stat (<see cref="StatBlock.SetListed(int, double)"/>) is the stat's base in place of its formula, so flat and
/// percent modifiers count on top of it, while an <c>override</c> modifier means what it always did.
/// </summary>
public class ListedStatTests
{
    private static StatSheet Sheet(params (string Stat, string Formula)[] derived)
    {
        var set = new FormulaSetDef { Derived = derived.ToDictionary(d => d.Stat, d => d.Formula) };
        return new StatSheet(DerivedStatFormulas.Compile(set));
    }

    [Fact]
    public void A_listed_value_replaces_the_formula_and_flat_and_percent_count_on_top_of_it()
    {
        var sheet = Sheet((DerivedStats.Def, "vit * 100"));
        sheet.Base[PrimaryStats.Vit] = 9;
        sheet.Get(DerivedStats.Def).ShouldBe(900);

        sheet.Base.SetListed(DerivedStats.Def, 10);
        sheet.Get(DerivedStats.Def).ShouldBe(10);

        sheet.Modifiers.Add("status:shred", DerivedStats.Def, ModifierOp.Percent, -50);
        sheet.Get(DerivedStats.Def).ShouldBe(5);

        sheet.Modifiers.Add("status:rust", DerivedStats.Def, ModifierOp.Flat, -4);
        sheet.Get(DerivedStats.Def).ShouldBe(3);   // (10 - 4) × (100 - 50) / 100

        sheet.Modifiers.RemoveBySource("status:shred").ShouldBe(1);
        sheet.Modifiers.RemoveBySource("status:rust").ShouldBe(1);
        sheet.Get(DerivedStats.Def).ShouldBe(10);
    }

    [Theory]
    [InlineData(0.07)]
    [InlineData(4.35)]
    [InlineData(1.1)]
    [InlineData(1e-17)]
    [InlineData(123456789.123456789)]
    public void A_listed_value_without_flat_or_percent_is_that_number_bit_for_bit(double listed)
    {
        var sheet = Sheet((DerivedStats.MoveSpeed, "3.5"));
        sheet.Base.SetListed(DerivedStats.MoveSpeed, listed);

        BitConverter.DoubleToInt64Bits(sheet.Get(DerivedStats.MoveSpeed)).ShouldBe(BitConverter.DoubleToInt64Bits(listed));

        // Modifiers that cancel out, or that are on another stat, change nothing either.
        sheet.Modifiers.Add("a", DerivedStats.MoveSpeed, ModifierOp.Percent, 20);
        sheet.Modifiers.Add("b", DerivedStats.MoveSpeed, ModifierOp.Percent, -20);
        sheet.Modifiers.Add("c", DerivedStats.Atk, ModifierOp.Flat, 5);
        BitConverter.DoubleToInt64Bits(sheet.Get(DerivedStats.MoveSpeed)).ShouldBe(BitConverter.DoubleToInt64Bits(listed));
    }

    [Fact]
    public void An_override_modifier_still_replaces_the_final_value_of_a_listed_stat_and_the_latest_wins()
    {
        var sheet = Sheet();
        sheet.Base.SetListed(DerivedStats.MoveSpeed, 3);
        sheet.Modifiers.Add("status:slow", DerivedStats.MoveSpeed, ModifierOp.Percent, -50);
        sheet.Modifiers.Add("status:root", DerivedStats.MoveSpeed, ModifierOp.Override, 0);
        sheet.Get(DerivedStats.MoveSpeed).ShouldBe(0);

        sheet.Modifiers.Add("status:haste", DerivedStats.MoveSpeed, ModifierOp.Override, 9);
        sheet.Get(DerivedStats.MoveSpeed).ShouldBe(9);

        sheet.Modifiers.RemoveBySource("status:haste");
        sheet.Modifiers.RemoveBySource("status:root");
        sheet.Get(DerivedStats.MoveSpeed).ShouldBe(1.5);
    }

    [Fact]
    public void An_override_without_a_listed_value_ignores_flat_and_percent_as_it_always_did()
    {
        // The player's case (equipment, statuses): VOCABULARY "Modifier ops" is unchanged by T-1030.
        var sheet = Sheet((DerivedStats.Def, "vit"));
        sheet.Base[PrimaryStats.Vit] = 40;
        sheet.Modifiers.Add("status:stone", DerivedStats.Def, ModifierOp.Override, 7);
        sheet.Modifiers.Add("status:shred", DerivedStats.Def, ModifierOp.Percent, -50);
        sheet.Modifiers.Add("equip:armor", DerivedStats.Def, ModifierOp.Flat, 5);

        sheet.Get(DerivedStats.Def).ShouldBe(7);

        sheet.Modifiers.RemoveBySource("status:stone");
        sheet.Get(DerivedStats.Def).ShouldBe(22.5);   // (40 + 5) × 50 / 100
    }

    [Fact]
    public void Later_formulas_read_the_final_value_of_a_listed_stat()
    {
        var sheet = Sheet((DerivedStats.MaxHp, "100"), (DerivedStats.HpRegen, "max_hp / 10"));
        sheet.Base.SetListed(DerivedStats.MaxHp, 240);
        sheet.Get(DerivedStats.HpRegen).ShouldBe(24);

        sheet.Modifiers.Add("status:frail", DerivedStats.MaxHp, ModifierOp.Percent, -25);
        sheet.Get(DerivedStats.MaxHp).ShouldBe(180);
        sheet.GetInt(DerivedStats.MaxHp).ShouldBe(180);
        sheet.Get(DerivedStats.HpRegen).ShouldBe(18);
    }

    [Fact]
    public void Listing_and_clearing_mark_the_sheet_stale_only_when_something_changes()
    {
        var sheet = Sheet((DerivedStats.Atk, "str * 2"));
        sheet.Base[PrimaryStats.Str] = 6;
        var index = StatIndex.IndexOf(DerivedStats.Atk);
        sheet.Base.TryGetListed(index, out _).ShouldBeFalse();

        var version = sheet.Version;
        sheet.Base.SetListed(index, 26);
        sheet.Version.ShouldNotBe(version);
        sheet.Base.TryGetListed(index, out var listed).ShouldBeTrue();
        listed.ShouldBe(26);
        sheet.Get(index).ShouldBe(26);

        version = sheet.Version;
        sheet.Base.SetListed(index, 26);
        sheet.Version.ShouldBe(version, "the same value again is no change");

        sheet.Base.ClearListed(index);
        sheet.Version.ShouldNotBe(version);
        sheet.Get(index).ShouldBe(12);

        version = sheet.Version;
        sheet.Base.ClearListed(index);
        sheet.Version.ShouldBe(version);
    }

    [Fact]
    public void A_listed_zero_is_listed_and_a_non_finite_value_is_stored_as_zero()
    {
        var sheet = Sheet((DerivedStats.Def, "50"));
        sheet.Base.SetListed(DerivedStats.Def, 0);
        sheet.Get(DerivedStats.Def).ShouldBe(0);   // gel slime's "def: 0" is not "use the formula"
        sheet.Modifiers.Add("status:armor", DerivedStats.Def, ModifierOp.Flat, 3);
        sheet.Get(DerivedStats.Def).ShouldBe(3);

        sheet.Base.SetListed(DerivedStats.Mdef, double.NaN);
        sheet.Base.TryGetListed(StatIndex.IndexOf(DerivedStats.Mdef), out var value).ShouldBeTrue();
        value.ShouldBe(0);
    }

    [Fact]
    public void A_primary_stat_cannot_be_listed()
    {
        var sheet = Sheet();
        Should.Throw<ArgumentException>(() => sheet.Base.SetListed(PrimaryStats.Str, 5));
        Should.Throw<ArgumentException>(() => sheet.Base.ClearListed(StatIndex.IndexOf(PrimaryStats.Str)));
        Should.Throw<ArgumentOutOfRangeException>(() => sheet.Base.SetListed(StatIndex.Count, 5));
        sheet.Base.TryGetListed(StatIndex.IndexOf(PrimaryStats.Str), out _).ShouldBeFalse();
    }
}
