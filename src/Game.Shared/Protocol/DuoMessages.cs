using System.Collections.Generic;

namespace Game.Shared.Protocol
{
    // ---- records (T-1019): display data only --------------------------------------------------------------------------------------------------

    /// <summary>One choice of a profile card's field (T-1019): its id and its display name, from <c>balance.yaml</c> <c>duo</c>.</summary>
    public sealed record DuoOptionRecord(string Id, string Name);

    /// <summary>
    /// A profile card (T-1019): option ids only, never free text. Each of the three single fields is an option id or null (not said); <paramref name="Tags"/> are
    /// department tag ids.
    /// </summary>
    /// <param name="Playstyle">A <c>playstyle.*</c> option, or null.</param>
    /// <param name="Shift">A <c>shift.*</c> option, or null.</param>
    /// <param name="Voice">A <c>voice.*</c> option, or null.</param>
    /// <param name="Tags">The <c>dept.*</c> tags.</param>
    /// <param name="Looking">True when its owner is looking for a duo (and so is on the discover list while it has no bond).</param>
    public sealed record DuoCardRecord(string? Playstyle, string? Shift, string? Voice, IReadOnlyList<string> Tags, bool Looking);

    /// <summary>The partner in a <see cref="DuoMessage"/> (T-1019): its name, and while it plays its entity id, its map and whether it is dead. No cell: the teleport is the server's.</summary>
    public sealed record DuoPartnerRecord(string Name, long? Id, bool Online, string? Map, bool Dead);

    /// <summary>One thing a bond's level unlocks, in a <see cref="DuoMessage"/> (T-1019).</summary>
    /// <param name="Kind">A "Duo unlocks" term.</param>
    /// <param name="Name">Its display name (the teleport's, the status's, the skill's).</param>
    /// <param name="Level">The level that unlocks it.</param>
    /// <param name="Unlocked">True when the bond has that level.</param>
    /// <param name="CooldownMs">For the teleport and the revive: how long until this character may use it again, in milliseconds; 0 when ready.</param>
    public sealed record DuoUnlockRecord(string Kind, string Name, int Level, bool Unlocked, long CooldownMs);

    /// <summary>One card of the discover list (T-1019): a playing character that is looking for a duo.</summary>
    public sealed record DuoListEntryRecord(long Id, string Name, DuoCardRecord Card);

