using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Game.Shared.ClientContent;
using Game.Shared.World;

namespace Game.Client.Core.Bundle;

/// <summary>How reading a bundle ended.</summary>
public enum BundleStatus
{
    /// <summary>Read.</summary>
    Ok,

    /// <summary>A <c>format_version</c> this build does not know: refuse it (ARCHITECTURE §5.4).</summary>
    UnknownFormat,

    /// <summary>Not a bundle: unreadable JSON or missing fields.</summary>
    Corrupt,
}

/// <summary>One zone rectangle of a map.</summary>
public readonly struct MapZone
{
    /// <summary>Creates a zone.</summary>
    public MapZone(string kind, GridRect area, double cameraDistanceScale = 1, int team = 0)
    {
        Kind = kind;
        Area = area;
        CameraDistanceScale = cameraDistanceScale;
        Team = team;
    }

    /// <summary>A <c>team_base</c> zone's team (T-1026): 1 or 2; 0 for every other kind.</summary>
    public int Team { get; }

    /// <summary>A <c>camera</c> zone's distance scale (T-1043); 1 for every other kind.</summary>
    public double CameraDistanceScale { get; }

    /// <summary>A <c>ZoneKinds</c> term.</summary>
    public string Kind { get; }

    /// <summary>Its cells.</summary>
    public GridRect Area { get; }
}

/// <summary>An NPC's place on a map, from the display bundle (T-812).</summary>
/// <param name="NpcId">Which NPC (<c>npc.*</c>).</param>
/// <param name="Cell">Where it stands.</param>
public sealed record MapNpc(string NpcId, GridCell Cell);

/// <summary>A map's display data: size, cell flags and the cells worth showing.</summary>
public sealed class MapData
{
    internal MapData(string id, string name, string sceneKey, int width, int height, byte[] cells, IReadOnlyList<GridCell> warps, IReadOnlyList<MapZone> zones,
        string? musicKey = null, string? ambienceKey = null, IReadOnlyList<MapNpc>? npcs = null)
    {
        Npcs = npcs ?? Array.Empty<MapNpc>();
        MusicKey = musicKey;
        AmbienceKey = ambienceKey;
        Id = id;
        Name = name;
        SceneKey = sceneKey;
        Width = width;
        Height = height;
        Cells = cells;
        Warps = warps;
        Zones = zones;
    }

    /// <summary>Map id.</summary>
    public string Id { get; }

    /// <summary>Display name.</summary>
    public string Name { get; }

    /// <summary>The asset key of its visual scene.</summary>
    public string SceneKey { get; }

    /// <summary>The asset key of its music, or null.</summary>
    public string? MusicKey { get; }

    /// <summary>The asset key of its ambience loop, or null.</summary>
    public string? AmbienceKey { get; }

    /// <summary>Width in cells.</summary>
    public int Width { get; }

    /// <summary>Height in cells.</summary>
    public int Height { get; }

    /// <summary>One flag byte per cell, row-major.</summary>
    public byte[] Cells { get; }

    /// <summary>Warp cells.</summary>
    public IReadOnlyList<GridCell> Warps { get; }

    /// <summary>Zones.</summary>
    public IReadOnlyList<MapZone> Zones { get; }

    /// <summary>
    /// What the camera's distance is multiplied by for a character on this cell (T-1043): the scale of the <c>camera</c> zone holding it, 1 outside every one.
    /// Allocates nothing.
    /// </summary>
    public double CameraScaleAt(int x, int y)
    {
        var zones = Zones;
        for (var i = 0; i < zones.Count; i++)
        {
            var zone = zones[i];
            if (zone.Kind != Game.Shared.Vocabulary.ZoneKinds.Camera) continue;
            var area = zone.Area;
            if (x >= area.X && y >= area.Y && x < area.X + area.W && y < area.Y + area.H) return zone.CameraDistanceScale;
        }
        return 1;
    }

    /// <summary>Where the map's NPCs stand (T-812: the minimap marks them; the bundle always had them).</summary>
    public IReadOnlyList<MapNpc> Npcs { get; }

    /// <summary>True for a walkable cell inside the map. For drawing only: the server decides where anyone can walk.</summary>
    public bool IsWalkable(int x, int y) => Inside(x, y) && (Cells[y * Width + x] & CellFlagBits.Walkable) != 0;

    /// <summary>True for a cell that blocks line of sight; anything outside the map does.</summary>
    public bool BlocksLos(int x, int y) => !Inside(x, y) || (Cells[y * Width + x] & CellFlagBits.BlocksLos) != 0;

    /// <summary>True when the cell is inside the map.</summary>
    public bool Inside(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;
}

/// <summary>
/// The packed client bundle (ARCHITECTURE §5.4): the part of it this client shows so far. Parsed with <see cref="JsonDocument"/>, with no
/// reflection, so it survives trimming and AOT. Fields a later task needs are read by that task.
/// </summary>
public sealed class DisplayBundle
{
    // Definition lists whose entries are display names: a view record's display_key is an id from one of these.
    private static readonly string[] NamedLists = { "items", "skills", "jobs", "statuses", "monsters", "npcs", "quests" };

