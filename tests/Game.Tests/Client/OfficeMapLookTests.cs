using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using Game.Client.Core;
using Game.Client.Core.Theme;
using Game.Shared.World;
using Game.Tests.World;
using Game.ThemeGen;

namespace Game.Tests.Client;

/// <summary>
/// The maps of the game's theme (T-1075, D-1074 option B): scenes in <c>themes/office/maps</c> written by <c>tools/mapgen/office_maps.py</c> with a size budget of
/// their own, the collision of the template's scene kept text for text (so the server's grid, the minimap and <c>export-maps -Check</c> stay as they are), two
/// draw calls a map, an environment of their own at the theme's sun angle, haze that never covers what the camera looks at, walkable floor lighter than any top
/// on a blocked cell, and a look mask that agrees with the grid.
/// </summary>
public class OfficeMapLookTests
{
    /// <summary>
    /// The budget on disk of the game theme's map scenes, their look masks and the two map shaders (D-1074 question 2, approved: "about 1.5 MB", a budget of
    /// their own; the placeholder pack's 3 MB is <see cref="ThemePackTests"/>'). Measured with the basement alone: 62 KB; with all ten maps (T-1075 batches 2-4): see
    /// docs/THEMES.md §6.5. D-1074's prototype put the nine maps
    /// at about 1.04 MB of text and 84 KB of masks unoptimised, so the nine fit with room for the station (#1069).
    /// </summary>
    private const long BudgetBytes = 1536 * 1024;

    private const int MaskPixelsPerCell = 4;
    private const double ObstacleShare = 0.9;
    private const double JointShare = 0.7;

    private static readonly string Themes = Path.Combine(TestGrids.RepoRoot(), "themes");
    private static readonly string Office = Path.Combine(Themes, UiPack.Theme);
    private static readonly string OfficeMaps = Path.Combine(Office, UiPack.MapsFolder);
    private static readonly string DefaultMaps = Path.Combine(Themes, "default", "maps");
    private static readonly string ThemeEnvironment = Path.Combine(Themes, "default", "render", "environment.tscn");

    private static readonly string[] LookFolders = { UiPack.MapsFolder, "render" };

    private static readonly HashSet<string> CollisionTypes = new(StringComparer.Ordinal) { "StaticBody3D", "CollisionShape3D", "Area3D", "AnimatableBody3D", "CharacterBody3D", "RigidBody3D" };

    private static List<(string Stem, string Path)> Scenes() =>
        UiPack.MapScenes(Themes).Select(s => (s.Key[UiPack.MapScenePrefix.Length..], Path.Combine(Office, s.File.Replace('/', Path.DirectorySeparatorChar)))).ToList();

    // ---- a .tscn read as sections ----

    private sealed record Section(string Head, string Kind, string Type, string? Name, string? Parent, string? Id, string Text)
    {
        public string? Property(string key) =>
            Text.Split('\n').Select(l => l.TrimEnd('\r')).FirstOrDefault(l => l.StartsWith(key + " = ", StringComparison.Ordinal))?[(key.Length + 3)..];
    }

    private static List<Section> Read(string path)
    {
        var text = File.ReadAllText(path).Replace("\r\n", "\n");
        var parts = Regex.Split(text, @"(?m)^(?=\[(?:gd_scene|gd_resource|sub_resource|ext_resource|node|resource) )").Where(p => p.Trim().Length > 0);
        var sections = new List<Section>();
        foreach (var part in parts)
        {
            var body = part.TrimEnd('\n');
            var head = body.Split('\n')[0];
            string? Attr(string name) => Regex.Match(head, name + "=\"([^\"]*)\"") is { Success: true } m ? m.Groups[1].Value : null;
            sections.Add(new Section(head, head.TrimStart('[').Split(' ')[0], Attr("type") ?? string.Empty, Attr("name"), Attr("parent"), Attr("id"), body));
        }
        return sections;
    }

    /// <summary>What the bake and the server see: the shapes, the bodies and their shapes, and the root.</summary>
    private static List<string> Collision(List<Section> scene) =>
        scene.Where(s => (s.Kind == "sub_resource" && s.Type.EndsWith("Shape3D", StringComparison.Ordinal))
                         || (s.Kind == "node" && (CollisionTypes.Contains(s.Type) || s.Parent is null)))
             .Select(s => s.Text).ToList();

