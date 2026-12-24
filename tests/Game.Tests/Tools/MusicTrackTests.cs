using System.Text;
using System.Text.Json.Nodes;
using Game.Content.Loading;
using Game.Content.Themes;
using Game.Content.Validation;
using Game.SoundGen;
using Game.ThemeGen;

namespace Game.Tests.Tools;

/// <summary>
/// The game's background music (T-1049, docs/THEMES.md §5.5): a track list of one looping track for each kind of map in the sound sheet, every map naming one of
/// them, the tracks resolving through the game theme's chain, and the tool that brings a CC0 recording in and checks the chosen files (format, length, size,
/// loop, licence, budget).
/// </summary>
public class MusicTrackTests : IDisposable
{
    private const string Office = "office";
    private static readonly DateTime Today = new(2026, 12, 24);
    private static readonly string RepoThemes = Path.Combine(SoundTheme.RepoRoot, "themes");

    /// <summary>The owner's kinds of map (T-1049), one track each.</summary>
    private static readonly string[] TrackList =
    {
        "music.map.plaza", "music.map.office", "music.map.commute", "music.map.field", "music.map.dungeon", "music.map.boss_room", "music.map.war", "music.map.break_room",
    };

    /// <summary>The one track no map plays yet; it may wait on default's placeholder (the owner, 2026-12-24).</summary>
    private const string WaitingTrack = "music.map.boss_room";

    private static readonly ImportSource Cc0 = new("Test Loop", "A. Composer", "https://example.org/content/test-loop", "CC0 1.0 Universal (public domain dedication)");

    private readonly SoundTheme _theme = new();

    public void Dispose() => _theme.Dispose();

    private static Sheet DefaultSheet() => Sheet.Load(Path.Combine(RepoThemes, "default", "audio", "sounds.yaml"));

    private static ContentBootResult Boot() => ContentBoot.Check(Path.Combine(SoundTheme.RepoRoot, "content"), Office);

    // ---------------- the track list and the maps ----------------

    [Fact]
    public void The_track_list_is_one_looping_music_track_for_each_kind_of_map()
    {
        var music = DefaultSheet().Sounds.Where(s => s.Value.Kind == "music").ToList();
        music.Select(s => s.Key).ShouldBe(TrackList, ignoreOrder: true);
        music.ShouldAllBe(s => s.Value.Loop);
    }

    [Fact]
    public void Every_map_plays_a_track_of_the_track_list()
    {
        var maps = Boot().Database!.Maps.All.ToList();
        maps.ShouldNotBeEmpty();
        foreach (var map in maps) TrackList.ShouldContain(map.MusicAssetKey, map.Id);
        // Every kind but the boss room has a map; a boss stands in a room of a dungeon map, and music that changes during a fight is a later task.
        TrackList.Except(maps.Select(m => m.MusicAssetKey!)).ShouldBe(new[] { "music.map.boss_room" });
    }

    [Fact]
    public void Every_track_resolves_through_the_game_theme_s_chain_to_a_file_that_is_there()
    {
        var keys = AssetManifest.LoadChainKeys(RepoThemes, Office);
        foreach (var key in TrackList)
        {
            keys.ShouldContain(key);
            var playing = TrackCheck.Run(new Workspace(RepoThemes, Office, Path.Combine(_theme.Root, "out")), new[] { "music" }).Single(r => r.Key == key);
            playing.PlaysFrom.ShouldNotBe("nothing", key);
        }
    }

    [Fact]
    public void The_game_theme_s_music_passes_the_track_check()
    {
        var reports = TrackCheck.Run(new Workspace(RepoThemes, Office, Path.Combine(_theme.Root, "out")), new[] { "music" });
        reports.Select(r => r.Key).ShouldBe(TrackList.OrderBy(k => k, StringComparer.Ordinal));
        foreach (var report in reports) report.Problems.ShouldBeEmpty(report.Key + ": " + string.Join("; ", report.Problems));
        // Phase 2 (the owner's decision, 2026-12-24): every track a map plays is the game theme's own CC0 loop; the boss room alone waits on default's silence.
        foreach (var report in reports)
            report.Pending.ShouldBe(report.Key == WaitingTrack, report.Key + " plays from " + report.PlaysFrom);
    }

