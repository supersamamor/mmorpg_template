using System.Text;
using Game.Server.Net;
using Game.Server.World;
using Game.Server.World.Aoi;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.Server;

namespace Game.Tests.Network;

/// <summary>Golden JSON of every message type (ARCHITECTURE §10) and round trips through <see cref="ProtocolJson"/>.</summary>
public class ProtocolJsonTests
{
    private static readonly EntityRecord Walker = new(7, EntityKinds.Monster, "monster.gel_slime", new GridCell(3, 4), Directions.E, new GridCell(4, 4), 3.514);
    private static readonly EntityRecord Standing = new(42, EntityKinds.Player, null, new GridCell(12, 12), Directions.N, null, 0);
    private static readonly EntityRecord Hurt = new(7, EntityKinds.Monster, "monster.gel_slime", new GridCell(3, 4), Directions.E, null, 0, 0.37);
    private static readonly EntityRecord Corpse = new(8, EntityKinds.Monster, "monster.gel_slime", new GridCell(4, 4), Directions.W, null, 0, 0, Dead: true);
    private static readonly EntityRecord Loot = new(9, EntityKinds.Item, "item.gel_glob", new GridCell(4, 5), Directions.S, null, 0, Quantity: 2, Mine: true);

    public static TheoryData<string, ClientMessage, string> ClientGolden => new()
    {
        { "hello", new HelloMessage(1, "Ada"), """{"type":"hello","version":1,"name":"Ada"}""" },
        { "hello with content hash", new HelloMessage(1, "Ada", "ab12"), """{"type":"hello","version":1,"name":"Ada","content":"ab12"}""" },
        { "hello with a resume token", new HelloMessage(1, null, "ab12", "Qk3x-_9"), """{"type":"hello","version":1,"resume":"Qk3x-_9","content":"ab12"}""" },
        { "hello with a session", new HelloMessage(1, null, "ab12", null, "Zk3x-_9", "0198"), """{"type":"hello","version":1,"session":"Zk3x-_9","character":"0198","content":"ab12"}""" },
        { "move", new MoveMessage(new GridCell(12, 9)), """{"type":"move","cell":[12,9]}""" },
        { "stop", new StopMessage(), """{"type":"stop"}""" },
        { "attack", new AttackMessage(7), """{"type":"attack","target":7}""" },
        { "stop_attack", new StopAttackMessage(), """{"type":"stop_attack"}""" },
        { "respawn", new RespawnMessage(), """{"type":"respawn"}""" },
        { "ping", new PingMessage(7), """{"type":"ping","seq":7}""" },
        { "logout", new LogoutMessage(), """{"type":"logout"}""" },
        { "pick_up", new PickUpMessage(9), """{"type":"pick_up","target":9}""" },
        { "use_item", new UseItemMessage(12), """{"type":"use_item","entry":12}""" },
        { "equip", new EquipMessage(12), """{"type":"equip","entry":12}""" },
        { "equip into a slot", new EquipMessage(12, "accessory_2"), """{"type":"equip","entry":12,"slot":"accessory_2"}""" },
        { "unequip", new UnequipMessage("weapon"), """{"type":"unequip","slot":"weapon"}""" },
        { "drop_item", new DropItemMessage(12, 2), """{"type":"drop_item","entry":12,"quantity":2}""" },
        { "insert_card", new InsertCardMessage(7, 12), """{"type":"insert_card","entry":7,"card":12}""" },
        { "refine", new RefineMessage(7), """{"type":"refine","entry":7}""" },
        { "use_skill on an entity", new UseSkillMessage("skill.twin_strike", null, 7), """{"type":"use_skill","skill":"skill.twin_strike","target":7}""" },
        { "use_skill on the ground at a level", new UseSkillMessage("skill.mana_font", 2, null, new GridCell(5, 6)), """{"type":"use_skill","skill":"skill.mana_font","level":2,"cell":[5,6]}""" },
        { "learn_skill", new LearnSkillMessage("skill.twin_strike"), """{"type":"learn_skill","skill":"skill.twin_strike"}""" },
        { "change_job", new ChangeJobMessage("job.spellbinder"), """{"type":"change_job","job":"job.spellbinder"}""" },
        { "raise_stat", new RaiseStatMessage("str", 2), """{"type":"raise_stat","stat":"str","amount":2}""" },
        { "talk", new TalkMessage(12), """{"type":"talk","target":12}""" },
        { "dialogue_choice", new DialogueChoiceMessage(2), """{"type":"dialogue_choice","index":2}""" },
        { "dialogue_close", new DialogueCloseMessage(), """{"type":"dialogue_close"}""" },
        { "abandon_quest", new AbandonQuestMessage("quest.first_hunt"), """{"type":"abandon_quest","quest":"quest.first_hunt"}""" },
        { "track_claim", new TrackClaimMessage("track.dtr", 50), """{"type":"track_claim","track":"track.dtr","points":50}""" },   // T-1016
        { "track_claim voucher", new TrackClaimMessage("track.dtr", 0, Voucher: true), """{"type":"track_claim","track":"track.dtr","voucher":true}""" },
        { "shop_buy", new ShopBuyMessage("item.healing_draught", 5), """{"type":"shop_buy","item":"item.healing_draught","quantity":5}""" },
        { "shop_sell", new ShopSellMessage(12, 3), """{"type":"shop_sell","entry":12,"quantity":3}""" },
        {
            "start_autopilot", new StartAutopilotMessage(["quest.first_hunt", "quest.gear_up"], [new SkillLevelRecord("skill.twin_strike", 2), new SkillLevelRecord("skill.second_wind", 1)]),
            """{"type":"start_autopilot","quests":["quest.first_hunt","quest.gear_up"],"skills":[["skill.twin_strike",2],["skill.second_wind",1]]}"""
        },
        { "start_autopilot without skills", new StartAutopilotMessage(["quest.first_hunt"], []), """{"type":"start_autopilot","quests":["quest.first_hunt"],"skills":[]}""" },
        {
            "start_autopilot, auto-battle (T-811)", new StartAutopilotMessage([], [new SkillLevelRecord("skill.twin_strike", 0)], "nearby"),
            """{"type":"start_autopilot","quests":[],"skills":[["skill.twin_strike",0]],"battle":"nearby"}"""
        },
        {
            "start_autopilot, support mode (T-1097)", new StartAutopilotMessage([], [new SkillLevelRecord("skill.second_wind", 0)], null, 42, 60, true),
            """{"type":"start_autopilot","quests":[],"skills":[["skill.second_wind",0]],"support":42,"heal_below":60,"assist":true}"""
        },
        { "start_autopilot, support mode with the content's options", new StartAutopilotMessage([], [], null, 7), """{"type":"start_autopilot","quests":[],"skills":[],"support":7}""" },
        { "stop_autopilot", new StopAutopilotMessage(), """{"type":"stop_autopilot"}""" },
        { "set_outfit", new SetOutfitMessage("head", "outfit.rain_cloak"), """{"type":"set_outfit","slot":"head","outfit":"outfit.rain_cloak"}""" },
        { "set_outfit to nothing", new SetOutfitMessage("head"), """{"type":"set_outfit","slot":"head"}""" },
        { "set_outfit hides them all", new SetOutfitMessage(null, null, true), """{"type":"set_outfit","hidden":true}""" },
        { "chat map", new ChatMessage("map", null, "hello"), """{"type":"chat","channel":"map","text":"hello"}""" },
        { "chat whisper", new ChatMessage("whisper", "Ada", "café <b>"), """{"type":"chat","channel":"whisper","to":"Ada","text":"caf\u00E9 \u003Cb\u003E"}""" },
        { "block", new BlockMessage("Ada"), """{"type":"block","name":"Ada"}""" },
        { "unblock", new UnblockMessage("Ada"), """{"type":"unblock","name":"Ada"}""" },
        { "report", new ReportMessage(812), """{"type":"report","line":812}""" },
        { "party_invite by name", new PartyInviteMessage("Bo", null), """{"type":"party_invite","name":"Bo"}""" },
        { "party_invite by tap", new PartyInviteMessage(null, 43), """{"type":"party_invite","target":43}""" },
        { "party_answer", new PartyAnswerMessage(true), """{"type":"party_answer","accept":true}""" },
        { "party_answer no", new PartyAnswerMessage(false), """{"type":"party_answer","accept":false}""" },
        { "party_leave", new PartyLeaveMessage(), """{"type":"party_leave"}""" },
        { "party_kick", new PartyKickMessage(43), """{"type":"party_kick","target":43}""" },
        { "party_lead", new PartyLeadMessage(43), """{"type":"party_lead","target":43}""" },
        { "trade_ask", new TradeAskMessage(43), """{"type":"trade_ask","target":43}""" },
        { "trade_answer", new TradeAnswerMessage(true), """{"type":"trade_answer","accept":true}""" },
        { "trade_offer", new TradeOfferMessage(1207, 3), """{"type":"trade_offer","entry":1207,"quantity":3}""" },
        { "trade_offer out", new TradeOfferMessage(1207, 0), """{"type":"trade_offer","entry":1207,"quantity":0}""" },
        { "trade_currency", new TradeCurrencyMessage(5_000_000_000), """{"type":"trade_currency","currency":5000000000}""" },
        { "trade_lock", new TradeLockMessage(), """{"type":"trade_lock"}""" },
        { "trade_unlock", new TradeUnlockMessage(), """{"type":"trade_unlock"}""" },
        { "trade_confirm", new TradeConfirmMessage(7), """{"type":"trade_confirm","version":7}""" },
        { "trade_cancel", new TradeCancelMessage(), """{"type":"trade_cancel"}""" },
        { "guild_found", new GuildFoundMessage("Iron Oaks", "icon.emblem.oak"), """{"type":"guild_found","name":"Iron Oaks","emblem":"icon.emblem.oak"}""" },
        { "guild_invite by name", new GuildInviteMessage("Bo", null), """{"type":"guild_invite","name":"Bo"}""" },
        { "guild_invite by tap", new GuildInviteMessage(null, 43), """{"type":"guild_invite","target":43}""" },
        { "guild_answer", new GuildAnswerMessage(true), """{"type":"guild_answer","accept":true}""" },
        { "guild_leave", new GuildLeaveMessage(), """{"type":"guild_leave"}""" },
        { "guild_kick", new GuildKickMessage(12), """{"type":"guild_kick","member":12}""" },
        { "guild_rank", new GuildRankMessage(12, 1), """{"type":"guild_rank","member":12,"rank":1}""" },
        { "guild_ranks", new GuildRanksMessage([new GuildRankRecord("Officer", ["invite", "kick"]), new GuildRankRecord("Member", [])]),
            """{"type":"guild_ranks","ranks":[{"name":"Officer","permissions":["invite","kick"]},{"name":"Member","permissions":[]}]}""" },
        { "guild_lead", new GuildLeadMessage(12), """{"type":"guild_lead","member":12}""" },
        { "guild_notice", new GuildNoticeMessage("Meet at the well"), """{"type":"guild_notice","text":"Meet at the well"}""" },
        { "guild_storage_open", new GuildStorageOpenMessage(), """{"type":"guild_storage_open"}""" },
        { "guild_deposit", new GuildDepositMessage(981, 5, 0), """{"type":"guild_deposit","entry":981,"quantity":5}""" },
        { "guild_withdraw", new GuildWithdrawMessage(null, 0, 300), """{"type":"guild_withdraw","currency":300}""" },
        { "storage_deposit", new StorageDepositMessage(981, 5, 0), """{"type":"storage_deposit","entry":981,"quantity":5}""" },
        { "storage_deposit currency", new StorageDepositMessage(null, 0, 300), """{"type":"storage_deposit","currency":300}""" },
        { "storage_withdraw", new StorageWithdrawMessage(981, 2, 0), """{"type":"storage_withdraw","entry":981,"quantity":2}""" },
        { "storage_withdraw currency", new StorageWithdrawMessage(null, 0, 300), """{"type":"storage_withdraw","currency":300}""" },
        // T-1019: the duo bond's intents. A card is option ids only; a field left out is "not said".
        { "duo_card", new DuoCardMessage(new DuoCardRecord("playstyle.chill", "shift.night", "voice.sometimes", ["dept.finance", "dept.it"], true)),
            """{"type":"duo_card","playstyle":"playstyle.chill","shift":"shift.night","voice":"voice.sometimes","tags":["dept.finance","dept.it"],"looking":true}""" },
        { "duo_card that says nothing", new DuoCardMessage(new DuoCardRecord(null, null, null, [], false)), """{"type":"duo_card"}""" },
        { "duo_discover", new DuoDiscoverMessage(2), """{"type":"duo_discover","page":2}""" },
        { "duo_ask by name", new DuoAskMessage("Bo", null), """{"type":"duo_ask","name":"Bo"}""" },
        { "duo_ask by id", new DuoAskMessage(null, 43), """{"type":"duo_ask","target":43}""" },
        { "duo_answer", new DuoAnswerMessage(true), """{"type":"duo_answer","accept":true}""" },
        { "duo_break", new DuoBreakMessage(), """{"type":"duo_break"}""" },
        { "duo_check_in", new DuoCheckInMessage(), """{"type":"duo_check_in"}""" },
        { "duo_teleport", new DuoTeleportMessage(), """{"type":"duo_teleport"}""" },
        { "duo_revive", new DuoReviveMessage(), """{"type":"duo_revive"}""" },
        // T-1021: the dungeon queue's intents.
        { "queue_join one dungeon", new QueueJoinMessage(["map.after_hours_floor"]), """{"type":"queue_join","dungeons":["map.after_hours_floor"]}""" },
        { "queue_join any", new QueueJoinMessage([]), """{"type":"queue_join"}""" },
        { "queue_leave", new QueueLeaveMessage(), """{"type":"queue_leave"}""" },
        { "queue_answer", new QueueAnswerMessage(false), """{"type":"queue_answer","accept":false}""" },
        { "queue_look", new QueueLookMessage(), """{"type":"queue_look"}""" },
        // T-1023: the risk mode's one intent.
        { "risk_toggle on", new RiskToggleMessage("risk_mode.overtime", true), """{"type":"risk_toggle","mode":"risk_mode.overtime","on":true}""" },
        { "risk_toggle off", new RiskToggleMessage("risk_mode.overtime", false), """{"type":"risk_toggle","mode":"risk_mode.overtime","on":false}""" },
        // T-1024: the vending stall's four intents; the data of an opening and of a purchase is under "stall", and neither carries a price to pay.
        { "stall_open", new StallOpenMessage("gear", [new StallOfferRecord(17, 3, 250), new StallOfferRecord(21, 1, 9000)]), """{"type":"stall_open","stall":{"sign":"gear","items":[[17,3,250],[21,1,9000]]}}""" },
        { "stall_close", new StallCloseMessage(), """{"type":"stall_close"}""" },
        { "stall_view", new StallViewMessage(42), """{"type":"stall_view","target":42}""" },
        { "stall_buy", new StallBuyMessage(42, 7, 17, 2), """{"type":"stall_buy","stall":{"target":42,"id":7,"entry":17,"quantity":2}}""" },
        // T-1025: the two channel intents; neither says anything the server does not decide.
        { "channel_list", new ChannelListMessage(), """{"type":"channel_list"}""" },
        { "channel_switch", new ChannelSwitchMessage(2), """{"type":"channel_switch","number":2}""" },
        // T-1026: the five war intents; none says anything the server does not decide (no team, no cell, no guild).
        { "war_look", new WarLookMessage(), """{"type":"war_look"}""" },
        { "war_signup", new WarSignUpMessage("war.hostile_takeover"), """{"type":"war_signup","war":"war.hostile_takeover"}""" },
        { "war_withdraw", new WarWithdrawMessage("war.hostile_takeover"), """{"type":"war_withdraw","war":"war.hostile_takeover"}""" },
        { "war_join", new WarJoinMessage("war.hostile_takeover"), """{"type":"war_join","war":"war.hostile_takeover"}""" },
        { "war_leave", new WarLeaveMessage(), """{"type":"war_leave"}""" },
    };

