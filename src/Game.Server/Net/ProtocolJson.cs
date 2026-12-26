using System.Buffers;
using System.Text.Json;
using Game.Shared.Protocol;
using Game.Shared.World;

namespace Game.Server.Net;

/// <summary>Outcome of reading one message: the message, or the <see cref="ByeReasons"/> term that explains why it could not be read.</summary>
public readonly record struct ReadResult<T>(T? Message, string? Error) where T : class
{
    /// <summary>A message was read.</summary>
    public bool Ok => Message is not null;
}

/// <summary>
/// The JSON mapping of every <see cref="Game.Shared.Protocol"/> message (ARCHITECTURE §10), both directions, written by hand on
/// <see cref="Utf8JsonReader"/>/<see cref="Utf8JsonWriter"/>: no reflection and no source generator, so it is AOT-safe as is. It depends only
/// on <c>Game.Shared</c> and <c>System.Text.Json</c>, so the Godot client (T-206) can compile this same file (linked, with the
/// System.Text.Json package on netstandard2.1) instead of keeping a second copy. Field names are snake_case VOCABULARY terms; cells are
/// <c>[x,y]</c>; speeds are rounded to 0.01. Unknown fields are ignored, so a newer peer can add fields within a protocol version.
/// The gateway writes snapshots and deltas straight from the AOI's objects (<see cref="ViewMessageWriter"/>); the golden tests check
/// that both writers give the same bytes.
/// </summary>
public static class ProtocolJson
{
    /// <summary>Deepest nesting a client message may have (objects or arrays inside unknown fields included).</summary>
    public const int MaxClientDepth = 8;

    internal static readonly JsonWriterOptions WriterOptions = new() { SkipValidation = true };

    // ---- client → server ----

