namespace Game.Shared.Vocabulary
{
    /// <summary>
    /// The <c>kind</c> of a row of a theme's asset plan (T-1085, <c>themes/&lt;theme&gt;/asset-plan.yaml</c>): what sort of art or sound the key names. Follows
    /// from the key's prefix; an animation row names a clip of a rig's library (<c>anim.&lt;rig&gt;.&lt;animation id&gt;</c>). VOCABULARY.md: "Asset plan kinds".
    /// </summary>
    public static class AssetPlanKinds
    {
        /// <summary><c>model</c>: a 3D model (<c>model.*</c>): character part, monster, NPC, equipment, outfit piece, prop.</summary>
        public const string Model = "model";

        /// <summary><c>scene</c>: a map's visual scene (<c>scene.*</c>).</summary>
        public const string Scene = "scene";

        /// <summary><c>animation</c>: one clip of a rig's animation library that a skill's <c>animation_id</c> asks for.</summary>
        public const string Animation = "animation";

        /// <summary><c>vfx</c>: a visual effect (<c>vfx.*</c>).</summary>
        public const string Vfx = "vfx";

        /// <summary><c>sfx</c>: a sound effect (<c>sfx.*</c>).</summary>
        public const string Sfx = "sfx";

        /// <summary><c>ambience</c>: a map's background loop (<c>ambience.*</c>).</summary>
        public const string Ambience = "ambience";

        /// <summary><c>music</c>: a music track (<c>music.*</c>).</summary>
        public const string Music = "music";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(
            Model,
            Scene,
            Animation,
            Vfx,
            Sfx,
            Ambience,
            Music);
    }

    /// <summary>The <c>route</c> of an asset plan row (T-1085): how the finished asset is made. VOCABULARY.md: "Asset routes".</summary>
    public static class AssetRoutes
    {
        /// <summary><c>meshy</c>: Meshy's image-to-3D from an approved concept card, through <c>tools/meshgen</c>.</summary>
        public const string Meshy = "meshy";

        /// <summary><c>elevenlabs</c>: ElevenLabs' sound-effects API from a one-line description, through <c>tools/soundgen</c>.</summary>
        public const string ElevenLabs = "elevenlabs";

        /// <summary><c>hand</c>: made by hand (a modelled or skinned part, a keyed clip, a painted or built effect).</summary>
        public const string Hand = "hand";

        /// <summary><c>code</c>: made by a generator in the repository (<c>tools/themegen</c>, <c>tools/mapgen</c>, a procedural effect).</summary>
        public const string Code = "code";

        /// <summary><c>cc0</c>: a free CC0 asset found and imported with the owner's approval (the music of T-1049).</summary>
        public const string Cc0 = "cc0";

        /// <summary><c>placeholder_ok</c>: the template's placeholder is good enough for release; nothing is planned.</summary>
        public const string PlaceholderOk = "placeholder_ok";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(
            Meshy,
            ElevenLabs,
            Hand,
            Code,
            Cc0,
            PlaceholderOk);
    }

    /// <summary>The <c>status</c> of an asset plan row (T-1085), in the order an asset goes through them. VOCABULARY.md: "Asset plan statuses".</summary>
    public static class AssetPlanStatuses
    {
        /// <summary><c>needs_design</c>: no approved design card or sound line yet; the game shows a placeholder or a borrowed asset.</summary>
        public const string NeedsDesign = "needs_design";

        /// <summary><c>designed</c>: an approved design card (or the sound's line) is ready; nothing is made yet.</summary>
        public const string Designed = "designed";

        /// <summary><c>generated</c>: made, not yet chosen into the game's theme.</summary>
        public const string Generated = "generated";

        /// <summary><c>in_game</c>: the game's theme ships it (for an animation: the rig's library has the clip).</summary>
        public const string InGame = "in_game";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(
            NeedsDesign,
            Designed,
            Generated,
            InGame);
    }
}
