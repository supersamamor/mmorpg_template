using System.Buffers.Binary;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Game.Content.Loading;
using Game.Content.Themes;
using Game.Content.Validation;
using Game.SoundGen;
using Game.ThemeGen;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Game.Tests.Tools;

/// <summary>A copy of the default theme's manifest and audio folder, with the takes folder beside it.</summary>
public sealed class SoundTheme : IDisposable
{
    public SoundTheme()
    {
        Themes = Path.Combine(Root, "themes");
        Out = Path.Combine(Root, "soundgen-out");
        var source = Path.Combine(RepoRoot, "themes", "default");
        Directory.CreateDirectory(Path.Combine(Themes, "default", "audio"));
        foreach (var name in new[] { "asset-manifest.json", "palette.json", "audio/sounds.yaml", "audio/licences.json", "audio/silence.ogg" })
            File.Copy(Path.Combine(source, name), Path.Combine(Themes, "default", name));
    }

    public static string RepoRoot { get; } = Game.Tests.World.TestGrids.RepoRoot();

    public string Root { get; } = Path.Combine(Path.GetTempPath(), "soundgen-" + Guid.NewGuid().ToString("N"));
    public string Themes { get; }
    public string Out { get; }
    public string Theme => Path.Combine(Themes, "default");

    public Workspace Workspace() => new(Themes, "default", Out);

    public JsonObject Manifest() => JsonNode.Parse(File.ReadAllText(Path.Combine(Theme, "asset-manifest.json")))!.AsObject();

    /// <summary>Every file under the test's folder, as text, for "the key is nowhere" checks.</summary>
    public IEnumerable<(string Path, string Text)> AllFiles() =>
        Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories).Select(f => (f, Encoding.Latin1.GetString(File.ReadAllBytes(f))));

    public void Dispose()
    {
        try { Directory.Delete(Root, true); } catch (IOException) { }
    }
}

/// <summary>What an Ogg Vorbis file's headers say.</summary>
internal sealed record OggFacts(int Channels, int SampleRate, long Frames, int Pages)
{
    /// <summary>Walks every page, checking its capture pattern and checksum.</summary>
    public static OggFacts Read(byte[] bytes)
    {
        int channels = 0, rate = 0, pages = 0;
        long frames = 0;
        var at = 0;
        while (at < bytes.Length)
        {
            Encoding.ASCII.GetString(bytes, at, 4).ShouldBe("OggS");
            var segments = bytes[at + 26];
            var body = 0;
            for (var i = 0; i < segments; i++) body += bytes[at + 27 + i];
            var length = 27 + segments + body;
            var page = bytes.AsSpan(at, length).ToArray();
            var stated = BinaryPrimitives.ReadUInt32LittleEndian(page.AsSpan(22));
            page.AsSpan(22, 4).Clear();
            Crc(page).ShouldBe(stated);
            if (pages == 0)
            {
                var data = at + 27 + segments;
                Encoding.ASCII.GetString(bytes, data + 1, 6).ShouldBe("vorbis");
                channels = bytes[data + 11];
                rate = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(data + 12));
            }
            frames = BinaryPrimitives.ReadInt64LittleEndian(page.AsSpan(6));
            pages++;
            at += length;
        }
        return new OggFacts(channels, rate, frames, pages);
    }

    private static uint Crc(byte[] data)
    {
        var crc = 0u;
        foreach (var b in data)
        {
            crc ^= (uint)b << 24;
            for (var k = 0; k < 8; k++) crc = (crc & 0x80000000u) != 0 ? (crc << 1) ^ 0x04C11DB7u : crc << 1;
        }
        return crc;
    }
}

public class SoundSheetTests
{
    private static Sheet DefaultSheet() => Sheet.Load(Path.Combine(SoundTheme.RepoRoot, "themes", "default", "audio", "sounds.yaml"));

    [Fact]
    public void The_sheet_covers_exactly_the_audio_keys_the_manifest_and_content_use()
    {
        var boot = ContentBoot.Check(Path.Combine(SoundTheme.RepoRoot, "content"), "default");
        var content = ThemeCheck.KeysContentUses(boot.Database!).Where(AudioManifest.IsSoundKey).ToList();
        var manifest = AudioManifest.Load(AssetManifest.PathFor(Path.Combine(SoundTheme.RepoRoot, "themes"), "default"));
        var used = content.Concat(manifest.Sounds.Select(s => s.Key)).Concat(manifest.Defaults.Select(d => d.Value)).Concat(manifest.Events.Select(e => e.Value));

        content.ShouldNotBeEmpty();
        DefaultSheet().Sounds.Keys.ShouldBe(used.Distinct(), ignoreOrder: true);
    }

