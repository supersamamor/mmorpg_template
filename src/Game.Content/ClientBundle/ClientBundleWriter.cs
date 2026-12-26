using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Game.Shared.ClientContent;
using Game.Shared.World;

namespace Game.Content.ClientExport;

/// <summary>The canonical bytes of a client bundle file and its content hash.</summary>
/// <param name="Hash">The content hash: SHA-256, lowercase hex, over <see cref="ClientBundleWriter.HashedBytes"/>.</param>
/// <param name="FileBytes">The file: the same JSON with <c>content_hash</c> added after <c>format_version</c>, then one <c>\n</c>.</param>
public sealed record ClientBundleFile(string Hash, byte[] FileBytes);

/// <summary>
/// Writes a client bundle as canonical JSON and hashes it. Canonical means: the same bytes for the same bundle on any machine. Compact
/// (no whitespace), UTF-8 without a BOM, properties in a fixed order, lists in bundle order (the builder sorts by id), integers only (no
/// floating point anywhere), non-ASCII text escaped as <c>\uXXXX</c>, optional values left out when null, and a single <c>\n</c> at the
/// end of the file. Written by hand: no reflection and no culture-dependent formatting.
/// </summary>
public static class ClientBundleWriter
{
    /// <summary>The bytes the hash covers: the whole bundle JSON without the <c>content_hash</c> property and without the final <c>\n</c>.</summary>
    public static byte[] HashedBytes(ClientBundle bundle) => Write(bundle, null);

    /// <summary>The content hash of <paramref name="bundle"/>: SHA-256 over <see cref="HashedBytes"/>, lowercase hex.</summary>
    public static string ComputeHash(ClientBundle bundle) => Hex(SHA256.HashData(HashedBytes(bundle)));

    /// <summary>The file for <paramref name="bundle"/>: its hash and the bytes to write.</summary>
    public static ClientBundleFile Export(ClientBundle bundle)
    {
        var hash = ComputeHash(bundle);
        var body = Write(bundle, hash);
        var file = new byte[body.Length + 1];
        body.CopyTo(file, 0);
        file[body.Length] = (byte)'\n';
        return new ClientBundleFile(hash, file);
    }

    private static string Hex(byte[] bytes)
    {
        var text = new StringBuilder(bytes.Length * 2);
        foreach (var b in bytes) text.Append(b.ToString("x2", System.Globalization.CultureInfo.InvariantCulture));
        return text.ToString();
    }

    private static byte[] Write(ClientBundle bundle, string? hash)
    {
        var output = new ArrayBufferWriter<byte>(64 * 1024);
        using (var w = new Utf8JsonWriter(output, new JsonWriterOptions { Indented = false }))
        {
            w.WriteStartObject();
            w.WriteNumber("format_version", bundle.FormatVersion);
            if (hash is not null) w.WriteString("content_hash", hash);
            w.WriteString("currency_name", bundle.CurrencyName);
            if (bundle.UnarmedAttackRange > 0) w.WriteNumber("unarmed_attack_range", bundle.UnarmedAttackRange);   // T-1063
            Strings(w, "elements", bundle.Elements);
            Strings(w, "stats", bundle.Stats);
            Array(w, "items", bundle.Items, Item);
            Array(w, "skills", bundle.Skills, Skill);
            Array(w, "jobs", bundle.Jobs, Job);
            Array(w, "statuses", bundle.Statuses, Status);
            Array(w, "monsters", bundle.Monsters, Monster);
            Array(w, "npcs", bundle.Npcs, Npc);
            Array(w, "quests", bundle.Quests, Quest);
            Array(w, "maps", bundle.Maps, Map);
            Array(w, "outfits", bundle.Outfits ?? [], Outfit);
            Strings(w, "guild_emblems", bundle.GuildEmblems ?? []);   // T-904
            Appearance(w, bundle.Appearance);
            Refine(w, bundle.Refine);
            w.WriteEndObject();
        }
        return output.WrittenSpan.ToArray();
    }

