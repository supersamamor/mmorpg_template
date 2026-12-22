using Game.Server.War;
using Game.Server.World;
using Game.Server.World.Combat;
using Game.Server.World.Instances;
using Game.Server.World.RiskModes;
using Game.Server.World.War;
using Game.Shared.Definitions;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Shared.World;

namespace Game.Tests.War;

/// <summary>
/// T-1026 (ADR-007) on the whole server pipeline: a war from its schedule to its rewards. Sign-up and its refusals, pairing and the odd guild out, entry first
/// come first in, the teams inside, capture and score, the end by score and by time and a tie, death, respawn and protection, leaving, a kick and a dropped
/// connection, rewards paid once and their cuts, and the log.
/// </summary>
public sealed class WarMatchTests
{
    private const long Temps = 44;

    // ---- sign-up ----

    [Fact]
    public void The_sign_up_opens_with_the_schedule_and_only_a_guilds_leader_signs_it_up()
    {
        var rig = new WarRig();
        var leader = rig.Join("Ada", WarRig.Owls, leader: true);
        var member = rig.Join("Bo", WarRig.Owls);
        var loner = rig.Join("Cy");
        var early = rig.Status(leader);
        (early.Phase, early.SignedUp, early.Guilds).ShouldBe((WarPhases.Idle, false, 0));
        early.Seconds.ShouldBeInRange(290, 300, "the time until the schedule's next start");
        (early.Name, early.MapName, early.TeamSize).ShouldBe(("Test Takeover", "Test Arena", 2));
        rig.SignUp(leader);
        rig.Refusal(leader)!.Reason.ShouldBe(WarReasons.NotOpen, "before the schedule's start");

        rig.OpenSignUp();
        rig.Service.PhaseOf(WarKit.War).ShouldBe(WarPhases.SignUp);
        rig.Status(leader).Seconds.ShouldBeInRange(55, 60);

        rig.SignUp(member);
        rig.Refusal(member)!.Reason.ShouldBe(WarReasons.NotLeader);
        rig.SignUp(loner);
        rig.Refusal(loner)!.Reason.ShouldBe(WarReasons.NoGuild);
        rig.Send(leader, new WarSignUpMessage("war.nothing"));
        rig.Refusal(leader)!.Reason.ShouldBe(WarReasons.UnknownWar);

        rig.SignUp(leader);
        rig.Notices(leader).ShouldContain(WarNotices.SignedUp);
        rig.Notices(member).ShouldContain(WarNotices.SignedUp, "every member who plays is told");
        var signed = rig.Status(member);
        (signed.Phase, signed.SignedUp, signed.Guilds).ShouldBe((WarPhases.SignUp, true, 1));
        var told = rig.Said(member).OfType<WarMessage>().Last();
        (told.Guild, told.Leader).ShouldBe(("Night Owls", false));
        rig.Said(leader).OfType<WarMessage>().Last().Leader.ShouldBeTrue();

        rig.SignUp(leader);
        rig.Refusal(leader)!.Reason.ShouldBe(WarReasons.AlreadySignedUp);
        rig.Send(member, new WarWithdrawMessage(WarKit.War));
        rig.Refusal(member)!.Reason.ShouldBe(WarReasons.NotLeader);
        rig.Send(leader, new WarWithdrawMessage(WarKit.War));
        rig.Notices(leader).ShouldContain(WarNotices.Withdrawn);
        rig.Status(leader).SignedUp.ShouldBeFalse();
        rig.Send(leader, new WarWithdrawMessage(WarKit.War));
        rig.Refusal(leader)!.Reason.ShouldBe(WarReasons.NotSignedUp);
    }

    [Fact]
    public void War_messages_are_rate_limited_per_account()
    {
        var rig = new WarRig(options: new WarOptions { RequestBurst = 2, RequestsPerMinute = 1 });
        var leader = rig.Join("Ada", WarRig.Owls, leader: true);
        rig.Service.Handle(leader, new WarLookMessage());
        rig.Service.Handle(leader, new WarLookMessage());
        rig.Said(leader).OfType<WarMessage>().Count().ShouldBe(2);
        rig.Service.Handle(leader, new WarSignUpMessage(WarKit.War));
        var refused = rig.Refusal(leader);
        refused.ShouldNotBeNull();
        (refused.Intent, refused.Reason).ShouldBe((MessageTypes.WarSignUp, WarReasons.RateLimited));
        refused.RetryAfterSeconds.ShouldNotBeNull();
        var other = rig.Join("Bo", WarRig.Shift, leader: true);
        rig.Service.Handle(other, new WarLookMessage());
        rig.Refusal(other).ShouldBeNull("another account has its own allowance");
    }

    // ---- pairing ----

