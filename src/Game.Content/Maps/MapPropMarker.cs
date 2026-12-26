namespace Game.Content.Maps;

/// <summary>
/// T-1069: the metadata of a map prop marker (VOCABULARY "Map prop markers"): an empty <c>Node3D</c> of a map scene with <c>metadata/prop_asset_key</c> naming a
/// <c>model.prop.*</c> key. <see cref="MapProps"/> reads the markers for <c>validate</c> and the asset plan; compiled into the client too, so both name the same field.
/// </summary>
public static class MapPropMarker
{
    /// <summary>The marker's metadata name: <c>metadata/prop_asset_key = "model.prop.x"</c>.</summary>
    public const string MetaKey = "prop_asset_key";
}