    private static void Array<T>(Utf8JsonWriter w, string name, IReadOnlyList<T> list, Action<Utf8JsonWriter, T> write)
    {
        w.WriteStartArray(name);
        foreach (var item in list)
        {
            w.WriteStartObject();
            write(w, item);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    private static void Strings(Utf8JsonWriter w, string name, IReadOnlyList<string> list)
    {
        w.WriteStartArray(name);
        foreach (var s in list) w.WriteStringValue(s);
        w.WriteEndArray();
    }

    private static void Opt(Utf8JsonWriter w, string name, string? value)
    {
        if (value is not null) w.WriteString(name, value);
    }

    private static void Cell(Utf8JsonWriter w, string name, GridCell cell)
    {
        w.WriteStartArray(name);
        w.WriteNumberValue(cell.X);
        w.WriteNumberValue(cell.Y);
        w.WriteEndArray();
    }

    private static void Item(Utf8JsonWriter w, ClientItem i)
    {
        w.WriteString("id", i.Id);
        w.WriteString("name", i.Name);
        Opt(w, "description", i.Description);
        w.WriteString("kind", i.Kind);
        Opt(w, "icon", i.IconAssetKey);
        Opt(w, "ground", i.GroundAssetKey);
        if (i.Slots.Count > 0) Strings(w, "slots", i.Slots);
        Opt(w, "weapon_type", i.WeaponType);
        Opt(w, "visual", i.VisualAssetKey);
        Opt(w, "use_sfx", i.UseSfx);
        Opt(w, "equip_sfx", i.EquipSfx);
        if (i.CardSlots > 0) w.WriteNumber("card_slots", i.CardSlots);
        if (i.Refinable) w.WriteBoolean("refinable", true);
        if (i.ConfirmUse) w.WriteBoolean("confirm_use", true);
        if (!i.Tradeable) w.WriteBoolean("untradeable", true);
        // T-1046: what the item sheet prints. Numbers only, worked out by the builder.
        if (i.Weight > 0) w.WriteNumber("weight", i.Weight);
        if (i.MinLevel > 0) w.WriteNumber("min_level", i.MinLevel);
        if (i.JobIds is { Count: > 0 } jobs) Strings(w, "jobs", jobs);
        if (i.WeaponAttack > 0) w.WriteNumber("weapon_attack", i.WeaponAttack);
        if (i.AttackRange > 0) w.WriteNumber("attack_range", i.AttackRange);   // T-1063
        if (i.Modifiers is { Count: > 0 } modifiers)
            Array(w, "modifiers", modifiers, (mw, m) =>
            {
                mw.WriteString("stat", m.Stat);
                mw.WriteString("op", m.Op);
                Numbers(mw, "amounts", m.Amounts);
            });
    }

    private static void Numbers(Utf8JsonWriter w, string name, IReadOnlyList<long> list)
    {
        w.WriteStartArray(name);
        foreach (var n in list) w.WriteNumberValue(n);
        w.WriteEndArray();
    }

    private static void Refine(Utf8JsonWriter w, ClientRefine? refine)
    {
        w.WriteStartObject("refine");
        w.WriteNumber("max_level", refine?.MaxLevel ?? 0);
        Array(w, "levels", refine?.Levels ?? [], (lw, l) =>
        {
            lw.WriteNumber("level", l.Level);
            lw.WriteNumber("success_percent", l.SuccessPercent);
            lw.WriteString("material", l.MaterialItemId);
            lw.WriteNumber("material_quantity", l.MaterialQuantity);
            lw.WriteString("failure", l.Failure);
        });
        w.WriteEndObject();
    }

    private static void Skill(Utf8JsonWriter w, ClientSkill s)
    {
        w.WriteString("id", s.Id);
        w.WriteString("name", s.Name);
        Opt(w, "description", s.Description);
        w.WriteNumber("max_level", s.MaxLevel);
        w.WriteBoolean("passive", s.Passive);
        w.WriteNumber("range", s.TargetRange);
        w.WriteBoolean("ground", s.TargetGround);
        w.WriteBoolean("friendly", s.TargetFriendly);
        Opt(w, "area_shape", s.AreaShape);
        if (s.AreaShape is not null) w.WriteNumber("area_radius", s.AreaRadius);
        if (s.CastTimeMs is { } cast) w.WriteNumber("cast_time_ms", cast);
        Opt(w, "animation", s.AnimationId);
        Opt(w, "icon", s.IconAssetKey);
        Opt(w, "vfx", s.VfxAssetKey);
        Opt(w, "sfx", s.SfxAssetKey);
        // T-1046: by level, one entry when every level is the same. Left out when there is nothing to show.
        if (s.SpCosts is { Count: > 0 } sp) Numbers(w, "sp_cost", sp);
        if (s.CurrencyCosts is { Count: > 0 } currency) Numbers(w, "currency_cost", currency);
        if (s.CooldownsMs is { Count: > 0 } cooldowns) Numbers(w, "cooldown_ms", cooldowns);
        if (s.CastTimesMs is { Count: > 0 } casts) Numbers(w, "cast_times_ms", casts);
    }

    private static void Job(Utf8JsonWriter w, ClientJob j)
    {
        w.WriteString("id", j.Id);
        w.WriteString("name", j.Name);
        Opt(w, "description", j.Description);
        Opt(w, "parent", j.ParentJobId);
        if (j.WeaponTypes.Count > 0) Strings(w, "weapon_types", j.WeaponTypes);
        Opt(w, "model", j.ModelAssetKey);
        Opt(w, "icon", j.IconAssetKey);
        Array(w, "skills", j.Skills, (jw, s) =>
        {
            jw.WriteString("skill", s.SkillId);
            if (s.MaxLevel is { } max) jw.WriteNumber("max_level", max);
            if (s.Requires.Count > 0)
                Array(jw, "requires", s.Requires, (rw, r) =>
                {
                    rw.WriteString("skill", r.SkillId);
                    rw.WriteNumber("level", r.Level);
                });
        });
        Opt(w, "cloth_color", j.ClothColor);
        if (j.Pieces is { Count: > 0 } pieces)
            Array(w, "pieces", pieces, (pw, p) =>
            {
                pw.WriteString("model", p.ModelAssetKey);
                Opt(pw, "gender", p.Gender);
                Opt(pw, "slot", p.Slot);
            });
    }

    private static void Appearance(Utf8JsonWriter w, ClientAppearance a)
    {
        w.WriteStartObject("appearance");
        Array(w, "genders", a.Genders, (gw, g) =>
        {
            gw.WriteString("gender", g.Gender);
            gw.WriteString("name", g.Name);
            gw.WriteString("body", g.BodyModelAssetKey);
            Array(gw, "faces", g.Faces, AppearanceOption);
            Array(gw, "hairstyles", g.Hairstyles, AppearanceOption);
            gw.WriteString("default_face", g.DefaultFaceId);
            gw.WriteString("default_hairstyle", g.DefaultHairstyleId);
        });
        Array(w, "skin_tones", a.SkinTones, ColorOption);
        w.WriteString("default_skin_tone", a.DefaultSkinToneId);
        Array(w, "hair_colors", a.HairColors, ColorOption);
        w.WriteString("default_hair_color", a.DefaultHairColorId);
        Opt(w, "start_job", a.StartJobId);
        w.WriteEndObject();
    }

    private static void AppearanceOption(Utf8JsonWriter w, ClientAppearanceOption o)
    {
        w.WriteString("id", o.Id);
        w.WriteString("name", o.Name);
        w.WriteString("model", o.ModelAssetKey);
    }

    private static void ColorOption(Utf8JsonWriter w, ClientColorOption o)
    {
        w.WriteString("id", o.Id);
        w.WriteString("name", o.Name);
        w.WriteString("color", o.Color);
    }

    private static void Outfit(Utf8JsonWriter w, ClientOutfit o)
    {
        w.WriteString("id", o.Id);
        w.WriteString("name", o.Name);
        Opt(w, "description", o.Description);
        w.WriteString("icon", o.IconAssetKey);
        if (o.TakesColors.Count > 0) Strings(w, "takes_colors", o.TakesColors);
        Array(w, "pieces", o.Pieces, (pw, p) =>
        {
            pw.WriteString("slot", p.Slot);
            pw.WriteString("model", p.ModelAssetKey);
            Opt(pw, "gender", p.Gender);
        });
    }

    private static void Status(Utf8JsonWriter w, ClientStatus s)
    {
        w.WriteString("id", s.Id);
        w.WriteString("name", s.Name);
        Opt(w, "description", s.Description);
        w.WriteBoolean("debuff", s.Debuff);
        Opt(w, "icon", s.IconAssetKey);
        Opt(w, "vfx", s.VfxAssetKey);
        if (s.AuraRadius > 0) w.WriteNumber("aura_radius", s.AuraRadius);   // T-1092 batch b
    }

    private static void Monster(Utf8JsonWriter w, ClientMonster m)
    {
        w.WriteString("id", m.Id);
        w.WriteString("name", m.Name);
        Opt(w, "model", m.ModelAssetKey);
        if (m.Sounds is { } sounds)
        {
            w.WriteStartObject("sounds");
            Opt(w, "aggro", sounds.Aggro);
            Opt(w, "hit", sounds.Hit);
            Opt(w, "die", sounds.Die);
            w.WriteEndObject();
        }
        if (m.Boss) w.WriteBoolean("boss", true);   // T-1046: the flag only
    }

    private static void Npc(Utf8JsonWriter w, ClientNpc n)
    {
        w.WriteString("id", n.Id);
        w.WriteString("name", n.Name);
        Opt(w, "title", n.Title);
        Opt(w, "model", n.ModelAssetKey);
        Opt(w, "portrait", n.PortraitAssetKey);
        if (n.Look is { } look)   // T-1100: the NPC on the player kit
        {
            w.WriteStartObject("look");
            w.WriteString("gender", look.Gender);
            w.WriteString("skin", look.Skin);
            w.WriteString("face", look.Face);
            w.WriteString("hair", look.Hair);
            w.WriteString("hair_color", look.HairColor);
            Opt(w, "cloth_color", look.ClothColor);
            if (look.Pieces.Count > 0) Strings(w, "pieces", look.Pieces);
            w.WriteEndObject();
        }
    }

    private static void Quest(Utf8JsonWriter w, ClientQuest q)
    {
        w.WriteString("id", q.Id);
        w.WriteString("name", q.Name);
        Opt(w, "description", q.Description);
        Opt(w, "giver", q.GiverNpcId);
        Strings(w, "steps", q.StepTexts);
    }

    private static void Map(Utf8JsonWriter w, ClientMap m)
    {
        w.WriteString("id", m.Id);
        w.WriteString("name", m.Name);
        w.WriteString("scene", m.SceneAssetKey);
        Opt(w, "music", m.MusicAssetKey);
        Opt(w, "ambience", m.AmbienceAssetKey);
        w.WriteNumber("width", m.Width);
        w.WriteNumber("height", m.Height);
        w.WriteString("cells", m.Cells);
        Array(w, "warps", m.Warps, (ww, p) =>
        {
            Cell(ww, "cell", p.Cell);
            ww.WriteString("map", p.TargetMapId);
            Cell(ww, "target", p.TargetCell);
        });
        Array(w, "npcs", m.Npcs, (nw, n) =>
        {
            nw.WriteString("npc", n.NpcId);
            Cell(nw, "cell", n.Cell);
            nw.WriteString("facing", n.Facing);
        });
        Array(w, "zones", m.Zones, (zw, z) =>
        {
            zw.WriteString("kind", z.Kind);
            zw.WriteStartArray("area");
            zw.WriteNumberValue(z.Area.X);
            zw.WriteNumberValue(z.Area.Y);
            zw.WriteNumberValue(z.Area.W);
            zw.WriteNumberValue(z.Area.H);
            zw.WriteEndArray();
            if (z.CameraDistanceScale is { } scale) zw.WriteNumber("camera", scale);   // T-1043: display data, only on a camera zone
            if (z.Team is { } team) zw.WriteNumber("team", team);   // T-1026: whose base it is, only on a team base
        });
    }
}
