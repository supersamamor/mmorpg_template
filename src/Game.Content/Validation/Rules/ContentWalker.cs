using Game.Content.Registry;
using Game.Shared.Definitions;

namespace Game.Content.Validation.Rules;

/// <summary>The kind of definition an id is expected to point at.</summary>
internal enum RefKind { Job, Skill, Item, Monster, Status, Quest, Npc, Dialogue, Shop, Outfit, Schedule, Drop, Map, ExpTable }

/// <summary>An id used inside a definition. <see cref="Path"/> is in YAML key naming.</summary>
internal readonly record struct IdRef(string Owner, string Path, string Id, RefKind Kind);

/// <summary>An asset key used inside a definition. <see cref="Required"/> keys must not be empty.</summary>
internal readonly record struct AssetRef(string Owner, string Path, string? Key, bool Required);

/// <summary>A stat modifier used inside a definition.</summary>
internal readonly record struct ModifierRef(string Owner, string Path, ModifierDef Modifier);

/// <summary>An effect found inside a definition (the effects nested in an area, a chain, a random or a zone are flattened).</summary>
internal readonly record struct EffectRef(string Owner, string Path, EffectDef Effect);

/// <summary>
/// Single traversal of every definition, so each rule asks "what ids / assets / modifiers / effects are there"
/// instead of re-walking the records. Paths use YAML key naming. Adding a field to a definition that holds an
/// id, asset key, modifier or effect list means adding it here once.
/// </summary>
internal static class ContentWalker
{
    public static IEnumerable<EffectRef> Effects(ContentDatabase db)
    {
        foreach (var skill in db.Skills.All)
        {
            foreach (var e in Flatten(skill.Id, "effects", skill.Effects)) yield return e;
            foreach (var e in TriggerEffects(skill.Id, skill.Triggers)) yield return e;
        }
        foreach (var item in db.Items.All)
            if (item.Consumable is { } c)
                foreach (var e in Flatten(item.Id, "consumable.effects", c.Effects)) yield return e;
        foreach (var status in db.Statuses.All)
        {
            foreach (var e in Flatten(status.Id, "on_apply", status.OnApply)) yield return e;
            foreach (var e in Flatten(status.Id, "on_tick", status.OnTick)) yield return e;
            foreach (var e in Flatten(status.Id, "on_lethal", status.OnLethal)) yield return e;
            foreach (var e in Flatten(status.Id, "on_struck", status.OnStruck)) yield return e;
            foreach (var e in TriggerEffects(status.Id, status.Triggers)) yield return e;
        }
        foreach (var d in db.Dialogue.All)
            foreach (var (key, node) in d.Nodes.OrderBy(n => n.Key, StringComparer.Ordinal))
                for (var c = 0; c < node.Choices.Count; c++)
                    for (var a = 0; a < node.Choices[c].Actions.Count; a++)
                        if (node.Choices[c].Actions[a] is RunEffectsAction run)
                            foreach (var e in Flatten(d.Id, $"nodes.{key}.choices[{c}].actions[{a}].effects", run.Effects)) yield return e;
    }

    /// <summary>The effects of every trigger of a passive skill or a status (T-1006), at <c>triggers[i].effects[j]</c>.</summary>
    private static IEnumerable<EffectRef> TriggerEffects(string owner, IReadOnlyList<TriggerDef> triggers)
    {
        for (var i = 0; i < triggers.Count; i++)
            foreach (var e in Flatten(owner, $"triggers[{i}].effects", triggers[i].Effects)) yield return e;
    }

    /// <summary>Every trigger of a passive skill or a status (T-1006) with its owner and its path.</summary>
    public static IEnumerable<(string Owner, string Path, TriggerDef Trigger)> Triggers(ContentDatabase db)
    {
        foreach (var skill in db.Skills.All)
            for (var i = 0; i < skill.Triggers.Count; i++) yield return (skill.Id, $"triggers[{i}]", skill.Triggers[i]);
        foreach (var status in db.Statuses.All)
            for (var i = 0; i < status.Triggers.Count; i++) yield return (status.Id, $"triggers[{i}]", status.Triggers[i]);
    }