    public static TheoryData<string, ServerMessage, string> ServerGolden => new()
    {
        { "welcome", new WelcomeMessage(1, 42, "map.starter_meadow", 10), """{"type":"welcome","version":1,"id":42,"map":"map.starter_meadow","tick_rate":10}""" },
        { "welcome with content hash", new WelcomeMessage(1, 42, "map.starter_meadow", 10, "ab12"), """{"type":"welcome","version":1,"id":42,"map":"map.starter_meadow","tick_rate":10,"content":"ab12"}""" },
        {
            "welcome with a resume token", new WelcomeMessage(1, 42, "map.starter_meadow", 10, "ab12", "Qk3x-_9"),
            """{"type":"welcome","version":1,"id":42,"map":"map.starter_meadow","tick_rate":10,"content":"ab12","token":"Qk3x-_9"}"""
        },
        {
            "snapshot", new SnapshotMessage(120, "map.starter_meadow", 42, [Walker, Standing]),
            """{"type":"snapshot","tick":120,"map":"map.starter_meadow","id":42,"entities":[""" +
            """{"id":7,"kind":"monster","display_key":"monster.gel_slime","cell":[3,4],"facing":"e","next":[4,4],"speed":3.51},""" +
            """{"id":42,"kind":"player","cell":[12,12],"facing":"n"}]}"""
        },
        {
            "delta", new DeltaMessage(121, [Standing],
                [
                    new ChangeRecord(7, ChangedFields.Cell | ChangedFields.Next, new GridCell(4, 4), null, new GridCell(5, 4), 0, null),
                    new ChangeRecord(8, ChangedFields.Cell | ChangedFields.Next | ChangedFields.Speed, new GridCell(5, 4), null, null, 0, null),
                    new ChangeRecord(9, ChangedFields.Facing | ChangedFields.DisplayKey, default, Directions.Sw, null, 0, null),
                ], [3, 5]),
            """{"type":"delta","tick":121,"appeared":[{"id":42,"kind":"player","cell":[12,12],"facing":"n"}],"changed":[{"id":7,"cell":[4,4],"next":[5,4]},{"id":8,"cell":[5,4],"next":null,"speed":0},{"id":9,"facing":"sw","display_key":null}],"disappeared":[3,5]}"""
        },
        { "delta, only gone", new DeltaMessage(5, [], [], [9]), """{"type":"delta","tick":5,"disappeared":[9]}""" },
        {
            "snapshot with combat: HP bar, a corpse, a ground item, own vitals",
            new SnapshotMessage(130, "map.starter_meadow", 42, [Hurt, Corpse, Loot, Standing with { Hp = 0.8 }], new VitalsRecord(40, 50, 9, 11)),
            """{"type":"snapshot","tick":130,"map":"map.starter_meadow","id":42,"entities":[""" +
            """{"id":7,"kind":"monster","display_key":"monster.gel_slime","cell":[3,4],"facing":"e","hp":0.37},""" +
            """{"id":8,"kind":"monster","display_key":"monster.gel_slime","cell":[4,4],"facing":"w","hp":0,"dead":true},""" +
            """{"id":9,"kind":"item","display_key":"item.gel_glob","cell":[4,5],"facing":"s","quantity":2,"mine":true},""" +
            """{"id":42,"kind":"player","cell":[12,12],"facing":"n","hp":0.8}],"vitals":{"hp":40,"max_hp":50,"sp":9,"max_sp":11}}"""
        },
        {
            "delta with combat: hits, HP, death, loot priority over, own vitals",
            new DeltaMessage(131, [],
                [
                    new ChangeRecord(7, ChangedFields.Hp, default, null, null, 0, null, Hp: 0.12),
                    new ChangeRecord(8, ChangedFields.Hp | ChangedFields.Dead, default, null, null, 0, null, Hp: 0, Dead: true),
                    new ChangeRecord(9, ChangedFields.Mine, default, null, null, 0, null, Mine: true),
                ], [],
                [new HitRecord(42, 7, 13, "crit"), new HitRecord(7, 42, 0, "miss")], new VitalsRecord(38, 50, 9, 11)),
            """{"type":"delta","tick":131,"changed":[{"id":7,"hp":0.12},{"id":8,"hp":0,"dead":true},{"id":9,"mine":true}],"hits":""" +
            """[[42,7,13,"crit"],[7,42,0,"miss"]],"vitals":{"hp":38,"max_hp":50,"sp":9,"max_sp":11}}"""
        },
        { "delta, only hits", new DeltaMessage(6, [], [], [], [new HitRecord(3, 4, 5, "hit")]), """{"type":"delta","tick":6,"hits":[[3,4,5,"hit"]]}""" },
        {
            // T-1092 (D-1091 choice 1 A): a skill's hit names the skill; skills that hit nothing (a heal on someone, a ground skill) come as uses.
            "delta with a skill hit and two uses",
            new DeltaMessage(8, [], [], [], [new HitRecord(3, 4, 5, "crit", "skill.ember_bolt"), new HitRecord(4, 3, 2, "hit")],
                Uses: [new UseRecord(3, "skill.heal", 9, new GridCell(12, 7)), new UseRecord(3, "skill.firewall", null, new GridCell(15, 3))]),
            """{"type":"delta","tick":8,"hits":[[3,4,5,"crit","skill.ember_bolt"],[4,3,2,"hit"]],"uses":[[3,"skill.heal",9,12,7],[3,"skill.firewall",null,15,3]]}"""
        },
        {
            "autopilot running", new AutopilotMessage("running", "quest.first_hunt", "hunting", null),
            """{"type":"autopilot","mode":"running","quest":"quest.first_hunt","doing":"hunting"}"""
        },
        { "autopilot paused", new AutopilotMessage("paused", "quest.gear_up", null, "needs_equip"), """{"type":"autopilot","mode":"paused","quest":"quest.gear_up","reason":"needs_equip"}""" },
        { "autopilot off", new AutopilotMessage("off", null, null, "finished"), """{"type":"autopilot","mode":"off","reason":"finished"}""" },
        { "autopilot, auto-battle (T-811)", new AutopilotMessage("running", null, "fighting", null), """{"type":"autopilot","mode":"running","doing":"fighting"}""" },
        {
            "wardrobe", new WardrobeMessage(["outfit.harvest_garland", "outfit.rain_cloak"], [new ShownOutfit("head", "outfit.rain_cloak"), new ShownOutfit("body", "outfit.harvest_garland")], true),
            """{"type":"wardrobe","owned":["outfit.harvest_garland","outfit.rain_cloak"],"chosen":{"head":"outfit.rain_cloak","body":"outfit.harvest_garland"},"hidden":true}"""
        },
        { "wardrobe, empty", new WardrobeMessage([], [], false), """{"type":"wardrobe","owned":[],"chosen":{}}""" },
        {
            "rejected set_outfit", new RejectedMessage(MessageTypes.SetOutfit, OutfitReasons.NotOwned, null, Slot: "head", Item: "outfit.rain_cloak"),
            """{"type":"rejected","intent":"set_outfit","reason":"not_owned","slot":"head","item":"outfit.rain_cloak"}"""
        },
        {
            "snapshot and delta with outfits", new DeltaMessage(9, [Standing with { Outfit = [new ShownOutfit("head", "outfit.rain_cloak")] }],
                [new ChangeRecord(43, ChangedFields.Outfit, default, null, null, 0, null, Outfit: [new ShownOutfit("back", "outfit.rain_cloak")]),
                    new ChangeRecord(44, ChangedFields.Outfit, default, null, null, 0, null, Outfit: [])], []),
            """{"type":"delta","tick":9,"appeared":[{"id":42,"kind":"player","cell":[12,12],"facing":"n","outfit":{"head":"outfit.rain_cloak"}}],"changed":""" +
            """[{"id":43,"outfit":{"back":"outfit.rain_cloak"}},{"id":44,"outfit":{}}]}"""
        },
        { "rejected", new RejectedMessage("move", "no_path", new GridCell(30, 2)), """{"type":"rejected","intent":"move","reason":"no_path","cell":[30,2]}""" },
        {
            "rejected attack", new RejectedMessage("attack", "target_gone", null, 99),
            """{"type":"rejected","intent":"attack","reason":"target_gone","target":99}"""
        },
        {
            "delta with casts: a cast bar opens and one closes",
            new DeltaMessage(7, [], [], [], null, null, [new CastRecord(7, "skill.ember_bolt", 993)], [new CastEndRecord(9, "skill.venom_sting", "done")]),
            """{"type":"delta","tick":7,"casts":[[7,"skill.ember_bolt",993]],"cast_ends":[[9,"skill.venom_sting","done"]]}"""
        },
        {
            // T-1081: a ground zone in view (a foe's puddle arming in 400 ms, 7.9 s left) and a friend's field without a vfx key.
            "snapshot with ground zones",
            new SnapshotMessage(150, "map.tower_rooftop", 42, [Standing], null,
                [new ZoneRecord(3, new GridCell(12, 7), 1, false, 7900, 400, "vfx.skill.shockwave"), new ZoneRecord(4, new GridCell(2, 3), 2, true, 1200, 0, null)]),
            """{"type":"snapshot","tick":150,"map":"map.tower_rooftop","id":42,"entities":[{"id":42,"kind":"player","cell":[12,12],"facing":"n"}],"zones":[[3,12,7,1,false,7900,400,"vfx.skill.shockwave"],[4,2,3,2,true,1200,0,null]]}"""
        },
        {
            "delta with a zone that came into view and two that are gone",
            new DeltaMessage(151, [], [], [], Zones: [new ZoneRecord(5, new GridCell(30, 20), 1, true, 20000, 500, "vfx.skill.buff")], ZonesGone: [3, 4]),
            """{"type":"delta","tick":151,"zones":[[5,30,20,1,true,20000,500,"vfx.skill.buff"]],"zones_gone":[3,4]}"""
        },
        {
            "skills", new SkillsMessage("job.wanderer", 3, [new SkillLevelRecord("skill.second_wind", 2)], [new SkillCooldownRecord("skill.second_wind", 4000)], ["job.spellbinder"]),
            """{"type":"skills","job":"job.wanderer","points":3,"levels":[["skill.second_wind",2]],"cooldowns":[["skill.second_wind",4000]],"jobs":["job.spellbinder"]}"""
        },
        { "skills, nothing yet", new SkillsMessage("job.wanderer", 0, [], [], []), """{"type":"skills","job":"job.wanderer","points":0,"levels":[],"cooldowns":[],"jobs":[]}""" },
        { "cooldown", new CooldownMessage("skill.twin_strike", 1500), """{"type":"cooldown","skill":"skill.twin_strike","ms":1500}""" },
        {
            "dialogue", new DialogueMessage(12, "npc.guide", null, "Hello.", [new DialogueChoiceRecord(0, "Hi"), new DialogueChoiceRecord(2, "Bye")], false),
            """{"type":"dialogue","npc":12,"speaker":"npc.guide","text":"Hello.","choices":[{"index":0,"text":"Hi"},{"index":2,"text":"Bye"}]}"""
        },
        {
            "dialogue continue", new DialogueMessage(12, "npc.guide", "portrait.x", "Go.", [], true),
            """{"type":"dialogue","npc":12,"speaker":"npc.guide","portrait":"portrait.x","text":"Go.","choices":[],"more":true}"""
        },
        {
            "dialogue with a wait (T-1017)", new DialogueMessage(12, "npc.guide", null, "Sign.", [], true, 5000),
            """{"type":"dialogue","npc":12,"speaker":"npc.guide","text":"Sign.","choices":[],"more":true,"wait_ms":5000}"""
        },
        { "dialogue_ended", new DialogueEndedMessage(DialogueEndReasons.MovedAway), """{"type":"dialogue_ended","reason":"moved_away"}""" },
        { "service_opened", new ServiceOpenedMessage(ServiceIds.Refine, 12), """{"type":"service_opened","service":"refine","npc":12}""" },
        {
            "shop", new ShopMessage(12, "shop.meadow_goods", 99, [new ShopStockRecord("item.healing_draught", 40), new ShopStockRecord("item.bone_dirk", 100)], [new ShopStockRecord("item.gel_glob", 4)]),
            """{"type":"shop","npc":12,"shop":"shop.meadow_goods","max_quantity":99,"stock":[{"item":"item.healing_draught","price":40},{"item":"item.bone_dirk","price":100}],"sell":[{"item":"item.gel_glob","price":4}]}"""
        },
        { "shop, empty", new ShopMessage(12, "shop.x", 1, [], []), """{"type":"shop","npc":12,"shop":"shop.x","max_quantity":1,"stock":[],"sell":[]}""" },
        {
            "rejected shop_buy", new RejectedMessage(MessageTypes.ShopBuy, ItemReasons.CannotAfford, null, Item: "item.healing_draught"),
            """{"type":"rejected","intent":"shop_buy","reason":"cannot_afford","item":"item.healing_draught"}"""
        },
        {
            "rejected shop_sell", new RejectedMessage(MessageTypes.ShopSell, ItemReasons.NotSellable, null, Entry: 12),
            """{"type":"rejected","intent":"shop_sell","reason":"not_sellable","entry":12}"""
        },
        {
            "stats", new StatsMessage(4, [new StatRecord("str", 3, 2), new StatRecord("luk", 99, 0)], [new DerivedRecord("atk", 12), new DerivedRecord("max_hp", 55)]),
            """{"type":"stats","points":4,"stats":[["str",3,2],["luk",99,0]],"derived":[["atk",12],["max_hp",55]]}"""
        },
        { "stats, nothing yet", new StatsMessage(0, [], []), """{"type":"stats","points":0,"stats":[],"derived":[]}""" },
        {
            "rejected talk", new RejectedMessage(MessageTypes.Talk, DialogueReasons.Unreachable, null, 12),
            """{"type":"rejected","intent":"talk","reason":"unreachable","target":12}"""
        },
        {
            "rejected raise_stat", new RejectedMessage(MessageTypes.RaiseStat, StatReasons.NotEnoughPoints, null, Stat: "str"),
            """{"type":"rejected","intent":"raise_stat","reason":"not_enough_points","stat":"str"}"""
        },
        {
            "rejected skill intent", new RejectedMessage("use_skill", "on_cooldown", null, 7, Skill: "skill.twin_strike"),
            """{"type":"rejected","intent":"use_skill","reason":"on_cooldown","target":7,"skill":"skill.twin_strike"}"""
        },
        { "attack_stopped", new AttackStoppedMessage(7, "target_dead"), """{"type":"attack_stopped","target":7,"reason":"target_dead"}""" },
        {
            "exp", new ExpMessage(2, 5, 24, 1, 4, 10),
            """{"type":"exp","base_level":2,"base_exp":5,"base_next":24,"job_level":1,"job_exp":4,"job_next":10}"""
        },
        { "level_up", new LevelUpMessage(3, null), """{"type":"level_up","base_level":3}""" },
        { "level_up, job", new LevelUpMessage(null, 2), """{"type":"level_up","job_level":2}""" },
        { "you_died", new YouDiedMessage(7), """{"type":"you_died","killer":7}""" },
        { "you_died, no killer", new YouDiedMessage(null), """{"type":"you_died"}""" },
        { "respawned", new RespawnedMessage("map.starter_meadow", new GridCell(12, 12), 26), """{"type":"respawned","map":"map.starter_meadow","cell":[12,12],"hp":26}""" },
        {
            "rejected item intent", new RejectedMessage("equip", "level_too_low", null, null, 12, "weapon"),
            """{"type":"rejected","intent":"equip","reason":"level_too_low","entry":12,"slot":"weapon"}"""
        },
        {
            "players with a weapon and worn items",
            new SnapshotMessage(140, "map.starter_meadow", 42, [Standing with { Weapon = "dagger", Worn = ["item.bone_dirk", "item.leather_cap"] }]),
            """{"type":"snapshot","tick":140,"map":"map.starter_meadow","id":42,"entities":[""" +
            """{"id":42,"kind":"player","cell":[12,12],"facing":"n","weapon":"dagger","worn":["item.bone_dirk","item.leather_cap"]}]}"""
        },
        {
            "delta: a player took its weapon off",
            new DeltaMessage(141, [], [new ChangeRecord(42, ChangedFields.Look, default, null, null, 0, null, Weapon: "unarmed", Worn: [])], []),
            """{"type":"delta","tick":141,"changed":[{"id":42,"weapon":"unarmed","worn":[]}]}"""
        },
        {
            "inventory", new InventoryMessage(4, 100, 45, 2040, "normal", [new InventoryEntryRecord(1, "item.bone_dirk", 1, "weapon"), new InventoryEntryRecord(2, "item.healing_draught", 3)]),
            """{"type":"inventory","rev":4,"slots":100,"weight":45,"weight_limit":2040,"load":"normal","currency":0,"entries":[""" +
            """{"id":1,"item":"item.bone_dirk","quantity":1,"slot":"weapon"},{"id":2,"item":"item.healing_draught","quantity":3}]}"""
        },
        {
            "inventory_changed", new InventoryChangedMessage(5, "used", "item.healing_draught", 40, 2040, "normal", [new InventoryEntryRecord(2, "item.healing_draught", 2)], [7]),
            """{"type":"inventory_changed","rev":5,"cause":"used","item":"item.healing_draught","weight":40,"weight_limit":2040,"load":"normal","currency":0,""" +
            "\"entries\":[{\"id\":2,\"item\":\"item.healing_draught\",\"quantity\":2}],\"removed\":[7]}"
        },
        {
            "inventory_changed, weight only", new InventoryChangedMessage(6, "weight", null, 40, 2070, "normal", [], []),
            """{"type":"inventory_changed","rev":6,"cause":"weight","weight":40,"weight_limit":2070,"load":"normal","currency":0}"""
        },
        {
            "inventory with a socketed, refined weapon (owner only)",
            new InventoryMessage(8, 100, 45, 2040, "normal", [new InventoryEntryRecord(1, "item.iron_blade", 1, "weapon", ["item.gelcap_card"], 3)]),
            """{"type":"inventory","rev":8,"slots":100,"weight":45,"weight_limit":2040,"load":"normal","currency":0,"entries":[""" +
            """{"id":1,"item":"item.iron_blade","quantity":1,"slot":"weapon","cards":["item.gelcap_card"],"refine":3}]}"""
        },
        {
            "inventory with a crafter's name on a refined weapon (T-1022: display text, left out when there is none)",
            new InventoryMessage(8, 100, 45, 2040, "normal", [new InventoryEntryRecord(1, "item.iron_blade", 1, "weapon", null, 3, "Mika"), new InventoryEntryRecord(2, "item.padded_vest", 1)]),
            """{"type":"inventory","rev":8,"slots":100,"weight":45,"weight_limit":2040,"load":"normal","currency":0,"entries":[""" +
            """{"id":1,"item":"item.iron_blade","quantity":1,"slot":"weapon","refine":3,"crafter":"Mika"},{"id":2,"item":"item.padded_vest","quantity":1}]}"""
        },
        {
            "inventory_changed after a refine", new InventoryChangedMessage(9, "refined", "item.padded_vest", 43, 2040, "normal",
                [new InventoryEntryRecord(3, "item.padded_vest", 1, null, null, 2)], [5]),
            """{"type":"inventory_changed","rev":9,"cause":"refined","item":"item.padded_vest","weight":43,"weight_limit":2040,"load":"normal","currency":0,""" +
            "\"entries\":[{\"id\":3,\"item\":\"item.padded_vest\",\"quantity\":1,\"refine\":2}],\"removed\":[5]}"
        },
        {
            "refine_result", new RefineResultMessage(3, "item.padded_vest", "success", 2),
            """{"type":"refine_result","entry":3,"item":"item.padded_vest","result":"success","refine":2}"""
        },
        {
            "rejected insert_card", new RejectedMessage("insert_card", "card_does_not_fit", null, null, 3),
            """{"type":"rejected","intent":"insert_card","reason":"card_does_not_fit","entry":3}"""
        },
        {
            "inventory_changed after a quest turn-in, with currency (T-602)", new InventoryChangedMessage(10, "quest", null, 52, 2040, "normal",
                [new InventoryEntryRecord(4, "item.healing_draught", 5)], [6], 150),
            """{"type":"inventory_changed","rev":10,"cause":"quest","weight":52,"weight_limit":2040,"load":"normal","currency":150,""" +
            "\"entries\":[{\"id\":4,\"item\":\"item.healing_draught\",\"quantity\":5}],\"removed\":[6]}"
        },
        {
            "quest_log (T-602)",
            new QuestLogMessage([new QuestEntryRecord("quest.first_hunt", 0,
                [new QuestObjectiveRecord("kill", "monster.gel_slime", 3, 5), new QuestObjectiveRecord("collect", "item.gel_glob", 3, 3), new QuestObjectiveRecord("talk", "npc.guide", 0, 1)]),
                new QuestEntryRecord("quest.warden_trial", 0, [new QuestObjectiveRecord("level", null, 6, 10)])],
                ["quest.gear_up"], ["npc.trainer"], ["npc.guide"]),
            """{"type":"quest_log","active":[{"quest":"quest.first_hunt","step":0,"objectives":[{"type":"kill","target":"monster.gel_slime","have":3,"need":5},""" +
            """{"type":"collect","target":"item.gel_glob","have":3,"need":3},{"type":"talk","target":"npc.guide","have":0,"need":1}]},""" +
            """{"quest":"quest.warden_trial","step":0,"objectives":[{"type":"level","have":6,"need":10}]}]""" +
            ""","completed":["quest.gear_up"],"offer":["npc.trainer"],"turn_in":["npc.guide"]}"""
        },
        { "quest_log, empty", new QuestLogMessage([], [], [], []), """{"type":"quest_log","active":[],"completed":[],"offer":[],"turn_in":[]}""" },
        {
            "quest progress, held for a full bag",
            new QuestMessage("progress", "quest.first_hunt", new QuestEntryRecord("quest.first_hunt", 0, [new QuestObjectiveRecord("talk", "npc.guide", 1, 1)], "inventory_full")),
            """{"type":"quest","change":"progress","quest":"quest.first_hunt","state":{"quest":"quest.first_hunt","step":0""" +
            ""","objectives":[{"type":"talk","target":"npc.guide","have":1,"need":1}],"held":"inventory_full"}}"""
        },
        { "quest completed", new QuestMessage("completed", "quest.first_hunt", null), """{"type":"quest","change":"completed","quest":"quest.first_hunt"}""" },
        {
            "rejected quest start", new RejectedMessage("dialogue_choice", "base_level_too_low", null, Quest: "quest.gear_up"),
            """{"type":"rejected","intent":"dialogue_choice","reason":"base_level_too_low","quest":"quest.gear_up"}"""
        },
        { "pong", new PongMessage(7), """{"type":"pong","seq":7}""" },
        { "bye", new ByeMessage("timeout"), """{"type":"bye","reason":"timeout"}""" },
        { "bye banned", new ByeMessage("banned", 3600), """{"type":"bye","reason":"banned","retry_after":3600}""" },
        { "announcement", new AnnouncementMessage("staff", "Noon.", null), """{"type":"announcement","kind":"staff","text":"Noon."}""" },
        { "announcement maintenance", new AnnouncementMessage("maintenance", null, 300), """{"type":"announcement","kind":"maintenance","in":300}""" },
        { "events", new EventsMessage([new ActiveEventRecord("event.night", "Night Differential", "20% more EXP.", 1796508000000), new ActiveEventRecord("event.plain", "Plain", null, null)], 1796482800000),
            """{"type":"events","now":1796482800000,"events":[{"id":"event.night","name":"Night Differential","text":"20% more EXP.","ends_at":1796508000000},{"id":"event.plain","name":"Plain"}]}""" },   // T-1015
        { "events none", new EventsMessage([]), """{"type":"events","events":[]}""" },
        { "track", new TrackMessage([new TrackRecord("track.dtr", "DTR", "KPI Points", 50, 100,
                [new TrackEntryRecord("quest.dtr_time_in", 25, true), new TrackEntryRecord("quest.dtr_upgrade", 25, false)],
                [new TrackMilestoneRecord(25, "Kape Chest", true), new TrackMilestoneRecord(50, null, false)], "PTO Voucher", 2, 25, 1796508000000)], 1796482800000),
            """{"type":"track","now":1796482800000,"tracks":[{"id":"track.dtr","name":"DTR","points_name":"KPI Points","points":50,"max":100,"resets_at":1796508000000,"entries":[{"quest":"quest.dtr_time_in","points":25,"done":true},{"quest":"quest.dtr_upgrade","points":25}],"milestones":[{"points":25,"name":"Kape Chest","claimed":true},{"points":50}],"voucher_name":"PTO Voucher","vouchers":2,"missed":25}]}""" },   // T-1016
        { "track plain", new TrackMessage([new TrackRecord("track.x", "X", "Points", 0, 10, [], [])]), """{"type":"track","tracks":[{"id":"track.x","name":"X","points_name":"Points","points":0,"max":10,"entries":[],"milestones":[]}]}""" },
        { "announcement event", new AnnouncementMessage("event", "The graveyard shift is on.", null), """{"type":"announcement","kind":"event","text":"The graveyard shift is on."}""" },
        { "content_changed", new ContentChangedMessage("f5579e66c2db05f8"), """{"type":"content_changed","content":"f5579e66c2db05f8"}""" },   // T-801
        { "premium_balance", new PremiumBalanceMessage(120), """{"type":"premium_balance","balance":120}""" },   // T-1053
        { "chat_line", new ChatLineMessage(812, "map", 42, "Ada", "hello"), """{"type":"chat_line","line":812,"channel":"map","from":42,"name":"Ada","text":"hello"}""" },
        { "chat_line whisper", new ChatLineMessage(813, "whisper", 42, "Ada", "psst", "Bo"), """{"type":"chat_line","line":813,"channel":"whisper","from":42,"name":"Ada","to":"Bo","text":"psst"}""" },
        { "chat_refused muted", new ChatRefusedMessage("chat", "muted", 240, "map"), """{"type":"chat_refused","intent":"chat","reason":"muted","retry_after":240,"channel":"map"}""" },
        { "chat_refused whisper", new ChatRefusedMessage("chat", "not_online", null, "whisper", "Bo"), """{"type":"chat_refused","intent":"chat","reason":"not_online","channel":"whisper","to":"Bo"}""" },
        { "chat_refused report", new ChatRefusedMessage("report", "unknown_line", Line: 9), """{"type":"chat_refused","intent":"report","reason":"unknown_line","line":9}""" },
        { "chat_state", new ChatStateMessage(120, ["Bo", "Cy"]), """{"type":"chat_state","max_length":120,"blocked":["Bo","Cy"]}""" },
        { "chat_reported", new ChatReportedMessage(812), """{"type":"chat_reported","line":812}""" },
        { "party", new PartyMessage(3, 42, [new PartyMemberRecord(42, "Ada"), new PartyMemberRecord(43, "Bo")]),
            """{"type":"party","party":3,"leader":42,"members":[{"id":42,"name":"Ada"},{"id":43,"name":"Bo"}]}""" },
        { "party none", new PartyMessage(null, 0, []), """{"type":"party","members":[]}""" },
        { "party_members", new PartyMembersMessage([new PartyMemberStatusRecord(43, 80, 100, "map.meadow", new GridCell(3, 4), false, false),
                new PartyMemberStatusRecord(44, 0, 0, "map.cave", new GridCell(1, 2), true, false), new PartyMemberStatusRecord(45, 0, 0, null, null, false, true)]),
            """{"type":"party_members","status":[{"id":43,"hp":80,"sp":100,"map":"map.meadow","cell":[3,4]},{"id":44,"hp":0,"sp":0,"map":"map.cave","cell":[1,2],"dead":true},{"id":45,"away":true}]}""" },
        { "party_invited", new PartyInvitedMessage(42, "Ada", 30), """{"type":"party_invited","from":42,"name":"Ada","expires_in":30}""" },
        { "party_notice", new PartyNoticeMessage("declined", "Bo"), """{"type":"party_notice","notice":"declined","name":"Bo"}""" },
        { "party_notice disbanded", new PartyNoticeMessage("disbanded"), """{"type":"party_notice","notice":"disbanded"}""" },
        { "party_refused", new PartyRefusedMessage("party_invite", "rate_limited", 10, "Bo"), """{"type":"party_refused","intent":"party_invite","reason":"rate_limited","retry_after":10,"name":"Bo"}""" },
        { "trade_asked", new TradeAskedMessage(42, "Ada", 20), """{"type":"trade_asked","from":42,"name":"Ada","expires_in":20}""" },
        { "trade", new TradeMessage(43, "Bo", 7,
                new TradeSideRecord([new TradeItemRecord(1207, "item.iron_blade", 1, ["item.gelcap_card"], 4), new TradeItemRecord(1300, "item.healing_draught", 3)], 0, true, false),
                new TradeSideRecord([], 250, true, true)),
            """{"type":"trade","partner":43,"name":"Bo","version":7,"mine":{"items":[{"entry":1207,"item":"item.iron_blade","quantity":1,"cards":["item.gelcap_card"],"refine":4},{"entry":1300,"item":"item.healing_draught","quantity":3}],"currency":0,"locked":true},"theirs":{"items":[],"currency":250,"locked":true,"confirmed":true}}""" },
        { "trade with a crafter's name on an offered item (T-1022)", new TradeMessage(43, "Bo", 8,
                new TradeSideRecord([new TradeItemRecord(1207, "item.iron_blade", 1, null, 4, "Mika")], 0, false, false),
                new TradeSideRecord([new TradeItemRecord(1400, "item.padded_vest", 1)], 0, false, false)),
            """{"type":"trade","partner":43,"name":"Bo","version":8,"mine":{"items":[{"entry":1207,"item":"item.iron_blade","quantity":1,"refine":4,"crafter":"Mika"}],"currency":0},"theirs":{"items":[{"entry":1400,"item":"item.padded_vest","quantity":1}],"currency":0}}""" },
        { "trade_notice", new TradeNoticeMessage("declined", "Bo"), """{"type":"trade_notice","notice":"declined","name":"Bo"}""" },
        { "trade_closed", new TradeClosedMessage("too_far", "Bo", true), """{"type":"trade_closed","reason":"too_far","name":"Bo","own":true}""" },
        { "trade_closed done", new TradeClosedMessage("done", "Bo"), """{"type":"trade_closed","reason":"done","name":"Bo"}""" },
        { "trade_refused", new TradeRefusedMessage("trade_ask", "rate_limited", 10), """{"type":"trade_refused","intent":"trade_ask","reason":"rate_limited","retry_after":10}""" },
        { "guild", new GuildMessage(3, "Iron Oaks", "icon.emblem.oak", "Meet at the well", 12, [new GuildRankRecord("Leader", ["invite"]), new GuildRankRecord("Member", [])],
                [new GuildMemberRecord(12, "Ada", 0, 7, true), new GuildMemberRecord(13, "Bo", 1, 3, false)]),
            """{"type":"guild","guild":{"id":3,"name":"Iron Oaks","emblem":"icon.emblem.oak","notice":"Meet at the well","own":12,"ranks":[{"name":"Leader","permissions":["invite"]},{"name":"Member","permissions":[]}],"members":[{"member":12,"name":"Ada","rank":0,"level":7,"online":true},{"member":13,"name":"Bo","rank":1,"level":3}]}}""" },
        { "guild none", GuildMessage.None, """{"type":"guild"}""" },
        { "guild_invited", new GuildInvitedMessage("Ada", "Iron Oaks", "icon.emblem.oak", 30), """{"type":"guild_invited","name":"Ada","title":"Iron Oaks","emblem":"icon.emblem.oak","expires_in":30}""" },
        { "guild_news", new GuildNewsMessage("joined", "Bo"), """{"type":"guild_news","news":"joined","name":"Bo"}""" },
        { "guild_news notice", new GuildNewsMessage("notice"), """{"type":"guild_news","news":"notice"}""" },
        { "guild_refused", new GuildRefusedMessage("guild_invite", "not_online", null, "Bo"), """{"type":"guild_refused","intent":"guild_invite","reason":"not_online","name":"Bo"}""" },
        { "guild_tags", new GuildTagsMessage([new GuildTagRecord(42, "icon.emblem.oak")]), """{"type":"guild_tags","tags":[{"entity":42,"emblem":"icon.emblem.oak"}]}""" },
        {
            "guild_storage", new GuildStorageMessage(50, 1200, [new InventoryEntryRecord(981, "item.healing_draught", 5)],
                [new GuildStorageLogRecord(1764320000, "Ada", "deposit", "item.healing_draught", 981, 5, 0), new GuildStorageLogRecord(1764320060, "", "withdraw", null, null, 0, 300)]),
            """{"type":"guild_storage","size":50,"currency":1200,"entries":[{"id":981,"item":"item.healing_draught","quantity":5}],"log":[""" +
            """{"at":1764320000,"name":"Ada","move":"deposit","item":"item.healing_draught","entry":981,"quantity":5},{"at":1764320060,"name":"","move":"withdraw","currency":300}]}"""
        },
        {
            "storage", new StorageMessage(100, 1200, [new InventoryEntryRecord(981, "item.healing_draught", 5)]),
            """{"type":"storage","size":100,"currency":1200,"entries":[{"id":981,"item":"item.healing_draught","quantity":5}]}"""
        },
        { "storage empty", new StorageMessage(100, 0, []), """{"type":"storage","size":100,"currency":0,"entries":[]}""" },
        // T-1019: the duo bond. Every duo message's own data is under "duo".
        {
            "duo_profile", new DuoProfileMessage([new DuoOptionRecord("playstyle.chill", "Chill lang")], [], [new DuoOptionRecord("voice.yes", "Yes")], [new DuoOptionRecord("dept.it", "IT")], 3,
                new DuoCardRecord("playstyle.chill", null, null, ["dept.it"], true)),
            """{"type":"duo_profile","duo":{"playstyles":[{"id":"playstyle.chill","name":"Chill lang"}],"shifts":[],"voices":[{"id":"voice.yes","name":"Yes"}],"tags":[{"id":"dept.it","name":"IT"}],"max_tags":3,"card":{"playstyle":"playstyle.chill","tags":["dept.it"],"looking":true}}}"""
        },
        {
            "duo", new DuoMessage(new DuoPartnerRecord("Bo", 43, true, "map.plaza", true), 120, 2, "Lunch Buddies", 100, 300, 14, 60, true,
                [new DuoUnlockRecord("exp_status", "Tandem", 2, true, 0), new DuoUnlockRecord("teleport", "Sabay Uwi", 3, false, 4500)], 0),
            """{"type":"duo","duo":{"partner":{"name":"Bo","id":43,"online":true,"map":"map.plaza","dead":true},"affinity":120,"level":2,"level_name":"Lunch Buddies","level_at":100,"next_at":300,"today":14,"checked_in":true,"cap":60,"unlocks":[{"kind":"exp_status","name":"Tandem","level":2,"unlocked":true},{"kind":"teleport","name":"Sabay Uwi","level":3,"cooldown_ms":4500}]}}"""
        },
        { "duo with the partner away", new DuoMessage(new DuoPartnerRecord("Bo", null, false, null, false), 700, 4, null, 700, null, 0, 60, false, [], 0),
            """{"type":"duo","duo":{"partner":{"name":"Bo"},"affinity":700,"level":4,"level_at":700,"today":0,"cap":60,"unlocks":[]}}""" },
        { "duo without a bond", new DuoMessage(null, 0, 0, null, 0, null, 0, 60, false, [new DuoUnlockRecord("revive", "Duo Revive", 4, false, 0)], 3_600_000),
            """{"type":"duo","duo":{"cap":60,"unlocks":[{"kind":"revive","name":"Duo Revive","level":4}],"rebond_ms":3600000}}""" },
        {
            "duo_list", new DuoListMessage(1, true, [new DuoListEntryRecord(43, "Bo", new DuoCardRecord("playstyle.chill", "shift.day", "voice.no", ["dept.it"], true)),
                new DuoListEntryRecord(44, "Cy", new DuoCardRecord(null, null, null, [], true))]),
            """{"type":"duo_list","duo":{"page":1,"more":true,"entries":[{"id":43,"name":"Bo","playstyle":"playstyle.chill","shift":"shift.day","voice":"voice.no","tags":["dept.it"]},{"id":44,"name":"Cy"}]}}"""
        },
        { "duo_list empty", new DuoListMessage(0, false, []), """{"type":"duo_list","duo":{"page":0,"entries":[]}}""" },
        { "duo_asked", new DuoAskedMessage(42, "Ada", 30), """{"type":"duo_asked","from":42,"name":"Ada","expires_in":30}""" },
        { "duo_notice", new DuoNoticeMessage("bonded", "Bo"), """{"type":"duo_notice","notice":"bonded","name":"Bo"}""" },
        { "duo_notice card_saved", new DuoNoticeMessage("card_saved"), """{"type":"duo_notice","notice":"card_saved"}""" },
        { "duo_refused", new DuoRefusedMessage("duo_teleport", "on_cooldown", 540), """{"type":"duo_refused","intent":"duo_teleport","reason":"on_cooldown","retry_after":540}""" },
        { "duo_refused with a name", new DuoRefusedMessage("duo_ask", "already_bonded", null, "Bo"), """{"type":"duo_refused","intent":"duo_ask","reason":"already_bonded","name":"Bo"}""" },
        // T-1021: the dungeon queue. Its own data is under "queue"; display data only (no percent, no count of who waits).
        {
            "queue", new QueueMessage("queued", "tank", 12,
                [new QueueDungeonRecord("map.a", "A", [new QueueSlotRecord("tank", 1), new QueueSlotRecord("any", 3)], 10, 40, ["tank", "healer"], true, null),
                 new QueueDungeonRecord("map.b", "B", [new QueueSlotRecord("healer", 1)], 1, 0, [], false, "locked_out")],
                new QueueBonusRecord("Hazard Pay", "More pay."), new QueueBonusRecord("Hazard Pay", null)),
            """{"type":"queue","queue":{"state":"queued","role":"tank","waited":12,"dungeons":[{"id":"map.a","name":"A","needs":[{"role":"tank","count":1},{"role":"any","count":3}],"min":10,"max":40,"short":["tank","healer"],"queued":true},{"id":"map.b","name":"B","needs":[{"role":"healer","count":1}],"min":1,"closed":"locked_out"}],"offer":{"name":"Hazard Pay","text":"More pay."},"bonus":{"name":"Hazard Pay"}}}"""
        },
        { "queue idle and unknown", new QueueMessage("idle", null, 0, [], null, null), """{"type":"queue","queue":{"state":"idle","dungeons":[]}}""" },
        { "queue_match", new QueueMatchMessage("map.a", "A", 30, 5, true), """{"type":"queue_match","queue":{"id":"map.a","name":"A","expires_in":30,"size":5,"bonus":true}}""" },
        { "queue_match without the bonus", new QueueMatchMessage("map.a", "A", 7, 2, false), """{"type":"queue_match","queue":{"id":"map.a","name":"A","expires_in":7,"size":2}}""" },
        { "queue_notice", new QueueNoticeMessage("entering", "A"), """{"type":"queue_notice","notice":"entering","name":"A"}""" },
        { "queue_notice requeued", new QueueNoticeMessage("requeued"), """{"type":"queue_notice","notice":"requeued"}""" },
        { "queue_refused", new QueueRefusedMessage("queue_join", "level", null, "Bo"), """{"type":"queue_refused","intent":"queue_join","reason":"level","name":"Bo"}""" },
        { "queue_refused rate limited", new QueueRefusedMessage("queue_look", "rate_limited", 4), """{"type":"queue_refused","intent":"queue_look","reason":"rate_limited","retry_after":4}""" },
        // T-1023: the risk mode and its pouch, under "risk": the content's own words and the pouch; no percent, no interval.
        {
            "risk", new RiskMessage([new RiskModeRecord("risk_mode.overtime", "Overtime", "More drops.", "You may lose it.", "Unbanked OT loot")], "risk_mode.overtime", 1500, 20,
                [new RiskPouchRecord("item.gel_glob", 3)], "bank_refused", "inventory_full"),
            """{"type":"risk","risk":{"on":"risk_mode.overtime","cooldown_ms":1500,"slots":20,"notice":"bank_refused","reason":"inventory_full","modes":[{"id":"risk_mode.overtime","name":"Overtime","text":"More drops.","risk":"You may lose it.","pouch":"Unbanked OT loot"}],"pouch":[{"item":"item.gel_glob","quantity":3}]}}"""
        },
        { "risk off and empty", new RiskMessage([], null, 0, 0, []), """{"type":"risk","risk":{"slots":0,"modes":[],"pouch":[]}}""" },
        // T-1024: the own stall and another player's, under "stall": listings as a trade shows an item, the server's rules, never a buyer's price to pay.
        {
            "stall open", new StallMessage(true, 7, "gear", [new StallItemRecord(17, "item.iron_blade", 1, 900, ["item.gelcap_card"], 4, "Ada")], 855, new StallRulesRecord(10, 12, 1000000, 5000000, 100, 5, 28800), "sold", null, 855),
            """{"type":"stall","stall":{"open":true,"id":7,"sign":"gear","proceeds":855,"notice":"sold","amount":855,"rules":{"min_level":10,"max_listings":12,"max_price":1000000,"max_value":5000000,"fee":100,"tax_percent":5,"offline_seconds":28800},"items":[{"entry":17,"item":"item.iron_blade","quantity":1,"price":900,"cards":["item.gelcap_card"],"refine":4,"crafter":"Ada"}]}}"""
        },
        {
            "stall closed", new StallMessage(false, 0, null, [], 0, new StallRulesRecord(10, 12, 1000000, 5000000, 100, 5, 28800), "closed", "expired", 95),
            """{"type":"stall","stall":{"open":false,"proceeds":0,"notice":"closed","reason":"expired","amount":95,"rules":{"min_level":10,"max_listings":12,"max_price":1000000,"max_value":5000000,"fee":100,"tax_percent":5,"offline_seconds":28800},"items":[]}}"""
        },
        {
            "stall_shown", new StallShownMessage(42, "Ada", 7, "general", [new StallItemRecord(21, "item.healing_draught", 3, 25)]),
            """{"type":"stall_shown","stall":{"target":42,"name":"Ada","id":7,"sign":"general","open":true,"items":[{"entry":21,"item":"item.healing_draught","quantity":3,"price":25}]}}"""
        },
        // T-1025: the channels of the own map, under "channels": numbers and counts, where the party and the duo partner are, nobody's name.
        {
            "channels", new ChannelsMessage("map.starter_meadow", 2, 60, 12, [new ChannelRecord(1, 60, 2), new ChannelRecord(2, 41, 0, true), new ChannelRecord(3, 0)]),
            """{"type":"channels","channels":{"map":"map.starter_meadow","current":2,"capacity":60,"cooldown":12,"list":[{"n":1,"players":60,"party":2},{"n":2,"players":41,"duo":true},{"n":3,"players":0}]}}"""
        },
        {
            "channels alone", new ChannelsMessage("map.office_floor", 1, 60, 0, [new ChannelRecord(1, 3)]),
            """{"type":"channels","channels":{"map":"map.office_floor","current":1,"capacity":60,"list":[{"n":1,"players":3}]}}"""
        },
        // T-1026: the wars as they stand for the reader, under "war": names, phases and counts; a match's other guild by name.
        {
            "war", new WarMessage("Night Owls", true,
            [
                new WarRecord("war.hostile_takeover", "Hostile Takeover", "Hold the rooms.", "The Boardroom Floor", "match", 840, 20, 4, false, new WarMatchRecord("Day Shift", 2, 12, 9, true)),
                new WarRecord("war.other", "Other", "", "Somewhere", "signup", 30, 5, 1, true),
            ]),
            """{"type":"war","war":{"guild":"Night Owls","leader":true,"wars":[{"id":"war.hostile_takeover","name":"Hostile Takeover","description":"Hold the rooms.","map":"The Boardroom Floor","phase":"match","seconds":840,"team_size":20,"guilds":4,"match":{"opponent":"Day Shift","team":2,"own":12,"other":9,"inside":true}},{"id":"war.other","name":"Other","description":"","map":"Somewhere","phase":"signup","seconds":30,"team_size":5,"guilds":1,"signed_up":true}]}}"""
        },
        {
            "war with no guild", new WarMessage(null, false, [new WarRecord("war.hostile_takeover", "Hostile Takeover", "Hold the rooms.", "The Boardroom Floor", "idle", 0, 20, 0)]),
            """{"type":"war","war":{"wars":[{"id":"war.hostile_takeover","name":"Hostile Takeover","description":"Hold the rooms.","map":"The Boardroom Floor","phase":"idle","team_size":20,"guilds":0}]}}"""
        },
        // The match a fighter is inside: what it may see. The roster only when it changed.
        {
            "war_match", new WarMatchMessage("war.hostile_takeover", 1, 310, 295, 1200, 512,
                [new WarPointRecord(1, 1), new WarPointRecord(2, 0, true), new WarPointRecord(3, 2, true)], [new WarFighterRecord(12, 1), new WarFighterRecord(31, 2)]),
            """{"type":"war_match","war":{"id":"war.hostile_takeover","team":1,"score":[310,295],"target":1200,"seconds":512,"points":[{"n":1,"holder":1},{"n":2,"holder":0,"contested":true},{"n":3,"holder":2,"contested":true}],"fighters":[{"e":12,"t":1},{"e":31,"t":2}]}}"""
        },
        {
            "war_match without the roster", new WarMatchMessage("war.hostile_takeover", 2, 0, 3, 1200, 0, [new WarPointRecord(1, 2)]),
            """{"type":"war_match","war":{"id":"war.hostile_takeover","team":2,"score":[0,3],"target":1200,"seconds":0,"points":[{"n":1,"holder":2}]}}"""
        },
        {
            "war_result", new WarResultMessage("war.hostile_takeover", "win", 1, 1200, 870, "full", 400, [new WarRewardItemRecord("item.healing_draught", 3)]),
            """{"type":"war_result","war":{"id":"war.hostile_takeover","outcome":"win","team":1,"score":[1200,870],"reward":"full","currency":400,"items":[{"item":"item.healing_draught","count":3}]}}"""
        },
        {
            "war_result with nothing", new WarResultMessage("war.hostile_takeover", "tie", 2, 0, 0, "withheld", 0, []),
            """{"type":"war_result","war":{"id":"war.hostile_takeover","outcome":"tie","team":2,"score":[0,0],"reward":"withheld"}}"""
        },
        { "war_notice", new WarNoticeMessage("paired", "war.hostile_takeover", "Day Shift"), """{"type":"war_notice","notice":"paired","war":"war.hostile_takeover","name":"Day Shift"}""" },
        { "war_notice bare", new WarNoticeMessage("left"), """{"type":"war_notice","notice":"left"}""" },
        { "war_refused", new WarRefusedMessage("war_join", "team_full"), """{"type":"war_refused","intent":"war_join","reason":"team_full"}""" },
        { "war_refused with a wait", new WarRefusedMessage("war_look", "rate_limited", 4), """{"type":"war_refused","intent":"war_look","reason":"rate_limited","retry_after":4}""" },
    };

