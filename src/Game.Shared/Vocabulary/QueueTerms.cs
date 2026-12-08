namespace Game.Shared.Vocabulary
{
    /// <summary>What a job does in a group (T-1021, <c>JobDef.role</c>): what the dungeon queue fills a composition with. VOCABULARY.md: "Job roles".</summary>
    public static class JobRoles
    {
        /// <summary><c>tank</c>: stands in front and takes the hits.</summary>
        public const string Tank = "tank";

        /// <summary><c>healer</c>: keeps the group alive.</summary>
        public const string Healer = "healer";

        /// <summary><c>damage</c>: brings the enemy down (the default).</summary>
        public const string Damage = "damage";

        /// <summary><c>support</c>: strengthens the group or weakens the enemy.</summary>
        public const string Support = "support";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(Tank, Healer, Damage, Support);
    }

    /// <summary>What a slot of a queue's composition takes (T-1021, <c>MapDef.queue.composition[].role</c>): a "Job roles" term, or <c>any</c>. VOCABULARY.md: "Queue slot roles".</summary>
    public static class QueueSlotRoles
    {
        /// <summary><c>any</c>: a slot a job of any role fills.</summary>
        public const string Any = "any";

        /// <summary>Every term in this category, in documentation order: the job roles, then <c>any</c>.</summary>
        public static readonly VocabularySet All = new VocabularySet(JobRoles.Tank, JobRoles.Healer, JobRoles.Damage, JobRoles.Support, Any);
    }

    /// <summary>Where a character stands with the dungeon queue (T-1021): the <c>state</c> of a <c>queue</c> message. VOCABULARY.md: "Queue states".</summary>
    public static class QueueStates
    {
        /// <summary><c>idle</c>: not queued.</summary>
        public const string Idle = "idle";

        /// <summary><c>queued</c>: waiting for a group.</summary>
        public const string Queued = "queued";

        /// <summary><c>matched</c>: a group was found; every member is asked to confirm.</summary>
        public const string Matched = "matched";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(Idle, Queued, Matched);
    }

    /// <summary>Why the server refused a queue intent (T-1021, VOCABULARY.md "Queue reasons"): the <c>reason</c> of a <c>queue_refused</c>, and why a dungeon is closed to a character in a <c>queue</c> message.</summary>
    public static class QueueReasons
    {
        /// <summary><c>already_queued</c>: this character (or a member of its party) is in the queue already.</summary>
        public const string AlreadyQueued = "already_queued";

        /// <summary><c>not_queued</c>: there is nothing to leave.</summary>
        public const string NotQueued = "not_queued";

        /// <summary><c>not_leader</c>: a party is queued by its leader.</summary>
        public const string NotLeader = "not_leader";

        /// <summary><c>member_away</c>: a member of the party does not play now (<c>name</c> says who).</summary>
        public const string MemberAway = "member_away";

        /// <summary><c>no_dungeon</c>: a map asked for has no queue, or the content has none at all.</summary>
        public const string NoDungeon = "no_dungeon";

        /// <summary><c>level</c>: the character's base level (or a member's: <c>name</c>) is outside the dungeon's range.</summary>
        public const string Level = "level";

        /// <summary><c>locked_out</c>: the character (or a member: <c>name</c>) has cleared the dungeon since the last daily reset.</summary>
        public const string LockedOut = "locked_out";

        /// <summary><c>in_instance</c>: the character (or a member: <c>name</c>) is inside a private instance.</summary>
        public const string InInstance = "in_instance";

        /// <summary><c>party_too_large</c>: the party does not fit the dungeon's composition (too many members, or too many of one role).</summary>
        public const string PartyTooLarge = "party_too_large";

        /// <summary><c>no_match</c>: there is no group to confirm: none was found, or it is gone.</summary>
        public const string NoMatch = "no_match";

        /// <summary><c>rate_limited</c>: too many queue requests in a short time; <c>retry_after</c> says when the next may go.</summary>
        public const string RateLimited = "rate_limited";

        /// <summary><c>unavailable</c>: the world could not say in time who the character is (it is between maps); try again.</summary>
        public const string Unavailable = "unavailable";

        /// <summary>Every reason, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(AlreadyQueued, NotQueued, NotLeader, MemberAway, NoDungeon, Level, LockedOut, InInstance, PartyTooLarge, NoMatch, RateLimited, Unavailable);
    }

    /// <summary>What a <c>queue_notice</c> tells (T-1021, VOCABULARY.md "Queue notices"): news the <c>queue</c> message alone does not carry.</summary>
    public static class QueueNotices
    {
        /// <summary><c>queued</c>: the character (its party) is in the queue.</summary>
        public const string Queued = "queued";

        /// <summary><c>left</c>: it left the queue (its own leave, or its leader's).</summary>
        public const string Left = "left";

        /// <summary><c>requeued</c>: the group it was asked to confirm fell through (somebody declined or did not answer); it is back at its place in the queue.</summary>
        public const string Requeued = "requeued";

        /// <summary><c>dropped</c>: it declined a group or did not answer in time, and is out of the queue.</summary>
        public const string Dropped = "dropped";

        /// <summary><c>job_changed</c>: it (or a member of its party) changed job, and is out of the queue: a place in the queue is a role's.</summary>
        public const string JobChanged = "job_changed";

        /// <summary><c>party_changed</c>: its party changed while queued (a member joined or left, a new leader), and is out of the queue.</summary>
        public const string PartyChanged = "party_changed";

        /// <summary><c>in_instance</c>: it (or a member) walked into a private instance, and is out of the queue.</summary>
        public const string InInstance = "in_instance";

        /// <summary><c>entering</c>: everyone confirmed; the party is made and on its way in.</summary>
        public const string Entering = "entering";

        /// <summary><c>bonus_on</c>: the character carries the short-role bonus on this run (<c>name</c>: the bonus's display name).</summary>
        public const string BonusOn = "bonus_on";

        /// <summary><c>bonus_off</c>: the run is over for it (it left the instance): the bonus is gone.</summary>
        public const string BonusOff = "bonus_off";

        /// <summary><c>bonus_lost</c>: it did not enter in time, or changed job after the match: the bonus is gone.</summary>
        public const string BonusLost = "bonus_lost";

        /// <summary><c>not_entered</c>: it was dead or in combat until the time to enter ran out; it may still walk in through the dungeon's door.</summary>
        public const string NotEntered = "not_entered";

        /// <summary>Every notice, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(Queued, Left, Requeued, Dropped, JobChanged, PartyChanged, InInstance, Entering, BonusOn, BonusOff, BonusLost, NotEntered);
    }
}
