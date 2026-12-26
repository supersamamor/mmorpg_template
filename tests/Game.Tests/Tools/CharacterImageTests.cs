using System.Text.Json.Nodes;
using Game.Content.Loading;
using Game.Content.Themes;
using Game.MeshGen;
using Game.Shared.Vocabulary;
using Game.ThemeGen;

namespace Game.Tests.Tools;

/// <summary>
/// T-1089: the game theme's one character image (<see cref="CharacterImage"/>, docs/THEMES.md 1.9 and 7). The generated worn pieces are packed into cells of one
/// image with their texture coordinates moved, default's placeholder parts are copied onto its white cell, and every character part names that one file, so a
/// dressed character is one surface. Read from the repository itself: the theme must be exactly what <c>meshgen pack</c> makes.
/// </summary>
public class CharacterImageTests
{
    private static readonly string RepoRoot = Game.Tests.World.TestGrids.RepoRoot();
    private static readonly string Themes = Path.Combine(RepoRoot, "themes");
    private static readonly string Office = Path.Combine(Themes, "office");

    private static readonly Lazy<CharacterImage.Result> Packed = new(() =>
        CharacterImage.Generate(Themes, "office", AssetList.Load(Path.Combine(RepoRoot, "tools", "meshgen", "assets.yaml")), Plan()));

    private static Game.Shared.Definitions.AssetPlanDef Plan() => AssetPlan.Load(Path.Combine(Office, AssetPlan.FileName));

    private static JsonObject Manifest(string theme) => JsonNode.Parse(File.ReadAllText(Path.Combine(Themes, theme, "asset-manifest.json")))!.AsObject();

    /// <summary>T-1103: a generated base body or hairstyle (a <c>char</c> part, docs/THEMES.md §7), packed on its own region and not a worn piece.</summary>
    private static bool IsGeneratedPart(string key) =>
        key.StartsWith(AssetSpec.BodyKeyPrefix, StringComparison.Ordinal) || key.StartsWith(AssetSpec.HairKeyPrefix, StringComparison.Ordinal);

    private static ModelFacts Facts(string relative) => ModelFacts.Of(GltfFile.Load(Path.Combine(Office, relative.Replace('/', Path.DirectorySeparatorChar))));

    [Fact]
    public void The_theme_is_exactly_what_meshgen_pack_makes()
    {
        CharacterImage.Differences(Office, Packed.Value, Plan()).ShouldBeEmpty("run: dotnet run --project tools/meshgen -- pack");
        var again = CharacterImage.Generate(Themes, "office", AssetList.Load(Path.Combine(RepoRoot, "tools", "meshgen", "assets.yaml")), Plan()).Files;
        again.Keys.ShouldBe(Packed.Value.Files.Keys);
        foreach (var (name, bytes) in again) bytes.AsSpan().SequenceEqual(Packed.Value.Files[name]).ShouldBeTrue($"{name}: the same inputs make the same bytes");
    }

    [Fact]
    public void The_pieces_switched_on_are_the_level_10_and_tier_gear_and_the_job_pieces()
    {
        // T-1101: D-1038's 17 generated job pieces are worn by their jobs (look.pieces), so they are packed too; a piece still planned ahead keeps its own image.
        var plan = Plan();
        var packed = Packed.Value.Regions.Select(r => r.Key).Where(k => !IsGeneratedPart(k)).ToList();
        packed.Count.ShouldBe(80, "D-1040's 19, D-1072's 24, D-1038's 17 and D-1093's 20 NPC props (T-1100; the guard cap waits) generated pieces (T-1103's base bodies aside)");
        var jobRows = plan.Assets.Where(r => r.Source?.Contains("D-1038", StringComparison.Ordinal) == true && r.Key.StartsWith("model.equip.", StringComparison.Ordinal)).ToList();
        jobRows.Count.ShouldBe(17);
        foreach (var row in jobRows)
        {
            packed.ShouldContain(row.Key, "a job piece its job wears is on the character image");
            row.PlannedFor.ShouldBeNull(row.Key);
        }
        foreach (var row in plan.Assets.Where(r => r.PlannedFor is not null)) packed.ShouldNotContain(row.Key, "a piece planned ahead of its content keeps its own image");
        foreach (var key in packed) plan.Assets.Single(r => r.Key == key).Status.ShouldBe(AssetPlanStatuses.InGame, key);
        var worn = ContentLoader.Load(Path.Combine(RepoRoot, "content")).Database!.Jobs.All.SelectMany(j => j.Look.Pieces).Select(p => p.ModelAssetKey).ToHashSet();
        jobRows.Select(r => r.Key).ShouldAllBe(k => worn.Contains(k), "every packed job piece is worn by a job");
        // T-1100: D-1093's held and worn props are worn by the NPCs' looks, so they are packed too; the guard cap, a flat try, waits for a new one.
        var npcs = ContentLoader.Load(Path.Combine(RepoRoot, "content")).Database!.Npcs.All.SelectMany(n => n.Look?.Pieces ?? []).Select(p => p.ModelAssetKey).ToHashSet();
        var npcRows = plan.Assets.Where(r => r.Source?.Contains("D-1093", StringComparison.Ordinal) == true && r.Key.StartsWith("model.equip.", StringComparison.Ordinal)).ToList();
        npcRows.Count.ShouldBe(21);
        foreach (var row in npcRows.Where(r => r.PlannedFor is null))
        {
            packed.ShouldContain(row.Key, "an NPC prop its NPC wears is on the character image");
            npcs.ShouldContain(row.Key, "every packed NPC prop is worn by an NPC");
        }
        npcRows.Count(r => r.PlannedFor is null).ShouldBe(20);
    }