    [Fact]
    public void Every_prompt_describes_a_sound_and_compares_it_with_nothing()
    {
        foreach (var (key, sound) in DefaultSheet().Sounds)
        {
            sound.Prompt.Length.ShouldBeGreaterThan(30, key);
            Regex.IsMatch(sound.Prompt, @"\b(like|style of|inspired|Ragnarok)\b", RegexOptions.IgnoreCase).ShouldBeFalse(key + ": " + sound.Prompt);
        }
    }

    [Fact]
    public void Map_sounds_loop_and_the_sheet_s_budgets_fit_the_theme_s()
    {
        var sheet = DefaultSheet();
        foreach (var (key, sound) in sheet.Sounds)
            sound.Loop.ShouldBe(sound.Kind is "music" or "ambience", key);
        sheet.Sounds.Keys.Sum(k => (long)sheet.MaxBytes(k)).ShouldBeLessThanOrEqualTo(sheet.Format.ThemeBudgetKb * 1024L);
    }

    [Theory]
    [InlineData("kind: ui", "kind: noise", "is not in 'kinds'")]
    [InlineData("seconds: 0.12", "seconds: 0", "seconds")]
    [InlineData("sfx.ui.tap:", "model.ui.tap:", "is not a sound key")]
    public void A_wrong_sheet_is_refused_with_the_reason(string from, string to, string reason)
    {
        using var theme = new SoundTheme();
        var path = Path.Combine(theme.Theme, "audio", "sounds.yaml");
        var text = File.ReadAllText(path).ReplaceLineEndings("\n");
        var at = text.IndexOf(from, StringComparison.Ordinal);
        File.WriteAllText(path, text[..at] + to + text[(at + from.Length)..]);

        Should.Throw<SoundGenException>(() => theme.Workspace()).Message.ShouldContain(reason);
    }
}

public class SoundPostProcessTests
{
    private const int Rate = 44100;

    private static Pcm Tone(double seconds, double amplitude, double hertz = 997, double lead = 0, double tail = 0, int rate = Rate, int channels = 1)
    {
        var length = (int)((lead + seconds + tail) * rate);
        var samples = new float[length];
        for (var n = (int)(lead * rate); n < (int)((lead + seconds) * rate); n++) samples[n] = (float)(amplitude * Math.Sin(2 * Math.PI * hertz * n / rate));
        return new Pcm(rate, Enumerable.Range(0, channels).Select(_ => (float[])samples.Clone()).ToArray());
    }

    private static ProcessTarget Target(double seconds, bool loop = false, double lufs = -16, int channels = 1) => new(Rate, channels, seconds, loop, lufs, -1.5, -50, 0.5);

    [Fact]
    public void The_meter_reads_a_full_scale_997_hertz_tone_as_the_standard_says() =>
        Loudness.Integrated(Tone(3, 1.0)).ShouldBe(-3.01, 0.05); // ITU-R BS.1770: a 0 dBFS 997 Hz sine in one channel reads -3.01 LKFS

    [Theory]
    [InlineData(0.002, -16)]
    [InlineData(0.9, -16)]
    [InlineData(0.1, -26)]
    public void A_quiet_or_loud_source_comes_out_at_the_target_loudness_under_the_ceiling(double amplitude, double lufs)
    {
        var done = PostProcess.Run(Tone(1, amplitude), Target(1.5, lufs: lufs));

        Loudness.Integrated(done.Audio).ShouldBe(lufs, PostProcess.LoudnessTolerance);
        done.Audio.Peak().ShouldBeLessThanOrEqualTo((float)Math.Pow(10, -1.5 / 20) + 1e-4f);
    }

    [Fact]
    public void A_peaky_source_is_limited_under_the_ceiling()
    {
        var source = Tone(1, 0.05);
        for (var n = 1000; n < source.Length; n += 4410) source.Channels[0][n] = 0.9f;

        var done = PostProcess.Run(source, Target(1.5));

        done.Audio.Peak().ShouldBeLessThanOrEqualTo((float)Math.Pow(10, -1.5 / 20) + 1e-4f);
        done.Lufs.ShouldBe(-16, 1.0);
    }

