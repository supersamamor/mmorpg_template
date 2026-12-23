using Game.Client.Core;
using Game.Client.Core.Ui;
using Game.Client.Core.Ui.Kit;

namespace Game.Tests.Client;

/// <summary>
/// The pure rules of the HUD's parts (T-1046, design D-1045 "HUD"): a skill slot's state and words, the cost badge, a status's frame, mark and timer, the boss
/// frame's stamps and the phase cue, the Menu sheet's tiles and counts, the message line's kinds, and the Attack button's pick.
/// </summary>
public class HudRulesTests
{
    // ---- skill slots ----

    [Theory]
    [InlineData(true, false, 0.0, 50, 26, 3, null, SlotState.Empty)]
    [InlineData(true, true, 4.0, 0, 26, 3, 9.0, SlotState.Empty)]            // an empty slot is empty whatever else is said
    [InlineData(false, true, 0.0, 50, 26, 3, null, SlotState.Waiting)]
    [InlineData(false, true, 4.0, 0, 26, 3, 9.0, SlotState.Waiting)]          // waiting for its target comes first: the press was taken
    [InlineData(false, false, 2.5, 50, 26, 3, 1.0, SlotState.Cooldown)]
    [InlineData(false, false, 2.5, 0, 26, 3, 9.0, SlotState.Cooldown)]        // a cooldown hides the other hints
    [InlineData(false, false, 0.0, 25, 26, 3, 1.0, SlotState.NoSp)]
    [InlineData(false, false, 0.0, 26, 26, 3, 1.0, SlotState.Ready)]          // exactly enough SP
    [InlineData(false, false, 0.0, 50, 26, 3, 4.0, SlotState.TooFar)]
    [InlineData(false, false, 0.0, 50, 26, 3, 3.4, SlotState.Ready)]          // inside the range, with half a cell of slack for a position between cells
    [InlineData(false, false, 0.0, 50, 26, 3, null, SlotState.Ready)]         // no target: nothing is too far
    [InlineData(false, false, 0.0, 50, 26, 0, 20.0, SlotState.Ready)]         // a skill on the caster has no range
    [InlineData(false, false, 0.0, 50, 0, 3, 1.0, SlotState.Ready)]           // a skill that costs nothing
    public void A_slots_state_follows_what_the_client_holds(bool empty, bool waiting, double cooldown, int sp, int cost, int range, double? distance, SlotState expected) =>
        SkillSlotRules.StateOf(empty, waiting, cooldown, sp, cost, range, distance).ShouldBe(expected);

    [Fact]
    public void Every_slot_state_but_ready_has_words_or_a_shape_and_the_words_are_the_designs()
    {
        SkillSlotRules.Words(SlotState.TooFar).ShouldBe("Too far");
        SkillSlotRules.Words(SlotState.Waiting).ShouldBe("Tap a target");
        SkillSlotRules.Words(SlotState.Ready).ShouldBeEmpty();
        SkillSlotRules.Words(SlotState.Cooldown).ShouldBeEmpty();   // its mark is the sweep with the seconds
        foreach (SlotState state in Enum.GetValues<SlotState>())
        {
            if (state == SlotState.Ready) continue;
            // Never colour alone: words above the slot, or a mark that is a shape (KitMarks), or the badge's own words ("SP 26").
            (SkillSlotRules.Words(state).Length > 0 || KitMarks.Of(state).Any(KitMarks.IsNotColourOnly)).ShouldBeTrue(state.ToString());
        }
        SkillSlotRules.Dimmed(SlotState.Cooldown).ShouldBeTrue();
        SkillSlotRules.Dimmed(SlotState.NoSp).ShouldBeTrue();
        SkillSlotRules.Dimmed(SlotState.TooFar).ShouldBeTrue();
        SkillSlotRules.Dimmed(SlotState.Ready).ShouldBeFalse();
        SkillSlotRules.Dimmed(SlotState.Waiting).ShouldBeFalse();
    }

    [Theory]
    [InlineData(26, 0, false, "26")]
    [InlineData(16, 22, false, "16 · 22p")]
    [InlineData(26, 0, true, "SP 26")]
    [InlineData(16, 22, true, "SP 16")]
    [InlineData(0, 0, false, "")]
    [InlineData(0, 22, false, "0 · 22p")]
    public void The_cost_badge_reads_as_the_design(int sp, long currency, bool shortOfSp, string expected) =>
        SkillSlotRules.CostText(sp, currency, shortOfSp, UiText.CurrencyLetter("pesos")).ShouldBe(expected);

    [Fact]
    public void The_currency_letter_is_the_first_letter_of_the_bundles_currency_name()
    {
        UiText.CurrencyLetter("Pesos").ShouldBe("p");
        UiText.CurrencyLetter("zeny").ShouldBe("z");
        UiText.CurrencyLetter(null).ShouldBeEmpty();
        UiText.CurrencyLetter(string.Empty).ShouldBeEmpty();
    }

