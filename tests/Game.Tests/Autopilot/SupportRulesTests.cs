using Game.Shared.Autopilot;
using Game.Shared.Definitions;
using Game.Shared.Effects;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Tests.World;

namespace Game.Tests.Autopilot;

/// <summary>What support mode (T-1097) decides from data alone: whether it may start, its daily cap, the anti-leech share and which skills heal or buff.</summary>
public class SupportRulesTests
{
    private static readonly SupportLeaderFacts Fine = new(isSelf: false, sameParty: true, here: true, dead: false);

    [Fact]
    public void A_support_start_is_checked_in_order()
    {
        var state = new Game.Shared.Progression.ProgressionState();
        SkillDef? None(string id) => null;
        AutopilotRefusal? Check(SupportBalanceDef support, bool dead = false, long used = 0, bool mixed = false, SupportLeaderFacts? leader = null, int? share = null,
            SkillLevelRecord[]? skills = null) =>
            AutopilotRules.CheckSupportStart(support, new AutopilotBalanceDef(), dead, used, state, None, mixed, leader ?? Fine, share, skills ?? []);
        var on = new SupportBalanceDef { DailyLimitMinutes = 1 };
        Check(on with { Enabled = false }, dead: true)!.Value.Reason.ShouldBe(SupportReasons.SupportDisabled);
        Check(on, dead: true, used: 60_000)!.Value.Reason.ShouldBe(AutopilotReasons.Dead);
        Check(on, used: 60_000, mixed: true)!.Value.Reason.ShouldBe(AutopilotReasons.TimeLimit);
        Check(on, mixed: true, leader: new SupportLeaderFacts(true, false, false, true))!.Value.Reason.ShouldBe(SupportReasons.MixedModes);
        Check(on, leader: new SupportLeaderFacts(true, false, false, true))!.Value.Reason.ShouldBe(SupportReasons.LeaderIsSelf);
        Check(on, leader: new SupportLeaderFacts(false, false, false, true))!.Value.Reason.ShouldBe(SupportReasons.NotInParty);
        Check(on, leader: new SupportLeaderFacts(false, true, false, true))!.Value.Reason.ShouldBe(SupportReasons.LeaderAway);
        Check(on, leader: new SupportLeaderFacts(false, true, true, true), share: 0)!.Value.Reason.ShouldBe(SupportReasons.LeaderDead);
        Check(on, share: on.HealBelowMinPercent - 1)!.Value.Reason.ShouldBe(SupportReasons.HealBelowOutOfRange);
        Check(on, share: on.HealBelowMaxPercent + 1)!.Value.Reason.ShouldBe(SupportReasons.HealBelowOutOfRange);
        Check(on, share: on.HealBelowMinPercent, skills: [new("skill.x", 0)])!.Value.Reason.ShouldBe(AutopilotReasons.UnknownSkill);
        Check(on, share: on.HealBelowMaxPercent).ShouldBeNull();
        Check(on).ShouldBeNull();
    }

    [Theory]
    [InlineData(0, 0, long.MaxValue)]       // no limit anywhere
    [InlineData(240, 0, 240 * 60_000L)]     // its own cap
    [InlineData(240, 60, 60 * 60_000L)]     // the autopilot's, smaller
    [InlineData(0, 60, 60 * 60_000L)]       // only the autopilot's
    public void The_daily_cap_is_the_smaller_of_its_own_and_the_autopilots(int support, int autopilot, long expected) =>
        AutopilotRules.SupportLimitMs(new SupportBalanceDef { DailyLimitMinutes = support }, new AutopilotBalanceDef { DailyLimitMinutes = autopilot }).ShouldBe(expected);

    [Theory]
    [InlineData(null, 10_000, false)]       // nothing healed or buffed yet
    [InlineData(10_000L, 10_000, true)]
    [InlineData(10_000L, 40_000, true)]     // exactly the window
    [InlineData(10_000L, 40_001, false)]
    public void The_share_is_earned_within_the_window_after_a_heal_or_buff(long? last, long now, bool earns) =>
        AutopilotRules.EarnsShare(new SupportBalanceDef { ShareWindowMs = 30_000 }, last, now).ShouldBe(earns);

    [Fact]
    public void Friendly_skills_are_heals_or_buffs_and_a_buff_is_useful_again_within_the_refresh_margin()
    {
        var sample = TestGrids.SampleContent;
        var heal = new AutopilotSkill(sample.Skills.Get("skill.second_wind"));
        var buff = new AutopilotSkill(sample.Skills.Get("skill.iron_guard"));
        (heal.Heals, heal.Buffs).ShouldBe((true, false));
        (buff.Heals, buff.Buffs).ShouldBe((false, true));

        var statuses = new StatusSet();
        statuses.Apply(new CompiledStatus(sample.Statuses.Get("status.iron_skin")), default, 1, 0, 10_000, out _);   // ends at 10 000
        buff.IsUseful(100, 100, 100, 100, statuses, 60, 6_000, 3_000).ShouldBeFalse("4 s left, refreshed at 3 s");
        buff.IsUseful(100, 100, 100, 100, statuses, 60, 7_000, 3_000).ShouldBeTrue();
        buff.IsUseful(100, 100, 100, 100, statuses, 60, 9_000, 0).ShouldBeFalse("no margin: only once it is gone");
        buff.IsUseful(100, 100, 100, 100, null, 60, 0, 3_000).ShouldBeTrue("not on");
        heal.IsUseful(69, 100, 100, 100, null, 70, 0, 3_000).ShouldBeTrue();
        heal.IsUseful(70, 100, 100, 100, null, 70, 0, 3_000).ShouldBeFalse();
    }
}
