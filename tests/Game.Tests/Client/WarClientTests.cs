using System.Text;
using Game.Client.Core;
using Game.Client.Core.Bundle;
using Game.Client.Core.Net;
using Game.Client.Core.War;
using Game.Content.ClientExport;
using Game.Server.Net;
using Game.Shared.Protocol;
using Game.Shared.Random;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.World;
using ClientSession = Game.Client.Core.ClientSession;

namespace Game.Tests.Client;

/// <summary>
/// T-1026's client side without the engine: the war book holds only what the server said (the wars, the match a fighter is inside, the result), tells an enemy
/// from a team mate only for the tap, and forgets the match when the server says the character is no longer inside; the words of the panel and the score line,
/// where a team is always a name and a shape; and a team base's team as the display bundle carries it.
/// </summary>
public sealed class WarClientTests
{
    private const string War = "war.hostile_takeover";

    private static WarMessage Wars(string phase, long seconds = 0, bool signedUp = false, WarMatchRecord? match = null, string? guild = "Night Owls", bool leader = true) =>
        new(guild, leader, [new WarRecord(War, "Hostile Takeover", "Hold the rooms.", "The Boardroom Floor", phase, seconds, 20, 2, signedUp, match)]);

    private static WarMatchMessage Match(long first, long second, long seconds, IReadOnlyList<WarFighterRecord>? fighters, params WarPointRecord[] points) =>
        new(War, 1, first, second, 1200, seconds, points.Length > 0 ? points : [new WarPointRecord(1, 0), new WarPointRecord(2, 0), new WarPointRecord(3, 0)], fighters);

    [Fact]
    public void The_book_shows_the_wars_as_the_server_sent_them_and_counts_the_time_from_the_servers_number()
    {
        var book = new WarBook();
        (book.Known, book.Guild, book.Leader, book.Wars.Count, book.InMatch).ShouldBe((false, null, false, 0, false));
        book.Apply(Wars(WarPhases.SignUp, 600, signedUp: true), 100);
        (book.Known, book.Guild, book.Leader).ShouldBe((true, "Night Owls", true));
        book.Wars[0].SignedUp.ShouldBeTrue();
        book.PhaseSeconds(0, 100).ShouldBe(600);
        book.PhaseSeconds(0, 130.2).ShouldBe(570);
        book.PhaseSeconds(0, 9999).ShouldBe(0);
        book.PhaseSeconds(5, 100).ShouldBe(0, "no such war");
        book.Apply(Wars(WarPhases.Idle), 200);
        book.PhaseSeconds(0, 200).ShouldBe(0, "the server gave no time");
    }

    [Fact]
    public void Inside_a_match_the_book_knows_the_teams_and_who_is_an_enemy_only_while_the_match_runs()
    {
        var book = new WarBook();
        book.IsEnemy(31).ShouldBeFalse();
        var roster = book.RosterVersion;
        book.Apply(Match(0, 0, 900, [new WarFighterRecord(12, 1), new WarFighterRecord(13, 1), new WarFighterRecord(31, 2)]), 50);
        (book.InMatch, book.MatchWar, book.Team, book.Target, book.FighterCount).ShouldBe((true, War, 1, 1200, 3));
        book.RosterVersion.ShouldBeGreaterThan(roster);
        (book.TeamOf(12), book.TeamOf(31), book.TeamOf(99)).ShouldBe((1, 2, 0));
        (book.IsEnemy(31), book.IsEnemy(13), book.IsEnemy(12), book.IsEnemy(99)).ShouldBe((true, false, false, false), "the other team only: never a team mate, itself or a stranger");
        book.SecondsLeft(50).ShouldBe(900);
        book.SecondsLeft(110.5).ShouldBe(840);

        // A score message without the roster keeps the roster the book has.
        roster = book.RosterVersion;
        book.Apply(Match(310, 295, 512, null, new WarPointRecord(1, 1), new WarPointRecord(2, 0, true), new WarPointRecord(3, 2)), 400);
        (book.First, book.Second, book.FighterCount, book.RosterVersion).ShouldBe((310, 295, 3, roster));
        book.Points[1].ShouldBe(new WarPointRecord(2, 0, true));
        book.IsEnemy(31).ShouldBeTrue();

        // The result: nobody is an enemy any more, and the time is over.
        book.Apply(new WarResultMessage(War, WarOutcomes.Win, 1, 1200, 870, WarRewardStates.Full, 400, [new WarRewardItemRecord("item.healing_draught", 3)]));
        (book.Result!.Outcome, book.First, book.Second).ShouldBe((WarOutcomes.Win, 1200, 870));
        book.IsEnemy(31).ShouldBeFalse();
        book.SecondsLeft(400).ShouldBe(0);
        book.InMatch.ShouldBeTrue("still inside until the instance closes");
    }

