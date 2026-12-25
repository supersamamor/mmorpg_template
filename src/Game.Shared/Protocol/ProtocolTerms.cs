using Game.Shared.Vocabulary;

namespace Game.Shared.Protocol
{
    /// <summary>The wire protocol's version. A client sends it in <c>hello</c>; any other value is refused with <c>bye</c> <c>bad_version</c>.</summary>
    public static class ProtocolVersion
    {
        /// <summary>The version this build speaks. Bump it on any change to a message's shape.</summary>
        public const int Current = 1;
    }

    /// <summary>Message type names, the <c>type</c> field of every message (VOCABULARY.md "Message types").</summary>
    public static class MessageTypes
    {
        /// <summary><c>hello</c> (client → server, first message): protocol version, content hash, and a dev display name or a resume token.</summary>
        public const string Hello = "hello";

        /// <summary><c>move</c> (client → server): walk to a cell.</summary>
        public const string Move = "move";

        /// <summary><c>stop</c> (client → server): stop walking at the next cell.</summary>
        public const string Stop = "stop";

        /// <summary><c>attack</c> (client → server): auto-attack an entity in view.</summary>
        public const string Attack = "attack";

        /// <summary><c>stop_attack</c> (client → server): stop auto-attacking.</summary>
        public const string StopAttack = "stop_attack";

        /// <summary><c>respawn</c> (client → server): a dead character comes back at the respawn point.</summary>
        public const string Respawn = "respawn";

        /// <summary><c>ping</c> (client → server): keep-alive and round-trip probe.</summary>
        public const string Ping = "ping";

        /// <summary><c>logout</c> (client → server): leave on purpose; the character is removed at once, without a grace period.</summary>
        public const string Logout = "logout";

        /// <summary><c>pick_up</c> (client to server): walk to a ground item and take it.</summary>
        public const string PickUp = "pick_up";

        /// <summary><c>use_item</c> (client to server): use a consumable from the inventory.</summary>
        public const string UseItem = "use_item";

        /// <summary><c>equip</c> (client to server): put on an equipment item from the inventory.</summary>
        public const string Equip = "equip";

        /// <summary><c>unequip</c> (client to server): take off what is worn in a slot.</summary>
        public const string Unequip = "unequip";

        /// <summary><c>drop_item</c> (client to server): put some of an inventory entry on the ground.</summary>
        public const string DropItem = "drop_item";

        /// <summary><c>insert_card</c> (client to server): socket a card from the inventory into an equipment entry, for good.</summary>
        public const string InsertCard = "insert_card";

        /// <summary><c>refine</c> (client to server): try to raise an equipment entry's refine level by one, using its material.</summary>
        public const string Refine = "refine";

        /// <summary><c>use_skill</c> (T-502).</summary>
        public const string UseSkill = "use_skill";

        /// <summary><c>learn_skill</c> (T-502).</summary>
        public const string LearnSkill = "learn_skill";

        /// <summary><c>change_job</c> (T-502).</summary>
        public const string ChangeJob = "change_job";

        /// <summary><c>raise_stat</c> (T-503, client to server): spend stat points on a primary stat.</summary>
        public const string RaiseStat = "raise_stat";

        /// <summary><c>talk</c> (T-601, client to server): walk up to an NPC in view and start its dialogue.</summary>
        public const string Talk = "talk";

        /// <summary><c>dialogue_choice</c> (T-601, client to server): pick a shown choice (or, at a node without choices, continue with index 0).</summary>
        public const string DialogueChoice = "dialogue_choice";

        /// <summary><c>dialogue_close</c> (T-601, client to server): end the dialogue and any service it opened.</summary>
        public const string DialogueClose = "dialogue_close";

        /// <summary><c>shop_buy</c> (T-603, client to server): buy units of an item from the open shop. The price is the server's, never the client's.</summary>
        public const string ShopBuy = "shop_buy";

        /// <summary><c>shop_sell</c> (T-603, client to server): sell units of a carried inventory entry to the open shop.</summary>
        public const string ShopSell = "shop_sell";

        /// <summary><c>shop</c> (T-603, server to client, owner only): the stock and prices of the shop that just opened.</summary>
        public const string Shop = "shop";

        /// <summary><c>abandon_quest</c> (client → server, T-602): drop an active quest; its progress is gone and nothing comes back.</summary>
        public const string AbandonQuest = "abandon_quest";