    /// <summary>Reads a client message. Errors: <see cref="ByeReasons.Malformed"/> or <see cref="ByeReasons.UnknownType"/>.</summary>
    public static ReadResult<ClientMessage> ReadClient(ReadOnlySpan<byte> utf8)
    {
        try
        {
            var reader = new Utf8JsonReader(utf8, new JsonReaderOptions { MaxDepth = MaxClientDepth });
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return Fail<ClientMessage>(ByeReasons.Malformed);
            string? type = null, name = null, content = null, resume = null, session = null, character = null, slot = null, skill = null, job = null, stat = null, quest = null, itemId = null, outfit = null;
            string? channel = null, to = null, text = null;   // chat (T-901)
            long? line = null;
            bool? hidden = null, accept = null;
            int? version = null, quantity = null, level = null, amount = null, index = null;
            long? seq = null, target = null, entry = null, card = null;
            long? currency = null;   // trade_currency (T-903)
            string? emblem = null;   // guilds (T-904)
            long? member = null;
            int? rank = null;
            Utf8JsonReader ranksAt = default;
            bool hasRanks = false;
            GridCell? cell = null;
            // start_autopilot's lists (T-604): where they begin; they are read once the type is known, so in any other message they stay unknown fields, ignored whatever they hold
            Utf8JsonReader questsAt = default, skillsAt = default;
            bool hasQuests = false, hasSkills = false;
            string? battle = null;   // start_autopilot's auto-battle filter (T-811)
            long? support = null;    // start_autopilot's support mode (T-1097): the leader, the heal share and assist
            int? healBelow = null;
            bool? assist = null;
            string? track = null;    // track_claim (T-1016)
            int? points = null;
            string? playstyle = null, shift = null, voice = null;   // duo_card (T-1019): option ids; its tags are read once the type is known
            Utf8JsonReader tagsAt = default;
            bool hasTags = false;
            bool? looking = null;
            int? page = null;        // duo_discover
            Utf8JsonReader dungeonsAt = default;   // queue_join (T-1021)
            bool hasDungeons = false;
            bool? voucher = null;
            string? riskMode = null;   // risk_toggle (T-1023)
            bool? riskOn = null;
            Utf8JsonReader stallAt = default;   // stall_open, stall_buy (T-1024)
            bool hasStall = false;
            int? channelNumber = null;   // channel_switch (T-1025)
            string? warId = null;   // war_signup, war_withdraw, war_join (T-1026)
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var key = reader.GetString();
                reader.Read();
                switch (key)
                {
                    case "type": type = String(ref reader); break;
                    case "quests":
                        questsAt = reader;
                        hasQuests = true;
                        reader.Skip();
                        break;
                    case "skills":
                        skillsAt = reader;
                        hasSkills = true;
                        reader.Skip();
                        break;
                    case "card": card = reader.TokenType == JsonTokenType.Number && reader.TryGetInt64(out var cd) ? cd : throw Bad(); break;
                    case "version": version = reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var v) ? v : throw Bad(); break;
                    case "name": name = String(ref reader); break;
                    case "content": content = String(ref reader); break;
                    case "resume": resume = String(ref reader); break;
                    case "session": session = String(ref reader); break;
                    case "character": character = String(ref reader); break;
                    case "seq": seq = reader.TokenType == JsonTokenType.Number && reader.TryGetInt64(out var s) ? s : throw Bad(); break;
                    case "target": target = reader.TokenType == JsonTokenType.Number && reader.TryGetInt64(out var t) ? t : throw Bad(); break;
                    case "cell": cell = Cell(ref reader); break;
                    case "entry": entry = reader.TokenType == JsonTokenType.Number && reader.TryGetInt64(out var en) ? en : throw Bad(); break;
                    case "slot": slot = String(ref reader); break;
                    case "skill": skill = String(ref reader); break;
                    case "job": job = String(ref reader); break;
                    case "stat": stat = String(ref reader); break;
                    case "quest": quest = String(ref reader); break;
                    case "battle": battle = String(ref reader); break;
                    case "support": support = reader.TokenType == JsonTokenType.Number && reader.TryGetInt64(out var sp) ? sp : throw Bad(); break;
                    case "heal_below": healBelow = reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var hb) ? hb : throw Bad(); break;
                    case "assist": assist = reader.TokenType is JsonTokenType.True or JsonTokenType.False ? reader.GetBoolean() : throw Bad(); break;
                    case "track": track = String(ref reader); break;
                    case "points": points = reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var pt) ? pt : throw Bad(); break;
                    case "voucher": voucher = reader.TokenType is JsonTokenType.True or JsonTokenType.False ? reader.GetBoolean() : throw Bad(); break;
                    case "item": itemId = String(ref reader); break;
                    case "outfit": outfit = String(ref reader); break;
                    case "hidden": hidden = reader.TokenType is JsonTokenType.True or JsonTokenType.False ? reader.GetBoolean() : throw Bad(); break;
                    case "accept": accept = reader.TokenType is JsonTokenType.True or JsonTokenType.False ? reader.GetBoolean() : throw Bad(); break;
                    case "amount": amount = reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var am) ? am : throw Bad(); break;
                    case "index": index = reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var ix) ? ix : throw Bad(); break;
                    case "level": level = reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var lv) ? lv : throw Bad(); break;
                    case "quantity": quantity = reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var q) ? q : throw Bad(); break;
                    case "channel": channel = String(ref reader); break;
                    case "to": to = String(ref reader); break;
                    case "text": text = String(ref reader); break;
                    case "line": line = reader.TokenType == JsonTokenType.Number && reader.TryGetInt64(out var ln) ? ln : throw Bad(); break;
                    case "currency": currency = reader.TokenType == JsonTokenType.Number && reader.TryGetInt64(out var cu) ? cu : throw Bad(); break;
                    case "emblem": emblem = String(ref reader); break;
                    case "member": member = reader.TokenType == JsonTokenType.Number && reader.TryGetInt64(out var mb) ? mb : throw Bad(); break;
                    case "rank": rank = reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var rk) ? rk : throw Bad(); break;
                    case "ranks":
                        ranksAt = reader;
                        hasRanks = true;
                        reader.Skip();
                        break;
                    case "playstyle": playstyle = String(ref reader); break;
                    case "shift": shift = String(ref reader); break;
                    case "voice": voice = String(ref reader); break;
                    case "tags":
                        tagsAt = reader;
                        hasTags = true;
                        reader.Skip();
                        break;
                    case "looking": looking = reader.TokenType is JsonTokenType.True or JsonTokenType.False ? reader.GetBoolean() : throw Bad(); break;
                    case "page": page = reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var pg) ? pg : throw Bad(); break;
                    case "dungeons":
                        dungeonsAt = reader;
                        hasDungeons = true;
                        reader.Skip();
                        break;
                    case "mode": riskMode = String(ref reader); break;
                    case "stall":
                        stallAt = reader;
                        hasStall = true;
                        reader.Skip();
                        break;
                    case "on": riskOn = reader.TokenType is JsonTokenType.True or JsonTokenType.False ? reader.GetBoolean() : throw Bad(); break;
                    case "number": channelNumber = reader.GetInt32(); break;
                    case "war": warId = String(ref reader); break;
                    default: reader.Skip(); break;
                }
            }
            if (reader.TokenType != JsonTokenType.EndObject || reader.Read()) return Fail<ClientMessage>(ByeReasons.Malformed);

            ClientMessage? message = type switch
            {
                // exactly one of name (the dev login), resume (a resume token), and session with character (an account's login)
                MessageTypes.Hello => version is { } ver && (session is null) == (character is null)
                                      && (name is null ? 0 : 1) + (resume is null ? 0 : 1) + (session is null ? 0 : 1) == 1
                    ? new HelloMessage(ver, name, content, resume, session, character) : null,
                MessageTypes.Move => cell is { } c ? new MoveMessage(c) : null,
                MessageTypes.Stop => new StopMessage(),
                MessageTypes.Attack => target is { } id ? new AttackMessage(id) : null,
                MessageTypes.StopAttack => new StopAttackMessage(),
                MessageTypes.Respawn => new RespawnMessage(),
                MessageTypes.Logout => new LogoutMessage(),
                MessageTypes.Ping => seq is { } n ? new PingMessage(n) : null,
                MessageTypes.PickUp => target is { } item ? new PickUpMessage(item) : null,
                MessageTypes.UseItem => entry is { } used ? new UseItemMessage(used) : null,
                MessageTypes.Equip => entry is { } worn ? new EquipMessage(worn, slot) : null,
                MessageTypes.Unequip => slot is { } off ? new UnequipMessage(off) : null,
                MessageTypes.DropItem => entry is { } dropped && quantity is { } count ? new DropItemMessage(dropped, count) : null,
                MessageTypes.InsertCard => entry is { } socketed && card is { } inserted ? new InsertCardMessage(socketed, inserted) : null,
                MessageTypes.Refine => entry is { } refined ? new RefineMessage(refined) : null,
                MessageTypes.UseSkill => skill is { } cast ? new UseSkillMessage(cast, level, target, cell) : null,
                MessageTypes.LearnSkill => skill is { } learned ? new LearnSkillMessage(learned) : null,
                MessageTypes.ChangeJob => job is { } changed ? new ChangeJobMessage(changed) : null,
                MessageTypes.RaiseStat => stat is { } raised ? new RaiseStatMessage(raised, amount ?? 1) : null,
                MessageTypes.Talk => target is { } npc ? new TalkMessage(npc) : null,
                MessageTypes.DialogueChoice => index is { } picked ? new DialogueChoiceMessage(picked) : null,
                MessageTypes.DialogueClose => new DialogueCloseMessage(),
                MessageTypes.AbandonQuest => quest is { } dropped ? new AbandonQuestMessage(dropped) : null,
                // T-1016: a milestone (points) or a voucher, never both and never neither
                MessageTypes.TrackClaim => track is { } claimed && (voucher == true ? points is null : points is not null)
                    ? new TrackClaimMessage(claimed, points ?? 0, voucher == true) : null,
                MessageTypes.ShopBuy => itemId is { } bought && quantity is { } units ? new ShopBuyMessage(bought, units) : null,
                MessageTypes.ShopSell => entry is { } sold && quantity is { } amountSold ? new ShopSellMessage(sold, amountSold) : null,
                // T-811: an auto-battle start (battle) needs no quests; T-1097: nor does a support start (support)
                MessageTypes.StartAutopilot => hasQuests || battle is not null || support is not null
                    ? new StartAutopilotMessage(hasQuests ? ReadStrings(ref questsAt) : [], hasSkills ? ReadLevels(ref skillsAt) : [], battle, support, healBelow, assist) : null,
                MessageTypes.StopAutopilot => new StopAutopilotMessage(),
                // exactly one of slot (with an outfit, or nothing) and hidden
                MessageTypes.SetOutfit => (slot is null) != (hidden is null) && (outfit is null || slot is not null) ? new SetOutfitMessage(slot, outfit, hidden) : null,
                // T-901: the shape only; the chat service decides about the channel, the name and the text
                MessageTypes.Chat => channel is { } said && text is { } words ? new ChatMessage(said, to, words) : null,
                MessageTypes.Block => name is { } blocked ? new BlockMessage(blocked) : null,
                MessageTypes.Unblock => name is { } unblocked ? new UnblockMessage(unblocked) : null,
                MessageTypes.Report => line is { } reported ? new ReportMessage(reported) : null,
                // T-902: exactly one of name and target; the party service decides the rest
                MessageTypes.PartyInvite => (name is null) != (target is null) ? new PartyInviteMessage(name, target) : null,
                MessageTypes.PartyAnswer => accept is { } yes ? new PartyAnswerMessage(yes) : null,
                MessageTypes.PartyLeave => new PartyLeaveMessage(),
                MessageTypes.PartyKick => target is { } kicked ? new PartyKickMessage(kicked) : null,
                MessageTypes.PartyLead => target is { } led ? new PartyLeadMessage(led) : null,
                // T-903: the shape only; the trade system decides the rest
                MessageTypes.TradeAsk => target is { } asked ? new TradeAskMessage(asked) : null,
                MessageTypes.TradeAnswer => accept is { } agreed ? new TradeAnswerMessage(agreed) : null,
                MessageTypes.TradeOffer => entry is { } offered && quantity is { } units2 ? new TradeOfferMessage(offered, units2) : null,
                MessageTypes.TradeCurrency => currency is { } coins ? new TradeCurrencyMessage(coins) : null,
                MessageTypes.TradeLock => new TradeLockMessage(),
                MessageTypes.TradeUnlock => new TradeUnlockMessage(),
                MessageTypes.TradeConfirm => version is { } seen ? new TradeConfirmMessage(seen) : null,
                MessageTypes.TradeCancel => new TradeCancelMessage(),
                // T-904: the shape only; the guild service and the database decide the rest
                MessageTypes.GuildFound => name is { } title && emblem is { } badge ? new GuildFoundMessage(title, badge) : null,
                MessageTypes.GuildInvite => (name is null) != (target is null) ? new GuildInviteMessage(name, target) : null,
                MessageTypes.GuildAnswer => accept is { } joins ? new GuildAnswerMessage(joins) : null,
                MessageTypes.GuildLeave => new GuildLeaveMessage(),
                MessageTypes.GuildKick => member is { } kickedMember ? new GuildKickMessage(kickedMember) : null,
                MessageTypes.GuildRank => member is { } ranked && rank is { } place ? new GuildRankMessage(ranked, place) : null,
                MessageTypes.GuildRanks => hasRanks ? new GuildRanksMessage(ReadGuildRanks(ref ranksAt)) : null,
                MessageTypes.GuildLead => member is { } newLeader ? new GuildLeadMessage(newLeader) : null,
                MessageTypes.GuildNotice => text is { } noticeText ? new GuildNoticeMessage(noticeText) : null,
                // T-905: the shape only (an entry with its quantity, or currency); the storage and the database decide the rest
                MessageTypes.GuildStorageOpen => new GuildStorageOpenMessage(),
                MessageTypes.GuildDeposit => entry is not null ? (quantity is { } deposited ? new GuildDepositMessage(entry, deposited, 0) : null)
                    : currency is { } paidIn ? new GuildDepositMessage(null, 0, paidIn) : null,
                MessageTypes.GuildWithdraw => entry is not null ? (quantity is { } withdrawn ? new GuildWithdrawMessage(entry, withdrawn, 0) : null)
                    : currency is { } takenOut ? new GuildWithdrawMessage(null, 0, takenOut) : null,
                // T-818: the same shape for personal storage; the open service, the storage and the database decide the rest
                MessageTypes.StorageDeposit => entry is not null ? (quantity is { } stored ? new StorageDepositMessage(entry, stored, 0) : null)
                    : currency is { } putIn ? new StorageDepositMessage(null, 0, putIn) : null,
                MessageTypes.StorageWithdraw => entry is not null ? (quantity is { } fetched ? new StorageWithdrawMessage(entry, fetched, 0) : null)
                    : currency is { } fetchedCoins ? new StorageWithdrawMessage(null, 0, fetchedCoins) : null,
                // T-1019: the shape only; the duo service and the tick decide the rest. A card field left out is "not said".
                MessageTypes.DuoCard => new DuoCardMessage(new DuoCardRecord(playstyle, shift, voice, hasTags ? ReadStrings(ref tagsAt) : [], looking ?? false)),
                MessageTypes.DuoDiscover => new DuoDiscoverMessage(page ?? 0),
                MessageTypes.DuoAsk => (name is null) != (target is null) ? new DuoAskMessage(name, target) : null,
                MessageTypes.DuoAnswer => accept is { } bonds ? new DuoAnswerMessage(bonds) : null,
                MessageTypes.DuoBreak => new DuoBreakMessage(),
                MessageTypes.DuoCheckIn => new DuoCheckInMessage(),
                MessageTypes.DuoTeleport => new DuoTeleportMessage(),
                MessageTypes.DuoRevive => new DuoReviveMessage(),
                // T-1021: the shape only; the queue service decides the rest
                MessageTypes.QueueJoin => new QueueJoinMessage(hasDungeons ? ReadStrings(ref dungeonsAt) : []),
                MessageTypes.QueueLeave => new QueueLeaveMessage(),
                MessageTypes.QueueAnswer => accept is { } confirms ? new QueueAnswerMessage(confirms) : null,
                MessageTypes.QueueLook => new QueueLookMessage(),
                MessageTypes.RiskToggle => riskMode is { Length: > 0 } toggled && riskOn is { } switched ? new RiskToggleMessage(toggled, switched) : null,   // T-1023
                MessageTypes.StallOpen => hasStall ? ReadStallOpen(ref stallAt) : null,   // T-1024
                MessageTypes.StallClose => new StallCloseMessage(),
                MessageTypes.StallView => target is { } stallOf ? new StallViewMessage(stallOf) : null,
                MessageTypes.StallBuy => hasStall ? ReadStallBuy(ref stallAt) : null,
                MessageTypes.ChannelList => new ChannelListMessage(),   // T-1025
                MessageTypes.ChannelSwitch => channelNumber is { } toChannel ? new ChannelSwitchMessage(toChannel) : null,
                MessageTypes.WarLook => new WarLookMessage(),   // T-1026
                MessageTypes.WarSignUp => warId is null ? null : new WarSignUpMessage(warId),
                MessageTypes.WarWithdraw => warId is null ? null : new WarWithdrawMessage(warId),
                MessageTypes.WarJoin => warId is null ? null : new WarJoinMessage(warId),
                MessageTypes.WarLeave => new WarLeaveMessage(),
                null => null,
                _ => throw new UnknownTypeException(),
            };
            return message is null ? Fail<ClientMessage>(ByeReasons.Malformed) : new ReadResult<ClientMessage>(message, null);
        }
        catch (UnknownTypeException)
        {
            return Fail<ClientMessage>(ByeReasons.UnknownType);
        }
        catch (JsonException)
        {
            return Fail<ClientMessage>(ByeReasons.Malformed);
        }
        catch (InvalidOperationException)
        {
            return Fail<ClientMessage>(ByeReasons.Malformed); // a token of the wrong kind for its field
        }
    }

    /// <summary>Writes a client message (what the client sends).</summary>
    public static void Write(IBufferWriter<byte> output, ClientMessage message)
    {
        using var w = new Utf8JsonWriter(output, WriterOptions);
        w.WriteStartObject();
        w.WriteString("type", message.Type);
        switch (message)
        {
            case HelloMessage hello:
                w.WriteNumber("version", hello.Version);
                if (hello.Name is not null) w.WriteString("name", hello.Name);
                if (hello.Resume is not null) w.WriteString("resume", hello.Resume);
                if (hello.Session is not null) w.WriteString("session", hello.Session);
                if (hello.Character is not null) w.WriteString("character", hello.Character);
                if (hello.Content is not null) w.WriteString("content", hello.Content);
                break;
            case MoveMessage move:
                WriteCell(w, "cell", move.Cell);
                break;
            case AttackMessage attack:
                w.WriteNumber("target", attack.Target);
                break;
            case PingMessage ping:
                w.WriteNumber("seq", ping.Seq);
                break;
            case PickUpMessage pick:
                w.WriteNumber("target", pick.Target);
                break;
            case UseItemMessage use:
                w.WriteNumber("entry", use.Entry);
                break;
            case EquipMessage equip:
                w.WriteNumber("entry", equip.Entry);
                if (equip.Slot is not null) w.WriteString("slot", equip.Slot);
                break;
            case UnequipMessage unequip:
                w.WriteString("slot", unequip.Slot);
                break;
            case DropItemMessage drop:
                w.WriteNumber("entry", drop.Entry);
                w.WriteNumber("quantity", drop.Quantity);
                break;
            case InsertCardMessage insert:
                w.WriteNumber("entry", insert.Entry);
                w.WriteNumber("card", insert.Card);
                break;
            case RefineMessage refine:
                w.WriteNumber("entry", refine.Entry);
                break;
            case UseSkillMessage use:
                w.WriteString("skill", use.Skill);
                if (use.Level is { } level) w.WriteNumber("level", level);
                if (use.Target is { } target) w.WriteNumber("target", target);
                if (use.Cell is { } cell) WriteCell(w, "cell", cell);
                break;
            case LearnSkillMessage learn:
                w.WriteString("skill", learn.Skill);
                break;
            case ChangeJobMessage change:
                w.WriteString("job", change.Job);
                break;
            case TalkMessage talk:
                w.WriteNumber("target", talk.Target);
                break;
            case DialogueChoiceMessage choice:
                w.WriteNumber("index", choice.Index);
                break;
            case RaiseStatMessage raise:
                w.WriteString("stat", raise.Stat);
                w.WriteNumber("amount", raise.Amount);
                break;
            case AbandonQuestMessage abandon:
                w.WriteString("quest", abandon.Quest);
                break;
            case RiskToggleMessage toggle:   // T-1023
                w.WriteString("mode", toggle.ModeId);
                w.WriteBoolean("on", toggle.On);
                break;
            case StallOpenMessage stallOpen:   // T-1024: a stall message's own data is under "stall", like the queue's and the risk mode's
                w.WriteStartObject("stall");
                w.WriteString("sign", stallOpen.Sign);
                w.WriteStartArray("items");
                foreach (var offer in stallOpen.Items)
                {
                    w.WriteStartArray();
                    w.WriteNumberValue(offer.Entry);
                    w.WriteNumberValue(offer.Quantity);
                    w.WriteNumberValue(offer.Price);
                    w.WriteEndArray();
                }
                w.WriteEndArray();
                w.WriteEndObject();
                break;
            case StallViewMessage stallView:
                w.WriteNumber("target", stallView.Target);
                break;
            case ChannelSwitchMessage channelSwitch:   // T-1025
                w.WriteNumber("number", channelSwitch.Channel);
                break;
            case WarSignUpMessage warSignUp:   // T-1026
                w.WriteString("war", warSignUp.War);
                break;
            case WarWithdrawMessage warWithdraw:
                w.WriteString("war", warWithdraw.War);
                break;
            case WarJoinMessage warJoin:
                w.WriteString("war", warJoin.War);
                break;
            case StallBuyMessage stallBuy:
                w.WriteStartObject("stall");
                w.WriteNumber("target", stallBuy.Target);
                w.WriteNumber("id", stallBuy.Stall);
                w.WriteNumber("entry", stallBuy.Entry);
                w.WriteNumber("quantity", stallBuy.Quantity);
                w.WriteEndObject();
                break;
            case TrackClaimMessage claim:   // T-1016
                w.WriteString("track", claim.Track);
                if (claim.Voucher) w.WriteBoolean("voucher", true);
                else w.WriteNumber("points", claim.Points);
                break;
            case ShopBuyMessage buy:
                w.WriteString("item", buy.Item);
                w.WriteNumber("quantity", buy.Quantity);
                break;
            case ShopSellMessage sell:
                w.WriteNumber("entry", sell.Entry);
                w.WriteNumber("quantity", sell.Quantity);
                break;
            case SetOutfitMessage set:
                if (set.Slot is not null) w.WriteString("slot", set.Slot);
                if (set.Outfit is not null) w.WriteString("outfit", set.Outfit);
                if (set.Hidden is { } hide) w.WriteBoolean("hidden", hide);
                break;
            case StartAutopilotMessage start:
                WriteStrings(w, "quests", start.Quests);
                WriteLevels(w, "skills", start.Skills);
                if (start.Battle is not null) w.WriteString("battle", start.Battle);
                if (start.Support is { } leader) w.WriteNumber("support", leader);
                if (start.HealBelow is { } share) w.WriteNumber("heal_below", share);
                if (start.Assist is { } assists) w.WriteBoolean("assist", assists);
                break;
            case ChatMessage chat:
                w.WriteString("channel", chat.Channel);
                if (chat.To is not null) w.WriteString("to", chat.To);
                w.WriteString("text", chat.Text);
                break;
            case BlockMessage block:
                w.WriteString("name", block.Name);
                break;
            case UnblockMessage unblock:
                w.WriteString("name", unblock.Name);
                break;
            case ReportMessage report:
                w.WriteNumber("line", report.Line);
                break;
            case PartyInviteMessage invite:
                if (invite.Name is not null) w.WriteString("name", invite.Name);
                if (invite.Target is { } invited) w.WriteNumber("target", invited);
                break;
            case PartyAnswerMessage answer:
                w.WriteBoolean("accept", answer.Accept);
                break;
            case PartyKickMessage kick:
                w.WriteNumber("target", kick.Target);
                break;
            case PartyLeadMessage lead:
                w.WriteNumber("target", lead.Target);
                break;
            case TradeAskMessage tradeAsk:
                w.WriteNumber("target", tradeAsk.Target);
                break;
            case TradeAnswerMessage tradeAnswer:
                w.WriteBoolean("accept", tradeAnswer.Accept);
                break;
            case TradeOfferMessage tradeOffer:
                w.WriteNumber("entry", tradeOffer.Entry);
                w.WriteNumber("quantity", tradeOffer.Quantity);
                break;
            case TradeCurrencyMessage tradeCurrency:
                w.WriteNumber("currency", tradeCurrency.Currency);
                break;
            case TradeConfirmMessage tradeConfirm:
                w.WriteNumber("version", tradeConfirm.Version);
                break;
            case GuildFoundMessage guildFound:
                w.WriteString("name", guildFound.Name);
                w.WriteString("emblem", guildFound.Emblem);
                break;
            case GuildInviteMessage guildInvite:
                if (guildInvite.Name is not null) w.WriteString("name", guildInvite.Name);
                if (guildInvite.Target is { } guildInvited) w.WriteNumber("target", guildInvited);
                break;
            case GuildAnswerMessage guildAnswer:
                w.WriteBoolean("accept", guildAnswer.Accept);
                break;
            case GuildKickMessage guildKick:
                w.WriteNumber("member", guildKick.Member);
                break;
            case GuildRankMessage guildRank:
                w.WriteNumber("member", guildRank.Member);
                w.WriteNumber("rank", guildRank.Rank);
                break;
            case GuildRanksMessage guildRanks:
                WriteGuildRanks(w, guildRanks.Ranks);
                break;
            case GuildLeadMessage guildLead:
                w.WriteNumber("member", guildLead.Member);
                break;
            case GuildNoticeMessage guildNotice:
                w.WriteString("text", guildNotice.Text);
                break;
            case GuildDepositMessage guildDeposit:
                WriteStorageMove(w, guildDeposit.Entry, guildDeposit.Quantity, guildDeposit.Currency);
                break;
            case GuildWithdrawMessage guildWithdraw:
                WriteStorageMove(w, guildWithdraw.Entry, guildWithdraw.Quantity, guildWithdraw.Currency);
                break;
            case StorageDepositMessage storageDeposit:   // T-818
                WriteStorageMove(w, storageDeposit.Entry, storageDeposit.Quantity, storageDeposit.Currency);
                break;
            case StorageWithdrawMessage storageWithdraw:
                WriteStorageMove(w, storageWithdraw.Entry, storageWithdraw.Quantity, storageWithdraw.Currency);
                break;
            case DuoCardMessage duoCard:   // T-1019
                WriteDuoCard(w, duoCard.Card, withLooking: true);
                break;
            case DuoDiscoverMessage duoDiscover:
                w.WriteNumber("page", duoDiscover.Page);
                break;
            case DuoAskMessage duoAsk:
                if (duoAsk.Name is not null) w.WriteString("name", duoAsk.Name);
                if (duoAsk.Target is { } duoAsked) w.WriteNumber("target", duoAsked);
                break;
            case DuoAnswerMessage duoAnswer:
                w.WriteBoolean("accept", duoAnswer.Accept);
                break;
            case QueueJoinMessage queueJoin:   // T-1021
                if (queueJoin.Dungeons.Count > 0)
                {
                    w.WriteStartArray("dungeons");
                    foreach (var dungeon in queueJoin.Dungeons) w.WriteStringValue(dungeon);
                    w.WriteEndArray();
                }
                break;
            case QueueAnswerMessage queueAnswer:
                w.WriteBoolean("accept", queueAnswer.Accept);
                break;
        }
        w.WriteEndObject();
    }

    // ---- server → client ----

    /// <summary>Writes a server message.</summary>
    public static void Write(IBufferWriter<byte> output, ServerMessage message)
    {
        using var w = new Utf8JsonWriter(output, WriterOptions);
        w.WriteStartObject();
        w.WriteString("type", message.Type);
        switch (message)
        {
            case WelcomeMessage welcome:
                w.WriteNumber("version", welcome.Version);
                w.WriteNumber("id", welcome.Id);
                w.WriteString("map", welcome.MapId);
                w.WriteNumber("tick_rate", welcome.TickRate);
                if (welcome.Content is not null) w.WriteString("content", welcome.Content);
                if (welcome.Token is not null) w.WriteString("token", welcome.Token);
                break;
            case SnapshotMessage snapshot:
                w.WriteNumber("tick", snapshot.Tick);
                w.WriteString("map", snapshot.MapId);
                w.WriteNumber("id", snapshot.Id);
                w.WriteStartArray("entities");
                foreach (var e in snapshot.Entities) WriteRecord(w, e);
                w.WriteEndArray();
                if (snapshot.Vitals is { } own) WriteVitals(w, own.Hp, own.MaxHp, own.Sp, own.MaxSp);
                if (snapshot.Zones is { Count: > 0 } shownZones)   // T-1081
                {
                    w.WriteStartArray(ZonesKey);
                    foreach (var z in shownZones) WriteZone(w, z.Id, z.Cell, z.Radius, z.Friend, z.Ms, z.ArmMs, z.Vfx);
                    w.WriteEndArray();
                }
                break;
            case DeltaMessage delta:
                w.WriteNumber("tick", delta.Tick);
                if (delta.Appeared.Count > 0)
                {
                    w.WriteStartArray("appeared");
                    foreach (var e in delta.Appeared) WriteRecord(w, e);
                    w.WriteEndArray();
                }
                if (delta.Changed.Count > 0)
                {
                    w.WriteStartArray("changed");
                    foreach (var c in delta.Changed) WriteChange(w, c.Id, c.Fields, c.Cell, c.Facing, c.Next, c.Speed, c.DisplayKey, c.Hp, c.Dead, c.Mine, c.Weapon, c.Worn, c.Statuses, c.Outfit, c.Stall, c.Phase);
                    w.WriteEndArray();
                }
                if (delta.Disappeared.Count > 0)
                {
                    w.WriteStartArray("disappeared");
                    foreach (var id in delta.Disappeared) w.WriteNumberValue(id);
                    w.WriteEndArray();
                }
                if (delta.Hits is { Count: > 0 } hits)
                {
                    w.WriteStartArray("hits");
                    foreach (var h in hits) WriteHit(w, h.Attacker, h.Target, h.Amount, h.Result, h.Skill);
                    w.WriteEndArray();
                }
                if (delta.Casts is { Count: > 0 } casts)
                {
                    w.WriteStartArray("casts");
                    foreach (var c in casts) WriteCast(w, c.Caster, c.Skill, c.Ms);
                    w.WriteEndArray();
                }
                if (delta.CastEnds is { Count: > 0 } ends)
                {
                    w.WriteStartArray("cast_ends");
                    foreach (var c in ends) WriteCastEnd(w, c.Caster, c.Skill, c.Result);
                    w.WriteEndArray();
                }
                if (delta.Vitals is { } vitals) WriteVitals(w, vitals.Hp, vitals.MaxHp, vitals.Sp, vitals.MaxSp);
                if (delta.Zones is { Count: > 0 } zones)   // T-1081
                {
                    w.WriteStartArray(ZonesKey);
                    foreach (var z in zones) WriteZone(w, z.Id, z.Cell, z.Radius, z.Friend, z.Ms, z.ArmMs, z.Vfx);
                    w.WriteEndArray();
                }
                if (delta.ZonesGone is { Count: > 0 } zonesGone)
                {
                    w.WriteStartArray(ZonesGoneKey);
                    foreach (var zoneId in zonesGone) w.WriteNumberValue(zoneId);
                    w.WriteEndArray();
                }
                if (delta.Uses is { Count: > 0 } uses)   // T-1092
                {
                    w.WriteStartArray(UsesKey);
                    foreach (var u in uses) WriteUse(w, u.Caster, u.Skill, u.Target, u.Cell);
                    w.WriteEndArray();
                }
                break;
            case SkillsMessage skills:
                w.WriteString("job", skills.Job);
                w.WriteNumber("points", skills.Points);
                WriteLevels(w, "levels", skills.Levels);
                w.WriteStartArray("cooldowns");
                foreach (var c in skills.Cooldowns)
                {
                    w.WriteStartArray();
                    w.WriteStringValue(c.Skill);
                    w.WriteNumberValue(c.Ms);
                    w.WriteEndArray();
                }
                w.WriteEndArray();
                w.WriteStartArray("jobs");
                foreach (var j in skills.Jobs) w.WriteStringValue(j);
                w.WriteEndArray();
                break;
            case StatsMessage stats:
                w.WriteNumber("points", stats.Points);
                w.WriteStartArray("stats");
                foreach (var s in stats.Stats)
                {
                    w.WriteStartArray();
                    w.WriteStringValue(s.Stat);
                    w.WriteNumberValue(s.Value);
                    w.WriteNumberValue(s.NextCost);
                    w.WriteEndArray();
                }
                w.WriteEndArray();
                w.WriteStartArray("derived");
                foreach (var d in stats.Derived)
                {
                    w.WriteStartArray();
                    w.WriteStringValue(d.Stat);
                    w.WriteNumberValue(d.Value);
                    w.WriteEndArray();
                }
                w.WriteEndArray();
                break;
            case CooldownMessage cooldown:
                w.WriteString("skill", cooldown.Skill);
                w.WriteNumber("ms", cooldown.Ms);
                break;
            case RejectedMessage rejected:
                w.WriteString("intent", rejected.Intent);
                w.WriteString("reason", rejected.Reason);
                if (rejected.Cell is { } cell) WriteCell(w, "cell", cell);
                if (rejected.Target is { } target) w.WriteNumber("target", target);
                if (rejected.Entry is { } entry) w.WriteNumber("entry", entry);
                if (rejected.Slot is not null) w.WriteString("slot", rejected.Slot);
                if (rejected.Skill is not null) w.WriteString("skill", rejected.Skill);
                if (rejected.Stat is not null) w.WriteString("stat", rejected.Stat);
                if (rejected.Quest is not null) w.WriteString("quest", rejected.Quest);
                if (rejected.Item is not null) w.WriteString("item", rejected.Item);
                break;
            case AttackStoppedMessage stopped:
                w.WriteNumber("target", stopped.Target);
                w.WriteString("reason", stopped.Reason);
                break;
            case ExpMessage exp:
                w.WriteNumber("base_level", exp.BaseLevel);
                w.WriteNumber("base_exp", exp.BaseExp);
                w.WriteNumber("base_next", exp.BaseNext);
                w.WriteNumber("job_level", exp.JobLevel);
                w.WriteNumber("job_exp", exp.JobExp);
                w.WriteNumber("job_next", exp.JobNext);
                break;
            case LevelUpMessage level:
                if (level.BaseLevel is { } baseLevel) w.WriteNumber("base_level", baseLevel);
                if (level.JobLevel is { } jobLevel) w.WriteNumber("job_level", jobLevel);
                break;
            case YouDiedMessage died:
                if (died.Killer is { } killer) w.WriteNumber("killer", killer);
                break;
            case RespawnedMessage respawned:
                w.WriteString("map", respawned.MapId);
                WriteCell(w, "cell", respawned.Cell);
                w.WriteNumber("hp", respawned.Hp);
                break;
            case InventoryMessage inventory:
                w.WriteNumber("rev", inventory.Rev);
                w.WriteNumber("slots", inventory.Slots);
                w.WriteNumber("weight", inventory.Weight);
                w.WriteNumber("weight_limit", inventory.WeightLimit);
                w.WriteString("load", inventory.Load);
                w.WriteNumber("currency", inventory.Currency);
                w.WriteStartArray("entries");
                foreach (var e in inventory.Entries) WriteEntry(w, e);
                w.WriteEndArray();
                break;
            case InventoryChangedMessage change:
                w.WriteNumber("rev", change.Rev);
                w.WriteString("cause", change.Cause);
                if (change.Item is not null) w.WriteString("item", change.Item);
                w.WriteNumber("weight", change.Weight);
                w.WriteNumber("weight_limit", change.WeightLimit);
                w.WriteString("load", change.Load);
                w.WriteNumber("currency", change.Currency);
                if (change.Entries.Count > 0)
                {
                    w.WriteStartArray("entries");
                    foreach (var e in change.Entries) WriteEntry(w, e);
                    w.WriteEndArray();
                }
                if (change.Removed.Count > 0)
                {
                    w.WriteStartArray("removed");
                    foreach (var id in change.Removed) w.WriteNumberValue(id);
                    w.WriteEndArray();
                }
                break;
            case RefineResultMessage refined:
                w.WriteNumber("entry", refined.Entry);
                w.WriteString("item", refined.Item);
                w.WriteString("result", refined.Result);
                w.WriteNumber("refine", refined.Refine);
                break;
            case DialogueMessage dialogue:
                w.WriteNumber("npc", dialogue.Npc);
                w.WriteString("speaker", dialogue.Speaker);
                if (dialogue.Portrait is not null) w.WriteString("portrait", dialogue.Portrait);
                w.WriteString("text", dialogue.Text);
                w.WriteStartArray("choices");
                foreach (var c in dialogue.Choices)
                {
                    w.WriteStartObject();
                    w.WriteNumber("index", c.Index);
                    w.WriteString("text", c.Text);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                if (dialogue.Choices.Count == 0) w.WriteBoolean("more", dialogue.More);
                if (dialogue.WaitMs > 0) w.WriteNumber("wait_ms", dialogue.WaitMs);   // T-1017: the node's wait that is left
                break;
            case DialogueEndedMessage ended:
                w.WriteString("reason", ended.Reason);
                break;
            case ServiceOpenedMessage opened:
                w.WriteString("service", opened.Service);
                w.WriteNumber("npc", opened.Npc);
                break;
            case ShopMessage shop:
                w.WriteNumber("npc", shop.Npc);
                w.WriteString("shop", shop.Shop);
                w.WriteNumber("max_quantity", shop.MaxQuantity);
                WriteStock(w, "stock", shop.Stock);
                WriteStock(w, "sell", shop.Sell);
                break;
            case QuestLogMessage log:
                w.WriteStartArray("active");
                foreach (var e in log.Active) WriteQuestEntry(w, e);
                w.WriteEndArray();
                WriteStrings(w, "completed", log.Completed);
                WriteStrings(w, "offer", log.Offer);
                WriteStrings(w, "turn_in", log.TurnIn);
                break;
            case QuestMessage quest:
                w.WriteString("change", quest.Change);
                w.WriteString("quest", quest.Quest);
                if (quest.Entry is { } state)
                {
                    w.WritePropertyName("state");
                    WriteQuestEntry(w, state);
                }
                break;
            case AutopilotMessage autopilot:
                w.WriteString("mode", autopilot.Mode);
                if (autopilot.Quest is not null) w.WriteString("quest", autopilot.Quest);
                if (autopilot.Doing is not null) w.WriteString("doing", autopilot.Doing);
                if (autopilot.Reason is not null) w.WriteString("reason", autopilot.Reason);
                break;
            case WardrobeMessage wardrobe:
                WriteStrings(w, "owned", wardrobe.Owned);
                WriteOutfit(w, "chosen", wardrobe.Chosen);
                if (wardrobe.Hidden) w.WriteBoolean("hidden", true);
                break;
            case PongMessage pong:
                w.WriteNumber("seq", pong.Seq);
                break;
            case ContentChangedMessage changed:   // T-801
                w.WriteString("content", changed.Content);
                break;
            case PremiumBalanceMessage premium:   // T-1053
                w.WriteNumber("balance", premium.Balance);
                break;
            case TrackMessage tracks:   // T-1016
                if (tracks.Now > 0) w.WriteNumber("now", tracks.Now);
                w.WriteStartArray("tracks");
                foreach (var t in tracks.Tracks)
                {
                    w.WriteStartObject();
                    w.WriteString("id", t.Id);
                    w.WriteString("name", t.Name);
                    w.WriteString("points_name", t.PointsName);
                    w.WriteNumber("points", t.Points);
                    w.WriteNumber("max", t.Max);
                    if (t.ResetsAt is { } resetsAt) w.WriteNumber("resets_at", resetsAt);
                    w.WriteStartArray("entries");
                    foreach (var e in t.Entries)
                    {
                        w.WriteStartObject();
                        w.WriteString("quest", e.Quest);
                        w.WriteNumber("points", e.Points);
                        if (e.Done) w.WriteBoolean("done", true);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                    w.WriteStartArray("milestones");
                    foreach (var m in t.Milestones)
                    {
                        w.WriteStartObject();
                        w.WriteNumber("points", m.Points);
                        if (m.Name is not null) w.WriteString("name", m.Name);
                        if (m.Claimed) w.WriteBoolean("claimed", true);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                    if (t.VoucherName is not null)
                    {
                        w.WriteString("voucher_name", t.VoucherName);
                        w.WriteNumber("vouchers", t.Vouchers);
                    }
                    if (t.Missed is { } missed) w.WriteNumber("missed", missed);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                break;
            case EventsMessage live:   // T-1015
                if (live.Now > 0) w.WriteNumber("now", live.Now);
                w.WriteStartArray("events");
                foreach (var e in live.Events)
                {
                    w.WriteStartObject();
                    w.WriteString("id", e.Id);
                    w.WriteString("name", e.Name);
                    if (e.Text is not null) w.WriteString("text", e.Text);
                    if (e.EndsAt is { } endsAt) w.WriteNumber("ends_at", endsAt);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                break;
            case AnnouncementMessage announcement:
                w.WriteString("kind", announcement.Kind);
                if (announcement.Text is { } said) w.WriteString("text", said);
                if (announcement.InSeconds is { } inSeconds) w.WriteNumber("in", inSeconds);
                break;
            case ChatLineMessage chatLine:
                w.WriteNumber("line", chatLine.Line);
                w.WriteString("channel", chatLine.Channel);
                w.WriteNumber("from", chatLine.From);
                w.WriteString("name", chatLine.Name);
                if (chatLine.To is not null) w.WriteString("to", chatLine.To);
                w.WriteString("text", chatLine.Text);
                break;
            case ChatRefusedMessage chatRefused:
                w.WriteString("intent", chatRefused.Intent);
                w.WriteString("reason", chatRefused.Reason);
                if (chatRefused.RetryAfterSeconds is { } wait) w.WriteNumber("retry_after", wait);
                if (chatRefused.Channel is not null) w.WriteString("channel", chatRefused.Channel);
                if (chatRefused.To is not null) w.WriteString("to", chatRefused.To);
                if (chatRefused.Line is { } refusedLine) w.WriteNumber("line", refusedLine);
                break;
            case ChatStateMessage chatState:
                w.WriteNumber("max_length", chatState.MaxLength);
                WriteStrings(w, "blocked", chatState.Blocked);
                break;
            case ChatReportedMessage reported:
                w.WriteNumber("line", reported.Line);
                break;
            case PartyMessage party:
                if (party.Party is { } partyId) w.WriteNumber("party", partyId);
                if (party.Party is not null) w.WriteNumber("leader", party.Leader);
                w.WriteStartArray("members");
                foreach (var member in party.Members)
                {
                    w.WriteStartObject();
                    w.WriteNumber("id", member.Id);
                    w.WriteString("name", member.Name);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                break;
            case PartyMembersMessage members:
                w.WriteStartArray("status");
                foreach (var m in members.Status)
                {
                    w.WriteStartObject();
                    w.WriteNumber("id", m.Id);
                    if (m.Away) w.WriteBoolean("away", true);
                    else
                    {
                        w.WriteNumber("hp", m.Hp);
                        w.WriteNumber("sp", m.Sp);
                        if (m.Map is not null) w.WriteString("map", m.Map);
                        if (m.Cell is { } at) WriteCell(w, "cell", at);
                        if (m.Dead) w.WriteBoolean("dead", true);
                    }
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                break;
            case PartyInvitedMessage invited:
                w.WriteNumber("from", invited.From);
                w.WriteString("name", invited.Name);
                w.WriteNumber("expires_in", invited.ExpiresInSeconds);
                break;
            case PartyNoticeMessage notice:
                w.WriteString("notice", notice.Notice);
                if (notice.Name is not null) w.WriteString("name", notice.Name);
                break;
            case PartyRefusedMessage partyRefused:
                w.WriteString("intent", partyRefused.Intent);
                w.WriteString("reason", partyRefused.Reason);
                if (partyRefused.RetryAfterSeconds is { } partyWait) w.WriteNumber("retry_after", partyWait);
                if (partyRefused.Name is not null) w.WriteString("name", partyRefused.Name);
                break;
            case TradeAskedMessage tradeAsked:
                w.WriteNumber("from", tradeAsked.From);
                w.WriteString("name", tradeAsked.Name);
                w.WriteNumber("expires_in", tradeAsked.ExpiresInSeconds);
                break;
            case TradeMessage trade:
                w.WriteNumber("partner", trade.Partner);
                w.WriteString("name", trade.Name);
                w.WriteNumber("version", trade.Version);
                WriteTradeSide(w, "mine", trade.Mine);
                WriteTradeSide(w, "theirs", trade.Theirs);
                break;
            case TradeNoticeMessage tradeNotice:
                w.WriteString("notice", tradeNotice.Notice);
                if (tradeNotice.Name is not null) w.WriteString("name", tradeNotice.Name);
                break;
            case TradeClosedMessage tradeClosed:
                w.WriteString("reason", tradeClosed.Reason);
                if (tradeClosed.Name is not null) w.WriteString("name", tradeClosed.Name);
                if (tradeClosed.Own) w.WriteBoolean("own", true);
                break;
            case TradeRefusedMessage tradeRefused:
                w.WriteString("intent", tradeRefused.Intent);
                w.WriteString("reason", tradeRefused.Reason);
                if (tradeRefused.RetryAfterSeconds is { } tradeWait) w.WriteNumber("retry_after", tradeWait);
                break;
            case GuildMessage guild:
                if (guild.Guild is { } guildId)
                {
                    w.WriteStartObject("guild");
                    w.WriteNumber("id", guildId);
                    w.WriteString("name", guild.Name);
                    w.WriteString("emblem", guild.Emblem);
                    w.WriteString("notice", guild.Notice);
                    w.WriteNumber("own", guild.Own);
                    WriteGuildRanks(w, guild.Ranks);
                    w.WriteStartArray("members");
                    foreach (var m in guild.Members)
                    {
                        w.WriteStartObject();
                        w.WriteNumber("member", m.Member);
                        w.WriteString("name", m.Name);
                        w.WriteNumber("rank", m.Rank);
                        w.WriteNumber("level", m.Level);
                        if (m.Online) w.WriteBoolean("online", true);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                    w.WriteEndObject();
                }
                break;
            case GuildInvitedMessage guildInvited:
                w.WriteString("name", guildInvited.Name);
                w.WriteString("title", guildInvited.Title);
                w.WriteString("emblem", guildInvited.Emblem);
                w.WriteNumber("expires_in", guildInvited.ExpiresInSeconds);
                break;
            case GuildNewsMessage guildNews:
                w.WriteString("news", guildNews.News);
                if (guildNews.Name is not null) w.WriteString("name", guildNews.Name);
                break;
            case GuildRefusedMessage guildRefused:
                w.WriteString("intent", guildRefused.Intent);
                w.WriteString("reason", guildRefused.Reason);
                if (guildRefused.RetryAfterSeconds is { } guildWait) w.WriteNumber("retry_after", guildWait);
                if (guildRefused.Name is not null) w.WriteString("name", guildRefused.Name);
                break;
            case DuoProfileMessage duoProfile:   // T-1019: every duo message's own data is under "duo", so its keys never meet another message's
                w.WriteStartObject("duo");
                WriteDuoOptions(w, "playstyles", duoProfile.Playstyles);
                WriteDuoOptions(w, "shifts", duoProfile.Shifts);
                WriteDuoOptions(w, "voices", duoProfile.Voices);
                WriteDuoOptions(w, "tags", duoProfile.Tags);
                w.WriteNumber("max_tags", duoProfile.MaxTags);
                w.WriteStartObject("card");
                WriteDuoCard(w, duoProfile.Card, withLooking: true);
                w.WriteEndObject();
                w.WriteEndObject();
                break;
            case DuoMessage duo:
                w.WriteStartObject("duo");
                if (duo.Partner is { } duoPartner)
                {
                    w.WriteStartObject("partner");
                    w.WriteString("name", duoPartner.Name);
                    if (duoPartner.Id is { } partnerId) w.WriteNumber("id", partnerId);
                    if (duoPartner.Online) w.WriteBoolean("online", true);
                    if (duoPartner.Map is not null) w.WriteString("map", duoPartner.Map);
                    if (duoPartner.Dead) w.WriteBoolean("dead", true);
                    w.WriteEndObject();
                    w.WriteNumber("affinity", duo.Affinity);
                    w.WriteNumber("level", duo.Level);
                    if (duo.LevelName is not null) w.WriteString("level_name", duo.LevelName);
                    w.WriteNumber("level_at", duo.LevelAt);
                    if (duo.NextAt is { } nextAt) w.WriteNumber("next_at", nextAt);
                    w.WriteNumber("today", duo.Today);
                    if (duo.CheckedIn) w.WriteBoolean("checked_in", true);
                }
                w.WriteNumber("cap", duo.Cap);
                w.WriteStartArray("unlocks");
                foreach (var unlock in duo.Unlocks)
                {
                    w.WriteStartObject();
                    w.WriteString("kind", unlock.Kind);
                    w.WriteString("name", unlock.Name);
                    w.WriteNumber("level", unlock.Level);
                    if (unlock.Unlocked) w.WriteBoolean("unlocked", true);
                    if (unlock.CooldownMs > 0) w.WriteNumber("cooldown_ms", unlock.CooldownMs);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                if (duo.RebondMs > 0) w.WriteNumber("rebond_ms", duo.RebondMs);
                w.WriteEndObject();
                break;
            case DuoListMessage duoList:
                w.WriteStartObject("duo");
                w.WriteNumber("page", duoList.Page);
                if (duoList.More) w.WriteBoolean("more", true);
                w.WriteStartArray("entries");
                foreach (var listed in duoList.Entries)
                {
                    w.WriteStartObject();
                    w.WriteNumber("id", listed.Id);
                    w.WriteString("name", listed.Name);
                    WriteDuoCard(w, listed.Card, withLooking: false);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
                break;
            case DuoAskedMessage duoAskedBy:
                w.WriteNumber("from", duoAskedBy.From);
                w.WriteString("name", duoAskedBy.Name);
                w.WriteNumber("expires_in", duoAskedBy.ExpiresInSeconds);
                break;
            case DuoNoticeMessage duoNotice:
                w.WriteString("notice", duoNotice.Notice);
                if (duoNotice.Name is not null) w.WriteString("name", duoNotice.Name);
                break;
            case DuoRefusedMessage duoRefused:
                w.WriteString("intent", duoRefused.Intent);
                w.WriteString("reason", duoRefused.Reason);
                if (duoRefused.RetryAfterSeconds is { } duoWait) w.WriteNumber("retry_after", duoWait);
                if (duoRefused.Name is not null) w.WriteString("name", duoRefused.Name);
                break;
            case WarMessage war:   // T-1026: under "war", like the queue's
                w.WriteStartObject("war");
                if (war.Guild is not null) w.WriteString("guild", war.Guild);
                if (war.Leader) w.WriteBoolean("leader", true);
                w.WriteStartArray("wars");
                foreach (var one in war.Wars)
                {
                    w.WriteStartObject();
                    w.WriteString("id", one.Id);
                    w.WriteString("name", one.Name);
                    w.WriteString("description", one.Description);
                    w.WriteString("map", one.MapName);
                    w.WriteString("phase", one.Phase);
                    if (one.Seconds > 0) w.WriteNumber("seconds", one.Seconds);
                    w.WriteNumber("team_size", one.TeamSize);
                    w.WriteNumber("guilds", one.Guilds);
                    if (one.SignedUp) w.WriteBoolean("signed_up", true);
                    if (one.Match is { } ourMatch)
                    {
                        w.WriteStartObject("match");
                        w.WriteString("opponent", ourMatch.Opponent);
                        w.WriteNumber("team", ourMatch.Team);
                        w.WriteNumber("own", ourMatch.Own);
                        w.WriteNumber("other", ourMatch.Other);
                        if (ourMatch.Inside) w.WriteBoolean("inside", true);
                        if (ourMatch.Over) w.WriteBoolean("over", true);
                        w.WriteEndObject();
                    }
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
                break;
            case WarMatchMessage warMatch:
                w.WriteStartObject("war");
                w.WriteString("id", warMatch.War);
                w.WriteNumber("team", warMatch.Team);
                w.WriteStartArray("score");
                w.WriteNumberValue(warMatch.First);
                w.WriteNumberValue(warMatch.Second);
                w.WriteEndArray();
                w.WriteNumber("target", warMatch.Target);
                w.WriteNumber("seconds", warMatch.Seconds);
                w.WriteStartArray("points");
                foreach (var point in warMatch.Points)
                {
                    w.WriteStartObject();
                    w.WriteNumber("n", point.Number);
                    w.WriteNumber("holder", point.Holder);
                    if (point.Contested) w.WriteBoolean("contested", true);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                if (warMatch.Fighters is { } fighters)
                {
                    w.WriteStartArray("fighters");
                    foreach (var fighter in fighters)
                    {
                        w.WriteStartObject();
                        w.WriteNumber("e", fighter.Entity);
                        w.WriteNumber("t", fighter.Team);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                }
                w.WriteEndObject();
                break;
            case WarResultMessage warResult:
                w.WriteStartObject("war");
                w.WriteString("id", warResult.War);
                w.WriteString("outcome", warResult.Outcome);
                w.WriteNumber("team", warResult.Team);
                w.WriteStartArray("score");
                w.WriteNumberValue(warResult.First);
                w.WriteNumberValue(warResult.Second);
                w.WriteEndArray();
                w.WriteString("reward", warResult.Reward);
                if (warResult.Currency > 0) w.WriteNumber("currency", warResult.Currency);
                if (warResult.Items.Count > 0)
                {
                    w.WriteStartArray("items");
                    foreach (var item in warResult.Items)
                    {
                        w.WriteStartObject();
                        w.WriteString("item", item.ItemId);
                        w.WriteNumber("count", item.Count);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                }
                w.WriteEndObject();
                break;
            case WarNoticeMessage warNotice:
                w.WriteString("notice", warNotice.Notice);
                if (warNotice.War is not null) w.WriteString("war", warNotice.War);
                if (warNotice.Name is not null) w.WriteString("name", warNotice.Name);
                break;
            case WarRefusedMessage warRefused:
                w.WriteString("intent", warRefused.Intent);
                w.WriteString("reason", warRefused.Reason);
                if (warRefused.RetryAfterSeconds is { } warWait) w.WriteNumber("retry_after", warWait);
                break;
            case ChannelsMessage channels:   // T-1025: under "channels", like the queue's
                w.WriteStartObject("channels");
                w.WriteString("map", channels.MapId);
                w.WriteNumber("current", channels.Current);
                w.WriteNumber("capacity", channels.Capacity);
                if (channels.CooldownSeconds > 0) w.WriteNumber("cooldown", channels.CooldownSeconds);
                w.WriteStartArray("list");
                foreach (var channel in channels.Channels)
                {
                    w.WriteStartObject();
                    w.WriteNumber("n", channel.Number);
                    w.WriteNumber("players", channel.Players);
                    if (channel.Party > 0) w.WriteNumber("party", channel.Party);
                    if (channel.Duo) w.WriteBoolean("duo", true);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
                break;
            case RiskMessage risk:   // T-1023: under "risk", like the queue's
                w.WriteStartObject("risk");
                if (risk.On is not null) w.WriteString("on", risk.On);
                if (risk.CooldownMs > 0) w.WriteNumber("cooldown_ms", risk.CooldownMs);
                w.WriteNumber("slots", risk.PouchSlots);
                if (risk.Notice is not null) w.WriteString("notice", risk.Notice);
                if (risk.Reason is not null) w.WriteString("reason", risk.Reason);
                w.WriteStartArray("modes");
                foreach (var mode in risk.Modes)
                {
                    w.WriteStartObject();
                    w.WriteString("id", mode.Id);
                    w.WriteString("name", mode.Name);
                    w.WriteString("text", mode.Description);
                    w.WriteString("risk", mode.RiskText);
                    w.WriteString("pouch", mode.PouchName);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteStartArray("pouch");
                foreach (var stack in risk.Pouch)
                {
                    w.WriteStartObject();
                    w.WriteString("item", stack.ItemId);
                    w.WriteNumber("quantity", stack.Quantity);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
                break;
            case StallMessage stall:   // T-1024: under "stall"
                w.WriteStartObject("stall");
                w.WriteBoolean("open", stall.Open);
                if (stall.Stall != 0) w.WriteNumber("id", stall.Stall);
                if (stall.Sign is not null) w.WriteString("sign", stall.Sign);
                w.WriteNumber("proceeds", stall.Proceeds);
                if (stall.Notice is not null) w.WriteString("notice", stall.Notice);
                if (stall.Reason is not null) w.WriteString("reason", stall.Reason);
                if (stall.Amount != 0) w.WriteNumber("amount", stall.Amount);
                w.WriteStartObject("rules");
                w.WriteNumber("min_level", stall.Rules.MinLevel);
                w.WriteNumber("max_listings", stall.Rules.MaxListings);
                w.WriteNumber("max_price", stall.Rules.MaxPrice);
                w.WriteNumber("max_value", stall.Rules.MaxValue);
                w.WriteNumber("fee", stall.Rules.Fee);
                w.WriteNumber("tax_percent", stall.Rules.TaxPercent);
                w.WriteNumber("offline_seconds", stall.Rules.OfflineSeconds);
                w.WriteEndObject();
                WriteStallItems(w, stall.Items);
                w.WriteEndObject();
                break;
            case StallShownMessage shown:   // T-1024
                w.WriteStartObject("stall");
                w.WriteNumber("target", shown.Target);
                w.WriteString("name", shown.Name);
                w.WriteNumber("id", shown.Stall);
                w.WriteString("sign", shown.Sign);
                w.WriteBoolean("open", shown.Open);
                WriteStallItems(w, shown.Items);
                w.WriteEndObject();
                break;
            case QueueMessage queue:   // T-1021: a queue message's own data is under "queue", so its keys never meet another message's
                w.WriteStartObject("queue");
                w.WriteString("state", queue.State);
                if (queue.Role is not null) w.WriteString("role", queue.Role);
                if (queue.WaitedSeconds > 0) w.WriteNumber("waited", queue.WaitedSeconds);
                w.WriteStartArray("dungeons");
                foreach (var dungeon in queue.Dungeons)
                {
                    w.WriteStartObject();
                    w.WriteString("id", dungeon.Id);
                    w.WriteString("name", dungeon.Name);
                    w.WriteStartArray("needs");
                    foreach (var need in dungeon.Needs)
                    {
                        w.WriteStartObject();
                        w.WriteString("role", need.Role);
                        w.WriteNumber("count", need.Count);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                    w.WriteNumber("min", dungeon.MinLevel);
                    if (dungeon.MaxLevel > 0) w.WriteNumber("max", dungeon.MaxLevel);
                    if (dungeon.Short.Count > 0)
                    {
                        w.WriteStartArray("short");
                        foreach (var role in dungeon.Short) w.WriteStringValue(role);
                        w.WriteEndArray();
                    }
                    if (dungeon.Queued) w.WriteBoolean("queued", true);
                    if (dungeon.Closed is not null) w.WriteString("closed", dungeon.Closed);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                WriteQueueBonus(w, "offer", queue.Offer);
                WriteQueueBonus(w, "bonus", queue.Bonus);
                w.WriteEndObject();
                break;
            case QueueMatchMessage queueMatch:
                w.WriteStartObject("queue");
                w.WriteString("id", queueMatch.Id);
                w.WriteString("name", queueMatch.Name);
                w.WriteNumber("expires_in", queueMatch.ExpiresInSeconds);
                w.WriteNumber("size", queueMatch.Size);
                if (queueMatch.Bonus) w.WriteBoolean("bonus", true);
                w.WriteEndObject();
                break;
            case QueueNoticeMessage queueNotice:
                w.WriteString("notice", queueNotice.Notice);
                if (queueNotice.Name is not null) w.WriteString("name", queueNotice.Name);
                break;
            case QueueRefusedMessage queueRefused:
                w.WriteString("intent", queueRefused.Intent);
                w.WriteString("reason", queueRefused.Reason);
                if (queueRefused.RetryAfterSeconds is { } queueWait) w.WriteNumber("retry_after", queueWait);
                if (queueRefused.Name is not null) w.WriteString("name", queueRefused.Name);
                break;
            case StorageMessage storage:   // T-818
                w.WriteNumber("size", storage.Size);
                w.WriteNumber("currency", storage.Currency);
                w.WriteStartArray("entries");
                foreach (var e in storage.Entries) WriteEntry(w, e);
                w.WriteEndArray();
                break;
            case GuildStorageMessage guildStorage:
                w.WriteNumber("size", guildStorage.Size);
                w.WriteNumber("currency", guildStorage.Currency);
                w.WriteStartArray("entries");
                foreach (var e in guildStorage.Entries) WriteEntry(w, e);
                w.WriteEndArray();
                if (guildStorage.Log is { } storageLog)
                {
                    w.WriteStartArray("log");
                    foreach (var l in storageLog)
                    {
                        w.WriteStartObject();
                        w.WriteNumber("at", l.At);
                        w.WriteString("name", l.Name);
                        w.WriteString("move", l.Move);
                        if (l.Item is not null) w.WriteString("item", l.Item);
                        if (l.Entry is { } logEntry) w.WriteNumber("entry", logEntry);
                        if (l.Quantity != 0) w.WriteNumber("quantity", l.Quantity);
                        if (l.Currency != 0) w.WriteNumber("currency", l.Currency);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                }
                break;
            case GuildTagsMessage guildTags:
                w.WriteStartArray("tags");
                foreach (var tag in guildTags.Tags)
                {
                    w.WriteStartObject();
                    w.WriteNumber("entity", tag.Entity);
                    w.WriteString("emblem", tag.Emblem);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                break;
            case ByeMessage bye:
                w.WriteString("reason", bye.Reason);
                if (bye.RetryAfterSeconds is { } retry) w.WriteNumber("retry_after", retry);
                break;
        }
        w.WriteEndObject();
    }

    /// <summary>One side of a <c>trade</c> message (T-903): its entries (cards and refine only when it has them), currency, and the flags only when true.</summary>
    private static void WriteTradeSide(Utf8JsonWriter w, string name, TradeSideRecord side)
    {
        w.WriteStartObject(name);
        w.WriteStartArray("items");
        foreach (var item in side.Items)
        {
            w.WriteStartObject();
            w.WriteNumber("entry", item.Entry);
            w.WriteString("item", item.Item);
            w.WriteNumber("quantity", item.Quantity);
            if (item.Cards is { Count: > 0 } cards) WriteStrings(w, "cards", cards);
            if (item.Refine > 0) w.WriteNumber("refine", item.Refine);
            if (!string.IsNullOrEmpty(item.Crafter)) w.WriteString(CrafterField, item.Crafter);   // T-1022
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteNumber("currency", side.Currency);
        if (side.Locked) w.WriteBoolean("locked", true);
        if (side.Confirmed) w.WriteBoolean("confirmed", true);
        w.WriteEndObject();
    }

    /// <summary>Reads one side of a <c>trade</c> message (T-903).</summary>
    private static TradeSideRecord ReadTradeSide(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartObject) throw Bad();
        var items = new List<TradeItemRecord>();
        long currency = 0;
        bool locked = false, confirmed = false;
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var key = reader.GetString();
            reader.Read();
            switch (key)
            {
                case "items":
                    if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
                    while (reader.Read() && reader.TokenType == JsonTokenType.StartObject)
                    {
                        long entry = 0;
                        string? item = null;
                        int quantity = 0, refine = 0;
                        string? crafter = null;
                        List<string>? cards = null;
                        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                        {
                            var field = reader.GetString();
                            reader.Read();
                            switch (field)
                            {
                                case "entry": entry = reader.GetInt64(); break;
                                case "item": item = String(ref reader); break;
                                case "quantity": quantity = reader.GetInt32(); break;
                                case "refine": refine = reader.GetInt32(); break;
                                case "cards": cards = ReadStrings(ref reader); break;
                                case CrafterField: crafter = String(ref reader); break;
                                default: reader.Skip(); break;
                            }
                        }
                        items.Add(new TradeItemRecord(entry, item ?? throw Bad(), quantity, cards, refine, crafter));
                    }
                    break;
                case "currency": currency = reader.GetInt64(); break;
                case "locked": locked = reader.GetBoolean(); break;
                case "confirmed": confirmed = reader.GetBoolean(); break;
                default: reader.Skip(); break;
            }
        }
        return new TradeSideRecord(items, currency, locked, confirmed);
    }

    /// <summary>A server message as a new byte array.</summary>
    public static byte[] ToBytes(ServerMessage message)
    {
        var buffer = new ArrayBufferWriter<byte>(128);
        Write(buffer, message);
        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>
    /// The close frame's reason for <paramref name="bye"/>: the reason, then <c>retry_after</c> after a space when it has one (<c>banned 3600</c>, T-806). A client may lose the
    /// <c>bye</c> packet that came with the close frame (Godot's WebSocketPeer drops it), so the frame carries everything the bye says.
    /// </summary>
    public static string CloseReasonOf(ByeMessage bye) =>
        bye.RetryAfterSeconds is { } retry ? bye.Reason + " " + retry.ToString(System.Globalization.CultureInfo.InvariantCulture) : bye.Reason;

    /// <summary>The <c>bye</c> a close frame's reason stands for (<see cref="CloseReasonOf"/>), or null when it is none.</summary>
    public static ByeMessage? ByeFromCloseReason(string? closeReason)
    {
        if (closeReason is null) return null;
        var space = closeReason.IndexOf(' ');
        var reason = space < 0 ? closeReason : closeReason.Substring(0, space);
        if (!ByeReasons.All.Contains(reason)) return null;
        if (space < 0) return new ByeMessage(reason);
        return long.TryParse(closeReason.Substring(space + 1), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var retry) && retry > 0
            ? new ByeMessage(reason, retry) : new ByeMessage(reason);
    }

    /// <summary>A client message as a new byte array.</summary>
    public static byte[] ToBytes(ClientMessage message)
    {
        var buffer = new ArrayBufferWriter<byte>(64);
        Write(buffer, message);
        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>Reads a server message (what the client receives). Error: <see cref="ByeReasons.Malformed"/> or <see cref="ByeReasons.UnknownType"/>.</summary>
    public static ReadResult<ServerMessage> ReadServer(ReadOnlySpan<byte> utf8)
    {
        try
        {
            var reader = new Utf8JsonReader(utf8);
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return Fail<ServerMessage>(ByeReasons.Malformed);
            string? type = null, map = null, intent = null, reason = null, content = null, token = null, slot = null, cause = null, item = null, load = null, result = null, skill = null, job = null;
            long tick = 0, id = 0, seq = 0, baseExp = 0, baseNext = 0, jobExp = 0, jobNext = 0, rev = 0;
            long? target = null, killer = null, entry = null;
            int version = 0, tickRate = 0, hp = 0, slots = 0, weight = 0, weightLimit = 0, refine = 0;
            List<InventoryEntryRecord>? inventoryEntries = null;
            List<long>? removed = null;
            int? baseLevel = null, jobLevel = null;
            GridCell? cell = null;
            VitalsRecord? vitals = null;
            var entities = new List<EntityRecord>();
            var changed = new List<ChangeRecord>();
            var gone = new List<long>();
            List<HitRecord>? hits = null;
            List<CastRecord>? casts = null;
            List<CastEndRecord>? castEnds = null;
            List<ZoneRecord>? zoneRecords = null;   // T-1081
            List<long>? zonesGone = null;
            List<UseRecord>? uses = null;   // T-1092
            List<(string, int)>? levels = null, cooldowns = null, derived = null;
            List<StatRecord>? statRows = null;
            string? stat = null;
            List<string>? jobs = null;
            int points = 0, ms = 0;
            string? speaker = null, portrait = null, text = null, service = null;
            long? npc = null;
            bool more = false;
            int waitMs = 0;   // T-1017
            List<DialogueChoiceRecord>? choices = null;
            List<ActiveEventRecord>? liveEvents = null;   // T-1015
            List<TrackRecord>? trackRecords = null;       // T-1016
            long liveNow = 0;
            string? quest = null, change = null, mode = null, doing = null;
            long currency = 0;
            string? shopId = null;
            int maxQuantity = 0;
            List<ShopStockRecord>? shopStock = null, shopSell = null;
            List<QuestEntryRecord>? questsActive = null;
            QuestEntryRecord? questState = null;
            List<string>? completed = null, offer = null, turnIn = null, owned = null;
            List<ShownOutfit>? chosen = null;
            bool hidden = false;
            string? kind = null;
            long? inSeconds = null, retryAfter = null;
            string? channel = null, name = null, to = null;   // chat (T-901)
            long? line = null, from = null;
            long? premiumBalance = null;   // T-1053
            int maxLength = 0;
            List<string>? blocked = null;
            long? partyId = null, leader = null, expiresIn = null;   // party (T-902)
            string? notice = null;
            List<PartyMemberRecord>? partyMembers = null;
            List<PartyMemberStatusRecord>? partyStatus = null;
            GuildMessage? guildState = null;   // guilds (T-904)
            string? title = null, emblem = null, news = null;
            List<GuildTagRecord>? tags = null;
            int storageSize = 0;   // guild storage (T-905)
            List<GuildStorageLogRecord>? storageLog = null;
            long? partner = null;   // trade (T-903)
            TradeSideRecord? mine = null, theirs = null;
            bool own = false;
            Utf8JsonReader duoAt = default;   // duo (T-1019): where its object begins; it is read once the type is known
            bool hasDuo = false;
            Utf8JsonReader queueAt = default;   // queue (T-1021): the same
            bool hasQueue = false;
            Utf8JsonReader riskAt = default;   // risk (T-1023): the same
            bool hasRisk = false;
            Utf8JsonReader channelsAt = default;   // channels (T-1025): the same
            bool hasChannels = false;
            Utf8JsonReader warAt = default;   // war, war_match, war_result: an object; war_notice: the war's id (T-1026)
            bool hasWar = false;
            Utf8JsonReader stallAt = default;   // stall, stall_shown (T-1024)
            bool hasStall = false;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var key = reader.GetString();
                reader.Read();
                switch (key)
                {
                    case "type": type = String(ref reader); break;
                    case "duo":
                        duoAt = reader;
                        hasDuo = true;
                        reader.Skip();
                        break;
                    case "queue":
                        queueAt = reader;
                        hasQueue = true;
                        reader.Skip();
                        break;
                    case "risk":
                        riskAt = reader;
                        hasRisk = true;
                        reader.Skip();
                        break;
                    case "channels":
                        channelsAt = reader;
                        hasChannels = true;
                        reader.Skip();
                        break;
                    case "war":
                        warAt = reader;
                        hasWar = true;
                        reader.Skip();
                        break;
                    case "stall":
                        stallAt = reader;
                        hasStall = true;
                        reader.Skip();
                        break;
                    case "version": version = reader.GetInt32(); break;
                    case "id": id = reader.GetInt64(); break;
                    case "map": map = String(ref reader); break;
                    case "tick_rate": tickRate = reader.GetInt32(); break;
                    case "content": content = String(ref reader); break;
                    case "balance": premiumBalance = reader.GetInt64(); break;   // T-1053
                    case "token": token = String(ref reader); break;
                    case "tick": tick = reader.GetInt64(); break;
                    case "seq": seq = reader.GetInt64(); break;
                    case "intent": intent = String(ref reader); break;
                    case "reason": reason = String(ref reader); break;
                    case "cell": cell = Cell(ref reader); break;
                    case "entities":
                    case "appeared":
                        ReadArray(ref reader, entities);
                        break;
                    case "changed": ReadChanges(ref reader, changed); break;
                    case "disappeared":
                        if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
                        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray) gone.Add(reader.GetInt64());
                        break;
                    case "hits": hits = ReadHits(ref reader); break;
                    case "casts": casts = ReadCasts(ref reader); break;
                    case "cast_ends": castEnds = ReadCastEnds(ref reader); break;
                    case ZonesKey: zoneRecords = ReadZones(ref reader); break;
                    case UsesKey: uses = ReadUses(ref reader); break;   // T-1092
                    case ZonesGoneKey:
                        if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
                        zonesGone = new List<long>();
                        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray) zonesGone.Add(reader.GetInt64());
                        break;
                    case "skill": skill = String(ref reader); break;
                    case "job": job = String(ref reader); break;
                    case "points": points = reader.GetInt32(); break;
                    case "ms": ms = reader.GetInt32(); break;
                    case "npc": npc = reader.GetInt64(); break;
                    case "speaker": speaker = String(ref reader); break;
                    case "portrait": portrait = String(ref reader); break;
                    case "text": text = String(ref reader); break;
                    case "service": service = String(ref reader); break;
                    case "more": more = reader.GetBoolean(); break;
                    case "wait_ms": waitMs = reader.GetInt32(); break;
                    case "choices": choices = ReadChoices(ref reader); break;
                    case "levels": levels = ReadPairs(ref reader); break;
                    case "cooldowns": cooldowns = ReadPairs(ref reader); break;
                    case "jobs": jobs = ReadStrings(ref reader); break;
                    case "stat": stat = String(ref reader); break;
                    case "stats": statRows = ReadStatRows(ref reader); break;
                    case "derived": derived = ReadPairs(ref reader); break;
                    case "vitals": vitals = ReadVitals(ref reader); break;
                    case "target": target = reader.GetInt64(); break;
                    case "killer": killer = reader.GetInt64(); break;
                    case "hp": hp = reader.GetInt32(); break;
                    case "base_level": baseLevel = reader.GetInt32(); break;
                    case "base_exp": baseExp = reader.GetInt64(); break;
                    case "base_next": baseNext = reader.GetInt64(); break;
                    case "job_level": jobLevel = reader.GetInt32(); break;
                    case "job_exp": jobExp = reader.GetInt64(); break;
                    case "job_next": jobNext = reader.GetInt64(); break;
                    case "entry": entry = reader.GetInt64(); break;
                    case "slot": slot = String(ref reader); break;
                    case "rev": rev = reader.GetInt64(); break;
                    case "slots": slots = reader.GetInt32(); break;
                    case "weight": weight = reader.GetInt32(); break;
                    case "weight_limit": weightLimit = reader.GetInt32(); break;
                    case "load": load = String(ref reader); break;
                    case "cause": cause = String(ref reader); break;
                    case "item": item = String(ref reader); break;
                    case "entries": inventoryEntries = ReadEntries(ref reader); break;
                    case "result": result = String(ref reader); break;
                    case "refine": refine = reader.GetInt32(); break;
                    case "currency": currency = reader.GetInt64(); break;
                    case "shop": shopId = String(ref reader); break;
                    case "max_quantity": maxQuantity = reader.GetInt32(); break;
                    case "stock": shopStock = ReadStock(ref reader); break;
                    case "sell": shopSell = ReadStock(ref reader); break;
                    case "quest": quest = String(ref reader); break;
                    case "change": change = String(ref reader); break;
                    case "mode": mode = String(ref reader); break;
                    case "doing": doing = String(ref reader); break;
                    case "state": questState = ReadQuestEntry(ref reader); break;
                    case "events": liveEvents = ReadActiveEvents(ref reader); break;
                    case "tracks": trackRecords = ReadTracks(ref reader); break;
                    case "now": liveNow = reader.TokenType == JsonTokenType.Number ? reader.GetInt64() : throw Bad(); break;
                    case "active":
                        if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
                        questsActive = new List<QuestEntryRecord>();
                        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray) questsActive.Add(ReadQuestEntry(ref reader));
                        break;
                    case "completed": completed = ReadStrings(ref reader); break;
                    case "offer": offer = ReadStrings(ref reader); break;
                    case "turn_in": turnIn = ReadStrings(ref reader); break;
                    case "owned": owned = ReadStrings(ref reader); break;
                    case "chosen": chosen = ReadOutfit(ref reader); break;
                    case "kind": kind = String(ref reader); break;
                    case "in": inSeconds = reader.GetInt64(); break;
                    case "retry_after": retryAfter = reader.GetInt64(); break;
                    case "channel": channel = String(ref reader); break;
                    case "name": name = String(ref reader); break;
                    case "to": to = String(ref reader); break;
                    case "line": line = reader.GetInt64(); break;
                    case "from": from = reader.GetInt64(); break;
                    case "max_length": maxLength = reader.GetInt32(); break;
                    case "blocked": blocked = ReadStrings(ref reader); break;
                    case "party": partyId = reader.GetInt64(); break;
                    case "leader": leader = reader.GetInt64(); break;
                    case "expires_in": expiresIn = reader.GetInt64(); break;
                    case "notice": notice = String(ref reader); break;
                    case "members": partyMembers = ReadPartyMembers(ref reader); break;
                    case "status": partyStatus = ReadPartyStatus(ref reader); break;
                    case "partner": partner = reader.GetInt64(); break;
                    case "guild": guildState = ReadGuild(ref reader); break;
                    case "title": title = String(ref reader); break;
                    case "emblem": emblem = String(ref reader); break;
                    case "news": news = String(ref reader); break;
                    case "tags": tags = ReadGuildTags(ref reader); break;
                    case "size": storageSize = reader.GetInt32(); break;
                    case "log": storageLog = ReadStorageLog(ref reader); break;
                    case "mine": mine = ReadTradeSide(ref reader); break;
                    case "theirs": theirs = ReadTradeSide(ref reader); break;
                    case "own": own = reader.GetBoolean(); break;
                    case "hidden": hidden = reader.GetBoolean(); break;
                    case "removed":
                        if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
                        removed = new List<long>();
                        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray) removed.Add(reader.GetInt64());
                        break;
                    default: reader.Skip(); break;
                }
            }
            ServerMessage? message = type switch
            {
                MessageTypes.Welcome => map is null ? null : new WelcomeMessage(version, id, map, tickRate, content, token),
                MessageTypes.Snapshot => map is null ? null : new SnapshotMessage(tick, map, id, entities, vitals, zoneRecords),
                MessageTypes.Delta => new DeltaMessage(tick, entities, changed, gone, hits, vitals, casts, castEnds, zoneRecords, zonesGone, uses),
                MessageTypes.Rejected => intent is null || reason is null ? null : new RejectedMessage(intent, reason, cell, target, entry, slot, skill, stat, quest, item),
                MessageTypes.AttackStopped => target is null || reason is null ? null : new AttackStoppedMessage(target.Value, reason),
                MessageTypes.Exp => baseLevel is null || jobLevel is null ? null : new ExpMessage(baseLevel.Value, baseExp, baseNext, jobLevel.Value, jobExp, jobNext),
                MessageTypes.LevelUp => (baseLevel is null) == (jobLevel is null) ? null : new LevelUpMessage(baseLevel, jobLevel),
                MessageTypes.YouDied => new YouDiedMessage(killer),
                MessageTypes.Respawned => map is null || cell is null ? null : new RespawnedMessage(map, cell.Value, hp),
                MessageTypes.Inventory => load is null ? null
                    : new InventoryMessage(rev, slots, weight, weightLimit, load, (IReadOnlyList<InventoryEntryRecord>?)inventoryEntries ?? Array.Empty<InventoryEntryRecord>(), currency),
                MessageTypes.InventoryChanged => load is null || cause is null ? null
                    : new InventoryChangedMessage(rev, cause, item, weight, weightLimit, load,
                        (IReadOnlyList<InventoryEntryRecord>?)inventoryEntries ?? Array.Empty<InventoryEntryRecord>(), (IReadOnlyList<long>?)removed ?? Array.Empty<long>(), currency),
                MessageTypes.RefineResult => entry is null || item is null || result is null ? null : new RefineResultMessage(entry.Value, item, result, refine),
                MessageTypes.Skills => job is null ? null
                    : new SkillsMessage(job, points, (levels ?? []).ConvertAll(l => new SkillLevelRecord(l.Item1, l.Item2)),
                        (cooldowns ?? []).ConvertAll(c => new SkillCooldownRecord(c.Item1, c.Item2)), (IReadOnlyList<string>?)jobs ?? Array.Empty<string>()),
                MessageTypes.Stats => new StatsMessage(points, statRows ?? [], (derived ?? []).ConvertAll(d => new DerivedRecord(d.Item1, d.Item2))),
                MessageTypes.Cooldown => skill is null ? null : new CooldownMessage(skill, ms),
                MessageTypes.Dialogue => npc is null || speaker is null || text is null ? null : new DialogueMessage(npc.Value, speaker, portrait, text, (IReadOnlyList<DialogueChoiceRecord>?)choices ?? Array.Empty<DialogueChoiceRecord>(), more, waitMs),
                MessageTypes.DialogueEnded => reason is null ? null : new DialogueEndedMessage(reason),
                MessageTypes.ServiceOpened => service is null || npc is null ? null : new ServiceOpenedMessage(service, npc.Value),
                MessageTypes.Shop => npc is null || shopId is null ? null : new ShopMessage(npc.Value, shopId, maxQuantity, (IReadOnlyList<ShopStockRecord>?)shopStock ?? Array.Empty<ShopStockRecord>(),
                    (IReadOnlyList<ShopStockRecord>?)shopSell ?? Array.Empty<ShopStockRecord>()),
                MessageTypes.QuestLog => new QuestLogMessage((IReadOnlyList<QuestEntryRecord>?)questsActive ?? Array.Empty<QuestEntryRecord>(),
                    (IReadOnlyList<string>?)completed ?? Array.Empty<string>(), (IReadOnlyList<string>?)offer ?? Array.Empty<string>(), (IReadOnlyList<string>?)turnIn ?? Array.Empty<string>()),
                MessageTypes.Quest => change is null || quest is null ? null : new QuestMessage(change, quest, questState),
                MessageTypes.Autopilot => mode is null ? null : new AutopilotMessage(mode, quest, doing, reason),
                MessageTypes.Wardrobe => new WardrobeMessage((IReadOnlyList<string>?)owned ?? Array.Empty<string>(), (IReadOnlyList<ShownOutfit>?)chosen ?? Array.Empty<ShownOutfit>(), hidden),
                MessageTypes.Pong => new PongMessage(seq),
                MessageTypes.Announcement => kind is null ? null : new AnnouncementMessage(kind, text, inSeconds),
                MessageTypes.Events => liveEvents is null ? null : new EventsMessage(liveEvents, liveNow),   // T-1015
                MessageTypes.Track => trackRecords is null ? null : new TrackMessage(trackRecords, liveNow),   // T-1016
                MessageTypes.ContentChanged => content is null ? null : new ContentChangedMessage(content),   // T-801
                MessageTypes.PremiumBalance => premiumBalance is null ? null : new PremiumBalanceMessage(premiumBalance.Value),   // T-1053
                MessageTypes.ChatLine => line is null || channel is null || from is null || name is null || text is null ? null
                    : new ChatLineMessage(line.Value, channel, from.Value, name, text, to),
                MessageTypes.ChatRefused => intent is null || reason is null ? null : new ChatRefusedMessage(intent, reason, retryAfter, channel, to, line),
                MessageTypes.ChatState => new ChatStateMessage(maxLength, (IReadOnlyList<string>?)blocked ?? Array.Empty<string>()),
                MessageTypes.ChatReported => line is null ? null : new ChatReportedMessage(line.Value),
                MessageTypes.Party => new PartyMessage(partyId, leader ?? 0, (IReadOnlyList<PartyMemberRecord>?)partyMembers ?? Array.Empty<PartyMemberRecord>()),
                MessageTypes.PartyMembers => new PartyMembersMessage((IReadOnlyList<PartyMemberStatusRecord>?)partyStatus ?? Array.Empty<PartyMemberStatusRecord>()),
                MessageTypes.PartyInvited => from is null || name is null || expiresIn is null ? null : new PartyInvitedMessage(from.Value, name, expiresIn.Value),
                MessageTypes.PartyNotice => notice is null ? null : new PartyNoticeMessage(notice, name),
                MessageTypes.PartyRefused => intent is null || reason is null ? null : new PartyRefusedMessage(intent, reason, retryAfter, name),
                MessageTypes.TradeAsked => from is null || name is null || expiresIn is null ? null : new TradeAskedMessage(from.Value, name, expiresIn.Value),
                MessageTypes.Trade => partner is null || name is null || mine is null || theirs is null ? null : new TradeMessage(partner.Value, name, version, mine, theirs),
                MessageTypes.TradeNotice => notice is null ? null : new TradeNoticeMessage(notice, name),
                MessageTypes.TradeClosed => reason is null ? null : new TradeClosedMessage(reason, name, own),
                MessageTypes.TradeRefused => intent is null || reason is null ? null : new TradeRefusedMessage(intent, reason, retryAfter),
                MessageTypes.Guild => guildState ?? GuildMessage.None,
                MessageTypes.GuildInvited => name is null || title is null || emblem is null || expiresIn is null ? null : new GuildInvitedMessage(name, title, emblem, expiresIn.Value),
                MessageTypes.GuildNews => news is null ? null : new GuildNewsMessage(news, name),
                MessageTypes.GuildRefused => intent is null || reason is null ? null : new GuildRefusedMessage(intent, reason, retryAfter, name),
                MessageTypes.GuildTags => new GuildTagsMessage((IReadOnlyList<GuildTagRecord>?)tags ?? Array.Empty<GuildTagRecord>()),
                MessageTypes.GuildStorage => new GuildStorageMessage(storageSize, currency, (IReadOnlyList<InventoryEntryRecord>?)inventoryEntries ?? Array.Empty<InventoryEntryRecord>(), storageLog),
                MessageTypes.Storage => new StorageMessage(storageSize, currency, (IReadOnlyList<InventoryEntryRecord>?)inventoryEntries ?? Array.Empty<InventoryEntryRecord>()),
                MessageTypes.DuoProfile => hasDuo ? ReadDuoProfile(ref duoAt) : null,
                MessageTypes.Duo => hasDuo ? ReadDuo(ref duoAt) : null,
                MessageTypes.DuoList => hasDuo ? ReadDuoList(ref duoAt) : null,
                MessageTypes.DuoAsked => from is null || name is null || expiresIn is null ? null : new DuoAskedMessage(from.Value, name, expiresIn.Value),
                MessageTypes.DuoNotice => notice is null ? null : new DuoNoticeMessage(notice, name),
                MessageTypes.DuoRefused => intent is null || reason is null ? null : new DuoRefusedMessage(intent, reason, retryAfter, name),
                MessageTypes.Queue => hasQueue ? ReadQueue(ref queueAt) : null,
                MessageTypes.Risk => hasRisk ? ReadRisk(ref riskAt) : null,
                MessageTypes.Channels => hasChannels ? ReadChannels(ref channelsAt) : null,
                MessageTypes.War => hasWar ? ReadWar(ref warAt) : null,   // T-1026
                MessageTypes.WarMatch => hasWar ? ReadWarMatch(ref warAt) : null,
                MessageTypes.WarResult => hasWar ? ReadWarResult(ref warAt) : null,
                MessageTypes.WarNotice => notice is null ? null : new WarNoticeMessage(notice, hasWar ? String(ref warAt) : null, name),
                MessageTypes.WarRefused => intent is null || reason is null ? null : new WarRefusedMessage(intent, reason, retryAfter),
                MessageTypes.Stall => hasStall ? ReadStall(ref stallAt, own: true) : null,
                MessageTypes.StallShown => hasStall ? ReadStall(ref stallAt, own: false) : null,
                MessageTypes.QueueMatch => hasQueue ? ReadQueueMatch(ref queueAt) : null,
                MessageTypes.QueueNotice => notice is null ? null : new QueueNoticeMessage(notice, name),
                MessageTypes.QueueRefused => intent is null || reason is null ? null : new QueueRefusedMessage(intent, reason, retryAfter, name),
                MessageTypes.Bye => reason is null ? null : new ByeMessage(reason, retryAfter),
                null => null,
                _ => throw new UnknownTypeException(),
            };
            return message is null ? Fail<ServerMessage>(ByeReasons.Malformed) : new ReadResult<ServerMessage>(message, null);
        }
        catch (UnknownTypeException)
        {
            return Fail<ServerMessage>(ByeReasons.UnknownType);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
        {
            return Fail<ServerMessage>(ByeReasons.Malformed);
        }
    }

    // ---- shared pieces (also used by ViewMessageWriter) ----

    private static void WriteRecord(Utf8JsonWriter w, EntityRecord e) =>
        WriteRecord(w, e.Id, e.Kind, e.DisplayKey, e.Cell, e.Facing, e.Next, e.Speed, e.Hp, e.Dead, e.Quantity, e.Mine, e.Weapon, e.Worn, e.Statuses, e.Appearance, e.Outfit, e.Stall, e.Phase);

    internal static void WriteRecord(Utf8JsonWriter w, long id, string kind, string? displayKey, GridCell cell, string facing, GridCell? next, double speed,
        double? hp, bool dead, int quantity, bool? mine, string? weapon = null, IReadOnlyList<string>? worn = null, IReadOnlyList<StatusRecord>? statuses = null, AppearanceRecord? appearance = null,
        IReadOnlyList<ShownOutfit>? outfit = null, string? stall = null, int phase = 0)
    {
        w.WriteStartObject();
        w.WriteNumber("id", id);
        w.WriteString("kind", kind);
        if (displayKey is not null) w.WriteString("display_key", displayKey);
        WriteCell(w, "cell", cell);
        w.WriteString("facing", facing);
        if (next is { } n) WriteCell(w, "next", n);
        if (speed != 0) w.WriteNumber("speed", Round(speed));
        if (hp is { } fraction) w.WriteNumber("hp", Round(fraction));
        if (dead) w.WriteBoolean("dead", true);
        if (quantity != 0) w.WriteNumber("quantity", quantity);
        if (mine is { } m) w.WriteBoolean("mine", m);
        if (weapon is not null) w.WriteString("weapon", weapon);
        if (worn is { Count: > 0 }) WriteStrings(w, "worn", worn);
        if (statuses is { Count: > 0 }) WriteStatuses(w, statuses);
        if (appearance is not null) WriteAppearance(w, "appearance", appearance);
        if (outfit is { Count: > 0 }) WriteOutfit(w, "outfit", outfit);
        if (stall is not null) w.WriteString("stall", stall);   // T-1024
        if (phase > 0) w.WriteNumber("phase", phase);   // T-1046
        w.WriteEndObject();
    }

    /// <summary><c>"appearance":{"gender":..,"skin":..,"face":..,"hair":..,"hair_color":..}</c> (T-705): ids only. Also the shape in the account endpoints.</summary>
    internal static void WriteAppearance(Utf8JsonWriter w, string name, AppearanceRecord appearance)
    {
        w.WriteStartObject(name);
        w.WriteString("gender", appearance.Gender);
        w.WriteString("skin", appearance.Skin);
        w.WriteString("face", appearance.Face);
        w.WriteString("hair", appearance.Hair);
        w.WriteString("hair_color", appearance.HairColor);
        w.WriteEndObject();
    }

    /// <summary>Reads an appearance object; null when it is not one, or lacks a part (the client then draws the defaults).</summary>
    private static AppearanceRecord? ReadAppearance(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            reader.Skip();
            return null;
        }
        string? gender = null, skin = null, face = null, hair = null, hairColor = null;
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var name = reader.GetString();
            reader.Read();
            switch (name)
            {
                case "gender": gender = reader.TokenType == JsonTokenType.String ? reader.GetString() : null; break;
                case "skin": skin = reader.TokenType == JsonTokenType.String ? reader.GetString() : null; break;
                case "face": face = reader.TokenType == JsonTokenType.String ? reader.GetString() : null; break;
                case "hair": hair = reader.TokenType == JsonTokenType.String ? reader.GetString() : null; break;
                case "hair_color": hairColor = reader.TokenType == JsonTokenType.String ? reader.GetString() : null; break;
                default: reader.Skip(); break;
            }
        }
        return gender is null || skin is null || face is null || hair is null || hairColor is null ? null : new AppearanceRecord(gender, skin, face, hair, hairColor);
    }

    /// <summary><c>"outfit":{"head":"outfit.x","body":"outfit.y"}</c> (T-708): ids by slot; <c>{}</c> when none shows.</summary>
    internal static void WriteOutfit(Utf8JsonWriter w, string name, IReadOnlyList<ShownOutfit> outfit)
    {
        w.WriteStartObject(name);
        for (var i = 0; i < outfit.Count; i++) w.WriteString(outfit[i].Slot, outfit[i].Outfit);
        w.WriteEndObject();
    }

    /// <summary><c>"members":[{"id":42,"name":"Ada"},...]</c> (T-902).</summary>
    private static List<PartyMemberRecord> ReadPartyMembers(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
        var list = new List<PartyMemberRecord>();
        while (reader.Read() && reader.TokenType == JsonTokenType.StartObject)
        {
            long? id = null;
            string? name = null;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var key = reader.GetString();
                reader.Read();
                switch (key)
                {
                    case "id": id = reader.GetInt64(); break;
                    case "name": name = String(ref reader); break;
                    default: reader.Skip(); break;
                }
            }
            if (id is null || name is null) throw Bad();
            list.Add(new PartyMemberRecord(id.Value, name));
        }
        return list;
    }

    /// <summary><c>"status":[{"id":43,"hp":80,"sp":100,"map":..,"cell":[x,y],"dead":true,"away":true},...]</c> (T-902).</summary>
    private static List<PartyMemberStatusRecord> ReadPartyStatus(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
        var list = new List<PartyMemberStatusRecord>();
        while (reader.Read() && reader.TokenType == JsonTokenType.StartObject)
        {
            long? id = null;
            int hp = 0, sp = 0;
            string? map = null;
            GridCell? cell = null;
            bool dead = false, away = false;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var key = reader.GetString();
                reader.Read();
                switch (key)
                {
                    case "id": id = reader.GetInt64(); break;
                    case "hp": hp = reader.GetInt32(); break;
                    case "sp": sp = reader.GetInt32(); break;
                    case "map": map = String(ref reader); break;
                    case "cell": cell = Cell(ref reader); break;
                    case "dead": dead = reader.GetBoolean(); break;
                    case "away": away = reader.GetBoolean(); break;
                    default: reader.Skip(); break;
                }
            }
            if (id is null) throw Bad();
            list.Add(new PartyMemberStatusRecord(id.Value, hp, sp, map, cell, dead, away));
        }
        return list;
    }

    /// <summary>What <see cref="WriteOutfit"/> writes; a value that is not a string is left out (the client then draws the gear there).</summary>
    /// <summary><c>"events":[{"id":..,"name":..,"text":..,"ends_at":..},...]</c> (T-1015); <c>text</c> and <c>ends_at</c> may be left out. An entry without an id or a name is malformed.</summary>
    private static List<ActiveEventRecord> ReadActiveEvents(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
        var list = new List<ActiveEventRecord>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.StartObject) throw Bad();
            string? id = null, name = null, text = null;
            long? endsAt = null;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var key = reader.GetString();
                reader.Read();
                switch (key)
                {
                    case "id": id = String(ref reader); break;
                    case "name": name = String(ref reader); break;
                    case "text": text = String(ref reader); break;
                    case "ends_at": endsAt = reader.TokenType == JsonTokenType.Number ? reader.GetInt64() : throw Bad(); break;
                    default: reader.Skip(); break;
                }
            }
            if (id is null || name is null) throw Bad();
            list.Add(new ActiveEventRecord(id, name, text, endsAt));
        }
        return list;
    }

    /// <summary>
    /// <c>"tracks":[{"id":..,"name":..,"points_name":..,"points":..,"max":..,"entries":[{"quest":..,"points":..,"done":true}],"milestones":[{"points":..,"name":..,"claimed":true}],..},...]</c>
    /// (T-1016); <c>resets_at</c>, <c>voucher_name</c> with <c>vouchers</c>, <c>missed</c>, <c>done</c>, <c>claimed</c> and a milestone's <c>name</c> may be left out.
    /// A track without an id, a name or a points name is malformed.
    /// </summary>
    private static List<TrackRecord> ReadTracks(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
        var list = new List<TrackRecord>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.StartObject) throw Bad();
            string? id = null, name = null, pointsName = null, voucherName = null;
            int points = 0, max = 0, vouchers = 0;
            int? missed = null;
            long? resetsAt = null;
            var entries = new List<TrackEntryRecord>();
            var milestones = new List<TrackMilestoneRecord>();
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var key = reader.GetString();
                reader.Read();
                switch (key)
                {
                    case "id": id = String(ref reader); break;
                    case "name": name = String(ref reader); break;
                    case "points_name": pointsName = String(ref reader); break;
                    case "voucher_name": voucherName = String(ref reader); break;
                    case "points": points = TrackNumber(ref reader); break;
                    case "max": max = TrackNumber(ref reader); break;
                    case "vouchers": vouchers = TrackNumber(ref reader); break;
                    case "missed": missed = TrackNumber(ref reader); break;
                    case "resets_at": resetsAt = reader.TokenType == JsonTokenType.Number ? reader.GetInt64() : throw Bad(); break;
                    case "entries":
                    case "milestones":
                        if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
                        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                        {
                            if (reader.TokenType != JsonTokenType.StartObject) throw Bad();
                            string? quest = null, label = null;
                            var worth = 0;
                            var marked = false;
                            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                            {
                                var field = reader.GetString();
                                reader.Read();
                                switch (field)
                                {
                                    case "quest": quest = String(ref reader); break;
                                    case "name": label = String(ref reader); break;
                                    case "points": worth = TrackNumber(ref reader); break;
                                    case "done":
                                    case "claimed": marked = reader.TokenType is JsonTokenType.True or JsonTokenType.False ? reader.GetBoolean() : throw Bad(); break;
                                    default: reader.Skip(); break;
                                }
                            }
                            if (key == "milestones") milestones.Add(new TrackMilestoneRecord(worth, label, marked));
                            else entries.Add(new TrackEntryRecord(quest ?? throw Bad(), worth, marked));
                        }
                        break;
                    default: reader.Skip(); break;
                }
            }
            if (id is null || name is null || pointsName is null) throw Bad();
            list.Add(new TrackRecord(id, name, pointsName, points, max, entries, milestones, voucherName, vouchers, missed, resetsAt));
        }
        return list;
    }

    private static int TrackNumber(ref Utf8JsonReader reader) => reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var value) ? value : throw Bad();

    private static List<ShownOutfit> ReadOutfit(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartObject) throw Bad();
        var outfit = new List<ShownOutfit>();
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var slot = reader.GetString()!;
            reader.Read();
            if (reader.TokenType == JsonTokenType.String) outfit.Add(new ShownOutfit(slot, reader.GetString()!));
            else reader.Skip();
        }
        return outfit;
    }

    /// <summary><c>"statuses":[{"id":..,"stacks":..,"left_ms":..,"debuff":true},...]</c> (T-501); <c>debuff</c> only when true.</summary>
    internal static void WriteStatuses(Utf8JsonWriter w, IReadOnlyList<StatusRecord> statuses)
    {
        w.WriteStartArray("statuses");
        for (var i = 0; i < statuses.Count; i++)
        {
            var s = statuses[i];
            w.WriteStartObject();
            w.WriteString("id", s.Id);
            w.WriteNumber("stacks", s.Stacks);
            w.WriteNumber("left_ms", s.LeftMs);
            if (s.Debuff) w.WriteBoolean("debuff", true);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    private static List<StatusRecord> ReadStatuses(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
        var list = new List<StatusRecord>();
        while (reader.Read() && reader.TokenType == JsonTokenType.StartObject)
        {
            string? id = null;
            int stacks = 1, left = 0;
            var debuff = false;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var name = reader.GetString();
                reader.Read();
                switch (name)
                {
                    case "id": id = String(ref reader); break;
                    case "stacks": stacks = reader.GetInt32(); break;
                    case "left_ms": left = reader.GetInt32(); break;
                    case "debuff": debuff = reader.GetBoolean(); break;
                    default: reader.Skip(); break;
                }
            }
            list.Add(new StatusRecord(id ?? throw Bad(), stacks, left, debuff));
        }
        return list;
    }

    private static void WriteStrings(Utf8JsonWriter w, string name, IReadOnlyList<string> values)
    {
        w.WriteStartArray(name);
        for (var i = 0; i < values.Count; i++) w.WriteStringValue(values[i]);
        w.WriteEndArray();
    }

    /// <summary>The optional field of an inventory entry and of a trade's item that names its crafter (T-1022): display text, left out when there is none.</summary>
    private const string CrafterField = "crafter";

    private static void WriteEntry(Utf8JsonWriter w, InventoryEntryRecord e)
    {
        w.WriteStartObject();
        w.WriteNumber("id", e.Id);
        w.WriteString("item", e.Item);
        w.WriteNumber("quantity", e.Quantity);
        if (e.Slot is not null) w.WriteString("slot", e.Slot);
        if (e.Cards is { Count: > 0 } cards) WriteStrings(w, "cards", cards);
        if (e.Refine != 0) w.WriteNumber("refine", e.Refine);
        if (!string.IsNullOrEmpty(e.Crafter)) w.WriteString(CrafterField, e.Crafter);
        w.WriteEndObject();
    }

    private static List<InventoryEntryRecord> ReadEntries(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
        var list = new List<InventoryEntryRecord>();
        while (reader.Read() && reader.TokenType == JsonTokenType.StartObject)
        {
            long id = 0;
            string? item = null, slot = null, crafter = null;
            var quantity = 0;
            var refine = 0;
            List<string>? cards = null;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var name = reader.GetString();
                reader.Read();
                switch (name)
                {
                    case "id": id = reader.GetInt64(); break;
                    case "item": item = String(ref reader); break;
                    case "quantity": quantity = reader.GetInt32(); break;
                    case "slot": slot = String(ref reader); break;
                    case "cards": cards = ReadStrings(ref reader); break;
                    case "refine": refine = reader.GetInt32(); break;
                    case CrafterField: crafter = String(ref reader); break;
                    default: reader.Skip(); break;
                }
            }
            list.Add(new InventoryEntryRecord(id, item ?? throw Bad(), quantity, slot, cards, refine, crafter));
        }
        return list;
    }

    private static void WriteQuestEntry(Utf8JsonWriter w, QuestEntryRecord e)
    {
        w.WriteStartObject();
        w.WriteString("quest", e.Quest);
        w.WriteNumber("step", e.Step);
        w.WriteStartArray("objectives");
        foreach (var o in e.Objectives)
        {
            w.WriteStartObject();
            w.WriteString("type", o.Type);
            if (o.Target is not null) w.WriteString("target", o.Target);
            w.WriteNumber("have", o.Have);
            w.WriteNumber("need", o.Need);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        if (e.Held is not null) w.WriteString("held", e.Held);
        w.WriteEndObject();
    }

    private static QuestEntryRecord ReadQuestEntry(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartObject) throw Bad();
        string? quest = null, held = null;
        var step = 0;
        var objectives = new List<QuestObjectiveRecord>();
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var key = reader.GetString();
            reader.Read();
            switch (key)
            {
                case "quest": quest = String(ref reader); break;
                case "step": step = reader.GetInt32(); break;
                case "held": held = String(ref reader); break;
                case "objectives":
                    if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                    {
                        if (reader.TokenType != JsonTokenType.StartObject) throw Bad();
                        string? type = null, target = null;
                        int have = 0, need = 0;
                        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                        {
                            var field = reader.GetString();
                            reader.Read();
                            switch (field)
                            {
                                case "type": type = String(ref reader); break;
                                case "target": target = String(ref reader); break;
                                case "have": have = reader.GetInt32(); break;
                                case "need": need = reader.GetInt32(); break;
                                default: reader.Skip(); break;
                            }
                        }
                        objectives.Add(new QuestObjectiveRecord(type ?? throw Bad(), target, have, need));
                    }
                    break;
                default: reader.Skip(); break;
            }
        }
        return new QuestEntryRecord(quest ?? throw Bad(), step, objectives, held);
    }

    private static List<DialogueChoiceRecord> ReadChoices(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
        var list = new List<DialogueChoiceRecord>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.StartObject) throw Bad();
            int? index = null;
            string? text = null;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var key = reader.GetString();
                reader.Read();
                switch (key)
                {
                    case "index": index = reader.GetInt32(); break;
                    case "text": text = String(ref reader); break;
                    default: reader.Skip(); break;
                }
            }
            list.Add(new DialogueChoiceRecord(index ?? throw Bad(), text ?? throw Bad()));
        }
        return list;
    }

    private static void WriteStock(Utf8JsonWriter w, string name, IReadOnlyList<ShopStockRecord> rows)
    {
        w.WriteStartArray(name);
        foreach (var row in rows)
        {
            w.WriteStartObject();
            w.WriteString("item", row.Item);
            w.WriteNumber("price", row.Price);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    private static List<ShopStockRecord> ReadStock(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
        var list = new List<ShopStockRecord>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.StartObject) throw Bad();
            string? item = null;
            long? price = null;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var key = reader.GetString();
                reader.Read();
                switch (key)
                {
                    case "item": item = String(ref reader); break;
                    case "price": price = reader.GetInt64(); break;
                    default: reader.Skip(); break;
                }
            }
            list.Add(new ShopStockRecord(item ?? throw Bad(), price ?? throw Bad()));
        }
        return list;
    }

    /// <summary><c>"ranks":[{"name":"Officer","permissions":["invite"]},...]</c> (T-904).</summary>
    private static void WriteGuildRanks(Utf8JsonWriter w, IReadOnlyList<GuildRankRecord> ranks)
    {
        w.WriteStartArray("ranks");
        foreach (var r in ranks)
        {
            w.WriteStartObject();
            w.WriteString("name", r.Name);
            WriteStrings(w, "permissions", r.Permissions);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    private static List<GuildRankRecord> ReadGuildRanks(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
        var list = new List<GuildRankRecord>();
        while (reader.Read() && reader.TokenType == JsonTokenType.StartObject)
        {
            string? name = null;
            List<string>? permissions = null;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var key = reader.GetString();
                reader.Read();
                switch (key)
                {
                    case "name": name = String(ref reader); break;
                    case "permissions": permissions = ReadStrings(ref reader); break;
                    default: reader.Skip(); break;
                }
            }
            if (name is null) throw Bad();
            list.Add(new GuildRankRecord(name, (IReadOnlyList<string>?)permissions ?? Array.Empty<string>()));
        }
        if (reader.TokenType != JsonTokenType.EndArray) throw Bad();
        return list;
    }

    /// <summary>The <c>guild</c> object of a <c>guild</c> message (T-904); a JSON null reads as no guild.</summary>
    private static GuildMessage ReadGuild(ref Utf8JsonReader reader)
    {
        if (reader.TokenType == JsonTokenType.Null) return GuildMessage.None;
        if (reader.TokenType != JsonTokenType.StartObject) throw Bad();
        long? id = null;
        long own = 0;
        string? name = null, emblem = null, notice = null;
        List<GuildRankRecord>? ranks = null;
        var members = new List<GuildMemberRecord>();
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var key = reader.GetString();
            reader.Read();
            switch (key)
            {
                case "id": id = reader.GetInt64(); break;
                case "name": name = String(ref reader); break;
                case "emblem": emblem = String(ref reader); break;
                case "notice": notice = String(ref reader); break;
                case "own": own = reader.GetInt64(); break;
                case "ranks": ranks = ReadGuildRanks(ref reader); break;
                case "members":
                    if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
                    while (reader.Read() && reader.TokenType == JsonTokenType.StartObject)
                    {
                        long? number = null;
                        string? who = null;
                        int rank = 0, level = 0;
                        var online = false;
                        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                        {
                            var field = reader.GetString();
                            reader.Read();
                            switch (field)
                            {
                                case "member": number = reader.GetInt64(); break;
                                case "name": who = String(ref reader); break;
                                case "rank": rank = reader.GetInt32(); break;
                                case "level": level = reader.GetInt32(); break;
                                case "online": online = reader.GetBoolean(); break;
                                default: reader.Skip(); break;
                            }
                        }
                        if (number is null || who is null) throw Bad();
                        members.Add(new GuildMemberRecord(number.Value, who, rank, level, online));
                    }
                    break;
                default: reader.Skip(); break;
            }
        }
        if (id is null || name is null || emblem is null) throw Bad();
        return new GuildMessage(id, name, emblem, notice ?? string.Empty, own, (IReadOnlyList<GuildRankRecord>?)ranks ?? Array.Empty<GuildRankRecord>(), members);
    }

    private static void WriteStorageMove(Utf8JsonWriter w, long? entry, int quantity, long currency)
    {
        if (entry is { } moved)
        {
            w.WriteNumber("entry", moved);
            w.WriteNumber("quantity", quantity);
        }
        else w.WriteNumber("currency", currency);
    }

    private static List<GuildStorageLogRecord> ReadStorageLog(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException("log");
        var list = new List<GuildStorageLogRecord>();
        while (reader.Read() && reader.TokenType == JsonTokenType.StartObject)
        {
            long at = 0, currency = 0;
            string name = string.Empty, move = string.Empty;
            string? item = null;
            long? entry = null;
            var quantity = 0;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var key = reader.GetString();
                reader.Read();
                switch (key)
                {
                    case "at": at = reader.GetInt64(); break;
                    case "name": name = reader.GetString() ?? string.Empty; break;
                    case "move": move = reader.GetString() ?? string.Empty; break;
                    case "item": item = reader.GetString(); break;
                    case "entry": entry = reader.GetInt64(); break;
                    case "quantity": quantity = reader.GetInt32(); break;
                    case "currency": currency = reader.GetInt64(); break;
                    default: reader.Skip(); break;
                }
            }
            list.Add(new GuildStorageLogRecord(at, name, move, item, entry, quantity, currency));
        }
        return list;
    }

    private static List<GuildTagRecord> ReadGuildTags(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
        var list = new List<GuildTagRecord>();
        while (reader.Read() && reader.TokenType == JsonTokenType.StartObject)
        {
            long? entity = null;
            string? emblem = null;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var key = reader.GetString();
                reader.Read();
                switch (key)
                {
                    case "entity": entity = reader.GetInt64(); break;
                    case "emblem": emblem = String(ref reader); break;
                    default: reader.Skip(); break;
                }
            }
            if (entity is null || emblem is null) throw Bad();
            list.Add(new GuildTagRecord(entity.Value, emblem));
        }
        return list;
    }

    private static List<string> ReadStrings(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
        var list = new List<string>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray) list.Add(String(ref reader) ?? throw Bad());
        return list;
    }

    /// <summary>One hit: <c>[attacker,target,amount,"result"]</c>, with the skill id as a fifth element when a skill dealt it (T-1092).</summary>
    internal static void WriteHit(Utf8JsonWriter w, long attacker, long target, int amount, string result, string? skill = null)
    {
        w.WriteStartArray();
        w.WriteNumberValue(attacker);
        w.WriteNumberValue(target);
        w.WriteNumberValue(amount);
        w.WriteStringValue(result);
        if (skill is not null) w.WriteStringValue(skill);
        w.WriteEndArray();
    }

    /// <summary>The key of a delta's skill uses that hit nothing (T-1092).</summary>
    internal const string UsesKey = "uses";

    /// <summary>One skill use that hit nothing (T-1092): <c>[caster,"skill",target|null,x,y]</c>.</summary>
    internal static void WriteUse(Utf8JsonWriter w, long caster, string skill, long? target, GridCell cell)
    {
        w.WriteStartArray();
        w.WriteNumberValue(caster);
        w.WriteStringValue(skill);
        if (target is { } id) w.WriteNumberValue(id);
        else w.WriteNullValue();
        w.WriteNumberValue(cell.X);
        w.WriteNumberValue(cell.Y);
        w.WriteEndArray();
    }

    internal static void WriteCast(Utf8JsonWriter w, long caster, string skill, int ms)
    {
        w.WriteStartArray();
        w.WriteNumberValue(caster);
        w.WriteStringValue(skill);
        w.WriteNumberValue(ms);
        w.WriteEndArray();
    }

    /// <summary>The key of a snapshot's or delta's ground zones (T-1081).</summary>
    internal const string ZonesKey = "zones";

    /// <summary>The key of a delta's ground zones that ended or left view (T-1081).</summary>
    internal const string ZonesGoneKey = "zones_gone";

    /// <summary>One ground zone in view (T-1081): <c>[id,x,y,radius,friend,ms,arm_ms,vfx]</c>, the vfx key or null.</summary>
    internal static void WriteZone(Utf8JsonWriter w, long id, GridCell cell, int radius, bool friend, int ms, int armMs, string? vfx)
    {
        w.WriteStartArray();
        w.WriteNumberValue(id);
        w.WriteNumberValue(cell.X);
        w.WriteNumberValue(cell.Y);
        w.WriteNumberValue(radius);
        w.WriteBooleanValue(friend);
        w.WriteNumberValue(ms);
        w.WriteNumberValue(armMs);
        if (vfx is null) w.WriteNullValue();
        else w.WriteStringValue(vfx);
        w.WriteEndArray();
    }

    internal static void WriteCastEnd(Utf8JsonWriter w, long caster, string skill, string result)
    {
        w.WriteStartArray();
        w.WriteNumberValue(caster);
        w.WriteStringValue(skill);
        w.WriteStringValue(result);
        w.WriteEndArray();
    }

    internal static void WriteVitals(Utf8JsonWriter w, int hp, int maxHp, int sp, int maxSp)
    {
        w.WriteStartObject("vitals");
        w.WriteNumber("hp", hp);
        w.WriteNumber("max_hp", maxHp);
        w.WriteNumber("sp", sp);
        w.WriteNumber("max_sp", maxSp);
        w.WriteEndObject();
    }

    internal static void WriteChange(Utf8JsonWriter w, long id, ChangedFields fields, GridCell cell, string? facing, GridCell? next, double speed, string? displayKey,
        double hp, bool dead, bool mine, string? weapon = null, IReadOnlyList<string>? worn = null, IReadOnlyList<StatusRecord>? statuses = null, IReadOnlyList<ShownOutfit>? outfit = null, string? stall = null, int phase = 0)
    {
        w.WriteStartObject();
        w.WriteNumber("id", id);
        if ((fields & ChangedFields.Cell) != 0) WriteCell(w, "cell", cell);
        if ((fields & ChangedFields.Facing) != 0) w.WriteString("facing", facing);
        if ((fields & ChangedFields.Next) != 0)
        {
            if (next is { } n) WriteCell(w, "next", n);
            else w.WriteNull("next");
        }
        if ((fields & ChangedFields.Speed) != 0) w.WriteNumber("speed", Round(speed));
        if ((fields & ChangedFields.DisplayKey) != 0)
        {
            if (displayKey is null) w.WriteNull("display_key");
            else w.WriteString("display_key", displayKey);
        }
        if ((fields & ChangedFields.Hp) != 0) w.WriteNumber("hp", Round(hp));
        if ((fields & ChangedFields.Dead) != 0) w.WriteBoolean("dead", dead);
        if ((fields & ChangedFields.Mine) != 0) w.WriteBoolean("mine", mine);
        if ((fields & ChangedFields.Look) != 0)
        {
            w.WriteString("weapon", weapon);
            WriteStrings(w, "worn", worn ?? Array.Empty<string>());
        }
        if ((fields & ChangedFields.Statuses) != 0) WriteStatuses(w, statuses ?? Array.Empty<StatusRecord>());
        if ((fields & ChangedFields.Outfit) != 0) WriteOutfit(w, "outfit", outfit ?? Array.Empty<ShownOutfit>());
        if ((fields & ChangedFields.Stall) != 0)   // T-1024: null means the stall closed
        {
            if (stall is null) w.WriteNull("stall");
            else w.WriteString("stall", stall);
        }
        if ((fields & ChangedFields.Phase) != 0) w.WriteNumber("phase", phase);   // T-1046: 0 means the fight started over
        w.WriteEndObject();
    }

    internal static void WriteCell(Utf8JsonWriter w, string name, GridCell cell)
    {
        w.WriteStartArray(name);
        w.WriteNumberValue(cell.X);
        w.WriteNumberValue(cell.Y);
        w.WriteEndArray();
    }

    /// <summary>Speeds and HP fractions go out with two decimals: enough to time a step or draw a bar, and short.</summary>
    internal static double Round(double speed) => Math.Round(speed, 2, MidpointRounding.AwayFromZero);

    private static void ReadArray(ref Utf8JsonReader reader, List<EntityRecord> into)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
        while (reader.Read() && reader.TokenType == JsonTokenType.StartObject)
        {
            long id = 0;
            string? kind = null, key = null, facing = null;
            GridCell cell = default;
            GridCell? next = null;
            double speed = 0;
            double? hp = null;
            var dead = false;
            var quantity = 0;
            bool? mine = null;
            string? weapon = null;
            List<string>? worn = null;
            List<StatusRecord>? statuses = null;
            AppearanceRecord? appearance = null;
            List<ShownOutfit>? outfit = null;
            string? stall = null;
            var phase = 0;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var name = reader.GetString();
                reader.Read();
                switch (name)
                {
                    case "id": id = reader.GetInt64(); break;
                    case "kind": kind = String(ref reader); break;
                    case "display_key": key = String(ref reader); break;
                    case "cell": cell = Cell(ref reader) ?? throw Bad(); break;
                    case "facing": facing = String(ref reader); break;
                    case "next": next = Cell(ref reader); break;
                    case "speed": speed = reader.GetDouble(); break;
                    case "hp": hp = reader.GetDouble(); break;
                    case "dead": dead = reader.GetBoolean(); break;
                    case "quantity": quantity = reader.GetInt32(); break;
                    case "mine": mine = reader.GetBoolean(); break;
                    case "weapon": weapon = String(ref reader); break;
                    case "worn": worn = ReadStrings(ref reader); break;
                    case "statuses": statuses = ReadStatuses(ref reader); break;
                    case "appearance": appearance = ReadAppearance(ref reader); break;
                    case "outfit": outfit = ReadOutfit(ref reader); break;
                    case "stall": stall = String(ref reader); break;
                    case "phase": phase = reader.GetInt32(); break;
                    default: reader.Skip(); break;
                }
            }
            into.Add(new EntityRecord(id, kind ?? throw Bad(), key, cell, facing ?? throw Bad(), next, speed, hp, dead, quantity, mine, weapon, worn, statuses, appearance, outfit, stall, phase));
        }
    }

    private static void ReadChanges(ref Utf8JsonReader reader, List<ChangeRecord> into)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
        while (reader.Read() && reader.TokenType == JsonTokenType.StartObject)
        {
            long id = 0;
            var fields = ChangedFields.None;
            string? facing = null, key = null;
            GridCell cell = default;
            GridCell? next = null;
            double speed = 0, hp = 0;
            bool dead = false, mine = false;
            string? weapon = null;
            List<string>? worn = null;
            List<StatusRecord>? statuses = null;
            List<ShownOutfit>? outfit = null;
            string? stall = null;
            var phase = 0;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var name = reader.GetString();
                reader.Read();
                switch (name)
                {
                    case "id": id = reader.GetInt64(); break;
                    case "cell": cell = Cell(ref reader) ?? throw Bad(); fields |= ChangedFields.Cell; break;
                    case "facing": facing = String(ref reader); fields |= ChangedFields.Facing; break;
                    case "next": next = Cell(ref reader); fields |= ChangedFields.Next; break;
                    case "speed": speed = reader.GetDouble(); fields |= ChangedFields.Speed; break;
                    case "display_key": key = String(ref reader); fields |= ChangedFields.DisplayKey; break;
                    case "hp": hp = reader.GetDouble(); fields |= ChangedFields.Hp; break;
                    case "dead": dead = reader.GetBoolean(); fields |= ChangedFields.Dead; break;
                    case "mine": mine = reader.GetBoolean(); fields |= ChangedFields.Mine; break;
                    case "weapon": weapon = String(ref reader); fields |= ChangedFields.Look; break;
                    case "worn": worn = ReadStrings(ref reader); fields |= ChangedFields.Look; break;
                    case "statuses": statuses = ReadStatuses(ref reader); fields |= ChangedFields.Statuses; break;
                    case "outfit": outfit = ReadOutfit(ref reader); fields |= ChangedFields.Outfit; break;
                    case "stall": stall = String(ref reader); fields |= ChangedFields.Stall; break;
                    case "phase": phase = reader.GetInt32(); fields |= ChangedFields.Phase; break;
                    default: reader.Skip(); break;
                }
            }
            into.Add(new ChangeRecord(id, fields, cell, facing, next, speed, key, hp, dead, mine, weapon, worn, statuses, outfit, stall, phase));
        }
    }

    /// <summary><c>[[attacker,target,amount,"result"],...]</c>.</summary>
    private static List<HitRecord> ReadHits(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
        var hits = new List<HitRecord>();
        while (reader.Read() && reader.TokenType == JsonTokenType.StartArray)
        {
            reader.Read();
            var attacker = reader.GetInt64();
            reader.Read();
            var target = reader.GetInt64();
            reader.Read();
            var amount = reader.GetInt32();
            reader.Read();
            var result = String(ref reader) ?? throw Bad();
            if (!reader.Read()) throw Bad();
            string? skill = null;
            if (reader.TokenType == JsonTokenType.String)   // T-1092: the skill that dealt it
            {
                skill = reader.GetString();
                if (!reader.Read()) throw Bad();
            }
            if (reader.TokenType != JsonTokenType.EndArray) throw Bad();
            hits.Add(new HitRecord(attacker, target, amount, result, skill));
        }
        return hits;
    }

    /// <summary><c>[[caster,"skill",target|null,x,y],...]</c> (T-1092).</summary>
    private static List<UseRecord> ReadUses(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
        var list = new List<UseRecord>();
        while (reader.Read() && reader.TokenType == JsonTokenType.StartArray)
        {
            reader.Read();
            var caster = reader.GetInt64();
            reader.Read();
            var skill = String(ref reader) ?? throw Bad();
            reader.Read();
            long? target = reader.TokenType == JsonTokenType.Null ? null : reader.GetInt64();
            reader.Read();
            var x = reader.GetInt32();
            reader.Read();
            var y = reader.GetInt32();
            if (!reader.Read() || reader.TokenType != JsonTokenType.EndArray) throw Bad();
            list.Add(new UseRecord(caster, skill, target, new GridCell(x, y)));
        }
        return list;
    }

    /// <summary><c>[[caster,"skill",ms],...]</c>.</summary>
    private static List<CastRecord> ReadCasts(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
        var list = new List<CastRecord>();
        while (reader.Read() && reader.TokenType == JsonTokenType.StartArray)
        {
            reader.Read();
            var caster = reader.GetInt64();
            reader.Read();
            var skill = String(ref reader) ?? throw Bad();
            reader.Read();
            var ms = reader.GetInt32();
            if (!reader.Read() || reader.TokenType != JsonTokenType.EndArray) throw Bad();
            list.Add(new CastRecord(caster, skill, ms));
        }
        return list;
    }

    /// <summary><c>[[id,x,y,radius,friend,ms,arm_ms,"vfx"|null],...]</c> (T-1081).</summary>
    private static List<ZoneRecord> ReadZones(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
        var list = new List<ZoneRecord>();
        while (reader.Read() && reader.TokenType == JsonTokenType.StartArray)
        {
            reader.Read();
            var id = reader.GetInt64();
            reader.Read();
            var x = reader.GetInt32();
            reader.Read();
            var y = reader.GetInt32();
            reader.Read();
            var radius = reader.GetInt32();
            reader.Read();
            var friend = reader.GetBoolean();
            reader.Read();
            var ms = reader.GetInt32();
            reader.Read();
            var armMs = reader.GetInt32();
            reader.Read();
            var vfx = String(ref reader);
            if (!reader.Read() || reader.TokenType != JsonTokenType.EndArray) throw Bad();
            list.Add(new ZoneRecord(id, new GridCell(x, y), radius, friend, ms, armMs, vfx));
        }
        return list;
    }

    /// <summary><c>[[caster,"skill","result"],...]</c>.</summary>
    private static List<CastEndRecord> ReadCastEnds(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
        var list = new List<CastEndRecord>();
        while (reader.Read() && reader.TokenType == JsonTokenType.StartArray)
        {
            reader.Read();
            var caster = reader.GetInt64();
            reader.Read();
            var skill = String(ref reader) ?? throw Bad();
            reader.Read();
            var result = String(ref reader) ?? throw Bad();
            if (!reader.Read() || reader.TokenType != JsonTokenType.EndArray) throw Bad();
            list.Add(new CastEndRecord(caster, skill, result));
        }
        return list;
    }

    /// <summary>Skill levels as <c>[["skill.x",n],...]</c>.</summary>
    private static void WriteLevels(Utf8JsonWriter w, string name, IReadOnlyList<SkillLevelRecord> levels)
    {
        w.WriteStartArray(name);
        foreach (var l in levels)
        {
            w.WriteStartArray();
            w.WriteStringValue(l.Skill);
            w.WriteNumberValue(l.Level);
            w.WriteEndArray();
        }
        w.WriteEndArray();
    }

    /// <summary>What <see cref="WriteLevels"/> writes; anything else is malformed.</summary>
    private static List<SkillLevelRecord> ReadLevels(ref Utf8JsonReader reader)
    {
        var pairs = ReadPairs(ref reader);
        if (reader.TokenType != JsonTokenType.EndArray) throw Bad();
        return pairs.ConvertAll(l => new SkillLevelRecord(l.Item1, l.Item2));
    }

    /// <summary><c>[["name",n],...]</c> as (name, number) pairs.</summary>
    private static List<(string, int)> ReadPairs(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
        var list = new List<(string, int)>();
        while (reader.Read() && reader.TokenType == JsonTokenType.StartArray)
        {
            reader.Read();
            var name = String(ref reader) ?? throw Bad();
            reader.Read();
            if (reader.TokenType != JsonTokenType.Number || !reader.TryGetInt32(out var n)) throw Bad();
            if (!reader.Read() || reader.TokenType != JsonTokenType.EndArray) throw Bad();
            list.Add((name, n));
        }
        return list;
    }

    private static List<StatRecord> ReadStatRows(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
        var list = new List<StatRecord>();
        while (reader.Read() && reader.TokenType == JsonTokenType.StartArray)
        {
            reader.Read();
            var name = String(ref reader) ?? throw Bad();
            reader.Read();
            var value = reader.GetInt32();
            reader.Read();
            var cost = reader.GetInt32();
            if (!reader.Read() || reader.TokenType != JsonTokenType.EndArray) throw Bad();
            list.Add(new StatRecord(name, value, cost));
        }
        return list;
    }

    private static VitalsRecord ReadVitals(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartObject) throw Bad();
        int hp = 0, maxHp = 0, sp = 0, maxSp = 0;
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var name = reader.GetString();
            reader.Read();
            switch (name)
            {
                case "hp": hp = reader.GetInt32(); break;
                case "max_hp": maxHp = reader.GetInt32(); break;
                case "sp": sp = reader.GetInt32(); break;
                case "max_sp": maxSp = reader.GetInt32(); break;
                default: reader.Skip(); break;
            }
        }
        return new VitalsRecord(hp, maxHp, sp, maxSp);
    }

    // ---- duo (T-1019) ----

    /// <summary>A card's fields into the object being written: the option ids it names, its tags when it has any, and <c>looking</c> when asked for and true.</summary>
    private static void WriteDuoCard(Utf8JsonWriter w, DuoCardRecord card, bool withLooking)
    {
        if (card.Playstyle is not null) w.WriteString("playstyle", card.Playstyle);
        if (card.Shift is not null) w.WriteString("shift", card.Shift);
        if (card.Voice is not null) w.WriteString("voice", card.Voice);
        if (card.Tags.Count > 0) WriteStrings(w, "tags", card.Tags);
        if (withLooking && card.Looking) w.WriteBoolean("looking", true);
    }

    private static void WriteDuoOptions(Utf8JsonWriter w, string name, IReadOnlyList<DuoOptionRecord> options)
    {
        w.WriteStartArray(name);
        foreach (var option in options)
        {
            w.WriteStartObject();
            w.WriteString("id", option.Id);
            w.WriteString("name", option.Name);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    private static List<DuoOptionRecord> ReadDuoOptions(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
        var list = new List<DuoOptionRecord>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.StartObject) throw Bad();
            string? id = null, name = null;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var key = reader.GetString();
                reader.Read();
                switch (key)
                {
                    case "id": id = String(ref reader); break;
                    case "name": name = String(ref reader); break;
                    default: reader.Skip(); break;
                }
            }
            list.Add(new DuoOptionRecord(id ?? throw Bad(), name ?? throw Bad()));
        }
        return list;
    }

    /// <summary>An object with a card's fields (a card, or an entry of the discover list, whose <c>id</c> and <c>name</c> come out too).</summary>
    private static DuoCardRecord ReadDuoCard(ref Utf8JsonReader reader, out long? id, out string? name)
    {
        if (reader.TokenType != JsonTokenType.StartObject) throw Bad();
        id = null;
        name = null;
        string? playstyle = null, shift = null, voice = null;
        List<string>? tags = null;
        var looking = false;
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var key = reader.GetString();
            reader.Read();
            switch (key)
            {
                case "id": id = reader.GetInt64(); break;
                case "name": name = String(ref reader); break;
                case "playstyle": playstyle = String(ref reader); break;
                case "shift": shift = String(ref reader); break;
                case "voice": voice = String(ref reader); break;
                case "tags": tags = ReadStrings(ref reader); break;
                case "looking": looking = reader.GetBoolean(); break;
                default: reader.Skip(); break;
            }
        }
        return new DuoCardRecord(playstyle, shift, voice, (IReadOnlyList<string>?)tags ?? Array.Empty<string>(), looking);
    }

    private static DuoProfileMessage ReadDuoProfile(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartObject) throw Bad();
        List<DuoOptionRecord>? playstyles = null, shifts = null, voices = null, tags = null;
        var maxTags = 0;
        DuoCardRecord? card = null;
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var key = reader.GetString();
            reader.Read();
            switch (key)
            {
                case "playstyles": playstyles = ReadDuoOptions(ref reader); break;
                case "shifts": shifts = ReadDuoOptions(ref reader); break;
                case "voices": voices = ReadDuoOptions(ref reader); break;
                case "tags": tags = ReadDuoOptions(ref reader); break;
                case "max_tags": maxTags = reader.GetInt32(); break;
                case "card": card = ReadDuoCard(ref reader, out _, out _); break;
                default: reader.Skip(); break;
            }
        }
        return new DuoProfileMessage((IReadOnlyList<DuoOptionRecord>?)playstyles ?? Array.Empty<DuoOptionRecord>(), (IReadOnlyList<DuoOptionRecord>?)shifts ?? Array.Empty<DuoOptionRecord>(),
            (IReadOnlyList<DuoOptionRecord>?)voices ?? Array.Empty<DuoOptionRecord>(), (IReadOnlyList<DuoOptionRecord>?)tags ?? Array.Empty<DuoOptionRecord>(), maxTags,
            card ?? new DuoCardRecord(null, null, null, Array.Empty<string>(), false));
    }

    // ---- the dungeon queue (T-1021) ----

    private static void WriteQueueBonus(Utf8JsonWriter w, string name, QueueBonusRecord? bonus)
    {
        if (bonus is null) return;
        w.WriteStartObject(name);
        w.WriteString("name", bonus.Name);
        if (bonus.Text is not null) w.WriteString("text", bonus.Text);
        w.WriteEndObject();
    }

    private static QueueBonusRecord ReadQueueBonus(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartObject) throw Bad();
        string? name = null, text = null;
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var key = reader.GetString();
            reader.Read();
            switch (key)
            {
                case "name": name = String(ref reader); break;
                case "text": text = String(ref reader); break;
                default: reader.Skip(); break;
            }
        }
        return new QueueBonusRecord(name ?? throw Bad(), text);
    }

    // ---- T-1026: the war messages ----

    private static (long First, long Second) ReadScore(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
        if (!reader.Read() || reader.TokenType != JsonTokenType.Number) throw Bad();
        var first = reader.GetInt64();
        if (!reader.Read() || reader.TokenType != JsonTokenType.Number) throw Bad();
        var second = reader.GetInt64();
        if (!reader.Read() || reader.TokenType != JsonTokenType.EndArray) throw Bad();
        return (first, second);
    }

    private static WarMessage ReadWar(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartObject) throw Bad();
        string? guild = null;
        var leader = false;
        List<WarRecord>? wars = null;
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var key = reader.GetString();
            reader.Read();
            switch (key)
            {
                case "guild": guild = String(ref reader); break;
                case "leader": leader = reader.TokenType == JsonTokenType.True; break;
                case "wars":
                    if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
                    wars = new List<WarRecord>();
                    while (reader.Read() && reader.TokenType == JsonTokenType.StartObject) wars.Add(ReadWarRecord(ref reader));
                    break;
                default: reader.Skip(); break;
            }
        }
        return new WarMessage(guild, leader, wars ?? throw Bad());
    }

    private static WarRecord ReadWarRecord(ref Utf8JsonReader reader)
    {
        string? id = null, name = null, description = null, map = null, phase = null;
        long seconds = 0;
        int teamSize = 0, guilds = 0;
        var signedUp = false;
        WarMatchRecord? match = null;
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var key = reader.GetString();
            reader.Read();
            switch (key)
            {
                case "id": id = String(ref reader); break;
                case "name": name = String(ref reader); break;
                case "description": description = String(ref reader); break;
                case "map": map = String(ref reader); break;
                case "phase": phase = String(ref reader); break;
                case "seconds": seconds = reader.GetInt64(); break;
                case "team_size": teamSize = reader.GetInt32(); break;
                case "guilds": guilds = reader.GetInt32(); break;
                case "signed_up": signedUp = reader.TokenType == JsonTokenType.True; break;
                case "match":
                    if (reader.TokenType != JsonTokenType.StartObject) throw Bad();
                    string? opponent = null;
                    int team = 0, own = 0, other = 0;
                    bool inside = false, over = false;
                    while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                    {
                        var matchKey = reader.GetString();
                        reader.Read();
                        switch (matchKey)
                        {
                            case "opponent": opponent = String(ref reader); break;
                            case "team": team = reader.GetInt32(); break;
                            case "own": own = reader.GetInt32(); break;
                            case "other": other = reader.GetInt32(); break;
                            case "inside": inside = reader.TokenType == JsonTokenType.True; break;
                            case "over": over = reader.TokenType == JsonTokenType.True; break;
                            default: reader.Skip(); break;
                        }
                    }
                    match = new WarMatchRecord(opponent ?? throw Bad(), team, own, other, inside, over);
                    break;
                default: reader.Skip(); break;
            }
        }
        return new WarRecord(id ?? throw Bad(), name ?? throw Bad(), description ?? string.Empty, map ?? string.Empty, phase ?? throw Bad(), seconds, teamSize, guilds, signedUp, match);
    }

    private static WarMatchMessage ReadWarMatch(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartObject) throw Bad();
        string? id = null;
        int team = 0, target = 0;
        long first = 0, second = 0, seconds = 0;
        var scored = false;
        List<WarPointRecord>? points = null;
        List<WarFighterRecord>? fighters = null;
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var key = reader.GetString();
            reader.Read();
            switch (key)
            {
                case "id": id = String(ref reader); break;
                case "team": team = reader.GetInt32(); break;
                case "score":
                    (first, second) = ReadScore(ref reader);
                    scored = true;
                    break;
                case "target": target = reader.GetInt32(); break;
                case "seconds": seconds = reader.GetInt64(); break;
                case "points":
                    if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
                    points = new List<WarPointRecord>();
                    while (reader.Read() && reader.TokenType == JsonTokenType.StartObject)
                    {
                        int number = 0, holder = 0;
                        var contested = false;
                        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                        {
                            var pointKey = reader.GetString();
                            reader.Read();
                            switch (pointKey)
                            {
                                case "n": number = reader.GetInt32(); break;
                                case "holder": holder = reader.GetInt32(); break;
                                case "contested": contested = reader.TokenType == JsonTokenType.True; break;
                                default: reader.Skip(); break;
                            }
                        }
                        points.Add(new WarPointRecord(number, holder, contested));
                    }
                    break;
                case "fighters":
                    if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
                    fighters = new List<WarFighterRecord>();
                    while (reader.Read() && reader.TokenType == JsonTokenType.StartObject)
                    {
                        long entity = 0;
                        var of = 0;
                        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                        {
                            var fighterKey = reader.GetString();
                            reader.Read();
                            switch (fighterKey)
                            {
                                case "e": entity = reader.GetInt64(); break;
                                case "t": of = reader.GetInt32(); break;
                                default: reader.Skip(); break;
                            }
                        }
                        fighters.Add(new WarFighterRecord(entity, of));
                    }
                    break;
                default: reader.Skip(); break;
            }
        }
        if (!scored) throw Bad();
        return new WarMatchMessage(id ?? throw Bad(), team, first, second, target, seconds, points ?? throw Bad(), fighters);
    }

    private static WarResultMessage ReadWarResult(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartObject) throw Bad();
        string? id = null, outcome = null, reward = null;
        var team = 0;
        long first = 0, second = 0, currency = 0;
        var items = new List<WarRewardItemRecord>();
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var key = reader.GetString();
            reader.Read();
            switch (key)
            {
                case "id": id = String(ref reader); break;
                case "outcome": outcome = String(ref reader); break;
                case "team": team = reader.GetInt32(); break;
                case "score": (first, second) = ReadScore(ref reader); break;
                case "reward": reward = String(ref reader); break;
                case "currency": currency = reader.GetInt64(); break;
                case "items":
                    if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
                    while (reader.Read() && reader.TokenType == JsonTokenType.StartObject)
                    {
                        string? item = null;
                        var count = 0;
                        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                        {
                            var itemKey = reader.GetString();
                            reader.Read();
                            switch (itemKey)
                            {
                                case "item": item = String(ref reader); break;
                                case "count": count = reader.GetInt32(); break;
                                default: reader.Skip(); break;
                            }
                        }
                        items.Add(new WarRewardItemRecord(item ?? throw Bad(), count));
                    }
                    break;
                default: reader.Skip(); break;
            }
        }
        return new WarResultMessage(id ?? throw Bad(), outcome ?? throw Bad(), team, first, second, reward ?? throw Bad(), currency, items);
    }

    private static ChannelsMessage ReadChannels(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartObject) throw Bad();
        string? map = null;
        int current = 0, capacity = 0, cooldown = 0;
        var list = new List<ChannelRecord>();
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var key = reader.GetString();
            reader.Read();
            switch (key)
            {
                case "map": map = String(ref reader); break;
                case "current": current = reader.GetInt32(); break;
                case "capacity": capacity = reader.GetInt32(); break;
                case "cooldown": cooldown = reader.GetInt32(); break;
                case "list":
                    if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
                    while (reader.Read() && reader.TokenType == JsonTokenType.StartObject)
                    {
                        int number = 0, players = 0, party = 0;
                        var duo = false;
                        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                        {
                            var channelKey = reader.GetString();
                            reader.Read();
                            switch (channelKey)
                            {
                                case "n": number = reader.GetInt32(); break;
                                case "players": players = reader.GetInt32(); break;
                                case "party": party = reader.GetInt32(); break;
                                case "duo": duo = reader.TokenType == JsonTokenType.True; break;
                                default: reader.Skip(); break;
                            }
                        }
                        list.Add(new ChannelRecord(number, players, party, duo));
                    }
                    break;
                default: reader.Skip(); break;
            }
        }
        return new ChannelsMessage(map ?? throw Bad(), current, capacity, cooldown, list);
    }

    private static RiskMessage ReadRisk(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartObject) throw Bad();
        string? on = null, notice = null, reason = null;
        long cooldown = 0;
        var slots = 0;
        var modes = new List<RiskModeRecord>();
        var pouch = new List<RiskPouchRecord>();
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var key = reader.GetString();
            reader.Read();
            switch (key)
            {
                case "on": on = String(ref reader); break;
                case "cooldown_ms": cooldown = reader.GetInt64(); break;
                case "slots": slots = reader.GetInt32(); break;
                case "notice": notice = String(ref reader); break;
                case "reason": reason = String(ref reader); break;
                case "modes":
                    if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
                    while (reader.Read() && reader.TokenType == JsonTokenType.StartObject)
                    {
                        string? id = null, name = null, text = null, risk = null, pouchName = null;
                        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                        {
                            var modeKey = reader.GetString();
                            reader.Read();
                            switch (modeKey)
                            {
                                case "id": id = String(ref reader); break;
                                case "name": name = String(ref reader); break;
                                case "text": text = String(ref reader); break;
                                case "risk": risk = String(ref reader); break;
                                case "pouch": pouchName = String(ref reader); break;
                                default: reader.Skip(); break;
                            }
                        }
                        modes.Add(new RiskModeRecord(id ?? throw Bad(), name ?? throw Bad(), text ?? string.Empty, risk ?? string.Empty, pouchName ?? string.Empty));
                    }
                    break;
                case "pouch":
                    if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
                    while (reader.Read() && reader.TokenType == JsonTokenType.StartObject)
                    {
                        string? item = null;
                        var quantity = 0;
                        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                        {
                            var stackKey = reader.GetString();
                            reader.Read();
                            switch (stackKey)
                            {
                                case "item": item = String(ref reader); break;
                                case "quantity": quantity = reader.GetInt32(); break;
                                default: reader.Skip(); break;
                            }
                        }
                        pouch.Add(new RiskPouchRecord(item ?? throw Bad(), quantity));
                    }
                    break;
                default: reader.Skip(); break;
            }
        }
        return new RiskMessage(modes, on, cooldown, slots, pouch, notice, reason);
    }

    // ---- vending stalls (T-1024) ----------------------------------------------------------------------------------------------------------

    private static void WriteStallItems(Utf8JsonWriter w, IReadOnlyList<StallItemRecord> items)
    {
        w.WriteStartArray("items");
        foreach (var item in items)
        {
            w.WriteStartObject();
            w.WriteNumber("entry", item.Entry);
            w.WriteString("item", item.Item);
            w.WriteNumber("quantity", item.Quantity);
            w.WriteNumber("price", item.Price);
            if (item.Cards is { Count: > 0 }) WriteStrings(w, "cards", item.Cards);
            if (item.Refine != 0) w.WriteNumber("refine", item.Refine);
            if (item.Crafter is not null) w.WriteString("crafter", item.Crafter);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    /// <summary><c>"stall":{"sign":"general","items":[[entry,quantity,price],...]}</c>: at most <see cref="StallOpenMessage.MostItems"/> lines of three whole numbers.</summary>
    private static StallOpenMessage? ReadStallOpen(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartObject) throw Bad();
        string? sign = null;
        List<StallOfferRecord>? items = null;
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var key = reader.GetString();
            reader.Read();
            switch (key)
            {
                case "sign": sign = String(ref reader); break;
                case "items":
                    if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
                    items = new List<StallOfferRecord>();
                    while (reader.Read() && reader.TokenType == JsonTokenType.StartArray)
                    {
                        if (items.Count >= StallOpenMessage.MostItems) throw Bad();
                        if (!reader.Read() || reader.TokenType != JsonTokenType.Number || !reader.TryGetInt64(out var entry)) throw Bad();
                        if (!reader.Read() || reader.TokenType != JsonTokenType.Number || !reader.TryGetInt32(out var quantity)) throw Bad();
                        if (!reader.Read() || reader.TokenType != JsonTokenType.Number || !reader.TryGetInt64(out var price)) throw Bad();
                        if (!reader.Read() || reader.TokenType != JsonTokenType.EndArray) throw Bad();
                        items.Add(new StallOfferRecord(entry, quantity, price));
                    }
                    if (reader.TokenType != JsonTokenType.EndArray) throw Bad();
                    break;
                default: reader.Skip(); break;
            }
        }
        return sign is { Length: > 0 } && items is not null ? new StallOpenMessage(sign, items) : null;
    }

    /// <summary><c>"stall":{"target":42,"id":7,"entry":17,"quantity":2}</c>: all four, whole numbers.</summary>
    private static StallBuyMessage? ReadStallBuy(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartObject) throw Bad();
        long? target = null, id = null, entry = null;
        int? quantity = null;
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var key = reader.GetString();
            reader.Read();
            switch (key)
            {
                case "target": target = reader.TokenType == JsonTokenType.Number && reader.TryGetInt64(out var t) ? t : throw Bad(); break;
                case "id": id = reader.TokenType == JsonTokenType.Number && reader.TryGetInt64(out var i) ? i : throw Bad(); break;
                case "entry": entry = reader.TokenType == JsonTokenType.Number && reader.TryGetInt64(out var e) ? e : throw Bad(); break;
                case "quantity": quantity = reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var q) ? q : throw Bad(); break;
                default: reader.Skip(); break;
            }
        }
        return target is { } to && id is { } stall && entry is { } listing && quantity is { } units ? new StallBuyMessage(to, stall, listing, units) : null;
    }

    private static ServerMessage? ReadStall(ref Utf8JsonReader reader, bool own)
    {
        if (reader.TokenType != JsonTokenType.StartObject) throw Bad();
        bool open = false;
        long id = 0, proceeds = 0, amount = 0;
        long? target = null;
        string? sign = null, notice = null, reason = null, name = null;
        StallRulesRecord? rules = null;
        var items = new List<StallItemRecord>();
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var key = reader.GetString();
            reader.Read();
            switch (key)
            {
                case "open": open = reader.GetBoolean(); break;
                case "id": id = reader.GetInt64(); break;
                case "target": target = reader.GetInt64(); break;
                case "name": name = String(ref reader); break;
                case "sign": sign = String(ref reader); break;
                case "proceeds": proceeds = reader.GetInt64(); break;
                case "notice": notice = String(ref reader); break;
                case "reason": reason = String(ref reader); break;
                case "amount": amount = reader.GetInt64(); break;
                case "rules":
                {
                    if (reader.TokenType != JsonTokenType.StartObject) throw Bad();
                    int minLevel = 0, maxListings = 0, tax = 0, offline = 0;
                    long maxPrice = 0, maxValue = 0, fee = 0;
                    while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                    {
                        var ruleKey = reader.GetString();
                        reader.Read();
                        switch (ruleKey)
                        {
                            case "min_level": minLevel = reader.GetInt32(); break;
                            case "max_listings": maxListings = reader.GetInt32(); break;
                            case "max_price": maxPrice = reader.GetInt64(); break;
                            case "max_value": maxValue = reader.GetInt64(); break;
                            case "fee": fee = reader.GetInt64(); break;
                            case "tax_percent": tax = reader.GetInt32(); break;
                            case "offline_seconds": offline = reader.GetInt32(); break;
                            default: reader.Skip(); break;
                        }
                    }
                    rules = new StallRulesRecord(minLevel, maxListings, maxPrice, maxValue, fee, tax, offline);
                    break;
                }
                case "items":
                    if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
                    while (reader.Read() && reader.TokenType == JsonTokenType.StartObject)
                    {
                        long entry = 0, price = 0;
                        int quantity = 0, refine = 0;
                        string? item = null, crafter = null;
                        List<string>? cards = null;
                        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                        {
                            var itemKey = reader.GetString();
                            reader.Read();
                            switch (itemKey)
                            {
                                case "entry": entry = reader.GetInt64(); break;
                                case "item": item = String(ref reader); break;
                                case "quantity": quantity = reader.GetInt32(); break;
                                case "price": price = reader.GetInt64(); break;
                                case "cards": cards = ReadStrings(ref reader); break;
                                case "refine": refine = reader.GetInt32(); break;
                                case "crafter": crafter = String(ref reader); break;
                                default: reader.Skip(); break;
                            }
                        }
                        items.Add(new StallItemRecord(entry, item ?? throw Bad(), quantity, price, cards, refine, crafter));
                    }
                    break;
                default: reader.Skip(); break;
            }
        }
        if (own) return rules is null ? null : new StallMessage(open, id, sign, items, proceeds, rules, notice, reason, amount);
        return target is null || name is null || sign is null ? null : new StallShownMessage(target.Value, name, id, sign, items, open);
    }

    private static QueueMessage ReadQueue(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartObject) throw Bad();
        string? state = null, role = null;
        long waited = 0;
        QueueBonusRecord? offer = null, bonus = null;
        var dungeons = new List<QueueDungeonRecord>();
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var key = reader.GetString();
            reader.Read();
            switch (key)
            {
                case "state": state = String(ref reader); break;
                case "role": role = String(ref reader); break;
                case "waited": waited = reader.GetInt64(); break;
                case "offer": offer = ReadQueueBonus(ref reader); break;
                case "bonus": bonus = ReadQueueBonus(ref reader); break;
                case "dungeons":
                    if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
                    while (reader.Read() && reader.TokenType == JsonTokenType.StartObject) dungeons.Add(ReadQueueDungeon(ref reader));
                    break;
                default: reader.Skip(); break;
            }
        }
        return new QueueMessage(state ?? throw Bad(), role, waited, dungeons, offer, bonus);
    }

    private static QueueDungeonRecord ReadQueueDungeon(ref Utf8JsonReader reader)
    {
        string? id = null, name = null, closed = null;
        int min = 1, max = 0;
        var queued = false;
        var needs = new List<QueueSlotRecord>();
        List<string>? shortRoles = null;
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var key = reader.GetString();
            reader.Read();
            switch (key)
            {
                case "id": id = String(ref reader); break;
                case "name": name = String(ref reader); break;
                case "min": min = reader.GetInt32(); break;
                case "max": max = reader.GetInt32(); break;
                case "queued": queued = reader.GetBoolean(); break;
                case "closed": closed = String(ref reader); break;
                case "short": shortRoles = ReadStrings(ref reader); break;
                case "needs":
                    if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
                    while (reader.Read() && reader.TokenType == JsonTokenType.StartObject)
                    {
                        string? role = null;
                        var count = 0;
                        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                        {
                            var needKey = reader.GetString();
                            reader.Read();
                            switch (needKey)
                            {
                                case "role": role = String(ref reader); break;
                                case "count": count = reader.GetInt32(); break;
                                default: reader.Skip(); break;
                            }
                        }
                        needs.Add(new QueueSlotRecord(role ?? throw Bad(), count));
                    }
                    break;
                default: reader.Skip(); break;
            }
        }
        return new QueueDungeonRecord(id ?? throw Bad(), name ?? throw Bad(), needs, min, max, (IReadOnlyList<string>?)shortRoles ?? Array.Empty<string>(), queued, closed);
    }

    private static QueueMatchMessage ReadQueueMatch(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartObject) throw Bad();
        string? id = null, name = null;
        long expiresIn = 0;
        var size = 0;
        var bonus = false;
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var key = reader.GetString();
            reader.Read();
            switch (key)
            {
                case "id": id = String(ref reader); break;
                case "name": name = String(ref reader); break;
                case "expires_in": expiresIn = reader.GetInt64(); break;
                case "size": size = reader.GetInt32(); break;
                case "bonus": bonus = reader.GetBoolean(); break;
                default: reader.Skip(); break;
            }
        }
        return new QueueMatchMessage(id ?? throw Bad(), name ?? throw Bad(), expiresIn, size, bonus);
    }

    private static DuoMessage ReadDuo(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartObject) throw Bad();
        DuoPartnerRecord? partner = null;
        long affinity = 0, levelAt = 0, rebondMs = 0;
        long? nextAt = null;
        int level = 0, today = 0, cap = 0;
        string? levelName = null;
        var checkedIn = false;
        var unlocks = new List<DuoUnlockRecord>();
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var key = reader.GetString();
            reader.Read();
            switch (key)
            {
                case "partner":
                    {
                        if (reader.TokenType != JsonTokenType.StartObject) throw Bad();
                        string? name = null, map = null;
                        long? id = null;
                        bool online = false, dead = false;
                        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                        {
                            var field = reader.GetString();
                            reader.Read();
                            switch (field)
                            {
                                case "name": name = String(ref reader); break;
                                case "id": id = reader.GetInt64(); break;
                                case "online": online = reader.GetBoolean(); break;
                                case "map": map = String(ref reader); break;
                                case "dead": dead = reader.GetBoolean(); break;
                                default: reader.Skip(); break;
                            }
                        }
                        partner = new DuoPartnerRecord(name ?? throw Bad(), id, online, map, dead);
                        break;
                    }
                case "affinity": affinity = reader.GetInt64(); break;
                case "level": level = reader.GetInt32(); break;
                case "level_name": levelName = String(ref reader); break;
                case "level_at": levelAt = reader.GetInt64(); break;
                case "next_at": nextAt = reader.GetInt64(); break;
                case "today": today = reader.GetInt32(); break;
                case "cap": cap = reader.GetInt32(); break;
                case "checked_in": checkedIn = reader.GetBoolean(); break;
                case "rebond_ms": rebondMs = reader.GetInt64(); break;
                case "unlocks":
                    if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                    {
                        if (reader.TokenType != JsonTokenType.StartObject) throw Bad();
                        string? kind = null, name = null;
                        var needs = 0;
                        var unlocked = false;
                        long cooldownMs = 0;
                        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                        {
                            var field = reader.GetString();
                            reader.Read();
                            switch (field)
                            {
                                case "kind": kind = String(ref reader); break;
                                case "name": name = String(ref reader); break;
                                case "level": needs = reader.GetInt32(); break;
                                case "unlocked": unlocked = reader.GetBoolean(); break;
                                case "cooldown_ms": cooldownMs = reader.GetInt64(); break;
                                default: reader.Skip(); break;
                            }
                        }
                        unlocks.Add(new DuoUnlockRecord(kind ?? throw Bad(), name ?? string.Empty, needs, unlocked, cooldownMs));
                    }
                    break;
                default: reader.Skip(); break;
            }
        }
        return new DuoMessage(partner, affinity, level, levelName, levelAt, nextAt, today, cap, checkedIn, unlocks, rebondMs);
    }

    private static DuoListMessage ReadDuoList(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartObject) throw Bad();
        var page = 0;
        var more = false;
        var entries = new List<DuoListEntryRecord>();
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var key = reader.GetString();
            reader.Read();
            switch (key)
            {
                case "page": page = reader.GetInt32(); break;
                case "more": more = reader.GetBoolean(); break;
                case "entries":
                    if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                    {
                        var card = ReadDuoCard(ref reader, out var id, out var name);
                        entries.Add(new DuoListEntryRecord(id ?? throw Bad(), name ?? throw Bad(), card));
                    }
                    break;
                default: reader.Skip(); break;
            }
        }
        return new DuoListMessage(page, more, entries);
    }

    /// <summary>A string, or null for a JSON null; anything else is malformed.</summary>
    private static string? String(ref Utf8JsonReader reader) =>
        reader.TokenType switch
        {
            JsonTokenType.String => reader.GetString(),
            JsonTokenType.Null => null,
            _ => throw Bad(),
        };

    /// <summary><c>[x,y]</c> as a cell, or null for a JSON null; anything else (other lengths, non-integers) is malformed.</summary>
    private static GridCell? Cell(ref Utf8JsonReader reader)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        if (reader.TokenType != JsonTokenType.StartArray) throw Bad();
        if (!reader.Read() || reader.TokenType != JsonTokenType.Number || !reader.TryGetInt32(out var x)) throw Bad();
        if (!reader.Read() || reader.TokenType != JsonTokenType.Number || !reader.TryGetInt32(out var y)) throw Bad();
        if (!reader.Read() || reader.TokenType != JsonTokenType.EndArray) throw Bad();
        return new GridCell(x, y);
    }

    private static JsonException Bad() => new("malformed");

    private static ReadResult<T> Fail<T>(string reason) where T : class => new(null, reason);

    private sealed class UnknownTypeException : Exception;
}
