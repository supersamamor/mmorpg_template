using System.Collections.Generic;
using Game.Shared.World;

namespace Game.Shared.ClientContent
{
    // The client bundle's records (ARCHITECTURE §5.4). A whitelist: every field here is display data, copied on purpose by
    // Game.Content/ClientBundle/ClientBundleBuilder. A field added to a server definition never appears here by itself.
    // Optional text and keys are null when the content has none; the JSON writer leaves them out.

    /// <summary>An item as the client shows it.</summary>
    /// <param name="Id">Item id.</param>
    /// <param name="Name">Display name.</param>
    /// <param name="Description">Display description, or null.</param>
    /// <param name="Kind">An <c>ItemKinds</c> term.</param>
    /// <param name="IconAssetKey">UI icon key, or null.</param>
    /// <param name="GroundAssetKey">Ground visual key, or null.</param>
    /// <param name="Slots">Equipment slots occupied (equip) or accepted (card); empty for other kinds.</param>
    /// <param name="WeaponType">A <c>WeaponTypes</c> term for weapons, else null.</param>
    /// <param name="VisualAssetKey">Worn visual key (equip), or null.</param>
    /// <param name="UseSfx">Use sound key, or null.</param>
    /// <param name="EquipSfx">Equip sound key, or null.</param>
    /// <param name="CardSlots">How many cards the equipment holds (0 for anything else), so the bag can show its free sockets.</param>
    /// <param name="Refinable">True when the equipment can be refined, so the bag can offer it.</param>
    /// <param name="ConfirmUse">True when using the item cannot be undone in a way the player should be warned about (T-503: a stat or skill reset), so the bag asks first.</param>
    /// <param name="Tradeable">False when content marks the item as not tradeable (T-903), so the trade window does not offer it.</param>
    /// <param name="Weight">What one unit weighs (T-1046), so the bag can say "too heavy" before the press; 0 is not written.</param>
    /// <param name="MinLevel">The base level equipment asks for (T-1046); 0 for none and for other kinds.</param>
    /// <param name="JobIds">The jobs that may wear the equipment (T-1046); null or empty for all and for other kinds.</param>
    /// <param name="Modifiers">The stat lines of equipment or of a card (T-1046), in content order; null or empty for none.</param>
    /// <param name="WeaponAttack">A weapon's own attack number (T-1046: the item sheet's ATK line and its comparison with the worn piece); 0 for none and for other kinds.</param>
    /// <param name="AttackRange">A weapon's auto-attack range in cells (T-1063: how far the own character's predicted walk toward a tapped monster goes); 0 for other kinds.</param>
    public sealed record ClientItem(
        string Id, string Name, string? Description, string Kind, string? IconAssetKey, string? GroundAssetKey,
        IReadOnlyList<string> Slots, string? WeaponType, string? VisualAssetKey, string? UseSfx, string? EquipSfx, int CardSlots = 0, bool Refinable = false, bool ConfirmUse = false,
        bool Tradeable = true, int Weight = 0, int MinLevel = 0, IReadOnlyList<string>? JobIds = null, IReadOnlyList<ClientItemModifier>? Modifiers = null, int WeaponAttack = 0,
        int AttackRange = 0);

    /// <summary>
    /// One stat line of an item (T-1046): display data, worked out when the bundle is built so the client gets numbers and never a formula. The server
    /// still applies the item's own modifiers; this is what the item sheet prints.
    /// </summary>
    /// <param name="Stat">The stat id.</param>
    /// <param name="Op">A "Modifier ops" term: <c>flat</c>, <c>percent</c> or <c>override</c>.</param>
    /// <param name="Amounts">One entry when the amount is the same at every refine level; else one per refine level, from 0 to the highest.</param>
    public sealed record ClientItemModifier(string Stat, string Op, IReadOnlyList<long> Amounts);

    /// <summary>
    /// The refine steps as far as the player needs them to decide (ARCHITECTURE §5.4, §6.8): the chance, the material and what a failure does. The whole
    /// <c>refine.yaml</c> is decision data, so nothing in it is held back.
    /// </summary>
    /// <param name="MaxLevel">Highest refine level (0: nothing refines).</param>
    /// <param name="Levels">One step per level, 1 to <paramref name="MaxLevel"/>.</param>
    public sealed record ClientRefine(int MaxLevel, IReadOnlyList<ClientRefineLevel> Levels);