        /// <summary><c>track_claim</c> (client → server, T-1016): claim a milestone of a daily track, or use a catch-up voucher on the missed day.</summary>
        public const string TrackClaim = "track_claim";

        /// <summary><c>track</c> (server → client, owner only, T-1016): the character's daily tracks: points, entries done, milestones claimed, vouchers.</summary>
        public const string Track = "track";

        /// <summary><c>quest_log</c> (server → client, owner only, T-602): every active quest with its step and counters, the completed quests and the NPC markers.</summary>
        public const string QuestLog = "quest_log";

        /// <summary><c>quest</c> (server → client, owner only, T-602): one quest changed (a "Quest changes" term).</summary>
        public const string Quest = "quest";

        /// <summary><c>dialogue</c> (T-601, server to client, owner only): the dialogue is at this node.</summary>
        public const string Dialogue = "dialogue";

        /// <summary><c>dialogue_ended</c> (T-601, server to client, owner only): the dialogue and its services ended.</summary>
        public const string DialogueEnded = "dialogue_ended";

        /// <summary><c>service_opened</c> (T-601, server to client, owner only): an NPC service opened for the character.</summary>
        public const string ServiceOpened = "service_opened";

        /// <summary><c>stats</c> (T-503, server to client, owner only): base stats, unspent stat points, each stat's next cost and the panel's derived stats.</summary>
        public const string Stats = "stats";

        /// <summary><c>skills</c> (T-502).</summary>
        public const string Skills = "skills";

        /// <summary><c>cooldown</c> (T-502).</summary>
        public const string Cooldown = "cooldown";

        /// <summary><c>welcome</c> (server → client): the client's entity, map, the server tick rate and a new resume token.</summary>
        public const string Welcome = "welcome";

        /// <summary><c>snapshot</c> (server → client): everything the client sees; replaces its view (also sent on a map change).</summary>
        public const string Snapshot = "snapshot";

        /// <summary><c>delta</c> (server → client): one tick's changes relative to the last snapshot or delta.</summary>
        public const string Delta = "delta";

        /// <summary><c>rejected</c> (server → client): an intent was refused.</summary>
        public const string Rejected = "rejected";

        /// <summary><c>attack_stopped</c> (server → client, owner only): the client's auto-attack ended.</summary>
        public const string AttackStopped = "attack_stopped";

        /// <summary><c>exp</c> (server → client, owner only): levels and EXP with the next requirements.</summary>
        public const string Exp = "exp";

        /// <summary><c>level_up</c> (server → client, owner only): a base or job level was reached.</summary>
        public const string LevelUp = "level_up";

        /// <summary><c>you_died</c> (server → client, owner only): the character died.</summary>
        public const string YouDied = "you_died";

        /// <summary><c>respawned</c> (server → client, owner only): the character came back after <c>respawn</c>.</summary>
        public const string Respawned = "respawned";

        /// <summary><c>inventory</c> (server to client, owner only): the whole inventory, after every snapshot.</summary>
        public const string Inventory = "inventory";

        /// <summary><c>inventory_changed</c> (server to client, owner only): one change to the inventory, with the next change counter.</summary>
        public const string InventoryChanged = "inventory_changed";

        /// <summary><c>refine_result</c> (server to client, owner only): how a <c>refine</c> came out.</summary>
        public const string RefineResult = "refine_result";

        /// <summary><c>start_autopilot</c> (T-604, client to server): play these quests, in this order, with these shortcut skills.</summary>
        public const string StartAutopilot = "start_autopilot";

        /// <summary><c>stop_autopilot</c> (T-604, client to server): switch the autopilot off.</summary>
        public const string StopAutopilot = "stop_autopilot";

        /// <summary><c>autopilot</c> (T-604, server to client, owner only): whether the autopilot runs, what it does, and why it paused or ended. On change only.</summary>
        public const string Autopilot = "autopilot";

        /// <summary><c>set_outfit</c> (T-708): choose what shows in an outfit slot, or turn the switch that hides outfits.</summary>
        public const string SetOutfit = "set_outfit";

        /// <summary><c>wardrobe</c> (T-708, owner only): the owned outfits and what is chosen.</summary>
        public const string Wardrobe = "wardrobe";

        /// <summary><c>pong</c> (server → client): answer to <c>ping</c>.</summary>
        public const string Pong = "pong";