    [Theory]   // T-1026: a war message without its data, and an intent that does not say which war, are malformed
    [InlineData("""{"type":"war"}""", true)]
    [InlineData("""{"type":"war","war":7}""", true)]
    [InlineData("""{"type":"war","war":{"guild":"A"}}""", true)]
    [InlineData("""{"type":"war_match","war":{"id":"war.a","team":1,"target":5,"seconds":1,"points":[]}}""", true)]
    [InlineData("""{"type":"war_match","war":{"team":1,"score":[1,2],"points":[]}}""", true)]
    [InlineData("""{"type":"war_match","war":{"id":"war.a","team":1,"score":[1],"points":[]}}""", true)]
    [InlineData("""{"type":"war_result","war":{"id":"war.a","team":1,"score":[1,2]}}""", true)]
    [InlineData("""{"type":"war_notice"}""", true)]
    [InlineData("""{"type":"war_refused","intent":"war_join"}""", true)]
    [InlineData("""{"type":"war_signup"}""", false)]
    [InlineData("""{"type":"war_join","war":7}""", false)]
    [InlineData("""{"type":"war_withdraw","id":"war.a"}""", false)]
    public void A_war_message_of_the_wrong_shape_is_malformed(string json, bool server) =>
        (server ? ProtocolJson.ReadServer(Encoding.UTF8.GetBytes(json)).Error : ProtocolJson.ReadClient(Encoding.UTF8.GetBytes(json)).Error).ShouldBe(ByeReasons.Malformed);