    /// <summary>One refine step: the attempt that reaches <see cref="Level"/>.</summary>
    /// <param name="Level">The level it reaches.</param>
    /// <param name="SuccessPercent">Chance of success in whole percent.</param>
    /// <param name="MaterialItemId">The material item it uses up.</param>
    /// <param name="MaterialQuantity">How many units of it.</param>
    /// <param name="Failure">A "Refine failures" term: <c>keep</c>, <c>down</c> or <c>break</c>.</param>
    public sealed record ClientRefineLevel(int Level, int SuccessPercent, string MaterialItemId, int MaterialQuantity, string Failure);

    /// <summary>A skill's display and targeting info.</summary>
    /// <param name="Id">Skill id.</param>
    /// <param name="Name">Display name.</param>
    /// <param name="Description">Display description, or null.</param>
    /// <param name="MaxLevel">Highest level.</param>
    /// <param name="Passive">True for a passive skill.</param>
    /// <param name="TargetRange">Range in cells; 0 targets the user.</param>
    /// <param name="TargetGround">True to target a ground cell.</param>
    /// <param name="TargetFriendly">True to target allies.</param>
    /// <param name="AreaShape">A <see cref="ClientAreaShapes"/> term when the skill affects an area, else null.</param>
    /// <param name="AreaRadius">Area radius in cells (0 when <paramref name="AreaShape"/> is null).</param>
    /// <param name="CastTimeMs">Cast time when the content gives a fixed number, else null (a formula is server-only).</param>
    /// <param name="AnimationId">An <c>AnimationIds</c> term, or null.</param>
    /// <param name="IconAssetKey">UI icon key, or null.</param>
    /// <param name="VfxAssetKey">Effect key, or null.</param>
    /// <param name="SfxAssetKey">Sound key, or null.</param>
    /// <param name="SpCosts">SP cost by level (T-1046), see <see cref="ClientSkill"/> remarks; null when it is 0 at every level or not a number of <c>level</c> alone.</param>
    /// <param name="CurrencyCosts">Currency cost per use by level (T-1046), same shape; null when the skill costs none.</param>
    /// <param name="CooldownsMs">Cooldown in milliseconds by level (T-1046), same shape; null when it has none.</param>
    /// <param name="CastTimesMs">Cast time in milliseconds by level (T-1046), only when it changes with the level (a fixed one is <paramref name="CastTimeMs"/>); else null.</param>
    /// <remarks>
    /// The by-level lists (T-1046) are display hints: the formula's own number at each level, floored as the server floors it, before the caster's
    /// <c>sp_cost_mod</c>, <c>cooldown_mod</c> and <c>cast_time_mod</c>. One entry means the same at every level; else one entry per level, from 1 to
    /// <see cref="MaxLevel"/>. A formula that reads anything but <c>level</c> is not worked out and the list is left out. The server decides what a cast costs.
    /// </remarks>
    public sealed record ClientSkill(
        string Id, string Name, string? Description, int MaxLevel, bool Passive, int TargetRange, bool TargetGround, bool TargetFriendly,
        string? AreaShape, int AreaRadius, int? CastTimeMs, string? AnimationId, string? IconAssetKey, string? VfxAssetKey, string? SfxAssetKey,
        IReadOnlyList<long>? SpCosts = null, IReadOnlyList<long>? CurrencyCosts = null, IReadOnlyList<long>? CooldownsMs = null, IReadOnlyList<long>? CastTimesMs = null);

    /// <summary>Area shape terms of <see cref="ClientSkill.AreaShape"/>.</summary>
    public static class ClientAreaShapes
    {
        /// <summary>Every cell within the radius by Chebyshev distance.</summary>
        public const string Square = "square";
    }

    /// <summary>One entry of a job's skill tree.</summary>
    /// <param name="SkillId">Skill id.</param>
    /// <param name="MaxLevel">Highest level learnable in the job, or null for the skill's own maximum.</param>
    /// <param name="Requires">Skills to learn first.</param>
    public sealed record ClientJobSkill(string SkillId, int? MaxLevel, IReadOnlyList<ClientSkillRequirement> Requires);

    /// <summary>A skill at a minimum level.</summary>
    /// <param name="SkillId">Skill id.</param>
    /// <param name="Level">Minimum level.</param>
    public sealed record ClientSkillRequirement(string SkillId, int Level);