    private readonly Dictionary<string, string> _names = new Dictionary<string, string>(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _models = new Dictionary<string, string>(StringComparer.Ordinal);
    private readonly Dictionary<string, string?[]> _monsterSounds = new Dictionary<string, string?[]>(StringComparer.Ordinal);
    private readonly Dictionary<string, string?[]> _itemSounds = new Dictionary<string, string?[]>(StringComparer.Ordinal);
    private readonly Dictionary<string, string?[]> _skillSounds = new Dictionary<string, string?[]>(StringComparer.Ordinal);
    private readonly SortedSet<string> _soundKeys = new SortedSet<string>(StringComparer.Ordinal);
    private readonly SortedSet<string> _modelKeys = new SortedSet<string>(StringComparer.Ordinal);
    private readonly HashSet<string> _jobModelKeys = new HashSet<string>(StringComparer.Ordinal);
    private readonly HashSet<string> _otherModelKeys = new HashSet<string>(StringComparer.Ordinal);
    private readonly HashSet<string> _bosses = new HashSet<string>(StringComparer.Ordinal);
    private readonly Dictionary<string, MapData> _maps = new Dictionary<string, MapData>(StringComparer.Ordinal);
    private readonly Dictionary<string, ItemDisplay> _items = new Dictionary<string, ItemDisplay>(StringComparer.Ordinal);
    private readonly Dictionary<string, StatusDisplay> _statuses = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SkillDisplay> _skills = new(StringComparer.Ordinal);
    private readonly Dictionary<string, JobDisplay> _jobs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<JobDisplay>> _jobChildren = new(StringComparer.Ordinal);
    private readonly Dictionary<string, NpcDisplay> _npcs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, QuestDisplay> _quests = new(StringComparer.Ordinal);
    private readonly Dictionary<string, JobLook> _jobLooks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, NpcLook> _npcLooks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ClientOutfit> _outfits = new(StringComparer.Ordinal);
    private readonly List<ClientOutfit> _outfitList = new();
    private readonly List<RefineStep> _refineSteps = new List<RefineStep>();

    private DisplayBundle(int formatVersion, string contentHash)
    {
        FormatVersion = formatVersion;
        ContentHash = contentHash;
    }

    /// <summary>The format version.</summary>
    public int FormatVersion { get; }

    /// <summary>The content hash, sent as <c>content</c> in <c>hello</c>.</summary>
    public string ContentHash { get; }

    /// <summary>The currency's display name (T-602, <c>balance.yaml</c> <c>currency_name</c>).</summary>
    public string CurrencyName { get; private set; } = string.Empty;

    /// <summary>The auto-attack range with no weapon, in cells (T-1063, <c>balance.yaml</c> <c>combat.player_attack_range</c>); 0 when the bundle does not say.</summary>
    public int UnarmedAttackRange { get; private set; }

    /// <summary>A quest's name, description, giver and step texts (T-602), or null for an id the bundle does not have.</summary>
    public QuestDisplay? Quest(string? questId) => questId is not null && _quests.TryGetValue(questId, out var quest) ? quest : null;

    /// <summary>The display name of a content id; the id itself if the bundle has none (never empty for a real key).</summary>
    public string NameOf(string? displayKey)
    {
        if (displayKey is null) return string.Empty;
        return _names.TryGetValue(displayKey, out var name) ? name : displayKey;
    }

    /// <summary>True when the bundle has a definition with this id.</summary>
    public bool IsKnownId(string id) => _names.ContainsKey(id);

    /// <summary>The model asset key a view record's <c>display_key</c> shows as (a job's body, a monster's or NPC's model, an item's ground visual), or null.</summary>
    public string? ModelKeyOf(string? displayKey) => displayKey is not null && _models.TryGetValue(displayKey, out var key) ? key : null;

    /// <summary>Every distinct model key the bundle names, in order (for preloading).</summary>
    public IReadOnlyCollection<string> ModelKeys => _modelKeys;

    /// <summary>True when only jobs name this model key (T-711): a job model is drawn only when a character's body is missing (ADR-002 row 311), so it need not be preloaded.</summary>
    public bool IsJobModelOnly(string key) => _jobModelKeys.Contains(key) && !_otherModelKeys.Contains(key);

    /// <summary>Every distinct sound key the bundle names (monster, item, skill and map sounds), for preloading.</summary>
    public IReadOnlyCollection<string> SoundKeys => _soundKeys;

    /// <summary>The sound key content gave a monster for <paramref name="slot"/> (0 aggro, 1 hit, 2 die), or null.</summary>
    public string? MonsterSound(string? displayKey, int slot) => displayKey is not null && _monsterSounds.TryGetValue(displayKey, out var keys) ? keys[slot] : null;

    /// <summary>The use sound of an item (0) or its equip sound (1), or null.</summary>
    public string? ItemSound(string? itemId, int slot) => itemId is not null && _itemSounds.TryGetValue(itemId, out var keys) ? keys[slot] : null;

    /// <summary>A skill's sound key, or null.</summary>
    public string? SkillSound(string? skillId) => skillId is not null && _skillSounds.TryGetValue(skillId, out var keys) ? keys[0] : null;

    /// <summary>True when the bundle marks the monster of this <c>display_key</c> as a boss (T-1046): the HUD draws the boss frame for it. A hint for drawing only.</summary>
    public bool IsBoss(string? displayKey) => displayKey is not null && _bosses.Contains(displayKey);

    /// <summary>The display keys of the monsters marked as bosses, in order (T-1046: the HUD's sample pictures name a real one).</summary>
    public IReadOnlyList<string> BossKeys => _bossKeys ??= _bosses.OrderBy(k => k, StringComparer.Ordinal).ToList();

    /// <summary>Every status id, in order (T-1046: for sample pictures).</summary>
    public IReadOnlyList<string> StatusIds => _statusIds ??= _statuses.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();

    /// <summary>Every skill id, in order (T-1046: for sample pictures).</summary>
    public IReadOnlyList<string> SkillIds => _skillIds ??= _skills.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();

    /// <summary>T-1046: every item id the bundle has, in a fixed order (the layout check's sample shop draws their icons).</summary>
    public IReadOnlyList<string> ItemIds => _itemIds ??= _items.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
    private List<string>? _itemIds;

    private List<string>? _bossKeys, _statusIds, _skillIds;

    /// <summary>A map's display data.</summary>
    public bool TryGetMap(string id, out MapData? map) => _maps.TryGetValue(id, out map);

    /// <summary>What the bundle says about an item (kind, icon, slots, weapon type, worn visual), or null for an id it does not know.</summary>
    public ItemDisplay? Item(string? itemId) => itemId is not null && _items.TryGetValue(itemId, out var item) ? item : null;

    /// <summary>A status's icon and vfx asset keys (T-501), or null for an id the bundle does not have.</summary>
    /// <summary>An NPC's name, title and portrait key for the dialogue panel (T-601), or null for an id the bundle does not have.</summary>
    public NpcDisplay? Npc(string? npcId) => npcId is not null && _npcs.TryGetValue(npcId, out var npc) ? npc : null;

    public StatusDisplay? Status(string? statusId) => statusId is not null && _statuses.TryGetValue(statusId, out var status) ? status : null;

    /// <summary>A skill's display and targeting data (T-502), or null for an id the bundle does not have.</summary>
    public SkillDisplay? Skill(string? skillId) => skillId is not null && _skills.TryGetValue(skillId, out var skill) ? skill : null;

    /// <summary>A job's display data and skill tree (T-502), or null for an id the bundle does not have.</summary>
    public JobDisplay? Job(string? jobId) => jobId is not null && _jobs.TryGetValue(jobId, out var job) ? job : null;

    /// <summary>The jobs whose parent is <paramref name="jobId"/>, in the bundle's order (T-1031: the skill panel's job list); empty for a job without any.</summary>
    public IReadOnlyList<JobDisplay> ChildJobs(string? jobId) =>
        jobId is not null && _jobChildren.TryGetValue(jobId, out var children) ? children : (IReadOnlyList<JobDisplay>)Array.Empty<JobDisplay>();

    /// <summary>What a job adds to a character's body (T-706); <see cref="JobLook.None"/> for an id the bundle does not have or a job that adds nothing.</summary>
    public JobLook JobLookOf(string? jobId) => jobId is not null && _jobLooks.TryGetValue(jobId, out var look) ? look : JobLook.None;

    /// <summary>An NPC's look on the player kit (T-1100), or null for an NPC drawn by its model (or an id the bundle does not have).</summary>
    public NpcLook? NpcLookOf(string? npcId) => npcId is not null && _npcLooks.TryGetValue(npcId, out var look) ? look : null;

    /// <summary>
    /// What a body's display key adds to it: a job's look for a player (<see cref="JobLookOf"/>), an NPC's cloth colour and pieces for an NPC with a look (T-1100).
    /// Ids are namespaced, so one never stands for the other.
    /// </summary>
    public JobLook BodyLookOf(string? displayKey) =>
        displayKey is not null && _npcLooks.TryGetValue(displayKey, out var npc) ? npc.Look : JobLookOf(displayKey);

    /// <summary>
    /// The appearance ids an entity is drawn with (T-1100): a player's own (<paramref name="own"/>, from the server), an NPC's from its look in the bundle (the same
    /// object every time, so a visual sees no change), else null (drawn by its model).
    /// </summary>
    public Game.Shared.Protocol.AppearanceRecord? LooksOf(string kind, string? displayKey, Game.Shared.Protocol.AppearanceRecord? own) =>
        kind == Game.Shared.Protocol.EntityKinds.Npc ? NpcLookOf(displayKey)?.Ids : own;

    private readonly List<string> _guildEmblems = new();

    /// <summary>The emblems a guild founder picks from (T-904): asset keys of the theme, in content order.</summary>
    public IReadOnlyList<string> GuildEmblems => _guildEmblems;

    /// <summary>The outfits (T-708), in id order.</summary>
    public IReadOnlyList<ClientOutfit> Outfits => _outfitList;

    /// <summary>An outfit, or null for an id the bundle does not have.</summary>
    public ClientOutfit? Outfit(string? outfitId) => outfitId is not null && _outfits.TryGetValue(outfitId, out var outfit) ? outfit : null;

    /// <summary>The character-creation options (T-706), or null in a bundle without them: characters are then drawn by their job's model.</summary>
    public ClientAppearance? Appearance { get; private set; }

    /// <summary>Every job id the bundle has, in id order (T-222: the scripted run's look gallery draws each job's model; no job id is in client code).</summary>
    public IReadOnlyList<string> JobIds => _jobs.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();

    /// <summary>The highest refine level (<c>refine.yaml</c>); 0 when nothing refines.</summary>
    public int RefineMaxLevel { get; private set; }

    /// <summary>The refine step that reaches <paramref name="level"/> (chance, material, failure outcome), or null when there is none.</summary>
    public RefineStep? RefineStepTo(int level) => level >= 1 && level <= _refineSteps.Count && level <= RefineMaxLevel ? _refineSteps[level - 1] : null;

    /// <summary>Reads a bundle file. The format version is checked first, so a newer shape is refused rather than misread.</summary>
    public static BundleStatus TryRead(ReadOnlySpan<byte> utf8, out DisplayBundle? bundle, out int formatVersion)
    {
        bundle = null;
        formatVersion = 0;
        try
        {
            var reader = new Utf8JsonReader(utf8);
            using var document = JsonDocument.ParseValue(ref reader);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("format_version", out var version) || !version.TryGetInt32(out formatVersion))
                return BundleStatus.Corrupt;
            if (formatVersion != ClientBundle.CurrentFormatVersion) return BundleStatus.UnknownFormat;

            var result = new DisplayBundle(formatVersion, root.GetProperty("content_hash").GetString() ?? throw new FormatException());
            foreach (var list in NamedLists)
            {
                // What an entity of this id looks like: a ground item's "ground" visual, or the "model" of a job (a player), monster or NPC.
                var modelField = list == "items" ? "ground" : "model";
                foreach (var entry in root.GetProperty(list).EnumerateArray())
                {
                    var id = Text(entry, "id");
                    result._names[id] = Text(entry, "name");
                    ReadSounds(result, list, id, entry);
                    if (list == "skills") result._skills[id] = ReadSkill(id, result._names[id], entry);
                    if (list == "jobs")
                    {
                        var job = ReadJob(id, result._names[id], entry);
                        result._jobs[id] = job;
                        if (job.Parent is { } parent)
                        {
                            if (!result._jobChildren.TryGetValue(parent, out var children)) result._jobChildren[parent] = children = new List<JobDisplay>();
                            children.Add(job);
                        }
                        result._jobLooks[id] = ReadJobLook(entry);
                    }
                    if (list == "items") result._items[id] = ReadItem(id, result._names[id], entry);
                    if (list == "monsters" && Flag(entry, "boss")) result._bosses.Add(id);   // T-1046
                    if (list == "npcs") result._npcs[id] = new NpcDisplay(id, result._names[id], OptionalText(entry, "title"), OptionalText(entry, "portrait"));
                    if (list == "npcs" && ReadNpcLook(entry) is { } npcLook) result._npcLooks[id] = npcLook;   // T-1100
                    if (list == "quests") result._quests[id] = ReadQuest(id, result._names[id], entry);
                    if (list == "statuses")
                        result._statuses[id] = new StatusDisplay(id, result._names[id], entry.TryGetProperty("debuff", out var debuff) && debuff.ValueKind == JsonValueKind.True,
                            OptionalText(entry, "icon"), OptionalText(entry, "vfx")) { AuraRadius = Math.Max(0, Int(entry, "aura_radius", 0)) };
                    if (entry.TryGetProperty(modelField, out var model) && model.ValueKind == JsonValueKind.String && model.GetString() is { Length: > 0 } key)
                    {
                        result._models[id] = key;
                        result._modelKeys.Add(key);
                        (list == "jobs" ? result._jobModelKeys : result._otherModelKeys).Add(key);
                    }
                }
            }
            foreach (var map in root.GetProperty("maps").EnumerateArray())
            {
                var data = ReadMap(map);
                if (data.MusicKey is not null) result._soundKeys.Add(data.MusicKey);
                if (data.AmbienceKey is not null) result._soundKeys.Add(data.AmbienceKey);
                result._maps[data.Id] = data;
                result._names[data.Id] = data.Name;
            }
            ReadRefine(result, root);
            ReadOutfits(result, root);
            if (root.TryGetProperty("guild_emblems", out var emblems) && emblems.ValueKind == JsonValueKind.Array)   // T-904
                foreach (var emblem in emblems.EnumerateArray())
                    if (emblem.GetString() is { Length: > 0 } key) result._guildEmblems.Add(key);
            result.Appearance = ReadAppearance(root);
            result.CurrencyName = OptionalText(root, "currency_name") ?? string.Empty;
            result.UnarmedAttackRange = Math.Max(0, Int(root, "unarmed_attack_range", 0));   // T-1063
            bundle = result;
            return BundleStatus.Ok;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            return BundleStatus.Corrupt;
        }
    }