    [Fact]
    public void Silence_is_trimmed_and_the_ends_are_faded()
    {
        var done = PostProcess.Run(Tone(0.4, 0.5, lead: 0.7, tail: 1.2), Target(2));

        done.Audio.Seconds.ShouldBeInRange(0.4, 0.45);
        done.Audio.Channels[0][0].ShouldBe(0f);
        Math.Abs(done.Audio.Channels[0][^1]).ShouldBeLessThan(0.001f);
    }

    [Fact]
    public void A_long_one_shot_is_cut_to_the_target_length() =>
        PostProcess.Run(Tone(3, 0.5), Target(1)).Audio.Length.ShouldBe(Rate);

    [Fact]
    public void A_loop_has_the_target_length_and_no_step_at_the_seam()
    {
        // 220.37 Hz does not complete a whole number of cycles in the loop, so a plain cut would click.
        var source = Tone(3.6, 0.5, hertz: 220.37);
        var step = 2 * Math.PI * 220.37 / Rate;

        var done = PostProcess.Run(source, Target(3, loop: true));

        done.Audio.Length.ShouldBe(3 * Rate);
        var samples = done.Audio.Channels[0];
        var amplitude = done.Audio.Peak();
        var seam = Math.Abs(samples[0] - samples[^1]);
        var cut = Math.Abs(source.Channels[0][0] - source.Channels[0][3 * Rate - 1]) / 0.5 * amplitude;
        seam.ShouldBeLessThanOrEqualTo((float)(amplitude * step * 1.5));
        cut.ShouldBeGreaterThan(seam * 3, "the test's source must click without the fade");
    }

    [Fact]
    public void The_result_is_at_the_sheet_s_rate_with_no_more_channels_than_its_kind_allows()
    {
        var done = PostProcess.Run(Tone(1, 0.5, hertz: 1000, rate: 16000, channels: 2), Target(2));

        done.Audio.SampleRate.ShouldBe(Rate);
        done.Audio.Channels.Length.ShouldBe(1);
        done.Audio.Seconds.ShouldBe(1, 0.05);
        // The tone survives resampling: it still crosses zero 2000 times a second.
        var crossings = done.Audio.Channels[0].Zip(done.Audio.Channels[0].Skip(1)).Count(p => p.First < 0 != p.Second < 0);
        (crossings / done.Audio.Seconds).ShouldBe(2000, 40);
        PostProcess.Run(Tone(1, 0.5), Target(2, channels: 2)).Audio.Channels.Length.ShouldBe(1, "a mono source stays mono");
    }

    [Fact]
    public void A_silent_source_is_refused() =>
        Should.Throw<SoundGenException>(() => PostProcess.Run(Tone(1, 0), Target(1))).Message.ShouldContain("silent");

    // The encoder's sound was compared with its input through Godot 4.7.2's decoder (the client's) and Chromium's when it was written (ADR-002 row 543);
    // there is no Vorbis decoder in .NET, so these check the container, the format, the length and the size budget.
    [Theory]
    [InlineData(1, 300)]
    [InlineData(2, 900)]
    [InlineData(1, 512 * 7)]
    [InlineData(2, 100_000)]
    public void The_encoder_writes_ogg_vorbis_of_the_exact_length(int channels, int frames)
    {
        var audio = Tone(frames / (double)Rate, 0.5, channels: channels).Slice(0, frames - 1);

        var facts = OggFacts.Read(VorbisEncoder.Encode(audio, 512 * 1024, loop: false));

        (facts.Channels, facts.SampleRate, facts.Frames).ShouldBe((channels, Rate, (long)audio.Length));
    }

    [Fact]
    public void The_encoder_lowers_quality_to_fit_the_budget_and_refuses_what_cannot_fit()
    {
        var random = new Random(3);
        var noise = new Pcm(Rate, new[] { Enumerable.Range(0, Rate * 3).Select(_ => (float)(random.NextDouble() - 0.5)).ToArray() });
        var free = VorbisEncoder.Encode(noise, 1024 * 1024, loop: false);

        var fitted = VorbisEncoder.Encode(noise, free.Length * 3 / 4, loop: false);

        fitted.Length.ShouldBeLessThanOrEqualTo(free.Length * 3 / 4);
        VorbisEncoder.Encode(noise, 1024 * 1024, loop: false).ShouldBe(free, "the same input gives the same file");
        Should.Throw<SoundGenException>(() => VorbisEncoder.Encode(noise, 4096, loop: false)).Message.ShouldContain("budget");
    }
}

