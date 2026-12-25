using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Game.MeshGen;

/// <summary>
/// The concept image of a card: the symbol of the approved design sheet drawn alone in an SVG of its own (the sheet's shared gradients and clip paths included),
/// then rendered to a PNG by Godot's SVG rasterizer (<c>svg_to_png.gd</c>), which is already on a developer's machine. Nothing is downloaded or installed.
/// </summary>
public static class Concept
{
    /// <summary>The marker of the sheet's hidden SVG that holds every symbol and its definitions.</summary>
    private const string DefsMarker = "<svg width=\"0\" height=\"0\"";

    /// <summary>Gradients, clip paths, patterns, masks and filters, whole (self-closed or with their children).</summary>
    private static readonly System.Text.RegularExpressions.Regex PaintServers = new(
        @"<(linearGradient|radialGradient|clipPath|pattern|mask|filter)\b[^>]*?(/>|>.*?</\1>)", System.Text.RegularExpressions.RegexOptions.Singleline);

    public static string Svg(string sheetHtml, ConceptSpec spec)
    {
        var start = sheetHtml.IndexOf(DefsMarker, StringComparison.Ordinal);
        if (start < 0) throw new MeshGenException($"{spec.Sheet}: no hidden SVG of shared symbols ({DefsMarker} ...)");
        var open = sheetHtml.IndexOf('>', start) + 1;
        var close = sheetHtml.IndexOf("</svg>", open, StringComparison.Ordinal);
        if (close < 0) throw new MeshGenException($"{spec.Sheet}: the hidden SVG is not closed");
        var defs = sheetHtml[open..close];
        if (!defs.Contains($"id=\"{spec.Symbol}\"", StringComparison.Ordinal)) throw new MeshGenException($"{spec.Sheet}: no symbol with id '{spec.Symbol}'");
        foreach (var omit in spec.Omit)
        {
            var symbolAt = defs.IndexOf($"id=\"{spec.Symbol}\"", StringComparison.Ordinal);
            var at = defs.IndexOf(omit, symbolAt, StringComparison.Ordinal);
            if (at < 0) throw new MeshGenException($"{spec.Sheet}: '{omit}' (concept.omit) is not in symbol '{spec.Symbol}'");
            defs = defs.Remove(at, omit.Length);
        }
        // Paint servers first: Godot's SVG renderer (ThorVG) leaves a shape unfilled when its gradient, clip path or pattern comes later in the file, and the
        // later sheets (D-1066 on) define theirs after the symbols that use them.
        var servers = new System.Text.StringBuilder();
        defs = PaintServers.Replace(defs, m => { servers.Append(m.Value); return ""; });
        defs = GradientPath.Replace(defs, m => m.Groups[1].Value + Widen(m.Groups[2].Value) + m.Groups[3].Value);
        // Everything of the hidden SVG goes into one <defs>, so only the <use> below is drawn: D-1093's sheets put their symbols at the top level of the
        // hidden SVG (it is 0 x 0 on the page), and drawn as they are they would all pile up behind the one asked for.
        defs = Regex.Replace(defs, @"</?defs\b[^>]*>", "");
        var box = string.Join(" ", spec.ViewBox.Select(v => v.ToString(CultureInfo.InvariantCulture)));
        return $"<svg xmlns=\"http://www.w3.org/2000/svg\" xmlns:xlink=\"http://www.w3.org/1999/xlink\" width=\"{spec.Pixels}\" height=\"{spec.Pixels}\" viewBox=\"{box}\">"
            + "<defs>" + servers + defs + "</defs>" + $"<use href=\"#{spec.Symbol}\"{(spec.Rotate == 0 ? "" : $" transform=\"rotate({spec.Rotate.ToString(CultureInfo.InvariantCulture)})\"")}/></svg>\n";
    }

    /// <summary>A path filled with a gradient: the part before its outline, the outline (<c>d</c>), the rest.</summary>
    private static readonly System.Text.RegularExpressions.Regex GradientPath = new(
        @"(<path\b(?=[^>]*\bfill=""url\(#)[^>]*?\bd="")([^""]*)(""[^>]*>)", System.Text.RegularExpressions.RegexOptions.Singleline);

    private static readonly System.Text.RegularExpressions.Regex PathToken = new(@"[A-Za-z]|-?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?");

    /// <summary>
    /// ThorVG measures a gradient's box from the points a path passes through, not its curves, so a dome drawn as one curve between two points on a level line
    /// (D-1066's Drip Tray) gets a box of no height and is not filled. Such an outline gets two empty one-point pieces at the corners of its curves' box, which
    /// draw nothing and give the gradient its box. Only absolute outlines (M, L, H, V, C, S, Q, T, Z) are read; any other is left as it is.
    /// </summary>
    internal static string Widen(string d)
    {
        var tokens = PathToken.Matches(d).Select(m => m.Value).ToList();
        var onCurve = new List<(double X, double Y)>();
        var all = new List<(double X, double Y)>();
        var command = ' ';
        var numbers = new List<double>();
        (double X, double Y) at = (0, 0);
        void Flush()
        {
            var size = command switch { 'M' or 'L' or 'T' => 2, 'C' => 6, 'S' or 'Q' => 4, 'H' or 'V' => 1, _ => 0 };
            for (var i = 0; size > 0 && i + size <= numbers.Count; i += size)
            {
                if (command == 'H') at = (numbers[i], at.Y);
                else if (command == 'V') at = (at.X, numbers[i]);
                else
                {
                    for (var j = 0; j < size; j += 2) all.Add((numbers[i + j], numbers[i + j + 1]));
                    at = (numbers[i + size - 2], numbers[i + size - 1]);
                }
                onCurve.Add(at);
                all.Add(at);
            }
            numbers.Clear();
        }
        foreach (var token in tokens)
        {
            if (char.IsLetter(token[0]))
            {
                Flush();
                if ("MLHVCSQTZ".IndexOf(token[0]) < 0) return d;
                command = token[0];
            }
            else numbers.Add(double.Parse(token, CultureInfo.InvariantCulture));
        }
        Flush();
        if (onCurve.Count < 2 || all.Count == onCurve.Count) return d;
        double Span(IEnumerable<double> v) => v.Max() - v.Min();
        if (Span(onCurve.Select(p => p.Y)) > 0 && Span(onCurve.Select(p => p.X)) > 0) return d;
        string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        var (minX, minY, maxX, maxY) = (all.Min(p => p.X), all.Min(p => p.Y), all.Max(p => p.X), all.Max(p => p.Y));
        return $"{d} M{F(minX)},{F(minY)} L{F(minX)},{F(minY)} Z M{F(maxX)},{F(maxY)} L{F(maxX)},{F(maxY)} Z";
    }

    /// <summary>Renders <paramref name="svgPath"/> to <paramref name="pngPath"/> with Godot, headless, from a folder with no project in it.</summary>
    public static void Render(string godot, string script, string svgPath, string pngPath, TimeSpan timeout)
    {
        var work = Directory.CreateTempSubdirectory("meshgen-svg-");
        try
        {
            var start = new ProcessStartInfo(godot) { WorkingDirectory = work.FullName, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (var arg in new[] { "--headless", "--script", Path.GetFullPath(script), "--", Path.GetFullPath(svgPath), Path.GetFullPath(pngPath) }) start.ArgumentList.Add(arg);
            using var process = Process.Start(start) ?? throw new MeshGenException($"could not start {godot}");
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(timeout)) { process.Kill(true); throw new MeshGenException($"{godot} did not finish rendering in {timeout.TotalSeconds:0} s"); }
            if (process.ExitCode != 0 || !File.Exists(pngPath)) throw new MeshGenException($"{godot} could not render {svgPath}: {output.Result}{error.Result}");
        }
        catch (System.ComponentModel.Win32Exception)
        {
            throw new MeshGenException($"'{godot}' is not on the PATH; pass --godot <path to the Godot 4 binary>");
        }
        finally
        {
            work.Delete(true);
        }
    }
}