    [Theory]   // T-1081: ground zones of the wrong shape are malformed
    [InlineData("""{"type":"delta","tick":1,"zones":7}""")]
    [InlineData("""{"type":"delta","tick":1,"zones":[[1,2,3,1,false,100,0]]}""")]                       // no vfx slot
    [InlineData("""{"type":"delta","tick":1,"zones":[[1,2,3,1,false,100,0,null,9]]}""")]                 // one too many
    [InlineData("""{"type":"delta","tick":1,"zones":[[1,2,3,1,"yes",100,0,null]]}""")]                   // friend is a boolean
    [InlineData("""{"type":"delta","tick":1,"zones":[[1,2,3,1,true,100,0,7]]}""")]                       // vfx is a key or null
    [InlineData("""{"type":"delta","tick":1,"zones_gone":7}""")]
    [InlineData("""{"type":"snapshot","tick":1,"map":"map.a","id":1,"entities":[],"zones":[[1,2,3]]}""")]
    public void A_ground_zone_of_the_wrong_shape_is_malformed(string json) =>
        ProtocolJson.ReadServer(Encoding.UTF8.GetBytes(json)).Error.ShouldBe(ByeReasons.Malformed);

    [Theory]   // T-1092: a skill use or a hit's skill of the wrong shape is malformed
    [InlineData("""{"type":"delta","tick":1,"uses":7}""")]
    [InlineData("""{"type":"delta","tick":1,"uses":[[1,"skill.a",null,2]]}""")]                // no y
    [InlineData("""{"type":"delta","tick":1,"uses":[[1,"skill.a",null,2,3,4]]}""")]            // one too many
    [InlineData("""{"type":"delta","tick":1,"uses":[[1,7,null,2,3]]}""")]                      // the skill is an id
    [InlineData("""{"type":"delta","tick":1,"uses":[[1,"skill.a","x",2,3]]}""")]               // the target is an entity id or null
    [InlineData("""{"type":"delta","tick":1,"hits":[[1,2,3,"hit","skill.a","more"]]}""")]      // one too many
    [InlineData("""{"type":"delta","tick":1,"hits":[[1,2,3,"hit",7]]}""")]                     // the skill is an id
    public void A_skill_use_of_the_wrong_shape_is_malformed(string json) =>
        ProtocolJson.ReadServer(Encoding.UTF8.GetBytes(json)).Error.ShouldBe(ByeReasons.Malformed);