    [Fact]
    public void The_game_theme_s_music_is_recorded_as_cc0_from_its_page_with_commercial_use_confirmed()
    {
        var records = AudioLicences.Load(Path.Combine(RepoThemes, Office)).Where(r => r.Key?.StartsWith("music.", StringComparison.Ordinal) == true).ToList();
        records.Select(r => r.Key).ShouldBe(TrackList.Where(k => k != WaitingTrack), ignoreOrder: true);
        foreach (var record in records)
        {
            record.Backend.ShouldBe(ImportSource.BackendName, record.File);
            record.Version.ShouldStartWith("https://opengameart.org/", Case.Sensitive, record.File);
            record.Licence.ShouldContain("CC0 1.0 Universal", Case.Sensitive, record.File);
            record.Licence.ShouldContain("License(s):", Case.Sensitive, record.File);
            record.CommercialUseConfirmed.ShouldBeTrue(record.File);
            record.Sha256.ShouldNotBeNullOrEmpty(record.File);
        }
    }

    [Fact]
    public void The_game_theme_s_audio_stays_inside_its_budget()
    {
        var workspace = new Workspace(RepoThemes, Office, Path.Combine(_theme.Root, "out"));
        // Measured 2026-12-24: 3,939 KB of 8,192 for the seven loops (468 to 599 KB each).
        workspace.AudioBytes().ShouldBeLessThanOrEqualTo(workspace.Sheet.Format.ThemeBudgetKb * 1024L);
    }

    [Fact]
    public void Eight_tracks_at_their_size_limit_leave_the_theme_room_for_every_other_sound()
    {
        var sheet = DefaultSheet();
        var others = sheet.Sounds.Keys.Where(k => sheet.Sound(k).Kind != "music").Sum(k => (long)sheet.MaxBytes(k));
        (others + TrackList.Length * (long)sheet.MaxBytes(TrackList[0])).ShouldBeLessThanOrEqualTo(sheet.Format.ThemeBudgetKb * 1024L);
    }

    // ---------------- import ----------------

    [Fact]
    public void An_imported_loop_keeps_its_own_length_and_meets_the_music_target()
    {
        var workspace = _theme.Workspace();
        var wav = Wav(seconds: 34.0, rate: 48000, amplitude: 0.05f);

        var id = workspace.Import("music.map.plaza", wav, Cc0, Today, _ => { });

        id.ShouldBe("import-1");
        var take = workspace.Takes("music.map.plaza").ShouldHaveSingleItem();
        var target = workspace.Sheet.Target("music.map.plaza");
        var info = OggInfo.Read(File.ReadAllBytes(take.Path));
        info.SampleRate.ShouldBe(target.SampleRate);
        info.Channels.ShouldBe(2);
        info.Seconds.ShouldBe(34.0, 0.01, "a loop is not cut to the sheet's 48 s or cross-faded");
        new FileInfo(take.Path).Length.ShouldBeLessThanOrEqualTo(workspace.Sheet.MaxBytes("music.map.plaza"));
        take.Lufs.ShouldBe(target.LoudnessLufs, 1.0);
        take.PeakDb.ShouldBeLessThanOrEqualTo(target.PeakDb + 0.01);
        take.Record.Backend.ShouldBe(ImportSource.BackendName);
        take.Record.Service.ShouldBe("Test Loop by A. Composer");
        take.Record.Version.ShouldBe(Cc0.PageUrl);
        take.Record.Licence.ShouldBe(Cc0.Licence);
        take.Record.Prompt.ShouldStartWith("Test Loop by A. Composer: an existing recording, not generated.");
        take.Record.CommercialUseConfirmed.ShouldBeFalse("the owner confirms when choosing");
        workspace.Import("music.map.plaza", wav, Cc0, Today, _ => { }).ShouldBe("import-2");
    }