    [Fact]
    public void Guilds_are_paired_in_sign_up_order_and_the_odd_one_out_is_told_and_has_no_match()
    {
        var rig = new WarRig();
        var owl = rig.Join("Ada", WarRig.Owls, leader: true);
        var day = rig.Join("Bo", WarRig.Shift, leader: true);
        var crew = rig.Join("Cy", WarRig.Crew, leader: true);
        rig.OpenSignUp();
        rig.Send(owl, new WarJoinMessage(WarKit.War));
        rig.Refusal(owl)!.Reason.ShouldBe(WarReasons.NotRunning, "no match runs during the sign-up");
        rig.SignUp(owl);
        rig.SignUp(day);
        rig.SignUp(crew);
        rig.StartMatches();

        rig.Service.PhaseOf(WarKit.War).ShouldBe(WarPhases.Match);
        var match = rig.Match;
        (match.FirstGuild, match.SecondGuild, match.Rematch).ShouldBe((WarRig.Owls, WarRig.Shift, false));
        rig.Said(owl).OfType<WarNoticeMessage>().Last(n => n.Notice == WarNotices.Paired).Name.ShouldBe("Day Shift");
        rig.Said(day).OfType<WarNoticeMessage>().Last(n => n.Notice == WarNotices.Paired).Name.ShouldBe("Night Owls");
        rig.Notices(crew).ShouldContain(WarNotices.Bye);
        rig.Notices(crew).ShouldNotContain(WarNotices.Paired);

        var seen = rig.Status(day);
        seen.Phase.ShouldBe(WarPhases.Match);
        seen.Seconds.ShouldBeInRange(110, 120);
        seen.Match.ShouldBe(new WarMatchRecord("Night Owls", WarTeams.Second, 0, 0));
        rig.Status(crew).Match.ShouldBeNull();
        rig.Send(crew, new WarJoinMessage(WarKit.War));
        rig.Refusal(crew)!.Reason.ShouldBe(WarReasons.NoMatch);
        rig.SignUp(crew);
        rig.Refusal(crew)!.Reason.ShouldBe(WarReasons.NotOpen, "the sign-up is over");
    }

    [Fact]
    public void Each_pair_fights_in_an_instance_of_its_own()
    {
        var rig = new WarRig();
        var leaders = new[] { rig.Join("Ada", WarRig.Owls, true), rig.Join("Bo", WarRig.Shift, true), rig.Join("Cy", WarRig.Crew, true) };
        var fourth = rig.Join("Di");
        rig.Guilds.Views[fourth.Character] = new WarGuildView(Temps, "Temp Agency", true);
        rig.OpenSignUp();
        foreach (var leader in leaders.Append(fourth)) rig.SignUp(leader);
        rig.StartMatches();
        rig.Service.MatchesOf(WarKit.War).Select(m => (m.FirstGuild, m.SecondGuild)).ShouldBe([(WarRig.Owls, WarRig.Shift), (WarRig.Crew, Temps)]);
        foreach (var leader in leaders.Append(fourth)) rig.Enter(leader);
        rig.World.Private.Count().ShouldBe(2);
        rig.World.InstanceOf(leaders[0].Character).ShouldBeSameAs(rig.World.InstanceOf(leaders[1].Character), "the two of a pair share one");
        rig.World.InstanceOf(leaders[2].Character).ShouldBeSameAs(rig.World.InstanceOf(fourth.Character));
        rig.World.InstanceOf(leaders[0].Character).ShouldNotBeSameAs(rig.World.InstanceOf(leaders[2].Character));
    }

    // ---- entry ----

    [Fact]
    public void A_member_enters_at_its_teams_base_with_its_team_and_the_respawn_protection()
    {
        var rig = new WarRig(WarKit.Build(protectionSeconds: 10));
        var (owls, shift) = rig.Fight();
        var (owl, day) = (rig.Entity(owls[0]), rig.Entity(shift[0]));
        (owl.Team, day.Team).ShouldBe((WarTeams.First, WarTeams.Second));
        WarRig.In(WarKit.FirstBase, owl.Cell).ShouldBeTrue();
        WarRig.In(WarKit.SecondBase, day.Cell).ShouldBeTrue();
        owl.RespawnOverride.ShouldBe(owl.Cell);
        rig.World.InstanceOf(owls[0].Character).Private!.Owner.ShouldBe(rig.Match.Owner);
        rig.Notices(owls[0]).ShouldContain(WarNotices.Entering);
        owl.Statuses!.Find(WarKit.Protection).ShouldNotBeNull("just arrived: protected");
        rig.World.Seconds(10);
        owl.Statuses!.Find(WarKit.Protection).ShouldBeNull("the protection lasts respawn_protection_seconds");

        var seen = rig.MatchSeen(owls[0]);
        seen.ShouldNotBeNull();
        (seen.War, seen.Team, seen.Target).ShouldBe((WarKit.War, WarTeams.First, 20));
        rig.Said(owls[0]).OfType<WarMatchMessage>().Last(m => m.Fighters is not null).Fighters!.ShouldBe(
            [new WarFighterRecord(owls[0].Character.Value, WarTeams.First), new WarFighterRecord(shift[0].Character.Value, WarTeams.Second)], ignoreOrder: true);
        seen.Points.Select(p => p.Number).ShouldBe([1, 2, 3]);
        var status = rig.Status(owls[0]);
        status.Match.ShouldBe(new WarMatchRecord("Day Shift", WarTeams.First, 1, 1, Inside: true));
        rig.Send(owls[0], new WarJoinMessage(WarKit.War));
        rig.Refusal(owls[0])!.Reason.ShouldBe(WarReasons.AlreadyInside);
    }

