using System.Collections.Generic;
using Game.Shared.Vocabulary;

namespace Game.Shared.Definitions
{
    /// <summary>
    /// A guild war (T-1026, ADR-007, ARCHITECTURE §6.19): a scheduled match between two guilds on a private map whose rule makes the two teams hostile. When
    /// <see cref="ScheduleId"/> becomes active, guild leaders sign up for <see cref="SignupSeconds"/>; the guilds are paired in sign-up order and each pair
    /// fights for <see cref="MatchSeconds"/> or until a team has <see cref="ScoreToWin"/>. Server only: a client is told names, times, scores and its own
    /// reward, never a rule's number it cannot see.
    /// </summary>
    public sealed record WarDef : IDefinition
    {
        /// <summary>Id namespace for wars.</summary>
        public const string IdPrefix = IdPrefixes.War;

        /// <summary>War id, e.g. <c>war.hostile_takeover</c>.</summary>
        public string Id { get; init; } = string.Empty;

        /// <summary>Display name.</summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>Display description: one or two lines for the war panel.</summary>
        public string Description { get; init; } = string.Empty;

        /// <summary>The schedule (<c>schedule.*</c>) whose start opens the sign-up.</summary>
        public string ScheduleId { get; init; } = string.Empty;

        /// <summary>
        /// The map (<c>map.*</c>) each pair fights on: <c>instance: war</c>, <c>hostility: teams</c>, a <c>team_base</c> zone for each team, at least one
        /// <c>capture</c> zone, and room for both teams (<c>max_players</c> at least twice <see cref="TeamSize"/>). Validated at load.
        /// </summary>
        public string MapId { get; init; } = string.Empty;

        /// <summary>
        /// The most fighters of one guild inside a match at once. Both full teams must fit what a client is sent: twice this is at most
        /// <c>aoi.max_visible</c> (validated at load: 20 a side fits the cap of 50, 30 a side does not).
        /// </summary>
        public int TeamSize { get; init; }

        /// <summary>
        /// The fewest fighters each side must have had inside for the match to pay in full: with fewer on either side every reward is
        /// <see cref="LowTurnoutRewardPercent"/> of itself. 1 to <see cref="TeamSize"/>.
        /// </summary>
        public int MinFighters { get; init; } = 1;

        /// <summary>What a match with too few fighters pays, in percent of the rewards (0 to 100). 0: nothing.</summary>
        public int LowTurnoutRewardPercent { get; init; }

        /// <summary>How long the sign-up is open, in seconds, from the schedule's start.</summary>
        public int SignupSeconds { get; init; }

        /// <summary>How long a match lasts at most, in seconds, from the end of the sign-up.</summary>
        public int MatchSeconds { get; init; }

        /// <summary>The score that wins the match at once.</summary>
        public int ScoreToWin { get; init; }

        /// <summary>What a team gets each second for each <c>capture</c> zone it holds.</summary>
        public int CaptureScorePerSecond { get; init; } = 1;

        /// <summary>How long a dead fighter waits before it is put back at its team's base, in seconds.</summary>
        public int RespawnSeconds { get; init; }

        /// <summary>How long <see cref="ProtectionStatusId"/> is held on a fighter that arrived or respawned at its base, in seconds. 0: no protection.</summary>
        public int RespawnProtectionSeconds { get; init; }

        /// <summary>The status (<c>status.*</c>) held during the protection, or null when <see cref="RespawnProtectionSeconds"/> is 0.</summary>
        public string? ProtectionStatusId { get; init; }

        /// <summary>What a fighter inside at the end is paid, once per match.</summary>
        public WarRewardsDef Rewards { get; init; } = new WarRewardsDef();
    }

    /// <summary>A war's rewards (T-1026). Only <c>currency</c> and <c>item</c> rewards: they are paid through the bag as one transaction.</summary>
    public sealed record WarRewardsDef
    {
        /// <summary>To each fighter of the winning team.</summary>
        public IReadOnlyList<RewardDef> Winner { get; init; } = Empty.List<RewardDef>();

        /// <summary>To each fighter of the losing team, and to both teams of a tie.</summary>
        public IReadOnlyList<RewardDef> Loser { get; init; } = Empty.List<RewardDef>();
    }

    /// <summary>The <c>war</c> section of <c>balance.yaml</c> (T-1026): what holds for every war.</summary>
    public sealed record WarBalanceDef
    {
        /// <summary>
        /// What a player-side attacker's damage to a player-side target is multiplied by on a map with <c>hostility: teams</c>, in percent (1 to 100). A hit
        /// that dealt damage deals at least 1. The one PvP scale: the formulas are the ones monsters are fought with. Default 100.
        /// </summary>
        public int PvpDamagePercent { get; init; } = 100;

        /// <summary>
        /// What a match pays when its two guilds had already met that game day, in percent of the rewards (0 to 100). The pairing avoids such a match while
        /// another pairing exists. Default 0: a rematch pays nothing.
        /// </summary>
        public int RematchRewardPercent { get; init; }
    }
}