        /// <summary><c>chat</c> (T-901, client to server): say a line on a channel (<see cref="Game.Shared.Vocabulary.ChatChannels"/>), to a character by name for a whisper.</summary>
        public const string Chat = "chat";

        /// <summary><c>block</c> (T-901, client to server): that character's lines no longer reach this account.</summary>
        public const string Block = "block";

        /// <summary><c>unblock</c> (T-901, client to server): takes a block back.</summary>
        public const string Unblock = "unblock";

        /// <summary><c>report</c> (T-901, client to server): report a line this client received, by its number; the server keeps what was said.</summary>
        public const string Report = "report";

        /// <summary><c>chat_line</c> (T-901, server to client): a line the server accepted, with the sender's character name and entity id.</summary>
        public const string ChatLine = "chat_line";

        /// <summary><c>chat_refused</c> (T-901, server to client, own only): a line, block, unblock or report the server refused, with a "Chat reasons" term.</summary>
        public const string ChatRefused = "chat_refused";

        /// <summary><c>chat_state</c> (T-901, server to client, own only): the longest line and the names this account blocks. After every welcome and block change.</summary>
        public const string ChatState = "chat_state";

        /// <summary><c>chat_reported</c> (T-901, server to client, own only): the report of a line is stored.</summary>
        public const string ChatReported = "chat_reported";

        /// <summary><c>party_invite</c> (T-902, client to server): invite a character by name or by tapping it.</summary>
        public const string PartyInvite = "party_invite";

        /// <summary><c>party_answer</c> (T-902, client to server): accept or decline the invite.</summary>
        public const string PartyAnswer = "party_answer";

        /// <summary><c>party_leave</c> (T-902, client to server): leave the party.</summary>
        public const string PartyLeave = "party_leave";

        /// <summary><c>party_kick</c> (T-902, client to server, leader only): take a member out.</summary>
        public const string PartyKick = "party_kick";

        /// <summary><c>party_lead</c> (T-902, client to server, leader only): hand the leader to a member.</summary>
        public const string PartyLead = "party_lead";

        /// <summary><c>party</c> (T-902, server to client, own only): the party's members and leader, after every change and welcome.</summary>
        public const string Party = "party";

        /// <summary><c>party_members</c> (T-902, server to client, members only): the other members' HP, SP, map and cell, on change at a set rate.</summary>
        public const string PartyMembers = "party_members";

        /// <summary><c>party_invited</c> (T-902, server to client, the invited only): who invites, and for how long.</summary>
        public const string PartyInvited = "party_invited";

        /// <summary><c>party_notice</c> (T-902, server to client): a "Party notices" term, such as a declined invite.</summary>
        public const string PartyNotice = "party_notice";

        /// <summary><c>party_refused</c> (T-902, server to client, own only): a party intent refused, with a "Party reasons" term.</summary>
        public const string PartyRefused = "party_refused";

        /// <summary><c>trade_ask</c> (T-903, client to server): ask a player in view to trade.</summary>
        public const string TradeAsk = "trade_ask";

        /// <summary><c>trade_answer</c> (T-903, client to server): accept or decline the ask.</summary>
        public const string TradeAnswer = "trade_answer";

        /// <summary><c>trade_offer</c> (T-903, client to server): put units of a carried entry in the offer (0 takes it out).</summary>
        public const string TradeOffer = "trade_offer";

        /// <summary><c>trade_currency</c> (T-903, client to server): the currency in the offer.</summary>
        public const string TradeCurrency = "trade_currency";

        /// <summary><c>trade_lock</c> (T-903, client to server): lock this side's offer.</summary>
        public const string TradeLock = "trade_lock";

        /// <summary><c>trade_unlock</c> (T-903, client to server): unlock both offers.</summary>
        public const string TradeUnlock = "trade_unlock";

        /// <summary><c>trade_confirm</c> (T-903, client to server): confirm the two locked offers of a version.</summary>
        public const string TradeConfirm = "trade_confirm";

        /// <summary><c>trade_cancel</c> (T-903, client to server): end the ask or the trade; nothing moves.</summary>
        public const string TradeCancel = "trade_cancel";

        /// <summary><c>trade_asked</c> (T-903, server to client, the asked only): who asks, and for how long.</summary>
        public const string TradeAsked = "trade_asked";

        /// <summary><c>trade</c> (T-903, server to client, the two only): both offers as the server holds them, after every change.</summary>
        public const string Trade = "trade";

