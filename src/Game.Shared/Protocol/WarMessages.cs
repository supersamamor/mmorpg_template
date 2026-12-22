using System.Collections.Generic;

namespace Game.Shared.Protocol
{
    // ---- records (T-1026): display data only ----------------------------------------------------------------------------------------------------

    /// <summary>The reader's guild's match in a war (T-1026), in a <see cref="WarRecord"/>.</summary>
    /// <param name="Opponent">The other guild's name.</param>
    /// <param name="Team">The reader's guild's team: 1 or 2.</param>
    /// <param name="Own">Fighters of the reader's guild inside now.</param>
    /// <param name="Other">Fighters of the other guild inside now.</param>
    /// <param name="Inside">True when the reader has a place in the match.</param>
    /// <param name="Over">True once the match has ended.</param>
    public sealed record WarMatchRecord(string Opponent, int Team, int Own, int Other, bool Inside = false, bool Over = false);

    /// <summary>One war in a <see cref="WarMessage"/> (T-1026).</summary>
    /// <param name="Id">The war (<c>war.*</c>).</param>
    /// <param name="Name">Its display name.</param>
    /// <param name="Description">Its display description.</param>
    /// <param name="MapName">The display name of the map it is fought on.</param>
    /// <param name="Phase">A "War phases" term.</param>
    /// <param name="Seconds">Seconds until the phase ends (the sign-up closes, the match's time is over); 0 when the phase has no end known.</param>
    /// <param name="TeamSize">The most fighters a guild has inside at once.</param>
    /// <param name="Guilds">How many guilds are signed up (in the sign-up) or fight (in the match).</param>
    /// <param name="SignedUp">True when the reader's guild is signed up.</param>
    /// <param name="Match">The reader's guild's match, or null: none (yet), or it was the odd one out.</param>
    public sealed record WarRecord(string Id, string Name, string Description, string MapName, string Phase, long Seconds, int TeamSize, int Guilds, bool SignedUp = false,
        WarMatchRecord? Match = null);

    /// <summary>One capture point in a <see cref="WarMatchMessage"/> (T-1026).</summary>
    /// <param name="Number">The point's number, from 1: the <c>capture</c> zones of the map in the order the client's bundle lists them.</param>
    /// <param name="Holder">The team that holds it: 1 or 2; 0: nobody.</param>
    /// <param name="Contested">True when fighters of both teams stand in it.</param>
    public sealed record WarPointRecord(int Number, int Holder, bool Contested = false);

    /// <summary>A fighter of the reader's match (T-1026): which team an entity is on, so the client can mark friend and foe. Both teams' fighters inside.</summary>
    /// <param name="Entity">The entity id.</param>
    /// <param name="Team">1 or 2.</param>
    public sealed record WarFighterRecord(long Entity, int Team);

    /// <summary>One item of a reward in a <see cref="WarResultMessage"/> (T-1026).</summary>
    /// <param name="ItemId">The item (<c>item.*</c>).</param>
    /// <param name="Count">How many.</param>
    public sealed record WarRewardItemRecord(string ItemId, int Count);

    // ---- client to server ---------------------------------------------------------------------------------------------------------------