public class SoundPipelineTests : IDisposable
{
    private static readonly DateTime Today = new(2026, 3, 4);
    private readonly SoundTheme _theme = new();

    public void Dispose() => _theme.Dispose();

    private List<ValidationIssue> AudioFindings()
    {
        var boot = ContentBoot.Check(Path.Combine(SoundTheme.RepoRoot, "content"), "default");
        return ThemeCheck.Check(boot.Database!, _theme.Themes, "default")
            .Where(i => i.Code is ValidationCodes.ThemeAudioLicence or ValidationCodes.WarnAudioLicence).ToList();
    }

    [Fact]
    public void The_placeholder_back_end_makes_every_key_to_the_sheet_s_targets()
    {
        var workspace = _theme.Workspace();
        var log = new List<string>();

        workspace.Generate(new PlaceholderBackend(), workspace.Sheet.Sounds.Keys.ToList(), 1, Today, log.Add).ShouldBe(0, string.Join("\n", log));

        foreach (var key in workspace.Sheet.Sounds.Keys)
        {
            var take = workspace.Takes(key).ShouldHaveSingleItem();
            var target = workspace.Sheet.Target(key);
            var bytes = File.ReadAllBytes(take.Path);
            var facts = OggFacts.Read(bytes);
            bytes.Length.ShouldBeLessThanOrEqualTo(workspace.Sheet.MaxBytes(key), key);
            facts.SampleRate.ShouldBe(target.SampleRate, key);
            facts.Channels.ShouldBeInRange(1, target.MaxChannels, key);
            var seconds = facts.Frames / (double)facts.SampleRate;
            if (target.Loop) seconds.ShouldBe(target.Seconds, 0.001, key);
            else seconds.ShouldBeInRange(target.Seconds * 0.5, target.Seconds + 0.001, key);
            take.Lufs.ShouldBe(target.LoudnessLufs, 1.0, key);
            take.PeakDb.ShouldBeLessThanOrEqualTo(target.PeakDb + 0.01, key);
            take.Record.Prompt.ShouldBe(workspace.Sheet.Sound(key).Prompt.Trim(), key);
            take.Record.Date.ShouldBe("2026-03-04", key);
            AudioLicences.Missing(take.Record).ShouldBeEmpty(key);
        }
        // Takes wait outside the theme: nothing in it changed.
        Directory.GetFiles(Path.Combine(_theme.Theme, "audio"), "*.ogg", SearchOption.AllDirectories).ShouldHaveSingleItem();
    }

    [Fact]
    public void Choosing_takes_records_them_points_the_manifest_at_them_and_themegen_leaves_them_alone()
    {
        var workspace = _theme.Workspace();
        workspace.Generate(new PlaceholderBackend(), new[] { "sfx.ui.tap", "ambience.map.starter_meadow" }, 1, Today, _ => { });
        workspace.Generate(new PlaceholderBackend(), new[] { "sfx.ui.tap" }, 2, Today, _ => { });
        workspace.Takes("sfx.ui.tap").Select(t => t.Id).ShouldBe(new[] { "placeholder-1", "placeholder-2", "placeholder-3" });

        workspace.Choose("sfx.ui.tap", new[] { "placeholder-1", "placeholder-3" }, null);
        workspace.Choose("ambience.map.starter_meadow", new[] { "placeholder-1" }, null);

        var manifest = _theme.Manifest();
        manifest["sfx.ui.tap"]!["files"]!.AsArray().Select(f => f!.GetValue<string>()).ShouldBe(new[] { "audio/sfx/ui/tap_1.ogg", "audio/sfx/ui/tap_2.ogg" });
        manifest["sfx.ui.tap"]!.AsObject().ContainsKey("file").ShouldBeFalse();
        manifest["ambience.map.starter_meadow"]!["file"]!.GetValue<string>().ShouldBe("audio/ambience/map/starter_meadow.ogg");
        manifest["ambience.map.starter_meadow"]!["loop"]!.GetValue<bool>().ShouldBeTrue();
        AudioLicences.Load(_theme.Theme).Select(r => r.File).ShouldBe(
            new[] { "audio/ambience/map/starter_meadow.ogg", "audio/sfx/ui/tap_1.ogg", "audio/sfx/ui/tap_2.ogg", "audio/silence.ogg" });
        AudioFindings().ShouldBeEmpty();

        workspace.Choose("sfx.ui.tap", new[] { "placeholder-2" }, null);

        _theme.Manifest()["sfx.ui.tap"]!["file"]!.GetValue<string>().ShouldBe("audio/sfx/ui/tap.ogg");
        File.Exists(Path.Combine(_theme.Theme, "audio", "sfx", "ui", "tap_1.ogg")).ShouldBeFalse();
        File.Exists(Path.Combine(_theme.Theme, "audio", "silence.ogg")).ShouldBeTrue("other keys still play it");
        AudioLicences.Load(_theme.Theme).Count.ShouldBe(3);
        AudioFindings().ShouldBeEmpty();

        var generated = Pack.Generate(_theme.Themes, Path.Combine(SoundTheme.RepoRoot, "content"));
        generated["default/asset-manifest.json"].ShouldBe(File.ReadAllBytes(Path.Combine(_theme.Theme, "asset-manifest.json")));
        generated.ShouldContainKey("default/audio/silence.ogg");
    }