    [Fact]
    public void Places_go_first_come_first_in_up_to_the_team_size_and_a_late_joiner_enters_while_there_is_room()
    {
        var rig = new WarRig(WarKit.Build(teamSize: 1));
        var first = rig.Join("Ada", WarRig.Owls, leader: true);
        var second = rig.Join("Bo", WarRig.Owls);
        var day = rig.Join("Cy", WarRig.Shift, leader: true);
        rig.OpenSignUp();
        rig.SignUp(first);
        rig.SignUp(day);
        rig.StartMatches();
        // Both ask in the same pulse: the first to ask has the place.
        rig.Service.Handle(second, new WarJoinMessage(WarKit.War));
        rig.Service.Handle(first, new WarJoinMessage(WarKit.War));
        rig.World.Ticks(6);
        rig.Pulse();
        rig.MapOf(second).ShouldBe(WarKit.Arena);
        rig.MapOf(first).ShouldBe(WarKit.Hub);
        rig.Refusal(first)!.Reason.ShouldBe(WarReasons.TeamFull);

        rig.Send(second, new WarLeaveMessage());
        rig.World.Ticks(4);
        rig.Pulse();
        rig.MapOf(second).ShouldBe(WarKit.Hub);
        rig.World.Calm();
        rig.Enter(first);
        rig.MapOf(first).ShouldBe(WarKit.Arena, "the place is free again");
        rig.Entity(first).Team.ShouldBe(WarTeams.First);
    }

    [Fact]
    public void Nobody_walks_into_a_wars_map_without_a_place()
    {
        var rig = new WarRig();
        var owl = rig.Join("Ada", WarRig.Owls, leader: true);
        var day = rig.Join("Bo", WarRig.Shift, leader: true);
        var stranger = rig.Join("Cy");
        rig.World.Enter(stranger.Character, WarKit.Arena, new GridCell(5, 5)).ShouldBe(InstanceReasons.NoMatch, "no war runs");
        rig.OpenSignUp();
        rig.SignUp(owl);
        rig.SignUp(day);
        rig.StartMatches();
        rig.World.Enter(stranger.Character, WarKit.Arena, new GridCell(5, 5)).ShouldBe(InstanceReasons.NoMatch);
        rig.World.Enter(owl.Character, WarKit.Arena, new GridCell(5, 5)).ShouldBe(InstanceReasons.NoMatch, "a member without a place: the door is war_join");
        rig.MapOf(owl).ShouldBe(WarKit.Hub);
        rig.World.Private.ShouldBeEmpty();
    }

    public static TheoryData<string, string> TickRefusals => new()
    {
        { "dead", WarReasons.Dead },
        { "in combat", WarReasons.InCombat },
        { "risk mode on", WarReasons.RiskOn },
        { "a pouch to lose", WarReasons.RiskOn },
    };

    [Theory]
    [MemberData(nameof(TickRefusals))]
    public void A_fighter_the_tick_cannot_send_in_is_refused_and_its_place_is_free(string what, string reason)
    {
        var rig = new WarRig(WarKit.Build(teamSize: 1));
        var owl = rig.Join("Ada", WarRig.Owls, leader: true);
        var mate = rig.Join("Bo", WarRig.Owls);
        var day = rig.Join("Cy", WarRig.Shift, leader: true);
        rig.OpenSignUp();
        rig.SignUp(owl);
        rig.SignUp(day);
        rig.StartMatches();
        var entity = rig.Entity(owl);
        switch (what)
        {
            case "dead": entity.Dead = true; break;
            case "in combat": entity.InCombatUntilMs = long.MaxValue / 2; break;
            case "risk mode on": entity.Risk = new RiskState { ModeId = "risk_mode.overtime" }; break;
            case "a pouch to lose":
                entity.Risk = new RiskState();
                entity.Risk.Pouch.Add(new Game.Shared.RiskModes.PouchStack("item.gel_glob", 1));
                break;
        }
        rig.Enter(owl);
        var refused = rig.Refusal(owl);
        refused.ShouldNotBeNull(what);
        (refused.Intent, refused.Reason).ShouldBe((MessageTypes.WarJoin, reason));
        rig.MapOf(owl).ShouldBe(WarKit.Hub);
        rig.Match.Count(WarTeams.First).ShouldBe(0, "the place is free");
        rig.Enter(mate);
        rig.MapOf(mate).ShouldBe(WarKit.Arena);
    }

    // ---- fighting inside ----