    /// <summary>A job and its skill tree layout.</summary>
    /// <param name="Id">Job id.</param>
    /// <param name="Name">Display name.</param>
    /// <param name="Description">Display description, or null.</param>
    /// <param name="ParentJobId">The job this one changes from, or null.</param>
    /// <param name="WeaponTypes">Usable weapon types (empty means all).</param>
    /// <param name="ModelAssetKey">Body model key, or null.</param>
    /// <param name="IconAssetKey">UI icon key, or null.</param>
    /// <param name="Skills">The skill tree, in content order.</param>
    /// <param name="ClothColor">The job's cloth colour as <c>#RRGGBB</c> (T-706), or null.</param>
    /// <param name="Pieces">The pieces the job adds to a character's body (T-706); null or empty for none.</param>
    public sealed record ClientJob(
        string Id, string Name, string? Description, string? ParentJobId, IReadOnlyList<string> WeaponTypes, string? ModelAssetKey,
        string? IconAssetKey, IReadOnlyList<ClientJobSkill> Skills, string? ClothColor = null, IReadOnlyList<ClientJobPiece>? Pieces = null);

    /// <summary>One piece of a job's look (T-706).</summary>
    /// <param name="ModelAssetKey">Piece model key.</param>
    /// <param name="Gender">A <c>Genders</c> term, or null for both.</param>
    /// <param name="Slot">The equipment slot whose worn equipment replaces it, or null.</param>
    public sealed record ClientJobPiece(string ModelAssetKey, string? Gender, string? Slot);

    /// <summary>An outfit as the wardrobe shows and draws it (T-708). An outfit has nothing else.</summary>
    /// <param name="Id">Outfit id.</param>
    /// <param name="Name">Display name.</param>
    /// <param name="Description">Display text.</param>
    /// <param name="IconAssetKey">Icon key.</param>
    /// <param name="TakesColors">The character's colours its pieces take (<c>AppearanceColorRoles</c> terms).</param>
    /// <param name="Pieces">Its pieces.</param>
    public sealed record ClientOutfit(string Id, string Name, string? Description, string IconAssetKey, IReadOnlyList<string> TakesColors, IReadOnlyList<ClientOutfitPiece> Pieces);

    /// <summary>One piece of an outfit (T-708).</summary>
    /// <param name="Slot">An <c>OutfitSlots</c> term.</param>
    /// <param name="ModelAssetKey">Piece model key.</param>
    /// <param name="Gender">A <c>Genders</c> term, or null for both.</param>
    public sealed record ClientOutfitPiece(string Slot, string ModelAssetKey, string? Gender);

    /// <summary>A status as the client shows it.</summary>
    /// <param name="Id">Status id.</param>
    /// <param name="Name">Display name.</param>
    /// <param name="Description">Display description, or null.</param>
    /// <param name="Debuff">True for a debuff, false for a buff.</param>
    /// <param name="IconAssetKey">UI icon key, or null.</param>
    /// <param name="VfxAssetKey">Looping effect key, or null.</param>
    /// <param name="AuraRadius">
    /// T-1092 batch b: how far the status's aura reaches in cells (a square, Chebyshev; the widest of its auras), 0 when it has none: where the client draws the ring
    /// round its bearer. Display data only: whom the aura covers and what it does stay on the server.
    /// </param>
    public sealed record ClientStatus(string Id, string Name, string? Description, bool Debuff, string? IconAssetKey, string? VfxAssetKey, int AuraRadius = 0);

    /// <summary>A monster's look and name. No stats, drops or AI.</summary>
    /// <param name="Id">Monster id (the <c>display_key</c> of its view records).</param>
    /// <param name="Name">Display name.</param>
    /// <param name="ModelAssetKey">Model key, or null.</param>
    /// <param name="Sounds">Sound keys, or null when the monster names none.</param>
    /// <param name="Boss">True for a boss (T-1046), so the HUD draws the boss frame; written only when true. Nothing else of the monster.</param>
    public sealed record ClientMonster(string Id, string Name, string? ModelAssetKey, ClientMonsterSounds? Sounds, bool Boss = false);

    /// <summary>A monster's own sound keys; each may be null (the theme default then applies).</summary>
    /// <param name="Aggro">Aggro sound key.</param>
    /// <param name="Hit">Hit sound key.</param>
    /// <param name="Die">Death sound key.</param>
    public sealed record ClientMonsterSounds(string? Aggro, string? Hit, string? Die);

    /// <summary>An NPC's name and look.</summary>
    /// <param name="Id">NPC id.</param>
    /// <param name="Name">Display name.</param>
    /// <param name="Title">Title under the name, or null.</param>
    /// <param name="ModelAssetKey">Model key, or null.</param>
    /// <param name="PortraitAssetKey">Portrait key, or null.</param>
    /// <param name="Look">The NPC as a person on the player kit (T-1100), or null to draw <paramref name="ModelAssetKey"/>.</param>
    public sealed record ClientNpc(string Id, string Name, string? Title, string? ModelAssetKey, string? PortraitAssetKey, ClientNpcLook? Look = null);

