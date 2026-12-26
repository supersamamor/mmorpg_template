using System.Globalization;
using Game.Content.Registry;
using Game.Shared.ClientContent;
using Game.Shared.Definitions;
using Game.Shared.Formulas;
using Game.Shared.Skills;
using Game.Shared.Vocabulary;
using Game.Shared.World;

namespace Game.Content.ClientExport;

/// <summary>
/// Builds the client bundle from the loaded content (ARCHITECTURE §5.4). Every field is copied by hand into a client record: this is the
/// whitelist, so nothing reaches the client unless it is written here. Output is ordered by id, so it does not depend on load order.
/// </summary>
public static class ClientBundleBuilder
{
    /// <summary>Builds the bundle for <paramref name="content"/>.</summary>
    public static ClientBundle Build(ContentDatabase content) => new(
        ClientBundle.CurrentFormatVersion,
        content.Elements.Multipliers.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList(),
        Stats.All.Ordered.ToList(),
        content.Items.All.Select(i => Item(i, content.Refine.MaxLevel)).ToList(),
        content.Skills.All.Select(Skill).ToList(),
        content.Jobs.All.Select(Job).ToList(),
        content.Statuses.All.Select(s => new ClientStatus(s.Id, s.Name, s.Description, s.Debuff, s.IconAssetKey, s.VfxAssetKey,
            s.Auras.Count == 0 ? 0 : s.Auras.Max(a => a.Radius))).ToList(),   // T-1092 batch b: the aura ring's reach
        content.Monsters.All.Select(Monster).ToList(),
        content.Npcs.All.Select(n => new ClientNpc(n.Id, n.Name, n.Title, n.ModelAssetKey, n.PortraitAssetKey, NpcLook(n.Look, content))).ToList(),
        content.Quests.All.Select(q => new ClientQuest(q.Id, q.Name, q.Description, q.GiverNpcId, q.Steps.Select(s => s.Description ?? "").ToList())).ToList(),
        content.Maps.All.Select(m => Map(m, content.GetGrid(m.Id), content.Npcs.All.Where(n => !string.IsNullOrEmpty(n.ScheduleId)).Select(n => n.Id).ToHashSet(StringComparer.Ordinal))).ToList(),
        Appearance(content.Appearance, content.Balance.NewCharacter.StartJobId),
        new ClientRefine(content.Refine.MaxLevel, content.Refine.Levels.Select(l =>
            new ClientRefineLevel(l.Level, l.SuccessPercent, l.MaterialItemId, l.MaterialQuantity, l.Failure)).ToList()),
        content.Balance.CurrencyName,
        content.Outfits.All.Select(o => new ClientOutfit(o.Id, o.Name, o.Description, o.IconAssetKey, o.TakesColors.ToList(),
            o.Pieces.Select(p => new ClientOutfitPiece(p.Slot, p.ModelAssetKey, p.Gender)).ToList())).ToList(),
        content.Balance.Guild.Emblems.ToList(),
        Math.Max(0, content.Balance.Combat.PlayerAttackRange));   // T-1063: the reach a predicted walk toward a monster stops at

    private static ClientAppearance Appearance(AppearanceDef a, string startJobId) => new(
        Genders.All.Where(a.Genders.ContainsKey).Select(g =>
        {
            var d = a.Genders[g];
            return new ClientGender(g, d.Name, d.BodyModelAssetKey,
                d.Faces.Select(f => new ClientAppearanceOption(f.Id, f.Name, f.ModelAssetKey)).ToList(),
                d.Hairstyles.Select(h => new ClientAppearanceOption(h.Id, h.Name, h.ModelAssetKey)).ToList(),
                d.Default.FaceId, d.Default.HairstyleId);
        }).ToList(),
        a.SkinTones.Select(c => new ClientColorOption(c.Id, c.Name, c.Color)).ToList(), a.DefaultSkinToneId,
        a.HairColors.Select(c => new ClientColorOption(c.Id, c.Name, c.Color)).ToList(), a.DefaultHairColorId,
        startJobId.Length > 0 ? startJobId : null);

    private static ClientMonster Monster(MonsterDef monster)
    {
        var s = monster.Sounds;
        var sounds = s is null || (s.Aggro is null && s.Hit is null && s.Die is null) ? null : new ClientMonsterSounds(s.Aggro, s.Hit, s.Die);
        return new ClientMonster(monster.Id, monster.Name, monster.ModelAssetKey, sounds, monster.Boss);   // T-1046: the flag, nothing else of it
    }