    [Fact]
    public void A_cooldown_sweep_moves_in_steps_so_a_frame_with_the_same_step_redraws_nothing()
    {
        SkillSlotRules.SweepStep(0).ShouldBe(0);
        SkillSlotRules.SweepStep(1).ShouldBe(64);
        SkillSlotRules.SweepStep(0.001).ShouldBe(1, "a cooldown that runs always shows a sliver");
        SkillSlotRules.SweepStep(0.5).ShouldBe(32);
        SkillSlotRules.SweepStep(0.5001).ShouldBe(33);
        SkillSlotRules.SweepStep(7).ShouldBe(64);
        SkillSlotRules.SweepStep(-1).ShouldBe(0);
        SkillSlotRules.Cells(1, 1, 4, 3).ShouldBe(3);   // the larger axis, as ranges are counted on the grid
    }

    // ---- statuses ----

    [Fact]
    public void A_buff_and_a_debuff_differ_by_frame_and_mark()
    {
        StatusRules.FrameOf(false).ShouldBe(UiKeys.StatusBuff);
        StatusRules.FrameOf(true).ShouldBe(UiKeys.StatusDebuff);
        StatusRules.MarkOf(false).ShouldBe(UiKeys.Glyphs.Up);
        StatusRules.MarkOf(true).ShouldBe(UiKeys.Glyphs.Down);
        StatusRules.FrameOf(true).ShouldNotBe(StatusRules.FrameOf(false));
        UiText.StatusKind(true).ShouldBe("Debuff");
        UiText.StatusKind(false).ShouldBe("Buff");
    }

    [Theory]
    [InlineData(0, "0s")]
    [InlineData(42, "42s")]
    [InlineData(59, "59s")]
    [InlineData(60, "1m")]
    [InlineData(61, "2m")]
    [InlineData(240, "4m")]
    [InlineData(3_600, "1h")]
    [InlineData(7_201, "3h")]
    [InlineData(UiText.StatusNoTimerSeconds + 1, "on")]
    public void A_statuss_timer_is_short(int seconds, string expected) => StatusRules.TimerText(seconds).ShouldBe(expected);

    [Fact]
    public void Stacks_show_from_two_and_the_row_holds_what_fits()
    {
        StatusRules.StacksText(1).ShouldBeEmpty();
        StatusRules.StacksText(3).ShouldBe("×3");
        StatusRules.Fit(262, 30, 9).ShouldBe(6);
        StatusRules.Fit(10, 30, 9).ShouldBe(1, "never none");
        UiText.StatusLine(true, 3, 6).ShouldBe("Debuff · ×3 · 6s left");
        UiText.StatusLine(false, 1, UiText.StatusNoTimerSeconds + 1).ShouldBe("Buff · while it lasts");
    }

    // ---- the boss frame ----

    [Fact]
    public void A_stamp_for_each_phase_that_has_begun_and_none_for_one_to_come()
    {
        BossFrameRules.Stamps(0).ShouldBe(0);
        BossFrameRules.Stamps(1).ShouldBe(0, "the first phase has no stamp: the fight simply began");
        BossFrameRules.Stamps(2).ShouldBe(1);
        BossFrameRules.Stamps(4).ShouldBe(3);
        BossFrameRules.StampText(2).ShouldBe("Phase 2");
        BossFrameRules.Percent(0.64).ShouldBe("64%");
        BossFrameRules.Percent(1).ShouldBe("100%");
        BossFrameRules.Percent(0.001).ShouldBe("1%", "never 0% while it lives");
        BossFrameRules.Percent(0).ShouldBe("0%");
    }

    [Fact]
    public void The_phase_cue_lands_only_when_a_phase_begins_while_watching()
    {
        var cue = new PhaseCue();
        // A boss already in its second phase comes into view: no cue.
        cue.Update(7, 2, 0, 10).ShouldBeFalse();
        cue.Alpha(10).ShouldBe(0);
        cue.Update(7, 2, 0, 11).ShouldBeFalse();
        // Its third phase begins: the count of phases begun while watching moves.
        cue.Update(7, 3, 1, 12).ShouldBeTrue();
        cue.Phase.ShouldBe(3);
        cue.Alpha(12).ShouldBe(1);
        cue.Update(7, 3, 1, 12.5).ShouldBeFalse("the same count: no second cue");
        cue.Alpha(12.5).ShouldBe(1);
        cue.Alpha(12 + PhaseCue.Seconds - 0.1).ShouldBeInRange(0.01, 0.99);   // fading
        cue.Alpha(12 + PhaseCue.Seconds + 0.01).ShouldBe(0);
        // Another target, even with a higher count, fires none; nor does a count that went back (the entity left and returned).
        cue.Update(8, 2, 5, 20).ShouldBeFalse();
        cue.Alpha(20).ShouldBe(0);
        cue.Update(8, 2, 0, 21).ShouldBeFalse();
        cue.Update(8, 3, 1, 22).ShouldBeTrue();
        cue.Clear();
        cue.Alpha(22).ShouldBe(0);
        cue.Update(8, 3, 1, 23).ShouldBeFalse("a target taken again starts from its count");
    }