    // ---- client to server: intents only --------------------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>duo_card</c> (T-1019): store this character's profile card:
    /// <c>{"type":"duo_card","playstyle":"playstyle.chill","shift":"shift.night","voice":"voice.sometimes","tags":["dept.finance"],"looking":true}</c>. A field left out is
    /// "not said". Refused <c>invalid_card</c> for anything the content does not list.
    /// </summary>
    public sealed record DuoCardMessage(DuoCardRecord Card) : ClientMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.DuoCard;
    }

    /// <summary><c>duo_discover</c> (T-1019): <c>{"type":"duo_discover","page":0}</c>. Asks for one page of the characters looking for a duo; answered with <see cref="DuoListMessage"/>.</summary>
    public sealed record DuoDiscoverMessage(int Page) : ClientMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.DuoDiscover;
    }

    /// <summary>
    /// <c>duo_ask</c> (T-1019): ask a character to bond, by name (<c>{"type":"duo_ask","name":"Bo"}</c>) or by its entity id from the discover list
    /// (<c>{"type":"duo_ask","target":43}</c>): exactly one of the two.
    /// </summary>
    public sealed record DuoAskMessage(string? Name, long? Target) : ClientMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.DuoAsk;
    }

    /// <summary><c>duo_answer</c> (T-1019): <c>{"type":"duo_answer","accept":true}</c>. Answers the ask this character has (<see cref="DuoAskedMessage"/>).</summary>
    public sealed record DuoAnswerMessage(bool Accept) : ClientMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.DuoAnswer;
    }

    /// <summary><c>duo_break</c> (T-1019): <c>{"type":"duo_break"}</c>. Breaks this character's bond at once; the other side is not asked.</summary>
    public sealed record DuoBreakMessage : ClientMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.DuoBreak;
    }

    /// <summary><c>duo_check_in</c> (T-1019): <c>{"type":"duo_check_in"}</c>. Checks in with the partner, who must be near.</summary>
    public sealed record DuoCheckInMessage : ClientMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.DuoCheckIn;
    }

    /// <summary><c>duo_teleport</c> (T-1019): <c>{"type":"duo_teleport"}</c>. Teleports to the partner, once the bond's level unlocked it.</summary>
    public sealed record DuoTeleportMessage : ClientMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.DuoTeleport;
    }

    /// <summary><c>duo_revive</c> (T-1019): <c>{"type":"duo_revive"}</c>. Revives the dead partner, who must be near, once the bond's level unlocked it.</summary>
    public sealed record DuoReviveMessage : ClientMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.DuoRevive;
    }

    // ---- server to client ----------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>duo_profile</c> (T-1019, own only): what a card may say and this character's own card, at every welcome and after it stored one:
    /// <c>{"type":"duo_profile","duo":{"playstyles":[{"id":"playstyle.chill","name":"Chill"}],"shifts":[...],"voices":[...],"tags":[...],"max_tags":3,"card":{"playstyle":"playstyle.chill","looking":true}}}</c>.
    /// A duo message's own data is under <c>duo</c>, so its keys never meet another message's.
    /// </summary>
    public sealed record DuoProfileMessage(IReadOnlyList<DuoOptionRecord> Playstyles, IReadOnlyList<DuoOptionRecord> Shifts, IReadOnlyList<DuoOptionRecord> Voices,
        IReadOnlyList<DuoOptionRecord> Tags, int MaxTags, DuoCardRecord Card) : ServerMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.DuoProfile;
    }

    /// <summary>
    /// <c>duo</c> (T-1019, own only): the bond as it is now, at every welcome and after every change:
    /// <c>{"type":"duo","duo":{"partner":{"name":"Bo","id":43,"online":true,"map":"map.plaza"},"affinity":120,"level":2,"level_name":"Lunch Buddies","level_at":100,"next_at":300,"today":14,"checked_in":true,"cap":60,"unlocks":[{"kind":"teleport","name":"Sabay Uwi","level":3}]}}</c>
    /// (<c>online</c>, <c>dead</c>, <c>checked_in</c> and <c>unlocked</c> only when true, <c>cooldown_ms</c> only while it runs).
    /// No bond: <c>{"type":"duo","duo":{"cap":60,"unlocks":[...]}}</c> (the unlocks still say what a bond would bring), with <c>rebond_ms</c> while a broken bond's wait runs.
    /// </summary>
    /// <param name="Partner">The partner, or null when this character has no bond.</param>
    /// <param name="Affinity">The bond's affinity.</param>
    /// <param name="Level">The bond's level (1-based); 0 without a bond.</param>
    /// <param name="LevelName">The level's display name, or null.</param>
    /// <param name="LevelAt">The affinity the level started at.</param>
    /// <param name="NextAt">The affinity the next level starts at, or null at the last.</param>
    /// <param name="Today">The points counted today, before any bonus.</param>
    /// <param name="Cap">The most points a day counts.</param>
    /// <param name="CheckedIn">True when the two checked in today.</param>
    /// <param name="Unlocks">What the levels unlock, in "Duo unlocks" order.</param>
    /// <param name="RebondMs">Without a bond: how long until this character may bond again, in milliseconds; 0 when it may.</param>
    public sealed record DuoMessage(DuoPartnerRecord? Partner, long Affinity, int Level, string? LevelName, long LevelAt, long? NextAt, int Today, int Cap, bool CheckedIn,
        IReadOnlyList<DuoUnlockRecord> Unlocks, long RebondMs) : ServerMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.Duo;
    }

    /// <summary>
    /// <c>duo_list</c> (T-1019, the asker only): one page of the discover list, by name:
    /// <c>{"type":"duo_list","duo":{"page":0,"entries":[{"id":43,"name":"Bo","playstyle":"playstyle.chill","tags":["dept.finance"]}]}}</c>; <c>"more":true</c> when a page follows.
    /// </summary>
    public sealed record DuoListMessage(int Page, bool More, IReadOnlyList<DuoListEntryRecord> Entries) : ServerMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.DuoList;
    }

    /// <summary><c>duo_asked</c> (T-1019, the asked only): <c>{"type":"duo_asked","from":42,"name":"Ada","expires_in":30}</c>. Answer with <see cref="DuoAnswerMessage"/>.</summary>
    public sealed record DuoAskedMessage(long From, string Name, long ExpiresInSeconds) : ServerMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.DuoAsked;
    }

    /// <summary><c>duo_notice</c> (T-1019): <c>{"type":"duo_notice","notice":"declined","name":"Bo"}</c>. News a <see cref="DuoMessage"/> alone does not carry.</summary>
    /// <param name="Notice">A "Duo notices" term.</param>
    /// <param name="Name">The character (or, for <c>level_up</c>, the level) it is about, when there is one.</param>
    public sealed record DuoNoticeMessage(string Notice, string? Name = null) : ServerMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.DuoNotice;
    }

    /// <summary><c>duo_refused</c> (T-1019, own only): <c>{"type":"duo_refused","intent":"duo_ask","reason":"already_bonded","name":"Bo"}</c>. Nothing changed.</summary>
    /// <param name="Intent">The message refused: a <c>duo_*</c> client type.</param>
    /// <param name="Reason">A "Duo reasons" term.</param>
    /// <param name="RetryAfterSeconds">For <c>rate_limited</c>, <c>cooldown</c> and <c>on_cooldown</c>: seconds until the next may go.</param>
    /// <param name="Name">The character it was about, when there is one.</param>
    public sealed record DuoRefusedMessage(string Intent, string Reason, long? RetryAfterSeconds = null, string? Name = null) : ServerMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.DuoRefused;
    }
}