    private static QuestDisplay ReadQuest(string id, string name, JsonElement entry)
    {
        var steps = new List<string>();
        if (entry.TryGetProperty("steps", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach (var step in list.EnumerateArray()) steps.Add(step.GetString() ?? string.Empty);
        return new QuestDisplay(id, name, OptionalText(entry, "description"), OptionalText(entry, "giver"), steps);
    }

    private static void ReadSounds(DisplayBundle bundle, string list, string id, JsonElement entry)
    {
        string?[]? keys = null;
        if (list == "monsters" && entry.TryGetProperty("sounds", out var sounds) && sounds.ValueKind == JsonValueKind.Object)
        {
            keys = new[] { OptionalText(sounds, "aggro"), OptionalText(sounds, "hit"), OptionalText(sounds, "die") };
        }
        else if (list == "items")
        {
            keys = new[] { OptionalText(entry, "use_sfx"), OptionalText(entry, "equip_sfx") };
        }
        else if (list == "skills")
        {
            keys = new[] { OptionalText(entry, "sfx") };
        }
        if (keys is null) return;
        foreach (var key in keys)
            if (key is not null) bundle._soundKeys.Add(key);
        (list == "monsters" ? bundle._monsterSounds : list == "items" ? bundle._itemSounds : bundle._skillSounds)[id] = keys;
    }

    private static ItemDisplay ReadItem(string id, string name, JsonElement entry)
    {
        var slots = new List<string>();
        if (entry.TryGetProperty("slots", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach (var slot in list.EnumerateArray())
                if (slot.GetString() is { Length: > 0 } text) slots.Add(text);
        return new ItemDisplay(id, name, OptionalText(entry, "kind") ?? string.Empty, OptionalText(entry, "icon"), slots, OptionalText(entry, "weapon_type"),
            OptionalText(entry, "visual"))
        {
            CardSlots = entry.TryGetProperty("card_slots", out var sockets) && sockets.ValueKind == JsonValueKind.Number ? Math.Max(0, sockets.GetInt32()) : 0,
            Refinable = entry.TryGetProperty("refinable", out var refinable) && refinable.ValueKind == JsonValueKind.True,
            ConfirmUse = entry.TryGetProperty("confirm_use", out var confirmUse) && confirmUse.ValueKind == JsonValueKind.True,
            Tradeable = !(entry.TryGetProperty("untradeable", out var untradeable) && untradeable.ValueKind == JsonValueKind.True),
            Description = OptionalText(entry, "description"),
            Weight = Math.Max(0, Int(entry, "weight", 0)),
            MinLevel = Math.Max(0, Int(entry, "min_level", 0)),
            Jobs = Texts(entry, "jobs"),
            WeaponAttack = Math.Max(0, Int(entry, "weapon_attack", 0)),
            AttackRange = Math.Max(0, Int(entry, "attack_range", 0)),
            Modifiers = ReadModifiers(entry),
        };
    }

    private static IReadOnlyList<ItemModifierLine> ReadModifiers(JsonElement entry)
    {
        if (!entry.TryGetProperty("modifiers", out var list) || list.ValueKind != JsonValueKind.Array) return Array.Empty<ItemModifierLine>();
        var lines = new List<ItemModifierLine>();
        foreach (var line in list.EnumerateArray())
        {
            var amounts = Numbers(line, "amounts");
            if (amounts.Count > 0) lines.Add(new ItemModifierLine(Text(line, "stat"), OptionalText(line, "op") ?? string.Empty, amounts));
        }
        return lines;
    }

    private static IReadOnlyList<string> Texts(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var list) || list.ValueKind != JsonValueKind.Array) return Array.Empty<string>();
        var texts = new List<string>();
        foreach (var text in list.EnumerateArray())
            if (text.GetString() is { Length: > 0 } value) texts.Add(value);
        return texts;
    }

    /// <summary>A list of whole numbers, or empty when the bundle has none under <paramref name="name"/>.</summary>
    private static IReadOnlyList<long> Numbers(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var list) || list.ValueKind != JsonValueKind.Array) return Array.Empty<long>();
        var numbers = new List<long>();
        foreach (var number in list.EnumerateArray()) numbers.Add(number.GetInt64());
        return numbers;
    }

