using System.Text.Json;
using System.Text.RegularExpressions;
using Game.Content.Maps;

namespace Game.Tests.Content;

/// <summary>
/// The two template maps as the game on this branch dresses them (T-1034): Sinag Plaza and Basement Parking got a new look from <c>tools/mapgen/redress.py</c>
/// and nothing else. These tests hold the two halves of that: the look is two meshes a map (ARCHITECTURE §9), and the logic did not move (§5.3).
/// </summary>
public class RedressedMapsTests
{
    private const string ThemesRoot = "res://themes/";

    [Theory]
    [InlineData("starter_meadow")]
    [InlineData("thistle_hollow")]
    public void The_look_is_the_ground_and_one_mesh(string name)
    {
        var look = File.ReadAllText(Path.Combine(Maps(), name + ".tscn"));

        // A mesh node is a draw call: the tiled ground, and everything built or painted on it as one mesh with its colours in the vertices.
        Regex.Matches(look, "type=\"MeshInstance3D\"").Count.ShouldBe(2);
        look.ShouldContain("[node name=\"Mesh\" type=\"MeshInstance3D\" parent=\"Ground\"]");
        look.ShouldContain("[node name=\"Look\" type=\"MeshInstance3D\" parent=\"Decoration\"]");
        look.ShouldContain("vertex_color_use_as_albedo = true", customMessage: "the one mesh carries its colours, so it needs one material");
        Regex.Matches(look, "type=\"StandardMaterial3D\"").Count.ShouldBe(1, "one material for the whole look: a second one is a second draw call");
        look.ShouldNotContain("Marker3D", customMessage: "the look scene ships in the app: markers belong to the authoring scene (hard rule 11)");
        look.ShouldNotContain("ext_resource", customMessage: "no file beside the scene: no texture, no binary art");
        look.ShouldNotContain("Light3D", customMessage: "lamps are glowing pieces of the mesh and paint on the floor: the theme's one directional light is the budget");
        look.ShouldNotContain("WorldEnvironment", customMessage: "the environment is the theme's (the 'environment' render role), one for every map");
    }

    [Theory]
    [InlineData("starter_meadow")]
    [InlineData("thistle_hollow")]
    public void A_new_look_did_not_move_the_logic(string name)
    {
        // The hash covers the collision, the paint and the markers, and leaves the meshes out: it must still be the one the committed grid was exported from,
        // so the grid and the minimap picture are what they were, without a new export.
        var authoring = File.ReadAllText(Path.Combine(Maps(), name + MapSceneHash.AuthoringSuffix));
        var themes = Path.Combine(RepoRoot(), "themes");
        var hash = MapSceneHash.Compute(authoring, resource =>
        {
            var file = Path.Combine(themes, resource[ThemesRoot.Length..].Replace('/', Path.DirectorySeparatorChar));
            return File.Exists(file) ? File.ReadAllBytes(file) : null;
        });
        hash.Problems.ShouldBeEmpty();
        using var grid = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "content", "maps", name + ".grid.json")));
        hash.Hash.ShouldBe(grid.RootElement.GetProperty("source_scene_hash").GetString());

        // Every collision shape still has its body: what looks solid is decided by these, not by the mesh.
        var look = File.ReadAllText(Path.Combine(Maps(), name + ".tscn"));
        var bodies = Regex.Matches(look, "node name=\"([^\"]+)\" type=\"StaticBody3D\" parent=\"([^\"]+)\"")
            .Select(m => m.Groups[2].Value == "." ? m.Groups[1].Value : m.Groups[2].Value + "/" + m.Groups[1].Value).ToList();
        bodies.ShouldNotBeEmpty();
        foreach (Match shape in Regex.Matches(look, "type=\"CollisionShape3D\" parent=\"([^\"]+)\""))
            bodies.ShouldContain(shape.Groups[1].Value);
    }

    private static string Maps() => Path.Combine(RepoRoot(), "themes", "default", "maps");

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Game.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Game.sln not found above the test binaries");
    }
}