    /// <summary>Every aura of a passive skill or a status (T-1007) with its owner and its path.</summary>
    public static IEnumerable<(string Owner, string Path, AuraDef Aura)> Auras(ContentDatabase db)
    {
        foreach (var skill in db.Skills.All)
            for (var i = 0; i < skill.Auras.Count; i++) yield return (skill.Id, $"auras[{i}]", skill.Auras[i]);
        foreach (var status in db.Statuses.All)
            for (var i = 0; i < status.Auras.Count; i++) yield return (status.Id, $"auras[{i}]", status.Auras[i]);
    }

    /// <summary>
    /// The effect lists an effect carries, with their paths: an <c>area</c>'s and a <c>chain</c>'s <c>effects</c>, each choice of a <c>random</c>,
    /// and a <c>zone</c>'s <c>on_enter</c>, <c>on_tick</c> and <c>on_expire</c> (T-1008). Empty for every other effect.
    /// </summary>
    public static IEnumerable<(string Path, IReadOnlyList<EffectDef> Effects)> Children(string path, EffectDef effect)
    {
        switch (effect)
        {
            case AreaEffect area:
                yield return (path + ".effects", area.Effects);
                break;
            case ChainEffect chain:
                yield return (path + ".effects", chain.Effects);
                break;
            case RandomEffect random:
                for (var c = 0; c < random.Choices.Count; c++)
                    if (random.Choices[c] is { } choice) yield return ($"{path}.choices[{c}].effects", choice.Effects);
                break;
            case ZoneEffect zone:
                yield return (path + ".on_enter", zone.OnEnter);
                yield return (path + ".on_tick", zone.OnTick);
                yield return (path + ".on_expire", zone.OnExpire);
                break;
        }
    }

    private static IEnumerable<EffectRef> Flatten(string owner, string path, IReadOnlyList<EffectDef> effects)
    {
        for (var i = 0; i < effects.Count; i++)
        {
            var p = $"{path}[{i}]";
            yield return new EffectRef(owner, p, effects[i]);
            foreach (var (at, children) in Children(p, effects[i]))
                foreach (var nested in Flatten(owner, at, children)) yield return nested;
        }
    }

    public static IEnumerable<ModifierRef> Modifiers(ContentDatabase db)
    {
        foreach (var job in db.Jobs.All)
            for (var i = 0; i < job.StatBonuses.Count; i++)
                yield return new ModifierRef(job.Id, $"stat_bonuses[{i}]", job.StatBonuses[i]);
        foreach (var skill in db.Skills.All)
            for (var i = 0; i < skill.PassiveModifiers.Count; i++)
                yield return new ModifierRef(skill.Id, $"passive_modifiers[{i}]", skill.PassiveModifiers[i]);
        foreach (var item in db.Items.All)
        {
            if (item.Equip is { } eq)
                for (var i = 0; i < eq.Modifiers.Count; i++)
                    yield return new ModifierRef(item.Id, $"equip.modifiers[{i}]", eq.Modifiers[i]);
            if (item.Card is { } card)
                for (var i = 0; i < card.Modifiers.Count; i++)
                    yield return new ModifierRef(item.Id, $"card.modifiers[{i}]", card.Modifiers[i]);
        }
        foreach (var e in Effects(db))
            if (e.Effect is ModifyStatEffect m) yield return new ModifierRef(e.Owner, e.Path + ".modifier", m.Modifier);
    }

