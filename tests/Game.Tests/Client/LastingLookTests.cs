using Game.Client.Core;
using Game.Client.Core.Fx;
using Game.Client.Core.Theme;
using Game.Client.Core.Ui;
using Game.Client.Core.World;
using Game.Content.Themes;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Shared.World;

namespace Game.Tests.Client;

/// <summary>
/// T-1092 batch c (D-1091 status rules 2-4 and 6, choice 7): lasting looks (one per place, the cap of 8 in the own-target-party-nearest order, Reduced effects, loops
/// that fade in and go on where they were, no allocation), the status pips, one start per body (a skill's look and the status it gives), and the Reduced effects
/// preference on the device.
/// </summary>
public class LastingLookTests
{
    private static readonly ThemeColor Gold = new(0.97f, 0.73f, 0.19f), Plum = new(0.29f, 0.23f, 0.36f);

    private static FxLook Look(FxFamily family, string? lasting, string motif = "star") =>
        new(family, EffectRecipe.Motifs.ToList().IndexOf(motif), Gold, Plum, Gold, 1, lasting);

    private static readonly FxLook Stun = Look(FxFamily.Control, EffectRecipe.LastingHead);
    private static readonly FxLook Root = Look(FxFamily.Control, EffectRecipe.LastingGround, "coil");
    private static readonly FxLook Bubble = Look(FxFamily.Shield, EffectRecipe.LastingBody, "bubble");
    private static readonly FxLook Spare = Look(FxFamily.Shield, EffectRecipe.LastingHead, "ring");
    private static readonly FxLook Heat = Look(FxFamily.Aura, EffectRecipe.LastingGround, "flame");
    private static readonly FxLook Burn = Look(FxFamily.Debuff, null, "flame");

    // Status ids of the test only: what each one's theme look would be.
    private static FxLook? LookOf(string status) => status switch
    {
        "status.stun" => Stun,
        "status.root" => Root,
        "status.bubble" => Bubble,
        "status.spare" => Spare,
        "status.heat_aura" => Heat,
        "status.burn" => Burn,
        _ => null,
    };

    private static StatusRecord S(string id, int stacks = 1, bool debuff = false) => new(id, stacks, 10_000, debuff);

    private static EntityRecord E(long id, int x, int y, params StatusRecord[] statuses) =>
        new(id, id == 1 ? EntityKinds.Player : EntityKinds.Monster, id == 1 ? null : "monster.a", new GridCell(x, y), Directions.N, null, 0, 1, Statuses: statuses);

    private static WorldView World(params EntityRecord[] entities)
    {
        var world = new WorldView(new ClientConfig());
        world.ApplyWelcome(new WelcomeMessage(1, 1, "map.a", 10));
        world.ApplySnapshot(new SnapshotMessage(0, "map.a", 1, entities), 0);
        return world;
    }

    private static readonly Func<long, bool> NoParty = _ => false;

    // ---- one per place ----

    [Fact]
    public void A_character_shows_one_look_over_the_head_or_body_a_control_before_a_shield_and_one_at_the_feet()
    {
        var world = World(E(1, 1, 1, S("status.bubble"), S("status.stun", debuff: true), S("status.spare"), S("status.root", debuff: true), S("status.burn", debuff: true)));
        var lasting = new LastingLooks(LookOf);
        lasting.Collect(world.Entities, 1, null, NoParty, 0).ShouldBe(2);
        new[] { lasting[0].Status, lasting[1].Status }.ShouldBe(["status.stun", "status.root"], ignoreOrder: true,
            customMessage: "the control wins the head over both shields; the root has the feet; a one-shot debuff lasts nothing");
    }

    [Fact]
    public void Of_two_shields_the_first_applied_shows_and_an_aura_is_left_to_the_ground_rings()
    {
        var world = World(E(1, 1, 1, S("status.spare"), S("status.bubble"), S("status.heat_aura")));
        var lasting = new LastingLooks(LookOf);
        lasting.Collect(world.Entities, 1, null, NoParty, 0).ShouldBe(1);
        lasting[0].Status.ShouldBe("status.spare");
    }