    /// <summary>
    /// An NPC's look (T-1100): display data only, drawn by the player merge. The cloth colour is worked out when the bundle is built (a lead's job colour), so no job
    /// id goes with it.
    /// </summary>
    /// <param name="Gender">A <c>Genders</c> term.</param>
    /// <param name="Skin">Skin tone id.</param>
    /// <param name="Face">Face id.</param>
    /// <param name="Hair">Hairstyle id.</param>
    /// <param name="HairColor">Hair colour id.</param>
    /// <param name="ClothColor">The cloth colour as <c>#RRGGBB</c>, or null to leave the cloth as painted.</param>
    /// <param name="Pieces">Piece model keys merged into the body, always drawn.</param>
    public sealed record ClientNpcLook(string Gender, string Skin, string Face, string Hair, string HairColor, string? ClothColor, IReadOnlyList<string> Pieces);

    /// <summary>A quest's display text. Objectives, prerequisites and rewards are server-only.</summary>
    /// <param name="Id">Quest id.</param>
    /// <param name="Name">Display name.</param>
    /// <param name="Description">Display description, or null.</param>
    /// <param name="GiverNpcId">Offering NPC, or null.</param>
    /// <param name="StepTexts">The display text of each step, in order (empty text where the content has none).</param>
    public sealed record ClientQuest(string Id, string Name, string? Description, string? GiverNpcId, IReadOnlyList<string> StepTexts);

    /// <summary>A warp the client can show.</summary>
    /// <param name="Cell">The warp's cell.</param>
    /// <param name="TargetMapId">The map it leads to.</param>
    /// <param name="TargetCell">The arrival cell.</param>
    public sealed record ClientWarp(GridCell Cell, string TargetMapId, GridCell TargetCell);

    /// <summary>An NPC placement.</summary>
    /// <param name="NpcId">NPC id.</param>
    /// <param name="Cell">Its cell.</param>
    /// <param name="Facing">A <c>Directions</c> term.</param>
    public sealed record ClientNpcPlacement(string NpcId, GridCell Cell, string Facing);

    /// <summary>A rule zone.</summary>
    /// <param name="Kind">A <c>ZoneKinds</c> term.</param>
    /// <param name="Area">The zone's cells.</param>
    /// <param name="CameraDistanceScale">A <c>camera</c> zone's distance scale (T-1043); null for every other kind, and then not written.</param>
    /// <param name="Team">A <c>team_base</c> zone's team (T-1026): 1 or 2; null for every other kind, and then not written.</param>
    public sealed record ClientZone(string Kind, GridRect Area, double? CameraDistanceScale = null, int? Team = null);

    /// <summary>A map's display data and layout. No spawns and no scene hash.</summary>
    /// <param name="Id">Map id.</param>
    /// <param name="Name">Display name.</param>
    /// <param name="SceneAssetKey">Scene key.</param>
    /// <param name="MusicAssetKey">Music key, or null.</param>
    /// <param name="AmbienceAssetKey">Ambience loop key, or null.</param>
    /// <param name="Width">Width in cells.</param>
    /// <param name="Height">Height in cells.</param>
    /// <param name="Cells">Base64 of <c>Width * Height</c> bytes, row-major; bit 0 walkable, bit 1 blocks line of sight (as in the grid file).</param>
    /// <param name="Warps">Warps.</param>
    /// <param name="Npcs">NPC placements.</param>
    /// <param name="Zones">Zones.</param>
    public sealed record ClientMap(
        string Id, string Name, string SceneAssetKey, string? MusicAssetKey, string? AmbienceAssetKey, int Width, int Height, string Cells,
        IReadOnlyList<ClientWarp> Warps, IReadOnlyList<ClientNpcPlacement> Npcs, IReadOnlyList<ClientZone> Zones);

    /// <summary>A face or hairstyle option of a gender.</summary>
    /// <param name="Id">Option id (<c>face.*</c> or <c>hair.*</c>).</param>
    /// <param name="Name">Display name.</param>
    /// <param name="ModelAssetKey">Model key.</param>
    public sealed record ClientAppearanceOption(string Id, string Name, string ModelAssetKey);

    /// <summary>A skin tone or hair colour.</summary>
    /// <param name="Id">Option id (<c>skin.*</c> or <c>haircolor.*</c>).</param>
    /// <param name="Name">Display name.</param>
    /// <param name="Color">Colour as <c>#RRGGBB</c>.</param>
    public sealed record ClientColorOption(string Id, string Name, string Color);