        /// <summary><c>trade_notice</c> (T-903, server to client): a "Trade notices" term about an ask.</summary>
        public const string TradeNotice = "trade_notice";

        /// <summary><c>trade_closed</c> (T-903, server to client, the two only): the trade ended, with a "Trade ends" term.</summary>
        public const string TradeClosed = "trade_closed";

        /// <summary><c>trade_refused</c> (T-903, server to client, own only): a trade intent refused, with a "Trade reasons" term.</summary>
        public const string TradeRefused = "trade_refused";

        /// <summary><c>guild_found</c> (T-904, client to server): found a guild with a name and an emblem.</summary>
        public const string GuildFound = "guild_found";

        /// <summary><c>guild_invite</c> (T-904, client to server): invite a character by name or by tapping it.</summary>
        public const string GuildInvite = "guild_invite";

        /// <summary><c>guild_answer</c> (T-904, client to server): accept or decline the invite.</summary>
        public const string GuildAnswer = "guild_answer";

        /// <summary><c>guild_leave</c> (T-904, client to server): leave the guild.</summary>
        public const string GuildLeave = "guild_leave";

        /// <summary><c>guild_kick</c> (T-904, client to server, <c>kick</c> permission): take a member of a lower rank out.</summary>
        public const string GuildKick = "guild_kick";

        /// <summary><c>guild_rank</c> (T-904, client to server, <c>set_rank</c> permission): give a member of a lower rank another rank below one's own.</summary>
        public const string GuildRank = "guild_rank";

        /// <summary><c>guild_ranks</c> (T-904, client to server, leader only): name and order the ranks below the leader, with their permissions.</summary>
        public const string GuildRanks = "guild_ranks";

        /// <summary><c>guild_lead</c> (T-904, client to server, leader only): hand the leader rank to a member.</summary>
        public const string GuildLead = "guild_lead";

        /// <summary><c>guild_notice</c> (T-904, client to server, <c>edit_notice</c> permission): write the guild's notice.</summary>
        public const string GuildNotice = "guild_notice";

        /// <summary><c>guild_storage_open</c> (T-905, client to server, members): read the guild's storage (and its log, with <c>storage_log</c>).</summary>
        public const string GuildStorageOpen = "guild_storage_open";

        /// <summary><c>guild_deposit</c> (T-905, client to server, <c>storage_deposit</c>): put an entry (or part of a stack) or currency into the guild's storage.</summary>
        public const string GuildDeposit = "guild_deposit";

        /// <summary><c>guild_withdraw</c> (T-905, client to server, <c>storage_items</c> / <c>storage_currency</c>): take an entry (or part of a stack) or currency out of the storage.</summary>
        public const string GuildWithdraw = "guild_withdraw";

        /// <summary><c>guild</c> (T-904, server to client, members only): the guild as it is now (ranks, members, notice, emblem), after every change, welcome and online change.</summary>
        public const string Guild = "guild";

        /// <summary><c>guild_invited</c> (T-904, server to client, the invited only): who invites, to which guild, and for how long.</summary>
        public const string GuildInvited = "guild_invited";

        /// <summary><c>guild_news</c> (T-904, server to client): a "Guild news" term, such as a member who joined.</summary>
        public const string GuildNews = "guild_news";

        /// <summary><c>guild_refused</c> (T-904, server to client, own only): a guild intent refused, with a "Guild reasons" term.</summary>
        public const string GuildRefused = "guild_refused";

        /// <summary><c>guild_tags</c> (T-904, server to client): the emblems of the guild members on this map instance, to show above their names.</summary>
        public const string GuildTags = "guild_tags";

        /// <summary><c>guild_storage</c> (T-905, server to client, own only): the storage's entries and currency, and its log for a rank with <c>storage_log</c>.</summary>
        public const string GuildStorage = "guild_storage";

        /// <summary><c>storage_deposit</c> (T-818, client to server, while a storage service is open): put an entry (or part of a stack) or currency into the account's personal storage.</summary>
        public const string StorageDeposit = "storage_deposit";

        /// <summary><c>storage_withdraw</c> (T-818, client to server, while a storage service is open): take an entry (or part of a stack) or currency out of the personal storage.</summary>
        public const string StorageWithdraw = "storage_withdraw";

        /// <summary><c>storage</c> (T-818, server to client, own only): the personal storage's entries and currency, when its service opens and after every move that landed.</summary>
        public const string Storage = "storage";

