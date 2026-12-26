namespace Game.Content.Validation;

/// <summary>How serious a <see cref="ValidationIssue"/> is. Only errors make <c>validate</c> fail.</summary>
public enum ValidationSeverity
{
    /// <summary>Does not fail validation; something probably unintended.</summary>
    Warning,

    /// <summary>Fails validation (exit code 1).</summary>
    Error,
}

/// <summary>
/// One finding of a validation rule.
/// </summary>
/// <param name="Severity">Error or warning.</param>
/// <param name="File">Path relative to the content root, <c>/</c>-separated; empty if the issue is not tied to a file.</param>
/// <param name="Line">1-based line, or 0 if unknown.</param>
/// <param name="Column">1-based column, or 0 if unknown.</param>
/// <param name="Path">Location inside the document in YAML key naming, e.g. <c>rewards[1].item_id</c>.</param>
/// <param name="Code">Stable machine-readable code, see <see cref="ValidationCodes"/>. Warning codes start with <c>warn.</c>.</param>
/// <param name="Message">Human-readable description.</param>
public sealed record ValidationIssue(
    ValidationSeverity Severity, string File, int Line, int Column, string Path, string Code, string Message)
{
    /// <summary><c>file:line:col: code: message [path]</c></summary>
    public override string ToString()
    {
        var pos = Line > 0 ? $":{Line}:{Column}" : "";
        var path = Path.Length > 0 ? $" [{Path}]" : "";
        return $"{File}{pos}: {Code}: {Message}{path}";
    }
}

/// <summary>Codes used by <see cref="ValidationIssue.Code"/>.</summary>
public static class ValidationCodes
{
    /// <summary>An id points at a definition that does not exist (or exists under another type).</summary>
    public const string RefMissing = "ref.missing";
    /// <summary>A value is not in the fixed vocabulary (stat, element, slot, ...).</summary>
    public const string VocabUnknown = "vocab.unknown";
    /// <summary>An item's <c>kind</c> does not match the block it carries.</summary>
    public const string ItemKindBlock = "item.kind_block";
    /// <summary>An asset key is not in the theme manifest.</summary>
    public const string AssetMissing = "asset.missing";
    /// <summary>A required asset key is empty.</summary>
    public const string AssetEmpty = "asset.empty";
    /// <summary>The theme manifest could not be found or read.</summary>
    public const string ThemeManifest = "theme.manifest";
    /// <summary>The manifest's <c>fallbacks</c> table has a malformed shape.</summary>
    public const string ThemeFallback = "theme.fallback";
    /// <summary>Skill prerequisites form a cycle.</summary>
    public const string SkillCycle = "skill.prereq_cycle";
    /// <summary>A skill prerequisite is not part of the job's (or an ancestor job's) skill tree.</summary>
    public const string SkillPrereqNotInTree = "skill.prereq_not_in_tree";
    /// <summary>A prerequisite level exceeds the prerequisite skill's max level.</summary>
    public const string SkillPrereqLevel = "skill.prereq_level";
    /// <summary>The parent job chain loops.</summary>
    public const string JobCycle = "job.parent_cycle";
    /// <summary>A dialogue's start or next points at a node that does not exist.</summary>
    public const string DialogueDangling = "dialogue.dangling";
    /// <summary>A dialogue condition or action with unusable values (T-601).</summary>
    public const string DialogueInvalid = "dialogue.invalid";