    private static double Number(string? value) => double.Parse(value!, CultureInfo.InvariantCulture);

    private static (double R, double G, double B) Color(string? value)
    {
        var m = Regex.Match(value!, @"Color\(([^,]+), ([^,]+), ([^,]+), [^)]+\)");
        m.Success.ShouldBeTrue(value);
        return (Number(m.Groups[1].Value), Number(m.Groups[2].Value), Number(m.Groups[3].Value));
    }

    private static double Linear(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);

    /// <summary>Relative luminance, in linear light, of an sRGB colour (as the map shaders compare).</summary>
    private static double Luma((double R, double G, double B) c) => 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B);

    private static Section Material(List<Section> scene, string shaderFile) =>
        scene.Single(s => s.Type == "ShaderMaterial" && s.Property("shader") is { } shader
                          && scene.Any(e => e.Kind == "ext_resource" && shader == $"ExtResource(\"{e.Id}\")" && e.Head.Contains(shaderFile, StringComparison.Ordinal)));

    // ---- batch 0: where the maps live, and their budget ----

    [Fact]
    public void The_game_theme_has_map_scenes_and_the_basement_is_one_of_them()
    {
        Scenes().Select(s => s.Stem).ShouldContain("thistle_hollow", "T-1075 batch 1 converts Basement Parking end to end");
        Scenes().Select(s => s.Stem).ShouldBe(Directory.EnumerateFiles(Path.Combine(TestGrids.RepoRoot(), "content", "maps"), "*.grid.json")
            .Select(f => Path.GetFileName(f)[..^".grid.json".Length]), ignoreOrder: true, "T-1075 batches 2 to 4: every map of the game has its scene in the game's theme");
        foreach (var (stem, path) in Scenes())
        {
            File.Exists(path).ShouldBeTrue(path);
            File.Exists(Path.Combine(DefaultMaps, stem + ".tscn")).ShouldBeTrue($"{stem}: the office scene restyles a map whose template scene and grid exist; a new map starts in themes/default");
            File.Exists(Path.Combine(TestGrids.RepoRoot(), "content", "maps", stem + ".grid.json")).ShouldBeTrue(stem);
        }
    }

    [Fact]
    public void The_map_scenes_masks_and_shaders_are_inside_their_own_budget()
    {
        var files = LookFolders.Select(f => Path.Combine(Office, f)).Where(Directory.Exists)
            .SelectMany(d => Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories)).Where(f => !f.EndsWith(".import", StringComparison.Ordinal)).ToList();
        var total = files.Sum(f => new FileInfo(f).Length);
        total.ShouldBeLessThan(BudgetBytes, $"themes/office/maps and render are {total / 1024} KB of their {BudgetBytes / 1024} KB budget (D-1074 question 2); a larger budget is the owner's decision");
    }

    [Fact]
    public void The_game_theme_manifest_names_each_map_scene_under_its_maps_scene_key_and_the_placeholder_pack_still_has_its_own()
    {
        using var office = JsonDocument.Parse(File.ReadAllText(Path.Combine(Office, "asset-manifest.json")));
        using var fallback = JsonDocument.Parse(File.ReadAllText(Path.Combine(Themes, "default", "asset-manifest.json")));
        foreach (var (stem, _) in Scenes())
        {
            var key = UiPack.MapScenePrefix + stem;
            office.RootElement.GetProperty(key).GetProperty("file").GetString().ShouldBe(UiPack.MapsFolder + "/" + stem + ".tscn");
            fallback.RootElement.GetProperty(key).GetProperty("file").GetString().ShouldBe("maps/" + stem + ".tscn", "themes/default keeps the template's scene for every other theme");
        }
    }

    // ---- the server's grid stays byte-identical ----

    [Fact]
    public void Every_map_scene_keeps_the_collision_of_the_template_scene_text_for_text()
    {
        foreach (var (stem, path) in Scenes())
        {
            var template = Collision(Read(Path.Combine(DefaultMaps, stem + ".tscn")));
            template.Count.ShouldBeGreaterThan(2, $"{stem}: test setup: the template scene has bodies");
            Collision(Read(path)).ShouldBe(template, $"{stem}: the look may change, the collision may not (copy it as tools/mapgen/look.py does; never export the map for a look change)");
        }
    }

    [Fact]
    public void The_collision_check_fails_when_a_shape_moves()
    {
        var path = Scenes().First().Path;
        var text = File.ReadAllText(path);
        var moved = Regex.Replace(text, @"size = Vector3\((\d+)", m => "size = Vector3(" + (int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) + 1), RegexOptions.None, TimeSpan.FromSeconds(1));
        var temp = Path.GetTempFileName();
        try
        {
            File.WriteAllText(temp, moved);
            Collision(Read(temp)).ShouldNotBe(Collision(Read(path)));
        }
        finally
        {
            File.Delete(temp);
        }
    }

    // ---- two draw calls a map ----

    [Fact]
    public void Every_map_scene_is_the_ground_and_one_merged_mesh_each_of_one_surface()
    {
        foreach (var (stem, path) in Scenes())
        {
            var scene = Read(path);
            scene.Count(s => s.Kind == "node" && s.Type == "MeshInstance3D").ShouldBe(2, $"{stem}: 2 draw calls a map (D-1074); hero props come as their own models in batch 5");
            foreach (var mesh in scene.Where(s => s.Type == "ArrayMesh"))
                Regex.Matches(mesh.Text, "\"format\":").Count.ShouldBe(1, $"{stem}: one surface, one draw call");
            scene.Count(s => s.Type == "PlaneMesh").ShouldBe(1, stem);
            scene.ShouldNotContain(s => s.Type == "StandardMaterial3D", $"{stem}: the merged mesh takes the map look shader, not a material the client would convert");
        }
    }

    [Fact]
    public void A_map_scene_references_only_files_of_the_game_theme_by_relative_path()
    {
        foreach (var (stem, path) in Scenes())
            foreach (var ext in Read(path).Where(s => s.Kind == "ext_resource"))
            {
                var file = Regex.Match(ext.Head, "path=\"([^\"]+)\"").Groups[1].Value;
                file.ShouldNotContain("://", customMessage: $"{stem}: {file}: relative, so the theme moves as one folder");
                var full = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, file));
                full.ShouldStartWith(Office + Path.DirectorySeparatorChar, customMessage: $"{stem}: {file}");
                File.Exists(full).ShouldBeTrue($"{stem}: {file}");
            }
    }

    // ---- its own environment ----

    [Fact]
    public void Every_map_scene_brings_its_own_environment_and_one_key_light_at_the_themes_sun_angle_with_the_one_shadow()
    {
        var theme = Read(ThemeEnvironment).Single(s => s.Type == "DirectionalLight3D");
        foreach (var (stem, path) in Scenes())
        {
            var scene = Read(path);
            scene.Count(s => s.Kind == "node" && s.Type == "WorldEnvironment").ShouldBe(1, stem);
            var light = scene.Where(s => s.Kind == "node" && s.Type == "DirectionalLight3D").ShouldHaveSingleItem(stem);
            light.Property("transform").ShouldBe(theme.Property("transform"), $"{stem}: the sun's angle stays the theme's: the player's shadow and the toon steps are tuned to it (D-1074)");
            light.Property("shadow_enabled").ShouldBe("true", stem);
            light.Property("directional_shadow_max_distance").ShouldBe(theme.Property("directional_shadow_max_distance"), stem);
            var environment = scene.Single(s => s.Type == "Environment");
            environment.Property("fog_enabled").ShouldBe("true", stem);
        }
    }

    // ---- haze never covers the fight (T-1075 batch 1, #1086) ----

    [Fact]
    public void The_haze_moves_back_with_the_camera_and_stays_where_it_was_authored_when_the_camera_is_closer()
    {
        HazeRange.Follow(17, 60, 15, 15).ShouldBe((17d, 60d));
        HazeRange.Follow(17, 60, 15, 27).ShouldBe((29d, 72d));
        HazeRange.Follow(26, 52, 15, 8).ShouldBe((26d, 52d), "zoomed in: the haze does not come closer");
    }

    [Fact]
    public void Every_environment_starts_its_haze_beyond_the_camera_in_every_camera_zone_of_every_map()
    {
        var config = new ClientConfig();
        config.ApplyJson(File.ReadAllBytes(Path.Combine(TestGrids.RepoRoot(), "client", "client_settings.json")));
        var environments = new List<(string Name, double Begin, double End)>();
        foreach (var (name, path) in new[] { ("the theme's", ThemeEnvironment) }.Concat(Scenes().Select(s => (s.Stem, s.Path))))
        {
            var environment = Read(path).Single(s => s.Type == "Environment");
            environments.Add((name, Number(environment.Property("fog_depth_begin")), Number(environment.Property("fog_depth_end"))));
        }
        var scales = new List<double> { 1.0 };
        foreach (var file in Directory.EnumerateFiles(Path.Combine(TestGrids.RepoRoot(), "content", "maps"), "*.grid.json"))
        {
            using var grid = JsonDocument.Parse(File.ReadAllText(file));
            foreach (var zone in grid.RootElement.GetProperty("zones").EnumerateArray())
                if (zone.GetProperty("kind").GetString() == Game.Shared.Vocabulary.ZoneKinds.Camera) scales.Add(zone.GetProperty("camera_distance_scale").GetDouble());
        }
        scales.Count.ShouldBeGreaterThan(1, "test setup: the boss rooms have camera zones (T-1043)");
        foreach (var (name, begin, end) in environments)
        {
            end.ShouldBeGreaterThan(begin, name);
            foreach (var scale in scales.Distinct())
                foreach (var own in new[] { config.CameraDistanceMin, config.CameraDistance, config.CameraDistanceMax })
                {
                    var distance = own * scale;
                    HazeRange.Follow(begin, end, config.CameraDistance, distance).Begin.ShouldBeGreaterThan(distance,
                        $"{name} environment: haze from {begin} would cover the target with the camera {distance:0.#} away (zone scale {scale})");
                }
        }
    }

    // ---- readability (D-1074 "Readability rules") ----

    [Fact]
    public void On_every_map_the_walkable_floor_is_lighter_than_any_top_on_a_blocked_cell_and_its_joints_stay_low_contrast()
    {
        foreach (var (stem, path) in Scenes())
        {
            var scene = Read(path);
            var ground = Material(scene, "map_ground.gdshader");
            var look = Material(scene, "map_look.gdshader");
            var toneA = Luma(Color(ground.Property("shader_parameter/tone_a")));
            var toneB = Luma(Color(ground.Property("shader_parameter/tone_b")));
            var darker = Math.Min(toneA, toneB);
            double floor;
            if (scene.Single(s => s.Kind == "node" && s.Name == "Look").Property("metadata/walkable_tones") is { } deck)
            {
                // A deck or a roof drawn in the merged mesh over a ground plane far below it (the skywalk, the rooftop): the walkable floor is the mesh's
                // tones, at the look's wear (tools/mapgen/look.py deck_min); the plane below takes no wear and is never stood on.
                var tones = Regex.Matches(deck, @"([\d.]+), ([\d.]+), ([\d.]+), 1").Select(m => Luma((Number(m.Groups[1].Value), Number(m.Groups[2].Value), Number(m.Groups[3].Value)))).ToList();
                tones.ShouldNotBeEmpty(stem);
                Number(ground.Property("shader_parameter/wear")).ShouldBe(0, $"{stem}: the ground below a deck takes no wear");
                floor = tones.Min() * (1 - Number(look.Property("shader_parameter/wear")));
            }
            else
            {
                var wear = Number(ground.Property("shader_parameter/wear"));
                look.Property("shader_parameter/wear").ShouldBe(ground.Property("shader_parameter/wear"), stem);
                // The darkest the walkable floor's large areas draw: the darker tone, its shaded bevel, grain and the most wear (tools/mapgen/look.py walkable_min).
                floor = darker * (1 - Number(ground.Property("shader_parameter/bevel"))) * (1 - Number(ground.Property("shader_parameter/grain")) / 2) * (1 - wear);
            }
            var obstacle = Number(look.Property("shader_parameter/obstacle_max"));
            obstacle.ShouldBeLessThan(floor, $"{stem}: a top on a blocked cell may draw at {obstacle:0.000}, not below the walkable floor's {floor:0.000}");
            obstacle.ShouldBeGreaterThan(floor * ObstacleShare * 0.9, $"{stem}: tops held far darker than needed");
            Luma(Color(look.Property("shader_parameter/cutaway_tone"))).ShouldBeLessThan(floor, $"{stem}: the cutaway tone is darker than the floor");
            Luma(Color(ground.Property("shader_parameter/joint_color"))).ShouldBeGreaterThanOrEqualTo(darker * JointShare, $"{stem}: joints within about 15 % of the tile tone, so characters stay on top");
        }
    }

    // ---- the look mask ----

    private static (int Width, int Height, byte[] Rgba) Png(string path)
    {
        var bytes = File.ReadAllBytes(path);
        bytes.Take(8).ShouldBe(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, path);
        int Int(int at) => (bytes[at] << 24) | (bytes[at + 1] << 16) | (bytes[at + 2] << 8) | bytes[at + 3];
        var (width, height) = (Int(16), Int(20));
        (bytes[24], bytes[25]).ShouldBe(((byte)8, (byte)6), path + ": RGBA, 8 bits");
        using var data = new MemoryStream();
        for (var at = 8; at < bytes.Length;)
        {
            var length = Int(at);
            if (System.Text.Encoding.ASCII.GetString(bytes, at + 4, 4) == "IDAT") data.Write(bytes, at + 8, length);
            at += 12 + length;
        }
        data.Position = 0;
        using var inflate = new ZLibStream(data, CompressionMode.Decompress);
        using var raw = new MemoryStream();
        inflate.CopyTo(raw);
        var rows = raw.ToArray();
        var rgba = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            rows[y * (width * 4 + 1)].ShouldBe((byte)0, path + ": the bake writes unfiltered rows");
            Array.Copy(rows, y * (width * 4 + 1) + 1, rgba, y * width * 4, width * 4);
        }
        return (width, height, rgba);
    }

    [Fact]
    public void Every_look_mask_covers_its_map_at_four_pixels_a_cell_and_says_what_the_grid_says_of_each_cell()
    {
        foreach (var (stem, path) in Scenes())
        {
            var mask = Read(path).Single(s => s.Kind == "ext_resource" && s.Type == "Texture2D");
            var file = Path.Combine(Path.GetDirectoryName(path)!, Regex.Match(mask.Head, "path=\"([^\"]+)\"").Groups[1].Value);
            var (width, height, rgba) = Png(file);
            using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestGrids.RepoRoot(), "content", "maps", stem + ".grid.json")));
            var w = json.RootElement.GetProperty("width").GetInt32();
            var h = json.RootElement.GetProperty("height").GetInt32();
            var cells = Convert.FromBase64String(json.RootElement.GetProperty("cells").GetString()!);
            (width, height).ShouldBe((w * MaskPixelsPerCell, h * MaskPixelsPerCell), stem);
            // The map's two materials (ground and look) know its size; a preset's gradient sky (T-1069, the station's dusk) is a material of the environment, not of the map.
            Read(path).Where(s => s.Type == "ShaderMaterial" && s.Id != "sky_material").ShouldAllBe(m => m.Property("shader_parameter/map_size") == $"Vector2({w}, {h})");
            for (var y = 0; y < h; y++)
                for (var x = 0; x < w; x++)
                {
                    var at = ((y * MaskPixelsPerCell + MaskPixelsPerCell / 2) * width + x * MaskPixelsPerCell + MaskPixelsPerCell / 2) * 4;
                    var walkable = (cells[y * w + x] & 1) == 1;
                    var wall = (cells[y * w + x] & 2) == 2;
                    rgba[at + 1].ShouldBe((byte)(wall ? 255 : walkable ? 0 : 128), $"{stem}: cell {x},{y}'s class in the mask");
                    if (!walkable) rgba[at].ShouldBe((byte)0, $"{stem}: no contact shadow on a blocked cell {x},{y}");
                    rgba[at + 3].ShouldBeGreaterThanOrEqualTo((byte)64, $"{stem}: wear is stored from a quarter, so no pixel is fully transparent");
                }
        }
    }
}
