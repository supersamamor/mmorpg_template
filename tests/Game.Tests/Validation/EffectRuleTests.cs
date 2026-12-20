using Game.Shared.Definitions;
using Game.Shared.Effects;
using Game.Shared.Vocabulary;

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
        // T-1003
        { "interrupt of oneself by a consumable", new InterruptEffect(), EffectSite.Item, false },
        { "interrupt of oneself by a self skill", new InterruptEffect(), EffectSite.SelfSkill, false },
        { "interrupt of oneself in on_lethal", new InterruptEffect(), EffectSite.StatusOnLethal, false },
        { "interrupt aimed at a cell", new InterruptEffect(), EffectSite.GroundSkill, false },
        { "leech_hp below 0", new DamageEffect { LeechHp = "-0.5" }, EffectSite.EntitySkill, false },
        { "leech_sp a constant expression below 0", new DamageEffect { LeechSp = "0.2 - 1" }, EffectSite.StatusOnTick, false },
        { "leech from oneself", new DamageEffect { LeechHp = "0.5" }, EffectSite.SelfSkill, false },
        { "a computed leech from oneself", new DamageEffect { LeechSp = "level * 0.1" }, EffectSite.Item, false },
        { "max_count of 0", new RemoveStatusEffect { Debuff = false, MaxCount = 0 }, EffectSite.EntitySkill, false },
        { "a negative max_count", new RemoveStatusEffect { Tags = ["poison"], MaxCount = -1 }, EffectSite.Item, false },
        { "t_stacks without stacks_of", new DamageEffect { Multiplier = "1 + t_stacks" }, EffectSite.EntitySkill, false },
        { "stacks in a leech without stacks_of", new DamageEffect { LeechHp = "0.1 * stacks" }, EffectSite.EntitySkill, false },
        { "stacks in a heal without stacks_of", new HealEffect { Amount = "10 * stacks" }, EffectSite.Item, false },
        { "t_stacks in a restore_sp without stacks_of", new RestoreSpEffect { Amount = "t_stacks" }, EffectSite.StatusOnTick, false },
        { "stacks_of that no formula reads", new DamageEffect { StacksOf = "status.a" }, EffectSite.EntitySkill, false },
        { "stacks_of on a heal that no formula reads", new HealEffect { Amount = "10", StacksOf = "status.a" }, EffectSite.Item, false },
        // T-1004
        { "taunt of oneself by a consumable", new TauntEffect { DurationMs = "3000" }, EffectSite.Item, false },
        { "taunt of oneself by a service", new TauntEffect { DurationMs = "3000" }, EffectSite.Service, false },
        { "taunt of oneself by a self skill", new TauntEffect { DurationMs = "3000" }, EffectSite.SelfSkill, false },
        { "taunt of oneself in on_lethal", new TauntEffect { DurationMs = "3000" }, EffectSite.StatusOnLethal, false },
        { "taunt aimed at a cell", new TauntEffect { DurationMs = "3000" }, EffectSite.GroundSkill, false },
        { "taunt without a duration", new TauntEffect(), EffectSite.EntitySkill, false },
        { "taunt with a duration below 1", new TauntEffect { DurationMs = "0.5" }, EffectSite.EntitySkill, false },
        { "taunt with a negative constant duration in an area", new TauntEffect { DurationMs = "1000 - 2000" }, EffectSite.SelfSkill, true },
        // T-1005
        { "pull of oneself by a consumable", new PullEffect(), EffectSite.Item, false },
        { "pull of oneself by a service", new PullEffect(), EffectSite.Service, false },
        { "pull of oneself by a self skill", new PullEffect(), EffectSite.SelfSkill, false },
        { "pull of oneself in on_lethal", new PullEffect(), EffectSite.StatusOnLethal, false },
        { "pull aimed at a cell", new PullEffect(), EffectSite.GroundSkill, false },
        { "pull of 0 cells", new PullEffect { Cells = 0 }, EffectSite.EntitySkill, false },
        { "pull of negative cells in an area", new PullEffect { Cells = -2 }, EffectSite.SelfSkill, true },
        { "behind_target in a self skill", new TeleportEffect { Mode = "behind_target" }, EffectSite.SelfSkill, false },
        { "behind_target in a ground skill", new TeleportEffect { Mode = "behind_target" }, EffectSite.GroundSkill, false },
        { "behind_target in a consumable", new TeleportEffect { Mode = "behind_target" }, EffectSite.Item, false },
        { "behind_target in a service", new TeleportEffect { Mode = "behind_target" }, EffectSite.Service, false },
        { "behind_target with cells", new TeleportEffect { Mode = "behind_target", Cells = 2 }, EffectSite.EntitySkill, false },
        { "behind_target in a status", new TeleportEffect { Mode = "behind_target" }, EffectSite.StatusOnStruck, false },
        { "behind_target in an area", new TeleportEffect { Mode = "behind_target" }, EffectSite.EntitySkill, true },
        { "away without cells", new TeleportEffect { Mode = "away" }, EffectSite.EntitySkill, false },
        { "away with negative cells", new TeleportEffect { Mode = "away", Cells = -1 }, EffectSite.SelfSkill, false },
        { "away in a status", new TeleportEffect { Mode = "away", Cells = 2 }, EffectSite.StatusOnTick, false },
        { "away in an area", new TeleportEffect { Mode = "away", Cells = 2 }, EffectSite.GroundSkill, true },
        { "a mode beside to_save_point", new TeleportEffect { Mode = "away", Cells = 2, ToSavePoint = true }, EffectSite.EntitySkill, false },
        { "a mode beside a cell", new TeleportEffect { Mode = "behind_target", X = 3, Y = 4 }, EffectSite.EntitySkill, false },
        { "a mode beside a map", new TeleportEffect { Mode = "away", Cells = 2, MapId = "map.x" }, EffectSite.EntitySkill, false },
        { "cells without a mode", new TeleportEffect { X = 3, Y = 4, Cells = 2 }, EffectSite.SelfSkill, false },
        { "cells on a random teleport", new TeleportEffect { Cells = 1 }, EffectSite.Item, false },
        // T-1006
        { "teleport in a trigger", new TeleportEffect { ToSavePoint = true }, EffectSite.TriggerSelf, false },
        { "a blink in a trigger", new TeleportEffect { Mode = "away", Cells = 2 }, EffectSite.TriggerOther, false },
        { "summon in a trigger", new SummonEffect { MonsterId = "monster.x" }, EffectSite.TriggerParty, false },
        { "modify_stat in a trigger", new ModifyStatEffect(), EffectSite.TriggerSelf, false },
        { "reset_skills in a trigger", new ResetSkillsEffect(), EffectSite.TriggerSelf, false },
        { "knockback of the owner", new KnockbackEffect(), EffectSite.TriggerSelf, false },
        { "pull of the owner's party", new PullEffect(), EffectSite.TriggerParty, false },
        { "interrupt of the owner", new InterruptEffect(), EffectSite.TriggerSelf, false },
        { "taunt of the owner's party", new TauntEffect { DurationMs = "3000" }, EffectSite.TriggerParty, false },
        { "leech from the owner itself", new DamageEffect { LeechHp = "0.5" }, EffectSite.TriggerSelf, false },
        { "an area in an area in a trigger", new AreaEffect(), EffectSite.TriggerOther, true },
        { "reduce_cooldown of nothing", new ReduceCooldownEffect(), EffectSite.EntitySkill, false },
        { "reduce_cooldown of a constant nothing", new ReduceCooldownEffect { Ms = "0", Percent = "10 - 10" }, EffectSite.Item, false },
        { "reduce_cooldown by a negative time", new ReduceCooldownEffect { Ms = "-1" }, EffectSite.SelfSkill, false },
        { "reduce_cooldown by more than the whole", new ReduceCooldownEffect { Percent = "100.5" }, EffectSite.StatusOnTick, false },
        { "reduce_cooldown by a negative share", new ReduceCooldownEffect { Percent = "-5" }, EffectSite.TriggerSelf, false },
        { "reduce_cooldown aimed at a cell", new ReduceCooldownEffect { Ms = "500" }, EffectSite.GroundSkill, false },
        { "a fixed amount of 0", new DamageEffect { Amount = "0" }, EffectSite.EntitySkill, false },
        { "a negative fixed amount", new DamageEffect { Amount = "5 - 10" }, EffectSite.TriggerOther, false },
        { "a fixed amount beside a multiplier", new DamageEffect { Amount = "5", Multiplier = "2" }, EffectSite.EntitySkill, false },
        { "a fixed amount beside magic", new DamageEffect { Amount = "5", Magic = true }, EffectSite.EntitySkill, false },
        { "a fixed amount beside an element", new DamageEffect { Amount = "5", Element = "fire" }, EffectSite.EntitySkill, false },
        { "a fixed amount beside true_damage", new DamageEffect { Amount = "5", TrueDamage = true }, EffectSite.TriggerOther, false },
        { "a fixed amount beside always_crit", new DamageEffect { Amount = "5", AlwaysCrit = true }, EffectSite.EntitySkill, false },
        { "a fixed amount beside ignore_def", new DamageEffect { Amount = "5", IgnoreDef = "0.5" }, EffectSite.EntitySkill, false },
        { "a fixed amount beside hits", new DamageEffect { Amount = "5", Hits = 3 }, EffectSite.EntitySkill, false },
        { "stacks in a fixed amount without stacks_of", new DamageEffect { Amount = "5 * t_stacks" }, EffectSite.EntitySkill, false },
        // T-1022
        { "open_service in a skill aimed at somebody", new OpenServiceEffect { Service = ServiceIds.Refine }, EffectSite.EntitySkill, false },
        { "open_service aimed at a cell", new OpenServiceEffect { Service = ServiceIds.Refine }, EffectSite.GroundSkill, false },
        { "open_service in a consumable", new OpenServiceEffect { Service = ServiceIds.Refine }, EffectSite.Item, false },
        { "open_service in a dialogue's run_effects", new OpenServiceEffect { Service = ServiceIds.Refine }, EffectSite.Service, false },
        { "open_service in a status", new OpenServiceEffect { Service = ServiceIds.Refine }, EffectSite.StatusOnApply, false },
        { "open_service in a trigger", new OpenServiceEffect { Service = ServiceIds.Refine }, EffectSite.TriggerSelf, false },
        { "open_service in an area", new OpenServiceEffect { Service = ServiceIds.Refine }, EffectSite.SelfSkill, true },
        { "open_service of a shop, which sells its NPC's stock", new OpenServiceEffect { Service = ServiceIds.Shop }, EffectSite.SelfSkill, false },
        { "open_service of the storage, which is a place", new OpenServiceEffect { Service = ServiceIds.Storage }, EffectSite.SelfSkill, false },
    };

    [Fact]
    public void Allows_open_service_of_refine_directly_in_a_skill_the_caster_uses_on_itself_and_nowhere_inside_another_effect()
    {
        EffectSupport.Check(new OpenServiceEffect { Service = ServiceIds.Refine }, EffectSite.SelfSkill, false).ShouldBeNull();
        ServiceIds.BySkill.Ordered.ShouldBe([ServiceIds.Refine, ServiceIds.Vending]);   // T-1024: a vending stall needs no NPC either
        EffectSupport.Check(new OpenServiceEffect { Service = ServiceIds.Vending }, EffectSite.SelfSkill, false).ShouldBeNull();
        // A service that does not exist is the vocabulary rule's error (vocab.unknown), reported once, not here as well.
        EffectSupport.Check(new OpenServiceEffect { Service = "forge" }, EffectSite.SelfSkill, false).ShouldBeNull();
        EffectSupport.Check(new OpenServiceEffect { Service = ServiceIds.Refine }, EffectSite.SelfSkill, false, parent: EffectTypes.Random).ShouldNotBeNull("one of a random's choices");
        EffectSupport.Check(new OpenServiceEffect { Service = ServiceIds.Refine }, EffectSite.SelfSkill, false, parent: EffectTypes.Chain).ShouldNotBeNull("in a chain");
    }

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

    // ---- T-1004: taunt ----

    [Fact]
    public void Allows_a_taunt_where_it_can_have_an_enemy_monster_as_its_target()
    {
        var taunt = new TauntEffect { DurationMs = "2000 + level * 500" };
        EffectSupport.Check(taunt, EffectSite.EntitySkill, false, skillFriendly: false).ShouldBeNull();
        EffectSupport.Check(taunt, EffectSite.SelfSkill, true, skillFriendly: false, areaFriendly: false).ShouldBeNull();     // an AoE taunt around the caster
        EffectSupport.Check(taunt, EffectSite.GroundSkill, true, skillFriendly: false, areaFriendly: false).ShouldBeNull();   // or on the ground
        EffectSupport.Check(taunt, EffectSite.Item, true, areaFriendly: false).ShouldBeNull();                                // a consumable's hostile area
        EffectSupport.Check(taunt, EffectSite.StatusOnApply, false).ShouldBeNull();     // the applier taunts the bearer
        EffectSupport.Check(taunt, EffectSite.StatusOnTick, false).ShouldBeNull();      // again every tick
        EffectSupport.Check(taunt, EffectSite.StatusOnStruck, false).ShouldBeNull();    // the bearer taunts whoever hit it
        EffectSupport.Check(taunt, EffectSite.StatusOnLethal, true, areaFriendly: false).ShouldBeNull();
        EffectSupport.Check(new TauntEffect { DurationMs = "1" }, EffectSite.EntitySkill, false).ShouldBeNull();
        EffectSupport.Check(new TauntEffect { DurationMs = "level - 1" }, EffectSite.EntitySkill, false).ShouldBeNull();      // computed: decided when it runs
        EffectSupport.Check(new TauntEffect { DurationMs = "nonsense +" }, EffectSite.EntitySkill, false).ShouldBeNull();     // the formula rule's error
    }

    [Fact]
    public void Refuses_a_taunt_whose_targets_are_the_casters_own_side()
    {
        var taunt = new TauntEffect { DurationMs = "3000" };
        EffectSupport.Check(taunt, EffectSite.EntitySkill, false, skillFriendly: true).ShouldNotBeNull();
        EffectSupport.Check(taunt, EffectSite.SelfSkill, true, skillFriendly: true, areaFriendly: true).ShouldNotBeNull();
        EffectSupport.Check(taunt, EffectSite.Item, true, areaFriendly: true).ShouldNotBeNull();              // a consumable's friendly area
        EffectSupport.Check(taunt, EffectSite.StatusOnTick, true, areaFriendly: true).ShouldNotBeNull();
        EffectSupport.Check(taunt, EffectSite.EntitySkill, false, skillFriendly: true)!.ShouldContain("own side");
        EffectSupport.Check(taunt, EffectSite.SelfSkill, false)!.ShouldContain("caster itself");
        EffectSupport.Check(new TauntEffect(), EffectSite.EntitySkill, false)!.ShouldContain("duration_ms");
    }

    // ---- T-1003: interrupt, leech, max_count, stacks_of ----

    [Fact]
    public void Allows_the_status_rules_of_T1003_where_they_can_work()
    {
        EffectSupport.Check(new InterruptEffect(), EffectSite.EntitySkill, false).ShouldBeNull();
        EffectSupport.Check(new InterruptEffect(), EffectSite.GroundSkill, true).ShouldBeNull();       // an area interrupt
        EffectSupport.Check(new InterruptEffect(), EffectSite.SelfSkill, true).ShouldBeNull();         // around the caster
        EffectSupport.Check(new InterruptEffect(), EffectSite.StatusOnApply, false).ShouldBeNull();    // the applier interrupts the bearer
        EffectSupport.Check(new InterruptEffect(), EffectSite.StatusOnStruck, false).ShouldBeNull();   // the bearer interrupts its attacker

        var leech = new DamageEffect { LeechHp = "0.5", LeechSp = "level * 0.05" };
        EffectSupport.Check(leech, EffectSite.EntitySkill, false).ShouldBeNull();
        EffectSupport.Check(leech, EffectSite.StatusOnTick, false).ShouldBeNull();     // a drain tether: to the applier
        EffectSupport.Check(leech, EffectSite.SelfSkill, true).ShouldBeNull();         // an area around the caster hits others
        EffectSupport.Check(new DamageEffect { LeechHp = "0", LeechSp = "0" }, EffectSite.Item, false).ShouldBeNull();   // the defaults leech nothing
        EffectSupport.Check(new DamageEffect { LeechHp = "nonsense +" }, EffectSite.EntitySkill, false).ShouldBeNull();   // the formula rule's error

        EffectSupport.Check(new RemoveStatusEffect { Debuff = false, MaxCount = 1 }, EffectSite.EntitySkill, false).ShouldBeNull();
        EffectSupport.Check(new RemoveStatusEffect { Tags = ["poison"], Debuff = true }, EffectSite.Item, false).ShouldBeNull();

        EffectSupport.Check(new DamageEffect { Multiplier = "1 + t_stacks * 0.5", StacksOf = "status.a" }, EffectSite.EntitySkill, false).ShouldBeNull();
        EffectSupport.Check(new DamageEffect { LeechHp = "0.1 * stacks", StacksOf = "status.a" }, EffectSite.StatusOnTick, false).ShouldBeNull();
        EffectSupport.Check(new HealEffect { Amount = "10 * stacks", StacksOf = "status.a" }, EffectSite.Item, false).ShouldBeNull();
        EffectSupport.Check(new RestoreSpEffect { Amount = "t_stacks", StacksOf = "status.a" }, EffectSite.StatusOnTick, false).ShouldBeNull();
    }

    [Fact]
    public void A_status_that_is_immune_cannot_break_on_damage()
    {
        var problem = EffectSupport.CheckIntake(Status() with { Immune = true, BreaksOnDamage = true }).ShouldHaveSingleItem();
        problem.Key.ShouldBe("breaks_on_damage");

        EffectSupport.CheckIntake(Status() with { BreaksOnDamage = true, PreventsMove = true }).ShouldBeEmpty();
        EffectSupport.CheckIntake(Status() with { BreaksOnDamage = true, Absorb = "100" }).ShouldBeEmpty();   // breaks only once the pool lets damage through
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

    // ---- T-1005: pull, teleport modes ----

    [Fact]
    public void Allows_a_pull_wherever_its_target_is_not_the_caster()
    {
        var pull = new PullEffect { Cells = 3 };
        EffectSupport.Check(pull, EffectSite.EntitySkill, false, skillFriendly: false).ShouldBeNull();
        EffectSupport.Check(pull, EffectSite.EntitySkill, false, skillFriendly: true).ShouldBeNull();                        // an ally pulled to safety
        EffectSupport.Check(pull, EffectSite.SelfSkill, true, skillFriendly: false, areaFriendly: false).ShouldBeNull();     // a vortex around the caster
        EffectSupport.Check(pull, EffectSite.GroundSkill, true, skillFriendly: false, areaFriendly: false).ShouldBeNull();   // or around a cell
        EffectSupport.Check(pull, EffectSite.Item, true, areaFriendly: false).ShouldBeNull();
        EffectSupport.Check(pull, EffectSite.StatusOnApply, false).ShouldBeNull();     // the applier pulls the bearer
        EffectSupport.Check(pull, EffectSite.StatusOnTick, false).ShouldBeNull();      // a leash
        EffectSupport.Check(pull, EffectSite.StatusOnStruck, false).ShouldBeNull();    // the bearer pulls whoever hit it
        EffectSupport.Check(new PullEffect(), EffectSite.EntitySkill, false).ShouldBeNull();   // cells defaults to 1
    }

    [Fact]
    public void Allows_the_teleport_modes_directly_in_a_skill_that_gives_them_what_they_need()
    {
        var behind = new TeleportEffect { Mode = "behind_target" };
        EffectSupport.Check(behind, EffectSite.EntitySkill, false, skillFriendly: false).ShouldBeNull();
        EffectSupport.Check(behind, EffectSite.EntitySkill, false, skillFriendly: true).ShouldBeNull();   // behind an ally

        var away = new TeleportEffect { Mode = "away", Cells = 3 };
        EffectSupport.Check(away, EffectSite.EntitySkill, false, skillFriendly: false).ShouldBeNull();    // away from the target
        EffectSupport.Check(away, EffectSite.GroundSkill, false).ShouldBeNull();                          // away from the cell
        EffectSupport.Check(away, EffectSite.SelfSkill, false, skillFriendly: true).ShouldBeNull();       // backwards
        EffectSupport.Check(away, EffectSite.Item, false).ShouldBeNull();
        EffectSupport.Check(away, EffectSite.Service, false).ShouldBeNull();

        // An unknown mode is the vocabulary rule's error, reported once there.
        EffectSupport.Check(new TeleportEffect { Mode = "sideways" }, EffectSite.EntitySkill, false).ShouldBeNull();
        // Without a mode nothing changed.
        EffectSupport.Check(new TeleportEffect { ToSavePoint = true }, EffectSite.Item, false).ShouldBeNull();
        EffectSupport.Check(new TeleportEffect(), EffectSite.SelfSkill, false).ShouldBeNull();
        EffectSupport.Check(new TeleportEffect { MapId = "map.x", X = 1, Y = 2 }, EffectSite.SelfSkill, false).ShouldBeNull();
    }

    // ---- T-1006: triggers, reduce_cooldown, a fixed amount ----

    [Fact]
    public void Allows_in_a_trigger_what_a_proc_is_made_of()
    {
        foreach (var site in new[] { EffectSite.TriggerSelf, EffectSite.TriggerOther, EffectSite.TriggerParty })
        {
            EffectSupport.Check(new ApplyStatusEffect { StatusId = "status.a" }, site, false).ShouldBeNull();
            EffectSupport.Check(new ApplyStatusEffect { StatusId = "status.a" }, site, false, "status.a").ShouldBeNull();   // a status may refresh itself on a new event
            EffectSupport.Check(new RemoveStatusEffect { StatusIds = ["status.a"] }, site, false).ShouldBeNull();
            EffectSupport.Check(new HealEffect { Amount = "t_max_hp * 0.08" }, site, false).ShouldBeNull();
            EffectSupport.Check(new RestoreSpEffect { Amount = "event_sp_cost" }, site, false).ShouldBeNull();
            EffectSupport.Check(new ReduceCooldownEffect { Percent = "25" }, site, false).ShouldBeNull();
            EffectSupport.Check(new DamageEffect { Amount = "event_amount * 0.15" }, site, false).ShouldBeNull();
            EffectSupport.Check(new AreaEffect { Radius = 2 }, site, false).ShouldBeNull();
            EffectSupport.Check(new DamageEffect(), site, true).ShouldBeNull();
        }
        EffectSupport.Check(new KnockbackEffect(), EffectSite.TriggerOther, false).ShouldBeNull();   // push the one who hit me
        EffectSupport.Check(new InterruptEffect(), EffectSite.TriggerOther, false).ShouldBeNull();
        EffectSupport.Check(new TauntEffect { DurationMs = "2000" }, EffectSite.TriggerOther, false).ShouldBeNull();
        EffectSupport.Check(new DamageEffect { LeechHp = "0.2" }, EffectSite.TriggerOther, false).ShouldBeNull();
    }

    [Fact]
    public void Allows_reduce_cooldown_and_a_fixed_amount_wherever_an_entity_effect_may_stand()
    {
        var reduce = new ReduceCooldownEffect { SkillId = "skill.a", Ms = "500 * level", Percent = "10" };
        foreach (var site in new[] { EffectSite.EntitySkill, EffectSite.SelfSkill, EffectSite.Item, EffectSite.Service, EffectSite.StatusOnApply, EffectSite.StatusOnTick,
                     EffectSite.StatusOnLethal, EffectSite.StatusOnStruck })
            EffectSupport.Check(reduce, site, false).ShouldBeNull(site.ToString());
        EffectSupport.Check(reduce, EffectSite.GroundSkill, true).ShouldBeNull();
        EffectSupport.Check(new ReduceCooldownEffect { Percent = "100" }, EffectSite.SelfSkill, false).ShouldBeNull();   // a full reset
        EffectSupport.Check(new ReduceCooldownEffect { Ms = "level - 5" }, EffectSite.SelfSkill, false).ShouldBeNull();  // computed: clamped when it runs

        var amount = new DamageEffect { Amount = "10 + level", LeechHp = "0.5", StacksOf = "status.a", LeechSp = "0.1 * t_stacks" };
        EffectSupport.Check(amount, EffectSite.EntitySkill, false).ShouldBeNull();
        EffectSupport.Check(new DamageEffect { Amount = "5 * t_stacks", StacksOf = "status.a" }, EffectSite.StatusOnTick, false).ShouldBeNull();
        EffectSupport.Check(new DamageEffect { Amount = "level - 3" }, EffectSite.EntitySkill, false).ShouldBeNull();    // computed: 0 or less deals nothing
    }

    public static TheoryData<string, TriggerDef, string> BadTriggers => new()
    {
        { "a chance above 1", Trigger(chance: "1.2"), "chance" },
        { "a negative chance", Trigger(chance: "0 - 0.5"), "chance" },
        { "a chance of 0", Trigger(chance: "0"), "chance" },
        { "a negative cooldown", Trigger(cooldownMs: -100), "cooldown_ms" },
        { "no effects", Trigger() with { Effects = [] }, "effects" },
        { "stacks without stacks_of", Trigger(chance: "clamp(stacks - 3, 0, 1)"), "chance" },
        { "t_stacks without stacks_of", Trigger(chance: "t_stacks * 0.1"), "chance" },
        { "stacks_of nothing reads", Trigger(stacksOf: "status.a"), "stacks_of" },
        { "a heal on the dead", Trigger(on: "kill", target: "other"), "effects[0]" },
    };

    private static TriggerDef Trigger(string on = "hit", string target = "self", string chance = "1", int cooldownMs = 0, string? stacksOf = null) =>
        new() { On = on, Target = target, Chance = chance, CooldownMs = cooldownMs, StacksOf = stacksOf, Effects = [new HealEffect { Amount = "5" }] };

    [Theory]
    [MemberData(nameof(BadTriggers))]
    public void A_trigger_that_cannot_work_is_refused(string what, TriggerDef trigger, string path) =>
        EffectSupport.CheckTrigger(trigger).Select(p => p.Key).ShouldBe([path], what);

    [Fact]
    public void Allows_the_triggers_a_proc_needs()
    {
        EffectSupport.CheckTrigger(Trigger()).ShouldBeEmpty();
        EffectSupport.CheckTrigger(Trigger(chance: "0.15", cooldownMs: 1000, target: "party")).ShouldBeEmpty();
        EffectSupport.CheckTrigger(Trigger(chance: "level * 0.5")).ShouldBeEmpty();                                     // computed: 1 or more always fires
        EffectSupport.CheckTrigger(Trigger(chance: "clamp(stacks - 3, 0, 1)", stacksOf: "status.a")).ShouldBeEmpty();
        EffectSupport.CheckTrigger(Trigger(chance: "event_amount / 100")).ShouldBeEmpty();
        EffectSupport.CheckTrigger(Trigger(on: "kill", target: "party")).ShouldBeEmpty();
        EffectSupport.CheckTrigger(Trigger(on: "kill", target: "other") with { Effects = [new AreaEffect { Radius = 2 }] }).ShouldBeEmpty();   // around where it died
        EffectSupport.CheckTrigger(Trigger(on: "sneezed", target: "nobody")).ShouldBeEmpty();   // the vocabulary rule's errors, reported once there
        EffectSupport.CheckTrigger(Trigger(chance: "nonsense +")).ShouldBeEmpty();              // and the formula rule's

        EffectSupport.SiteOf(Trigger()).ShouldBe(EffectSite.TriggerSelf);
        EffectSupport.SiteOf(Trigger(target: "other")).ShouldBe(EffectSite.TriggerOther);
        EffectSupport.SiteOf(Trigger(target: "party")).ShouldBe(EffectSite.TriggerParty);
        EffectSupport.SiteOf(Trigger(target: "nobody")).ShouldBeNull();
    }
    // ---- T-1007: auras ----

    [Fact]
    public void An_aura_needs_a_radius_a_status_and_only_debuffed_only_on_enemies()
    {
        EffectSupport.CheckAura(new AuraDef { Side = AuraSides.Party, Radius = 1, StatusId = "status.a" }).ShouldBeEmpty();
        EffectSupport.CheckAura(new AuraDef { Side = AuraSides.Enemies, Radius = 9, StatusId = "status.a", OnlyDebuffed = true }).ShouldBeEmpty();

        EffectSupport.CheckAura(new AuraDef { Side = AuraSides.Party, StatusId = "status.a" }).Select(p => p.Key).ShouldBe(["radius"]);
        EffectSupport.CheckAura(new AuraDef { Side = AuraSides.Enemies, Radius = 2 }).Select(p => p.Key).ShouldBe(["status_id"]);
        EffectSupport.CheckAura(new AuraDef { Side = AuraSides.Party, Radius = 2, StatusId = "status.a", OnlyDebuffed = true }).Select(p => p.Key).ShouldBe(["only_debuffed"]);
        EffectSupport.CheckAura(new AuraDef { Side = AuraSides.Party, Radius = -1, OnlyDebuffed = true }).Select(p => p.Key).ShouldBe(["radius", "status_id", "only_debuffed"]);
        EffectSupport.CheckAura(new AuraDef { Side = "nobody", Radius = 2, StatusId = "status.a" }).ShouldBeEmpty();   // the vocabulary rule's error, reported once
    }

    [Fact]
    public void A_status_can_be_held_by_an_aura_unless_it_ends_early_stacks_or_carries_auras()
    {
        var plain = new StatusDef { Id = "status.a" };
        EffectSupport.CheckHeld(plain).ShouldBeNull();
        // What a timer-less status can still do: tick, guard, answer, fire triggers, stop its bearer.
        EffectSupport.CheckHeld(plain with { TickIntervalMs = 1000, OnTick = [new DamageEffect()], Immune = true, OnStruck = [new DamageEffect()], PreventsMove = true,
            OnLethal = [new HealEffect { Amount = "1" }], LethalCooldownMs = 1000, Redirect = "0.5", RedirectRange = 3, Triggers = [new TriggerDef { On = "hit" }] }).ShouldBeNull();

        EffectSupport.CheckHeld(plain with { Auras = [new AuraDef()] })!.ShouldContain("may not carry auras itself");
        EffectSupport.CheckHeld(plain with { Absorb = "50" })!.ShouldContain("absorb pool");
        EffectSupport.CheckHeld(plain with { BreaksOnDamage = true })!.ShouldContain("breaks_on_damage");
        EffectSupport.CheckHeld(plain with { MaxStacks = 2 })!.ShouldContain("never stacks");
    }

    // ---- T-1008: zone, chain, random ----

    private static ZoneEffect Zone(string side = "enemies") =>
        new() { Radius = 1, Side = side, DurationMs = "5000", OnEnter = [new DamageEffect { Amount = "5" }] };

    private static ChainEffect Chain() => new() { Jumps = 3, Range = 2, Effects = [new DamageEffect()] };

    private static RandomEffect Random(params EffectDef[] second) =>
        new() { Choices = [new RandomChoiceDef { Weight = 2, Effects = [new DamageEffect()] }, new RandomChoiceDef { Effects = second }] };

    [Fact]
    public void A_zone_stands_directly_in_a_skill_of_any_target_kind_on_the_side_the_skill_aims_at()
    {
        EffectSupport.Check(Zone(), EffectSite.GroundSkill, false, skillFriendly: false).ShouldBeNull();
        EffectSupport.Check(Zone(), EffectSite.EntitySkill, false, skillFriendly: false).ShouldBeNull();
        EffectSupport.Check(Zone("allies"), EffectSite.SelfSkill, false, skillFriendly: true).ShouldBeNull();
        EffectSupport.Check(Zone("nobody"), EffectSite.GroundSkill, false, skillFriendly: false).ShouldBeNull();   // the vocabulary rule's error, reported once

        EffectSupport.Check(Zone("allies"), EffectSite.GroundSkill, false, skillFriendly: false)!.ShouldContain("must match the skill's target.friendly");
        EffectSupport.Check(Zone(), EffectSite.SelfSkill, false, skillFriendly: true)!.ShouldContain("must match the skill's target.friendly");
        foreach (var site in new[] { EffectSite.Item, EffectSite.Service, EffectSite.StatusOnApply, EffectSite.StatusOnTick, EffectSite.StatusOnLethal, EffectSite.StatusOnStruck,
                     EffectSite.TriggerSelf, EffectSite.TriggerOther, EffectSite.TriggerParty, EffectSite.ZoneEnemies, EffectSite.ZoneAllies })
            EffectSupport.Check(Zone(), site, false)!.ShouldContain("only directly in a skill's effects", Case.Sensitive, site.ToString());
        EffectSupport.Check(Zone(), EffectSite.GroundSkill, true, parent: EffectTypes.Area)!.ShouldContain("only directly in a skill's effects");
        EffectSupport.Check(Zone(), EffectSite.EntitySkill, false, parent: EffectTypes.Random)!.ShouldContain("only directly in a skill's effects");
    }

    public static TheoryData<string, ZoneEffect, string> BadZones => new()
    {
        { "a negative radius", Zone() with { Radius = -1 }, "radius must not be negative" },
        { "a negative arm delay", Zone() with { ArmDelayMs = -1 }, "arm_delay_ms must not be negative" },
        { "no duration", Zone() with { DurationMs = "0" }, "duration_ms is how long the zone stays" },
        { "a negative constant duration", Zone() with { DurationMs = "500 - 1000" }, "at least 1" },
        { "no list at all", Zone() with { OnEnter = [] }, "needs on_enter, on_tick or on_expire" },
        { "on_tick without an interval", Zone() with { OnTick = [new DamageEffect()] }, "on_tick needs a tick_interval_ms above 0" },
        { "an interval without on_tick", Zone() with { TickIntervalMs = 500 }, "tick_interval_ms has no meaning without on_tick" },
        { "max_triggers of 0", Zone() with { MaxTriggers = 0 }, "max_triggers must be at least 1" },
        { "max_triggers without on_enter", Zone() with { OnEnter = [], OnExpire = [new DamageEffect()], MaxTriggers = 2 }, "no meaning without on_enter" },
        { "only_moving with on_expire alone", Zone() with { OnEnter = [], OnExpire = [new DamageEffect()], OnlyMoving = true }, "only_moving picks whom on_enter and on_tick take" },
        { "only_casting with on_expire alone", Zone() with { OnEnter = [], OnExpire = [new DamageEffect()], OnlyCasting = true }, "only_casting picks whom" },
    };

    [Theory]
    [MemberData(nameof(BadZones))]
    public void A_zone_whose_fields_cannot_work_is_refused(string what, ZoneEffect zone, string says) =>
        EffectSupport.Check(zone, EffectSite.GroundSkill, false, skillFriendly: false)!.ShouldContain(says, Case.Sensitive, what);

    [Fact]
    public void A_zone_is_held_to_the_caps_of_the_balance()
    {
        var caps = new ZoneBalanceDef { MaxRadius = 3, MaxDurationMs = 10000 };

        EffectSupport.CheckZoneCaps(Zone() with { Radius = 3, ArmDelayMs = 10000, DurationMs = "10000" }, caps).ShouldBeNull();
        EffectSupport.CheckZoneCaps(Zone() with { DurationMs = "level * 100000" }, caps).ShouldBeNull();   // computed: clamped when the zone is placed
        EffectSupport.CheckZoneCaps(Zone() with { DurationMs = "nonsense +" }, caps).ShouldBeNull();       // the formula rule's error
        EffectSupport.CheckZoneCaps(Zone() with { Radius = 4 }, caps)!.ShouldContain("above zones.max_radius (3)");
        EffectSupport.CheckZoneCaps(Zone() with { ArmDelayMs = 10001 }, caps)!.ShouldContain("arm_delay_ms 10001 is above zones.max_duration_ms (10000)");
        EffectSupport.CheckZoneCaps(Zone() with { DurationMs = "10 * 1001" }, caps)!.ShouldContain("duration_ms 10010 is above zones.max_duration_ms (10000)");
    }

    [Fact]
    public void A_zones_lists_take_entity_effects_and_refuse_what_only_a_skill_or_a_status_may_hold()
    {
        foreach (var site in new[] { EffectSite.ZoneEnemies, EffectSite.ZoneAllies })
        {
            EffectSupport.Check(new HealEffect { Amount = "5" }, site, false, parent: EffectTypes.Zone).ShouldBeNull();
            EffectSupport.Check(new ApplyStatusEffect { StatusId = "status.a", DurationMs = "1000" }, site, true, parent: EffectTypes.Zone).ShouldBeNull();
            EffectSupport.Check(new TeleportEffect { ToSavePoint = true }, site, false, parent: EffectTypes.Zone)!.ShouldContain("only directly in a skill or a consumable");
            EffectSupport.Check(new SummonEffect { MonsterId = "monster.x" }, site, false, parent: EffectTypes.Zone)!.ShouldContain("only directly in a skill or a consumable");
            EffectSupport.Check(new ModifyStatEffect(), site, false, parent: EffectTypes.Zone).ShouldNotBeNull();
            EffectSupport.Check(new ResetStatsEffect(), site, false, parent: EffectTypes.Zone).ShouldNotBeNull();
        }
        // on_enter runs on one entity: an area around it (a mine) and a chain from it are fine, on the zone's side.
        EffectSupport.Check(new AreaEffect { Radius = 2 }, EffectSite.ZoneEnemies, false, skillFriendly: false, parent: EffectTypes.Zone).ShouldBeNull();
        EffectSupport.Check(Chain(), EffectSite.ZoneEnemies, false, skillFriendly: false, parent: EffectTypes.Zone).ShouldBeNull();
        EffectSupport.Check(new AreaEffect { Radius = 2 }, EffectSite.ZoneAllies, false, skillFriendly: true, parent: EffectTypes.Zone)!.ShouldContain("must match the zone's side (allies)");
        // on_tick and on_expire already run on everybody inside.
        EffectSupport.Check(new AreaEffect { Radius = 2 }, EffectSite.ZoneEnemies, true, skillFriendly: false, parent: EffectTypes.Zone)!.ShouldContain("already run on several entities");
        EffectSupport.Check(Chain(), EffectSite.ZoneEnemies, true, skillFriendly: false, parent: EffectTypes.Zone)!.ShouldContain("already run on several entities");
        // In a zone for the caster's own side the target of on_enter may be the caster itself; an enemy cannot be taunted from an allies zone.
        EffectSupport.Check(new KnockbackEffect(), EffectSite.ZoneAllies, false, parent: EffectTypes.Zone)!.ShouldContain("the caster itself");
        EffectSupport.Check(new KnockbackEffect(), EffectSite.ZoneEnemies, false, parent: EffectTypes.Zone).ShouldBeNull();
        EffectSupport.Check(new TauntEffect { DurationMs = "3000" }, EffectSite.ZoneAllies, true, skillFriendly: true, areaFriendly: true, parent: EffectTypes.Zone).ShouldNotBeNull();
        EffectSupport.Check(new TauntEffect { DurationMs = "3000" }, EffectSite.ZoneEnemies, true, skillFriendly: false, areaFriendly: false, parent: EffectTypes.Zone).ShouldBeNull();
    }

    [Fact]
    public void A_chain_starts_from_an_entity_and_stands_in_no_list_that_already_runs_on_several()
    {
        foreach (var site in new[] { EffectSite.EntitySkill, EffectSite.SelfSkill, EffectSite.Item, EffectSite.StatusOnTick, EffectSite.StatusOnStruck, EffectSite.TriggerOther })
            EffectSupport.Check(Chain(), site, false).ShouldBeNull(site.ToString());
        EffectSupport.Check(Chain(), EffectSite.EntitySkill, false, parent: EffectTypes.Random).ShouldBeNull();

        EffectSupport.Check(Chain(), EffectSite.GroundSkill, false)!.ShouldContain("a ground skill's own effects aim at a cell");
        EffectSupport.Check(Chain(), EffectSite.GroundSkill, true, parent: EffectTypes.Area)!.ShouldContain("already run on several entities");
        EffectSupport.Check(Chain(), EffectSite.EntitySkill, true, parent: EffectTypes.Chain)!.ShouldContain("already run on several entities");
        EffectSupport.Check(Chain(), EffectSite.EntitySkill, true, parent: EffectTypes.Random)!.ShouldContain("already run on several entities");   // a random in an area
        EffectSupport.Check(Chain() with { Jumps = 0 }, EffectSite.EntitySkill, false)!.ShouldContain("jumps");
        EffectSupport.Check(Chain() with { Range = 0 }, EffectSite.EntitySkill, false)!.ShouldContain("range");
        EffectSupport.Check(Chain() with { Falloff = "-0.5" }, EffectSite.EntitySkill, false)!.ShouldContain("falloff");
        EffectSupport.Check(Chain() with { Falloff = "0.2 - 1" }, EffectSite.EntitySkill, false)!.ShouldContain("falloff");
        EffectSupport.Check(Chain() with { Falloff = "0" }, EffectSite.EntitySkill, false).ShouldBeNull();              // only the first target is hurt: allowed
        EffectSupport.Check(Chain() with { Falloff = "1.5" }, EffectSite.EntitySkill, false).ShouldBeNull();            // a chain that grows
        EffectSupport.Check(Chain() with { Falloff = "1 - level * 0.1" }, EffectSite.EntitySkill, false).ShouldBeNull(); // computed: below 0 counts as 0
        EffectSupport.Check(Chain() with { Effects = [] }, EffectSite.EntitySkill, false)!.ShouldContain("at least one effect");
        // Its children are entity effects, checked as an area's are.
        EffectSupport.Check(new AreaEffect(), EffectSite.EntitySkill, true, parent: EffectTypes.Chain)!.ShouldContain("already run on several entities");
        EffectSupport.Check(new AreaEffect(), EffectSite.EntitySkill, true, parent: EffectTypes.Area)!.ShouldBe("an area inside an area is not supported");
        EffectSupport.Check(new TeleportEffect { ToSavePoint = true }, EffectSite.EntitySkill, true, parent: EffectTypes.Chain).ShouldNotBeNull();
        EffectSupport.Check(new DamageEffect(), EffectSite.EntitySkill, true, parent: EffectTypes.Chain).ShouldBeNull();
        EffectSupport.Check(new TauntEffect { DurationMs = "3000" }, EffectSite.EntitySkill, true, skillFriendly: true, areaFriendly: true, parent: EffectTypes.Chain).ShouldNotBeNull();
    }

    [Fact]
    public void A_random_needs_two_choices_weights_in_range_and_something_to_run_and_stands_in_no_random()
    {
        foreach (var site in new[] { EffectSite.EntitySkill, EffectSite.SelfSkill, EffectSite.GroundSkill, EffectSite.Item, EffectSite.Service, EffectSite.StatusOnApply,
                     EffectSite.StatusOnTick, EffectSite.TriggerSelf, EffectSite.ZoneEnemies })
            EffectSupport.Check(Random(), site, false).ShouldBeNull(site.ToString());   // its children are checked where it stands
        EffectSupport.Check(Random(), EffectSite.GroundSkill, true, parent: EffectTypes.Area).ShouldBeNull();
        EffectSupport.Check(Random(), EffectSite.EntitySkill, true, parent: EffectTypes.Chain).ShouldBeNull();

        EffectSupport.Check(Random(), EffectSite.EntitySkill, false, parent: EffectTypes.Random)!.ShouldContain("a random inside a random");
        EffectSupport.Check(new RandomEffect(), EffectSite.EntitySkill, false)!.ShouldContain("at least two");
        EffectSupport.Check(new RandomEffect { Choices = [new RandomChoiceDef { Effects = [new DamageEffect()] }] }, EffectSite.EntitySkill, false)!.ShouldContain("at least two");
        EffectSupport.Check(new RandomEffect { Choices = [new RandomChoiceDef(), new RandomChoiceDef()] }, EffectSite.EntitySkill, false)!.ShouldContain("in at least one choice");
        foreach (var weight in new[] { 0, -1, EffectSupport.MaxRandomWeight + 1 })
            EffectSupport.Check(Random() with { Choices = [new RandomChoiceDef { Weight = weight, Effects = [new DamageEffect()] }, new RandomChoiceDef()] }, EffectSite.EntitySkill, false)!
                .ShouldContain("choices[0].weight must be a whole number from 1 to 1000000");
        EffectSupport.Check(Random() with { Choices = [new RandomChoiceDef { Weight = EffectSupport.MaxRandomWeight, Effects = [new DamageEffect()] }, new RandomChoiceDef()] },
            EffectSite.EntitySkill, false).ShouldBeNull();
        // What lasts or is for good may not hang on a draw.
        EffectSupport.Check(new ModifyStatEffect(), EffectSite.StatusOnApply, false, parent: EffectTypes.Random)!.ShouldContain("only directly in a status's on_apply");
        EffectSupport.Check(new ResetSkillsEffect(), EffectSite.Item, false, parent: EffectTypes.Random).ShouldNotBeNull();
        // A child stands where the random stands: an entity effect of a ground skill still needs an area, and a teleport is a skill's own.
        EffectSupport.Check(new DamageEffect(), EffectSite.GroundSkill, false, parent: EffectTypes.Random)!.ShouldContain("put it inside an area");
        EffectSupport.Check(new AreaEffect(), EffectSite.GroundSkill, false, skillFriendly: false, parent: EffectTypes.Random).ShouldBeNull();
        EffectSupport.Check(new TeleportEffect { ToSavePoint = true }, EffectSite.SelfSkill, false, parent: EffectTypes.Random).ShouldBeNull();
        EffectSupport.Check(new TeleportEffect { ToSavePoint = true }, EffectSite.StatusOnTick, false, parent: EffectTypes.Random).ShouldNotBeNull();
    }
}
