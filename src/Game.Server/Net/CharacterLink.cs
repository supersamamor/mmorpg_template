using Game.Server.World;

namespace Game.Server.Net;

/// <summary>
/// The gateway's record of one player character it put in the world (ARCHITECTURE §10): which session plays it right now, or, between
/// sessions, when its grace period ends. A character has one link from its login until it leaves the world, and at most one session at a
/// time. Changed only under the gateway's link lock; <see cref="Session"/> is also read without it on tick threads (to route
/// <c>rejected</c>).
/// </summary>
public sealed class CharacterLink(EntityId character, string? displayName, ClientSession session, Guid? accountId = null, Guid? characterId = null,
    World.Saving.CharacterTicket? save = null, string? sessionKey = null)
{
    private volatile ClientSession? _session = session;

    /// <summary>The character.</summary>
    public EntityId Character { get; } = character;

    /// <summary>The account it belongs to, or null for a dev login.</summary>
    public Guid? AccountId { get; } = accountId;

    /// <summary>Its permanent id (T-701), or null for a dev login. <see cref="Character"/> is the runtime entity it has this time.</summary>
    public Guid? CharacterId { get; } = characterId;

    /// <summary>The account session it is played with (T-710; <c>SessionTokens.KeyOf</c>), or null for a dev login. A login of the account that takes it over brings its own; a resume keeps it.</summary>
    public string? SessionKey { get; internal set; } = sessionKey;

    /// <summary>Its stay as a saved character (T-702), or null when it lives in memory only.</summary>
    public World.Saving.CharacterTicket? Save { get; } = save;

    /// <summary>The dev display name it logged in with (kept for the sessions that resume it).</summary>
    public string? DisplayName { get; } = displayName;

    /// <summary>The session playing it, or null while it waits in its grace period.</summary>
    public ClientSession? Session
    {
        get => _session;
        internal set => _session = value;
    }

    /// <summary>Gateway clock time at which the grace period ends; meaningful only while <see cref="Session"/> is null.</summary>
    public long GraceEndsMs { get; internal set; }

    /// <summary>True while it waits for a resume.</summary>
    public bool InGrace => _session is null;

    private volatile bool _vending, _offlineStall;

    /// <summary>T-1024: its vending stall is open (the instance said so). Set on tick threads under the link lock.</summary>
    public bool Vending
    {
        get => _vending;
        internal set => _vending = value;
    }

    /// <summary>
    /// T-1024: its session ended while its stall was open, so it stands in the world as a stall with nobody playing it: no grace period runs, it holds no player
    /// slot, and it counts as online for nothing (party, duo, queue, chat). It ends when the stall closes, or when a login or a resume takes the character over.
    /// </summary>
    public bool OfflineStall
    {
        get => _offlineStall;
        internal set => _offlineStall = value;
    }
}