    [Fact]
    public void The_match_is_forgotten_when_the_server_says_the_character_is_no_longer_inside_or_the_result_is_dismissed()
    {
        var book = new WarBook();
        book.Apply(Match(5, 0, 100, [new WarFighterRecord(12, 1), new WarFighterRecord(31, 2)]), 0);
        book.Apply(Wars(WarPhases.Match, 100, match: new WarMatchRecord("Day Shift", 1, 1, 1, Inside: true)), 0);
        book.InMatch.ShouldBeTrue("the wars as they stand, with the character inside");
        book.Apply(Wars(WarPhases.Match, 90, match: new WarMatchRecord("Day Shift", 1, 0, 1)), 10);
        (book.InMatch, book.Team, book.FighterCount, book.Points.Count, book.TeamOf(31)).ShouldBe((false, 0, 0, 0, 0));

        book.Apply(Match(5, 0, 100, [new WarFighterRecord(12, 1)]), 20);
        book.Apply(new WarResultMessage(War, WarOutcomes.Tie, 1, 5, 5, WarRewardStates.Withheld, 0, []));
        book.DismissResult();
        (book.Result, book.InMatch).ShouldBe((null, false));
        var version = book.Version;
        book.DismissResult();
        book.Version.ShouldBe(version, "nothing to dismiss: nothing redraws");

        book.Apply(Match(5, 0, 100, [new WarFighterRecord(12, 1)]), 30);
        book.Clear();
        (book.Known, book.InMatch, book.Wars.Count, book.Notice).ShouldBe((false, false, 0, null));
    }

    [Fact]
    public void A_notice_and_a_refusal_become_words()
    {
        var book = new WarBook();
        book.Apply(new WarNoticeMessage(WarNotices.Paired, War, "Day Shift"));
        book.Notice.ShouldBe("The war begins: your guild fights Day Shift. Open Guild war to join.");
        book.Apply(new WarRefusedMessage(MessageTypes.WarJoin, WarReasons.TeamFull));
        book.Notice.ShouldBe(UiText.WarRefused(WarReasons.TeamFull, null));
        foreach (var notice in WarNotices.All.Ordered) UiText.WarNotice(notice, null).ShouldNotBe(UiText.WarNotice("nothing", null), notice);
        foreach (var reason in WarReasons.All.Ordered.Where(r => r != WarReasons.Unavailable))
            UiText.WarRefused(reason, null).ShouldNotBe(UiText.WarRefused(WarReasons.Unavailable, null), reason);
        UiText.WarRefused(WarReasons.RateLimited, 4).ShouldContain("4 s");
    }