    /// <summary><c>war_look</c> (T-1026): <c>{"type":"war_look"}</c>. Asks for the wars as they stand; answered with a <see cref="WarMessage"/>.</summary>
    public sealed record WarLookMessage : ClientMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.WarLook;
    }

    /// <summary><c>war_signup</c> (T-1026): <c>{"type":"war_signup","war":"war.hostile_takeover"}</c>. The guild's leader signs the guild up.</summary>
    public sealed record WarSignUpMessage(string War) : ClientMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.WarSignUp;
    }

    /// <summary><c>war_withdraw</c> (T-1026): <c>{"type":"war_withdraw","war":"war.hostile_takeover"}</c>. The guild's leader takes the sign-up back while it is open.</summary>
    public sealed record WarWithdrawMessage(string War) : ClientMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.WarWithdraw;
    }

    /// <summary><c>war_join</c> (T-1026): <c>{"type":"war_join","war":"war.hostile_takeover"}</c>. Enter the guild's match, while its team has room.</summary>
    public sealed record WarJoinMessage(string War) : ClientMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.WarJoin;
    }

    /// <summary><c>war_leave</c> (T-1026): <c>{"type":"war_leave"}</c>. Leave the match the character is in; it is put at the map's exit and its place is free.</summary>
    public sealed record WarLeaveMessage : ClientMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.WarLeave;
    }

    // ---- server to client, own only ----------------------------------------------------------------------------------------------------

    /// <summary><c>war</c> (T-1026): the wars as they stand for this character, after a <c>war_look</c> and whenever its guild's part changes.</summary>
    /// <param name="Guild">The name of the reader's guild, or null when it is in none.</param>
    /// <param name="Leader">True when the reader may sign its guild up.</param>
    /// <param name="Wars">Every war, in id order.</param>
    public sealed record WarMessage(string? Guild, bool Leader, IReadOnlyList<WarRecord> Wars) : ServerMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.War;
    }

    /// <summary>
    /// <c>war_match</c> (T-1026): the match this character is inside, when it arrives and whenever a score, a point or the roster changes (at most once a pulse).
    /// What a fighter may see: both scores, who holds each point, the time left, and which entity is on which team.
    /// </summary>
    /// <param name="War">The war (<c>war.*</c>).</param>
    /// <param name="Team">The reader's team: 1 or 2.</param>
    /// <param name="First">Team 1's score.</param>
    /// <param name="Second">Team 2's score.</param>
    /// <param name="Target">The score that wins.</param>
    /// <param name="Seconds">Seconds of the match left.</param>
    /// <param name="Points">The capture points, by number.</param>
    /// <param name="Fighters">Who is inside, by entity id; null when nobody came or went since the last message (the client keeps the list it has).</param>
    public sealed record WarMatchMessage(string War, int Team, long First, long Second, int Target, long Seconds, IReadOnlyList<WarPointRecord> Points,
        IReadOnlyList<WarFighterRecord>? Fighters = null) : ServerMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.WarMatch;
    }

    /// <summary><c>war_result</c> (T-1026): the match this character was inside has ended, with what it was paid.</summary>
    /// <param name="War">The war (<c>war.*</c>).</param>
    /// <param name="Outcome">A "War outcomes" term, for the reader's team.</param>
    /// <param name="Team">The reader's team.</param>
    /// <param name="First">Team 1's final score.</param>
    /// <param name="Second">Team 2's final score.</param>
    /// <param name="Reward">A "War reward states" term.</param>
    /// <param name="Currency">The currency paid.</param>
    /// <param name="Items">The items paid.</param>
    public sealed record WarResultMessage(string War, string Outcome, int Team, long First, long Second, string Reward, long Currency, IReadOnlyList<WarRewardItemRecord> Items) : ServerMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.WarResult;
    }

    /// <summary><c>war_notice</c> (T-1026): <c>{"type":"war_notice","notice":"paired","war":"war.hostile_takeover","name":"Night Owls"}</c>. News the state alone does not carry.</summary>
    /// <param name="Notice">A "War notices" term.</param>
    /// <param name="War">The war it is about (<c>war.*</c>), when it is about one.</param>
    /// <param name="Name">A display name it is about (the war's, or the other guild's for <c>paired</c>), when there is one.</param>
    public sealed record WarNoticeMessage(string Notice, string? War = null, string? Name = null) : ServerMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.WarNotice;
    }

    /// <summary><c>war_refused</c> (T-1026, own only): <c>{"type":"war_refused","intent":"war_join","reason":"team_full"}</c>.</summary>
    /// <param name="Intent">The message type that was refused.</param>
    /// <param name="Reason">A "War reasons" term.</param>
    /// <param name="RetryAfterSeconds">For <c>rate_limited</c>: when the next may go.</param>
    public sealed record WarRefusedMessage(string Intent, string Reason, long? RetryAfterSeconds = null) : ServerMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.WarRefused;
    }
}