    [Theory]   // T-1025: a channels message without its data, and a switch that does not say where to, are malformed
    [InlineData("""{"type":"channels"}""", true)]
    [InlineData("""{"type":"channels","channels":7}""", true)]
    [InlineData("""{"type":"channels","channels":{"current":1,"capacity":60,"list":[]}}""", true)]
    [InlineData("""{"type":"channels","channels":{"map":"map.a","current":1,"capacity":60,"list":7}}""", true)]
    [InlineData("""{"type":"channel_switch"}""", false)]
    [InlineData("""{"type":"channel_switch","number":"2"}""", false)]
    [InlineData("""{"type":"channel_switch","channel":2}""", false)]
    public void A_channel_message_of_the_wrong_shape_is_malformed(string json, bool server) =>
        (server ? ProtocolJson.ReadServer(Encoding.UTF8.GetBytes(json)).Error : ProtocolJson.ReadClient(Encoding.UTF8.GetBytes(json)).Error).ShouldBe(ByeReasons.Malformed);

    [Theory]   // T-1023: a risk message without its data, and a toggle that does not say which mode or which way, are malformed
    [InlineData("""{"type":"risk"}""", true)]
    [InlineData("""{"type":"risk","risk":7}""", true)]
    [InlineData("""{"type":"risk","risk":{"slots":1,"modes":[{"name":"X"}],"pouch":[]}}""", true)]
    [InlineData("""{"type":"risk","risk":{"slots":1,"modes":[],"pouch":[{"quantity":2}]}}""", true)]
    [InlineData("""{"type":"risk_toggle"}""", false)]
    [InlineData("""{"type":"risk_toggle","mode":"risk_mode.overtime"}""", false)]
    [InlineData("""{"type":"risk_toggle","on":true}""", false)]
    [InlineData("""{"type":"risk_toggle","mode":"","on":true}""", false)]
    [InlineData("""{"type":"risk_toggle","mode":"risk_mode.overtime","on":1}""", false)]
    public void A_risk_message_of_the_wrong_shape_is_malformed(string json, bool server) =>
        (server ? ProtocolJson.ReadServer(Encoding.UTF8.GetBytes(json)).Error : ProtocolJson.ReadClient(Encoding.UTF8.GetBytes(json)).Error).ShouldBe(ByeReasons.Malformed);

