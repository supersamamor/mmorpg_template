using System.Globalization;
using Game.Shared.Definitions;
using Game.Shared.Vocabulary;

namespace Game.Server.Worlds;

/// <summary>
/// Which world this process is (ADR-004, T-819): <c>--world-id</c>, <c>--world-name</c>, <c>--public-address</c>, <c>--world-heartbeat-ms</c> and <c>--world-new-characters</c>, or the
/// environment variables <c>GAME_WORLD_ID</c>, <c>GAME_WORLD_NAME</c>, <c>GAME_PUBLIC_ADDRESS</c>, <c>GAME_WORLD_HEARTBEAT_MS</c>, <c>GAME_WORLD_NEW_CHARACTERS</c> (the command line wins).
/// Operations configuration, not content: only the name of a world started without <c>--world-name</c> is content (<c>balance.yaml</c> <c>worlds.default_name</c>). Without any of them the
/// process is world <c>main</c> and behaves as before T-819.
/// </summary>
public sealed record WorldOptions
{
    /// <summary>The command-line prefix of the world options; <see cref="PublicAddressArg"/> is one too.</summary>
    public const string ArgPrefix = "--world-";

    /// <summary>The address players connect to.</summary>
    public const string PublicAddressArg = "--public-address";

    /// <summary>The world id: a slug (<see cref="WorldIds.IsValid"/>).</summary>
    public string Id { get; init; } = WorldIds.Main;

    /// <summary>The name players see, or null for content's <c>worlds.default_name</c>.</summary>
    public string? Name { get; init; }

    /// <summary>The <c>ws://</c> or <c>wss://</c> address of this world's gateway as players reach it, or null: players connect where they signed in (one world, or development).</summary>
    public string? PublicAddress { get; init; }

    /// <summary>How often the world's row is written and other worlds' logins of this world's accounts are looked for, in milliseconds.</summary>
    public int HeartbeatMs { get; init; } = 5_000;

    /// <summary>Whether the world takes new characters when it starts (staff may change it while it runs, T-821).</summary>
    public bool NewCharacters { get; init; } = true;

    /// <summary>Usage text.</summary>
    public const string Usage =
        "world options (or env GAME_WORLD_<NAME>, GAME_PUBLIC_ADDRESS): --world-id <slug> (default main), --world-name <text> (default: balance.yaml worlds.default_name), " +
        "--public-address <ws:// or wss:// address>, --world-heartbeat-ms <int> (default 5000), --world-new-characters <true|false> (default true)";

    /// <summary>The name in effect: <see cref="Name"/>, else content's default.</summary>
    public string NameOr(WorldsBalanceDef content) => Name ?? content.DefaultName;

    /// <summary>Applies the environment, then the command line (name, value pairs), over the defaults; null with an error for an unknown name or a value that does not parse.</summary>
    public static WorldOptions? Parse(IReadOnlyList<string> args, Func<string, string?> environment, out string? error)
    {
        var options = new WorldOptions();
        error = null;
        try
        {
            foreach (var (name, variable) in Names)
                if (environment(variable) is { Length: > 0 } value) options = With(options, name, value);
            for (var i = 0; i < args.Count; i++)
            {
                var arg = args[i];
                if (!Names.ContainsKey(arg)) throw new FormatException($"unknown world option '{arg}'");
                if (i + 1 >= args.Count) throw new FormatException($"{arg} needs a value");
                options = With(options, arg, args[++i]);
            }
        }
        catch (FormatException e)
        {
            error = e.Message;
            return null;
        }
        return options;
    }

    /// <summary>
    /// Problems that make these settings unusable (the server refuses to start), or none. <paramref name="development"/>: a plain <c>ws://</c> address is allowed there only.
    /// <paramref name="content"/>: the heartbeat must fit twice within <c>worlds.offline_after_ms</c>, so one late write never shows the world offline.
    /// </summary>
    public IReadOnlyList<string> Problems(bool development, WorldsBalanceDef content)
    {
        var problems = new List<string>();
        if (!WorldIds.IsValid(Id)) problems.Add($"--world-id must be 1 to {WorldIds.MaxLength} characters of a-z, 0-9 and '-' (not first or last)");
        var name = NameOr(content);
        if (string.IsNullOrWhiteSpace(name) || name.Trim() != name || name.Length > WorldIds.MaxNameLength || name.Any(char.IsControl))
            problems.Add($"--world-name must be 1 to {WorldIds.MaxNameLength} characters, without control characters or spaces around it");
        if (PublicAddress is { } address)
        {
            if (address.Length > 256 || !Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme is not ("ws" or "wss") || uri.Host.Length == 0 || uri.UserInfo.Length > 0
                || uri.Query.Length > 0 || uri.Fragment.Length > 0)
                problems.Add("--public-address must be a ws:// or wss:// address (host, optional port and path; no user, query or fragment), at most 256 characters");
            else if (!development && uri.Scheme != "wss")
                problems.Add("outside development --public-address must be wss:// (players connect over TLS)");
        }
        if (HeartbeatMs < 500 || HeartbeatMs * 2L > content.OfflineAfterMs)
            problems.Add($"--world-heartbeat-ms must be at least 500 and at most half of balance.yaml worlds.offline_after_ms ({content.OfflineAfterMs})");
        return problems;
    }

    private static readonly Dictionary<string, string> Names = new(StringComparer.Ordinal)
    {
        [ArgPrefix + "id"] = "GAME_WORLD_ID",
        [ArgPrefix + "name"] = "GAME_WORLD_NAME",
        [PublicAddressArg] = "GAME_PUBLIC_ADDRESS",
        [ArgPrefix + "heartbeat-ms"] = "GAME_WORLD_HEARTBEAT_MS",
        [ArgPrefix + "new-characters"] = "GAME_WORLD_NEW_CHARACTERS",
    };

    private static WorldOptions With(WorldOptions options, string name, string text) => name switch
    {
        ArgPrefix + "id" => options with { Id = text },
        ArgPrefix + "name" => options with { Name = text },
        PublicAddressArg => options with { PublicAddress = text },
        ArgPrefix + "heartbeat-ms" => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ms)
            ? options with { HeartbeatMs = ms }
            : throw new FormatException($"'{text}' is not a valid {name}"),
        ArgPrefix + "new-characters" => bool.TryParse(text, out var open) ? options with { NewCharacters = open } : throw new FormatException($"'{text}' is not a valid {name} (true or false)"),
        _ => throw new FormatException($"unknown world option '{name}'"),
    };
}
