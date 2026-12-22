namespace Game.Shared.Vocabulary
{
    /// <summary>Who is hostile to whom on a map (T-1026, <c>MapDef.hostility</c>, ADR-007). VOCABULARY.md: "Map hostility".</summary>
    public static class MapHostility
    {
        /// <summary><c>none</c>: players never fight players (the default).</summary>
        public const string None = "none";

        /// <summary><c>teams</c>: players of different teams are enemies; players of one team, and players with no team, are allies as everywhere.</summary>
        public const string Teams = "teams";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(None, Teams);
    }

    /// <summary>Where a war stands (T-1026): the <c>phase</c> of a war in the <c>war</c> message. VOCABULARY.md: "War phases".</summary>
    public static class WarPhases
    {
        /// <summary><c>idle</c>: nothing is on; the war begins the next time its schedule becomes active.</summary>
        public const string Idle = "idle";

        /// <summary><c>signup</c>: guild leaders may sign their guild up.</summary>
        public const string SignUp = "signup";

        /// <summary><c>match</c>: the guilds are paired and their matches run.</summary>
        public const string Match = "match";

        /// <summary><c>over</c>: every match has ended; the war waits for its schedule to end.</summary>
        public const string Over = "over";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(Idle, SignUp, Match, Over);
    }

    /// <summary>How a match ended for one team (T-1026): in <c>WarMatchEnded</c> and the <c>war_result</c> message. VOCABULARY.md: "War outcomes".</summary>
    public static class WarOutcomes
    {
        /// <summary><c>win</c>: the team reached the score first, or had the higher score when the time was over.</summary>
        public const string Win = "win";

        /// <summary><c>loss</c>: the other team won.</summary>
        public const string Loss = "loss";

        /// <summary><c>tie</c>: equal scores when the time was over.</summary>
        public const string Tie = "tie";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(Win, Loss, Tie);
    }

    /// <summary>What a fighter's reward was (T-1026): the <c>reward.state</c> of the <c>war_result</c> message. VOCABULARY.md: "War reward states".</summary>
    public static class WarRewardStates
    {
        /// <summary><c>full</c>: what the content says.</summary>
        public const string Full = "full";

        /// <summary><c>reduced</c>: cut, because a side had too few fighters or the two guilds had met that day already.</summary>
        public const string Reduced = "reduced";

        /// <summary><c>withheld</c>: nothing, for the same reasons at 0 percent.</summary>
        public const string Withheld = "withheld";

        /// <summary><c>bag_full</c>: the bag could not take the items; the currency alone was paid.</summary>
        public const string BagFull = "bag_full";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(Full, Reduced, Withheld, BagFull);
    }

    /// <summary>Why the server refused a war intent (T-1026): the <c>reason</c> of <c>war_refused</c>. VOCABULARY.md: "War reasons".</summary>
    public static class WarReasons
    {
        /// <summary><c>unknown_war</c>: no war with this id.</summary>
        public const string UnknownWar = "unknown_war";

        /// <summary><c>no_guild</c>: the character is in no guild.</summary>
        public const string NoGuild = "no_guild";

        /// <summary><c>not_leader</c>: only the guild's leader signs it up or withdraws it.</summary>
        public const string NotLeader = "not_leader";

        /// <summary><c>not_open</c>: the sign-up is not open.</summary>
        public const string NotOpen = "not_open";

        /// <summary><c>already_signed_up</c>: the guild is signed up already.</summary>
        public const string AlreadySignedUp = "already_signed_up";

        /// <summary><c>not_signed_up</c>: the guild is not signed up.</summary>
        public const string NotSignedUp = "not_signed_up";

        /// <summary><c>not_running</c>: no match of this war runs now.</summary>
        public const string NotRunning = "not_running";

        /// <summary><c>no_match</c>: the guild has no match in this war (it did not sign up, or it was the odd one out).</summary>
        public const string NoMatch = "no_match";

        /// <summary><c>match_over</c>: the guild's match has ended.</summary>
        public const string MatchOver = "match_over";

        /// <summary><c>team_full</c>: the team has as many fighters inside as the war allows.</summary>
        public const string TeamFull = "team_full";

        /// <summary><c>already_inside</c>: the character has a place in the match already.</summary>
        public const string AlreadyInside = "already_inside";

        /// <summary><c>not_inside</c>: the character has no place in a match to leave.</summary>
        public const string NotInside = "not_inside";

        /// <summary><c>dead</c>: a dead character does not join; it respawns first.</summary>
        public const string Dead = "dead";

        /// <summary><c>in_combat</c>: the character is in combat.</summary>
        public const string InCombat = "in_combat";

        /// <summary><c>stall_open</c>: the character's vending stall is open.</summary>
        public const string StallOpen = "stall_open";

        /// <summary><c>risk_on</c>: a risk mode is on, or its pouch holds something: a death inside would lose it.</summary>
        public const string RiskOn = "risk_on";

        /// <summary><c>in_instance</c>: the character stands in a private instance.</summary>
        public const string InInstance = "in_instance";

        /// <summary><c>rate_limited</c>: too many war messages in a short time.</summary>
        public const string RateLimited = "rate_limited";

        /// <summary><c>unavailable</c>: the world could not take the character in now (it is between maps, or no instance is free).</summary>
        public const string Unavailable = "unavailable";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(UnknownWar, NoGuild, NotLeader, NotOpen, AlreadySignedUp, NotSignedUp, NotRunning, NoMatch, MatchOver, TeamFull,
            AlreadyInside, NotInside, Dead, InCombat, StallOpen, RiskOn, InInstance, RateLimited, Unavailable);
    }

    /// <summary>What a <c>war_notice</c> says (T-1026). VOCABULARY.md: "War notices".</summary>
    public static class WarNotices
    {
        /// <summary><c>signup_open</c>: a war's sign-up opened.</summary>
        public const string SignUpOpen = "signup_open";

        /// <summary><c>signed_up</c>: the guild is signed up.</summary>
        public const string SignedUp = "signed_up";

        /// <summary><c>withdrawn</c>: the guild's sign-up was taken back.</summary>
        public const string Withdrawn = "withdrawn";

        /// <summary><c>paired</c>: the guild's match begins; <c>name</c> is the other guild.</summary>
        public const string Paired = "paired";

        /// <summary><c>bye</c>: the guild was the odd one out: it has no match this time, and nothing was taken.</summary>
        public const string Bye = "bye";

        /// <summary><c>entering</c>: the character is being sent into the match.</summary>
        public const string Entering = "entering";

        /// <summary><c>left</c>: the character left the match by its own choice.</summary>
        public const string Left = "left";

        /// <summary><c>removed</c>: the character was taken out of the match: it is no longer in the guild.</summary>
        public const string Removed = "removed";

        /// <summary><c>ended</c>: the guild's match ended.</summary>
        public const string Ended = "ended";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(SignUpOpen, SignedUp, Withdrawn, Paired, Bye, Entering, Left, Removed, Ended);
    }

    /// <summary>The numbers a team has in a match (T-1026): engine numbers, not content. VOCABULARY.md: "War teams".</summary>
    public static class WarTeams
    {
        /// <summary>No team: everywhere but inside a match.</summary>
        public const int None = 0;

        /// <summary>The team of the guild that signed up first of the pair.</summary>
        public const int First = 1;

        /// <summary>The team of the other guild.</summary>
        public const int Second = 2;

        /// <summary>The other team of <paramref name="team"/>; <see cref="None"/> for anything but the two.</summary>
        public static int Other(int team) => team == First ? Second : team == Second ? First : None;

        /// <summary>True for one of the two teams.</summary>
        public static bool IsTeam(int team) => team == First || team == Second;
    }
}
