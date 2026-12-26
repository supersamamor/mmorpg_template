using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Game.Content.ClientExport;
using Game.Content.Registry;
using Game.Shared.ClientContent;
using Game.Shared.Definitions;
using Game.Shared.World;
using Game.Tests.World;

namespace Game.Tests.ClientExport;

/// <summary>The client bundle (T-209): shape, canonical bytes, the hash, and that nothing server-only gets out.</summary>
public class ClientBundleTests
{
    private static ContentDatabase Content => TestGrids.SampleContent;

    private static ClientBundleFile Export(ContentDatabase content) => ClientBundleExporter.Export(content);

    private static string Json(ClientBundleFile file) => Encoding.UTF8.GetString(file.FileBytes);

    // ---- shape ----

    private static readonly Shared.ClientContent.ClientBundle Fixture = new(
        8, ["fire"], ["str"],
        [new ClientItem("item.a", "A \"quoted\" é", null, "equip", "icon.a", null, ["weapon"], "dagger", "model.a", "sfx.use", null, 2, true,
            Weight: 40, MinLevel: 10, JobIds: ["job.a"], WeaponAttack: 12,
            Modifiers: [new ClientItemModifier("str", "flat", [1]), new ClientItemModifier("matk", "flat", [8, 11])])],
        [new ClientSkill("skill.a", "Bolt", "Hits.", 3, false, 6, true, false, ClientAreaShapes.Square, 2, 500, "cast", "icon.s", null, null,
            SpCosts: [12, 14, 16], CurrencyCosts: [5], CooldownsMs: [6000])],
        [new ClientJob("job.a", "Jobber", null, null, [], null, null, [new ClientJobSkill("skill.a", null, [new ClientSkillRequirement("skill.b", 2)])], "#102030", [new ClientJobPiece("model.j", "female", "body"), new ClientJobPiece("model.k", null, null)])],
        [new ClientStatus("status.a", "Stun", null, true, null, null)],
        [new ClientMonster("monster.a", "Blob", "model.m", new ClientMonsterSounds(null, "sfx.hit", "sfx.die"), Boss: true)],
        [new ClientNpc("npc.a", "Guide", "Helper", null, null)],
        [new ClientQuest("quest.a", "Q", null, "npc.a", ["Do it."])],
        [new ClientMap("map.a", "Map", "scene.a", null, "ambience.a", 2, 1, "AwM=", [new ClientWarp(new GridCell(1, 0), "map.b", new GridCell(0, 0))],
            [new ClientNpcPlacement("npc.a", new GridCell(0, 0), "s")], [new ClientZone("safe", new GridRect(0, 0, 2, 1))])],
        new ClientAppearance(
            [new ClientGender("male", "Male", "model.b", [new ClientAppearanceOption("face.a", "Calm", "model.f")], [new ClientAppearanceOption("hair.a", "Crop", "model.h")], "face.a", "hair.a")],
            [new ClientColorOption("skin.a", "Fair", "#F6D9C4")], "skin.a", [new ClientColorOption("haircolor.a", "Raven", "#1E1B1D")], "haircolor.a", "job.a"),
        new ClientRefine(1, [new ClientRefineLevel(1, 90, "item.m", 2, "break")]), "crowns",
        [new ClientOutfit("outfit.a", "Cloak", null, "icon.o", ["cloth"], [new ClientOutfitPiece("body", "model.o", "male"), new ClientOutfitPiece("head", "model.p", null)])],
        ["icon.emblem.a", "icon.emblem.b"]);

    private static readonly string FixtureBody =
        """
        {"format_version":8,
        HASH
        "currency_name":"crowns",
        "elements":["fire"],"stats":["str"],
        "items":[{"id":"item.a","name":"A @U0022quoted@U0022 @U00E9","kind":"equip","icon":"icon.a","slots":["weapon"],"weapon_type":"dagger","visual":"model.a","use_sfx":"sfx.use","card_slots":2,"refinable":true,"weight":40,"min_level":10,"jobs":["job.a"],"weapon_attack":12,"modifiers":[{"stat":"str","op":"flat","amounts":[1]},{"stat":"matk","op":"flat","amounts":[8,11]}]}],
        "skills":[{"id":"skill.a","name":"Bolt","description":"Hits.","max_level":3,"passive":false,"range":6,"ground":true,"friendly":false,"area_shape":"square","area_radius":2,"cast_time_ms":500,"animation":"cast","icon":"icon.s","sp_cost":[12,14,16],"currency_cost":[5],"cooldown_ms":[6000]}],
        "jobs":[{"id":"job.a","name":"Jobber","skills":[{"skill":"skill.a","requires":[{"skill":"skill.b","level":2}]}],"cloth_color":"#102030","pieces":[{"model":"model.j","gender":"female","slot":"body"},{"model":"model.k"}]}],
        "statuses":[{"id":"status.a","name":"Stun","debuff":true}],
        "monsters":[{"id":"monster.a","name":"Blob","model":"model.m","sounds":{"hit":"sfx.hit","die":"sfx.die"},"boss":true}],
        "npcs":[{"id":"npc.a","name":"Guide","title":"Helper"}],
        "quests":[{"id":"quest.a","name":"Q","giver":"npc.a","steps":["Do it."]}],
        "maps":[{"id":"map.a","name":"Map","scene":"scene.a","ambience":"ambience.a","width":2,"height":1,"cells":"AwM=",
        "warps":[{"cell":[1,0],"map":"map.b","target":[0,0]}],"npcs":[{"npc":"npc.a","cell":[0,0],"facing":"s"}],
        "zones":[{"kind":"safe","area":[0,0,2,1]}]}],
        "outfits":[{"id":"outfit.a","name":"Cloak","icon":"icon.o","takes_colors":["cloth"],"pieces":[{"slot":"body","model":"model.o","gender":"male"},{"slot":"head","model":"model.p"}]}],
        "guild_emblems":["icon.emblem.a","icon.emblem.b"],
        "appearance":{"genders":[{"gender":"male","name":"Male","body":"model.b","faces":[{"id":"face.a","name":"Calm","model":"model.f"}],"hairstyles":[{"id":"hair.a","name":"Crop","model":"model.h"}],"default_face":"face.a","default_hairstyle":"hair.a"}],
        "skin_tones":[{"id":"skin.a","name":"Fair","color":"#F6D9C4"}],"default_skin_tone":"skin.a","hair_colors":[{"id":"haircolor.a","name":"Raven","color":"#1E1B1D"}],"default_hair_color":"haircolor.a","start_job":"job.a"},
        "refine":{"max_level":1,"levels":[{"level":1,"success_percent":90,"material":"item.m","material_quantity":2,"failure":"break"}]}}
        """.ReplaceLineEndings("").Replace("@U", ((char)92) + "u"); // @U stands for a JSON unicode escape