    public static IEnumerable<IdRef> Refs(ContentDatabase db)
    {
        foreach (var job in db.Jobs.All)
        {
            if (!string.IsNullOrEmpty(job.ParentJobId)) yield return new(job.Id, "parent_job_id", job.ParentJobId!, RefKind.Job);
            yield return new(job.Id, "job_exp_table_id", job.JobExpTableId, RefKind.ExpTable);
            for (var i = 0; i < job.Requirements.QuestIds.Count; i++)
                yield return new(job.Id, $"requirements.quest_ids[{i}]", job.Requirements.QuestIds[i], RefKind.Quest);
            for (var i = 0; i < job.Skills.Count; i++)
            {
                yield return new(job.Id, $"skills[{i}].skill_id", job.Skills[i].SkillId, RefKind.Skill);
                for (var j = 0; j < job.Skills[i].Requires.Count; j++)
                    yield return new(job.Id, $"skills[{i}].requires[{j}].skill_id", job.Skills[i].Requires[j].SkillId, RefKind.Skill);
            }
        }

        foreach (var e in Effects(db))
        {
            switch (e.Effect)
            {
                case ApplyStatusEffect a: yield return new(e.Owner, e.Path + ".status_id", a.StatusId, RefKind.Status); break;
                case RemoveStatusEffect r:
                    for (var i = 0; i < r.StatusIds.Count; i++)
                        yield return new(e.Owner, $"{e.Path}.status_ids[{i}]", r.StatusIds[i], RefKind.Status);
                    break;
                case SummonEffect s: yield return new(e.Owner, e.Path + ".monster_id", s.MonsterId, RefKind.Monster); break;
                case TeleportEffect t when !string.IsNullOrEmpty(t.MapId): yield return new(e.Owner, e.Path + ".map_id", t.MapId!, RefKind.Map); break;
                case DamageEffect { StacksOf: { Length: > 0 } of }: yield return new(e.Owner, e.Path + ".stacks_of", of, RefKind.Status); break;
                case HealEffect { StacksOf: { Length: > 0 } of }: yield return new(e.Owner, e.Path + ".stacks_of", of, RefKind.Status); break;
                case RestoreSpEffect { StacksOf: { Length: > 0 } of }: yield return new(e.Owner, e.Path + ".stacks_of", of, RefKind.Status); break;
                case ReduceCooldownEffect { SkillId: { Length: > 0 } skillId }: yield return new(e.Owner, e.Path + ".skill_id", skillId, RefKind.Skill); break;
            }
        }

        foreach (var (owner, path, trigger) in Triggers(db))
            if (!string.IsNullOrEmpty(trigger.StacksOf)) yield return new(owner, path + ".stacks_of", trigger.StacksOf!, RefKind.Status);

        foreach (var (owner, path, aura) in Auras(db))
            if (!string.IsNullOrEmpty(aura.StatusId)) yield return new(owner, path + ".status_id", aura.StatusId, RefKind.Status);   // an empty one is the effect rule's error

        foreach (var item in db.Items.All)
            if (item.Equip is { } eq)
                for (var i = 0; i < eq.JobIds.Count; i++)
                    yield return new(item.Id, $"equip.job_ids[{i}]", eq.JobIds[i], RefKind.Job);

        foreach (var m in db.Monsters.All)
        {
            for (var i = 0; i < m.DropTableIds.Count; i++)
                yield return new(m.Id, $"drop_table_ids[{i}]", m.DropTableIds[i], RefKind.Drop);
            for (var i = 0; i < m.Ai.Skills.Count; i++)
                yield return new(m.Id, $"ai.skills[{i}].skill_id", m.Ai.Skills[i].SkillId, RefKind.Skill);
            for (var p = 0; p < m.Phases.Count; p++)   // T-1018: the skills a phase uses
                for (var i = 0; i < m.Phases[p].Skills.Count; i++)
                    yield return new(m.Id, $"phases[{p}].skills[{i}].skill_id", m.Phases[p].Skills[i].SkillId, RefKind.Skill);
            if (!string.IsNullOrEmpty(m.ScheduleId)) yield return new(m.Id, "schedule_id", m.ScheduleId!, RefKind.Schedule);   // T-1018: the schedule a monster keeps
        }

        foreach (var d in db.Drops.All)
            for (var i = 0; i < d.Entries.Count; i++)
                yield return new(d.Id, $"entries[{i}].item_id", d.Entries[i].ItemId, RefKind.Item);

        foreach (var q in db.Quests.All)
        {
            if (!string.IsNullOrEmpty(q.GiverNpcId)) yield return new(q.Id, "giver_npc_id", q.GiverNpcId!, RefKind.Npc);
            for (var i = 0; i < q.Prerequisites.JobIds.Count; i++)
                yield return new(q.Id, $"prerequisites.job_ids[{i}]", q.Prerequisites.JobIds[i], RefKind.Job);
            for (var i = 0; i < q.Prerequisites.QuestIds.Count; i++)
                yield return new(q.Id, $"prerequisites.quest_ids[{i}]", q.Prerequisites.QuestIds[i], RefKind.Quest);
            for (var s = 0; s < q.Steps.Count; s++)
                for (var o = 0; o < q.Steps[s].Objectives.Count; o++)
                {
                    var p = $"steps[{s}].objectives[{o}]";
                    switch (q.Steps[s].Objectives[o])
                    {
                        case KillObjective k: yield return new(q.Id, p + ".monster_id", k.MonsterId, RefKind.Monster); break;
                        case CollectObjective c: yield return new(q.Id, p + ".item_id", c.ItemId, RefKind.Item); break;
                        case TalkObjective t: yield return new(q.Id, p + ".npc_id", t.NpcId, RefKind.Npc); break;
                        case ReachObjective r: yield return new(q.Id, p + ".map_id", r.MapId, RefKind.Map); break;
                        case JobObjective j: yield return new(q.Id, p + ".job_id", j.JobId, RefKind.Job); break;
                        case UseItemObjective u: yield return new(q.Id, p + ".item_id", u.ItemId, RefKind.Item); break;
                        case EquipObjective eq: yield return new(q.Id, p + ".item_id", eq.ItemId, RefKind.Item); break;
                        case ClearDungeonObjective { MapId: { Length: > 0 } clear }: yield return new(q.Id, p + ".map_id", clear, RefKind.Map); break;   // T-1020
                    }
                }
            for (var i = 0; i < q.Rewards.Count; i++)
            {
                var p = $"rewards[{i}]";
                switch (q.Rewards[i])
                {
                    case ItemReward r: yield return new(q.Id, p + ".item_id", r.ItemId, RefKind.Item); break;
                    case UnlockJobReward u: yield return new(q.Id, p + ".job_id", u.JobId, RefKind.Job); break;
                    case StatusReward s: yield return new(q.Id, p + ".status_id", s.StatusId, RefKind.Status); break;
                    case OutfitReward o: yield return new(q.Id, p + ".outfit_id", o.OutfitId, RefKind.Outfit); break;
                }
            }
        }

        foreach (var s in db.Shops.All)
            for (var i = 0; i < s.Stock.Count; i++)
                yield return new(s.Id, $"stock[{i}].item_id", s.Stock[i].ItemId, RefKind.Item);

        foreach (var n in db.Npcs.All)
        {
            if (!string.IsNullOrEmpty(n.DialogueId)) yield return new(n.Id, "dialogue_id", n.DialogueId!, RefKind.Dialogue);
            if (!string.IsNullOrEmpty(n.ScheduleId)) yield return new(n.Id, "schedule_id", n.ScheduleId!, RefKind.Schedule);   // T-1017: the schedule an NPC keeps
            if (!string.IsNullOrEmpty(n.Look?.JobId)) yield return new(n.Id, "look.job_id", n.Look!.JobId!, RefKind.Job);   // T-1100: the job whose colour it wears
        }

        foreach (var s in db.Statuses.All)   // T-1017: the outfit a status shows on its bearer
            if (!string.IsNullOrEmpty(s.ShownOutfit)) yield return new(s.Id, "shown_outfit", s.ShownOutfit!, RefKind.Outfit);

        foreach (var m in db.Maps.All)   // T-1017: who is shown dealing with a monster slain in a safe zone
        {
            if (!string.IsNullOrEmpty(m.SafeZoneGuardNpcId)) yield return new(m.Id, "safe_zone_guard_npc_id", m.SafeZoneGuardNpcId!, RefKind.Npc);
            // T-1020: a private map's exit and the monsters whose deaths clear it
            if (m.Exit is { } exit) yield return new(m.Id, "exit.map_id", exit.MapId, RefKind.Map);
            for (var i = 0; i < m.ClearMonsterIds.Count; i++) yield return new(m.Id, $"clear_monster_ids[{i}]", m.ClearMonsterIds[i], RefKind.Monster);
        }

        foreach (var t in db.Tracks.All)   // T-1016: a track names its daily quests, and its milestones what they pay
        {
            for (var i = 0; i < t.Entries.Count; i++)
                yield return new(t.Id, $"entries[{i}].quest_id", t.Entries[i].QuestId, RefKind.Quest);
            for (var m = 0; m < t.Milestones.Count; m++)
                for (var i = 0; i < t.Milestones[m].Rewards.Count; i++)
                {
                    var p = $"milestones[{m}].rewards[{i}]";
                    switch (t.Milestones[m].Rewards[i])
                    {
                        case ItemReward r: yield return new(t.Id, p + ".item_id", r.ItemId, RefKind.Item); break;
                        case UnlockJobReward u: yield return new(t.Id, p + ".job_id", u.JobId, RefKind.Job); break;
                        case StatusReward s: yield return new(t.Id, p + ".status_id", s.StatusId, RefKind.Status); break;
                        case OutfitReward o: yield return new(t.Id, p + ".outfit_id", o.OutfitId, RefKind.Outfit); break;
                    }
                }
        }

        foreach (var r in db.RiskModes.All)   // T-1023: a risk mode names the status it stacks
            if (!string.IsNullOrEmpty(r.StatusId)) yield return new(r.Id, "status_id", r.StatusId!, RefKind.Status);

        foreach (var w in db.Wars.All)   // T-1026: a war names its schedule, its map, the status that protects a respawn, and the items it pays
        {
            if (!string.IsNullOrEmpty(w.ScheduleId)) yield return new(w.Id, "schedule_id", w.ScheduleId, RefKind.Schedule);
            if (!string.IsNullOrEmpty(w.MapId)) yield return new(w.Id, "map_id", w.MapId, RefKind.Map);
            if (!string.IsNullOrEmpty(w.ProtectionStatusId)) yield return new(w.Id, "protection_status_id", w.ProtectionStatusId!, RefKind.Status);
            for (var i = 0; i < w.Rewards.Winner.Count; i++)
                if (w.Rewards.Winner[i] is ItemReward won) yield return new(w.Id, $"rewards.winner[{i}].item_id", won.ItemId, RefKind.Item);
            for (var i = 0; i < w.Rewards.Loser.Count; i++)
                if (w.Rewards.Loser[i] is ItemReward lost) yield return new(w.Id, $"rewards.loser[{i}].item_id", lost.ItemId, RefKind.Item);
        }

        foreach (var p in db.Premium.All)   // T-1053: a premium catalogue entry names the outfits and items it grants
            for (var i = 0; i < p.Grants.Count; i++)
            {
                if (!string.IsNullOrEmpty(p.Grants[i].OutfitId)) yield return new(p.Id, $"grants[{i}].outfit_id", p.Grants[i].OutfitId!, RefKind.Outfit);
                if (!string.IsNullOrEmpty(p.Grants[i].ItemId)) yield return new(p.Id, $"grants[{i}].item_id", p.Grants[i].ItemId!, RefKind.Item);
            }

        foreach (var e in db.LiveEvents.All)   // T-1015: an event names the schedule it is on with
            yield return new(e.Id, "schedule_id", e.ScheduleId, RefKind.Schedule);

        foreach (var d in db.Dialogue.All)
            foreach (var (key, node) in d.Nodes)
            {
                if (!string.IsNullOrEmpty(node.SpeakerNpcId)) yield return new(d.Id, $"nodes.{key}.speaker_npc_id", node.SpeakerNpcId!, RefKind.Npc);
                for (var i = 0; i < node.Choices.Count; i++)
                {
                    var choice = node.Choices[i];
                    var p = $"nodes.{key}.choices[{i}]";
                    for (var c = 0; c < choice.Conditions.Count; c++)
                        switch (choice.Conditions[c])
                        {
                            case JobIsCondition j: yield return new(d.Id, $"{p}.conditions[{c}].job_id", j.JobId, RefKind.Job); break;
                            case JobIsNotCondition j: yield return new(d.Id, $"{p}.conditions[{c}].job_id", j.JobId, RefKind.Job); break;
                            case HasItemCondition it: yield return new(d.Id, $"{p}.conditions[{c}].item_id", it.ItemId, RefKind.Item); break;
                            case HasStatusCondition st: yield return new(d.Id, $"{p}.conditions[{c}].status_id", st.StatusId, RefKind.Status); break;
                            case QuestStateCondition qs: yield return new(d.Id, $"{p}.conditions[{c}].quest_id", qs.QuestId, RefKind.Quest); break;
                            case QuestStepCondition qp: yield return new(d.Id, $"{p}.conditions[{c}].quest_id", qp.QuestId, RefKind.Quest); break;
                            case ScheduleActiveCondition on: yield return new(d.Id, $"{p}.conditions[{c}].schedule_id", on.ScheduleId, RefKind.Schedule); break;
                            case ScheduleInactiveCondition off: yield return new(d.Id, $"{p}.conditions[{c}].schedule_id", off.ScheduleId, RefKind.Schedule); break;
                            case HasEquippedCondition { ItemId: { Length: > 0 } wornId }: yield return new(d.Id, $"{p}.conditions[{c}].item_id", wornId, RefKind.Item); break;
                        }
                    for (var a = 0; a < choice.Actions.Count; a++)
                        switch (choice.Actions[a])
                        {
                            case OpenServiceAction { ShopId: { Length: > 0 } shopId }: yield return new(d.Id, $"{p}.actions[{a}].shop_id", shopId, RefKind.Shop); break;
                            case StartQuestAction q: yield return new(d.Id, $"{p}.actions[{a}].quest_id", q.QuestId, RefKind.Quest); break;
                            case TakeItemAction t: yield return new(d.Id, $"{p}.actions[{a}].item_id", t.ItemId, RefKind.Item); break;
                            case GiveItemAction g: yield return new(d.Id, $"{p}.actions[{a}].item_id", g.ItemId, RefKind.Item); break;
                        }
                }
            }
    }

