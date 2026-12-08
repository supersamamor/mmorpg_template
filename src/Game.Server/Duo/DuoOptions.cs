using System.Globalization;
using System.Reflection;

namespace Game.Server.Duo;

/// <summary>
/// The duo service's settings (T-1019): how often an account may send duo messages and look at the discover list, and how often the service does its rounds. Server
/// configuration, not game content: they protect the server and the network, and a player never plans around them (how a bond is earned and what it unlocks are
/// game rules, in <c>balance.yaml</c> <c>duo</c>). Each has a default here and can be set with <c>GAME_DUO_&lt;NAME&gt;</c> or <c>--duo-&lt;name&gt; value</c> (kebab
/// case; the command line wins).
/// </summary>
public sealed record DuoOptions
{
    /// <summary>The command-line prefix.</summary>
    public const string ArgPrefix = "--duo-";

    /// <summary>The environment-variable prefix.</summary>
    public const string EnvPrefix = "GAME_DUO_";

    /// <summary>Duo messages (a card, an ask, an answer, a break, a check-in, a teleport, a revive) an account gets back per minute: each may write the database.</summary>
    public double IntentsPerMinute { get; init; } = 20;

    /// <summary>Duo messages an account may send at once (the bucket's size).</summary>
    public int IntentBurst { get; init; } = 6;

    /// <summary>Pages of the discover list an account gets back per minute: enough to leaf through it, too few to watch who is online.</summary>
    public double LooksPerMinute { get; init; } = 20;

    /// <summary>Pages of the discover list an account may ask for at once (the bucket's size).</summary>
    public int LookBurst { get; init; } = 5;

    /// <summary>
    /// How often asks expire, earned affinity is counted and stored, and a partner's state goes out, in milliseconds. Half a second: a bar that follows a kill
    /// closely, and at most two small writes a second for a bond in a fight; nothing goes out when nothing changed.
    /// </summary>
    public int PulseMs { get; init; } = 500;

    /// <summary>Usage text.</summary>
    public static string Usage =>
        "duo options (--duo-<name> <value> or env GAME_DUO_<NAME>): " + string.Join(", ", Settable.Select(p => Kebab(p.Name) + " (" + p.PropertyType.Name.ToLowerInvariant() + ")"));

    private static IEnumerable<PropertyInfo> Settable => typeof(DuoOptions).GetProperties().Where(p => p.CanWrite);

    /// <summary>Applies the environment, then the command line, over the defaults; null with an error for an unknown name or a value that does not parse.</summary>
    public static DuoOptions? Parse(IReadOnlyList<string> args, Func<string, string?> environment, out string? error)
    {
        var options = new DuoOptions();
        var byName = Settable.ToDictionary(p => Kebab(p.Name), StringComparer.Ordinal);
        error = null;
        try
        {
            foreach (var (name, property) in byName)
                if (environment(EnvPrefix + name.Replace('-', '_').ToUpperInvariant()) is { Length: > 0 } value)
                    options = With(options, property, value);
            for (var i = 0; i < args.Count; i++)
            {
                var arg = args[i];
                if (!arg.StartsWith(ArgPrefix, StringComparison.Ordinal) || !byName.TryGetValue(arg[ArgPrefix.Length..], out var property))
                    throw new FormatException($"unknown duo option '{arg}'");
                if (i + 1 >= args.Count) throw new FormatException($"{arg} needs a value");
                options = With(options, property, args[++i]);
            }
        }
        catch (FormatException e)
        {
            error = e.Message;
            return null;
        }
        return options;
    }

    /// <summary>Problems that make these settings unusable (the server refuses to start), or none.</summary>
    public IReadOnlyList<string> Problems()
    {
        var problems = new List<string>();
        if (!(IntentsPerMinute > 0) || IntentBurst < 1) problems.Add("intents-per-minute and intent-burst must be above 0");
        if (!(LooksPerMinute > 0) || LookBurst < 1) problems.Add("looks-per-minute and look-burst must be above 0");
        if (PulseMs < World.TickRate.IntervalMs) problems.Add($"pulse-ms must be at least one tick ({World.TickRate.IntervalMs})");
        return problems;
    }

    private static DuoOptions With(DuoOptions options, PropertyInfo property, string text)
    {
        object value;
        if (property.PropertyType == typeof(int) && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i)) value = i;
        else if (property.PropertyType == typeof(double) && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) value = d;
        else throw new FormatException($"'{text}' is not a valid {Kebab(property.Name)}");
        var copy = options with { };
        property.SetValue(copy, value);
        return copy;
    }

    private static string Kebab(string pascal) =>
        string.Concat(pascal.Select((c, i) => char.IsUpper(c) ? (i > 0 ? "-" : "") + char.ToLowerInvariant(c) : c.ToString()));
}