    [Fact]
    public void An_unknown_take_or_a_theme_over_its_audio_budget_is_refused_and_changes_nothing()
    {
        var workspace = _theme.Workspace();
        workspace.Generate(new PlaceholderBackend(), new[] { "sfx.ui.tap" }, 1, Today, _ => { });
        var before = File.ReadAllBytes(Path.Combine(_theme.Theme, "asset-manifest.json"));

        Should.Throw<SoundGenException>(() => workspace.Choose("sfx.ui.tap", new[] { "placeholder-9" }, null)).Message.ShouldContain("placeholder-1");
        workspace.Sheet.Format.ThemeBudgetKb = 1;
        Should.Throw<SoundGenException>(() => workspace.Choose("sfx.ui.tap", new[] { "placeholder-1" }, null)).Message.ShouldContain("budget");

        File.ReadAllBytes(Path.Combine(_theme.Theme, "asset-manifest.json")).ShouldBe(before);
    }

    [Fact]
    public void A_sound_from_a_service_is_unconfirmed_until_the_owner_says_what_they_checked()
    {
        var workspace = _theme.Workspace();
        workspace.Generate(new FakeBackend(), new[] { "sfx.skill.heal" }, 1, Today, _ => { });

        workspace.Choose("sfx.skill.heal", new[] { "fake-1" }, null);
        var warning = AudioFindings().ShouldHaveSingleItem();
        warning.Severity.ShouldBe(ValidationSeverity.Warning);
        warning.Message.ShouldContain("audio/sfx/skill/heal.ogg");

        workspace.Choose("sfx.skill.heal", new[] { "fake-1" }, "Pro plan terms read on 2026-03-04");
        AudioFindings().ShouldBeEmpty();
        var record = AudioLicences.Load(_theme.Theme).Single(r => r.File == "audio/sfx/skill/heal.ogg");
        record.CommercialUseConfirmed.ShouldBeTrue();
        record.Licence.ShouldContain("Fake terms");
        record.Licence.ShouldContain("Pro plan terms read on 2026-03-04");
    }

    private sealed class FakeBackend : ISoundBackend
    {
        public string Name => "fake";
        public bool MakesMusic => false;
        public SoundSource Prepare() => new("fake", "A test service", "7", "Fake terms");
        public IEnumerable<(SoundRequest Request, Pcm Audio)> Generate(IReadOnlyList<SoundRequest> requests) =>
            new PlaceholderBackend().Generate(requests);
    }

    // ---------------- the licence check ----------------

    [Fact]
    public void The_shipped_theme_has_a_record_for_every_audio_file() => AudioFindings().ShouldBeEmpty();

    [Fact]
    public void An_audio_file_without_a_record_fails_the_check_whether_or_not_the_manifest_names_it()
    {
        File.Copy(Path.Combine(_theme.Theme, "audio", "silence.ogg"), Path.Combine(_theme.Theme, "audio", "extra.ogg"));
        File.WriteAllText(Path.Combine(_theme.Theme, "loose.WAV"), "x");

        var issues = AudioFindings();

        issues.Select(i => i.Path).ShouldBe(new[] { "audio/extra.ogg", "loose.WAV" }, ignoreOrder: true);
        issues.ShouldAllBe(i => i.Severity == ValidationSeverity.Error && i.Message.Contains("no licence record"));
    }