    private static ClientItem Item(ItemDef item, int maxRefine)
    {
        // The kind enum's names are the vocabulary terms in PascalCase (single words), so lower-casing gives the ItemKinds term.
        var kind = item.Kind.ToString().ToLowerInvariant();
        var slots = item.Equip?.Slots ?? item.Card?.Slots ?? [];
        return new ClientItem(item.Id, item.Name, item.Description, kind, item.IconAssetKey, item.GroundAssetKey,
            slots.ToList(), item.Equip?.WeaponType, item.Equip?.VisualAssetKey, item.UseSfx, item.EquipSfx,
            item.Equip?.CardSlots ?? 0, item.Equip?.Refinable ?? false,
            item.Consumable?.Effects.Any(e => e is ResetStatsEffect or ResetSkillsEffect) ?? false, item.Tradeable,
            // T-1046: what the item sheet prints. Weight, the limits, and the stat lines as numbers.
            Math.Max(0, item.Weight), Math.Max(0, item.Equip?.MinBaseLevel ?? 0), item.Equip?.JobIds.ToList(),
            Modifiers(item.Equip?.Modifiers ?? item.Card?.Modifiers, item.Equip is { Refinable: true } ? Math.Max(0, maxRefine) : 0),
            Math.Max(0, item.Equip?.WeaponAtk ?? 0),
            item.Equip is { WeaponType: not null } weapon ? Math.Max(0, weapon.AttackRange) : 0);   // T-1063
    }

    private static readonly string[] LevelOnly = [FormulaVariables.SkillLevel];
    private static readonly string[] RefineOnly = [FormulaVariables.Refine];

    /// <summary>
    /// An item's stat lines (T-1046). A value is a formula on the server; here it is worked out at each refine level, 0 to
    /// <paramref name="maxRefine"/>, so the client gets numbers. A line whose value reads anything but <c>refine</c>, or is not a whole number,
    /// is left out: the client cannot work it out and must not try.
    /// </summary>
    private static List<ClientItemModifier>? Modifiers(IReadOnlyList<ModifierDef>? modifiers, int maxRefine)
    {
        if (modifiers is null || modifiers.Count == 0) return null;
        var lines = new List<ClientItemModifier>();
        foreach (var modifier in modifiers)
        {
            var amounts = ByStep(modifier.Value, FormulaVariables.Refine, RefineOnly, 0, maxRefine, whole: true, keepZero: true);
            // The op enum's names are the YAML terms in PascalCase (single words).
            if (amounts is not null) lines.Add(new ClientItemModifier(modifier.Stat, modifier.Op.ToString().ToLowerInvariant(), amounts));
        }
        return lines.Count == 0 ? null : lines;
    }

    /// <summary>
    /// A formula of one variable as a list of whole numbers (T-1046), one per step from <paramref name="from"/> to <paramref name="to"/>, or a single
    /// entry when every step gives the same. Null when the text is not a formula, reads another variable, or (with <paramref name="whole"/>) gives a
    /// number that is not whole; and, unless <paramref name="keepZero"/>, when it is 0 at every step. Without <paramref name="whole"/> a value is floored
    /// and never below 0, as <c>SkillRules</c> floors a cost and a cooldown.
    /// </summary>
    private static List<long>? ByStep(string text, string variable, string[] allowed, int from, int to, bool whole, bool keepZero)
    {
        if (Formula.Parse(text).Formula is not { } formula || !formula.Variables.IsSubsetOf(allowed)) return null;
        var context = new FormulaContext();
        var values = new List<long>();
        var same = true;
        for (var step = from; step <= Math.Max(from, to); step++)
        {
            context[variable] = step;
            var value = formula.Evaluate(context);
            if (double.IsNaN(value)) return null;
            if (whole && Math.Abs(value - Math.Round(value)) > 1e-9) return null;
            var number = whole ? (long)Math.Round(value) : (long)Math.Max(0, Math.Min(Math.Floor(value + 1e-9), SkillRules.MaxCurrencyCost));
            if (values.Count > 0 && number != values[0]) same = false;
            values.Add(number);
        }
        if (same) values.RemoveRange(1, values.Count - 1);
        return !keepZero && same && values[0] == 0 ? null : values;
    }