    [Theory]
    [InlineData("ogg", "", "is not a WAV file")]
    [InlineData("wav", "source", "--source")]
    [InlineData("wav", "ftp", "--source")]
    [InlineData("wav", "licence", "--licence")]
    [InlineData("wav", "title", "--title")]
    [InlineData("missing", "", "there is no file")]
    public void A_recording_that_is_not_wav_or_names_no_source_page_or_licence_is_refused(string file, string blank, string reason)
    {
        var workspace = _theme.Workspace();
        var path = file switch
        {
            "ogg" => WriteFile("loop.ogg", Encoding.ASCII.GetBytes("OggS not really")),
            "missing" => Path.Combine(_theme.Root, "nowhere.wav"),
            _ => Wav(seconds: 31, rate: 44100, amplitude: 0.1f),
        };
        var source = blank switch
        {
            "source" => Cc0 with { PageUrl = "" },
            "ftp" => Cc0 with { PageUrl = "ftp://example.org/loop" },
            "licence" => Cc0 with { Licence = " " },
            "title" => Cc0 with { Title = "" },
            _ => Cc0,
        };

        Should.Throw<SoundGenException>(() => workspace.Import("music.map.plaza", path, source, Today, _ => { })).Message.ShouldContain(reason);
        workspace.Takes("music.map.plaza").ShouldBeEmpty();
    }

    [Fact]
    public void A_chosen_loop_passes_the_check_once_the_owner_confirms_its_licence()
    {
        var workspace = _theme.Workspace();
        workspace.Import("music.map.plaza", Wav(seconds: 31, rate: 44100, amplitude: 0.2f), Cc0, Today, _ => { });

        workspace.Choose("music.map.plaza", new[] { "import-1" }, null);
        Problems(workspace, "music.map.plaza").ShouldHaveSingleItem().ShouldContain("commercial use is not confirmed");

        workspace.Choose("music.map.plaza", new[] { "import-1" }, "CC0 on the page, read 2026-12-24");
        Problems(workspace, "music.map.plaza").ShouldBeEmpty();
        _theme.Manifest()["music.map.plaza"]!["loop"]!.GetValue<bool>().ShouldBeTrue();
        var record = AudioLicences.Load(_theme.Theme).Single(r => r.File == "audio/music/map/plaza.ogg");
        record.Licence.ShouldContain("CC0 1.0 Universal");
        record.Version.ShouldBe(Cc0.PageUrl);
    }

    // ---------------- the check ----------------

    [Fact]
    public void The_check_finds_a_damaged_file_a_wrong_rate_a_short_loop_a_missing_loop_flag_and_a_file_with_no_record()
    {
        var workspace = _theme.Workspace();
        workspace.Import("music.map.plaza", Wav(seconds: 31, rate: 44100, amplitude: 0.2f), Cc0, Today, _ => { });
        workspace.Choose("music.map.plaza", new[] { "import-1" }, "CC0");
        var plaza = Path.Combine(_theme.Theme, "audio", "music", "map", "plaza.ogg");

        // A damaged page.
        var bytes = File.ReadAllBytes(plaza);
        bytes[bytes.Length / 2] ^= 0x5A;
        File.WriteAllBytes(plaza, bytes);
        Problems(workspace, "music.map.plaza").ShouldContain(p => p.Contains("checksum"));
        Problems(workspace, "music.map.plaza").ShouldContain(p => p.Contains("is not the file its licence record was written for"));

        // A short loop at another rate, with no record, named by an entry that does not loop.
        var shortLoop = VorbisEncoder.Encode(Tone(seconds: 5, rate: 22050, amplitude: 0.2f), 600 * 1024, loop: true);
        File.WriteAllBytes(Path.Combine(_theme.Theme, "audio", "office.ogg"), shortLoop);
        var manifest = _theme.Manifest();
        manifest["music.map.office"] = new JsonObject { ["file"] = "audio/office.ogg" };
        File.WriteAllBytes(Path.Combine(_theme.Theme, "asset-manifest.json"), Pack.ManifestJson(manifest));

        var problems = Problems(workspace, "music.map.office");
        problems.ShouldContain(p => p.Contains("22050 Hz, not 44100"));
        problems.ShouldContain(p => p.Contains("shorter than the 15 s"));
        problems.ShouldContain(p => p.Contains("does not loop"));
        problems.ShouldContain(p => p.Contains("no licence record"));
    }

