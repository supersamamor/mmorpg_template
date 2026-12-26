using Game.Client.Core;
using Game.Client.Core.Combat;
using Game.Client.Core.Fx;
using Game.Client.Core.Theme;
using Game.Client.Core.World;
using Game.Content.Themes;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Shared.World;

namespace Game.Tests.Client;

/// <summary>
/// T-1092 (D-1091 batch a, ARCHITECTURE §7.6): the recipe effects. The family players, the one batch (caps, no allocation per frame), the director's rules (an effect
/// plays once, a bolt on its swing, an area once per use, others' half), the wire's skill on hits and uses reaching the timeline, and the theme and bundle data.
/// </summary>
public class EffectBatchTests
{
    private static readonly ThemeColor Gold = Color("#f7bb30"), Coral = Color("#ff7f8c"), Violet = Color("#8e6bbf");

    private static ThemeColor Color(string hex)
    {
        ThemeColor.TryParse(hex, out var c).ShouldBeTrue();
        return c;
    }

    private static FxLook Look(FxFamily family, string motif = "star") =>
        new(family, EffectRecipe.Motifs.ToList().IndexOf(motif), Gold, Coral, Violet);

    private static FxSprite[] Frame(FxLook look, in FxPlace place, float t, float impactShare = 0)
    {
        var buffer = new FxSprite[FxFamilies.MaxSprites * 2];
        var count = 0;
        FxFamilies.Emit(look, place, t, impactShare, 3, buffer, ref count);
        count.ShouldBeLessThanOrEqualTo(FxFamilies.MaxSprites);
        return buffer.Take(count).ToArray();
    }

    // ---- the families ----