    [Fact]
    public void One_image_of_at_most_1024_and_cells_that_do_not_overlap()
    {
        var png = Packed.Value.Files[ThemeContract.CharacterImageFile];
        GltfFile.ImageSize(png).ShouldBe((CharacterImage.Side, CharacterImage.Side));
        CharacterImage.Side.ShouldBeLessThanOrEqualTo(ThemeContract.MaxTextureSize);
        Packed.Value.Files.Keys.Count(f => f.EndsWith(".png", StringComparison.Ordinal)).ShouldBe(1, "one image for every character part");
        // T-1106: the white cell counts as a region, so no piece may sit on it.
        var regions = Packed.Value.Regions.Append(CharacterImage.White).ToList();
        foreach (var r in regions)
            (r.X >= 0 && r.Y >= 0 && r.X + r.Size <= CharacterImage.Side && r.Y + r.Size <= CharacterImage.Side).ShouldBeTrue(r.Key);
        for (var i = 0; i < regions.Count; i++)
            for (var j = i + 1; j < regions.Count; j++)
            {
                var (a, b) = (regions[i], regions[j]);
                (a.X + a.Size <= b.X || b.X + b.Size <= a.X || a.Y + a.Size <= b.Y || b.Y + b.Size <= a.Y).ShouldBeTrue($"{a.Key} and {b.Key} overlap");
            }
    }

    [Fact]
    public void Every_packed_piece_reads_only_its_own_cell()
    {
        foreach (var region in Packed.Value.Regions)
        {
            var file = GltfFile.FromGlb(Packed.Value.Files[Packed.Value.Entries[region.Key]["file"]!.GetValue<string>()]);
            var primitive = file.Json["meshes"]![0]!["primitives"]![0]!;
            var uvs = file.ReadFloats(primitive["attributes"]!["TEXCOORD_0"]!.GetValue<int>());
            uvs.Length.ShouldBeGreaterThan(0);
            for (var i = 0; i < uvs.Length; i += 2)
            {
                var (x, y) = (uvs[i] * CharacterImage.Side, uvs[i + 1] * CharacterImage.Side);
                // Half a texel inside the edge, so bilinear filtering stays in the cell.
                (x >= region.X + 0.5f - 1e-3f && x <= region.X + region.Size - 0.5f + 1e-3f).ShouldBeTrue($"{region.Key}: u {x} outside {region.X}..{region.X + region.Size}");
                (y >= region.Y + 0.5f - 1e-3f && y <= region.Y + region.Size - 0.5f + 1e-3f).ShouldBeTrue($"{region.Key}: v {y} outside {region.Y}..{region.Y + region.Size}");
            }
            file.Json["images"]!.AsArray().ShouldHaveSingleItem()!["bufferView"].ShouldBeNull("the piece names the image; its own embedded image is gone");
        }
    }