    public static IEnumerable<AssetRef> Assets(ContentDatabase db)
    {
        foreach (var j in db.Jobs.All)
        {
            yield return new(j.Id, "model_asset_key", j.ModelAssetKey, false);
            yield return new(j.Id, "icon_asset_key", j.IconAssetKey, false);
            for (var i = 0; i < j.Look.Pieces.Count; i++) yield return new(j.Id, $"look.pieces[{i}].model_asset_key", j.Look.Pieces[i].ModelAssetKey, true);
        }
        foreach (var s in db.Skills.All)
        {
            yield return new(s.Id, "icon_asset_key", s.IconAssetKey, false);
            yield return new(s.Id, "vfx_asset_key", s.VfxAssetKey, false);
            yield return new(s.Id, "sfx_asset_key", s.SfxAssetKey, false);
        }
        foreach (var i in db.Items.All)
        {
            yield return new(i.Id, "icon_asset_key", i.IconAssetKey, false);
            yield return new(i.Id, "ground_asset_key", i.GroundAssetKey, false);
            yield return new(i.Id, "use_sfx", i.UseSfx, false);
            yield return new(i.Id, "equip_sfx", i.EquipSfx, false);
            if (i.Equip is { } eq) yield return new(i.Id, "equip.visual_asset_key", eq.VisualAssetKey, false);
        }
        foreach (var m in db.Monsters.All)
        {
            yield return new(m.Id, "model_asset_key", m.ModelAssetKey, false);
            yield return new(m.Id, "sounds.aggro", m.Sounds?.Aggro, false);
            yield return new(m.Id, "sounds.hit", m.Sounds?.Hit, false);
            yield return new(m.Id, "sounds.die", m.Sounds?.Die, false);
        }
        foreach (var e in Effects(db))   // T-1008: what shows a ground zone
            if (e.Effect is ZoneEffect zone) yield return new(e.Owner, e.Path + ".vfx_asset_key", zone.VfxAssetKey, false);
        foreach (var s in db.Statuses.All)
        {
            yield return new(s.Id, "icon_asset_key", s.IconAssetKey, false);
            yield return new(s.Id, "vfx_asset_key", s.VfxAssetKey, false);
        }
        foreach (var n in db.Npcs.All)
        {
            yield return new(n.Id, "model_asset_key", n.ModelAssetKey, false);
            yield return new(n.Id, "portrait_asset_key", n.PortraitAssetKey, false);
            if (n.Look is { } look)   // T-1100: the pieces of its look
                for (var i = 0; i < look.Pieces.Count; i++) yield return new(n.Id, $"look.pieces[{i}].model_asset_key", look.Pieces[i].ModelAssetKey, true);
        }
        foreach (var m in db.Maps.All)
        {
            yield return new(m.Id, "scene_asset_key", m.SceneAssetKey, true);
            yield return new(m.Id, "music_asset_key", m.MusicAssetKey, false);
            yield return new(m.Id, "ambience_asset_key", m.AmbienceAssetKey, false);
        }
        foreach (var o in db.Outfits.All)
        {
            yield return new(o.Id, "icon_asset_key", o.IconAssetKey, true);
            for (var i = 0; i < o.Pieces.Count; i++) yield return new(o.Id, $"pieces[{i}].model_asset_key", o.Pieces[i].ModelAssetKey, true);
        }
        foreach (var d in db.Dialogue.All)
            foreach (var (key, node) in d.Nodes)
                yield return new(d.Id, $"nodes.{key}.portrait_asset_key", node.PortraitAssetKey, false);
        var emblems = db.Balance.Guild.Emblems;   // T-904: the theme's guild emblems
        for (var i = 0; i < emblems.Count; i++) yield return new("balance", $"guild.emblems[{i}]", emblems[i], true);
    }
}