    [Theory]
    [InlineData(FxFamily.Strike)]
    [InlineData(FxFamily.Bolt)]
    [InlineData(FxFamily.Burst)]
    [InlineData(FxFamily.Heal)]
    [InlineData(FxFamily.Buff)]
    [InlineData(FxFamily.Debuff)]
    [InlineData(FxFamily.Death)]
    [InlineData(FxFamily.Chain)]
    public void Every_family_shows_something_through_its_life_within_its_sprite_share_and_sheet(FxFamily family)
    {
        var look = Look(family);
        var place = new FxPlace(0, 0, 0, 3, 0, 0, radius: 4, friend: false);
        var shown = 0;
        for (var t = 0f; t < 1f; t += 0.05f)
        {
            var sprites = Frame(look, place, t, impactShare: 0.5f);
            shown += sprites.Length;
            sprites.ShouldAllBe(s => s.Cell >= 0 && s.Cell < EffectRecipe.Motifs.Count && s.A > 0 && s.A <= 1 && s.Size > 0);
        }
        shown.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void A_bolt_flies_from_the_caster_and_splashes_on_the_target_when_it_lands()
    {
        var look = Look(FxFamily.Bolt, "flame");
        var place = new FxPlace(0, 0, 0, 6, 0, 0);
        var early = Frame(look, place, 0.05f, impactShare: 0.6f);
        var late = Frame(look, place, 0.55f, impactShare: 0.6f);
        var head = (FxSprite[] s) => s.Single(x => x.Cell == look.Cell);
        head(early).X.ShouldBeLessThan(1.5f, "it sets off at the caster");
        head(late).X.ShouldBeGreaterThan(4.5f, "it is nearly there when the hit lands");
        var splash = Frame(look, place, 0.8f, impactShare: 0.6f);
        splash.ShouldContain(s => s.Cell == FxFamilies.Ring && Math.Abs(s.X - 6) < 0.01f, "the splash ring on the target");
    }

    [Fact]
    public void Good_things_rise_and_bad_things_sink()
    {
        var place = FxPlace.At(0, 0, 0);
        float Top(FxFamily family, float t, int cell) => Frame(Look(family, "chevron"), place, t).Where(s => s.Cell == cell && !s.Flat).Max(s => s.Y);
        var chevron = EffectRecipe.Motifs.ToList().IndexOf("chevron");
        Top(FxFamily.Buff, 0.4f, chevron).ShouldBeGreaterThan(Top(FxFamily.Buff, 0.15f, chevron), "a buff's motifs rise");
        Top(FxFamily.Heal, 0.5f, chevron).ShouldBeGreaterThan(Top(FxFamily.Heal, 0.15f, chevron), "hearts rise");
        float Drip(float t) => Frame(Look(FxFamily.Debuff, "chevron"), place, t).Where(s => s.Cell == FxFamilies.Drop).Min(s => s.Y);
        Drip(0.55f).ShouldBeLessThan(Drip(0.3f), "a debuff's drips fall");
        Frame(Look(FxFamily.Debuff), place, 0.8f).ShouldContain(s => s.Flat && s.Cell == FxFamilies.Ring, "and splat at the feet, never rise");
    }

    [Fact]
    public void An_area_s_edge_is_the_server_s_square_in_the_side_s_colour_and_a_foe_s_is_dashed()
    {
        var look = Look(FxFamily.Burst, "puff");
        var foe = Frame(look, new FxPlace(5, 0, 5, 5, 0, 5, radius: 2, friend: false), 0.5f).Where(s => s.Flat).ToArray();
        var friend = Frame(look, new FxPlace(5, 0, 5, 5, 0, 5, radius: 2, friend: true), 0.5f).Where(s => s.Flat).ToArray();
        foe.Length.ShouldBe(8, "two dashes a side: the pattern says foe without the colour");
        friend.Length.ShouldBe(4, "one plain band a side");
        foe.ShouldAllBe(s => s.R == FxSides.Foe.R && s.G == FxSides.Foe.G && s.B == FxSides.Foe.B);
        friend.ShouldAllBe(s => s.R == FxSides.Friend.R && s.G == FxSides.Friend.G && s.B == FxSides.Friend.B);
        // Full grown, the edge lies on the square of side 2r+1 round the centre (Chebyshev), not a circle.
        friend.Select(s => Math.Max(Math.Abs(s.X - 5), Math.Abs(s.Z - 5))).ShouldAllBe(d => Math.Abs(d - 2.5f) < 0.01f);
        Frame(look, new FxPlace(5, 0, 5, 5, 0, 5, radius: 2, friend: true), 0.1f).Where(s => s.Flat).Max(s => s.Size).ShouldBeLessThan(5f, "it grows out from the centre");
    }

    [Fact]
    public void A_buff_s_ring_shows_its_bearer_s_side_and_an_area_buff_reaches_its_area()
    {
        var look = Look(FxFamily.Buff, "chevron");
        var ring = Frame(look, FxPlace.At(0, 0, 0, friend: true), 0.5f).Single(s => s.Flat);
        (ring.R, ring.G, ring.B).ShouldBe((FxSides.Friend.R, FxSides.Friend.G, FxSides.Friend.B));
        Frame(look, FxPlace.At(0, 0, 0, friend: false), 0.5f).Single(s => s.Flat).R.ShouldBe(FxSides.Foe.R, "a monster's buff is a foe ring to you");
        // An area buff shows its real reach: the edge of the square of side 2r+1, as a burst does.
        Frame(look, FxPlace.At(0, 0, 0, radius: 3), 0.5f).Where(s => s.Flat).Select(s => s.Size).ShouldBe([7f, 7f, 7f, 7f]);
    }

    [Fact]
    public void A_recipe_becomes_a_look_with_its_colours_falling_back_in_order()
    {
        var one = FxLook.From(new EffectRecipe("heal", ["#ff9fb2"], "heart"))!;
        one.Family.ShouldBe(FxFamily.Heal);
        one.Cell.ShouldBe(3);
        one.Edge.ShouldBe(one.Core);
        one.Accent.ShouldBe(one.Core);
        FxLook.From(new EffectRecipe("strike", [], "star"))!.Core.ShouldBe(ThemeColor.White);
        FxLook.From(new EffectRecipe("sparkles", [], "star")).ShouldBeNull("a newer theme's family is skipped, not guessed");
    }

    // ---- the batch ----

    [Fact]
    public void An_effect_plays_once_for_its_family_s_life_and_then_draws_nothing()
    {
        var model = new FxBatchModel(10);
        model.Play(Look(FxFamily.Heal, "heart"), FxPlace.At(1, 0, 1), now: 5);
        model.Update(5.2).ShouldBeGreaterThan(0);
        model.Count.ShouldBe(1);
        model.Update(5 + FxFamilies.SecondsOf(FxFamily.Heal) + 0.01).ShouldBe(0);
        model.Count.ShouldBe(0);
        model.Update(9).ShouldBe(0);
        model.Started.ShouldBe(1);
    }

    [Fact]
    public void At_the_cap_the_oldest_ends_early()
    {
        var model = new FxBatchModel(3);
        for (var i = 0; i < 5; i++) model.Play(Look(FxFamily.Strike), FxPlace.At(i, 0, 0), now: i * 0.01);
        model.Count.ShouldBe(3);
        model.EndedEarly.ShouldBe(2);
        model.PlaceAt(0).ToX.ShouldBe(2f, "the two oldest went");
        model.Update(0.1).ShouldBeLessThanOrEqualTo(3 * FxFamilies.MaxSprites);
    }

    [Fact]
    public void A_bolt_lives_its_flight_and_its_splash()
    {
        var model = new FxBatchModel(4);
        model.Play(Look(FxFamily.Bolt), new FxPlace(0, 0, 0, 5, 0, 0), now: 0, flightSeconds: 0.4);
        model.Update(0.4 + FxFamilies.SplashSeconds - 0.01).ShouldBeGreaterThan(0);
        model.Update(0.4 + FxFamilies.SplashSeconds + 0.01).ShouldBe(0);
    }

    [Fact]
    public void A_frame_with_effects_playing_allocates_nothing()
    {
        var model = new FxBatchModel(10);
        var families = new[] { FxFamily.Strike, FxFamily.Bolt, FxFamily.Burst, FxFamily.Heal, FxFamily.Buff, FxFamily.Debuff, FxFamily.Death };
        var looks = families.Select(f => Look(f)).ToArray();
        var place = new FxPlace(0, 0, 0, 4, 0, 2, radius: 2, friend: false);
        for (var i = 0; i < 10; i++) model.Play(looks[i % looks.Length], place, now: 0, flightSeconds: 0.3);
        model.Update(0.01);   // warm
        var before = GC.GetAllocatedBytesForCurrentThread();
        var drawn = 0;
        for (var frame = 1; frame < 30; frame++) drawn += model.Update(frame / 60.0);
        GC.GetAllocatedBytesForCurrentThread().ShouldBe(before);
        drawn.ShouldBeGreaterThan(0);
        model.Count.ShouldBeGreaterThan(0);
    }

    // ---- the director ----

    [Fact]
    public void An_area_plays_once_per_use_and_a_small_star_on_every_body_it_hit()
    {
        var model = new FxBatchModel(10);
        var director = new FxDirector(model, 10);
        var burst = Look(FxFamily.Burst, "puff");
        var centre = FxPlace.At(0, 0, 0, radius: 2);
        for (var body = 1; body <= 3; body++) director.Hit(burst, attacker: 7, "skill.slam", centre, FxPlace.At(body, 0, 0), at: 4.0, own: true);
        model.Count.ShouldBe(4, "one burst and three body stars");
        Enumerable.Range(0, 4).Count(i => model.LookAt(i).Family == FxFamily.Burst).ShouldBe(1);
        model.LookAt(1).ShouldBeSameAs(burst.BodyStar, "the body star is made once and kept");
        burst.BodyStar.Size.ShouldBeLessThan(burst.Size);

        director.Hit(burst, attacker: 7, "skill.slam", centre, FxPlace.At(1, 0, 0), at: 5.0, own: true);
        Enumerable.Range(0, model.Count).Count(i => model.LookAt(i).Family == FxFamily.Burst).ShouldBe(2, "the next use plays its own");
    }

    [Fact]
    public void Two_areas_landing_together_play_once_each_whatever_order_their_hits_come_in()
    {
        var model = new FxBatchModel(10);
        var director = new FxDirector(model, 10);
        var burst = Look(FxFamily.Burst, "puff");
        var centre = FxPlace.At(0, 0, 0, radius: 1);
        // The timeline may hand one moment's hits over in any order (it swaps pending hits out as they land).
        foreach (var (attacker, skill) in new[] { (8L, "skill.b"), (7L, "skill.a"), (7L, "skill.a"), (8L, "skill.b") })
            director.Hit(burst, attacker, skill, centre, FxPlace.At(1, 0, 0), at: 3.0, own: true);
        Enumerable.Range(0, model.Count).Count(i => model.LookAt(i).Family == FxFamily.Burst).ShouldBe(2);
    }

    [Fact]
    public void A_bolt_sets_off_on_its_swing_and_its_landing_plays_nothing_more()
    {
        var model = new FxBatchModel(10);
        var director = new FxDirector(model, 10);
        var bolt = Look(FxFamily.Bolt, "flame");
        var place = new FxPlace(0, 0, 0, 4, 0, 0);
        director.Swing(bolt, place, at: 1, impactAt: 1.3, own: true).ShouldBeTrue();
        director.Hit(bolt, 7, "skill.ember_bolt", place, place, at: 1.3, own: true).ShouldBeFalse();
        model.Count.ShouldBe(1);
        director.Swing(Look(FxFamily.Strike), place, 1, 1.3, true).ShouldBeFalse("only a bolt flies");
        director.Hit(Look(FxFamily.Strike), 7, "skill.bash", place, place, 1.3, true).ShouldBeTrue();
        model.Count.ShouldBe(2);
    }

    [Fact]
    public void Others_fights_take_only_half_the_pool_counted_with_the_scenes_and_the_own_are_never_dropped()
    {
        var model = new FxBatchModel(10);
        var scenes = 2;
        var director = new FxDirector(model, 10, () => scenes);
        var strike = Look(FxFamily.Strike);
        var place = FxPlace.At(0, 0, 0);
        for (var i = 0; i < 6; i++) director.Status(strike, place, i, own: false);
        model.Count.ShouldBe(3, "5 is half of 10, and 2 scenes play");
        director.Skipped.ShouldBe(3);
        director.Status(strike, place, 9, own: true).ShouldBeTrue();
        director.Use(Look(FxFamily.Heal), place, 9, own: true).ShouldBeTrue();
        model.Count.ShouldBe(5);
        director.Death(Look(FxFamily.Death), place, 9);
        model.Count.ShouldBe(6, "a death always shows");
    }

    // ---- the wire to the timeline ----

    private static WorldView World(out List<HitImpact> impacts, out List<SkillSwing> swings, out List<SkillUseShown> uses)
    {
        var world = new WorldView(new ClientConfig());
        world.ApplyWelcome(new WelcomeMessage(1, 1, "map.a", 10));   // render delay: 2 ticks of 100 ms
        world.ApplySnapshot(new SnapshotMessage(0, "map.a", 1, [
            new EntityRecord(1, EntityKinds.Player, null, new GridCell(1, 1), Directions.N, null, 0, 1),
            new EntityRecord(2, EntityKinds.Monster, "monster.a", new GridCell(4, 1), Directions.N, null, 0, 1),
        ]), 0);
        var hit = new List<HitImpact>();
        var swing = new List<SkillSwing>();
        var used = new List<SkillUseShown>();
        world.Combat.Impact += (in HitImpact i) => hit.Add(i);
        world.Combat.Swing += (in SkillSwing s) => swing.Add(s);
        world.Combat.Used += (in SkillUseShown u) => used.Add(u);
        (impacts, swings, uses) = (hit, swing, used);
        return world;
    }

    [Fact]
    public void A_skill_hit_swings_with_its_skill_and_lands_with_it_and_an_auto_attack_has_none()
    {
        var world = World(out var impacts, out var swings, out _);
        world.ApplyHits([new HitRecord(1, 2, 9, HitResults.Hit, "skill.ember_bolt"), new HitRecord(2, 1, 3, HitResults.Hit)], now: 10, tick: 5);
        world.Advance(10.21);
        var swing = swings.ShouldHaveSingleItem();
        (swing.Attacker, swing.Target, swing.Skill, swing.Side).ShouldBe((1L, 2L, "skill.ember_bolt", HitSide.Dealt));
        swing.ImpactAt.ShouldBeGreaterThan(swing.At);
        (swing.FromX, swing.ToX).ShouldBe((1.5, 4.5));
        world.Advance(10.45);
        impacts.Single(i => i.Attacker == 1).Skill.ShouldBe("skill.ember_bolt");
        impacts.Single(i => i.Attacker == 2).Skill.ShouldBeNull();
        swings.Count.ShouldBe(1, "a swing is told once");
    }

    [Fact]
    public void A_use_shows_once_at_render_time_on_its_target_or_its_cell_and_a_repeated_tick_shows_nothing()
    {
        var world = World(out _, out _, out var uses);
        world.ApplyUses([new UseRecord(1, "skill.heal", 1, new GridCell(1, 1)), new UseRecord(2, "skill.firewall", null, new GridCell(7, 3))], now: 10, tick: 5);
        world.ApplyUses([new UseRecord(1, "skill.heal", 1, new GridCell(1, 1))], now: 10, tick: 5);
        world.Advance(10.19);
        uses.ShouldBeEmpty("never before render time");
        world.Advance(10.21);
        uses.Count.ShouldBe(2);
        (uses[0].Skill, uses[0].Target, uses[0].Side, uses[0].X).ShouldBe(("skill.heal", (long?)1, HitSide.Dealt, 1.5));
        (uses[1].Target, uses[1].X, uses[1].Z, uses[1].FromX, uses[1].Side).ShouldBe(((long?)null, 7.5, 3.5, 4.5, HitSide.Other));
        world.Advance(12);
        uses.Count.ShouldBe(2, "a use shows once");
        world.Combat.PendingUses.ShouldBe(0);
    }

    [Fact]
    public void A_use_whose_moment_is_long_past_is_dropped_not_replayed()
    {
        var world = World(out _, out _, out var uses);
        world.ApplyUses([new UseRecord(1, "skill.heal", 1, new GridCell(1, 1))], now: 10, tick: 5);
        world.Advance(10 + 0.2 + new ClientConfig().StaleHitSeconds + 0.5);   // a stall: render time jumps far past it
        uses.ShouldBeEmpty();
        world.Combat.PendingUses.ShouldBe(0);
        world.Combat.Dropped.ShouldBe(1);
    }

    [Fact]
    public void A_snapshot_forgets_uses_not_yet_shown()
    {
        var world = World(out _, out _, out var uses);
        world.ApplyUses([new UseRecord(1, "skill.heal", 1, new GridCell(1, 1))], now: 10, tick: 5);
        world.ApplySnapshot(new SnapshotMessage(6, "map.a", 1, [new EntityRecord(1, EntityKinds.Player, null, new GridCell(1, 1), Directions.N, null, 0, 1)]), 10.05);
        world.Advance(11);
        uses.ShouldBeEmpty();
    }

    // ---- theme and bundle data ----

    [Fact]
    public void The_first_theme_layer_that_lists_a_key_decides_recipe_or_scene()
    {
        const string office =
            """{ "vfx.a": { "fx": { "family": "bolt", "colors": ["#f7bb30"], "motif": "flame" } }, "vfx.b": { "file": "vfx/b.tscn" }, "vfx.bad": { "fx": { "family": "bolt", "motif": "skull" } }, "vfx.death.generic": { "effect": "effect.death", "fx": { "family": "death" } } }""";
        const string fallback =
            """{ "vfx.a": { "file": "vfx/a.tscn" }, "vfx.b": { "fx": { "family": "burst" } }, "vfx.c": { "fx": { "family": "heal" } }, "vfx.death.scene": { "file": "vfx/death.tscn", "effect": "effect.death" } }""";
        ThemeManifest.TryParse("office", office, out var top, out _).ShouldBeTrue();
        ThemeManifest.TryParse("default", fallback, out var under, out _).ShouldBeTrue();
        var warnings = new List<string>();
        var catalog = new ThemeCatalog([top!, under!], _ => true, warnings.Add);
        catalog.TryFindRecipe("vfx.a", out var a).ShouldBeTrue();
        a.Family.ShouldBe("bolt");
        catalog.TryFindRecipe("vfx.b", out _).ShouldBeFalse("the game's theme draws it with a scene");
        catalog.TryFindRecipe("vfx.c", out var c).ShouldBeTrue("a key only default lists comes from default");
        c.Motif.ShouldBe("heart");
        catalog.TryFindRecipe("vfx.bad", out _).ShouldBeFalse();
        catalog.TryFindRecipe("vfx.none", out _).ShouldBeFalse();
        warnings.ShouldHaveSingleItem().ShouldContain("vfx.bad");
        catalog.ResolveEffectRecipe(EffectNames.Death, out var death).ShouldBeTrue("the game's theme restyles the death with a recipe");
        death.Family.ShouldBe("death");
    }

    [Fact]
    public void The_bundle_gives_a_skill_s_vfx_key_and_its_area_s_radius()
    {
        var bundle = ClientBundleFixture.Bundle();
        bundle.Skill("skill.ember_bolt")!.Vfx.ShouldBe("vfx.skill.bolt.fire");
        bundle.Skill("skill.ember_bolt")!.AreaRadius.ShouldBe(0);
        var area = bundle.SkillIds.Select(bundle.Skill).First(s => s!.Vfx == "vfx.skill.burst.earth")!;
        area.AreaRadius.ShouldBeGreaterThan(0);
    }
}
