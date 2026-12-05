using Game.Shared.Definitions;
using Game.Shared.Effects;

namespace Game.Tests.Validation;

/// <summary>T-501: an effect the runner cannot run where it stands is a load error (<see cref="EffectSupport"/>, the <c>effect</c> rule).</summary>
public class EffectRuleTests
{
    public static TheoryData<string, EffectDef, EffectSite, bool> Refused => new()
    {
        { "modify_stat in a skill", new ModifyStatEffect(), EffectSite.EntitySkill, false },
        { "modify_stat in on_tick", new ModifyStatEffect(), EffectSite.StatusOnTick, false },
        { "an area in an area", new AreaEffect(), EffectSite.SelfSkill, true },
        { "teleport in a status", new TeleportEffect { ToSavePoint = true }, EffectSite.StatusOnTick, false },
        { "teleport to another map without a cell", new TeleportEffect { MapId = "map.x" }, EffectSite.Item, false },
        { "summon in an area", new SummonEffect { MonsterId = "monster.x" }, EffectSite.GroundSkill, true },
        { "knockback of oneself", new KnockbackEffect(), EffectSite.Item, false },
        { "damage aimed at a cell", new DamageEffect(), EffectSite.GroundSkill, false },
        { "ignore_def above 1", new DamageEffect { IgnoreDef = "1.01" }, EffectSite.EntitySkill, false },
        { "ignore_def below 0", new DamageEffect { IgnoreDef = "-1" }, EffectSite.StatusOnTick, false },
        { "ignore_def a constant expression above 1", new DamageEffect { IgnoreDef = "max(2, 1)" }, EffectSite.GroundSkill, true },
        { "modify_stat in on_lethal", new ModifyStatEffect(), EffectSite.StatusOnLethal, false },
        { "modify_stat in on_struck", new ModifyStatEffect(), EffectSite.StatusOnStruck, false },
        { "teleport in on_lethal", new TeleportEffect { ToSavePoint = true }, EffectSite.StatusOnLethal, false },
        { "summon in on_struck", new SummonEffect { MonsterId = "monster.x" }, EffectSite.StatusOnStruck, false },
        { "reset_stats in on_lethal", new ResetStatsEffect(), EffectSite.StatusOnLethal, false },
        { "knockback of oneself in on_lethal", new KnockbackEffect(), EffectSite.StatusOnLethal, false },
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public void Is_refused(string what, EffectDef effect, EffectSite site, bool inArea) =>
        EffectSupport.Check(effect, site, inArea).ShouldNotBeNull(what);

    [Fact]
    public void Allows_what_the_sample_data_does()
    {
        EffectSupport.Check(new ModifyStatEffect(), EffectSite.StatusOnApply, false).ShouldBeNull();
        EffectSupport.Check(new DamageEffect(), EffectSite.GroundSkill, true).ShouldBeNull();
        EffectSupport.Check(new KnockbackEffect(), EffectSite.SelfSkill, true).ShouldBeNull();   // shockwave: inside its area
        EffectSupport.Check(new ApplyStatusEffect { StatusId = "status.a" }, EffectSite.StatusOnApply, false, "status.b").ShouldBeNull();
        EffectSupport.Check(new ApplyStatusEffect { StatusId = "status.a" }, EffectSite.StatusOnApply, false, "status.a").ShouldNotBeNull();
        EffectSupport.Check(new AreaEffect { Friendly = false }, EffectSite.GroundSkill, false, skillFriendly: true).ShouldNotBeNull();
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("0.35")]
    [InlineData("level * 0.5")]     // computed: the resolver clamps it
    [InlineData("t_def / 100")]
    [InlineData("nonsense +")]      // a formula that does not parse is the formula rule's error, reported once there
    public void Allows_the_damage_options_of_T1001(string ignoreDef)
    {
        var effect = new DamageEffect { IgnoreDef = ignoreDef, AlwaysCrit = true, TrueDamage = true };
        EffectSupport.Check(effect, EffectSite.EntitySkill, false).ShouldBeNull();
        EffectSupport.Check(effect, EffectSite.StatusOnTick, false).ShouldBeNull();
        EffectSupport.Check(effect, EffectSite.GroundSkill, true).ShouldBeNull();
    }

    // ---- T-1002: the damage-intake fields of a status ----

    [Fact]
    public void A_status_may_not_apply_itself_from_on_lethal_or_on_struck()
    {
        var self = new ApplyStatusEffect { StatusId = "status.a" };
        EffectSupport.Check(self, EffectSite.StatusOnLethal, false, "status.a").ShouldNotBeNull();
        EffectSupport.Check(self, EffectSite.StatusOnStruck, false, "status.a").ShouldNotBeNull();
        EffectSupport.Check(self, EffectSite.StatusOnStruck, true, "status.a").ShouldNotBeNull();   // inside an area too
        EffectSupport.Check(self, EffectSite.StatusOnLethal, false, "status.b").ShouldBeNull();
    }

    [Fact]
    public void Allows_what_the_reactions_are_for()
    {
        EffectSupport.Check(new HealEffect { Amount = "max_hp * 0.15" }, EffectSite.StatusOnLethal, false).ShouldBeNull();
        EffectSupport.Check(new RemoveStatusEffect { Tags = ["debuff"] }, EffectSite.StatusOnLethal, false).ShouldBeNull();
        EffectSupport.Check(new DamageEffect { Magic = true }, EffectSite.StatusOnStruck, false).ShouldBeNull();
        EffectSupport.Check(new KnockbackEffect(), EffectSite.StatusOnStruck, false).ShouldBeNull();   // pushes the attacker away from the bearer
        EffectSupport.Check(new AreaEffect { Radius = 1 }, EffectSite.StatusOnStruck, false).ShouldBeNull();
    }

    private static StatusDef Status() => new() { Id = "status.x", Name = "X" };

    public static TheoryData<string, StatusDef, string> BadIntake => new()
    {
        { "absorb of 0", Status() with { Absorb = "0" }, "absorb" },
        { "absorb below 0", Status() with { Absorb = "-50" }, "absorb" },
        { "redirect above 1", Status() with { Redirect = "1.5", RedirectRange = 3 }, "redirect" },
        { "redirect below 0", Status() with { Redirect = "0 - 0.1", RedirectRange = 3 }, "redirect" },
        { "redirect without a range", Status() with { Redirect = "0.5" }, "redirect_range" },
        { "redirect with a negative range", Status() with { Redirect = "0.5", RedirectRange = -1 }, "redirect_range" },
        { "a redirect range without redirect", Status() with { RedirectRange = 3 }, "redirect_range" },
        { "a negative lethal cooldown", Status() with { OnLethal = [new HealEffect()], LethalCooldownMs = -1 }, "lethal_cooldown_ms" },
        { "a lethal cooldown without on_lethal", Status() with { LethalCooldownMs = 180000 }, "lethal_cooldown_ms" },
        { "a struck range of 0", Status() with { OnStruck = [new DamageEffect()], StruckRange = 0 }, "struck_range" },
        { "a struck range without on_struck", Status() with { StruckRange = 3 }, "struck_range" },
        { "immune with absorb", Status() with { Immune = true, Absorb = "100" }, "absorb" },
        { "immune with redirect", Status() with { Immune = true, Redirect = "0.5", RedirectRange = 3 }, "redirect" },
        { "immune with on_lethal", Status() with { Immune = true, OnLethal = [new HealEffect()] }, "on_lethal" },
    };

    [Theory]
    [MemberData(nameof(BadIntake))]
    public void An_intake_field_that_cannot_work_is_refused_with_its_path(string what, StatusDef status, string path)
    {
        var problem = EffectSupport.CheckIntake(status).ShouldHaveSingleItem(what);
        problem.Key.ShouldBe(path, what);
        problem.Value.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public void Allows_the_intake_fields_as_the_class_list_needs_them()
    {
        EffectSupport.CheckIntake(Status()).ShouldBeEmpty();
        EffectSupport.CheckIntake(Status() with { Absorb = "200 + level * 80 + int * 2" }).ShouldBeEmpty();
        EffectSupport.CheckIntake(Status() with { Absorb = "1" }).ShouldBeEmpty();
        EffectSupport.CheckIntake(Status() with { Immune = true, OnStruck = [new DamageEffect()] }).ShouldBeEmpty();
        EffectSupport.CheckIntake(Status() with { Redirect = "1", RedirectRange = 1 }).ShouldBeEmpty();
        EffectSupport.CheckIntake(Status() with { Redirect = "0.2 + level * 0.1", RedirectRange = 6 }).ShouldBeEmpty();   // computed: clamped when applied
        EffectSupport.CheckIntake(Status() with { OnLethal = [new HealEffect()], LethalCooldownMs = 180000 }).ShouldBeEmpty();
        EffectSupport.CheckIntake(Status() with { OnLethal = [new HealEffect()] }).ShouldBeEmpty();   // no cooldown: content may end the status itself
        EffectSupport.CheckIntake(Status() with { OnStruck = [new DamageEffect()], StruckRange = 4 }).ShouldBeEmpty();
        EffectSupport.CheckIntake(Status() with { Absorb = "nonsense +" }).ShouldBeEmpty();   // the formula rule's error, reported once there
    }
}