    [Fact]
    public void Inside_the_other_team_is_hit_at_the_pvp_scale_and_the_own_team_is_not_hit_at_all()
    {
        var rig = new WarRig();
        var (owls, shift) = rig.Fight(each: 2);
        rig.World.Seconds(3);   // the protection is over
        rig.Stand(owls[0], 10, 6);
        rig.Stand(owls[1], 10, 7);
        rig.Stand(shift[0], 11, 6);
        var events = rig.World.Events.Count;
        rig.World.Send(new AttackTarget(owls[0].Character, owls[1].Character));
        rig.World.Ticks(4);
        rig.World.Of<AttackRefused>().Last(r => r.Attacker == owls[0].Character).Reason.ShouldBe(AttackReasons.InvalidTarget);
        rig.World.Send(new AttackTarget(owls[0].Character, shift[0].Character));
        rig.World.TickUntil(() => rig.World.Of<DamageDealt>().Any(d => d.Source == owls[0].Character && d.Target == shift[0].Character && d.Amount > 0), 200, "a hit on the other team");
        rig.World.Events.Skip(events).Select(e => e.Event).OfType<DamageDealt>().ShouldAllBe(d => d.Target != owls[1].Character);
        // A toggle of Overtime is refused inside: a death here costs nothing, so nothing may be put at risk either.
        rig.World.Send(new ToggleRiskMode(owls[1].Character, "risk_mode.overtime", true));
        rig.World.Ticks(3);
        rig.World.Of<RiskModeRefused>().Last(r => r.Player == owls[1].Character).Reason.ShouldBe(RiskReasons.NotHere);
    }

    // ---- capture and score ----

    [Fact]
    public void A_point_is_held_by_the_team_with_more_living_fighters_in_it_and_scores_every_second()
    {
        var rig = new WarRig(WarKit.Build(scoreToWin: 1000));
        var (owls, shift) = rig.Fight(each: 2);
        var match = rig.Match;
        rig.World.Seconds(2);
        (match.First, match.Second).ShouldBe((0, 0), "nobody stands on a point");

        rig.Stand(owls[0], 11, 1);                    // point 1: one owl
        rig.World.Seconds(3);
        match.First.ShouldBeInRange(3, 4);
        match.Second.ShouldBe(0);
        match.PointStates().ShouldBe([(WarTeams.First, false), (WarTeams.None, false), (WarTeams.None, false)]);
        rig.World.Of<WarPointChanged>().ShouldContain(new WarPointChanged(match.Id, 1, WarTeams.First));

        rig.Stand(shift[0], 12, 2);                   // one of each: nobody holds it
        var before = match.First;
        rig.World.Seconds(3);
        match.First.ShouldBeInRange(before, before + 1, "equal numbers hold nothing");
        match.PointStates()[0].ShouldBe((WarTeams.None, true));

        rig.Stand(shift[1], 11, 2);                   // two against one: the other team's
        var second = match.Second;
        rig.World.Seconds(3);
        match.Second.ShouldBeInRange(second + 2, second + 4);
        match.PointStates()[0].ShouldBe((WarTeams.Second, true));

        rig.Entity(shift[0]).Dead = true;             // the dead do not count
        rig.Entity(shift[1]).Dead = true;
        rig.World.Seconds(1.5);
        match.PointStates()[0].Holder.ShouldBe(WarTeams.First);

        rig.Stand(owls[1], 11, 9);                    // a second point: two a second
        var first = match.First;
        rig.World.Seconds(3);
        (match.First - first).ShouldBeInRange(5, 8);

        rig.Pulse();
        var seen = rig.MatchSeen(owls[0])!;
        (seen.First, seen.Second).ShouldBe((match.First, match.Second));
        seen.Points.ShouldBe([new WarPointRecord(1, WarTeams.First), new WarPointRecord(2, WarTeams.None), new WarPointRecord(3, WarTeams.First)]);
        seen.Seconds.ShouldBeInRange(100, 120);
    }

    // ---- the end ----

    [Fact]
    public void A_winner_whose_bag_cannot_take_the_items_is_paid_the_currency_alone_and_told_so()
    {
        // One entry in a bag that holds one: the reward (a piece of equipment, which never stacks) needs a second.
        const string Cap = "item.leather_cap";
        var rig = new WarRig(WarKit.Build(scoreToWin: 5,
            war: w => w with { Rewards = w.Rewards with { Winner = [new CurrencyReward { Amount = WarKit.WinnerPay }, new ItemReward { ItemId = Cap, Count = 1 }] } },
            balance: b => b with
            {
                Inventory = b.Inventory with { MaxEntries = 1 },
                NewCharacter = b.NewCharacter with { StartItems = [new StartItemDef { ItemId = WarKit.RewardItem, Quantity = 1 }] },
            }));
        var (owls, shift) = rig.Fight();
        var (owl, day) = (owls[0], shift[0]);
        rig.Stand(owl, 11, 5);
        rig.World.TickUntil(() => rig.Match.Over, 100, "five points");
        rig.World.Ticks(4);
        rig.Pulse();

        (rig.Currency(owl), rig.Items(owl, Cap), rig.Items(owl, WarKit.RewardItem)).ShouldBe((WarKit.WinnerPay, 0, 1), "the currency, and the bag as it was");
        var won = rig.Result(owl)!;
        (won.Outcome, won.Reward, won.Currency).ShouldBe((WarOutcomes.Win, WarRewardStates.BagFull, WarKit.WinnerPay));
        won.Items.ShouldBeEmpty();
        var lost = rig.Result(day)!;
        (lost.Reward, lost.Currency).ShouldBe((WarRewardStates.Full, WarKit.LoserPay), "the loser's reward has no item: nothing to refuse");

        // Once here too.
        rig.World.Seconds(3);
        rig.Pulse();
        (rig.Currency(owl), rig.Items(owl, Cap)).ShouldBe((WarKit.WinnerPay, 0));
        rig.Said(owl).OfType<WarResultMessage>().Count().ShouldBe(1);
    }