    [Theory]   // T-1021: a queue message whose data is missing or of the wrong shape is malformed
    [InlineData("""{"type":"queue"}""")]
    [InlineData("""{"type":"queue","queue":7}""")]
    [InlineData("""{"type":"queue","queue":{"dungeons":[]}}""")]
    [InlineData("""{"type":"queue","queue":{"state":"idle","dungeons":[{"id":"map.a"}]}}""")]
    [InlineData("""{"type":"queue","queue":{"state":"idle","dungeons":[{"id":"map.a","name":"A","needs":[{"count":1}]}]}}""")]
    [InlineData("""{"type":"queue","queue":{"state":"idle","dungeons":[],"offer":{"text":"x"}}}""")]
    [InlineData("""{"type":"queue_match"}""")]
    [InlineData("""{"type":"queue_match","queue":{"name":"A","expires_in":30}}""")]
    [InlineData("""{"type":"queue_notice"}""")]
    [InlineData("""{"type":"queue_refused","intent":"queue_join"}""")]
    public void A_queue_message_without_its_data_is_malformed(string json) =>
        ProtocolJson.ReadServer(Encoding.UTF8.GetBytes(json)).Error.ShouldBe(ByeReasons.Malformed);

    [Theory]
    [InlineData("""{"type":"queue_join","dungeons":"map.a"}""")]
    [InlineData("""{"type":"queue_join","dungeons":[7]}""")]
    [InlineData("""{"type":"queue_answer"}""")]
    [InlineData("""{"type":"queue_answer","accept":"yes"}""")]
    public void A_queue_intent_of_the_wrong_shape_is_malformed(string json) =>
        ProtocolJson.ReadClient(Encoding.UTF8.GetBytes(json)).Error.ShouldBe(ByeReasons.Malformed);