    private static List<long>? ByLevel(string text, int maxLevel) =>
        ByStep(text, FormulaVariables.SkillLevel, LevelOnly, 1, Math.Max(1, maxLevel), whole: false, keepZero: false);

    private static ClientSkill Skill(SkillDef skill)
    {
        var area = FindArea(skill.Effects);
        // A cast time that is a plain whole number is display data; anything else is a formula and stays on the server.
        int? cast = int.TryParse(skill.CastTimeMs.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var ms) ? ms : null;
        return new ClientSkill(skill.Id, skill.Name, skill.Description, skill.MaxLevel, skill.Passive,
            skill.Target.Range, skill.Target.Ground, skill.Target.Friendly,
            area is null ? null : ClientAreaShapes.Square, area?.Radius ?? 0, cast,
            skill.AnimationId, skill.IconAssetKey, skill.VfxAssetKey, skill.SfxAssetKey,
            // T-1046: costs and timings by level, as numbers. A passive skill is never cast, so it has none.
            skill.Passive ? null : ByLevel(skill.SpCost, skill.MaxLevel),
            skill.Passive ? null : ByLevel(skill.CurrencyCost, skill.MaxLevel),
            skill.Passive ? null : ByLevel(skill.CooldownMs, skill.MaxLevel),
            skill.Passive || cast is not null ? null : ByLevel(skill.CastTimeMs, skill.MaxLevel));
    }

    /// <summary>The first top-level <c>area</c> effect (the sample content wraps its effects in one).</summary>
    private static AreaEffect? FindArea(IReadOnlyList<EffectDef> effects)
    {
        foreach (var effect in effects)
        {
            if (effect is AreaEffect area) return area;
        }
        return null;
    }

    /// <summary>T-1100: an NPC's look as the client draws it; a lead's cloth colour is its job's, worked out here so the job id stays out of it.</summary>
    private static ClientNpcLook? NpcLook(NpcLookDef? look, ContentDatabase content) => look is null ? null
        : new ClientNpcLook(look.Gender, look.Skin, look.Face, look.Hair, look.HairColor,
            look.ClothColor ?? (look.JobId is { } job && content.Jobs.TryGet(job, out var def) ? def.Look.ClothColor : null), look.Pieces.Select(p => p.ModelAssetKey).ToList());

    private static ClientJob Job(JobDef job) => new(job.Id, job.Name, job.Description, job.ParentJobId, job.WeaponTypes.ToList(),
        job.ModelAssetKey, job.IconAssetKey,
        job.Skills.Select(s => new ClientJobSkill(s.SkillId, s.MaxLevel,
            s.Requires.Select(r => new ClientSkillRequirement(r.SkillId, r.Level)).ToList())).ToList(),
        job.Look.ClothColor, job.Look.Pieces.Select(p => new ClientJobPiece(p.ModelAssetKey, p.Gender, p.Slot)).ToList());

    private static ClientMap Map(MapDef map, MapGrid grid, HashSet<string> scheduled)
    {
        var cells = new byte[grid.Width * grid.Height];
        for (var y = 0; y < grid.Height; y++)
        {
            for (var x = 0; x < grid.Width; x++)
            {
                var flags = (byte)0;
                if (grid.IsWalkable(x, y)) flags |= CellFlagBits.Walkable;
                if (grid.BlocksLos(x, y)) flags |= CellFlagBits.BlocksLos;
                cells[y * grid.Width + x] = flags;
            }
        }
        return new ClientMap(map.Id, map.Name, map.SceneAssetKey, map.MusicAssetKey, map.AmbienceAssetKey, grid.Width, grid.Height, Convert.ToBase64String(cells),
            grid.Warps.Select(w => new ClientWarp(w.Cell, w.TargetMapId, w.TargetCell)).ToList(),
            // T-1017: an NPC that keeps a schedule is not always there, so the client is not told where it stands (its minimap would mark an empty cell); it sees the
            // NPC, like any entity, when the server shows it.
            grid.Npcs.Where(n => !scheduled.Contains(n.NpcId)).Select(n => new ClientNpcPlacement(n.NpcId, n.Cell, n.Facing)).ToList(),
            grid.Zones.Select(z => new ClientZone(z.Kind, z.Area, z.CameraDistanceScale, z.Team)).ToList());
    }
}
