using System.Diagnostics;
using System.Globalization;

namespace Game.MeshGen;

/// <summary>
/// The concept image of a card: the symbol of the approved design sheet drawn alone in an SVG of its own (the sheet's shared gradients and clip paths included),
/// then rendered to a PNG by Godot's SVG rasterizer (<c>svg_to_png.gd</c>), which is already on a developer's machine. Nothing is downloaded or installed.
/// </summary>
public static class Concept
{
    /// <summary>The marker of the sheet's hidden SVG that holds every symbol and its definitions.</summary>
    private const string DefsMarker = "<svg width=\"0\" height=\"0\"";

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
        var box = string.Join(" ", spec.ViewBox.Select(v => v.ToString(CultureInfo.InvariantCulture)));
        return $"<svg xmlns=\"http://www.w3.org/2000/svg\" xmlns:xlink=\"http://www.w3.org/1999/xlink\" width=\"{spec.Pixels}\" height=\"{spec.Pixels}\" viewBox=\"{box}\">"
            + defs + $"<use href=\"#{spec.Symbol}\"/></svg>\n";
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