    [Fact]
    public void Each_piece_takes_the_cell_its_surface_asks_for_and_its_texture_fills_exactly_that_cell()
    {
        // T-1106 (THEMES §7, the cell rule): a rigid piece of at most CharacterImage.SmallPieceArea square cells of surface on a 64 cell, a larger one on a 128
        // cell, a body on its 384 block; the page inside each region is the piece's own texture scaled to the region, so no piece writes outside its cell.
        var list = AssetList.Load(Path.Combine(RepoRoot, "tools", "meshgen", "assets.yaml"));
        var page = Png.Read(Packed.Value.Files[ThemeContract.CharacterImageFile]);
        foreach (var region in Packed.Value.Regions)
        {
            var spec = list.Asset(region.Key);
            var source = GltfFile.Load(Path.Combine(Office, spec.File.Replace('/', Path.DirectorySeparatorChar)));
            region.Size.ShouldBe(spec.Body ? CharacterParts.BodySide : CharacterImage.CellFor(CharacterImage.SurfaceArea(source)), region.Key);
            var grid = spec.Body ? CharacterImage.Cell : region.Size;
            (region.X % grid, region.Y % grid).ShouldBe((0, 0), $"{region.Key}: on its own grid");
            var scaled = CharacterImage.Scale(Png.Read(source.ImageBytes(0)!), region.Size);
            for (var row = 0; row < region.Size; row++)
                page.Rgba.AsSpan(((region.Y + row) * page.Width + region.X) * 4, region.Size * 4).SequenceEqual(scaled.Rgba.AsSpan(row * region.Size * 4, region.Size * 4))
                    .ShouldBeTrue($"{region.Key}: row {row} of its cell is its own texture");
        }
        Packed.Value.Regions.Count(r => r.Size == CharacterImage.SmallCell).ShouldBe(74, "measured 2026-12-26: every worn piece but the two big calculators, the half helmet, the file cabinet, the supply crate and (T-1100) the woven market bag");
        Packed.Value.Regions.Count(r => r.Size == CharacterImage.Cell).ShouldBe(6);
    }

    [Fact]
    public void The_room_left_takes_the_planned_job_pieces_and_hairstyles()
    {
        // T-1106 left 33 cells of 128 and 2 small cells; T-1101 packed D-1038's 17 job pieces (14 small, 3 at 128), leaving 27 cells of 128. The next pieces
        // must still fit beside them: none made yet, the 8 generated hairstyles at the cell today's hairstyles measure (default's, the head they are made for),
        // D-1068's 16 job look pieces (head, back, shoulder and neck) at 128 (the worst case) and its 13 signature weapons at 64 (33 of today's 35 hand-held pieces
        // measure small). T-1100 packed D-1093's 20 NPC props after them.
        var pack = Packed.Value;
        // T-1100 packed D-1093's 20 NPC props (19 small, the woven bag at 128): 21 cells of 128 and one small cell left.
        (pack.Placement.FreeCells, pack.Placement.FreeSmallCells).ShouldBe((21, 1));
        var defaults = Manifest("default");
        var hair = defaults.Where(p => p.Key.StartsWith("model.char.hair_", StringComparison.Ordinal))
            .Select(p => CharacterImage.CellFor(CharacterImage.SurfaceArea(GltfFile.Load(Path.Combine(Themes, "default", p.Value!["file"]!.GetValue<string>()))))).ToList();
        hair.Count.ShouldBe(8);
        hair.ShouldAllBe(side => side == CharacterImage.SmallCell, "today's hairstyles are 0.87 to 1.0 square cells of surface");
        var items = pack.Regions.Select(r => (r.Key, r.Size))
            .Concat(hair.Select((side, i) => ($"model.char.hair_planned_{i}", side)))
            .Concat(Enumerable.Range(0, 16).Select(i => ($"model.equip.look_{i:D2}", CharacterImage.Cell)))
            .Concat(Enumerable.Range(0, 13).Select(i => ($"model.equip.weapon_{i:D2}", CharacterImage.SmallCell))).ToList();
        var after = CharacterParts.Layout(items);
        // T-1100: with D-1093's NPC props packed they still fit, exactly: the image is full after them (D-1068's look pieces counted at 128, the worst case).
        (after.FreeCells, after.FreeSmallCells).ShouldBe((0, 0), "they fit, with nothing left: the next pieces need smaller cells or a second image");
    }