    [Fact]
    public void Fixture_bundle_has_the_golden_shape_and_hash()
    {
        var hashed = FixtureBody.Replace("HASH", "");
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(hashed))).ToLowerInvariant();

        var file = ClientBundleWriter.Export(Fixture);

        Json(file).ShouldBe(FixtureBody.Replace("HASH", $"\"content_hash\":\"{hash}\",") + "\n");
        Encoding.UTF8.GetString(ClientBundleWriter.HashedBytes(Fixture)).ShouldBe(hashed);
        file.Hash.ShouldBe(hash);
    }

    [Fact]
    public void Client_record_fields_are_the_approved_whitelist()
    {
        // Adding a field to a client record is a deliberate act: it must show up here (and in the docs table) in the same change.
        var fields = typeof(ClientItem).Assembly.GetTypes()
            .Where(t => t.Namespace == "Game.Shared.ClientContent" && t.IsSealed && !t.IsAbstract)
            .Where(t => t.GetConstructors().Length > 0)
            .OrderBy(t => t.Name, StringComparer.Ordinal)
            .Select(t => t.Name + ": " + string.Join(",", t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.Name != "EqualityContract").Select(p => p.Name)))
            .ToList();

        fields.ShouldBe(
        [
            "ClientAppearance: Genders,SkinTones,DefaultSkinToneId,HairColors,DefaultHairColorId,StartJobId",
            "ClientAppearanceOption: Id,Name,ModelAssetKey",
            "ClientBundle: FormatVersion,Elements,Stats,Items,Skills,Jobs,Statuses,Monsters,Npcs,Quests,Maps,Appearance,Refine,CurrencyName,Outfits,GuildEmblems,UnarmedAttackRange",   // T-1063: the unarmed reach
            "ClientColorOption: Id,Name,Color",
            "ClientGender: Gender,Name,BodyModelAssetKey,Faces,Hairstyles,DefaultFaceId,DefaultHairstyleId",
            "ClientItem: Id,Name,Description,Kind,IconAssetKey,GroundAssetKey,Slots,WeaponType,VisualAssetKey,UseSfx,EquipSfx,CardSlots,Refinable,ConfirmUse,Tradeable,Weight,MinLevel,JobIds,Modifiers,WeaponAttack,AttackRange",   // T-1046: what the item sheet prints, as numbers; T-1063: a weapon's reach
            "ClientItemModifier: Stat,Op,Amounts",   // T-1046
            "ClientJob: Id,Name,Description,ParentJobId,WeaponTypes,ModelAssetKey,IconAssetKey,Skills,ClothColor,Pieces",
            "ClientJobPiece: ModelAssetKey,Gender,Slot",
            "ClientJobSkill: SkillId,MaxLevel,Requires",
            "ClientMap: Id,Name,SceneAssetKey,MusicAssetKey,AmbienceAssetKey,Width,Height,Cells,Warps,Npcs,Zones",
            "ClientMonster: Id,Name,ModelAssetKey,Sounds,Boss",   // T-1046: the boss flag, for the boss frame; nothing else of a monster
            "ClientMonsterSounds: Aggro,Hit,Die",
            "ClientNpc: Id,Name,Title,ModelAssetKey,PortraitAssetKey,Look",   // T-1100: the NPC on the player kit
            "ClientNpcLook: Gender,Skin,Face,Hair,HairColor,ClothColor,Pieces",   // T-1100: appearance ids, the worked-out cloth colour and piece keys; no job id
            "ClientNpcPlacement: NpcId,Cell,Facing",
            "ClientOutfit: Id,Name,Description,IconAssetKey,TakesColors,Pieces",
            "ClientOutfitPiece: Slot,ModelAssetKey,Gender",
            "ClientQuest: Id,Name,Description,GiverNpcId,StepTexts",
            "ClientRefine: MaxLevel,Levels",
            "ClientRefineLevel: Level,SuccessPercent,MaterialItemId,MaterialQuantity,Failure",
            "ClientSkill: Id,Name,Description,MaxLevel,Passive,TargetRange,TargetGround,TargetFriendly,AreaShape,AreaRadius,CastTimeMs,AnimationId,IconAssetKey,VfxAssetKey,SfxAssetKey,SpCosts,CurrencyCosts,CooldownsMs,CastTimesMs",   // T-1046: costs and timings by level, as numbers
            "ClientSkillRequirement: SkillId,Level",
            "ClientStatus: Id,Name,Description,Debuff,IconAssetKey,VfxAssetKey,AuraRadius",   // T-1092 batch b: an aura's reach, where the client draws its ring
            "ClientWarp: Cell,TargetMapId,TargetCell",
            "ClientZone: Kind,Area,CameraDistanceScale,Team",   // T-1026: whose base a team_base zone is (1 or 2): what the client draws the base in, nothing of the rules;   // T-1043: a camera zone's distance scale: display data (how far the camera stands), nothing of the rules
        ]);
    }

    [Fact]
    public void Sample_bundle_has_the_expected_content()
    {
        using var doc = JsonDocument.Parse(Export(Content).FileBytes);
        var root = doc.RootElement;
        root.GetProperty("format_version").GetInt32().ShouldBe(8);
        root.GetProperty("outfits").GetArrayLength().ShouldBe(Content.Outfits.Count);   // T-708
        Content.Outfits.Count.ShouldBeGreaterThan(0);
        root.GetProperty("currency_name").GetString().ShouldBe(Content.Balance.CurrencyName);   // T-602: the bag shows the balance with it
        // T-402: card slots and refinable on equipment, and the refine steps as far as a player needs them to decide (chance, material, outcome).
        var vest = root.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("id").GetString() == "item.padded_vest");
        vest.GetProperty("card_slots").GetInt32().ShouldBe(1);
        vest.GetProperty("refinable").GetBoolean().ShouldBeTrue();
        var refine = root.GetProperty("refine");
        refine.GetProperty("max_level").GetInt32().ShouldBe(Content.Refine.MaxLevel);
        var levels = refine.GetProperty("levels").EnumerateArray().ToList();
        levels.Count.ShouldBe(Content.Refine.Levels.Count);
        for (var i = 0; i < levels.Count; i++)
        {
            levels[i].EnumerateObject().Select(p => p.Name).ShouldBe(["level", "success_percent", "material", "material_quantity", "failure"]);
            levels[i].GetProperty("success_percent").GetInt32().ShouldBe(Content.Refine.Levels[i].SuccessPercent);
            levels[i].GetProperty("material").GetString().ShouldBe(Content.Refine.Levels[i].MaterialItemId);
            levels[i].GetProperty("failure").GetString().ShouldBe(Content.Refine.Levels[i].Failure);
        }
        root.GetProperty("items").GetArrayLength().ShouldBe(Content.Items.Count);
        root.GetProperty("skills").GetArrayLength().ShouldBe(Content.Skills.Count);
        root.GetProperty("jobs").GetArrayLength().ShouldBe(Content.Jobs.Count);
        root.GetProperty("monsters").GetArrayLength().ShouldBe(Content.Monsters.Count);
        root.GetProperty("maps").GetArrayLength().ShouldBe(Content.Maps.Count);
        foreach (var map in root.GetProperty("maps").EnumerateArray())
        {
            var grid = Content.GetGrid(map.GetProperty("id").GetString()!);
            map.GetProperty("width").GetInt32().ShouldBe(grid.Width);
            Convert.FromBase64String(map.GetProperty("cells").GetString()!).Length.ShouldBe(grid.Width * grid.Height);
        }
        var shockwave = root.GetProperty("skills").EnumerateArray().Single(s => s.GetProperty("id").GetString() == "skill.shockwave");
        shockwave.GetProperty("area_radius").GetInt32().ShouldBe(2);
        shockwave.GetProperty("cast_time_ms").GetInt32().ShouldBe(500);
    }

    // ---- canonical bytes ----

    [Fact]
    public void Building_twice_gives_identical_bytes_and_hash()
    {
        var a = Export(Content);
        var b = Export(Content);

        a.FileBytes.ShouldBe(b.FileBytes);
        a.Hash.ShouldBe(b.Hash);
        a.Hash.ShouldMatch("^[0-9a-f]{64}$");
    }

    [Fact]
    public void File_is_utf8_without_bom_with_only_a_final_newline()
    {
        var bytes = Export(Content).FileBytes;

        bytes[0].ShouldBe((byte)'{');
        bytes[^1].ShouldBe((byte)'\n');
        bytes.Count(b => b == (byte)'\n').ShouldBe(1);
        bytes.ShouldNotContain((byte)'\r');
        bytes.ShouldAllBe(b => b < 0x80); // non-ASCII text is escaped, so the bytes do not depend on an encoder
    }

    [Fact]
    public void Hash_covers_the_bundle_without_the_hash_field()
    {
        var file = Export(Content);
        var text = Json(file).TrimEnd('\n');
        var without = Regex.Replace(text, "\"content_hash\":\"[0-9a-f]{64}\",", "");

        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(without))).ToLowerInvariant().ShouldBe(file.Hash);
    }

    [Fact]
    public void Order_does_not_depend_on_load_order()
    {
        var shuffled = Rebuild(Content, items: new Registry<ItemDef>(Content.Items.All.Reverse()));

        Export(shuffled).FileBytes.ShouldBe(Export(Content).FileBytes);
    }

    // ---- --check ----

    [Fact]
    public void Check_passes_on_a_fresh_export_and_fails_after_a_content_edit()
    {
        var file = Export(Content);
        ClientBundleExporter.IsCurrent(Content, file.FileBytes).ShouldBeTrue();

        var edited = Rebuild(Content, items: Replace(Content.Items, "item.antidote", i => i with { Name = "Renamed antidote" }));
        ClientBundleExporter.IsCurrent(edited, file.FileBytes).ShouldBeFalse();

        var tampered = (byte[])file.FileBytes.Clone();
        tampered[20] ^= 1;
        ClientBundleExporter.IsCurrent(Content, tampered).ShouldBeFalse();
    }

    // ---- the hash follows display data only ----

    [Fact]
    public void Hash_changes_when_a_displayed_field_changes()
    {
        var baseline = Export(Content).Hash;

        Hash(Rebuild(Content, items: Replace(Content.Items, "item.antidote", i => i with { Name = "Other" }))).ShouldNotBe(baseline);
        Hash(Rebuild(Content, items: Replace(Content.Items, "item.antidote", i => i with { IconAssetKey = "icon.item.other" }))).ShouldNotBe(baseline);
        Hash(Rebuild(Content, skills: Replace(Content.Skills, "skill.shockwave", s => s with { Target = s.Target with { Range = 9 } }))).ShouldNotBe(baseline);
        Hash(Rebuild(Content, skills: Replace(Content.Skills, "skill.shockwave", s => s with { CastTimeMs = "750" }))).ShouldNotBe(baseline);
        Hash(Rebuild(Content, statuses: Replace(Content.Statuses, "status.stun", s => s with { Debuff = !s.Debuff }))).ShouldNotBe(baseline);
        // T-1046: what the skill panel and the item sheet print is displayed data now, and so is the boss flag.
        Hash(Rebuild(Content, skills: Replace(Content.Skills, "skill.shockwave", s => s with { SpCost = "15 + level * 2" }))).ShouldNotBe(baseline);
        Hash(Rebuild(Content, skills: Replace(Content.Skills, "skill.shockwave", s => s with { CooldownMs = "6500" }))).ShouldNotBe(baseline);
        Hash(Rebuild(Content, skills: Replace(Content.Skills, "skill.shockwave", s => s with { CurrencyCost = "3" }))).ShouldNotBe(baseline);
        Hash(Rebuild(Content, items: Replace(Content.Items, "item.antidote", i => i with { Weight = i.Weight + 1 }))).ShouldNotBe(baseline);
        Hash(Rebuild(Content, items: Replace(Content.Items, "item.bone_dirk", i => i with { Equip = i.Equip! with { MinBaseLevel = i.Equip.MinBaseLevel + 1 } }))).ShouldNotBe(baseline);
        Hash(Rebuild(Content, items: Replace(Content.Items, "item.bone_dirk", i => i with { Equip = i.Equip! with { WeaponAtk = i.Equip.WeaponAtk + 1 } }))).ShouldNotBe(baseline);
        Hash(Rebuild(Content, items: Replace(Content.Items, "item.bone_dirk", i => i with { Equip = i.Equip! with { Modifiers = [new ModifierDef("luk", ModifierOp.Flat, "3")] } }))).ShouldNotBe(baseline);
        Hash(Rebuild(Content, monsters: Replace(Content.Monsters, "monster.gel_slime", m => m with { Boss = !m.Boss }))).ShouldNotBe(baseline);
        Hash(Rebuild(Content, monsters: Replace(Content.Monsters, "monster.gel_slime", m => m with { Name = "Renamed" }))).ShouldNotBe(baseline);
        Hash(Rebuild(Content, quests: Replace(Content.Quests, "quest.first_hunt", q => q with { Description = "New text" }))).ShouldNotBe(baseline);
        Hash(Rebuild(Content, maps: Replace(Content.Maps, "map.starter_meadow", m => m with { MusicAssetKey = "music.other" }))).ShouldNotBe(baseline);
    }

    [Fact]
    public void Hash_does_not_change_when_only_server_only_data_changes()
    {
        var baseline = Export(Content);
        var secret = "SECRET-SENTINEL-4711";

        var changed = Rebuild(Content,
            items: Replace(Content.Items, "item.antidote", i => i with { BuyPrice = 987_654_321, SellPrice = 123_456_789, MaxStack = 555 }),   // its weight is display data since T-1046
            // T-1046: the costs and the cooldown by level are display data now; what a skill does, and with what, is not.
            skills: Replace(Content.Skills, "skill.shockwave", s => s with { WeaponTypes = [secret], PassiveModifiers = [new ModifierDef("str", ModifierOp.Flat, "4711")], Triggers = [], Auras = [] }),
            monsters: Replace(Content.Monsters, "monster.gel_slime", m => m with
            {
                Level = 99, BaseExp = 424_242, JobExp = 313_131, AttackRange = 17, Stats = new Dictionary<string, double> { ["max_hp"] = 654_321 },
                DropTableIds = [], Ai = new MonsterAiDef { Aggressive = true, AggroRange = 31, ChaseRange = 37 },
                // T-1046: the phase number is told when a phase begins (the view field `phase`); the thresholds and what a phase does never leave the server.
                Phases = [new MonsterPhaseDef { AtHpPercent = 61 }, new MonsterPhaseDef { AtHpPercent = 23 }], HitRadius = 3, Immovable = true, Race = secret, Size = secret, Element = secret,
            }),
            drops: new Registry<DropTableDef>(Content.Drops.All.Select(d => d with { Entries = [new DropEntryDef { ItemId = "item.antidote", Chance = 0.123456 }] })),
            expTables: Registry<ExpTableDef>.Empty(),
            formulas: new FormulaSetDef { PhysicalDamage = secret },
            balance: new BalanceDef { CurrencyName = Content.Balance.CurrencyName, NewCharacter = new NewCharacterBalanceDef { StartJobId = Content.Balance.NewCharacter.StartJobId }, Guild = Content.Balance.Guild with { MaxMembers = 2, FoundCost = new GuildCostDef { Currency = 424_242 } },
                Combat = new CombatBalanceDef { PlayerAttackRange = Content.Balance.Combat.PlayerAttackRange } }); // the currency name and the start job are display data (T-706: the creation preview wears its look), and so are the guild emblems (T-904) and the unarmed attack range (T-1063); the rest of the guild and combat rules are not

        var after = Export(changed);

        after.Hash.ShouldBe(baseline.Hash);
        after.FileBytes.ShouldBe(baseline.FileBytes);
    }

    // ---- nothing leaks ----

    private static readonly string[] DeniedKeyWords =
        ["drop", "drops", "chance", "spawn", "spawns", "formula", "formulas", "ai", "exp", "respawn", "hp", "atk", "balance", "hash", "stats_table"];

    [Fact]
    public void No_key_in_the_bundle_names_server_only_data()
    {
        using var doc = JsonDocument.Parse(Export(Content).FileBytes);
        var keys = new List<string>();
        CollectKeys(doc.RootElement, keys);

        keys.ShouldNotBeEmpty();
        foreach (var key in keys.Distinct())
        {
            if (key == "content_hash") continue; // the one deliberate hash
            foreach (var word in key.Split('_')) DeniedKeyWords.ShouldNotContain(word, $"key '{key}'");
        }
    }

    [Fact]
    public void No_value_in_the_bundle_is_server_only_data()
    {
        var text = Json(Export(Content));
        using var doc = JsonDocument.Parse(text);
        var strings = new List<string>();
        CollectStrings(doc.RootElement, strings);
        var values = strings.ToHashSet(StringComparer.Ordinal);

        // Namespaces that are never client data, wherever an id of that kind would sneak in.
        values.ShouldNotContain(v => v.StartsWith("drop.", StringComparison.Ordinal) || v.StartsWith("exp.", StringComparison.Ordinal));
        // Formulas and expressions of skills, effects and the formula set.
        foreach (var skill in Content.Skills.All)
        {
            if (!int.TryParse(skill.SpCost, out _)) values.ShouldNotContain(skill.SpCost);
            if (!int.TryParse(skill.CooldownMs, out _)) values.ShouldNotContain(skill.CooldownMs);
        }
        foreach (var formula in Content.Formulas.Derived.Values.Append(Content.Formulas.PhysicalDamage).Append(Content.Formulas.MagicDamage)
                     .Append(Content.Formulas.HitChance).Append(Content.Formulas.CritChance))
            values.ShouldNotContain(formula);
        // Grid scene hashes (hard rule 11) and the drop tables' item/chance pairs.
        foreach (var grid in Content.Grids.Values.Where(g => g.SourceSceneHash.Length > 0))
            text.ShouldNotContain(grid.SourceSceneHash);
        // Monsters carry an id, a name, a model and their sound keys (T-304), nothing else: no numbers at all.
        foreach (var monster in doc.RootElement.GetProperty("monsters").EnumerateArray())
        {
            monster.EnumerateObject().Select(p => p.Name).ShouldBeSubsetOf(["id", "name", "model", "sounds", "boss"]);
            if (monster.TryGetProperty("boss", out var boss)) boss.ValueKind.ShouldBe(JsonValueKind.True);   // T-1046: a flag, written only when true; never a rank or a number
            if (monster.TryGetProperty("sounds", out var sounds))
            {
                sounds.EnumerateObject().Select(p => p.Name).ShouldBeSubsetOf(["aggro", "hit", "die"]);
                foreach (var sound in sounds.EnumerateObject()) sound.Value.GetString()!.ShouldStartWith("sfx.");
            }
        }
        // Monster numbers from the content: none of the exact stat values appears as a JSON number in the monsters section.
        text.ShouldNotContain("\"respawn");
        text.ShouldNotContain("\"spawns\"");
    }

    [Fact]
    public void A_property_added_to_a_server_definition_is_not_in_the_bundle_until_mapped()
    {
        // Every server-only property of every definition type the bundle reads gets a unique value; the output must be the same bytes.
        var sentinel = "ZZ-LEAK-9f2c";
        var probed = Rebuild(Content,
            // Card slots and refinable are display data since T-402 (the bag shows sockets and offers refining), so they are not probed here; nor are the
            // weapon attack, the level and job limits and the modifiers, which the item sheet prints since T-1046, nor a weapon's attack range, which the own
            // character's predicted walk toward a monster stops at since T-1063.
            items: Replace(Content.Items, "item.bone_dirk", i => i with { Equip = i.Equip! with { Element = "fire" } }),
            jobs: Replace(Content.Jobs, "job.warden", j => j with { JobExpTableId = sentinel, Requirements = new JobChangeRequirementsDef { MinBaseLevel = 888_002 } }),
            statuses: Replace(Content.Statuses, "status.stun", s => s with { Tags = [sentinel], MaxStacks = 888_003, TickIntervalMs = 888_004 }),
            npcs: Content.Npcs,
            quests: Replace(Content.Quests, "quest.first_hunt", q => q with { Repeatable = true, Rewards = [new ExpReward { Base = 888005 }] }));

        var json = Json(Export(probed));

        json.ShouldNotContain(sentinel);
        json.ShouldNotContain("888");
        Export(probed).FileBytes.ShouldBe(Export(Content).FileBytes);
    }

    // ---- T-1046: what the skill panel, the item sheet and the boss frame print ----

    private static JsonElement Entry(JsonElement root, string list, string id) => root.GetProperty(list).EnumerateArray().Single(e => e.GetProperty("id").GetString() == id);

    private static long[] Longs(JsonElement entry, string name) => entry.GetProperty(name).EnumerateArray().Select(n => n.GetInt64()).ToArray();

    [Fact]
    public void A_skill_carries_its_costs_and_cooldown_by_level_as_numbers()
    {
        using var doc = JsonDocument.Parse(Export(Content).FileBytes);
        var root = doc.RootElement;

        // Golden values: sp_cost 10 + level * 2, currency_cost 10 + level * 4, a fixed cooldown, an instant cast, five levels.
        var petty = Entry(root, "skills", "skill.petty_cash_liquidation");
        Longs(petty, "sp_cost").ShouldBe([12, 14, 16, 18, 20]);
        Longs(petty, "currency_cost").ShouldBe([14, 18, 22, 26, 30]);
        Longs(petty, "cooldown_ms").ShouldBe([10000], "one entry: the same at every level");
        petty.GetProperty("cast_time_ms").GetInt32().ShouldBe(0);
        petty.TryGetProperty("cast_times_ms", out _).ShouldBeFalse("a fixed cast time stays the one number");
        petty.GetProperty("max_level").GetInt32().ShouldBe(5);
        petty.GetProperty("passive").GetBoolean().ShouldBeFalse();
        petty.GetProperty("range").GetInt32().ShouldBe(2);

        Longs(Entry(root, "skills", "skill.shockwave"), "sp_cost").ShouldBe([16, 18, 20, 22, 24]);
        Entry(root, "skills", "skill.shockwave").TryGetProperty("currency_cost", out _).ShouldBeFalse("left out when a skill costs none");

        // A cast time and a cooldown that change with the level come as lists (cast_time_ms: 800 + level * 100; cooldown_ms: 8000 - level * 500).
        var bolt = Content.Skills.Get("skill.ember_bolt");
        var boltEntry = Entry(root, "skills", bolt.Id);
        Longs(boltEntry, "cast_times_ms").ShouldBe(Enumerable.Range(1, bolt.MaxLevel).Select(l => 800L + l * 100).ToArray());
        boltEntry.TryGetProperty("cast_time_ms", out _).ShouldBeFalse();
        var wind = Content.Skills.Get("skill.second_wind");
        Longs(Entry(root, "skills", wind.Id), "cooldown_ms").ShouldBe(Enumerable.Range(1, wind.MaxLevel).Select(l => 8000L - l * 500).ToArray());

        // A passive skill is never cast: it has none of them.
        foreach (var skill in Content.Skills.All.Where(s => s.Passive))
            Entry(root, "skills", skill.Id).EnumerateObject().Select(p => p.Name).ShouldNotContain(n => n == "sp_cost" || n == "currency_cost" || n == "cooldown_ms" || n == "cast_times_ms");
    }

    [Fact]
    public void The_costs_in_the_bundle_are_what_the_server_charges_a_caster_whose_stats_change_nothing()
    {
        // The bundle's numbers are worked out by the builder; the server charges by SkillRules. They must not drift: for every active skill and level, the
        // bundle says what SkillRules gives a caster with sp_cost_mod and cooldown_mod at 0.
        var bundle = ClientBundleBuilder.Build(Content);
        var sheet = Game.Tests.Server.TestCombat.PlayerSheet();
        var scratch = new Game.Shared.Formulas.FormulaContext();
        var checkedLevels = 0;
        foreach (var skill in Content.Skills.All.Where(s => !s.Passive))
        {
            var shown = bundle.Skills.Single(s => s.Id == skill.Id);
            var sp = Game.Shared.Formulas.Formula.Compile(skill.SpCost);
            var currency = Game.Shared.Formulas.Formula.Compile(skill.CurrencyCost);
            var cooldown = Game.Shared.Formulas.Formula.Compile(skill.CooldownMs);
            if (!sp.Variables.IsSubsetOf(["level"]) || !currency.Variables.IsSubsetOf(["level"]) || !cooldown.Variables.IsSubsetOf(["level"])) continue;
            for (var level = 1; level <= skill.MaxLevel; level++)
            {
                At(shown.SpCosts, level).ShouldBe(Game.Shared.Skills.SkillRules.SpCost(sheet, sp, level, scratch), $"{skill.Id} sp at {level}");
                At(shown.CurrencyCosts, level).ShouldBe(Game.Shared.Skills.SkillRules.CurrencyCost(sheet, currency, level, scratch), $"{skill.Id} currency at {level}");
                At(shown.CooldownsMs, level).ShouldBe(Game.Shared.Skills.SkillRules.Cooldown(sheet, cooldown, level, scratch), $"{skill.Id} cooldown at {level}");
                checkedLevels++;
            }
        }
        checkedLevels.ShouldBeGreaterThan(100);

        static long At(IReadOnlyList<long>? list, int level) => list is null ? 0 : list[Math.Min(level, list.Count) - 1];
    }

    [Fact]
    public void A_cost_that_reads_the_character_is_left_out_and_its_formula_never_goes_out()
    {
        // No skill of the content does this today. If one does, the client is told nothing rather than a wrong number or a formula to work out.
        var probed = Rebuild(Content, skills: Replace(Content.Skills, "skill.shockwave", s => s with { SpCost = "14 + level * 2 + base_level", CooldownMs = "6000 - agi * 10", CurrencyCost = "max_sp" }));
        var json = Json(Export(probed));
        using var doc = JsonDocument.Parse(json);
        var skill = Entry(doc.RootElement, "skills", "skill.shockwave");

        skill.TryGetProperty("sp_cost", out _).ShouldBeFalse();
        skill.TryGetProperty("cooldown_ms", out _).ShouldBeFalse();
        skill.TryGetProperty("currency_cost", out _).ShouldBeFalse();
        json.ShouldNotContain("base_level");
        json.ShouldNotContain("agi * 10");
        // Every by-level list of the real content holds whole numbers only: never a formula's text.
        using var real = JsonDocument.Parse(Export(Content).FileBytes);
        foreach (var entry in real.RootElement.GetProperty("skills").EnumerateArray())
            foreach (var name in new[] { "sp_cost", "currency_cost", "cooldown_ms", "cast_times_ms" })
                if (entry.TryGetProperty(name, out var list))
                {
                    list.GetArrayLength().ShouldBeOneOf(1, entry.GetProperty("max_level").GetInt32());
                    foreach (var number in list.EnumerateArray()) number.TryGetInt64(out var value).ShouldBeTrue();
                }
    }

    [Fact]
    public void An_item_carries_its_weight_its_limits_and_its_stat_lines_as_numbers()
    {
        using var doc = JsonDocument.Parse(Export(Content).FileBytes);
        var root = doc.RootElement;

        // Golden values from the item's file: weight 100, weapon_atk 36, base level 10, one job, STR +1 at every refine level.
        var hammer = Entry(root, "items", "item.rubber_stamp_hammer");
        hammer.GetProperty("weight").GetInt32().ShouldBe(100);
        hammer.GetProperty("min_level").GetInt32().ShouldBe(10);
        hammer.GetProperty("weapon_attack").GetInt32().ShouldBe(36);
        hammer.GetProperty("jobs").EnumerateArray().Select(j => j.GetString()).ShouldBe(["job.accounts_payable"]);
        var line = hammer.GetProperty("modifiers").EnumerateArray().Single();
        line.EnumerateObject().Select(p => p.Name).ShouldBe(["stat", "op", "amounts"]);
        line.GetProperty("stat").GetString().ShouldBe("str");
        line.GetProperty("op").GetString().ShouldBe("flat");
        Longs(line, "amounts").ShouldBe([1]);

        // A value that grows with the refine level (8 + refine * 3) comes as one number per level, 0 to the table's highest.
        var handbook = Entry(root, "items", "item.employee_handbook").GetProperty("modifiers").EnumerateArray().Single(m => m.GetProperty("stat").GetString() == "matk");
        Longs(handbook, "amounts").ShouldBe(Enumerable.Range(0, Content.Refine.MaxLevel + 1).Select(r => 8L + r * 3).ToArray());

        // A card's line, and a percent.
        var card = Entry(root, "items", "item.gelcap_card").GetProperty("modifiers").EnumerateArray().Single();
        (card.GetProperty("stat").GetString(), card.GetProperty("op").GetString()).ShouldBe(("max_hp", "percent"));
        Longs(card, "amounts").ShouldBe([8]);

        // Something that is not equipment has a weight and nothing else of these; prices, the stack size and effects stay out.
        var antidote = Entry(root, "items", "item.antidote");
        antidote.GetProperty("weight").GetInt32().ShouldBe(Content.Items.Get("item.antidote").Weight);
        antidote.EnumerateObject().Select(p => p.Name).ShouldNotContain(n => n == "min_level" || n == "jobs" || n == "modifiers" || n == "weapon_attack");
        foreach (var item in root.GetProperty("items").EnumerateArray())
            item.EnumerateObject().Select(p => p.Name).ShouldBeSubsetOf(["id", "name", "description", "kind", "icon", "ground", "slots", "weapon_type", "visual", "use_sfx", "equip_sfx",
                "card_slots", "refinable", "confirm_use", "untradeable", "weight", "min_level", "jobs", "weapon_attack", "attack_range", "modifiers"]);

        // A line the client could not print as a number (it reads a stat, or is not whole) is left out, and its formula with it.
        var probed = Rebuild(Content, items: Replace(Content.Items, "item.rubber_stamp_hammer", i => i with
        {
            Equip = i.Equip! with { Modifiers = [new ModifierDef("atk", ModifierOp.Flat, "str * 2"), new ModifierDef("crit", ModifierOp.Flat, "1.5"), new ModifierDef("luk", ModifierOp.Flat, "2")] },
        }));
        var json = Json(Export(probed));
        using var probedDoc = JsonDocument.Parse(json);
        Entry(probedDoc.RootElement, "items", "item.rubber_stamp_hammer").GetProperty("modifiers").EnumerateArray().Select(m => m.GetProperty("stat").GetString()).ShouldBe(["luk"]);
        json.ShouldNotContain("str * 2");
    }

    [Fact]
    public void A_boss_is_flagged_and_nothing_else_of_a_monster_goes_out()
    {
        var text = Json(Export(Content));
        using var doc = JsonDocument.Parse(text);
        var root = doc.RootElement;
        var bosses = Content.Monsters.All.Where(m => m.Boss).Select(m => m.Id).ToList();
        bosses.Count.ShouldBeGreaterThan(5, "the roster");

        root.GetProperty("monsters").EnumerateArray().Where(m => m.TryGetProperty("boss", out _)).Select(m => m.GetProperty("id").GetString()).ShouldBe(bosses, ignoreOrder: true);

        // Hard rule 11: no phase data, thresholds, stats, drops, AI or spawns, by key anywhere in the bundle...
        var keys = new List<string>();
        CollectKeys(root, keys);
        string[] denied = ["phase", "phases", "threshold", "thresholds", "race", "size", "element", "immovable", "schedule", "taunt", "chase"];   // ("aggro" is a sound key of a monster)
        foreach (var key in keys.Distinct())
            foreach (var word in key.Split('_')) denied.ShouldNotContain(word, $"key '{key}'");
        foreach (var monster in root.GetProperty("monsters").EnumerateArray())
            foreach (var property in monster.EnumerateObject()) property.Value.ValueKind.ShouldNotBe(JsonValueKind.Number, "a monster's record has no number at all");
        // ...and a boss's record is its id, name, model, sounds and the flag: every number of every boss changed, the bytes stay the same.
        var probed = Content;
        foreach (var id in bosses)
            probed = Rebuild(probed, monsters: Replace(probed.Monsters, id, m => m with
            {
                Level = 97, BaseExp = 777_001, JobExp = 777_002, AttackRange = 9, HitRadius = 4, Immovable = !m.Immovable,
                Stats = new Dictionary<string, double> { ["max_hp"] = 777_003, ["atk"] = 777_004 },
                DropTableIds = [], ScheduleId = null,
                Ai = new MonsterAiDef { Aggressive = true, AggroRange = 29, ChaseRange = 31, TauntResist = 0.777, Skills = [new MonsterSkillDef { SkillId = "skill.shockwave", Chance = 0.777, FromPhase = 1 }] },
                Phases = [new MonsterPhaseDef { AtHpPercent = 77, Skills = [new MonsterPhaseSkillDef { SkillId = "skill.shockwave", Level = 7 }] }, new MonsterPhaseDef { AtHpPercent = 7 }],
            }));
        Export(probed).FileBytes.ShouldBe(Export(Content).FileBytes);
    }

    // ---- helpers ----

    private static string Hash(ContentDatabase content) => Export(content).Hash;

    private static void CollectKeys(JsonElement element, List<string> keys)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var p in element.EnumerateObject())
                {
                    keys.Add(p.Name);
                    CollectKeys(p.Value, keys);
                }
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray()) CollectKeys(item, keys);
                break;
        }
    }

    private static void CollectStrings(JsonElement element, List<string> strings)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var p in element.EnumerateObject())
                {
                    if (p.Name != "cells" && p.Name != "content_hash") CollectStrings(p.Value, strings);
                }
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray()) CollectStrings(item, strings);
                break;
            case JsonValueKind.String:
                strings.Add(element.GetString()!);
                break;
        }
    }

    private static Registry<T> Replace<T>(Registry<T> registry, string id, Func<T, T> change) where T : class, IDefinition =>
        new(registry.All.Select(d => d.Id == id ? change(d) : d));

    private static ContentDatabase Rebuild(
        ContentDatabase c, Registry<JobDef>? jobs = null, Registry<SkillDef>? skills = null, Registry<ItemDef>? items = null,
        Registry<MonsterDef>? monsters = null, Registry<StatusDef>? statuses = null, Registry<QuestDef>? quests = null,
        Registry<NpcDef>? npcs = null, Registry<DropTableDef>? drops = null, Registry<MapDef>? maps = null,
        Registry<ExpTableDef>? expTables = null, FormulaSetDef? formulas = null, BalanceDef? balance = null, RefineDef? refine = null) =>
        new(jobs ?? c.Jobs, skills ?? c.Skills, items ?? c.Items, monsters ?? c.Monsters, statuses ?? c.Statuses, quests ?? c.Quests,
            npcs ?? c.Npcs, c.Dialogue, drops ?? c.Drops, maps ?? c.Maps, expTables ?? c.ExpTables, formulas ?? c.Formulas, c.Elements,
            balance ?? c.Balance, c.Appearance, grids: c.Grids, refine: refine ?? c.Refine, shops: c.Shops, outfits: c.Outfits);
}