    [Fact]
    public void A_theme_with_audio_and_no_record_file_fails()
    {
        File.Delete(Path.Combine(_theme.Theme, "audio", "licences.json"));

        var issue = AudioFindings().ShouldHaveSingleItem();
        issue.Severity.ShouldBe(ValidationSeverity.Error);
        issue.File.ShouldBe("themes/default/audio/licences.json");
        issue.Path.ShouldBe("audio/silence.ogg");
    }

    [Theory]
    [InlineData("\"licence\":\"Written", "\"licence\":\"\",\"was\":\"Written", "cannot be read")]
    [InlineData("\"service\":\"tools/themegen Media.SilentOgg\"", "\"service\":\" \"", "leaves service empty")]
    [InlineData("\"sha256\":\"46", "\"sha256\":\"00", "SHA-256 differs")]
    [InlineData("\"version\": 1", "\"version\": 2", "cannot be read")]
    public void A_record_that_is_incomplete_wrong_or_unreadable_fails(string from, string to, string reason)
    {
        var path = Path.Combine(_theme.Theme, "audio", "licences.json");
        var text = File.ReadAllText(path);
        text.ShouldContain(from);
        File.WriteAllText(path, text.Replace(from, to));

        var issue = AudioFindings().ShouldHaveSingleItem();
        issue.Severity.ShouldBe(ValidationSeverity.Error);
        issue.Message.ShouldContain(reason);
    }

    // ---------------- the review page ----------------

    [Fact]
    public async Task The_review_page_lists_every_key_with_players_and_records_and_is_served_on_loopback_only()
    {
        var workspace = _theme.Workspace();
        workspace.Generate(new PlaceholderBackend(), new[] { "sfx.ui.tap" }, 2, Today, _ => { });

        var written = File.ReadAllText(Review.Write(workspace));
        foreach (var key in workspace.Sheet.Sounds.Keys) written.ShouldContain($"<section id=\"{key}\">");
        written.ShouldContain("src=\"sfx.ui.tap/placeholder-2.ogg\"");
        written.ShouldContain("src=\"../../themes/default/audio/silence.ogg\"");
        written.ShouldContain("choose --theme default --key sfx.ui.tap --take placeholder-2");

        await using var app = Review.Server(workspace, 0);
        await app.StartAsync();
        var address = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.ShouldHaveSingleItem());
        address.Host.ShouldBe("127.0.0.1");
        using var client = new HttpClient { BaseAddress = address };
        var page = await client.GetStringAsync("/");
        page.ShouldContain("Take <strong>placeholder-1</strong>");
        var audio = Regex.Match(page, "src=\"(/audio/[0-9]+)\"").Groups[1].Value;
        (await client.GetByteArrayAsync(audio)).AsSpan(0, 4).ToArray().ShouldBe("OggS"u8.ToArray());
        (await client.GetAsync("/audio/999")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        using var foreign = new HttpRequestMessage(HttpMethod.Get, "/") { Headers = { Host = "sounds.example.com" } };
        (await client.SendAsync(foreign)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        await app.StopAsync();
    }
}

public class SoundBackendTests : IDisposable
{
    private const string Secret = "sk_test_0123456789abcdefNOTAREALKEY";
    private readonly SoundTheme _theme = new();
    private readonly List<string> _log = new();

    public void Dispose() => _theme.Dispose();

    private Task<int> Run(ElevenLabsBackend? hosted, IProcessRunner? runner, params string[] args) =>
        Cli.Run(args.Concat(new[] { "--themes", _theme.Themes, "--out", _theme.Out }).ToArray(), _log.Add, runner, hosted);

    private string Log => string.Join("\n", _log);

    private sealed class FakeHttp : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _answer;
        public List<(Uri Address, string Headers, string Body)> Sent { get; } = new();

        public FakeHttp(Func<HttpRequestMessage, HttpResponseMessage> answer) => _answer = answer;

        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Sent.Add((request.RequestUri!, request.Headers.ToString(), request.Content!.ReadAsStringAsync(cancellationToken).Result));
            return _answer(request);
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(Send(request, cancellationToken));
    }

    private static ElevenLabsBackend Hosted(string? key, HttpMessageHandler handler) =>
        new(name => name == "ELEVENLABS_API_KEY" ? key : null, () => handler);

    private static FakeHttp NoNetwork() => new(_ => throw new InvalidOperationException("nothing may be sent"));

