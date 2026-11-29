using System.Net;
using System.Text;
using Game.Content.Themes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Game.SoundGen;

/// <summary>
/// The page the owner listens on: every key with its prompt, what the theme plays now and every take, each with a player and its licence record, and the
/// command that keeps a take. It changes nothing. Written as a file, or served on this PC's loopback address only.
/// </summary>
public static class Review
{
    /// <summary>The page; <paramref name="link"/> turns an audio file's full path into the address its player loads.</summary>
    public static string Page(Workspace workspace, Func<string, string> link)
    {
        var records = AudioLicences.Load(workspace.ThemeDir).ToDictionary(r => r.File, StringComparer.Ordinal);
        var html = new StringBuilder("""
            <!doctype html>
            <html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
            <title>Sound review</title>
            <style>
            body { font: 14px/1.45 system-ui, sans-serif; margin: 0 auto; max-width: 1000px; padding: 16px; background: #fbfaf7; color: #222; }
            section { background: #fff; border: 1px solid #ddd8cc; border-radius: 8px; padding: 10px 14px; margin: 10px 0; }
            h1 { font-size: 20px; } h2 { font-size: 15px; margin: 0; font-family: ui-monospace, monospace; }
            .meta, .record { color: #666; font-size: 12px; } .prompt { margin: 4px 0 8px; }
            .take { display: flex; gap: 12px; align-items: flex-start; border-top: 1px solid #eee; padding: 8px 0; flex-wrap: wrap; }
            .take > div { flex: 1 1 400px; } audio { height: 34px; width: 280px; } code { background: #f1eee6; padding: 1px 5px; border-radius: 4px; user-select: all; }
            .now { font-weight: 600; } .unconfirmed { color: #a23b00; }
            @media (prefers-color-scheme: dark) { body { background: #1c1b19; color: #eee; } section { background: #262522; border-color: #3d3b36; } .meta, .record { color: #aaa; } code { background: #34322d; } .take { border-color: #38362f; } .unconfirmed { color: #ffab70; } }
            </style></head><body>

            """);
        var keys = workspace.Sheet.Sounds.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
        html.Append($"<h1>Sound review: theme <code>{E(workspace.Theme)}</code></h1>\n");
        html.Append($"<p class=\"meta\">{keys.Count} keys. Theme audio: {workspace.AudioBytes() / 1024.0:0.0} KB of {workspace.Sheet.Format.ThemeBudgetKb} KB. "
            + "Check each service's licence before publishing.</p>\n");
        foreach (var key in keys)
        {
            var sound = workspace.Sheet.Sound(key);
            var target = workspace.Sheet.Target(key);
            html.Append($"<section id=\"{E(key)}\">\n<h2>{E(key)}</h2>\n");
            html.Append($"<div class=\"meta\">{E(sound.Kind)}, {sound.Seconds:0.##} s{(sound.Loop ? ", loops" : "")}, {target.LoudnessLufs:0.#} LUFS, at most {workspace.Sheet.MaxBytes(key) / 1024} KB</div>\n");
            html.Append($"<p class=\"prompt\">{E(sound.Prompt.Trim())}</p>\n");

            var now = workspace.ManifestFiles(key);
            if (now.Count == 0) html.Append("<div class=\"take\"><div class=\"now\">The theme's manifest does not list this key.</div></div>\n");
            foreach (var file in now.Distinct())
            {
                var path = Path.Combine(workspace.ThemeDir, file.Replace('/', Path.DirectorySeparatorChar));
                Row(html, File.Exists(path) ? link(path) : null, $"<span class=\"now\">In the theme: {E(file)}</span>", records.GetValueOrDefault(file), sound.Loop);
            }
            foreach (var take in workspace.Takes(key))
            {
                var command = $"dotnet run --project tools/soundgen -- choose --theme {workspace.Theme} --key {key} --take {take.Id}";
                Row(html, link(take.Path),
                    $"Take <strong>{E(take.Id)}</strong>: {take.Seconds:0.00} s, {(take.Channels == 1 ? "mono" : "stereo")}, {take.Lufs:0.0} LUFS, peak {take.PeakDb:0.0} dBFS, {take.Bytes / 1024.0:0.0} KB<br><code>{E(command)}</code>",
                    take.Record, sound.Loop);
            }
            html.Append("</section>\n");
        }
        return html.Append("</body></html>\n").ToString();
    }

    private static void Row(StringBuilder html, string? address, string title, AudioRecord? record, bool loop)
    {
        html.Append("<div class=\"take\">");
        html.Append(address is null ? "<span>(the file is missing)</span>" : $"<audio controls preload=\"none\"{(loop ? " loop" : "")} src=\"{E(address)}\"></audio>");
        html.Append($"<div>{title}<div class=\"record\">");
        if (record is null) html.Append("<span class=\"unconfirmed\">No licence record.</span>");
        else
            html.Append($"{E(record.Backend)} · {E(record.Service)} · version {E(record.Version)} · {E(record.Date)}<br>Prompt: {E(record.Prompt)}<br>Licence: {E(record.Licence)}<br>"
                + (record.CommercialUseConfirmed ? "Commercial use: confirmed." : "<span class=\"unconfirmed\">Commercial use: NOT confirmed.</span>"));
        html.Append("</div></div></div>\n");
    }

    private static string E(string text) => WebUtility.HtmlEncode(text);

    /// <summary>Writes <c>review.html</c> into the takes folder, with links that work when the file is opened from disk.</summary>
    public static string Write(Workspace workspace)
    {
        Directory.CreateDirectory(workspace.TakesDir);
        var path = Path.Combine(workspace.TakesDir, "review.html");
        File.WriteAllText(path, Page(workspace, file => string.Join("/", Path.GetRelativePath(workspace.TakesDir, file).Split(Path.DirectorySeparatorChar).Select(Uri.EscapeDataString))));
        return path;
    }

    /// <summary>
    /// A server for the page, bound to 127.0.0.1. It answers only requests addressed to a loopback name (so another site cannot reach it through a name it
    /// points here), and serves only the audio files the page lists, by number. Start it with <c>RunAsync</c> or <c>StartAsync</c>.
    /// </summary>
    public static WebApplication Server(Workspace workspace, int port)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, port));
        var app = builder.Build();
        var files = new List<string>();
        var gate = new object();
        app.Use(async (context, next) =>
        {
            if (context.Request.Host.Host is not ("127.0.0.1" or "localhost")) context.Response.StatusCode = StatusCodes.Status403Forbidden;
            else await next(context);
        });
        app.MapGet("/", () =>
        {
            lock (gate)
                return Results.Content(Page(workspace, file =>
                {
                    var at = files.IndexOf(file);
                    if (at < 0) { files.Add(file); at = files.Count - 1; }
                    return "/audio/" + at;
                }), "text/html; charset=utf-8");
        });
        app.MapGet("/audio/{number:int}", (int number) =>
        {
            string? file;
            lock (gate) file = number >= 0 && number < files.Count ? files[number] : null;
            return file is null || !File.Exists(file) ? Results.NotFound() : Results.File(File.ReadAllBytes(file), "audio/ogg", enableRangeProcessing: true);
        });
        return app;
    }
}
