using System.Collections.Generic;

namespace Game.Shared.Protocol
{
    // ---- records (T-1021): display data only ----------------------------------------------------------------------------------------------------

    /// <summary>One line of a dungeon's composition in a <see cref="QueueMessage"/> (T-1021): a "Queue slot roles" term and how many a full group has.</summary>
    public sealed record QueueSlotRecord(string Role, int Count);

    /// <summary>One dungeon of the queue in a <see cref="QueueMessage"/> (T-1021).</summary>
    /// <param name="Id">The map (<c>map.*</c>).</param>
    /// <param name="Name">Its display name.</param>
    /// <param name="Needs">What a full group is made of.</param>
    /// <param name="MinLevel">The lowest base level that may queue.</param>
    /// <param name="MaxLevel">The highest, or 0 for none.</param>
    /// <param name="Short">The roles in short supply in this dungeon's queue now ("Job roles" terms): who queues as one carries the bonus if matched.</param>
    /// <param name="Queued">True when this character is queued for it.</param>
    /// <param name="Closed">Why this character cannot queue for it now (a "Queue reasons" term: <c>level</c>, <c>locked_out</c>, <c>party_too_large</c>), or null.</param>
    public sealed record QueueDungeonRecord(string Id, string Name, IReadOnlyList<QueueSlotRecord> Needs, int MinLevel, int MaxLevel, IReadOnlyList<string> Short, bool Queued, string? Closed);

    /// <summary>The short-role bonus as a player is shown it (T-1021): its name and one line of text from the content. No number a client could act on.</summary>
    public sealed record QueueBonusRecord(string Name, string? Text);

    // ---- client to server: intents only ----------------------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>queue_join</c> (T-1021): <c>{"type":"queue_join","dungeons":["map.after_hours_floor"]}</c>. Queues this character, or the party it leads, for the maps
    /// listed; none listed means any dungeon it may enter. Refused with a <see cref="QueueRefusedMessage"/>.
    /// </summary>
    public sealed record QueueJoinMessage(IReadOnlyList<string> Dungeons) : ClientMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.QueueJoin;
    }

    /// <summary><c>queue_leave</c> (T-1021): <c>{"type":"queue_leave"}</c>. Leaves the queue (a party's leader takes the party out).</summary>
    public sealed record QueueLeaveMessage : ClientMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.QueueLeave;
    }

    /// <summary><c>queue_answer</c> (T-1021): <c>{"type":"queue_answer","accept":true}</c>. Confirms or declines the group this character was found (<see cref="QueueMatchMessage"/>).</summary>
    public sealed record QueueAnswerMessage(bool Accept) : ClientMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.QueueAnswer;
    }

    /// <summary><c>queue_look</c> (T-1021): <c>{"type":"queue_look"}</c>. Asks for the queue as it stands (the panel was opened); answered with a <see cref="QueueMessage"/>.</summary>
    public sealed record QueueLookMessage : ClientMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.QueueLook;
    }

    // ---- server to client ------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>queue</c> (T-1021, own only): the dungeon queue as this character sees it:
    /// <c>{"type":"queue","queue":{"state":"queued","role":"tank","waited":12,"dungeons":[{"id":"map.x","name":"X","needs":[{"role":"tank","count":1}],"min":10,"max":0,"short":["tank"],"queued":true}],"offer":{"name":"Hazard Pay","text":".."},"bonus":{"name":"Hazard Pay","text":".."}}}</c>.
    /// Sent after a <c>queue_look</c>, whenever the character's place in the queue changes, and with a welcome while it is queued or carries the bonus.
    /// </summary>
    /// <param name="State">A "Queue states" term.</param>
    /// <param name="Role">The role this character's job fills (a "Job roles" term), or null while the server has not looked.</param>
    /// <param name="WaitedSeconds">How long it has been queued, in whole seconds; 0 when idle.</param>
    /// <param name="Dungeons">Every dungeon with a queue, in id order.</param>
    /// <param name="Offer">What a short role gets, for the marks' legend; null when the content has no such bonus.</param>
    /// <param name="Bonus">The bonus this character carries on the run it is in now; null when it carries none.</param>
    public sealed record QueueMessage(string State, string? Role, long WaitedSeconds, IReadOnlyList<QueueDungeonRecord> Dungeons, QueueBonusRecord? Offer, QueueBonusRecord? Bonus) : ServerMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.Queue;
    }

    /// <summary>
    /// <c>queue_match</c> (T-1021, each member of a found group): <c>{"type":"queue_match","queue":{"id":"map.x","name":"X","expires_in":30,"size":5,"bonus":true}}</c>.
    /// Answer with <see cref="QueueAnswerMessage"/> within <paramref name="ExpiresInSeconds"/>.
    /// </summary>
    /// <param name="Id">The dungeon (<c>map.*</c>).</param>
    /// <param name="Name">Its display name.</param>
    /// <param name="ExpiresInSeconds">How long there is to answer.</param>
    /// <param name="Size">How many characters the group has.</param>
    /// <param name="Bonus">True when this character will carry the short-role bonus on this run.</param>
    public sealed record QueueMatchMessage(string Id, string Name, long ExpiresInSeconds, int Size, bool Bonus) : ServerMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.QueueMatch;
    }

    /// <summary><c>queue_notice</c> (T-1021): <c>{"type":"queue_notice","notice":"requeued"}</c>. News a <see cref="QueueMessage"/> alone does not carry.</summary>
    /// <param name="Notice">A "Queue notices" term.</param>
    /// <param name="Name">A display name it is about (the dungeon's, the bonus's), when there is one.</param>
    public sealed record QueueNoticeMessage(string Notice, string? Name = null) : ServerMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.QueueNotice;
    }

    /// <summary><c>queue_refused</c> (T-1021, own only): <c>{"type":"queue_refused","intent":"queue_join","reason":"locked_out","name":"Bo"}</c>.</summary>
    /// <param name="Intent">The message type that was refused.</param>
    /// <param name="Reason">A "Queue reasons" term.</param>
    /// <param name="RetryAfterSeconds">For <c>rate_limited</c>: when the next may go.</param>
    /// <param name="Name">The party member it is about, when it is not the sender.</param>
    public sealed record QueueRefusedMessage(string Intent, string Reason, long? RetryAfterSeconds = null, string? Name = null) : ServerMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.QueueRefused;
    }
}