    private void SecretIsNowhere()
    {
        Log.ShouldNotContain(Secret, Case.Insensitive);
        foreach (var (path, text) in _theme.AllFiles()) text.Contains(Secret, StringComparison.OrdinalIgnoreCase).ShouldBeFalse(path);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task The_hosted_back_end_refuses_to_run_without_its_key(string? key)
    {
        var http = NoNetwork();

        (await Run(Hosted(key, http), null, "generate", "--backend", "elevenlabs", "--key", "sfx.ui.tap")).ShouldBe(2);

        Log.ShouldContain("ELEVENLABS_API_KEY is not set");
        http.Sent.ShouldBeEmpty();
        Directory.Exists(_theme.Out).ShouldBeFalse();
    }

    [Fact]
    public async Task A_key_a_header_would_quote_in_its_error_is_refused_without_showing_it()
    {
        var http = NoNetwork();

        (await Run(Hosted(Secret + "\nsecond line", http), null, "generate", "--backend", "elevenlabs", "--key", "sfx.ui.tap")).ShouldBe(2);

        http.Sent.ShouldBeEmpty();
        SecretIsNowhere();
    }

    [Fact]
    public async Task The_key_goes_in_one_header_to_the_fixed_https_address_and_into_no_file_or_line()
    {
        var pcm = new byte[24000 * 2];
        for (var n = 0; n < 24000; n++) BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(n * 2), (short)(8000 * Math.Sin(n * 0.2)));
        var http = new FakeHttp(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(pcm) });

        (await Run(Hosted(Secret, http), null, "generate", "--backend", "elevenlabs", "--key", "sfx.ui.tap")).ShouldBe(0, Log);
        (await Run(null, null, "choose", "--key", "sfx.ui.tap", "--take", "elevenlabs-1")).ShouldBe(0, Log);
        (await Run(null, null, "review")).ShouldBe(0, Log);