    [Fact]
    public void The_placeholders_read_the_white_cell_so_their_colours_are_unchanged()
    {
        var white = CharacterImage.White;
        var page = Png.Read(Packed.Value.Files[ThemeContract.CharacterImageFile]);
        for (var y = white.Y; y < white.Y + white.Size; y++)
            for (var x = white.X; x < white.X + white.Size; x++)
                page.Rgba.AsSpan((y * page.Width + x) * 4, 3).ToArray().ShouldBe(new byte[] { 255, 255, 255 });
        Packed.Value.Placeholders.Count.ShouldBe(26, "6 faces, 8 hairstyles, 7 outfit pieces and 5 worn pieces with no art yet (T-1103: the bodies are generated)");
        foreach (var key in Packed.Value.Placeholders)
        {
            var file = GltfFile.FromGlb(Packed.Value.Files[Manifest("office")[key]!["file"]!.GetValue<string>()]);
            foreach (var primitive in file.Json["meshes"]!.AsArray().SelectMany(m => m!["primitives"]!.AsArray()))
            {
                var uvs = file.ReadFloats(primitive!["attributes"]!["TEXCOORD_0"]!.GetValue<int>());
                uvs.Distinct().ToArray().ShouldBe(new[] { (white.X + white.Size / 2f) / CharacterImage.Side }, key);
                primitive["attributes"]!["COLOR_0"].ShouldNotBeNull($"{key} keeps its vertex colours");
            }
        }
    }

    [Fact]
    public void Every_character_part_the_content_draws_is_on_the_one_image_with_the_same_material()
    {
        var database = ContentLoader.Load(Path.Combine(RepoRoot, "content")).Database!;
        var office = Manifest("office");
        var parts = database.Appearance.Genders.Values.SelectMany(g => new[] { g.BodyModelAssetKey }.Concat(g.Faces.Select(f => f.ModelAssetKey)).Concat(g.Hairstyles.Select(h => h.ModelAssetKey)))
            .Concat(database.Outfits.All.SelectMany(o => o.Pieces).Select(p => p.ModelAssetKey))
            .Concat(database.Jobs.All.SelectMany(j => j.Look.Pieces).Select(p => p.ModelAssetKey))
            .Concat(database.Npcs.All.SelectMany(n => n.Look?.Pieces ?? []).Select(p => p.ModelAssetKey))   // T-1100: the NPCs' props
            .Concat(database.Items.All.Select(i => i.Equip?.VisualAssetKey).OfType<string>())
            .Distinct().ToList();
        string? group = null;
        foreach (var key in parts)
        {
            var file = office[key]?["file"]?.GetValue<string>();
            file.ShouldNotBeNull($"{key} is drawn by the game theme, on its character image");
            file!.ShouldStartWith(ThemeContract.CharacterFolder + "/", customMessage: key);
            office[key]!["outline"].ShouldBeNull($"{key}: a part merges into its character, which keeps its outline (THEMES 1.12)");
            var facts = Facts(file);
            facts.ExternalImages.ShouldHaveSingleItem(key).Uri.ShouldBe(CharacterImage.ImageUri);
            facts.ExternalImages[0].Path.ShouldBe(Path.GetFullPath(Path.Combine(Office, ThemeContract.CharacterImageFile)), key);
            var groups = facts.MaterialGroups.Values.Distinct().ToList();
            groups.ShouldHaveSingleItem(key);
            group ??= groups[0];
            groups[0].ShouldBe(group, $"{key}: every part is one material group, so the merge makes one surface");
        }
        group!.ShouldNotContain("unlit", customMessage: "lit like default's placeholder bodies until the hand-built ones (all parts unlit or none, THEMES 1.12)");
    }

    [Fact]
    public void Packed_entries_follow_their_cards_and_the_placeholders_attach_points()
    {
        var list = AssetList.Load(Path.Combine(RepoRoot, "tools", "meshgen", "assets.yaml"));
        var placeholders = Manifest("default");
        foreach (var region in Packed.Value.Regions.Where(r => !IsGeneratedPart(r.Key)))
        {
            var entry = Packed.Value.Entries[region.Key];
            var spec = list.Asset(region.Key);
            entry["attach"]!.GetValue<string>().ShouldBe(spec.Attach, region.Key);
            entry["attach"]!.GetValue<string>().ShouldBe(placeholders[region.Key]!["attach"]!.GetValue<string>(), $"{region.Key}: where default's placeholder hangs");
            (entry["hides_hair"]?.GetValue<bool>() ?? false).ShouldBe(placeholders[region.Key]!["hides_hair"]?.GetValue<bool>() ?? false, region.Key);
            (entry["hides_hair"]?.GetValue<bool>() ?? false).ShouldBe(spec.HidesHair, region.Key);
            entry.ContainsKey("outline").ShouldBeFalse(region.Key);
            entry.ContainsKey("skinned").ShouldBeFalse(region.Key);
        }
    }