    [Fact]
    public void A_match_ends_by_score_and_its_fighters_are_paid_once_and_put_at_the_exit()
    {
        var rig = new WarRig(WarKit.Build(scoreToWin: 5));
        var (owls, shift) = rig.Fight();
        var (owl, day) = (owls[0], shift[0]);
        var had = rig.Items(owl, WarKit.RewardItem);   // a new character's own
        var instance = rig.World.InstanceOf(owl.Character);
        rig.Stand(owl, 11, 5);
        rig.World.TickUntil(() => rig.Match.Over, 100, "five points");
        var match = rig.Match;
        (match.Winner, match.First, match.Second).ShouldBe((WarTeams.First, 5, 0));
        var ended = rig.World.Of<WarMatchEnded>().ShouldHaveSingleItem();
        (ended.Match, ended.WarId, ended.Winner, ended.First, ended.Second).ShouldBe((match.Id, WarKit.War, WarTeams.First, 5, 0));
        ended.Players.ShouldBe([owl.Character, day.Character], ignoreOrder: true);
        rig.World.Of<InstanceCompleted>().ShouldHaveSingleItem();
        rig.World.Ticks(4);
        rig.Pulse();

        (rig.Currency(owl), rig.Items(owl, WarKit.RewardItem)).ShouldBe((WarKit.WinnerPay, had + WarKit.WinnerItems));
        (rig.Currency(day), rig.Items(day, WarKit.RewardItem)).ShouldBe((WarKit.LoserPay, had));
        var won = rig.Result(owl)!;
        (won.War, won.Outcome, won.Team, won.First, won.Second, won.Reward, won.Currency).ShouldBe((WarKit.War, WarOutcomes.Win, WarTeams.First, 5, 0, WarRewardStates.Full, WarKit.WinnerPay));
        won.Items.ShouldBe([new WarRewardItemRecord(WarKit.RewardItem, WarKit.WinnerItems)]);
        var lost = rig.Result(day)!;
        (lost.Outcome, lost.Team, lost.Reward, lost.Currency).ShouldBe((WarOutcomes.Loss, WarTeams.Second, WarRewardStates.Full, WarKit.LoserPay));
        lost.Items.ShouldBeEmpty();
        rig.Notices(owl).ShouldContain(WarNotices.Ended);
        (rig.Entity(owl).Team, rig.Entity(day).Team).ShouldBe((WarTeams.None, WarTeams.None), "the fight is over: nobody is an enemy");
        rig.Service.PhaseOf(WarKit.War).ShouldBe(WarPhases.Over);
        rig.Status(owl).Match!.Over.ShouldBeTrue();
        rig.Send(owl, new WarJoinMessage(WarKit.War));
        rig.Refusal(owl)!.Reason.ShouldBe(WarReasons.MatchOver);

        // Once: whatever happens next pays nothing more, and the score no longer moves.
        rig.World.Seconds(3);
        rig.Pulse();
        (rig.Currency(owl), rig.Items(owl, WarKit.RewardItem), rig.Currency(day)).ShouldBe((WarKit.WinnerPay, had + WarKit.WinnerItems, WarKit.LoserPay));
        rig.Said(owl).OfType<WarResultMessage>().Count().ShouldBe(1);
        (match.First, match.Second).ShouldBe((5, 0));

        // The cleared grace (5 s) runs from the end; then everybody stands at the exit and the instance is gone.
        rig.World.Seconds(4);
        rig.World.Ticks(5);
        rig.Pulse();
        (rig.MapOf(owl), rig.MapOf(day)).ShouldBe((WarKit.Hub, WarKit.Hub));
        rig.Entity(owl).Cell.ShouldBe(WarKit.Exit);
        rig.World.Dropped.ShouldContain(instance);
        instance.Private!.CloseReason.ShouldBe(InstanceCloseReasons.Cleared);
        rig.World.Wars.MatchOf(owl.Character).ShouldBeNull("the place went with the instance");
        rig.Entity(owl).RespawnOverride.ShouldBeNull();
        rig.Entity(owl).RespawnNotBeforeMs.ShouldBe(0);

        // One line for the match and one for each reward, with ids and never a name.
        var lines = rig.World.Log.Lines.Where(l => l.Contains("[war]")).ToList();
        lines.Count(l => l.Contains($"match {match.Id} ended")).ShouldBe(1);
        lines.Count(l => l.Contains("reward: match")).ShouldBe(2);
        lines.ShouldContain(l => l.Contains($"guild {WarRig.Owls} won") && l.Contains("fighters 1 and 1"));
        foreach (var name in new[] { "Owl0", "Day0", "Night Owls", "Day Shift", "Test Takeover" }) lines.ShouldAllBe(l => !l.Contains(name), name);

        // The schedule's window ends: the war is idle until the next one.
        rig.Wait(10 * 60);
        rig.Service.PhaseOf(WarKit.War).ShouldBe(WarPhases.Idle);
    }