    /// <summary>A shop (T-603) is unusable: no stock, an item twice, or a price that is not from 1 to the maximum.</summary>
    public const string ShopInvalid = "shop.invalid";
    /// <summary>A schedule (T-1014) is unusable: no window, a window with no part, a time, date, weekday, day or month that does not exist or is listed twice.</summary>
    public const string ScheduleInvalid = "schedule.invalid";
    /// <summary>The <c>calendar</c> section of <c>balance.yaml</c> (T-1014) is unusable: an unknown time zone, a reset time or week start that does not exist, a check interval out of range.</summary>
    public const string CalendarInvalid = "calendar.invalid";
    /// <summary>A live event (T-1015) is unusable: no name, a bonus of an unknown kind, a kind twice, a percent out of range, an announcement that is empty, too long or not one line.</summary>
    public const string EventInvalid = "event.invalid";
    /// <summary>A risk mode (T-1023) is unusable: no name or texts, a bonus of a kind a mode cannot give, a kind twice, a percent out of range, a status without an interval, or numbers out of range.</summary>
    public const string RiskModeInvalid = "risk_mode.invalid";
    /// <summary>
    /// A guild war (T-1026) is unusable: no name, a number out of range, a reward a war cannot pay, a map that is not a war's or does not hold both teams, or
    /// teams too large for what a client is sent (<c>aoi.max_visible</c>).
    /// </summary>
    public const string WarInvalid = "war.invalid";
    /// <summary>
    /// A daily track (T-1016) is unusable: no name, no entries, an entry with no points or listed twice or whose quest is not <c>reset: daily</c>, a milestone out of
    /// the entries' reach or twice at the same points or with a bad reward, or catch-up numbers out of range.
    /// </summary>
    public const string TrackInvalid = "track.invalid";
    /// <summary>
    /// A premium catalogue entry (T-1053, ADR-008 R15) is not allowed: no name, a price out of range, no grants, a grant of a kind the allow-list does not have or with the wrong fields,
    /// or an item that could carry power or reach another player (modifiers, effects, equipment, a card, card slots, refining, a sell price, tradeable, or another source in the content).
    /// </summary>
    public const string PremiumInvalid = "premium.invalid";
    /// <summary>An outfit (T-708) is unusable: no pieces, two pieces for one slot and gender, or a key of the wrong kind.</summary>
    public const string OutfitInvalid = "outfit.invalid";
    /// <summary>A quest with no steps or objectives, or a count, level, radius or reward amount out of range, or prerequisites that loop (T-602).</summary>
    public const string QuestInvalid = "quest.invalid";
    /// <summary>A quest's giver or turn-in NPC cannot be reached: not placed, no dialogue, or no <c>start_quest</c> for it (T-602).</summary>
    public const string QuestUnreachable = "quest.unreachable";
    /// <summary>A number in <c>balance.yaml</c> is out of range or inconsistent with another.</summary>
    public const string BalanceRange = "balance.range";
    /// <summary>A number in <c>refine.yaml</c> is out of range, a level is missing or out of order, or a material is not a material item.</summary>
    public const string RefineRange = "refine.range";
    /// <summary>A warp, warp target or NPC is on a cell that is out of bounds or not walkable.</summary>
    public const string GridCellBlocked = "grid.cell_blocked";
    /// <summary>A spawn or zone rectangle is out of bounds, empty, or (spawns) has no walkable cell.</summary>
    public const string GridRect = "grid.rect_invalid";
    /// <summary>A spawn count or respawn time is out of range.</summary>
    public const string GridValueRange = "grid.value_range";
    /// <summary>Cells carry flag bits that are not in <c>CellFlags</c>.</summary>
    public const string GridUnknownFlags = "grid.flags_unknown";
    /// <summary>Two warps share a cell.</summary>
    public const string GridWarpDuplicate = "grid.warp_duplicate";
    /// <summary>T-1017: a zone's own fields are wrong for its kind (a checkpoint without its dialogue or NPC, or with an NPC that is not on the map; another kind with either).</summary>
    public const string GridZoneInvalid = "grid.zone_invalid";
    /// <summary>T-1043: a monster's <c>hit_radius</c> is below 0 or above <c>MonsterDef.MaxHitRadius</c>.</summary>
    public const string MonsterHitRadius = "monster.hit_radius_invalid";
    /// <summary>T-1017: a map's <c>safe_zone_monsters</c> rule cannot work on its grid (no safe zone, a spawn area in one, a guard that is not on the map).</summary>
    public const string MapRuleInvalid = "map.rule_invalid";
    /// <summary>A grid's <c>source_scene_hash</c> differs from its authoring scene: the scene changed after the last export.</summary>
    public const string GridSceneStale = "grid.scene_stale";
    /// <summary>A map's authoring scene, or a file it names, cannot be found or read.</summary>
    public const string GridSceneMissing = "grid.scene_missing";
    /// <summary>T-1069: a map scene's prop marker names a key that is no <c>model.prop.*</c> key or that no theme of the chain gives a model file.</summary>
    public const string MapProp = "map.prop";
    /// <summary>A sound key has the wrong prefix for where it is used.</summary>
    public const string AudioPrefix = "audio.wrong_prefix";
    /// <summary>A sound entry of the manifest has a malformed shape (wrong type, unknown field).</summary>
    public const string AudioShape = "audio.shape";
    /// <summary>A theme has an audio file without a complete licence record, or one that is not the file its record was written for (T-813).</summary>
    public const string ThemeAudioLicence = "theme.audio_licence";