    // ---- the Menu sheet ----

    [Fact]
    public void Every_panel_the_old_buttons_reached_has_a_tile_with_a_word_and_a_glyph()
    {
        var all = MenuTiles.All;
        all.Distinct().Count().ShouldBe(all.Count);
        Enum.GetValues<MenuTile>().ShouldAllBe(tile => all.Contains(tile));
        foreach (var wanted in new[]
                 {
                     MenuTile.Bag, MenuTile.Skills, MenuTile.Quests, MenuTile.Party, MenuTile.Duo, MenuTile.Guild, MenuTile.Map, MenuTile.Options, MenuTile.Stats, MenuTile.Outfits,
                     MenuTile.Queue, MenuTile.Overtime, MenuTile.War, MenuTile.Chat,
                 })
            all.ShouldContain(wanted);
        // The design's order: Bag first, then the twelve it draws; the war and chat after them.
        all.Take(12).ShouldBe([MenuTile.Bag, MenuTile.Skills, MenuTile.Quests, MenuTile.Party, MenuTile.Duo, MenuTile.Guild, MenuTile.Map, MenuTile.Options, MenuTile.Stats,
            MenuTile.Outfits, MenuTile.Queue, MenuTile.Overtime]);
        foreach (var tile in all)
        {
            MenuTiles.Word(tile).ShouldNotBeNullOrWhiteSpace(tile.ToString());
            UiKeys.All.ShouldContain(MenuTiles.Glyph(tile), tile.ToString());
        }
        all.Select(MenuTiles.Word).Distinct().Count().ShouldBe(all.Count, "no two tiles read the same");
    }

    [Fact]
    public void Counts_say_what_waits_behind_a_tile_and_behind_menu()
    {
        MenuTiles.Count(MenuTile.Skills, 3, 2).ShouldBe(3);
        MenuTiles.Count(MenuTile.Stats, 3, 2).ShouldBe(2);
        MenuTiles.Count(MenuTile.Bag, 3, 2).ShouldBe(0);
        MenuTiles.Count(MenuTile.Skills, -1, 0).ShouldBe(0);
        MenuTiles.Total(3, 2).ShouldBe(5);
        MenuTiles.Total(0, 0).ShouldBe(0);
        MenuTiles.Columns(332, 76, 8, 4).ShouldBe(4);   // the design's sheet at 720p: four tiles of 76 with 8 between
        MenuTiles.Columns(200, 76, 8, 4).ShouldBe(2);
        MenuTiles.Columns(10, 76, 8, 4).ShouldBe(2, "never under two");
        MenuTiles.Columns(900, 64, 6, 7).ShouldBe(7, "never more than wanted");
        UiText.ConnectionLine("Online", "Sinag Central", 2).ShouldBe("Online · Sinag Central · Channel 2");
        UiText.ConnectionLine("Online", null, 0).ShouldBe("Online");
    }

    // ---- the message line ----

    [Fact]
    public void A_line_is_a_toast_a_refusal_or_an_announcement_by_where_it_came_from()
    {
        MessageRules.KindOf(MessageSource.Event).ShouldBe(MessageKind.Toast);
        MessageRules.KindOf(MessageSource.Refusal).ShouldBe(MessageKind.Refusal);
        MessageRules.KindOf(MessageSource.Announcement).ShouldBe(MessageKind.Announcement);
        // A refusal has a warning sign and a dashed frame, a toast a tick and a solid one: never colour alone.
        KitMarks.GlyphOf(MessageKind.Refusal).ShouldBe(UiKeys.Glyphs.Warn);
        KitMarks.GlyphOf(MessageKind.Toast).ShouldBe(UiKeys.Glyphs.Check);
        KitMarks.FrameOf(MessageKind.Refusal).ShouldNotBe(KitMarks.FrameOf(MessageKind.Toast));
    }

    [Fact]
    public void On_a_shared_line_an_announcement_has_the_line_while_it_shows()
    {
        MessageRules.Pick("Maintenance at 6.", "You cannot reach that.", MessageKind.Refusal, out var text).ShouldBe(MessageKind.Announcement);
        text.ShouldBe("Maintenance at 6.");
        MessageRules.Pick(string.Empty, "You cannot reach that.", MessageKind.Refusal, out text).ShouldBe(MessageKind.Refusal);
        text.ShouldBe("You cannot reach that.");
        MessageRules.Pick(string.Empty, "Picked up a thing", MessageKind.Toast, out text).ShouldBe(MessageKind.Toast);
        MessageRules.Pick(string.Empty, string.Empty, MessageKind.Toast, out text);
        text.ShouldBeEmpty();
    }