        var sent = http.Sent.ShouldHaveSingleItem();
        sent.Address.ToString().ShouldBe("https://api.elevenlabs.io/v1/sound-generation?output_format=pcm_24000");
        sent.Headers.ShouldContain("xi-api-key: " + Secret);
        sent.Body.ShouldNotContain(Secret);
        sent.Body.ShouldContain("\"duration_seconds\":0.5"); // the API's shortest; the sheet's 0.12 s is cut afterwards
        AudioLicences.Load(_theme.Theme).ShouldContain(r => r.Backend == "elevenlabs" && !r.CommercialUseConfirmed);
        SecretIsNowhere();
    }

    [Theory]
    [InlineData("answer")]
    [InlineData("long answer")]
    [InlineData("exception")]
    public async Task An_error_that_quotes_the_key_is_reported_without_it(string how)
    {
        var http = new FakeHttp(_ => how == "exception"
            ? throw new HttpRequestException("connection failed with header " + Secret)
            : new HttpResponseMessage(HttpStatusCode.Unauthorized)
            {
                ReasonPhrase = "bad key " + Secret,
                Content = new StringContent((how == "long answer" ? new string('x', 395) : "") + "{\"detail\":\"invalid api key " + Secret.ToUpperInvariant() + "\"}"),
            });
        var backend = Hosted(Secret, http);
        backend.Prepare();

        var thrown = Should.Throw<SoundGenException>(() => backend.Generate(new[] { new SoundRequest("sfx.ui.tap", "ui", "a click", 1, false, 1, 44100) }).ToList());

        thrown.ToString().ShouldNotContain(Secret[..8], Case.Insensitive);
        (await Run(Hosted(Secret, http), null, "generate", "--backend", "elevenlabs", "--key", "sfx.ui.tap")).ShouldBe(2);
        SecretIsNowhere();
    }

    [Fact]
    public async Task A_key_pasted_as_an_argument_is_not_repeated()
    {
        (await Run(null, null, "generate", "--backend", "elevenlabs", "--api-key", Secret)).ShouldBe(2);

        SecretIsNowhere();
    }

    private sealed class FakePython : IProcessRunner
    {
        private readonly string? _probe;
        public List<(string File, string[] Arguments, IReadOnlyDictionary<string, string?> Environment)> Runs { get; } = new();

        public FakePython(string? probe) => _probe = probe;

        public ProcessResult? Run(string file, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string?> environment, string? input)
        {
            Runs.Add((file, arguments.ToArray(), environment));
            if (_probe is null) return null;
            if (arguments[^1] == "probe") return new ProcessResult(0, _probe, "");
            foreach (var job in JsonNode.Parse(input!)!["jobs"]!.AsArray())
                File.WriteAllBytes(job!["output"]!.GetValue<string>(), Wav(16000, 16000));
            return new ProcessResult(0, "", "");
        }

        private static byte[] Wav(int rate, int frames)
        {
            var bytes = new MemoryStream();
            var w = new BinaryWriter(bytes);
            w.Write("RIFF"u8); w.Write(36 + frames * 2); w.Write("WAVE"u8);
            w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write("data"u8); w.Write(frames * 2);
            for (var n = 0; n < frames; n++) w.Write((short)(6000 * Math.Sin(n * 0.3)));
            w.Flush();
            return bytes.ToArray();
        }
    }

    [Theory]
    [InlineData("""{"package": null, "model": false}""", "setuptools wheel audiocraft")]
    [InlineData("""{"package": "1.3.0", "model": false}""", "AudioGen.get_pretrained('facebook/audiogen-medium')")]
    [InlineData(null, "cannot start Python")]
    public async Task Audiogen_without_its_package_model_or_python_stops_with_what_to_do_and_runs_nothing_else(string? probe, string told)
    {
        var python = new FakePython(probe);

        (await Run(null, python, "generate", "--backend", "audiogen", "--python", "C:/venv/python.exe")).ShouldBe(2);

        Log.ShouldContain(told);
        var run = python.Runs.ShouldHaveSingleItem("only the check runs");
        run.File.ShouldBe("C:/venv/python.exe");
        run.Arguments[^1].ShouldBe("probe");
        run.Arguments.ShouldNotContain("pip");
        run.Environment["HF_HUB_OFFLINE"].ShouldBe("1");
        run.Environment["TRANSFORMERS_OFFLINE"].ShouldBe("1");
        run.Environment["ELEVENLABS_API_KEY"].ShouldBeNull("the hosted key is not handed to another program");
        Directory.Exists(_theme.Out).ShouldBeFalse();
    }

    [Fact]
    public async Task With_its_package_and_model_audiogen_runs_offline_and_records_the_non_commercial_licence()
    {
        var python = new FakePython("""{"package": "1.3.0", "model": true}""");

        (await Run(null, python, "generate", "--backend", "audiogen", "--key", "sfx.monster.die.slime", "--variations", "2")).ShouldBe(0, Log);

        python.Runs.Count.ShouldBe(2);
        python.Runs.ShouldAllBe(r => r.Environment["HF_HUB_OFFLINE"] == "1");
        var takes = _theme.Workspace().Takes("sfx.monster.die.slime");
        takes.Count.ShouldBe(2);
        takes[0].Record.Version.ShouldBe("audiocraft 1.3.0");
        takes[0].Record.Licence.ShouldContain("CC-BY-NC 4.0");
        takes[0].Record.CommercialUseConfirmed.ShouldBeFalse();
    }

    [Theory]
    [InlineData("audiogen")]
    [InlineData("elevenlabs")]
    public async Task Music_is_left_out_or_refused_by_the_sound_effect_back_ends(string backend)
    {
        var python = new FakePython(null);
        var http = NoNetwork();

        (await Run(Hosted(Secret, http), python, "generate", "--backend", backend, "--key", "music.map.starter_meadow")).ShouldBe(2);

        Log.ShouldContain("not music");
        python.Runs.ShouldBeEmpty();
        http.Sent.ShouldBeEmpty();
    }

    [Fact]
    public void Nothing_in_the_tool_downloads_or_installs()
    {
        var folder = Path.Combine(SoundTheme.RepoRoot, "tools", "soundgen");
        var runner = File.ReadAllText(Path.Combine(folder, "audiogen_runner.py"));
        foreach (var word in new[] { "pip ", "urllib", "requests", "snapshot_download", "hf_hub_download", "subprocess" }) runner.ShouldNotContain(word);
        runner.ShouldContain("HF_HUB_OFFLINE");
        // The hosted API is the only thing the tool talks to.
        foreach (var file in Directory.GetFiles(folder, "*.cs").Where(f => !f.EndsWith("ElevenLabsBackend.cs", StringComparison.Ordinal)))
            Regex.IsMatch(File.ReadAllText(file), @"\b(HttpClient|WebClient|HttpWebRequest|TcpClient|Socket)\b").ShouldBeFalse(file);
    }
}