    [Theory]
    [InlineData(true, WarOutcomes.Win, WarOutcomes.Loss, WarKit.WinnerPay, WarKit.LoserPay)]
    [InlineData(false, WarOutcomes.Tie, WarOutcomes.Tie, WarKit.LoserPay, WarKit.LoserPay)]
    public void A_match_ends_by_time_with_the_higher_score_winning_and_equal_scores_a_tie(bool lead, string first, string second, long firstPay, long secondPay)
    {
        var rig = new WarRig(WarKit.Build(scoreToWin: 1000));
        var (owls, shift) = rig.Fight();
        if (lead)
        {
            rig.Stand(owls[0], 11, 5);
            rig.World.Seconds(3);
            rig.Stand(owls[0], 5, 5);
        }
        rig.Match.Over.ShouldBeFalse();
        rig.Wait(rig.Def.MatchSeconds + 1);   // the match's time is over
        rig.World.Seconds(1.5);
        rig.World.Ticks(4);
        rig.Pulse();
        var match = rig.Match;
        match.Over.ShouldBeTrue();
        match.Winner.ShouldBe(lead ? WarTeams.First : WarTeams.None);
        (rig.Result(owls[0])!.Outcome, rig.Result(shift[0])!.Outcome).ShouldBe((first, second));
        (rig.Currency(owls[0]), rig.Currency(shift[0])).ShouldBe((firstPay, secondPay), "a tie pays both the loser's reward");
    }

    [Fact]
    public void A_match_nobody_entered_ends_as_a_tie_when_its_time_is_over()
    {
        var rig = new WarRig();
        var owl = rig.Join("Ada", WarRig.Owls, leader: true);
        var day = rig.Join("Bo", WarRig.Shift, leader: true);
        rig.OpenSignUp();
        rig.SignUp(owl);
        rig.SignUp(day);
        rig.StartMatches();
        rig.Wait(rig.Def.MatchSeconds + 1);
        rig.Match.Over.ShouldBeFalse("the service waits a moment for an instance to end it");
        rig.Wait(5);
        var match = rig.Match;
        (match.Over, match.Winner, match.First, match.Second).ShouldBe((true, WarTeams.None, 0, 0));
        rig.Service.PhaseOf(WarKit.War).ShouldBe(WarPhases.Over);
        (rig.Currency(owl), rig.Currency(day)).ShouldBe((0, 0), "nobody was inside: nobody is paid");
        rig.World.Log.Lines.ShouldContain(l => l.Contains($"match {match.Id} ended, a tie") && l.Contains("fighters 0 and 0"));
        rig.World.Private.ShouldBeEmpty("no instance was ever made");
    }

    [Fact]
    public void A_match_goes_on_in_a_new_instance_with_its_score_when_its_first_one_closed_empty()
    {
        var rig = new WarRig(WarKit.Build(scoreToWin: 1000, emptyGraceSeconds: 2));
        var (owls, _) = rig.Fight();
        var first = rig.World.InstanceOf(owls[0].Character);
        rig.Stand(owls[0], 11, 5);
        rig.World.Seconds(3);
        rig.Stand(owls[0], 5, 5);
        rig.World.Seconds(1.5);
        var score = rig.Match.First;
        score.ShouldBeGreaterThan(0);
        foreach (var peer in rig.Directory.Playing.ToList())
            if (rig.MapOf(peer) == WarKit.Arena) rig.Send(peer, new WarLeaveMessage());
        rig.World.Seconds(4);
        rig.World.Dropped.ShouldContain(first);
        rig.Match.Over.ShouldBeFalse();
        rig.World.Calm();
        rig.Enter(owls[0]);
        rig.MapOf(owls[0]).ShouldBe(WarKit.Arena);
        rig.World.InstanceOf(owls[0].Character).ShouldNotBeSameAs(first);
        rig.Match.First.ShouldBe(score, "the score is the match's, not the instance's");
    }

    // ---- death, respawn, protection ----