    [Theory]   // T-1019: a duo message whose data is missing or of the wrong shape is malformed, and a card's fields take strings only
    [InlineData("""{"type":"duo"}""")]
    [InlineData("""{"type":"duo","duo":7}""")]
    [InlineData("""{"type":"duo_list","duo":{"entries":[{"name":"Bo"}]}}""")]
    [InlineData("""{"type":"duo_profile","duo":{"playstyles":[{"id":"playstyle.chill"}]}}""")]
    public void A_duo_message_without_its_data_is_malformed(string json) =>
        ProtocolJson.ReadServer(Encoding.UTF8.GetBytes(json)).Error.ShouldBe(ByeReasons.Malformed);

    [Theory]
    [InlineData("""{"type":"duo_card","playstyle":7}""")]
    [InlineData("""{"type":"duo_card","tags":"dept.it"}""")]
    [InlineData("""{"type":"duo_card","tags":[1]}""")]
    [InlineData("""{"type":"duo_card","looking":"yes"}""")]
    [InlineData("""{"type":"duo_discover","page":"two"}""")]
    [InlineData("""{"type":"duo_ask"}""")]
    [InlineData("""{"type":"duo_ask","name":"Bo","target":43}""")]
    [InlineData("""{"type":"duo_answer"}""")]
    public void A_duo_intent_of_the_wrong_shape_is_malformed(string json) =>
        ProtocolJson.ReadClient(Encoding.UTF8.GetBytes(json)).Error.ShouldBe(ByeReasons.Malformed);

    [Theory]
    [MemberData(nameof(ClientGolden))]
    public void Client_messages_match_golden_json_and_round_trip(string what, ClientMessage message, string json)
    {
        Encoding.UTF8.GetString(ProtocolJson.ToBytes(message)).ShouldBe(json, what);
        var read = ProtocolJson.ReadClient(Encoding.UTF8.GetBytes(json));
        read.Error.ShouldBeNull(what);
        read.Message!.GetType().ShouldBe(message.GetType(), what);
        Encoding.UTF8.GetString(ProtocolJson.ToBytes(read.Message!)).ShouldBe(json, what); // records may hold lists, so compare re-encoded
    }

    [Theory]
    [MemberData(nameof(ServerGolden))]
    public void Server_messages_match_golden_json_and_round_trip(string what, ServerMessage message, string json)
    {
        Encoding.UTF8.GetString(ProtocolJson.ToBytes(message)).ShouldBe(json, what);
        var read = ProtocolJson.ReadServer(Encoding.UTF8.GetBytes(json));
        read.Error.ShouldBeNull(what);
        Encoding.UTF8.GetString(ProtocolJson.ToBytes(read.Message!)).ShouldBe(json, what); // records hold lists, so compare re-encoded
    }

    [Fact]
    public void Every_message_type_has_a_golden_case()
    {
        ClientGolden.Select(r => ((ClientMessage)r[1]).Type).Concat(ServerGolden.Select(r => ((ServerMessage)r[1]).Type)).Distinct()
            .ShouldBe(MessageTypes.All.Ordered, ignoreOrder: true);
    }

    [Theory]
    [InlineData("", ByeReasons.Malformed)]
    [InlineData("null", ByeReasons.Malformed)]
    [InlineData("{}", ByeReasons.Malformed)]
    [InlineData("""{"type":7}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"move"}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"move","cell":[1]}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"move","cell":[1,2,3]}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"move","cell":[1.5,2]}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"move","cell":[99999999999,2]}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"ping","seq":1} trailing""", ByeReasons.Malformed)]
    [InlineData("""{"type":"ping","seq":1}{"type":"ping","seq":2}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"ping","seq":1,"x":[[[[[[[[[[1]]]]]]]]]]}""", ByeReasons.Malformed)] // nested too deep
    [InlineData("""{"type":"teleport","cell":[1,1]}""", ByeReasons.UnknownType)]
    [InlineData("""{"type":"bye","reason":"x"}""", ByeReasons.UnknownType)]
    [InlineData("""{"type":"hello","version":1}""", ByeReasons.Malformed)]                                  // neither name nor resume
    [InlineData("""{"type":"hello","version":1,"name":"Ada","resume":"Qk3x"}""", ByeReasons.Malformed)]   // both
    [InlineData("""{"type":"hello","version":1,"resume":7}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"attack"}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"attack","target":"7"}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"attack","target":7.5}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"attack","target":null}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"attack","target":[7]}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"attack","target":99999999999999999999}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"attack","target":7""", ByeReasons.Malformed)]
    [InlineData("""{"type":"you_died"}""", ByeReasons.UnknownType)]   // server-to-client types are not accepted from clients
    [InlineData("""{"type":"insert_card","entry":7}""", ByeReasons.Malformed)]            // no card
    [InlineData("""{"type":"insert_card","card":12}""", ByeReasons.Malformed)]            // no equipment
    [InlineData("""{"type":"insert_card","entry":7,"card":"12"}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"refine"}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"abandon_quest"}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"abandon_quest","quest":7}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"track_claim","track":"track.dtr"}""", ByeReasons.Malformed)]                              // T-1016: a milestone or a voucher
    [InlineData("""{"type":"track_claim","track":"track.dtr","points":25,"voucher":true}""", ByeReasons.Malformed)]   // not both
    [InlineData("""{"type":"track_claim","points":25}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"track_claim","track":"track.dtr","points":"25"}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"shop_buy","item":"item.healing_draught"}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"shop_buy","quantity":2}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"shop_buy","item":7,"quantity":2}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"shop_sell","entry":12}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"shop_sell","quantity":1}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"refine","entry":1.5}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"start_autopilot"}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"start_autopilot","quests":"quest.first_hunt"}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"start_autopilot","quests":[7]}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"start_autopilot","battle":7}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"start_autopilot","support":"Ada"}""", ByeReasons.Malformed)]               // T-1097: an entity id
    [InlineData("""{"type":"start_autopilot","support":7,"heal_below":"60"}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"start_autopilot","support":7,"assist":1}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"start_autopilot","heal_below":60}""", ByeReasons.Malformed)]                // options without a leader: no mode at all
    [InlineData("""{"type":"start_autopilot","quests":["quest.a"],"skills":[["skill.a"]]}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"start_autopilot","quests":["quest.a"],"skills":[["skill.a",1.5]]}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"start_autopilot","quests":["quest.a"],"skills":[["skill.a",99999999999]]}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"start_autopilot","quests":["quest.a"],"skills":["skill.a"]}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"autopilot","mode":"off"}""", ByeReasons.UnknownType)]
    [InlineData("""{"type":"set_outfit"}""", ByeReasons.Malformed)]                                          // neither slot nor hidden
    [InlineData("""{"type":"chat","channel":"map"}""", ByeReasons.Malformed)]                                // no text (T-901)
    [InlineData("""{"type":"chat","text":"hi"}""", ByeReasons.Malformed)]                                   // no channel
    [InlineData("""{"type":"chat","channel":"map","text":7}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"block"}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"report","line":"7"}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"set_outfit","slot":"head","hidden":true}""", ByeReasons.Malformed)]             // both
    [InlineData("""{"type":"set_outfit","outfit":"outfit.x","hidden":false}""", ByeReasons.Malformed)]      // an outfit without a slot
    [InlineData("""{"type":"set_outfit","slot":7}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"set_outfit","slot":"head","outfit":["outfit.x"]}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"set_outfit","hidden":"yes"}""", ByeReasons.Malformed)]
    [InlineData("""{"type":"wardrobe","owned":[],"chosen":{}}""", ByeReasons.UnknownType)]
    [InlineData("""{"type":"refine_result","entry":1,"item":"item.x","result":"success","refine":1}""", ByeReasons.UnknownType)]
    public void Bad_client_messages_name_their_reason(string json, string reason)
    {
        var read = ProtocolJson.ReadClient(Encoding.UTF8.GetBytes(json));
        read.Message.ShouldBeNull();
        read.Error.ShouldBe(reason);
    }