        /// <summary><c>duo_card</c> (T-1019, client to server): store this character's profile card (option ids only).</summary>
        public const string DuoCard = "duo_card";

        /// <summary><c>duo_discover</c> (T-1019, client to server): ask for one page of the characters looking for a duo.</summary>
        public const string DuoDiscover = "duo_discover";

        /// <summary><c>duo_ask</c> (T-1019, client to server): ask a character to bond, by name or by entity id.</summary>
        public const string DuoAsk = "duo_ask";

        /// <summary><c>duo_answer</c> (T-1019, client to server): accept or decline the ask.</summary>
        public const string DuoAnswer = "duo_answer";

        /// <summary><c>duo_break</c> (T-1019, client to server): break the bond at once.</summary>
        public const string DuoBreak = "duo_break";

        /// <summary><c>duo_check_in</c> (T-1019, client to server): check in with the partner.</summary>
        public const string DuoCheckIn = "duo_check_in";

        /// <summary><c>duo_teleport</c> (T-1019, client to server): teleport to the partner.</summary>
        public const string DuoTeleport = "duo_teleport";

        /// <summary><c>duo_revive</c> (T-1019, client to server): revive the dead partner.</summary>
        public const string DuoRevive = "duo_revive";

        /// <summary><c>duo_profile</c> (T-1019, server to client, own only): what a card may say and this character's own card.</summary>
        public const string DuoProfile = "duo_profile";

        /// <summary><c>duo</c> (T-1019, server to client, own only): the bond: the partner, affinity, level, today's points and the unlocks.</summary>
        public const string Duo = "duo";

        /// <summary><c>duo_list</c> (T-1019, server to client, the asker only): one page of the discover list.</summary>
        public const string DuoList = "duo_list";

        /// <summary><c>duo_asked</c> (T-1019, server to client, the asked only): who asks, and for how long.</summary>
        public const string DuoAsked = "duo_asked";

        /// <summary><c>duo_notice</c> (T-1019, server to client): a "Duo notices" term, such as a declined ask.</summary>
        public const string DuoNotice = "duo_notice";

        /// <summary><c>duo_refused</c> (T-1019, server to client, own only): a duo intent refused, with a "Duo reasons" term.</summary>
        public const string DuoRefused = "duo_refused";

        /// <summary><c>queue_join</c> (T-1021, client to server): queue this character or the party it leads for dungeons.</summary>
        public const string QueueJoin = "queue_join";

        /// <summary><c>queue_leave</c> (T-1021, client to server): leave the dungeon queue.</summary>
        public const string QueueLeave = "queue_leave";

        /// <summary><c>queue_answer</c> (T-1021, client to server): confirm or decline a found group.</summary>
        public const string QueueAnswer = "queue_answer";

        /// <summary><c>queue_look</c> (T-1021, client to server): ask for the queue as it stands.</summary>
        public const string QueueLook = "queue_look";

        /// <summary><c>queue</c> (T-1021, server to client, own only): the dungeon queue as this character sees it.</summary>
        public const string Queue = "queue";

        /// <summary><c>queue_match</c> (T-1021, server to client): a group was found; confirm or decline.</summary>
        public const string QueueMatch = "queue_match";

        /// <summary><c>queue_notice</c> (T-1021, server to client): a "Queue notices" term.</summary>
        public const string QueueNotice = "queue_notice";

        /// <summary><c>queue_refused</c> (T-1021, server to client, own only): a queue intent refused, with a "Queue reasons" term.</summary>
        public const string QueueRefused = "queue_refused";

        /// <summary><c>announcement</c> (server → client, T-806): staff's words, or a coming maintenance, for everyone playing on this server.</summary>
        public const string Announcement = "announcement";

        /// <summary><c>events</c> (server → client, T-1015): the live events that are on now, each with its name, what it gives in words, and when it ends.</summary>
        public const string Events = "events";

        /// <summary><c>content_changed</c> (server → client, T-801, development servers with hot reload only): the content was reloaded and the display bundle's hash is now <c>content</c>.</summary>
        public const string ContentChanged = "content_changed";

        /// <summary><c>bye</c> (server → client, last message): why the server is closing the connection.</summary>
        public const string Bye = "bye";

        /// <summary><c>risk_toggle</c> (client → server, T-1023): switch a risk mode on or off.</summary>
        public const string RiskToggle = "risk_toggle";