    [Fact]
    public void The_client_marks_a_refusal_as_one_and_everything_else_as_a_toast()
    {
        var ui = new UiState(new ClientConfig(), ClientBundleFixture.Bundle());
        ui.FlashKind.ShouldBe(MessageKind.Toast);
        // The server refused an intent: its words are drawn as a refusal.
        ui.OnRejected(new Game.Shared.Protocol.RejectedMessage(Game.Shared.Protocol.MessageTypes.PickUp, Game.Shared.Vocabulary.ItemReasons.TooHeavy, null, 9), 1);
        ui.Flash.ShouldNotBeEmpty();
        ui.FlashKind.ShouldBe(MessageKind.Refusal);
        // Something happened: a toast again.
        ui.OnParty("Ada joined the party.", 2);
        ui.FlashKind.ShouldBe(MessageKind.Toast);
        ui.OnParty("Ada has an invite to answer first.", 3, refused: true);
        ui.FlashKind.ShouldBe(MessageKind.Refusal);
        // The client's own line when Attack finds nothing: a refusal, in its own words.
        ui.OnOutfitGained("outfit.none", 4);
        ui.FlashKind.ShouldBe(MessageKind.Toast);
        var version = ui.Version;
        ui.Notice(UiText.AttackNothing, MessageSource.Refusal, 5);
        ui.Flash.ShouldBe(UiText.AttackNothing);
        ui.FlashKind.ShouldBe(MessageKind.Refusal);
        ui.Version.ShouldBeGreaterThan(version);
    }

    // ---- the Attack button ----

    [Fact]
    public void Attack_with_no_target_picks_the_nearest_living_monster_on_the_screen()
    {
        var candidates = new List<TargetCandidate>
        {
            new(10, 9, 0, monster: true, alive: true, onScreen: true),
            new(11, 3, 4, monster: true, alive: true, onScreen: true),     // 5 away
            new(12, 1, 0, monster: true, alive: false, onScreen: true),    // nearer, but dead
            new(13, 0, 1, monster: false, alive: true, onScreen: true),    // nearer, but a player: never picked, in a guild war too
            new(14, 2, 0, monster: true, alive: true, onScreen: false),    // nearer, but off the screen
        };
        NearestTarget.Pick(candidates, 0, 0).ShouldBe(11);
        NearestTarget.Pick(candidates, 9, 1).ShouldBe(10);
    }

    [Fact]
    public void Of_two_as_near_the_lower_id_wins_and_with_none_there_is_no_pick()
    {
        var tie = new List<TargetCandidate>
        {
            new(31, 0, 3, true, true, true), new(30, 3, 0, true, true, true), new(32, -3, 0, true, true, true),
        };
        NearestTarget.Pick(tie, 0, 0).ShouldBe(30);
        tie.Reverse();
        NearestTarget.Pick(tie, 0, 0).ShouldBe(30, "the order they are held in does not matter");
        NearestTarget.Pick(new List<TargetCandidate>(), 0, 0).ShouldBeNull();
        NearestTarget.Pick(new List<TargetCandidate> { new(1, 0, 0, true, false, true), new(2, 0, 0, false, true, true) }, 0, 0).ShouldBeNull();
    }

    // ---- words ----

    [Fact]
    public void The_huds_numbers_read_as_the_design()
    {
        UiText.OutOf(128_450, 128_450).ShouldBe("128,450 / 128,450");
        UiText.OutOf(214, 301).ShouldBe("214 / 301");
        UiText.Level(24).ShouldBe("Lv 24");
        UiText.NameAndJob("Maricel", "Accounts Payable").ShouldBe("Maricel · Accounts Payable");
        UiText.NameAndJob("Maricel", string.Empty).ShouldBe("Maricel");
        UiText.Count(12, 30).ShouldBe("12/30");
        UiText.PartyStanding(4, 5).ShouldBe("Party 4/5");
        UiText.TrackPoints(55, 100, "KPI").ShouldBe("55 / 100 KPI");
        UiText.TrackClaimedOf(2, 4).ShouldBe("2 of 4");
        UiText.TrackTag("DTR", 55).ShouldBe("DTR 55");
        UiText.ChannelShort(2).ShouldBe("Ch 2");
        UiText.EventChip("Night Differential", 0).ShouldBe("Night Differential");
        UiText.EventChip("Night Differential", 2).ShouldBe("Night Differential +2");
        UiText.RiskChipPouch("Unbanked OT loot", 4, 20).ShouldBe("Unbanked OT loot 4/20");
        UiText.HudSample.LongBoss.Length.ShouldBe(24, "the longest boss name the content allows");
    }
}