    private static SkillDisplay ReadSkill(string id, string name, JsonElement entry) =>
        new(id, name, OptionalText(entry, "description"), Int(entry, "max_level", 1), Flag(entry, "passive"), Int(entry, "range", 0), Flag(entry, "ground"), Flag(entry, "friendly"),
            entry.TryGetProperty("cast_time_ms", out var cast) && cast.ValueKind == JsonValueKind.Number ? cast.GetInt32() : null, OptionalText(entry, "icon"))
        {
            SpCosts = Numbers(entry, "sp_cost"),
            CurrencyCosts = Numbers(entry, "currency_cost"),
            CooldownsMs = Numbers(entry, "cooldown_ms"),
            CastTimesMs = Numbers(entry, "cast_times_ms"),
            Animation = OptionalText(entry, "animation"),
            Vfx = OptionalText(entry, "vfx"),
            AreaRadius = OptionalText(entry, "area_shape") is null ? 0 : Int(entry, "area_radius", 0),
        };

    private static JobDisplay ReadJob(string id, string name, JsonElement entry)
    {
        var skills = new List<JobSkillDisplay>();
        if (entry.TryGetProperty("skills", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var skill in list.EnumerateArray())
            {
                var needs = new List<SkillNeed>();
                if (skill.TryGetProperty("requires", out var requires) && requires.ValueKind == JsonValueKind.Array)
                    foreach (var need in requires.EnumerateArray()) needs.Add(new SkillNeed(Text(need, "skill"), Int(need, "level", 1)));
                skills.Add(new JobSkillDisplay(Text(skill, "skill"), skill.TryGetProperty("max_level", out var max) && max.ValueKind == JsonValueKind.Number ? max.GetInt32() : null, needs));
            }
        }
        return new JobDisplay(id, name, OptionalText(entry, "description"), OptionalText(entry, "parent"), skills, OptionalText(entry, "icon"));
    }