        /// <summary><c>risk</c> (server → client, owner only, T-1023): the character's risk mode and pouch as they stand.</summary>
        public const string Risk = "risk";

        /// <summary><c>stall_open</c> (client → server, T-1024): open a vending stall with a sign and a list of bag entries, each with a quantity and a unit price.</summary>
        public const string StallOpen = "stall_open";

        /// <summary><c>stall_close</c> (client → server, T-1024): close the own stall.</summary>
        public const string StallClose = "stall_close";

        /// <summary><c>stall_view</c> (client → server, T-1024): ask for the listings of another character's stall.</summary>
        public const string StallView = "stall_view";

        /// <summary><c>stall_buy</c> (client → server, T-1024): buy units of one listing of a stall. Never carries a price.</summary>
        public const string StallBuy = "stall_buy";

        /// <summary><c>stall</c> (server → client, owner only, T-1024): the character's own stall, its held proceeds and the rules of opening one.</summary>
        public const string Stall = "stall";

        /// <summary><c>stall_shown</c> (server → client, the asker only, T-1024): the listings of the stall it asked for.</summary>
        public const string StallShown = "stall_shown";

        /// <summary><c>channel_list</c> (client → server, T-1025): ask for the channels of the map the character stands on.</summary>
        public const string ChannelList = "channel_list";

        /// <summary><c>channel_switch</c> (client → server, T-1025): move to another channel of the map the character stands on.</summary>
        public const string ChannelSwitch = "channel_switch";

        /// <summary><c>channels</c> (server → client, owner only, T-1025): the channels of the map the character stands on, and which one it is on.</summary>
        public const string Channels = "channels";

        /// <summary><c>war_look</c> (client → server, T-1026): ask for the guild wars as they stand.</summary>
        public const string WarLook = "war_look";

        /// <summary><c>war_signup</c> (client → server, T-1026): the guild's leader signs the guild up for a war.</summary>
        public const string WarSignUp = "war_signup";

        /// <summary><c>war_withdraw</c> (client → server, T-1026): the guild's leader takes the sign-up back.</summary>
        public const string WarWithdraw = "war_withdraw";

        /// <summary><c>war_join</c> (client → server, T-1026): enter the guild's match.</summary>
        public const string WarJoin = "war_join";

        /// <summary><c>war_leave</c> (client → server, T-1026): leave the match the character is in.</summary>
        public const string WarLeave = "war_leave";

        /// <summary><c>war</c> (server → client, owner only, T-1026): the wars as they stand for this character.</summary>
        public const string War = "war";

        /// <summary><c>war_match</c> (server → client, owner only, T-1026): the match the character is inside: scores, capture points, time left, teams.</summary>
        public const string WarMatch = "war_match";

        /// <summary><c>war_result</c> (server → client, owner only, T-1026): the match ended, with the outcome and what the character was paid.</summary>
        public const string WarResult = "war_result";

        /// <summary><c>war_notice</c> (server → client, T-1026): news of a war.</summary>
        public const string WarNotice = "war_notice";

        /// <summary><c>war_refused</c> (server → client, owner only, T-1026): a war intent was refused, with a "War reasons" term.</summary>
        public const string WarRefused = "war_refused";

        /// <summary><c>premium_balance</c> (server → client, own only, T-1053): the account's premium currency, for display. Sent when a game starts and after every change.</summary>
        public const string PremiumBalance = "premium_balance";

        /// <summary>Types a client may send.</summary>
        public static readonly VocabularySet ClientToServer = new VocabularySet(Hello, Move, Stop, Attack, StopAttack, Respawn, Ping, Logout, PickUp, UseItem, Equip, Unequip, DropItem, InsertCard, Refine, UseSkill, LearnSkill, ChangeJob, RaiseStat, Talk, DialogueChoice, DialogueClose, AbandonQuest, TrackClaim, ShopBuy, ShopSell, StartAutopilot, StopAutopilot, SetOutfit, Chat, Block, Unblock, Report, PartyInvite, PartyAnswer, PartyLeave, PartyKick, PartyLead, TradeAsk, TradeAnswer, TradeOffer, TradeCurrency, TradeLock, TradeUnlock, TradeConfirm, TradeCancel, GuildFound, GuildInvite, GuildAnswer, GuildLeave, GuildKick, GuildRank, GuildRanks, GuildLead, GuildNotice, GuildStorageOpen, GuildDeposit, GuildWithdraw, StorageDeposit, StorageWithdraw, DuoCard, DuoDiscover, DuoAsk, DuoAnswer, DuoBreak, DuoCheckIn, DuoTeleport, DuoRevive, QueueJoin, QueueLeave, QueueAnswer, QueueLook, RiskToggle, StallOpen, StallClose, StallView, StallBuy, ChannelList, ChannelSwitch, WarLook, WarSignUp, WarWithdraw, WarJoin, WarLeave);

