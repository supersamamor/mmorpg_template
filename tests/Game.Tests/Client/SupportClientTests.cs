using System.Text;
using Game.Client.Core;
using Game.Client.Core.Autopilot;
using Game.Client.Core.Bundle;
using Game.Client.Core.Net;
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
/// Support mode's client side (T-1097): the client sends only start (with its options), the same start again when an option changes, and stop; it shows the server's status and says why
/// a run ended or a start was refused, in support mode's own words. Nothing in the client decides whom to heal, when to buff or where to walk.
/// </summary>
public sealed class SupportClientTests
{
    private const long Leader = 7;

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

    private static (ClientSession Session, ScriptedSocket Socket) Playing()
    {
        var socket = new ScriptedSocket();
        var session = new ClientSession(new ClientConfig { AllowCleartext = true }, Bundle(), socket, new Pcg32Random(1));
        session.Login("Ada", 0);
        socket.Events.Enqueue(new SocketEvent(SocketEventKind.Opened));
        socket.Push(new WelcomeMessage(1, 1, "map.starter_meadow", 10, null, "token"));
        socket.Push(new SnapshotMessage(1, "map.starter_meadow", 1,
            [new EntityRecord(1, EntityKinds.Player, "job.wanderer", new GridCell(5, 5), Directions.N, null, 0)], new VitalsRecord(40, 40, 10, 10)));
        socket.Push(new SkillsMessage("job.wanderer", 0, [new SkillLevelRecord("skill.second_wind", 1)], [], []));
        session.Update(0, 0);
        session.Connection.Phase.ShouldBe(ConnectionPhase.Online);
        socket.Sent.Clear();
        return (session, socket);
    }

    private static List<ClientMessage> Sent(ScriptedSocket socket) =>
        socket.Sent.Select(s => ProtocolJson.ReadClient(Encoding.UTF8.GetBytes(s)).Message!).ToList();

    private static void Hear(ClientSession session, ScriptedSocket socket, ServerMessage message, double now = 1)
    {
        socket.Push(message);
        session.Update(now, now);
    }

    [Fact]
    public void Follow_sends_one_start_with_the_leader_the_bar_and_the_options_and_nothing_else()
    {
        var (session, socket) = Playing();
        session.StartSupport(Leader).ShouldBeTrue();
        var start = Sent(socket).ShouldHaveSingleItem().ShouldBeOfType<StartAutopilotMessage>();
        start.Quests.ShouldBeEmpty();
        (start.Battle, start.Support, start.HealBelow, start.Assist).ShouldBe(((string?)null, (long?)Leader, (int?)null, (bool?)false));
        start.Skills.Select(s => s.Skill).ShouldBe(["skill.second_wind"]);
        session.Autopilot.On.ShouldBeFalse("only the server's word turns it on");
        session.StartSupport(0).ShouldBeFalse();
    }

    [Fact]
    public void An_option_changed_while_it_runs_goes_out_as_the_same_start_again_and_never_before_it_runs()
    {
        var (session, socket) = Playing();
        var model = session.Autopilot;
        model.CycleHealBelow();
        model.ToggleAssist();
        session.UpdateSupport().ShouldBeFalse("nothing runs: nothing to change");
        socket.Sent.ShouldBeEmpty();

        session.StartSupport(Leader);
        Hear(session, socket, new AutopilotMessage(AutopilotModes.Running, null, AutopilotActivities.Following, null));
        model.Support.ShouldBeTrue();
        model.Following(Leader).ShouldBeTrue();
        model.ToggleSupportSkill("skill.second_wind");
        model.SupportUses("skill.second_wind").ShouldBeFalse();
        session.UpdateSupport().ShouldBeTrue();
        var again = Sent(socket).Last().ShouldBeOfType<StartAutopilotMessage>();
        (again.Support, again.HealBelow, again.Assist, again.Skills.Count).ShouldBe((Leader, AutopilotModel.HealBelowChoices[1], true, 0));
        Sent(socket).ShouldAllBe(m => m is StartAutopilotMessage);   // start and options: no move, attack or skill of its own (rule 1)

        session.StopAutopilot().ShouldBeTrue();
        Sent(socket).Last().ShouldBeOfType<StopAutopilotMessage>();
    }

    [Fact]
    public void The_heal_share_goes_round_its_choices_starting_from_the_servers_default()
    {
        var model = new AutopilotModel();
        model.SupportHealBelow.ShouldBeNull();
        foreach (var expected in AutopilotModel.HealBelowChoices.Skip(1).Append(null))
        {
            model.CycleHealBelow();
            model.SupportHealBelow.ShouldBe(expected);
        }
        model.SupportAssist.ShouldBeFalse("assist is off by default");
    }

    [Fact]
    public void A_support_status_is_support_mode_and_every_end_says_why_in_its_words()
    {
        var (session, socket) = Playing();
        session.StartSupport(Leader);
        foreach (var doing in new[] { AutopilotActivities.Following, AutopilotActivities.Healing, AutopilotActivities.Buffing, AutopilotActivities.Assisting })
        {
            Hear(session, socket, new AutopilotMessage(AutopilotModes.Running, null, doing, null));
            (session.Autopilot.Support, session.Autopilot.Battle).ShouldBe((true, false));
            UiText.SupportRunning(doing).ShouldNotContain("…");
            UiText.AutopilotDoing(doing).ShouldNotBe(UiText.AutopilotDoing("something_new"));
        }
        foreach (var stop in AutopilotStops.All)
        {
            Hear(session, socket, new AutopilotMessage(AutopilotModes.Running, null, AutopilotActivities.Following, null), 2);
            Hear(session, socket, new AutopilotMessage(AutopilotModes.Off, null, null, stop), 3);
            session.Ui.Flash.ShouldBe(UiText.SupportEnded(stop));
        }
        foreach (var stop in new[] { AutopilotStops.LeaderLeftMap, AutopilotStops.LeftParty, AutopilotStops.LeaderDied, AutopilotStops.LeaderLost, AutopilotStops.LowHp })
            UiText.SupportEnded(stop).ShouldNotBe(UiText.SupportEnded("something_new"));

        // Auto-battle afterwards is auto-battle again.
        Hear(session, socket, new AutopilotMessage(AutopilotModes.Running, null, AutopilotActivities.Fighting, null), 4);
        (session.Autopilot.Support, session.Autopilot.Battle).ShouldBe((false, true));
    }

    [Fact]
    public void A_refused_support_start_says_why_in_support_modes_words()
    {
        var (session, socket) = Playing();
        session.StartSupport(Leader);
        foreach (var reason in SupportReasons.All.Concat([AutopilotReasons.Dead, AutopilotReasons.TimeLimit, AutopilotReasons.Instance]))
        {
            Hear(session, socket, new RejectedMessage(MessageTypes.StartAutopilot, reason, null));
            session.Ui.Flash.ShouldBe(UiText.SupportRefused(reason));
        }
        SupportReasons.All.Where(r => r != SupportReasons.MixedModes).ShouldAllBe(r => UiText.SupportRefused(r, null) != UiText.SupportRefused("something_new", null));

        session.StartAutoBattle();
        Hear(session, socket, new RejectedMessage(MessageTypes.StartAutopilot, AutopilotReasons.Dead, null));
        session.Ui.Flash.ShouldBe(UiText.AutoBattleRefused(AutopilotReasons.Dead));
    }
}