    [Fact]
    public void A_character_wearing_the_largest_piece_of_every_slot_stays_inside_the_near_budget()
    {
        // ARCHITECTURE §9: LOD0 at most 5,000 triangles. The largest body, face and hairstyle, and the largest piece of each equipment slot, all worn at once
        // (a two-handed weapon would even take the shield off). Measured 3,803 on 2026-12-26.
        var database = ContentLoader.Load(Path.Combine(RepoRoot, "content")).Database!;
        var office = Manifest("office");
        int Triangles(string key) => Facts(office[key]!["file"]!.GetValue<string>()).Body0!.Triangles;
        var appearance = database.Appearance.Genders.Values.Max(g => Triangles(g.BodyModelAssetKey) + g.Faces.Max(f => Triangles(f.ModelAssetKey)) + g.Hairstyles.Max(h => Triangles(h.ModelAssetKey)));
        var gear = database.Items.All.Where(i => i.Equip?.VisualAssetKey is not null)
            .SelectMany(i => i.Equip!.Slots.Select(s => (Slot: s, Triangles: Triangles(i.Equip.VisualAssetKey!))))
            .GroupBy(p => p.Slot).Sum(g => g.Max(p => p.Triangles));
        (appearance + gear).ShouldBeLessThanOrEqualTo(ThemeContract.CharacterLod0Triangles);
    }

    [Fact]
    public void A_character_wearing_the_largest_piece_of_every_slot_stays_inside_the_far_budget()
    {
        // ARCHITECTURE §9: LOD1 at most 2,000 triangles (T-1103: the pilot's dressed character drew about 2,400 far away). Far away the merge takes each part's
        // Body_LOD1 where it has one: the bodies have the service's, and meshgen pack gives every rigid worn piece and placeholder copy one of at most a third.
        var database = ContentLoader.Load(Path.Combine(RepoRoot, "content")).Database!;
        var office = Manifest("office");
        int Far(string key)
        {
            var facts = Facts(office[key]!["file"]!.GetValue<string>());
            return (facts.Body1 ?? facts.Body0)!.Triangles;
        }
        var appearance = database.Appearance.Genders.Values.Max(g => Far(g.BodyModelAssetKey) + g.Faces.Max(f => Far(f.ModelAssetKey)) + g.Hairstyles.Max(h => Far(h.ModelAssetKey)));
        var gear = database.Items.All.Where(i => i.Equip?.VisualAssetKey is not null)
            .SelectMany(i => i.Equip!.Slots.Select(s => (Slot: s, Triangles: Far(i.Equip.VisualAssetKey!))))
            .GroupBy(p => p.Slot).Sum(g => g.Max(p => p.Triangles));
        (appearance + gear).ShouldBeLessThanOrEqualTo(ThemeContract.CharacterLod1Triangles);
    }

