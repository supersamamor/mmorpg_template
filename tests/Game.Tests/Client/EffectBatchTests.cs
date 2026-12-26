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
/// T-1092 (D-1091 batches a and b, ARCHITECTURE §7.6): the recipe effects. The family players, the one batch (caps, no allocation per frame), the director's rules (an effect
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
    [InlineData(FxFamily.Displace)]
    [InlineData(FxFamily.Warp)]
    [InlineData(FxFamily.Summon)]
    [InlineData(FxFamily.Zone)]
    [InlineData(FxFamily.Aura)]
    [InlineData(FxFamily.Control)]
    [InlineData(FxFamily.Shield)]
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


    // ---- batch b: movement and the ground ----

    private static FxLook Look(FxFamily family, string motif, string? lasting) =>
        new(family, EffectRecipe.Motifs.ToList().IndexOf(motif), Gold, Coral, Violet, 1, lasting);

    [Fact]
    public void A_chain_s_line_runs_from_where_it_came_from_to_its_target_and_a_later_hop_is_thinner()
    {
        var look = Look(FxFamily.Chain, "ring");
        var first = Frame(look, new FxPlace(0, 0, 0, 4, 0, 0), 0.2f).Where(s => s.Beam).ToArray();
        first.Length.ShouldBe(FxFamilies.ChainSegments, "a zig-zag of straight beams: no second draw call for lines");
        first.Min(s => Ends(s).Min).ShouldBe(0, 0.01f, "the line starts at the caster");
        first.Max(s => Ends(s).Max).ShouldBe(4, 0.01f, "and reaches the target at once");
        first.Select(s => s.Z).Distinct().Count().ShouldBeGreaterThan(1, "it zig-zags");
        var third = Frame(look, new FxPlace(4, 0, 0, 6, 0, 0, hop: 2), 0.2f).Where(s => s.Beam).ToArray();
        third.Min(s => Ends(s).Min).ShouldBe(4, 0.01f, "a later hop starts where the hop before landed");
        third.Max(s => s.Width).ShouldBe(first.Max(s => s.Width) * 0.64f, 0.001f, "each hop is thinner (80% of the one before, twice)");
        Frame(look, new FxPlace(0, 0, 0, 4, 0, 0), 0.5f).ShouldContain(s => s.Cell == look.Cell && Math.Abs(s.X - 4) < 0.01f, "an arc of the motif where it lands");
    }

    [Fact]
    public void A_chain_plays_one_hop_per_hit_in_the_order_they_came_each_from_the_target_before_and_later()
    {
        var model = new FxBatchModel(10);
        var director = new FxDirector(model, 10);
        var chain = Look(FxFamily.Chain, "ring");
        for (var target = 1; target <= 3; target++)
            director.Hit(chain, attacker: 7, "skill.beam", default, new FxPlace(0, 0, 0, target * 2, 0, 0), at: 4.0, own: true).ShouldBeTrue();
        model.Count.ShouldBe(3);
        (model.PlaceAt(0).FromX, model.PlaceAt(0).Hop).ShouldBe((0f, 0), "the first hop from the caster");
        (model.PlaceAt(1).FromX, model.PlaceAt(1).Hop).ShouldBe((2f, 1), "the next from the first target");
        (model.PlaceAt(2).FromX, model.PlaceAt(2).ToX, model.PlaceAt(2).Hop).ShouldBe((4f, 6f, 2));
        model.Update(4.05);
        model.Sprites.Take(model.SpriteCount).ShouldAllBe(s => Ends(s).Max <= 2.01f, "a later hop waits its turn (0.12 s a hop)");
        model.Update(4.0 + 2 * FxFamilies.HopSeconds + 0.05);
        model.Sprites.Take(model.SpriteCount).ShouldContain(s => Ends(s).Max > 5f);
        // The next use of the same chain starts from its caster again.
        director.Hit(chain, attacker: 7, "skill.beam", default, new FxPlace(0, 0, 0, 2, 0, 0), at: 6.0, own: true);
        model.PlaceAt(model.Count - 1).Hop.ShouldBe(0);
    }

    [Fact]
    public void A_chain_s_next_hop_leaves_from_the_chest_of_the_body_it_hit_before_however_tall()
    {
        var model = new FxBatchModel(10);
        var director = new FxDirector(model, 10);
        var chain = Look(FxFamily.Chain, "ring");
        director.Hit(chain, attacker: 7, "skill.beam", default, new FxPlace(0, 0, 0, 2, 0, 0, height: 3), at: 4.0, own: true);
        director.Hit(chain, attacker: 7, "skill.beam", default, new FxPlace(0, 0, 0, 4, 0, 0, height: 1), at: 4.0, own: true);
        model.PlaceAt(1).FromY.ShouldBe(3 * FxFamilies.ChainHeight, 0.001f, "from the tall body's chest, not the short next one's");
        var line = Frame(chain, model.PlaceAt(1), 0.2f).Where(s => s.Beam).OrderBy(s => s.X).First();
        (line.Y - line.DirY * line.Size / 2).ShouldBe(3 * FxFamilies.ChainHeight, 0.01f);
    }

    [Fact]
    public void A_zone_s_accent_plays_on_its_decal_once_and_never_on_the_skill_s_hit_or_use()
    {
        var model = new FxBatchModel(10);
        var director = new FxDirector(model, 10);
        var zone = Look(FxFamily.Zone, "drop");
        var place = FxPlace.At(5, 0, 5, radius: 1, friend: false);
        director.Hit(zone, 7, "skill.drip", place, place, 1, own: true).ShouldBeFalse("the decal shows it");
        director.Use(zone, place, 1, own: true).ShouldBeFalse();
        director.Zone(zone, place, 1).ShouldBeTrue();
        model.Count.ShouldBe(1);
        // Its motifs drop onto the zone's cells, inside its square.
        var sprites = Frame(zone, place, 0.5f);
        sprites.ShouldNotBeEmpty();
        sprites.ShouldAllBe(s => Math.Max(Math.Abs(s.X - 5), Math.Abs(s.Z - 5)) <= 1.5f && s.Cell == zone.Cell);
        // A zone takes only half the pool, as others' fights do.
        for (var i = 0; i < 8; i++) director.Zone(zone, place, 2);
        model.Count.ShouldBe(5);
    }

    [Fact]
    public void A_warp_sets_off_on_the_swing_at_both_ends_with_a_streak_only_when_they_are_near()
    {
        var model = new FxBatchModel(10);
        var director = new FxDirector(model, 10);
        var warp = Look(FxFamily.Warp, "feather");
        var place = new FxPlace(0, 0, 0, 3, 0, 0);
        director.Swing(warp, place, at: 1, impactAt: 1.3, own: true).ShouldBeTrue("a dash leaves from where its caster stood when it swung");
        director.Hit(warp, 7, "skill.swoop", place, place, 1.3, own: true).ShouldBeFalse("its landing plays nothing more");
        model.Count.ShouldBe(1);
        Frame(warp, place, 0.1f).Single(s => s.Cell == warp.Cell).X.ShouldBe(0, "it opens where it leaves");
        Frame(warp, place, 0.8f).Single(s => s.Cell == warp.Cell).X.ShouldBe(3, "and closes where it lands");
        Frame(warp, place, 0.4f).ShouldContain(s => s.Beam && Ends(s).Min >= 0 && Ends(s).Max <= 3.01f, "a streak between the two near ends");
        var far = new FxPlace(0, 0, 0, FxFamilies.MaxStreakCells + 5, 0, 0);
        Frame(warp, far, 0.4f).ShouldNotContain(s => s.Beam, "a warp home shows only its two swirls");
    }

    [Fact]
    public void A_pull_s_line_reaches_its_target_a_loop_closes_round_it_and_dust_lies_by_it()
    {
        var look = Look(FxFamily.Displace, "coil");
        var place = new FxPlace(0, 0, 0, 4, 0, 0);
        var shooting = Frame(look, place, 0.05f).Single(s => s.Beam);
        Ends(shooting).Min.ShouldBe(0, 0.01f, "the line shoots out from the one who pulls");
        Ends(shooting).Max.ShouldBe(0.8f, 0.01f, "a fifth of the way at a twelfth of its life");
        Ends(Frame(look, place, 0.3f).Single(s => s.Beam)).Max.ShouldBe(4, 0.01f, "and reaches the target");
        Frame(look, place, 0.4f).ShouldContain(s => s.Cell == look.Cell && Math.Abs(s.X - 4) < 0.01f, "the loop round the target");
        var dust = Frame(look, place, 0.7f).Where(s => s.Cell == FxFamilies.Puff).ToArray();
        dust.Length.ShouldBe(4);
        dust.ShouldAllBe(s => Math.Abs(s.X - 4) < 1f && s.Y < 0.5f, "on the ground, by the target");
    }

    [Fact]
    public void A_summon_s_circle_is_in_the_summoner_s_side_and_a_column_rises_from_it()
    {
        var look = Look(FxFamily.Summon, "star");
        Frame(look, FxPlace.At(0, 0, 0, friend: false), 0.4f).Single(s => s.Flat).R.ShouldBe(FxSides.Foe.R, "a monster's helpers come out of a foe's circle");
        Frame(look, FxPlace.At(0, 0, 0, friend: true), 0.4f).Single(s => s.Flat).R.ShouldBe(FxSides.Friend.R);
        float Top(float t) => Frame(look, FxPlace.At(0, 0, 0), t).Where(s => s.Cell == look.Cell).Max(s => s.Y);
        Top(0.6f).ShouldBeGreaterThan(Top(0.35f));
    }

    [Fact]
    public void An_aura_s_start_grows_to_the_server_s_square_in_the_bearer_s_side_and_its_motifs_rise()
    {
        var look = Look(FxFamily.Aura, "drop", EffectRecipe.LastingGround);
        var edge = Frame(look, FxPlace.At(5, 0, 5, radius: 2, friend: false), 0.5f).Where(s => s.Flat).ToArray();
        edge.Length.ShouldBe(8, "a foe's edge is dashed");
        edge.ShouldAllBe(s => s.R == FxSides.Foe.R);
        edge.Select(s => Math.Max(Math.Abs(s.X - 5), Math.Abs(s.Z - 5))).ShouldAllBe(d => Math.Abs(d - 2.5f) < 0.01f);
        float Top(float t) => Frame(look, FxPlace.At(5, 0, 5, radius: 2), t).Where(s => s.Cell == look.Cell).Max(s => s.Y);
        Top(0.6f).ShouldBeGreaterThan(Top(0.3f));
    }

    [Fact]
    public void A_control_circles_over_the_head_and_a_root_at_the_feet()
    {
        var place = FxPlace.At(0, 0, 0, height: 1.6f);
        var stun = Frame(Look(FxFamily.Control, "star", EffectRecipe.LastingHead), place, 0.6f).Where(s => s.Cell == Star).ToArray();
        stun.Length.ShouldBe(3);
        stun.ShouldAllBe(s => s.Y > 1.6f);
        var coil = EffectRecipe.Motifs.ToList().IndexOf("coil");
        Frame(Look(FxFamily.Control, "coil", EffectRecipe.LastingGround), place, 0.6f).Where(s => s.Cell == coil).ShouldAllBe(s => s.Y < 0.5f);
    }

    [Fact]
    public void A_shield_grows_round_the_body_and_a_cheat_death_ring_sits_over_the_head()
    {
        var place = FxPlace.At(0, 0, 0, height: 1.6f);
        var bubble = EffectRecipe.Motifs.ToList().IndexOf("bubble");
        float Side(float t) => Frame(Look(FxFamily.Shield, "bubble", "body"), place, t).Single(s => s.Cell == bubble).Size;
        Side(0.4f).ShouldBeGreaterThan(Side(0.05f), "it grows from the feet");
        Side(0.4f).ShouldBeGreaterThanOrEqualTo(1.6f, "round the whole body");
        Frame(Look(FxFamily.Shield, "ring", EffectRecipe.LastingHead), place, 0.4f).Single(s => s.Cell == FxFamilies.Ring).Y.ShouldBeGreaterThan(1.6f);
    }

    private static readonly int Star = EffectRecipe.Motifs.ToList().IndexOf("star");

    /// <summary>A sprite's extent along X: a beam's two ends, else its centre.</summary>
    private static (float Min, float Max) Ends(FxSprite s) =>
        s.Beam ? (Math.Min(s.X - s.DirX * s.Size / 2, s.X + s.DirX * s.Size / 2), Math.Max(s.X - s.DirX * s.Size / 2, s.X + s.DirX * s.Size / 2)) : (s.X, s.X);

    // ---- batch b: aura rings ----

    private static WorldView Bearers()
    {
        var world = new WorldView(new ClientConfig());
        world.ApplyWelcome(new WelcomeMessage(1, 1, "map.a", 10));
        world.ApplySnapshot(new SnapshotMessage(0, "map.a", 1, [
            new EntityRecord(1, EntityKinds.Player, null, new GridCell(1, 1), Directions.N, null, 0, 1, Statuses: [new StatusRecord("status.calm", 1, 5000, false)]),
            new EntityRecord(2, EntityKinds.Monster, "monster.tank", new GridCell(4, 1), Directions.N, null, 0, 1,
                Statuses: [new StatusRecord("status.soak_aura", 1, 0, false), new StatusRecord("status.heat_aura", 1, 0, false)]),
            new EntityRecord(3, EntityKinds.Monster, "monster.rack", new GridCell(8, 1), Directions.N, null, 0, 1, Dead: true,
                Statuses: [new StatusRecord("status.heat_aura", 1, 0, false)]),
            new EntityRecord(4, EntityKinds.Monster, "monster.slime", new GridCell(9, 9), Directions.N, null, 0, 1),
        ]), 0);
        return world;
    }

    [Fact]
    public void An_aura_bearer_shows_one_ring_the_widest_in_its_side_and_the_dead_and_the_rest_show_none()
    {
        var world = Bearers();
        var asked = new List<string>();
        var rings = new AuraRings(status => { asked.Add(status); return status switch { "status.soak_aura" => 2, "status.heat_aura" => 3, _ => 0 }; }, id => id == 1);
        rings.Collect(world.Entities).ShouldBe(1);
        var ring = rings[0];
        (ring.Bearer, ring.Radius, ring.Friend, ring.X, ring.Z).ShouldBe((2L, 3, false, 4.5f, 1.5f), "one ring per character, the widest; a monster's is a foe's");
        rings.Collect(world.Entities).ShouldBe(1);
        asked.Count.ShouldBe(asked.Distinct().Count(), "each status is asked about once, then cached");
    }

    [Fact]
    public void An_aura_ring_preview_shows_on_its_bearer_until_it_ends()
    {
        var world = Bearers();
        var rings = new AuraRings(_ => 0, _ => true);
        rings.Collect(world.Entities).ShouldBe(0);
        rings.Preview(4, 2);
        rings.Collect(world.Entities).ShouldBe(1);
        (rings[0].Bearer, rings[0].Radius, rings[0].Friend).ShouldBe((4L, 2, true));
        rings.EndPreview();
        rings.Collect(world.Entities).ShouldBe(0);
    }

    [Fact]
    public void Collecting_aura_rings_each_frame_allocates_nothing()
    {
        var world = Bearers();
        var rings = new AuraRings(status => status == "status.heat_aura" ? 2 : 0, _ => false);
        rings.Collect(world.Entities);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++) rings.Collect(world.Entities);
        (GC.GetAllocatedBytesForCurrentThread() - before).ShouldBe(0);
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
    public void One_moment_s_hits_land_in_the_order_they_came()
    {
        var world = World(out var impacts, out _, out _);
        world.ApplyHits([new HitRecord(1, 2, 9, HitResults.Hit, "skill.beam"), new HitRecord(2, 1, 3, HitResults.Hit), new HitRecord(1, 2, 7, HitResults.Hit, "skill.beam")],
            now: 10, tick: 5);
        world.Advance(10.6);
        impacts.Select(i => i.Amount).ShouldBe([9, 3, 7], "a chain's hops are told in the server's order (T-1092 batch b)");
        world.Combat.PendingCount.ShouldBe(0);
    }

    [Fact]
    public void A_use_tells_the_cell_the_server_named_as_well_as_where_its_target_is_drawn()
    {
        var world = World(out _, out _, out var uses);
        world.ApplyUses([new UseRecord(1, "skill.return", 1, new GridCell(9, 6))], now: 10, tick: 5);   // a warp of oneself: the cell is where it went
        world.Advance(10.21);
        var use = uses.ShouldHaveSingleItem();
        (use.X, use.Z).ShouldBe((1.5, 1.5), "the caster is still drawn where it was");
        (use.CellX, use.CellZ).ShouldBe((9.5, 6.5));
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

    [Fact]
    public void The_bundle_gives_an_aura_status_s_reach_and_none_for_a_status_without_an_aura()
    {
        var content = Game.Tests.World.TestGrids.SampleContent;
        var aura = content.Statuses.All.First(st => st.Auras.Count > 0);
        var plain = content.Statuses.All.First(st => st.Auras.Count == 0);
        var bundle = ClientBundleFixture.Bundle();
        bundle.Status(aura.Id)!.AuraRadius.ShouldBe(aura.Auras.Max(a => a.Radius));
        bundle.Status(plain.Id)!.AuraRadius.ShouldBe(0);
    }
}