    [Fact]
    public void A_team_is_always_named_with_its_shape_and_the_score_line_says_who_holds_each_point()
    {
        (UiText.WarTeam(1), UiText.WarTeam(2)).ShouldBe(("Blue ●", "Orange ■"));
        UiText.WarTeamMark(1).ShouldNotBe(UiText.WarTeamMark(2));
        UiText.WarTeamMark(0).ShouldNotBe(UiText.WarTeamMark(1));
        var line = UiText.WarScore(2, 310, 295, 1200, 512, [new WarPointRecord(1, 1), new WarPointRecord(2, 0, true), new WarPointRecord(3, 2)]);
        line.ShouldBe("Blue ● 310 : 295 Orange ■ you · first to 1200 · 8:32 · A● B○! C■");
        UiText.WarScore(1, 0, 0, 30, 3725, []).ShouldBe("You Blue ● 0 : 0 Orange ■ · first to 30 · 1:02:05");
        (UiText.WarClock(0), UiText.WarClock(59), UiText.WarClock(600), UiText.WarClock(-5)).ShouldBe(("0:00", "0:59", "10:00", "0:00"));
    }

    [Fact]
    public void The_panels_lines_say_where_a_war_stands_and_what_the_guild_has_to_do_with_it()
    {
        UiText.WarGuildLine(null, false).ShouldContain("no guild");
        UiText.WarGuildLine("Night Owls", true).ShouldBe("You lead Night Owls: you sign it up.");
        UiText.WarGuildLine("Night Owls", false).ShouldBe("You fight for Night Owls. Its leader signs it up.");
        UiText.WarPhaseLine(WarPhases.Idle, 3600, 0, 20, "The Boardroom Floor").ShouldBe("Sign-up opens in 1:00:00 · 20 a side on The Boardroom Floor");
        UiText.WarPhaseLine(WarPhases.SignUp, 272, 3, 20, "x").ShouldBe("Sign-up open, 4:32 left · 3 guilds signed up");
        UiText.WarPhaseLine(WarPhases.SignUp, 5, 1, 20, "x").ShouldContain("1 guild signed up");
        UiText.WarPhaseLine(WarPhases.Match, 512, 4, 20, "The Boardroom Floor").ShouldBe("Fighting on The Boardroom Floor, 8:32 left");
        var record = Wars(WarPhases.Match, match: new WarMatchRecord("Day Shift", 2, 12, 9, true)).Wars[0];
        UiText.WarOwnLine(record, true).ShouldBe("Against Day Shift. You are Orange ■. Inside: 12 of yours, 9 of theirs.");
        UiText.WarOwnLine(record, false).ShouldBe(string.Empty, "no guild: no part in it");
        UiText.WarOwnLine(Wars(WarPhases.Match).Wars[0], true).ShouldBe("Your guild has no match this time.");
        UiText.WarOwnLine(Wars(WarPhases.SignUp, signedUp: true).Wars[0], true).ShouldBe("Your guild is signed up.");
        UiText.WarResult(WarOutcomes.Win, 1, 1200, 870, WarRewardStates.Full, 400, "pesos", ["3 Healing Draught"])
            .ShouldBe("Takeover complete: your guild won. Blue ● 1200 : 870 Orange ■. You were Blue ●. You got 400 pesos, 3 Healing Draught.");
        UiText.WarResult(WarOutcomes.Tie, 2, 5, 5, WarRewardStates.Withheld, 0, "pesos", []).ShouldContain("No reward");
        UiText.WarResult(WarOutcomes.Loss, 2, 5, 9, WarRewardStates.BagFull, 120, "pesos", []).ShouldContain("no room");
    }

    private sealed class ScriptedSocket : IClientSocket
    {
        public readonly Queue<SocketEvent> Events = new();
        public readonly List<string> Sent = new();

        public void Open(string url) { }

        public void Send(byte[] utf8) => Sent.Add(Encoding.UTF8.GetString(utf8));

        public void Close() { }

        public bool TryDequeue(out SocketEvent socketEvent) => Events.TryDequeue(out socketEvent);

        public void Push(ServerMessage message) => Events.Enqueue(new SocketEvent(SocketEventKind.Message, message));
    }

    private static DisplayBundle Bundle()
    {
        DisplayBundle.TryRead(ClientBundleExporter.Export(TestGrids.SampleContent).FileBytes, out var bundle, out _).ShouldBe(BundleStatus.Ok);
        return bundle!;
    }