    [Fact]
    public void The_dead_and_characters_without_a_lasting_status_show_none()
    {
        var world = World(E(1, 1, 1, S("status.burn", debuff: true)), E(2, 3, 1), E(3, 4, 1, S("status.stun")) with { Dead = true });
        new LastingLooks(LookOf).Collect(world.Entities, 1, null, NoParty, 0).ShouldBe(0);
    }

    // ---- the cap ----

    [Fact]
    public void At_most_eight_show_the_own_first_then_the_target_the_party_and_the_nearest()
    {
        // Twelve stunned monsters in a row going away from the own character, which is stunned too.
        var records = new List<EntityRecord> { E(1, 0, 0, S("status.stun")) };
        for (var i = 2; i <= 13; i++) records.Add(E(i, i, 0, S("status.stun")));
        var world = World(records.ToArray());
        var lasting = new LastingLooks(LookOf);
        lasting.Collect(world.Entities, ownId: 1, target: 13, isParty: id => id == 12, now: 0).ShouldBe(LastingLooks.MaxShown);
        lasting.Wanted.ShouldBe(13);
        var order = Enumerable.Range(0, lasting.Count).Select(i => lasting[i].Bearer.Id).ToArray();
        order.ShouldBe([1L, 13, 12, 2, 3, 4, 5, 6], "the own, the target (the farthest), the party member, then the nearest");
    }

    [Fact]
    public void Off_screen_characters_give_way_but_the_own_always_shows()
    {
        var world = World(E(1, 0, 0, S("status.stun")), E(2, 2, 0, S("status.stun")), E(3, 30, 0, S("status.stun")));
        var lasting = new LastingLooks(LookOf);
        lasting.Collect(world.Entities, 1, null, NoParty, 0, inView: (x, _) => x < 10 && x > 1).ShouldBe(2);
        Enumerable.Range(0, 2).Select(i => lasting[i].Bearer.Id).ShouldBe([1L, 2]);
    }

    [Fact]
    public void Reduced_effects_keep_only_the_own_character_s_looks()
    {
        var world = World(E(1, 0, 0, S("status.bubble")), E(2, 2, 0, S("status.stun")), E(3, 3, 0, S("status.root")));
        var lasting = new LastingLooks(LookOf) { Reduced = true };
        lasting.Collect(world.Entities, 1, target: 2, NoParty, 0).ShouldBe(1);
        lasting[0].Bearer.Id.ShouldBe(1);
        lasting.Wanted.ShouldBe(3, "the others still want to show; Reduced effects is the player's choice");
        lasting.Reduced = false;
        lasting.Collect(world.Entities, 1, 2, NoParty, 0).ShouldBe(3);
    }

    [Fact]
    public void A_look_goes_on_from_where_it_began_and_one_gone_longer_than_the_grace_begins_again()
    {
        var both = World(E(1, 0, 0, S("status.stun")), E(2, 2, 0, S("status.bubble")));
        var alone = World(E(1, 0, 0, S("status.stun")));
        var lasting = new LastingLooks(LookOf);
        lasting.Collect(both.Entities, 1, null, NoParty, now: 5);
        lasting.Collect(both.Entities, 1, null, NoParty, now: 6);
        Enumerable.Range(0, 2).Select(i => lasting[i].Since).ShouldAllBe(s => s == 5);
        lasting.Collect(alone.Entities, 1, null, NoParty, now: 6.2);
        lasting.Collect(both.Entities, 1, null, NoParty, now: 6.5);
        lasting[1].Since.ShouldBe(5, "gone for a moment (off the screen's edge, under the cap): it goes on where it was, no fade in again");
        lasting.Collect(alone.Entities, 1, null, NoParty, now: 7);
        lasting.Collect(both.Entities, 1, null, NoParty, now: 6.5 + LastingLooks.GraceSeconds + 0.5);
        lasting[0].Since.ShouldBe(5, "the own never left");
        lasting[1].Since.ShouldBe(6.5 + LastingLooks.GraceSeconds + 0.5, "gone longer than the grace: its loop starts again (it fades in)");
    }