    /// <summary>A model, scene, animation, effect, sound or music key the content uses has no row in the theme's <c>asset-plan.yaml</c> (T-1085).</summary>
    public const string AssetPlanMissing = "plan.missing";
    /// <summary>A row of the asset plan is malformed: a duplicate key, a term outside its vocabulary, a kind that does not match the key, no source past <c>needs_design</c> (T-1085).</summary>
    public const string AssetPlanRow = "plan.row";
    /// <summary>A row of the asset plan names a key no content uses and no sound sheet lists (T-1085).</summary>
    public const string AssetPlanUnused = "plan.unused";
    /// <summary>A key more than one definition uses is neither generic nor lists each of them in <c>shared_with</c> or <c>borrowed_by</c>, or lists one that does not use it (T-1085).</summary>
    public const string AssetPlanShared = "plan.shared";
    /// <summary>A row's status disagrees with the theme: <c>in_game</c> with no file in the game's theme, or a file there with a status before <c>generated</c> (T-1085).</summary>
    public const string AssetPlanStatus = "plan.status";
    /// <summary>A skill's <c>animation_id</c> is not a clip of a rig that uses the skill, and its row does not record the gap (T-1085).</summary>
    public const string AssetPlanClip = "plan.clip";

    /// <summary>Warning: a sound a theme uses whose record does not confirm commercial use (T-813).</summary>
    public const string WarnAudioLicence = "warn.audio_licence";

    /// <summary>A sound entry has no file, an empty list, or a file that is not <c>.ogg</c>.</summary>
    public const string AudioFile = "audio.file";
    /// <summary>A sound's volume or pitch is out of range.</summary>
    public const string AudioRange = "audio.range";