    [Fact]
    public void A_dead_fighter_loses_nothing_and_is_put_back_at_its_base_after_the_delay_protected()
    {
        var rig = new WarRig(WarKit.Build(scoreToWin: 1000));
        var (owls, shift) = rig.Fight();
        var (killer, victim) = (owls[0], shift[0]);
        rig.World.Seconds(3);   // the arrival's protection is over
        rig.World.Boost(killer.Character);
        var progress = rig.World.Progress(victim.Character);
        progress.BaseLevel = 5;
        progress.BaseExp = 40;
        rig.World.Inventories.TryGet(victim.Character, out var bag).ShouldBeTrue();
        bag.Currency = 77;
        var items = bag.Entries.Count;
        rig.Stand(killer, 10, 6);
        rig.Stand(victim, 11, 6);
        var entity = rig.Entity(victim);
        rig.World.Send(new AttackTarget(killer.Character, victim.Character));
        rig.World.TickUntil(() => entity.Dead, 200, "the death");
        rig.World.Ticks(2);

        rig.World.Of<ExpLost>().ShouldBeEmpty();
        (progress.BaseExp, bag.Currency, bag.Entries.Count).ShouldBe((40, 77, items), "no EXP, currency or item is lost to a war death");

        rig.World.Send(new Respawn(victim.Character));   // the player's own respawn before the delay is over: nothing
        rig.World.Seconds(2);
        entity.Dead.ShouldBeTrue("respawn_seconds is 3");
        rig.World.Seconds(2);
        entity.Dead.ShouldBeFalse("the war system puts it back by itself");
        WarRig.In(WarKit.SecondBase, entity.Cell).ShouldBeTrue("at its own team's base");
        rig.MapOf(victim).ShouldBe(WarKit.Arena);
        entity.Team.ShouldBe(WarTeams.Second);
        rig.Match.TeamOf(victim.Character).ShouldBe(WarTeams.Second, "a respawn keeps the place");
        rig.World.Ticks(4);
        entity.Statuses!.Find(WarKit.Protection).ShouldNotBeNull("protected after the respawn");

        // Protected: a hit does nothing.
        rig.World.Calm();
        rig.World.Ticks(2);
        entity.Statuses!.Find(WarKit.Protection).ShouldBeNull("for respawn_protection_seconds only");
    }

    [Fact]
    public void A_protected_fighter_takes_no_damage()
    {
        var rig = new WarRig(WarKit.Build(scoreToWin: 1000, protectionSeconds: 30));
        var (owls, shift) = rig.Fight();
        rig.World.Ticks(6);
        rig.World.Boost(owls[0].Character);
        rig.Stand(owls[0], 10, 6);
        rig.Stand(shift[0], 11, 6);
        var hp = rig.Entity(shift[0]).Vitals!.Hp;
        rig.World.Send(new AttackTarget(owls[0].Character, shift[0].Character));
        rig.World.TickUntil(() => rig.World.Of<DamageDealt>().Any(d => d.Target == shift[0].Character), 200, "a swing");
        rig.World.Of<DamageDealt>().Where(d => d.Target == shift[0].Character).ShouldAllBe(d => d.Result == HitResults.Immune || d.Result == HitResults.Miss);
        rig.Entity(shift[0]).Vitals!.Hp.ShouldBe(hp);
    }

    // ---- leaving ----

    [Fact]
    public void A_fighter_that_leaves_or_is_no_longer_in_the_guild_is_put_at_the_exit_and_one_that_drops_keeps_its_place()
    {
        var rig = new WarRig(WarKit.Build(scoreToWin: 1000));
        var (owls, shift) = rig.Fight(each: 2);

        // By its own choice.
        rig.Send(owls[1], new WarLeaveMessage());
        rig.World.Ticks(4);
        rig.Pulse();
        rig.MapOf(owls[1]).ShouldBe(WarKit.Hub);
        rig.Entity(owls[1]).Cell.ShouldBe(WarKit.Exit);
        rig.Entity(owls[1]).Team.ShouldBe(WarTeams.None, "a team ends at the door");
        rig.Notices(owls[1]).ShouldContain(WarNotices.Left);
        rig.Match.Count(WarTeams.First).ShouldBe(1);
        rig.Send(owls[1], new WarLeaveMessage());
        rig.Refusal(owls[1])!.Reason.ShouldBe(WarReasons.NotInside);

        // Kicked from the guild (or it left): taken out at the next look.
        rig.Guilds.Views.Remove(shift[1].Character);
        rig.Pulse();
        rig.World.Ticks(4);
        rig.Pulse();
        rig.MapOf(shift[1]).ShouldBe(WarKit.Hub);
        rig.Notices(shift[1]).ShouldContain(WarNotices.Removed);
        rig.Match.Count(WarTeams.Second).ShouldBe(1);
        rig.Send(shift[1], new WarJoinMessage(WarKit.War));
        rig.Refusal(shift[1])!.Reason.ShouldBe(WarReasons.NoGuild);

        // A dropped connection: the character is still in the world for its grace period, and keeps its place.
        rig.Directory.Drop(shift[0]);
        rig.Pulse();
        rig.World.Seconds(2);
        rig.Pulse();
        rig.MapOf(shift[0]).ShouldBe(WarKit.Arena);
        rig.Match.TeamOf(shift[0].Character).ShouldBe(WarTeams.Second);

        // The grace period ends: it leaves the world, and the place is free.
        rig.Directory.Gone(shift[0]);
        rig.World.World.Despawn(shift[0].Character).ShouldBeTrue();
        rig.World.Ticks(4);
        rig.Pulse();
        rig.Match.Count(WarTeams.Second).ShouldBe(0);
        rig.World.Wars.MatchOf(shift[0].Character).ShouldBeNull();
    }

    // ---- reward cuts ----