        /// <summary>Types the server sends.</summary>
        public static readonly VocabularySet ServerToClient = new VocabularySet(Welcome, Snapshot, Delta, Rejected, AttackStopped, Exp, LevelUp, YouDied, Respawned, Inventory, InventoryChanged, RefineResult, Skills, Stats, Cooldown, Dialogue, DialogueEnded, ServiceOpened, Shop, QuestLog, Quest, Autopilot, Wardrobe, Announcement, Events, Track, ChatLine, ChatRefused, ChatState, ChatReported, Party, PartyMembers, PartyInvited, PartyNotice, PartyRefused, TradeAsked, Trade, TradeNotice, TradeClosed, TradeRefused, Guild, GuildInvited, GuildNews, GuildRefused, GuildTags, GuildStorage, Storage, DuoProfile, Duo, DuoList, DuoAsked, DuoNotice, DuoRefused, Queue, QueueMatch, QueueNotice, QueueRefused, Risk, Stall, StallShown, Channels, War, WarMatch, WarResult, WarNotice, WarRefused, PremiumBalance, ContentChanged, Pong, Bye);

        /// <summary>Every message type, client → server first.</summary>
        public static readonly VocabularySet All = VocabularySet.Union(ClientToServer, ServerToClient);
    }

    /// <summary>How a cast ended, in a delta's <c>cast_ends</c> (T-502).</summary>
    public static class CastResults
    {
        /// <summary><c>done</c>: the cast time ran out and the skill was requested.</summary>
        public const string Done = "done";

        /// <summary><c>cancelled</c>: the caster moved, gave a new order or stopped.</summary>
        public const string Cancelled = "cancelled";

        /// <summary><c>interrupted</c>: a stun, death, lost target or not enough SP ended it.</summary>
        public const string Interrupted = "interrupted";

        /// <summary>Every term in this category.</summary>
        public static readonly VocabularySet All = new VocabularySet(Done, Cancelled, Interrupted);
    }

    /// <summary>Reasons in a <c>bye</c> message (VOCABULARY.md "Bye reasons").</summary>
    public static class ByeReasons
    {
        /// <summary><c>timeout</c>: no <c>hello</c> in time, or no message at all for too long.</summary>
        public const string Timeout = "timeout";

        /// <summary><c>bad_version</c>: <c>hello</c> carried another protocol version.</summary>
        public const string BadVersion = "bad_version";

        /// <summary><c>malformed</c>: not a JSON object, a binary frame, or a known type with missing or wrong fields.</summary>
        public const string Malformed = "malformed";

        /// <summary><c>unknown_type</c>: a <c>type</c> the server does not accept from clients.</summary>
        public const string UnknownType = "unknown_type";

        /// <summary><c>oversize</c>: a message longer than the server's cap.</summary>
        public const string Oversize = "oversize";

        /// <summary><c>before_hello</c>: another message came before <c>hello</c>.</summary>
        public const string BeforeHello = "before_hello";

        /// <summary><c>duplicate_hello</c>: a second <c>hello</c> on a session that already joined.</summary>
        public const string DuplicateHello = "duplicate_hello";

        /// <summary><c>rate_limit</c>: the client kept sending faster than its rate limit allows.</summary>
        public const string RateLimit = "rate_limit";

        /// <summary><c>login_refused</c>: the login was refused (the dev login outside development, a bad name).</summary>
        public const string LoginRefused = "login_refused";

        /// <summary><c>server_full</c>: the server has as many sessions as it accepts.</summary>
        public const string ServerFull = "server_full";

        /// <summary><c>too_slow</c>: the client did not read what it was sent for too long.</summary>
        public const string TooSlow = "too_slow";

        /// <summary><c>shutdown</c>: the server is stopping.</summary>
        public const string Shutdown = "shutdown";

        /// <summary><c>update_required</c>: the client's content hash differs from the server's, or it sent none outside development (ARCHITECTURE §5.4).</summary>
        public const string UpdateRequired = "update_required";