    [Fact]
    public void Every_job_in_its_level_10_and_its_tier_gear_is_one_surface_inside_both_budgets()
    {
        // T-1103: each job, either gender, in the best piece of each slot it may wear at base level 10 and in the best of all (its tier gear); its first face and
        // hairstyle unless a drawn piece hides the hair. T-1101: with its job pieces (look.pieces) for that gender, each drawn unless an item worn takes the slot it
        // yields to, as the client's dress plan does; and once more with the gear of those slots taken off, so every job piece shows beside the rest of the gear
        // (the most a character of the job draws). Every part is on the one image in one material group (so the merge makes one surface), and the sums stay
        // inside ARCHITECTURE §9's near and far budgets.
        var database = ContentLoader.Load(Path.Combine(RepoRoot, "content")).Database!;
        var office = Manifest("office");
        var gearItems = database.Items.All.Where(i => i.Equip?.VisualAssetKey is not null).ToList();
        var dressed = 0;
        foreach (var job in database.Jobs.All)
            foreach (var level in new[] { 10, int.MaxValue })
            {
                var best = gearItems.Where(i => (i.Equip!.JobIds.Count == 0 || i.Equip.JobIds.Contains(job.Id)) && i.Equip.MinBaseLevel <= level)
                    .GroupBy(i => i.Equip!.Slots[0])
                    .Select(g => g.OrderByDescending(i => i.Equip!.MinBaseLevel).ThenByDescending(i => i.Equip!.JobIds.Count > 0).ThenBy(i => i.Id, StringComparer.Ordinal).First())
                    .ToList();
                best.ShouldNotBeEmpty($"{job.Id} at level {level}");
                var yielded = job.Look.Pieces.Select(p => p.Slot).OfType<string>().ToHashSet(StringComparer.Ordinal);
                foreach (var (label, items) in new[] { ("worn", best), ("job pieces bared", best.Where(i => !i.Equip!.Slots.Any(yielded.Contains)).ToList()) })
                    foreach (var (genderId, gender) in database.Appearance.Genders)
                    {
                        var what = $"{job.Id} at level {level}, {label}, {genderId}";
                        var worn = items.Select(i => i.Equip!.VisualAssetKey!).ToList();
                        var pieces = job.Look.Pieces.Where(p => (p.Gender is null || p.Gender == genderId) && (p.Slot is null || !items.Any(i => i.Equip!.Slots.Contains(p.Slot))))
                            .Select(p => p.ModelAssetKey).ToList();
                        if (label != "worn") pieces.Count.ShouldBe(job.Look.Pieces.Count(p => p.Gender is null || p.Gender == genderId), what);
                        var hidesHair = worn.Concat(pieces).Any(k => office[k]!["hides_hair"]?.GetValue<bool>() == true);
                        var keys = new[] { gender.BodyModelAssetKey, gender.Faces[0].ModelAssetKey }
                            .Concat(hidesHair ? [] : new[] { gender.Hairstyles[0].ModelAssetKey }).Concat(pieces).Concat(worn).ToList();
                        var facts = keys.Select(k => Facts(office[k]!["file"]!.GetValue<string>())).ToList();
                        facts.SelectMany(f => f.MaterialGroups.Values).Distinct().ShouldHaveSingleItem($"{what}: one surface");
                        facts.Sum(f => f.Body0!.Triangles).ShouldBeLessThanOrEqualTo(ThemeContract.CharacterLod0Triangles, $"{what}, near");
                        facts.Sum(f => (f.Body1 ?? f.Body0)!.Triangles).ShouldBeLessThanOrEqualTo(ThemeContract.CharacterLod1Triangles, $"{what}, far");
                        dressed += pieces.Count;
                    }
            }
        dressed.ShouldBeGreaterThan(0, "the job pieces are counted");
    }

    [Fact]
    public void The_image_is_imported_with_mipmaps_and_stays_as_set()
    {
        // The engine's import settings for the one image are committed (the other .import files of a theme are not): mipmaps on, so the image reads at a
        // character's size on screen, and no switch to a 3D preset that would rewrite the file in the editor.
        var settings = File.ReadAllLines(Path.Combine(Office, ThemeContract.CharacterImageFile.Replace('/', Path.DirectorySeparatorChar) + ".import"));
        settings.ShouldContain("mipmaps/generate=true");
        settings.ShouldContain("detect_3d/compress_to=0");
        settings.ShouldContain("source_file=\"res://themes/office/" + ThemeContract.CharacterImageFile + "\"");
    }

    [Fact]
    public void A_placeholder_copy_is_not_the_games_art_for_the_asset_plan()
    {
        var chain = ThemeChain.Load(Themes, "office");
        chain.InGameTheme("model.char.face_male_calm").ShouldBeFalse("default's placeholder face on the character image is still the placeholder");
        chain.Now("model.char.face_male_calm").ShouldContain("default's placeholder on the character image");
        chain.InGameTheme("model.char.body_male").ShouldBeTrue("T-1103: the generated base body is the game's art");
        chain.InGameTheme(Packed.Value.Regions[0].Key).ShouldBeTrue("a packed generated piece is the game's art");
        ThemeContract.IsPlaceholderCopy("character/placeholder/x.glb").ShouldBeTrue();
        ThemeContract.IsPlaceholderCopy("character/worn/x.glb").ShouldBeFalse();
        ThemeContract.IsPlaceholderCopy(null).ShouldBeFalse();
    }

    [Fact]
    public void Scaling_averages_a_larger_picture_and_repeats_a_smaller_one()
    {
        var big = new Picture(4, 4);
        for (var i = 0; i < 16; i++) (big.Rgba[i * 4], big.Rgba[i * 4 + 3]) = ((byte)(i % 2 == 0 ? 0 : 200), 255);
        var half = CharacterImage.Scale(big, 2);
        half.Rgba[0].ShouldBe((byte)100);
        half.Rgba[3].ShouldBe((byte)255);
        var twice = CharacterImage.Scale(half, 4);
        twice.Rgba.Where((_, i) => i % 4 == 0).ShouldAllBe(v => v == 100);
    }
}