    [Fact]
    public void A_tap_on_a_fighter_of_the_other_team_asks_to_attack_it_and_a_tap_on_anybody_else_does_not()
    {
        var socket = new ScriptedSocket();
        var session = new ClientSession(new ClientConfig { AllowCleartext = true }, Bundle(), socket, new Pcg32Random(1));
        session.Login("Ada", 0);
        socket.Events.Enqueue(new SocketEvent(SocketEventKind.Opened));
        socket.Push(new WelcomeMessage(1, 1, "map.boardroom_floor", 10, null, "token"));
        socket.Push(new SnapshotMessage(1, "map.boardroom_floor", 1,
        [
            new EntityRecord(1, EntityKinds.Player, "job.wanderer", new GridCell(5, 5), Directions.N, null, 0),
            new EntityRecord(2, EntityKinds.Player, "job.wanderer", new GridCell(6, 5), Directions.N, null, 0),
            new EntityRecord(3, EntityKinds.Player, "job.wanderer", new GridCell(7, 5), Directions.N, null, 0),
        ], new VitalsRecord(40, 40, 10, 10)));
        session.Update(0, 0);
        session.Connection.Phase.ShouldBe(ConnectionPhase.Online);
        socket.Sent.Clear();

        session.TapPlayer(3);
        socket.Sent.ShouldBeEmpty("outside a match a tap on a player sends nothing: the party panel offers an invite");

        socket.Push(new WarMatchMessage(War, 1, 0, 0, 1200, 900, [new WarPointRecord(1, 0)], [new WarFighterRecord(1, 1), new WarFighterRecord(2, 1), new WarFighterRecord(3, 2)]));
        session.Update(1, 1);
        session.War.InMatch.ShouldBeTrue();
        session.TapPlayer(2);
        socket.Sent.ShouldBeEmpty("a team mate is not attacked");
        session.TapPlayer(3);
        ProtocolJson.ReadClient(Encoding.UTF8.GetBytes(socket.Sent.ShouldHaveSingleItem())).Message.ShouldBeOfType<AttackMessage>().Target.ShouldBe(3);

        // The panel's intents carry the war's id and nothing the server decides.
        socket.Sent.Clear();
        session.SignUpForWar(War);
        session.JoinWar(War);
        session.LeaveWar();
        session.LookAtWars();
        socket.Sent.ShouldBe([$$"""{"type":"war_signup","war":"{{War}}"}""", $$"""{"type":"war_join","war":"{{War}}"}""", """{"type":"war_leave"}""", """{"type":"war_look"}"""]);

        // A refusal and a notice are said on the flash line; a new login forgets everything.
        socket.Push(new WarRefusedMessage(MessageTypes.WarJoin, WarReasons.TeamFull));
        session.Update(2, 2);
        session.Ui.Flash.ShouldBe(UiText.WarRefused(WarReasons.TeamFull, null));
    }

    [Fact]
    public void The_display_bundle_carries_the_war_maps_zones_with_each_bases_team()
    {
        Bundle().TryGetMap("map.boardroom_floor", out var map).ShouldBeTrue();
        map!.Zones.Count(z => z.Kind == ZoneKinds.Capture).ShouldBe(3);
        map.Zones.Where(z => z.Kind == ZoneKinds.TeamBase).Select(z => z.Team).ShouldBe([1, 2]);
        map.Zones.Where(z => z.Kind != ZoneKinds.TeamBase).ShouldAllBe(z => z.Team == 0);
        var first = map.Zones.First(z => z.Kind == ZoneKinds.TeamBase && z.Team == 1).Area;
        var second = map.Zones.First(z => z.Kind == ZoneKinds.TeamBase && z.Team == 2).Area;
        (first.X + first.W - 1 + second.X).ShouldBe(map.Width - 1, "the two bases mirror each other");
    }
}
