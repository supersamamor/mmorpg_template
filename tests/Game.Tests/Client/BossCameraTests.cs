using Game.Client.Core;
using Game.Client.Core.Bundle;
using Game.Client.Core.World;
using Game.Content.Validation;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.Guards;

namespace Game.Tests.Client;

/// <summary>
/// T-1043: the client's side of big bosses, as rules that need no engine. The camera zone (ARCHITECTURE §7.2 "Camera zones"): the scale comes from the map's
/// content, the client eases to it, and a bad value never loads. What follows a model's size (<see cref="EntitySizing"/>): the bars, the numbers, the target ring,
/// the tap area. And when a tall model is drawn see-through (<see cref="CameraMath.Hides"/>).
/// </summary>
public sealed class BossCameraTests
{
    // ---- the camera rule ----

    [Theory]
    [InlineData(15.0, 0, 4.74)]     // at the player's own feet
    [InlineData(15.0, 3, 2.64)]     // the design's measurement: "nothing taller than about 2.5 units fits three cells away"
    [InlineData(15.0, 2, 3.34)]     // "and two cells north above about 3.4"
    [InlineData(27.0, 3, 6.43)]     // 1.8 times as far
    [InlineData(27.0, 5, 5.03)]
    [InlineData(30.0, 5, 5.98)]     // 2.0 times
    [InlineData(15.0, -4, 7.54)]    // nearer the camera than the player: more headroom
    public void The_height_that_fits_under_the_top_of_the_screen_grows_with_the_distance_and_falls_with_every_cell_north(double distance, double north, double expected) =>
        CameraMath.VisibleHeight(50, 30, distance, north).ShouldBe(expected, 0.01);

    [Fact]
    public void The_visible_height_agrees_with_the_visible_ground()
    {
        // Where the height that fits is 0, the ground itself leaves the screen: the same edge CameraMath.Visible calls Far.
        foreach (var distance in new[] { 8.0, 15.0, 15.5, 27.0, 30.0 })
        {
            var far = CameraMath.Visible(50, 30, distance, 16.0 / 9).Far;
            CameraMath.VisibleHeight(50, 30, distance, far).ShouldBe(0, 1e-9);
            CameraMath.VisibleHeight(50, 30, distance, far + 1).ShouldBeLessThan(0);
        }
    }

    [Fact]
    public void The_camera_eases_to_a_zones_scale_and_back_and_lands_on_it()
    {
        // About 95% of the way in the configured time, frame by frame at 30 fps; never past the target; exactly on it in the end.
        var scale = 1.0;
        for (var frame = 0; frame < 18; frame++)
        {
            var next = CameraMath.Ease(scale, 1.8, 1.0 / 30, 0.6);
            next.ShouldBeGreaterThan(scale);
            next.ShouldBeLessThanOrEqualTo(1.8);
            scale = next;
        }
        scale.ShouldBe(1.76, 0.01, "0.6 s: 95% of the 0.8 between 1 and 1.8");
        for (var frame = 0; frame < 60; frame++) scale = CameraMath.Ease(scale, 1.8, 1.0 / 30, 0.6);
        scale.ShouldBe(1.8, "it lands, so the camera stops being moved");
        for (var frame = 0; frame < 90; frame++) scale = CameraMath.Ease(scale, 1, 1.0 / 30, 0.6);
        scale.ShouldBe(1.0, "and back on leaving the room");

        CameraMath.Ease(1, 1.8, 1.0 / 30, 0).ShouldBe(1.8, "no time: it jumps");
        CameraMath.Ease(1, 1.8, 0, 0.6).ShouldBe(1, "no frame time: it stays");
        CameraMath.Ease(1.8, 1.8, 1.0 / 30, 0.6).ShouldBe(1.8);
        // One long frame (a hitch) does not overshoot.
        CameraMath.Ease(1, 2, 5, 0.6).ShouldBeInRange(1.99, 2.0);
    }

    [Fact]
    public void The_shipped_settings_carry_the_zone_time_and_the_fade_and_both_can_be_set()
    {
        var config = new ClientConfig();
        config.ApplyJson(File.ReadAllBytes(Path.Combine(World.TestGrids.RepoRoot(), "client", "client_settings.json")));
        config.CameraZoneSeconds.ShouldBe(0.6);
        config.OccluderFade.ShouldBe(0.65);
        config.CameraDistanceMax.ShouldBe(15.5, "the player's own zoom keeps its clamp: a camera zone multiplies on top of it");
        config.ApplyJson("""{"camera_zone_seconds":0,"occluder_fade":0.4}"""u8);
        (config.CameraZoneSeconds, config.OccluderFade).ShouldBe((0, 0.4));
    }

