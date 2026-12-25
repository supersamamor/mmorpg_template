using System.Collections.Generic;

namespace Game.Shared.Definitions
{
    /// <summary>
    /// The root of a theme's asset plan, <c>themes/&lt;theme&gt;/asset-plan.yaml</c> (T-1085, docs/THEMES.md §8): one row for every model, scene, animation clip,
    /// effect, sound and music key the content uses, saying how the finished asset is made and how far it is. A development file: the game never reads it, and
    /// the tests fail when content uses a key without a row.
    /// </summary>
    public sealed record AssetPlanDef
    {
        /// <summary>The file's format version (1).</summary>
        public int Version { get; init; }

        /// <summary>One row per key, grouped by kind for reading; the order does not matter.</summary>
        public IReadOnlyList<AssetPlanRowDef> Assets { get; init; } = Empty.List<AssetPlanRowDef>();
    }

    /// <summary>One asset key of the plan.</summary>
    public sealed record AssetPlanRowDef
    {
        /// <summary>
        /// The asset key as content names it (<c>model.monster.exhaust_cloud</c>), or for an animation the clip of a rig's library a skill asks for:
        /// the library's key and the animation id (<c>anim.blob.cast</c>).
        /// </summary>
        public string Key { get; init; } = string.Empty;

        /// <summary>An "Asset plan kinds" term; must match the key's prefix.</summary>
        public string Kind { get; init; } = string.Empty;

        /// <summary>
        /// Where the look or the sound is decided: the approved design card (<c>D-1042 monsters.html, Coffee Spill</c>), or for a sound its one-line description.
        /// Needed from <c>designed</c> on.
        /// </summary>
        public string? Source { get; init; }

        /// <summary>An "Asset routes" term: how the finished asset is made.</summary>
        public string Route { get; init; } = string.Empty;

        /// <summary>An "Asset plan statuses" term: how far it is.</summary>
        public string Status { get; init; } = string.Empty;

        /// <summary>True for a deliberately generic key that any content may use (<c>sfx.monster.hit.generic</c>); then <c>shared_with</c> and <c>borrowed_by</c> stay empty.</summary>
        public bool Generic { get; init; }

        /// <summary>Content ids that use the key on purpose, the one it was made for included. Needed when more than one definition uses a key that is not generic.</summary>
        public IReadOnlyList<string> SharedWith { get; init; } = Empty.List<string>();

        /// <summary>Content ids that use the key only as a stand-in: each needs an asset of its own (a new key), and the report lists it as still to design.</summary>
        public IReadOnlyList<string> BorrowedBy { get; init; } = Empty.List<string>();

        /// <summary>
        /// For a key no content uses yet: the task or reason that will put it to use (<c>T-1075 map props</c>). Such a row is planned ahead of its content, so it is
        /// not reported as unused, and the work list shows it apart; once content uses the key, the field is taken out.
        /// </summary>
        public string? PlannedFor { get; init; }

        /// <summary>Anything else worth knowing (what is still to do by hand, why a placeholder is fine).</summary>
        public string? Notes { get; init; }
    }
}