    /// <summary>What one gender offers at character creation.</summary>
    /// <param name="Gender">A <c>Genders</c> term.</param>
    /// <param name="Name">Display name.</param>
    /// <param name="BodyModelAssetKey">Body model key.</param>
    /// <param name="Faces">Faces, in content order.</param>
    /// <param name="Hairstyles">Hairstyles, in content order.</param>
    /// <param name="DefaultFaceId">Face a new character starts with.</param>
    /// <param name="DefaultHairstyleId">Hairstyle a new character starts with.</param>
    public sealed record ClientGender(
        string Gender, string Name, string BodyModelAssetKey, IReadOnlyList<ClientAppearanceOption> Faces,
        IReadOnlyList<ClientAppearanceOption> Hairstyles, string DefaultFaceId, string DefaultHairstyleId);

    /// <summary>The character-creation options (cosmetic only).</summary>
    /// <param name="Genders">One entry per gender, in <c>Genders</c> order.</param>
    /// <param name="SkinTones">Skin tone palette, in content order.</param>
    /// <param name="DefaultSkinToneId">Skin tone a new character starts with.</param>
    /// <param name="HairColors">Hair colour palette, in content order.</param>
    /// <param name="DefaultHairColorId">Hair colour a new character starts with.</param>
    /// <param name="StartJobId">The job a new character starts in, whose look the creation preview wears (T-706); null is written as none.</param>
    public sealed record ClientAppearance(
        IReadOnlyList<ClientGender> Genders, IReadOnlyList<ClientColorOption> SkinTones, string DefaultSkinToneId,
        IReadOnlyList<ClientColorOption> HairColors, string DefaultHairColorId, string? StartJobId = null);

    /// <summary>The whole client bundle (without its hash; the hash belongs to the file, see <c>ClientBundleWriter</c>).</summary>
    /// <param name="FormatVersion">The bundle format; the client refuses versions it does not know.</param>
    /// <param name="Elements">Element ids for labels, sorted.</param>
    /// <param name="Stats">Stat ids for labels: primary stats, then derived stats.</param>
    /// <param name="Items">Items, by id.</param>
    /// <param name="Skills">Skills, by id.</param>
    /// <param name="Jobs">Jobs, by id.</param>
    /// <param name="Statuses">Statuses, by id.</param>
    /// <param name="Monsters">Monsters, by id.</param>
    /// <param name="Npcs">NPCs, by id.</param>
    /// <param name="Quests">Quests, by id.</param>
    /// <param name="Maps">Maps, by id.</param>
    /// <param name="Appearance">Character-creation options.</param>
    /// <param name="Refine">The refine steps (chance, material, failure outcome); null is written as no levels.</param>
    /// <param name="CurrencyName">The currency's display name (<c>balance.yaml</c> <c>currency_name</c>, T-602): the bag shows the balance with it.</param>
    /// <param name="Outfits">Outfits, by id (T-708); null is written as none.</param>
    /// <param name="UnarmedAttackRange">The auto-attack range of a character with no weapon, in cells (<c>balance.yaml</c> <c>combat.player_attack_range</c>, T-1063); 0 is written as none.</param>
    /// <param name="GuildEmblems">The emblems a guild founder picks from (T-904, <c>balance.yaml</c> <c>guild.emblems</c>): asset keys of the theme, in content order; null is written as none.</param>
    public sealed record ClientBundle(
        int FormatVersion, IReadOnlyList<string> Elements, IReadOnlyList<string> Stats, IReadOnlyList<ClientItem> Items,
        IReadOnlyList<ClientSkill> Skills, IReadOnlyList<ClientJob> Jobs, IReadOnlyList<ClientStatus> Statuses,
        IReadOnlyList<ClientMonster> Monsters, IReadOnlyList<ClientNpc> Npcs,
        IReadOnlyList<ClientQuest> Quests, IReadOnlyList<ClientMap> Maps, ClientAppearance Appearance, ClientRefine? Refine = null, string CurrencyName = "",
        IReadOnlyList<ClientOutfit>? Outfits = null, IReadOnlyList<string>? GuildEmblems = null, int UnarmedAttackRange = 0)
    {
        /// <summary>
        /// The format this build writes and reads (7: the looks of jobs and the start job, T-706; 6: the currency's display name, T-602; 5: no dialogue graphs, they are server-run since T-601; 4: item card slots and
        /// refinable, and the refine steps, T-402).
        /// </summary>
        public const int CurrentFormatVersion = 8;
    }
}