    private static JobLook ReadJobLook(JsonElement entry)
    {
        var pieces = new List<ClientJobPiece>();
        if (entry.TryGetProperty("pieces", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach (var piece in list.EnumerateArray()) pieces.Add(new ClientJobPiece(Text(piece, "model"), OptionalText(piece, "gender"), OptionalText(piece, "slot")));
        var cloth = OptionalText(entry, "cloth_color");
        return cloth is null && pieces.Count == 0 ? JobLook.None : new JobLook(cloth, pieces);
    }

    /// <summary>An NPC's "look" (T-1100), or null when it has none.</summary>
    private static NpcLook? ReadNpcLook(JsonElement entry)
    {
        if (!entry.TryGetProperty("look", out var look) || look.ValueKind != JsonValueKind.Object) return null;
        var pieces = new List<ClientJobPiece>();
        if (look.TryGetProperty("pieces", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach (var piece in list.EnumerateArray())
                if (piece.GetString() is { Length: > 0 } key) pieces.Add(new ClientJobPiece(key, null, null));   // always drawn: an NPC wears no equipment
        var ids = new Game.Shared.Protocol.AppearanceRecord(Text(look, "gender"), Text(look, "skin"), Text(look, "face"), Text(look, "hair"), Text(look, "hair_color"));
        return new NpcLook(ids, new JobLook(OptionalText(look, "cloth_color"), pieces));
    }

    private static void ReadOutfits(DisplayBundle result, JsonElement root)
    {
        if (!root.TryGetProperty("outfits", out var all) || all.ValueKind != JsonValueKind.Array) return;
        foreach (var entry in all.EnumerateArray())
        {
            var pieces = new List<ClientOutfitPiece>();
            foreach (var piece in entry.GetProperty("pieces").EnumerateArray())
                pieces.Add(new ClientOutfitPiece(Text(piece, "slot"), Text(piece, "model"), OptionalText(piece, "gender")));
            var colors = new List<string>();
            if (entry.TryGetProperty("takes_colors", out var list) && list.ValueKind == JsonValueKind.Array)
                foreach (var color in list.EnumerateArray()) colors.Add(color.GetString() ?? string.Empty);
            var outfit = new ClientOutfit(Text(entry, "id"), Text(entry, "name"), OptionalText(entry, "description"), Text(entry, "icon"), colors, pieces);
            result._outfits[outfit.Id] = outfit;
            result._outfitList.Add(outfit);
            result._names[outfit.Id] = outfit.Name;
        }
    }

    private static ClientAppearance? ReadAppearance(JsonElement root)
    {
        if (!root.TryGetProperty("appearance", out var a) || a.ValueKind != JsonValueKind.Object) return null;
        var genders = new List<ClientGender>();
        foreach (var g in a.GetProperty("genders").EnumerateArray())
            genders.Add(new ClientGender(Text(g, "gender"), Text(g, "name"), Text(g, "body"), Options(g, "faces"), Options(g, "hairstyles"), Text(g, "default_face"), Text(g, "default_hairstyle")));
        if (genders.Count == 0) return null;
        return new ClientAppearance(genders, Colors(a, "skin_tones"), Text(a, "default_skin_tone"), Colors(a, "hair_colors"), Text(a, "default_hair_color"), OptionalText(a, "start_job"));

        static List<ClientAppearanceOption> Options(JsonElement gender, string name)
        {
            var options = new List<ClientAppearanceOption>();
            foreach (var o in gender.GetProperty(name).EnumerateArray()) options.Add(new ClientAppearanceOption(Text(o, "id"), Text(o, "name"), Text(o, "model")));
            return options;
        }

        static List<ClientColorOption> Colors(JsonElement appearance, string name)
        {
            var colors = new List<ClientColorOption>();
            foreach (var o in appearance.GetProperty(name).EnumerateArray()) colors.Add(new ClientColorOption(Text(o, "id"), Text(o, "name"), Text(o, "color")));
            return colors;
        }
    }

    private static int Int(JsonElement element, string name, int fallback) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : fallback;

    private static bool Flag(JsonElement element, string name) => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static void ReadRefine(DisplayBundle bundle, JsonElement root)
    {
        if (!root.TryGetProperty("refine", out var refine)) return;   // no refine steps: nothing is offered for refining
        bundle.RefineMaxLevel = refine.GetProperty("max_level").GetInt32();
        foreach (var level in refine.GetProperty("levels").EnumerateArray())
            bundle._refineSteps.Add(new RefineStep(level.GetProperty("level").GetInt32(), level.GetProperty("success_percent").GetInt32(), Text(level, "material"),
                level.GetProperty("material_quantity").GetInt32(), Text(level, "failure")));
    }

    private static MapData ReadMap(JsonElement map)
    {
        var width = map.GetProperty("width").GetInt32();
        var height = map.GetProperty("height").GetInt32();
        var cells = Convert.FromBase64String(Text(map, "cells"));
        if (width <= 0 || height <= 0 || cells.Length != width * height) throw new FormatException("map size and cells differ");
        var warps = new List<GridCell>();
        foreach (var warp in map.GetProperty("warps").EnumerateArray())
        {
            var cell = warp.GetProperty("cell");
            warps.Add(new GridCell(cell[0].GetInt32(), cell[1].GetInt32()));
        }
        var zones = new List<MapZone>();
        foreach (var zone in map.GetProperty("zones").EnumerateArray())
        {
            var area = zone.GetProperty("area");
            var camera = zone.TryGetProperty("camera", out var scale) && scale.ValueKind == JsonValueKind.Number ? scale.GetDouble() : 1;
            var team = zone.TryGetProperty("team", out var whose) && whose.ValueKind == JsonValueKind.Number ? whose.GetInt32() : 0;   // T-1026
            zones.Add(new MapZone(Text(zone, "kind"), new GridRect(area[0].GetInt32(), area[1].GetInt32(), area[2].GetInt32(), area[3].GetInt32()), camera, team));
        }
        var npcs = new List<MapNpc>();
        if (map.TryGetProperty("npcs", out var placed))
            foreach (var npc in placed.EnumerateArray())
            {
                var cell = npc.GetProperty("cell");
                npcs.Add(new MapNpc(Text(npc, "npc"), new GridCell(cell[0].GetInt32(), cell[1].GetInt32())));
            }
        return new MapData(Text(map, "id"), Text(map, "name"), Text(map, "scene"), width, height, cells, warps, zones, OptionalText(map, "music"), OptionalText(map, "ambience"), npcs);
    }

    private static string? OptionalText(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : null;

    private static string Text(JsonElement element, string name) => element.GetProperty(name).GetString() ?? throw new FormatException(name);
}

/// <summary>An item as the display bundle describes it (ARCHITECTURE §5.4): never effects or prices. Its weight, limits and stat lines are display hints (T-1046).</summary>
/// <param name="Id">Item id.</param>
/// <param name="Name">Display name.</param>
/// <param name="Kind">An "Item kinds" term.</param>
/// <param name="Icon">The icon's asset key, or null.</param>
/// <param name="Slots">Equipment slots it fits (card slots for a card).</param>
/// <param name="WeaponType">A weapon's "Weapon types" term, or null.</param>
/// <param name="Visual">The worn visual's asset key (T-403 draws it), or null.</param>
public sealed record ItemDisplay(string Id, string Name, string Kind, string? Icon, IReadOnlyList<string> Slots, string? WeaponType, string? Visual)
{
    /// <summary>How many cards the equipment holds (0 for anything else).</summary>
    public int CardSlots { get; init; }

    /// <summary>True when the equipment can be refined.</summary>
    public bool Refinable { get; init; }

    /// <summary>Using it asks for confirmation first (a stat or skill reset, T-503).</summary>
    public bool ConfirmUse { get; init; }

    /// <summary>The trade window may offer it (T-903: content can mark an item as not tradeable). A hint only: the server decides.</summary>
    public bool Tradeable { get; init; } = true;

    /// <summary>Display text, or null.</summary>
    public string? Description { get; init; }

    /// <summary>What one unit weighs (T-1046); 0 when the bundle gives none. A hint: the server decides what can be carried.</summary>
    public int Weight { get; init; }

    /// <summary>The base level equipment asks for (T-1046); 0 for none. A hint: the server decides who may wear it.</summary>
    public int MinLevel { get; init; }

    /// <summary>The job ids that may wear the equipment (T-1046); empty for all. A hint: the server decides.</summary>
    public IReadOnlyList<string> Jobs { get; init; } = Array.Empty<string>();

    /// <summary>A weapon's own attack number (T-1046), for the item sheet's ATK line; 0 for none. The damage it makes is the server's to work out.</summary>
    public int WeaponAttack { get; init; }

    /// <summary>
    /// A weapon's auto-attack range in cells (T-1063), so the own character's predicted walk toward a tapped monster stops where the server's would; 0 for
    /// other kinds and in a bundle without it. A hint: the server decides when it is in range.
    /// </summary>
    public int AttackRange { get; init; }

    /// <summary>The stat lines of equipment or of a card (T-1046), in content order; empty for none.</summary>
    public IReadOnlyList<ItemModifierLine> Modifiers { get; init; } = Array.Empty<ItemModifierLine>();
}

/// <summary>One stat line of an item (T-1046): numbers from the bundle, for the item sheet. The server applies the item's own modifiers.</summary>
/// <param name="Stat">The stat id.</param>
/// <param name="Op">A "Modifier ops" term: <c>flat</c>, <c>percent</c> or <c>override</c>.</param>
/// <param name="Amounts">One entry when the amount is the same at every refine level; else one per refine level from 0.</param>
public sealed record ItemModifierLine(string Stat, string Op, IReadOnlyList<long> Amounts)
{
    /// <summary>The amount at refine level <paramref name="refine"/> (the last entry beyond the list, the first below 0); 0 for an empty line.</summary>
    public long AmountAt(int refine) => ByStep.At(Amounts, refine) ?? 0;
}

/// <summary>Reads the bundle's by-step lists (T-1046): one entry means every step, else one entry per step.</summary>
public static class ByStep
{
    /// <summary>The entry of 0-based <paramref name="index"/>, held inside the list; null for an empty or missing list.</summary>
    public static long? At(IReadOnlyList<long>? list, int index)
    {
        if (list is null || list.Count == 0) return null;
        return list[Math.Min(Math.Max(index, 0), list.Count - 1)];
    }
}

/// <summary>One refine step as the bundle shows it (ARCHITECTURE §5.4): what a player needs to decide, never more.</summary>
/// <param name="Level">The level it reaches.</param>
/// <param name="SuccessPercent">Chance of success in whole percent.</param>
/// <param name="Material">The material item id it uses up.</param>
/// <param name="Quantity">How many units of it.</param>
/// <param name="Failure">A "Refine failures" term: <c>keep</c>, <c>down</c> or <c>break</c>.</param>
public sealed record RefineStep(int Level, int SuccessPercent, string Material, int Quantity, string Failure);

/// <summary>What the client shows of a status (T-501): its name, whether it is a debuff, its icon and its vfx asset keys (theme data, resolved by the theme chain, §7.7).</summary>
/// <summary>An NPC for the dialogue panel: name, title under it, and the portrait asset key (the panel falls back to a letter when the theme has none).</summary>
public sealed record NpcDisplay(string Id, string Name, string? Title, string? Portrait);

/// <summary>A quest as the quest log shows it (T-602): name, description, the giver NPC id and each step's text. Objectives, counts and rewards are server-only.</summary>
public sealed record QuestDisplay(string Id, string Name, string? Description, string? Giver, IReadOnlyList<string> Steps)
{
    /// <summary>Step <paramref name="index"/>'s text (0-based), or empty.</summary>
    public string Step(int index) => index >= 0 && index < Steps.Count ? Steps[index] : string.Empty;
}

public sealed record StatusDisplay(string Id, string Name, bool Debuff, string? IconKey, string? VfxKey)
{
    /// <summary>T-1092 batch b: how far the status's aura reaches in cells (a square, Chebyshev), 0 when it has none: the ring drawn round its bearer.</summary>
    public int AuraRadius { get; init; }
}

/// <summary>
/// A skill as the display bundle describes it (T-502): never effect numbers. Its costs and timings by level are display hints (T-1046): the content's
/// own number at each level, before what the character's stats change (<c>sp_cost_mod</c>, <c>cooldown_mod</c>, <c>cast_time_mod</c>). The server decides.
/// </summary>
/// <param name="Id">Skill id.</param>
/// <param name="Name">Display name.</param>
/// <param name="Description">Display text, or null.</param>
/// <param name="MaxLevel">The skill's highest level.</param>
/// <param name="Passive">True for a passive skill (never cast).</param>
/// <param name="Range">Target range in cells; 0 targets the user.</param>
/// <param name="Ground">True to aim at a ground cell.</param>
/// <param name="Friendly">True to target allies.</param>
/// <param name="CastTimeMs">The cast time when the content gives a fixed number, else null.</param>
/// <param name="Icon">The icon's asset key, or null.</param>
public sealed record SkillDisplay(string Id, string Name, string? Description, int MaxLevel, bool Passive, int Range, bool Ground, bool Friendly, int? CastTimeMs, string? Icon)
{
    /// <summary>True when the skill acts on the caster without aiming (range 0, not a ground skill).</summary>
    public bool OnSelf => !Ground && Range <= 0;

    /// <summary>SP cost by level (T-1046): one entry for every level, or one per level from 1; empty when it costs none or the bundle does not say.</summary>
    public IReadOnlyList<long> SpCosts { get; init; } = Array.Empty<long>();

    /// <summary>Currency cost per use by level (T-1046), same shape; empty when it costs none.</summary>
    public IReadOnlyList<long> CurrencyCosts { get; init; } = Array.Empty<long>();

    /// <summary>Cooldown in milliseconds by level (T-1046), same shape; empty when it has none.</summary>
    public IReadOnlyList<long> CooldownsMs { get; init; } = Array.Empty<long>();

    /// <summary>Cast time in milliseconds by level (T-1046), only when it changes with the level; a fixed one is <see cref="CastTimeMs"/>.</summary>
    public IReadOnlyList<long> CastTimesMs { get; init; } = Array.Empty<long>();

    /// <summary>T-1090: the skill's <c>animation_id</c> (VOCABULARY "Animation ids"), or null: what its caster's model plays while the cast bar runs.</summary>
    public string? Animation { get; init; }

    /// <summary>T-1092: the skill's vfx asset key, or null: what plays when it hits or is used (resolved through the theme chain, a recipe or a scene).</summary>
    public string? Vfx { get; init; }

    /// <summary>T-1092: the radius in cells of the skill's area (a square, Chebyshev), 0 when it has none: how far its burst's edge reaches.</summary>
    public int AreaRadius { get; init; }

    /// <summary>The SP a cast at <paramref name="level"/> costs before the character's own changes; 0 when it costs none or the bundle does not say.</summary>
    public int SpCostAt(int level) => (int)Math.Min(int.MaxValue, ByStep.At(SpCosts, level - 1) ?? 0);

    /// <summary>The currency a cast at <paramref name="level"/> costs; 0 for none.</summary>
    public long CurrencyCostAt(int level) => ByStep.At(CurrencyCosts, level - 1) ?? 0;

    /// <summary>The cooldown at <paramref name="level"/> in milliseconds before the character's own changes; 0 for none.</summary>
    public long CooldownMsAt(int level) => ByStep.At(CooldownsMs, level - 1) ?? 0;

    /// <summary>The cast time at <paramref name="level"/> in milliseconds: the by-level number, else the fixed one; null when the bundle has neither.</summary>
    public long? CastTimeMsAt(int level) => ByStep.At(CastTimesMs, level - 1) ?? CastTimeMs;
}

/// <summary>A skill that must be learned to a level first.</summary>
public sealed record SkillNeed(string SkillId, int Level);

/// <summary>One entry of a job's skill tree.</summary>
public sealed record JobSkillDisplay(string SkillId, int? MaxLevel, IReadOnlyList<SkillNeed> Requires);

/// <summary>A job and its skill tree (T-502); <c>Icon</c> is its icon's asset key (T-1031: the skill panel's job list), or null.</summary>
public sealed record JobDisplay(string Id, string Name, string? Description, string? Parent, IReadOnlyList<JobSkillDisplay> Skills, string? Icon = null);

/// <summary>What a job adds to a character's body (T-706, ARCHITECTURE 7.5.1): the colour of its cloth (<c>#RRGGBB</c>, or null) and its pieces.</summary>
public sealed record JobLook(string? ClothColor, IReadOnlyList<ClientJobPiece> Pieces)
{
    /// <summary>A job that adds nothing.</summary>
    public static readonly JobLook None = new JobLook(null, Array.Empty<ClientJobPiece>());
}

/// <summary>An NPC's look on the player kit (T-1100): its appearance ids and what is merged into its body (cloth colour and pieces, drawn like a job's).</summary>
/// <param name="Ids">Gender, skin, face, hairstyle and hair colour, as a player's appearance.</param>
/// <param name="Look">Its cloth colour and pieces.</param>
public sealed record NpcLook(Game.Shared.Protocol.AppearanceRecord Ids, JobLook Look);