        /// <summary><c>server_error</c>: the server failed to handle the session.</summary>
        public const string ServerError = "server_error";

        /// <summary><c>logout</c>: the client sent <c>logout</c>; its character left the world. Do not reconnect.</summary>
        public const string Logout = "logout";

        /// <summary><c>replaced</c>: another connection resumed this character (the same player on a new socket), or the account began to play another character, on this world or another (T-819). Do not reconnect.</summary>
        public const string Replaced = "replaced";

        /// <summary><c>resume_failed</c>: the resume token is unknown, already used, or its character's grace period is over. Log in again.</summary>
        public const string ResumeFailed = "resume_failed";

        /// <summary><c>load_failed</c>: the character's saved state could not be read; nothing was changed. Log in again later (T-702).</summary>
        public const string LoadFailed = "load_failed";

        /// <summary><c>save_pending</c>: the character's last save has not landed yet, or another server holds it. Log in again in a moment (T-702).</summary>
        public const string SavePending = "save_pending";

        /// <summary><c>save_lost</c>: this server can no longer save the character (it is held elsewhere, or deleted), so its session ends. Log in again (T-702).</summary>
        public const string SaveLost = "save_lost";

        /// <summary><c>session_ended</c>: the account session this connection signed in with was ended (signed out, pushed out by a newer sign-in, or a password change); the character left the world. Sign in again (T-710).</summary>
        public const string SessionEnded = "session_ended";

        /// <summary><c>kicked</c>: staff ended this account's game through the admin API (T-804); every session of the account ended with it and the character left the world, saved. Sign in again.</summary>
        public const string Kicked = "kicked";

        /// <summary><c>banned</c>: staff banned the account (T-806); a timed ban says how long is left (<c>retry_after</c>, seconds). Sent at <c>hello</c> and to a game the ban ends. Do not reconnect.</summary>
        public const string Banned = "banned";

        /// <summary><c>maintenance</c>: the server is in maintenance (T-806): no new login now, or the game ended (saved) when maintenance began. Try again later.</summary>
        public const string Maintenance = "maintenance";

        /// <summary><c>wrong_world</c>: the character belongs to another world (ADR-004, T-819); connect to that world's address. Do not reconnect here.</summary>
        public const string WrongWorld = "wrong_world";

        /// <summary>Every bye reason.</summary>
        public static readonly VocabularySet All = new VocabularySet(
            Timeout, BadVersion, Malformed, UnknownType, Oversize, BeforeHello, DuplicateHello, RateLimit, LoginRefused, ServerFull, TooSlow,
            Shutdown, ServerError, UpdateRequired, Logout, Replaced, ResumeFailed, LoadFailed, SavePending, SaveLost, SessionEnded, Kicked, Banned, Maintenance, WrongWorld);
    }

    /// <summary>What an <c>announcement</c> is (VOCABULARY.md "Announcement kinds", T-806).</summary>
    public static class AnnouncementKinds
    {
        /// <summary>The longest text staff may announce.</summary>
        public const int MaxTextLength = 80;

        /// <summary><c>staff</c>: staff's own words, in <c>text</c>.</summary>
        public const string Staff = "staff";

        /// <summary><c>maintenance</c>: the server goes into maintenance; every game ends (saved) in <c>in</c> seconds.</summary>
        public const string Maintenance = "maintenance";

        /// <summary><c>event</c> (T-1015): a live event started or ended; the event's own words, in <c>text</c>.</summary>
        public const string Event = "event";

        /// <summary>Every kind.</summary>
        public static readonly VocabularySet All = new VocabularySet(Staff, Maintenance, Event);
    }

    /// <summary>Entity kinds in a view record's <c>kind</c> field (VOCABULARY.md "Entity kinds").</summary>
    public static class EntityKinds
    {
        /// <summary><c>player</c>.</summary>
        public const string Player = "player";

        /// <summary><c>monster</c>.</summary>
        public const string Monster = "monster";

        /// <summary><c>npc</c>.</summary>
        public const string Npc = "npc";

        /// <summary><c>item</c>: an item lying on the ground (a monster's drop); its <c>display_key</c> is the item id.</summary>
        public const string Item = "item";

        /// <summary>Every kind.</summary>
        public static readonly VocabularySet All = new VocabularySet(Player, Monster, Npc, Item);
    }
}