    [Fact]
    public void A_look_kept_off_by_the_cap_or_the_screen_keeps_its_start_while_it_still_wants_to_show()
    {
        var world = World(E(1, 0, 0, S("status.stun")), E(2, 2, 0, S("status.bubble")));
        var lasting = new LastingLooks(LookOf);
        lasting.Collect(world.Entities, 1, null, NoParty, now: 5);
        for (var t = 6.0; t < 9; t += 0.5) lasting.Collect(world.Entities, 1, null, NoParty, t, inView: (x, _) => x < 1);   // off the screen for 3 s
        lasting.Collect(world.Entities, 1, null, NoParty, now: 9);
        lasting[1].Since.ShouldBe(5);
    }

    [Fact]
    public void Collecting_the_lasting_looks_each_frame_allocates_nothing()
    {
        var records = new List<EntityRecord> { E(1, 0, 0, S("status.stun"), S("status.root")) };
        for (var i = 2; i <= 20; i++) records.Add(E(i, i, i % 3, S("status.bubble"), S("status.stun")));
        var world = World(records.ToArray());
        var lasting = new LastingLooks(LookOf);
        Func<long, bool> party = id => id == 4;
        Func<double, double, bool> inView = (x, _) => x < 15;
        lasting.Collect(world.Entities, 1, 3, party, 0, inView);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var frame = 1; frame < 100; frame++) lasting.Collect(world.Entities, 1, 3, party, frame / 60.0, inView);
        (GC.GetAllocatedBytesForCurrentThread() - before).ShouldBe(0);
        lasting.Count.ShouldBe(LastingLooks.MaxShown);
    }

    // ---- the loops ----

    private static FxSprite[] Loop(FxLook look, float seconds, float height = 1.6f)
    {
        var buffer = new FxSprite[FxFamilies.MaxLoopSprites * 2];
        var count = 0;
        FxFamilies.EmitLoop(look, FxPlace.At(2, 0, 3, height), seconds, 7, buffer, ref count);
        count.ShouldBeLessThanOrEqualTo(FxFamilies.MaxLoopSprites);
        return buffer.Take(count).ToArray();
    }

    [Fact]
    public void A_loop_waits_for_the_start_then_fades_in()
    {
        Loop(Stun, 0.1f).ShouldBeEmpty("the status's start plays first");
        var fading = Loop(Stun, (float)(FxFamilies.LoopDelaySeconds + FxFamilies.LoopFadeSeconds / 2));
        var full = Loop(Stun, 3f);
        fading.Length.ShouldBe(3);
        fading.Max(s => s.A).ShouldBeLessThan(full.Max(s => s.A));
    }

    [Theory]
    [InlineData(FxFamily.Control, EffectRecipe.LastingHead)]
    [InlineData(FxFamily.Control, EffectRecipe.LastingGround)]
    [InlineData(FxFamily.Shield, EffectRecipe.LastingBody)]
    [InlineData(FxFamily.Shield, EffectRecipe.LastingHead)]
    [InlineData(FxFamily.Buff, EffectRecipe.LastingHead)]
    public void Every_lasting_look_shows_something_for_as_long_as_it_lasts_within_its_share(FxFamily family, string lasting)
    {
        var look = Look(family, lasting);
        for (var t = 1f; t < 30f; t += 0.37f)
        {
            var sprites = Loop(look, t);
            sprites.ShouldNotBeEmpty($"at {t} s");
            sprites.ShouldAllBe(s => s.A > 0 && s.A <= 1 && s.Size > 0 && s.Cell >= 0 && s.Cell < EffectRecipe.Motifs.Count);
        }
    }

    [Fact]
    public void A_control_circles_over_the_head_slowly_and_a_root_stays_at_the_feet()
    {
        var overHead = Loop(Stun, 2f, height: 1.6f);
        overHead.ShouldAllBe(s => s.Y > 1.6f, "over the head");
        overHead.ShouldAllBe(s => Math.Abs(s.X - 2) < 0.5f && Math.Abs(s.Z - 3) < 0.5f);
        Loop(Root, 2f).ShouldAllBe(s => s.Y < 0.5f, "a root's coil is at the feet");
        // Slower than 3 times a second (D-1091 "Small and short"): a motif turns less than a whole turn in a third of a second.
        FxFamilies.LoopTurnsPerSecond.ShouldBeLessThan(3f);
        var a = Loop(Stun, 2f)[0];
        var b = Loop(Stun, 2f + 1f / 3)[0];
        (Math.Abs(a.X - b.X) + Math.Abs(a.Z - b.Z)).ShouldBeGreaterThan(0.01f, "it moves");
    }

    [Fact]
    public void A_shield_keeps_a_faint_bubble_round_the_body_and_a_cheat_death_ring_over_the_head()
    {
        var bubble = Loop(Bubble, 1.3f, height: 1.6f);
        var body = bubble.OrderByDescending(s => s.Size).First();
        body.Size.ShouldBeGreaterThanOrEqualTo(1.6f, "it encloses the body");
        body.A.ShouldBeLessThan(0.4f, "faint, so the body shows through");
        Loop(Spare, 1.3f).ShouldAllBe(s => s.Y > 1.6f, "over the head");
    }

    [Fact]
    public void Loops_are_drawn_behind_the_one_shots_in_the_one_buffer_and_never_past_it()
    {
        var model = new FxBatchModel(2, loops: 3);
        model.Sprites.Length.ShouldBe(2 * FxFamilies.MaxSprites + 3 * FxFamilies.MaxLoopSprites);
        model.Play(Look(FxFamily.Strike, null), FxPlace.At(0, 0, 0), now: 0);
        var shots = model.Update(0.2);
        shots.ShouldBeGreaterThan(0);
        model.Loop(Stun, FxPlace.At(4, 0, 0), seconds: 3, seed: 1);
        model.SpriteCount.ShouldBe(shots + 3);
        model.Sprites[shots].X.ShouldBeInRange(3.5f, 4.5f);
        for (var i = 0; i < 20; i++) model.Loop(Bubble, FxPlace.At(4, 0, 0), 3, i);
        model.SpriteCount.ShouldBeLessThanOrEqualTo(model.Sprites.Length);
        model.Update(5).ShouldBe(0, "a new frame starts without last frame's loops");
    }

    [Fact]
    public void Drawing_loops_each_frame_allocates_nothing()
    {
        var model = new FxBatchModel(4, loops: LastingLooks.MaxShown);
        var place = FxPlace.At(1, 0, 1);
        model.Update(0);
        model.Loop(Stun, place, 1, 1);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var frame = 0; frame < 60; frame++)
        {
            model.Update(frame / 60.0);
            for (var i = 0; i < LastingLooks.MaxShown; i++) model.Loop(i % 2 == 0 ? Stun : Bubble, place, 1 + frame / 60.0, i);
        }
        (GC.GetAllocatedBytesForCurrentThread() - before).ShouldBe(0);
    }

    // ---- one start per body (a skill's look and the status it gives, T-1092a review #8) ----

    private static readonly FxLook BuffLook = Look(FxFamily.Buff, null, "chevron");

    [Fact]
    public void A_status_starting_on_a_body_a_kind_skill_look_just_played_on_shows_no_second_start()
    {
        var model = new FxBatchModel(10);
        var director = new FxDirector(model, 10);
        var body = FxPlace.At(1, 0, 1);
        director.Use(BuffLook, body, at: 2.0, own: true, body: 5).ShouldBeTrue();
        director.Status(Look(FxFamily.Buff, null), body, at: 2.3, own: true, bearer: 5).ShouldBeFalse("the skill's look said it already");
        director.Merged.ShouldBe(1);
        model.Count.ShouldBe(1);
        director.Status(Look(FxFamily.Buff, null), body, at: 2.3, own: true, bearer: 6).ShouldBeTrue("another body");
        director.Status(Look(FxFamily.Buff, null), body, at: 2.0 + FxDirector.MergeSeconds + 0.1, own: true, bearer: 5).ShouldBeTrue("a later moment");
    }

    [Fact]
    public void A_kind_skill_look_arriving_after_the_status_it_gave_plays_nothing_on_that_body()
    {
        // The usual order on the wire: the status comes with the delta, the skill's use a render delay later and its hit later still.
        var model = new FxBatchModel(10);
        var director = new FxDirector(model, 10);
        var body = FxPlace.At(1, 0, 1);
        director.Status(Stun, body, at: 4.0, own: false, bearer: 9).ShouldBeTrue();
        director.Hit(Look(FxFamily.Control, EffectRecipe.LastingHead), 3, "skill.freeze", body, body, at: 4.5, own: false, body: 9).ShouldBeFalse();
        director.Use(Look(FxFamily.Debuff, null), body, at: 4.2, own: false, body: 9).ShouldBeFalse();
        director.Merged.ShouldBe(2);
        model.Count.ShouldBe(1);
    }

    [Fact]
    public void A_good_look_and_a_bad_start_on_one_body_are_two_things_and_both_play()
    {
        // A foe's poison starts on a party member, and the player's heal lands on it half a second later: both show.
        var model = new FxBatchModel(10);
        var director = new FxDirector(model, 10);
        var body = FxPlace.At(1, 0, 1);
        director.Status(Burn, body, at: 3.0, own: false, bearer: 8).ShouldBeTrue();
        director.Use(Look(FxFamily.Heal, null, "heart"), body, at: 3.5, own: true, body: 8).ShouldBeTrue();
        director.Use(BuffLook, body, at: 3.6, own: true, body: 8).ShouldBeTrue();
        director.Merged.ShouldBe(0);
        director.Status(Look(FxFamily.Buff, null), body, at: 3.8, own: true, bearer: 8).ShouldBeFalse("a buff after the skill's buff look is the same thing");
    }

    [Fact]
    public void A_blow_a_bolt_or_an_area_s_reach_always_plays_beside_the_status_it_gives()
    {
        var model = new FxBatchModel(10);
        var director = new FxDirector(model, 10);
        var body = FxPlace.At(1, 0, 1);
        director.Status(Burn, body, at: 1.0, own: true, bearer: 4).ShouldBeTrue();
        director.Hit(Look(FxFamily.Strike, null), 2, "skill.bash", body, body, at: 1.3, own: true, body: 4).ShouldBeTrue("a blow is not a status's kind");
        director.Use(BuffLook, FxPlace.At(1, 0, 1, radius: 2), at: 1.2, own: true, body: 4).ShouldBeTrue("an area buff's edge shows its reach");
        director.Status(Look(FxFamily.Buff, null), body, at: 1.25, own: true, bearer: 4).ShouldBeTrue("two statuses on one body both start");
        director.Merged.ShouldBe(0);
    }

    [Fact]
    public void Reduced_effects_drop_the_zones_accents_but_never_the_own_hits()
    {
        var model = new FxBatchModel(10);
        var director = new FxDirector(model, 10) { Reduced = true };
        director.Zone(Look(FxFamily.Zone, null, "drop"), FxPlace.At(0, 0, 0, radius: 1), 1).ShouldBeFalse();
        director.Hit(Look(FxFamily.Strike, null), 1, "skill.bash", FxPlace.At(0, 0, 0), FxPlace.At(0, 0, 0), 1, own: true).ShouldBeTrue();
        director.Reduced = false;
        director.Zone(Look(FxFamily.Zone, null, "drop"), FxPlace.At(0, 0, 0, radius: 1), 1).ShouldBeTrue();
    }

    // ---- aura rings with batch c's rules ----

    [Fact]
    public void Reduced_effects_keep_only_the_own_aura_ring_and_a_root_at_the_feet_hides_its_bearer_s_ring()
    {
        var world = World(E(1, 0, 0, S("status.heat_aura")), E(2, 3, 0, S("status.heat_aura")), E(3, 6, 0, S("status.heat_aura"), S("status.root")));
        var rings = new AuraRings(status => status == "status.heat_aura" ? 2 : 0, id => id == 1, holdsFeet: status => status == "status.root");
        rings.Collect(world.Entities, ownId: 1).ShouldBe(2, "the rooted bearer's feet show the root's coil, not its ring");
        rings.Reduced = true;
        rings.Collect(world.Entities, ownId: 1).ShouldBe(1);
        rings[0].Bearer.ShouldBe(1);
    }

    // ---- pips ----

    private static readonly Func<string, bool> IsControl = id => id == "status.stun";

    private static PipKind[] Pips(params ShownStatus[] statuses)
    {
        var into = new PipKind[StatusPips.MaxPips];
        var count = StatusPips.Of(statuses, IsControl, into);
        return into.Take(count).ToArray();
    }

    private static ShownStatus Shown(string id, bool debuff, int stacks = 1) => new(id, stacks, 10, debuff);

    [Fact]
    public void Pips_show_one_per_kind_control_then_debuff_then_buff()
    {
        Pips(Shown("status.swift", false), Shown("status.burn", true), Shown("status.stun", true), Shown("status.guard", false))
            .ShouldBe([PipKind.Control, PipKind.Debuff, PipKind.Buff]);
        Pips(Shown("status.swift", false)).ShouldBe([PipKind.Buff]);
        Pips().ShouldBeEmpty();
    }

    [Fact]
    public void A_stacking_status_shows_a_pip_per_stack_up_to_five_and_every_kind_keeps_one()
    {
        Pips(Shown("status.thermal", true, stacks: 3)).ShouldBe([PipKind.Debuff, PipKind.Debuff, PipKind.Debuff]);
        Pips(Shown("status.thermal", true, stacks: 9)).Length.ShouldBe(StatusPips.MaxStackPips);
        var crowded = Pips(Shown("status.stun", true, 5), Shown("status.thermal", true, 5), Shown("status.ticket", false, 5));
        crowded.Length.ShouldBe(StatusPips.MaxPips);
        crowded.Distinct().ShouldBe([PipKind.Control, PipKind.Debuff, PipKind.Buff], "no kind is dropped");
    }

    [Fact]
    public void Without_a_theme_s_word_no_status_is_a_control()
    {
        var into = new PipKind[StatusPips.MaxPips];
        StatusPips.Of([Shown("status.stun", true)], null, into).ShouldBe(1);
        into[0].ShouldBe(PipKind.Debuff);
    }

    // ---- the preference ----

    [Fact]
    public void Reduced_effects_is_off_by_default_and_kept_on_the_device()
    {
        new UserPreferences().ReducedEffects.ShouldBeFalse();
        UserPreferences.Parse("{}"u8).ReducedEffects.ShouldBeFalse();
        UserPreferences.Parse("{\"reduced_effects\": 1}"u8).ReducedEffects.ShouldBeFalse("a damaged value keeps the default");
        var stored = UserPreferences.Parse(new UserPreferences { ReducedEffects = true, Minimap = false }.ToJson());
        stored.ReducedEffects.ShouldBeTrue();
        stored.Minimap.ShouldBeFalse();
        System.Text.Encoding.UTF8.GetString(new UserPreferences().ToJson()).ShouldNotContain("reduced_effects", Case.Sensitive, "left out while off, so an older file reads the same");
    }
}