    [Fact]
    public void The_check_finds_a_file_over_its_size_and_a_theme_over_its_budget()
    {
        var workspace = _theme.Workspace();
        workspace.Import("music.map.plaza", Wav(seconds: 31, rate: 44100, amplitude: 0.2f), Cc0, Today, _ => { });
        workspace.Choose("music.map.plaza", new[] { "import-1" }, "CC0");
        workspace.Sheet.Kinds["music"].MaxKb = 4;
        workspace.Sheet.Format.ThemeBudgetKb = 4;

        var reports = TrackCheck.Run(workspace, Array.Empty<string>());

        reports.Single(r => r.Key == "music.map.plaza").Problems.ShouldContain(p => p.Contains("over the 4 KB"));
        reports.Single(r => r.Key == TrackCheck.TotalKey).Problems.ShouldHaveSingleItem().ShouldContain("over its budget of 4 KB");
    }

    [Fact]
    public void A_key_the_theme_has_no_file_for_waits_on_the_next_theme_and_one_no_theme_has_fails()
    {
        Directory.CreateDirectory(Path.Combine(_theme.Themes, Office));
        File.WriteAllText(Path.Combine(_theme.Themes, Office, "asset-manifest.json"), "{ \"music.map.plaza\": { \"file\": \"audio/music/map/plaza.ogg\", \"loop\": true } }");
        var workspace = new Workspace(_theme.Themes, Office, _theme.Out);

        var waiting = TrackCheck.Run(workspace, new[] { "music" }).Single(r => r.Key == "music.map.plaza");
        waiting.Pending.ShouldBeTrue("its file has not arrived: the client plays default's");
        waiting.Problems.ShouldBeEmpty();

        var manifest = _theme.Manifest();
        manifest.Remove("music.map.plaza");
        File.WriteAllBytes(Path.Combine(_theme.Theme, "asset-manifest.json"), Pack.ManifestJson(manifest));
        TrackCheck.Run(workspace, new[] { "music" }).Single(r => r.Key == "music.map.plaza").Problems.ShouldHaveSingleItem().ShouldContain("plays silence");
    }

    [Fact]
    public async Task The_cli_check_fails_on_a_waiting_key_only_when_asked_for_a_complete_theme()
    {
        Directory.CreateDirectory(Path.Combine(_theme.Themes, Office));
        File.WriteAllText(Path.Combine(_theme.Themes, Office, "asset-manifest.json"), "{}");
        var log = new List<string>();
        Task<int> Run(params string[] extra) =>
            Cli.Run(new[] { "check", "--kind", "music", "--theme", Office, "--themes", _theme.Themes, "--out", _theme.Out }.Concat(extra).ToArray(), log.Add);

        (await Run()).ShouldBe(0, string.Join("\n", log));
        log.Last().ShouldContain("8 still from default");
        (await Run("--complete")).ShouldBe(1);

        // Every key but the one allowed to wait has a file of its own: --complete passes only when the waiting key is named.
        var office = new JsonObject();
        foreach (var key in TrackList.Where(k => k != WaitingTrack))
        {
            office[key] = new JsonObject { ["file"] = "audio/" + key + ".ogg", ["loop"] = true };
        }
        File.WriteAllBytes(Path.Combine(_theme.Themes, Office, "asset-manifest.json"), Pack.ManifestJson(office));
        var workspace = new Workspace(_theme.Themes, Office, _theme.Out);
        var source = Wav(seconds: 16, rate: 44100, amplitude: 0.2f);
        foreach (var key in TrackList.Where(k => k != WaitingTrack))
        {
            workspace.Import(key, source, Cc0, Today, _ => { });
            workspace.Choose(key, new[] { "import-1" }, "CC0");
        }
        (await Run("--complete")).ShouldBe(1, "the boss room still waits");
        (await Run("--complete", "--allow-waiting", WaitingTrack)).ShouldBe(0, string.Join("\n", log));
        (await Run("--complete", "--allow-waiting", "music.map.bos_room")).ShouldBe(2, "a mistyped key is refused");
    }