    /// <summary>A gender is missing from, or not a term of, <c>appearance.yaml</c>.</summary>
    public const string AppearanceGender = "appearance.gender";
    /// <summary>An appearance option id has the wrong prefix, bad format, or is not unique.</summary>
    public const string AppearanceId = "appearance.id";
    /// <summary>An appearance option list is empty.</summary>
    public const string AppearanceEmpty = "appearance.empty";
    /// <summary>An appearance asset key is not a model, or a face or hairstyle does not fit its gender's rig.</summary>
    public const string AppearanceRig = "appearance.rig";
    /// <summary>An appearance colour is not <c>#RRGGBB</c>.</summary>
    public const string AppearanceColor = "appearance.color";
    /// <summary>An appearance default points at an option that does not exist (for that gender).</summary>
    public const string AppearanceDefault = "appearance.default";
    /// <summary>An NPC's look (T-1100) names an appearance id that is not in <c>appearance.yaml</c> or not its gender's, or gives both a job and a cloth colour.</summary>
    public const string NpcLook = "npc.look";
    /// <summary>A theme manifest entry's <c>recolor</c> or <c>hides_hair</c> is wrong, or a job's look names a piece that is not a worn piece (T-706, <c>ThemeCheck</c>).</summary>
    public const string ThemeAppearance = "theme.appearance";
    /// <summary>An effect the effect runner cannot run where it stands (T-501, <c>EffectSupport</c>).</summary>
    public const string EffectUnsupported = "effect.unsupported";
    /// <summary>A theme manifest entry for worn equipment or a weapon clip is wrong, or a theme file is a Git LFS pointer (T-405, <c>ThemeCheck</c>).</summary>
    public const string EquipManifest = "theme.equip";
    /// <summary>A manifest variant (<c>variant_of</c>, T-224) is wrong: no base, a loop, a field that comes from the base, or a bad tint, scale or outline.</summary>
    public const string ThemeVariant = "theme.variant";
    /// <summary>A theme model breaks the theme contract (T-224, docs/THEMES.md): mesh names, skeleton, bones, facing or scale.</summary>
    public const string ThemeModel = "theme.model";
    /// <summary>An animation library breaks the theme contract (T-224): a required clip missing, a clip the file lacks, a track on a bone the rig lacks, another rig.</summary>
    public const string ThemeAnim = "theme.anim";
    /// <summary>A theme model is over an ARCHITECTURE §9 budget (T-224): triangles, materials or texture size.</summary>
    public const string ThemeBudget = "theme.budget";
    /// <summary>A theme manifest entry's atlas piece is wrong (T-1046, docs/THEMES.md "The UI atlas"): <c>region</c>, <c>margin</c>, <c>expand</c>, <c>density</c> or <c>tile</c> is malformed, or the piece lies outside its image.</summary>
    public const string ThemeAtlas = "theme.atlas";
    /// <summary>An effect recipe (<c>fx</c>, T-1092, docs/THEMES.md "Effect recipes") is malformed, the theme chain has no sprite sheet for it, or a vfx key content uses plays nothing.</summary>
    public const string ThemeEffect = "theme.effect";
    /// <summary>A theme model will not get the whole toon look (T-224): a see-through material, no outline directions, its origin off the ground (warning).</summary>
    public const string WarnThemeLook = "warn.theme_look";
    /// <summary>An item's worn visual key has no model file in the theme chain, so the missing model is drawn (warning, T-405).</summary>
    public const string WarnVisualFile = "warn.visual_file";
    /// <summary>A rule threw; this is a validator bug, reported so it cannot pass silently.</summary>
    public const string RuleCrashed = "validator.rule_crashed";

    /// <summary>File name differs from the id (warning).</summary>
    public const string WarnFileName = "warn.file_name";
    /// <summary>Item referenced by nothing (warning).</summary>
    public const string WarnUnusedItem = "warn.unused_item";
    /// <summary>Status referenced by nothing (warning).</summary>
    public const string WarnUnusedStatus = "warn.unused_status";
    /// <summary>Skill not in any job tree (warning).</summary>
    public const string WarnSkillNoJob = "warn.skill_no_job";
    /// <summary>Dialogue node not reachable from start (warning).</summary>
    public const string WarnDialogueUnreachable = "warn.dialogue_unreachable";
    /// <summary>Monster spawned by no map grid and no summon effect (warning).</summary>
    public const string WarnMonsterNotSpawned = "warn.monster_not_spawned";
    /// <summary>NPC placed by no map grid (warning).</summary>
    public const string WarnNpcNotPlaced = "warn.npc_not_placed";
    /// <summary>Percent modifier with a constant value of -100 or less (warning).</summary>
    public const string WarnModifierPercentFloor = "warn.modifier_percent_floor";
    /// <summary>A YAML document does not match its generated JSON Schema.</summary>
    public const string SchemaViolation = "schema.violation";
}
