using Game.Client.Core.Bundle;
using Godot;

namespace Game.Client.Scene;

/// <summary>The map's look: <see cref="ThemeMapView"/> shows the theme's scene and falls back to <see cref="PlaceholderMap"/>; the cell-to-world rule (§4) stays.</summary>
public interface IMapView
{
    /// <summary>Shows <paramref name="map"/>, replacing what was shown.</summary>
    void Load(MapData map);
}

/// <summary>How an entity should look now.</summary>
/// <param name="Own">It is the client's own character.</param>
/// <param name="Dead">It is dead.</param>
/// <param name="Mine">A ground item this client may take.</param>
public readonly record struct EntityLook(bool Own, bool Dead, bool Mine);

/// <summary>One entity on screen. Pooled: setting a pose allocates nothing.</summary>
public interface IEntityVisual
{
    /// <summary>True for a rigged model with animations: only these count toward the level-of-detail and animation-rate limits (§9).</summary>
    bool Animated { get; }

    /// <summary>Places it: the point on the ground, the ground's height there (visual only, §4) and the rotation around the up axis.</summary>
    void SetPose(float x, float y, float z, float yaw);

    /// <summary>Applies a new look.</summary>
    void SetLook(EntityLook look);

    /// <summary>Shows or hides it (the pool hides it).</summary>
    void SetVisible(bool visible);

    /// <summary>
    /// What a player holds and wears (T-403): the weapon type (picks its clips) and the worn item ids. <paramref name="version"/> is the entity's look counter;
    /// nothing is re-dressed while it stays the same, and a change swaps only the pieces that differ.
    /// </summary>
    void SetGear(string? weaponType, IReadOnlyList<string> worn, int version);

    /// <summary>
    /// A player's looks (T-706): its appearance ids and its job (the display key). Null ids draw the model alone. The same ids and job do nothing; a new job puts its
    /// look on the same body.
    /// </summary>
    void SetCharacter(string? jobId, Game.Shared.Protocol.AppearanceRecord? looks);

    /// <summary>The outfits a player shows (T-708), in the drawing in place of the gear of the slots they cover. The same list does nothing.</summary>
    void SetOutfit(IReadOnlyList<Game.Shared.Protocol.ShownOutfit> shown);

    /// <summary>The level of detail: 0 for the nearest characters, 1 for the rest. A model with one level ignores it.</summary>
    void SetDetail(int lod);

    /// <summary>
    /// What the entity is doing, every frame: whether it is walking, counters that go up on each attack made and each hit taken, and the clip held in place of
    /// walking or idling (T-1090: casting or sitting while its cast bar runs), or null.
    /// </summary>
    void SetMotion(bool walking, int attackCount, int hitCount, Game.Client.Core.Animation.AnimClip? held = null);

    /// <summary>Draws the theme's outline over it, or stops (T-222: only near the camera target, <c>OutlinePlanner</c>). Nothing happens when the theme has none.</summary>
    void SetOutline(bool on);

    /// <summary>Fades a corpse out: 0 is whole, 1 is gone (it also sinks a little). Anything else puts it back to 0.</summary>
    void SetFade(float amount);

    /// <summary>
    /// Draws it see-through (T-1043: a tall model standing between the camera and a character): 0 is whole. It stays where it is and loses its outline
    /// while see-through. The pool puts it back to 0.
    /// </summary>
    void SetSeeThrough(float amount);

    /// <summary>How tall the model stands above its origin, in cells, with a variant's scale (T-1043); 0 while it is still loading.</summary>
    float Height { get; }

    /// <summary>How wide the model is to each side of its origin, in cells (the mean of its two ground axes, so a long model is not all length); 0 while loading.</summary>
    float Radius { get; }

    /// <summary>Moves the animation forward. At the reduced rate the time collects and is applied every <paramref name="reducedEvery"/> frames.</summary>
    void Animate(double dt, bool fullRate, long frame, int reducedEvery);
}

/// <summary>Where visuals come from: the active theme (<see cref="ThemedEntities"/>), through asset keys.</summary>
public interface IEntityVisualSource
{
    /// <summary>
    /// A visual for an entity: <paramref name="kind"/> is an <c>EntityKinds</c> term and <paramref name="displayKey"/> the content id the server sent. The model comes
    /// from the bundle and the theme; the visual may fill in a little later if its model is still loading. A player with <paramref name="looks"/> is drawn on its own
    /// body (T-706).
    /// </summary>
    IEntityVisual Acquire(string kind, string? displayKey, Game.Shared.Protocol.AppearanceRecord? looks = null);

    /// <summary>Back to the pool.</summary>
    void Release(IEntityVisual visual);

    /// <summary>Seconds from the start of an entity's attack clip to its impact, from the theme (the model's, else its rig's, else the client default).</summary>
    double ImpactDelayOf(Game.Client.Core.World.EntityView attacker);

    /// <summary>Once a frame: finishes loads and creates the instances that were put off to spare the frame.</summary>
    void Update();

    /// <summary>Counts up whenever a visual finished loading, so the presenter plans levels of detail again.</summary>
    int Version { get; }
}

/// <summary>Colours of the placeholder world. Not content: T-208 replaces these with the theme's art.</summary>
internal static class PlaceholderColors
{
    /// <summary>The pip above a character with a debuff (T-501; T-1092 batch c: a triangle pointing down, D-1091's debuff violet).</summary>
    public static readonly Color StatusDebuff = new(0.56f, 0.42f, 0.75f);

    /// <summary>T-1092 batch c: the pip above a character that cannot act (a diamond in cream, D-1091 neutral).</summary>
    public static readonly Color StatusControl = new(1.00f, 0.98f, 0.94f);

    /// <summary>The "!" above an NPC with a quest to offer (T-602).</summary>
    public static readonly Color QuestOffer = new(1.00f, 0.82f, 0.15f);

    /// <summary>The "!" above an NPC that a talk would turn a quest step in to (T-602).</summary>
    public static readonly Color QuestTurnIn = new(0.35f, 0.95f, 0.45f);

    /// <summary>The pip above a character with a buff (T-501; T-1092 batch c: a triangle pointing up, D-1091's buff gold).</summary>
    public static readonly Color StatusBuff = new(0.97f, 0.73f, 0.19f);

    public static readonly Color GroundA = new(0.36f, 0.52f, 0.31f);
    public static readonly Color GroundB = new(0.33f, 0.48f, 0.29f);
    public static readonly Color SafeA = new(0.46f, 0.56f, 0.38f);
    public static readonly Color SafeB = new(0.43f, 0.53f, 0.36f);
    public static readonly Color Blocked = new(0.16f, 0.27f, 0.42f);
    public static readonly Color Wall = new(0.30f, 0.27f, 0.25f);
    public static readonly Color WallTop = new(0.42f, 0.38f, 0.35f);
    public static readonly Color Warp = new(0.55f, 0.30f, 0.80f);
    public static readonly Color Background = new(0.07f, 0.08f, 0.10f);
    public static readonly Color Own = new(0.25f, 0.65f, 1.00f);
    public static readonly Color ItemMine = new(1.00f, 0.80f, 0.15f);
    public static readonly Color Marker = new(1.00f, 0.90f, 0.20f);
    public static readonly Color TargetRing = new(1.00f, 0.25f, 0.20f);
}