    [Fact]
    public void The_scale_at_a_cell_is_its_camera_zones_or_one()
    {
        GridZone[] zones =
        [
            new() { Kind = ZoneKinds.Safe, Area = new GridRect(0, 0, 5, 5) },
            new() { Kind = ZoneKinds.Camera, Area = new GridRect(7, 1, 11, 9), CameraDistanceScale = 1.8 },
            new() { Kind = ZoneKinds.Camera, Area = new GridRect(18, 21, 13, 9), CameraDistanceScale = 2.0 },
        ];
        CameraZoneRules.ScaleAt(zones, 2, 2).ShouldBe(1);
        CameraZoneRules.ScaleAt(zones, 7, 1).ShouldBe(1.8, "the corner cell is inside");
        CameraZoneRules.ScaleAt(zones, 17, 9).ShouldBe(1.8);
        CameraZoneRules.ScaleAt(zones, 18, 9).ShouldBe(1, "one past the east edge");
        CameraZoneRules.ScaleAt(zones, 17, 10).ShouldBe(1, "one past the south edge");
        CameraZoneRules.ScaleAt(zones, 30, 29).ShouldBe(2.0);
        CameraZoneRules.ScaleAt([], 3, 3).ShouldBe(1);
        (CameraZoneRules.IsValidScale(1), CameraZoneRules.IsValidScale(2.5), CameraZoneRules.IsValidScale(0.99), CameraZoneRules.IsValidScale(2.51), CameraZoneRules.IsValidScale(double.NaN))
            .ShouldBe((true, true, false, false, false));
        CameraZoneRules.MaxSide(12).ShouldBe(13);
    }

    // ---- bad values never load ----

    public static TheoryData<string, string, string> BadZones => new()
    {
        { "no scale", ValidationCodes.GridZoneInvalid, "zones[0].camera_distance_scale" },
        { "closer than usual", ValidationCodes.GridZoneInvalid, "zones[0].camera_distance_scale" },
        { "too far", ValidationCodes.GridZoneInvalid, "zones[0].camera_distance_scale" },
        { "a safe zone with a scale", ValidationCodes.GridZoneInvalid, "zones[5].camera_distance_scale" },
        { "larger than the aoi covers", ValidationCodes.GridZoneInvalid, "zones[0].area" },
        { "two that overlap", ValidationCodes.GridZoneInvalid, "zones[1].area" },
        { "off the map", ValidationCodes.GridRect, "zones[0].area" },
    };

    [Theory]
    [MemberData(nameof(BadZones))]
    public void A_camera_zone_that_cannot_work_is_an_error_at_load(string what, string code, string path)
    {
        using var temp = new GuardTempContent();
        temp.EditGrid("after_hours_floor.grid.json", grid =>
        {
            grid.Zones.Take(5).ShouldAllBe(z => z.Kind == ZoneKinds.Camera);
            grid.Zones[5].Kind.ShouldBe(ZoneKinds.Safe);
            GridZone[] With(int index, Func<GridZone, GridZone> change) => grid.Zones.Select((z, i) => i == index ? change(z) : z).ToArray();
            return what switch
            {
                "no scale" => grid with { Zones = With(0, z => z with { CameraDistanceScale = null }) },
                "closer than usual" => grid with { Zones = With(0, z => z with { CameraDistanceScale = 0.9 }) },
                "too far" => grid with { Zones = With(0, z => z with { CameraDistanceScale = 2.6 }) },
                "a safe zone with a scale" => grid with { Zones = With(5, z => z with { CameraDistanceScale = 1.5 }) },
                "larger than the aoi covers" => grid with { Zones = With(0, z => z with { Area = new GridRect(z.Area.X - 3, z.Area.Y, 14, z.Area.H) }) },
                "two that overlap" => grid with { Zones = With(1, z => z with { Area = new GridRect(z.Area.X - 2, z.Area.Y, z.Area.W, z.Area.H) }) },
                "off the map" => grid with { Zones = With(0, z => z with { Area = new GridRect(z.Area.X, z.Area.Y, z.Area.W, 40) }) },
                _ => throw new ArgumentOutOfRangeException(nameof(what)),
            };
        });
        var hits = temp.Validate().Issues.Where(i => i.Severity == ValidationSeverity.Error && i.Code == code && i.Path == path).ToList();
        hits.Count.ShouldBe(1, what);
    }

    [Theory]
    [InlineData("hit_radius: 2", "hit_radius: -1")]
    [InlineData("hit_radius: 2", "hit_radius: 5")]
    public void A_hit_radius_outside_0_to_4_is_an_error_at_load(string from, string to)
    {
        using var temp = new GuardTempContent();
        temp.Edit("monsters/tax_season_dragon.yaml", from, to);
        var hits = temp.Validate().Issues.Where(i => i.Severity == ValidationSeverity.Error && i.Code == ValidationCodes.MonsterHitRadius).ToList();
        hits.Count.ShouldBe(1);
        (hits[0].File, hits[0].Path).ShouldBe(("monsters/tax_season_dragon.yaml", "hit_radius"));
    }

    [Fact]
    public void The_largest_hit_radius_loads()
    {
        using var temp = new GuardTempContent();
        temp.Edit("monsters/tax_season_dragon.yaml", "hit_radius: 2", "hit_radius: 4");
        temp.Validate().Issues.ShouldNotContain(i => i.Code == ValidationCodes.MonsterHitRadius);
    }