    [Fact]
    public void Choosing_a_new_key_keeps_a_manifest_in_key_order()
    {
        Directory.CreateDirectory(Path.Combine(_theme.Themes, Office));
        File.WriteAllText(Path.Combine(_theme.Themes, Office, "asset-manifest.json"),
            "{ \"icon.a\": { \"file\": \"a.png\" }, \"ui.z\": { \"file\": \"z.png\" }, \"audio\": { \"defaults\": {}, \"events\": {} } }");
        var workspace = new Workspace(_theme.Themes, Office, _theme.Out);
        workspace.Import("music.map.war", Wav(seconds: 16, rate: 44100, amplitude: 0.2f), Cc0, Today, _ => { });

        workspace.Choose("music.map.war", new[] { "import-1" }, "CC0");

        var manifest = JsonNode.Parse(File.ReadAllText(Path.Combine(_theme.Themes, Office, "asset-manifest.json")))!.AsObject();
        manifest.Select(p => p.Key).ShouldBe(new[] { "icon.a", "music.map.war", "ui.z", "audio" });
    }

    // ---------------- the theme generator leaves the chosen sounds alone ----------------

    [Fact]
    public void The_theme_generator_keeps_the_game_theme_s_sound_entries_and_audio_table()
    {
        Directory.CreateDirectory(Path.Combine(_theme.Themes, UiPack.Theme));
        var entry = "{ \"file\": \"audio/music/map/plaza.ogg\", \"loop\": true }";
        File.WriteAllText(Path.Combine(_theme.Themes, UiPack.Theme, "asset-manifest.json"),
            $"{{ \"ui.old\": {{ \"file\": \"x.png\" }}, \"music.map.plaza\": {entry}, \"audio\": {{ \"defaults\": {{}}, \"events\": {{}} }} }}");

        var generated = UiPack.Generate(themesDir: _theme.Themes);
        var manifest = JsonNode.Parse(generated[UiPack.Theme + "/asset-manifest.json"])!.AsObject();

        manifest["music.map.plaza"]!.ToJsonString().ShouldBe(JsonNode.Parse(entry)!.ToJsonString());
        manifest.ContainsKey("ui.old").ShouldBeFalse("the generator's own entries are written fresh");
        manifest.Select(p => p.Key).Last().ShouldBe("audio");
        var keys = manifest.Select(p => p.Key).Where(k => k != "audio").ToList();
        keys.ShouldBe(keys.OrderBy(k => k, StringComparer.Ordinal).ToList(), customMessage: "the manifest stays in key order");
    }

    // ---------------- helpers ----------------

    private static IReadOnlyList<string> Problems(Workspace workspace, string key) =>
        TrackCheck.Run(workspace, new[] { "music" }).Single(r => r.Key == key).Problems;

    private string WriteFile(string name, byte[] bytes)
    {
        var path = Path.Combine(_theme.Root, name);
        Directory.CreateDirectory(_theme.Root);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    /// <summary>A stereo chord that repeats exactly at its end, as a seamless loop does.</summary>
    private static Pcm Tone(double seconds, int rate, float amplitude)
    {
        var frames = (int)Math.Round(seconds * rate);
        var left = new float[frames];
        var right = new float[frames];
        for (var n = 0; n < frames; n++)
        {
            var t = (double)n / rate;
            left[n] = amplitude * (float)(Math.Sin(2 * Math.PI * 220 * t) + 0.5 * Math.Sin(2 * Math.PI * 330 * t));
            right[n] = amplitude * (float)(Math.Sin(2 * Math.PI * 277 * t) + 0.5 * Math.Sin(2 * Math.PI * 440 * t));
        }
        return new Pcm(rate, new[] { left, right });
    }

    /// <summary>A 16-bit stereo WAV file of <see cref="Tone"/>.</summary>
    private string Wav(double seconds, int rate, float amplitude)
    {
        var tone = Tone(seconds, rate, amplitude);
        using var stream = new MemoryStream();
        using (var w = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true))
        {
            var data = tone.Length * 2 * 2;
            w.Write("RIFF"u8); w.Write(36 + data); w.Write("WAVE"u8);
            w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(rate); w.Write(rate * 4); w.Write((short)4); w.Write((short)16);
            w.Write("data"u8); w.Write(data);
            for (var n = 0; n < tone.Length; n++)
                foreach (var channel in tone.Channels) w.Write((short)Math.Clamp(channel[n] * 32767f, -32768f, 32767f));
        }
        return WriteFile($"loop-{Guid.NewGuid():N}.wav", stream.ToArray());
    }
}