    [Fact]
    public void Unknown_fields_are_ignored_and_field_order_does_not_matter()
    {
        ProtocolJson.ReadClient("""{"name":"Ada","extra":{"a":[1,2]},"version":1,"type":"hello"}"""u8).Message
            .ShouldBe(new HelloMessage(1, "Ada"));
    }

    public static TheoryData<string> ClientTypes => [.. MessageTypes.ClientToServer];

    [Theory]
    [MemberData(nameof(ClientTypes))]
    public void The_autopilots_lists_are_unknown_fields_in_every_other_message(string type)
    {
        if (type == MessageTypes.StartAutopilot) return;
        foreach (var (_, message, json) in ClientGolden.Select(r => ((string)r[0], (ClientMessage)r[1], (string)r[2])).Where(g => g.Item2.Type == type))
            foreach (var extra in new[] { "\"quests\":7", "\"quests\":[7]", "\"skills\":\"x\"", "\"skills\":[[\"a\",1.5]]", "\"skills\":[[\"a\",99999999999]]" })
            {
                var read = ProtocolJson.ReadClient(Encoding.UTF8.GetBytes(json[..^1] + "," + extra + "}"));
                read.Error.ShouldBeNull(type + " with " + extra);
                Encoding.UTF8.GetString(ProtocolJson.ToBytes(read.Message!)).ShouldBe(json);
            }
    }

    [Fact]
    public void Start_autopilot_is_read_in_any_field_order()
    {
        var read = ProtocolJson.ReadClient("""{"skills":[["skill.a",1]],"extra":[],"quests":["quest.a"],"type":"start_autopilot"}"""u8).Message.ShouldBeOfType<StartAutopilotMessage>();
        read.Quests.ShouldBe(["quest.a"]);
        read.Skills.ShouldBe([new SkillLevelRecord("skill.a", 1)]);
    }

    [Fact]
    public void An_auto_battle_start_needs_no_quests_and_keeps_a_filter_the_server_does_not_know()
    {
        // T-811: the reader takes the shape only; the autopilot refuses an unknown filter (unknown_filter) and quests beside a battle (quests_given).
        var read = ProtocolJson.ReadClient("""{"battle":"attackers","type":"start_autopilot"}"""u8).Message.ShouldBeOfType<StartAutopilotMessage>();
        read.Quests.ShouldBeEmpty();
        read.Skills.ShouldBeEmpty();
        read.Battle.ShouldBe("attackers");
        ProtocolJson.ReadClient("""{"type":"start_autopilot","quests":["quest.a"],"battle":"anything"}"""u8).Message.ShouldBeOfType<StartAutopilotMessage>().Battle.ShouldBe("anything");
        ProtocolJson.ReadClient("""{"type":"start_autopilot","quests":["quest.a"]}"""u8).Message.ShouldBeOfType<StartAutopilotMessage>().Battle.ShouldBeNull();
    }

    [Fact]
    public void A_support_start_needs_no_quests_and_leaves_the_leader_and_the_share_to_the_server()
    {
        // T-1097: the reader takes the shape only; the autopilot checks the leader (not_in_party, leader_away, ...) and the share (heal_below_out_of_range).
        var read = ProtocolJson.ReadClient("""{"support":9,"type":"start_autopilot","heal_below":1000}"""u8).Message.ShouldBeOfType<StartAutopilotMessage>();
        read.Quests.ShouldBeEmpty();
        (read.Support, read.HealBelow, read.Assist, read.Battle).ShouldBe((9L, (int?)1000, (bool?)null, (string?)null));
    }

    [Fact]
    public void Wire_field_bits_match_the_aoi_view_fields()
    {
        foreach (var field in Enum.GetValues<ViewFields>())
            ViewMessageWriter.FieldsOf(field).ToString().ShouldBe(field.ToString());
        Enum.GetValues<EntityKind>().Select(ViewMessageWriter.KindTerm).ShouldBe(EntityKinds.All.Ordered);
    }

    [Fact]
    public void An_item_is_mine_without_an_owner_or_as_its_owner_and_nothing_else_has_the_flag()
    {
        var me = new EntityId(42);
        var item = new EntityView(new EntityId(9), EntityKind.Item, "item.x", new GridCell(1, 1), Directions.S, null, 0, Quantity: 1);
        ViewMessageWriter.Mine(item, me).ShouldBe(true);
        ViewMessageWriter.Mine(item with { LootOwner = me }, me).ShouldBe(true);
        ViewMessageWriter.Mine(item with { LootOwner = new EntityId(43) }, me).ShouldBe(false);
        ViewMessageWriter.Mine(item with { Kind = EntityKind.Monster }, me).ShouldBeNull();
    }

    /// <summary>The tick-thread fast path writes the same bytes as <see cref="ProtocolJson"/> for the same view, over a real walk.</summary>
    [Fact]
    public void View_writer_matches_the_record_writer_for_real_snapshots_and_deltas()
    {
        var rig = new AoiRig();
        var sink = new DualSink();
        var observer = rig.Add(new GridCell(2, 2), kind: EntityKind.Player, sink: sink);
        var walker = rig.Add(new GridCell(4, 2), key: "monster.gel_slime");
        rig.Ticks();
        var leaver = rig.Add(new GridCell(3, 5), kind: EntityKind.Npc, key: "npc.guide");
        rig.Ticks();
        rig.Send(new MoveTo(walker, new GridCell(6, 3))); // stays in view (buckets of 4, radius 1)
        rig.Ticks(6);
        rig.World.Despawn(leaver);
        rig.Ticks(8);

        // Combat on the wire: HP bars, own vitals, hits, a corpse, a ground item whose loot priority runs out.
        var me = rig.Get(observer);
        me.Vitals = new Game.Server.World.Combat.Vitals(me.Stats!);
        var slime = rig.Get(walker);
        var vitals = slime.Vitals = new Game.Server.World.Combat.Vitals(slime.Stats!);
        rig.Ticks();
        vitals.Hp = vitals.MaxHp / 3;
        rig.A.Events.Publish(new DamageDealt(observer, walker, 7, HitResults.Crit, vitals.Hp));
        rig.Ticks();
        vitals.Hp = 0;
        slime.Dead = true;
        rig.A.Events.Publish(new DamageDealt(observer, walker, 3, HitResults.Hit, 0));
        rig.World.Spawn(EntityKind.Item, "map.a", new GridCell(3, 3), Directions.S, e =>
        {
            e.DefinitionId = "item.gel_glob";
            e.GroundItem = new Game.Server.World.Combat.GroundItem("item.gel_glob", 2, walker, new EntityId(77), 0, rig.A.TickNumber * 100 + 300, 60_000);
        });
        rig.Ticks(6);

        sink.Pairs.Count.ShouldBeGreaterThan(9);
        sink.Pairs.ShouldContain(p => p.Fast.Contains("\"changed\"") && p.Fast.Contains("\"next\":null"));
        sink.Pairs.ShouldContain(p => p.Fast.Contains("\"disappeared\""));
        sink.Pairs.ShouldContain(p => p.Fast.Contains("\"hits\":[[1,2,7,\"crit\"]]") && p.Fast.Contains("\"vitals\"") == false);
        sink.Pairs.ShouldContain(p => p.Fast.Contains("\"dead\":true"));
        sink.Pairs.ShouldContain(p => p.Fast.Contains("\"kind\":\"item\"") && p.Fast.Contains("\"mine\":false"));
        sink.Pairs.ShouldContain(p => p.Fast.Contains("\"mine\":true"));
        sink.Pairs.ShouldContain(p => p.Fast.Contains("\"vitals\":{"));
        foreach (var (fast, records) in sink.Pairs) fast.ShouldBe(records);
    }

    private sealed class DualSink : IViewSink
    {
        private readonly ViewMessageWriter _writer = new();
        public readonly List<(string Fast, string Records)> Pairs = new();

        public void OnSnapshot(ViewSnapshot snapshot)
        {
            var message = new SnapshotMessage(snapshot.Tick, snapshot.MapId, snapshot.Observer.Value, snapshot.Entities.Select(v => Record(v, snapshot.Observer)).ToList(),
                Vitals(snapshot.Vitals), snapshot.Zones.Select(Zone).ToList());
            Pairs.Add((Encoding.UTF8.GetString(_writer.Write(snapshot)), Encoding.UTF8.GetString(ProtocolJson.ToBytes(message))));
        }

        public void OnDelta(ViewDelta delta)
        {
            var message = new DeltaMessage(delta.Tick, delta.Appeared.Select(v => Record(v, delta.Observer)).ToList(),
                delta.Changed.Select(c => new ChangeRecord(c.View.Id.Value, ViewMessageWriter.FieldsOf(c.Fields), c.View.Cell, c.View.Facing, c.View.Next,
                    c.View.Speed, c.View.DisplayKey, ViewMessageWriter.HpFraction(c.View) ?? 0, c.View.Dead, ViewMessageWriter.Mine(c.View, delta.Observer) ?? false)).ToList(),
                delta.Disappeared.Select(id => id.Value).ToList(),
                delta.Hits.Select(h => new HitRecord(h.Attacker.Value, h.Target.Value, h.Amount, h.Result, h.Skill)).ToList(), Vitals(delta.Vitals),
                Zones: delta.Zones.Select(Zone).ToList(), ZonesGone: delta.ZonesGone.ToList(),
                Uses: delta.Uses.Select(u => new UseRecord(u.Caster.Value, u.Skill, u.Target?.Value, u.Cell)).ToList());
            Pairs.Add((Encoding.UTF8.GetString(_writer.Write(delta)), Encoding.UTF8.GetString(ProtocolJson.ToBytes(message))));
        }

        private static EntityRecord Record(EntityView v, EntityId observer) =>
            new(v.Id.Value, ViewMessageWriter.KindTerm(v.Kind), v.DisplayKey, v.Cell, v.Facing, v.Next, v.Speed, ViewMessageWriter.HpFraction(v), v.Dead,
                v.Quantity, ViewMessageWriter.Mine(v, observer));

        private static VitalsRecord? Vitals(OwnVitals? v) => v is { } own ? new VitalsRecord(own.Hp, own.MaxHp, own.Sp, own.MaxSp) : null;

        private static ZoneRecord Zone(ZoneView z) => new(z.Id, z.Center, z.Radius, z.Friend, z.Ms, z.ArmMs, z.Vfx);
    }
}