    [Theory]
    [InlineData(0, WarRewardStates.Withheld, 0)]
    [InlineData(50, WarRewardStates.Reduced, WarKit.WinnerPay / 2)]
    public void A_match_with_too_few_fighters_a_side_pays_less_or_nothing(int percent, string state, long pay)
    {
        var rig = new WarRig(WarKit.Build(scoreToWin: 3, minFighters: 2, lowTurnoutPercent: percent));
        var (owls, _) = rig.Fight(each: 1);
        rig.Stand(owls[0], 11, 5);
        rig.World.TickUntil(() => rig.Match.Over, 100, "three points");
        rig.World.Ticks(4);
        rig.Pulse();
        var result = rig.Result(owls[0])!;
        (result.Outcome, result.Reward, result.Currency).ShouldBe((WarOutcomes.Win, state, pay));
        result.Items.Sum(i => i.Count).ShouldBe(percent == 0 ? 0 : WarKit.WinnerItems / 2);
        rig.Currency(owls[0]).ShouldBe(pay);
    }

    [Fact]
    public void A_guild_passes_over_the_guild_it_met_today_while_another_is_left()
    {
        var rig = new WarRig(WarKit.Build(scoreToWin: 3, clearedGraceSeconds: 1));
        var (owls, shift) = rig.Fight();
        rig.Stand(owls[0], 11, 5);
        rig.World.TickUntil(() => rig.Match.Over, 100, "the first war");
        rig.World.Seconds(3);
        rig.Pulse();
        rig.Currency(owls[0]).ShouldBe(WarKit.WinnerPay);
        rig.MapOf(owls[0]).ShouldBe(WarKit.Hub);

        // The second window of the same game day, with a third guild: the first to sign up passes over the guild it met.
        var crew = rig.Join("Cy", WarRig.Crew, leader: true);
        rig.Wait(12 * 60);                                 // 10:19: between the windows
        rig.Service.PhaseOf(WarKit.War).ShouldBe(WarPhases.Idle);
        rig.Wait(12 * 60);                                 // 10:31
        rig.Service.PhaseOf(WarKit.War).ShouldBe(WarPhases.SignUp);
        rig.SignUp(owls[0]);
        rig.SignUp(shift[0]);
        rig.SignUp(crew);
        rig.StartMatches();
        var match = rig.Match;
        (match.FirstGuild, match.SecondGuild, match.Rematch).ShouldBe((WarRig.Owls, WarRig.Crew, false));
        rig.Notices(shift[0]).ShouldContain(WarNotices.Bye);
    }

    [Fact]
    public void A_rematch_on_the_same_day_is_paired_when_it_is_the_only_pairing_and_pays_nothing()
    {
        var rig = new WarRig(WarKit.Build(scoreToWin: 3, clearedGraceSeconds: 1));
        var (owls, shift) = rig.Fight();
        rig.Stand(owls[0], 11, 5);
        rig.World.TickUntil(() => rig.Match.Over, 100, "the first war");
        rig.World.Seconds(3);
        rig.Pulse();
        rig.Wait(12 * 60);
        rig.Wait(12 * 60);
        rig.SignUp(owls[0]);
        rig.SignUp(shift[0]);
        rig.StartMatches();
        rig.Match.Rematch.ShouldBeTrue();
        rig.World.Calm();
        rig.Enter(owls[0]);
        rig.Enter(shift[0]);
        rig.Stand(owls[0], 11, 5);
        rig.World.TickUntil(() => rig.Match.Over, 100, "the second war");
        rig.World.Ticks(4);
        rig.Pulse();
        var result = rig.Said(owls[0]).OfType<WarResultMessage>().Last();
        (result.Outcome, result.Reward, result.Currency).ShouldBe((WarOutcomes.Win, WarRewardStates.Withheld, 0));
        rig.Currency(owls[0]).ShouldBe(WarKit.WinnerPay, "only the first match of the day paid");
        rig.World.Log.Lines.ShouldContain(l => l.Contains("a rematch today"));
    }

    // ---- content at boot ----

    [Fact]
    public void The_sample_war_is_read_with_its_bases_and_points_and_a_server_built_on_it_ticks()
    {
        var content = WarContent.From(Game.Tests.World.TestGrids.SampleContent);
        var war = content.Wars.ShouldHaveSingleItem();
        (war.Id, war.MapId, war.MapName).ShouldBe(("war.hostile_takeover", "map.boardroom_floor", "The Boardroom Floor"));
        war.Points.Count.ShouldBe(3);
        war.Base(WarTeams.First).Count.ShouldBe(24);
        war.Base(WarTeams.Second).Count.ShouldBe(24);
        Enumerable.Range(0, 20).Select(i => war.BaseCell(WarTeams.First, i)).Distinct().Count().ShouldBe(20, "twenty fighters arrive on twenty cells");
        (war.Winner.Currency, war.Loser.Currency).ShouldBe((400, 120));
        content.Balance.PvpDamagePercent.ShouldBe(40);
        var rig = new Game.Tests.Instances.InstanceRig(Game.Tests.World.TestGrids.SampleContent);
        rig.World.IsPrivate("map.boardroom_floor").ShouldBeTrue();
        rig.Ticks(5);
    }
}
