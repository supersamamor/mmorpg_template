using Game.Content.Simulation;
using Game.Shared.Combat;
using Game.Shared.Random;
using Game.Shared.Stats;
using Game.Shared.Vocabulary;
using Game.Shared.War;
using Game.Tests.World;
using Xunit.Abstractions;

namespace Game.Tests.War;

/// <summary>
/// T-1026, balance (BALANCING.md "Guild war"): what <c>war.pvp_damage_percent</c> makes of a fight between two characters of the sample content. Auto-attacks
/// only, through the resolver and the formulas monsters are fought with, a character against its own copy (the job's best weapon, points spread evenly): how
/// many swings a fighter stands at the content's scale and at 100. Skills hit harder; this is the floor the scale was chosen from.
/// </summary>
public sealed class WarBalanceTests(ITestOutputHelper output)
{
    private static (double PerSwing, int MaxHp, double Aspd) Fight(BalanceSimulator simulator, string job, int level, int percent)
    {
        var attacker = simulator.Character(job, level);
        var defender = simulator.Character(job, level);
        var resolver = new CombatResolver(simulator.Combat, new Pcg32Random(1026, 7));
        var attack = new AttackContext { Attacker = attacker.Sheet, Defender = defender.Sheet, WeaponAtk = attacker.Weapon?.Equip?.WeaponAtk ?? 0, AttackerElement = attacker.Weapon?.Equip?.Element };
        const int swings = 4000;
        long total = 0;
        for (var i = 0; i < swings; i++) total += WarRules.PvpDamage(resolver.Resolve(attack).Damage, percent);
        return ((double)total / swings, (int)defender.Sheet.Get(DerivedStats.MaxHp), attacker.Sheet.Get(DerivedStats.Aspd));
    }

    [Theory]
    [InlineData("job.wanderer", 1)]
    [InlineData("job.warden", 20)]
    [InlineData("job.spellbinder", 20)]
    [InlineData("job.warden", 40)]
    [InlineData("job.company_nurse", 40)]
    [InlineData("job.sales_marketing", 40)]
    public void At_the_contents_scale_a_fighter_stands_several_swings_of_its_equal(string job, int level)
    {
        var simulator = new BalanceSimulator(TestGrids.SampleContent);
        var percent = TestGrids.SampleContent.Balance.War.PvpDamagePercent;
        percent.ShouldBe(40);
        var full = Fight(simulator, job, level, 100);
        var scaled = Fight(simulator, job, level, percent);
        var (swingsFull, swingsScaled) = (full.MaxHp / Math.Max(1, full.PerSwing), scaled.MaxHp / Math.Max(1, scaled.PerSwing));
        output.WriteLine($"{job} level {level}: max HP {scaled.MaxHp}, aspd {scaled.Aspd:0.00}; at 100%: {full.PerSwing:0.0} a swing, {swingsFull:0.0} swings, {swingsFull / full.Aspd:0.0} s; " +
            $"at {percent}%: {scaled.PerSwing:0.0} a swing, {swingsScaled:0.0} swings, {swingsScaled / scaled.Aspd:0.0} s");
        scaled.PerSwing.ShouldBeLessThanOrEqualTo(full.PerSwing);
        swingsScaled.ShouldBeGreaterThanOrEqualTo(4, "nobody is fought down by its equal's auto-attacks in under four swings");
        (swingsScaled / scaled.Aspd).ShouldBeLessThan(180, "and a duel of equals ends well inside a match");
    }
}
