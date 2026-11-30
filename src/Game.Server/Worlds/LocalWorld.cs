using Game.Shared.Definitions;
using Game.Shared.Vocabulary;

namespace Game.Server.Worlds;

/// <summary>
/// The world this process is (ADR-004, T-819): its id, name and address, fixed at start, and whether it takes new characters, which staff may change while it runs (T-821). Thread-safe.
/// The player limit and maintenance are the gateway's (<c>Gateway.PlayerLimit</c>, <c>Gateway.InMaintenance</c>): it enforces them.
/// </summary>
public sealed class LocalWorld
{
    private volatile bool _openForCharacters;

    /// <summary>A world of these options; the name is <paramref name="content"/>'s default when the options give none.</summary>
    public LocalWorld(WorldOptions options, WorldsBalanceDef content) : this(options.Id, options.NameOr(content), options.PublicAddress, options.NewCharacters)
    {
    }

    /// <summary>A world of these values (tests and <see cref="Default"/>).</summary>
    public LocalWorld(string id, string name, string? publicAddress = null, bool openForCharacters = true)
    {
        if (!WorldIds.IsValid(id)) throw new ArgumentException($"'{id}' is not a world id.", nameof(id));
        Id = id;
        Name = name;
        PublicAddress = publicAddress;
        _openForCharacters = openForCharacters;
    }

    /// <summary>World <c>main</c>, named as content says: a process started without world options.</summary>
    public static LocalWorld Default(WorldsBalanceDef content) => new(WorldIds.Main, content.DefaultName);

    /// <summary>The world id.</summary>
    public string Id { get; }

    /// <summary>The name players see.</summary>
    public string Name { get; }

    /// <summary>The address players connect to, or null.</summary>
    public string? PublicAddress { get; }

    /// <summary>Whether new characters may be made here now. Any thread.</summary>
    public bool OpenForCharacters
    {
        get => _openForCharacters;
        set => _openForCharacters = value;
    }
}