    [Fact]
    public void A_misspelt_hit_radius_does_not_load()
    {
        using var temp = new GuardTempContent();
        temp.Edit("monsters/tax_season_dragon.yaml", "hit_radius: 2", "hit_radius_cells: 2");
        var load = Game.Content.Loading.ContentLoader.Load(temp.Root);
        load.Database.ShouldBeNull();
        load.Errors.ShouldContain(e => e.File == "monsters/tax_season_dragon.yaml");
    }

    // ---- what follows the model's size ----

    [Fact]
    public void Nothing_moves_for_a_model_up_to_a_characters_size()
    {
        // 0 is "the model is still loading"; 2.1 is the tallest placeholder character; 0.78 a slime.
        foreach (var height in new[] { 0, 0.78, 1.75, 2.16, EntitySizing.TallHeight })
        {
            EntitySizing.BarHeight(height).ShouldBe(2.05, $"height {height}");
            EntitySizing.NumberHeight(height).ShouldBe(1.7);
            EntitySizing.PickLift(0.45, height).ShouldBe(0.45);
            EntitySizing.PickReach(0.6, height).ShouldBe(0.6);
        }
        EntitySizing.PickLift(0.8, 2.16).ShouldBe(0.8, "an NPC");
        EntitySizing.PickLift(0.45, EntitySizing.TallHeight).ShouldBe(0.45, "exactly the limit is not tall");
        EntitySizing.RingScale(0).ShouldBe(1);
        EntitySizing.RingScale(0.42).ShouldBe(1, "a slime, a character");
    }

    [Theory]
    [InlineData(4.4, 4.65, 2.64)]    // the Ghosting Trainee
    [InlineData(5.3, 5.55, 3.18)]    // Mamser Per My Last Email
    [InlineData(3.84, 4.09, 2.304)]  // the Leviathan's placeholder
    public void A_tall_models_bar_sits_above_its_head_and_its_numbers_over_its_chest(double height, double bar, double number)
    {
        EntitySizing.BarHeight(height).ShouldBe(bar, 1e-9);
        EntitySizing.NumberHeight(height).ShouldBe(number, 1e-9);
        EntitySizing.NumberHeight(height).ShouldBeLessThan(height, "over the body, so a boss near the top of the screen keeps its numbers on it");
        EntitySizing.PickLift(0.45, height).ShouldBe(height / 2);
        EntitySizing.PickReach(0.6, height).ShouldBe(height / 2, "from its middle, half its height up and down: the whole body takes a tap");
    }

    [Theory]
    [InlineData(1.68, 3.73)]   // a blob at scale 4
    [InlineData(2.25, 5.0)]    // the Leviathan's placeholder: the mean of its two ground axes
    public void The_target_ring_is_as_wide_as_the_body(double radius, double scale) => EntitySizing.RingScale(radius).ShouldBe(scale, 0.01);

    // ---- tall models in front of a character ----

    [Theory]
    [InlineData(10, 10, 10, 8, true)]      // two cells north of a 5-tall boss: inside the 4.2 cells it hides
    [InlineData(10, 10, 10, 5.5, true)]    // at the far end of the shadow (height / tan 50 = 4.2, plus its half width)
    [InlineData(10, 10, 10, 4, false)]     // beyond it
    [InlineData(10, 10, 10, 11, false)]    // south of the boss: in front of it
    [InlineData(10, 10, 10, 10.6, false)]
    [InlineData(10, 10, 10, 10, true)]     // on its own cell: inside the model
    [InlineData(10, 10, 11, 10.4, true)]   // level with it, at its side
    [InlineData(10, 10, 11.2, 8, true)]    // within its width
    [InlineData(10, 10, 12.5, 8, false)]   // beside it
    public void A_tall_model_hides_a_character_that_stands_north_of_it_within_its_shadow_and_width(double modelX, double modelZ, double x, double z, bool hides) =>
        CameraMath.Hides(50, modelX, modelZ, height: 5.0, radius: 0.8, x, z, EntitySizing.TallHeight).ShouldBe(hides);

    [Fact]
    public void A_model_no_taller_than_a_character_is_never_faded()
    {
        CameraMath.Hides(50, 10, 10, height: 2.16, radius: 0.4, 10, 9, EntitySizing.TallHeight).ShouldBeFalse("a player or an NPC");
        EntitySizing.TallHeight.ShouldBe(2.5, "above a character with headgear, below every boss and its placeholder");
        CameraMath.Hides(50, 10, 10, height: EntitySizing.TallHeight, radius: 0.4, 10, 9, EntitySizing.TallHeight).ShouldBeFalse("exactly the limit");
        CameraMath.Hides(50, 10, 10, height: EntitySizing.TallHeight + 0.01, radius: 0.4, 10, 9, EntitySizing.TallHeight).ShouldBeTrue();
        CameraMath.Hides(50, 10, 10, height: 0, radius: 0, 10, 9, EntitySizing.TallHeight).ShouldBeFalse("a model that is still loading");
    }
}
