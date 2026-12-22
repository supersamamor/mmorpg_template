using System;
using System.Collections.Generic;
using Game.Shared.Definitions;
using Game.Shared.Vocabulary;

namespace Game.Shared.War
{
    /// <summary>Something wrong with a war definition or the <c>war</c> section: where (a YAML path) and what.</summary>
    public readonly struct WarProblem
    {
        /// <summary>Creates a problem.</summary>
        public WarProblem(string path, string message)
        {
            Path = path;
            Message = message;
        }

        /// <summary>YAML path, e.g. <c>team_size</c>.</summary>
        public string Path { get; }

        /// <summary>What is wrong.</summary>
        public string Message { get; }
    }

    /// <summary>Two guilds that fight each other (T-1026): <see cref="First"/> signed up before <see cref="Second"/> and is team 1.</summary>
    public readonly struct WarPair
    {
        /// <summary>Creates a pair.</summary>
        public WarPair(long first, long second, bool rematch)
        {
            First = first;
            Second = second;
            Rematch = rematch;
        }

        /// <summary>The guild that is team 1.</summary>
        public long First { get; }

        /// <summary>The guild that is team 2.</summary>
        public long Second { get; }

        /// <summary>True when the two had met already (no other pairing was left).</summary>
        public bool Rematch { get; }
    }

    /// <summary>
    /// The rules of guild wars (T-1026, ADR-007, ARCHITECTURE §6.19), pure: what a definition must hold, how guilds are paired, who holds a capture point,
    /// when a match is over and who won, what a reward is cut to, and the PvP damage scale. Nothing here knows the clock, the map or who is playing.
    /// </summary>
    public static class WarRules
    {
        /// <summary>The longest sign-up or match: a day.</summary>
        public const int MaxSeconds = 86400;

        /// <summary>The shortest sign-up: long enough to open the panel and tap.</summary>
        public const int MinSignupSeconds = 10;

        /// <summary>The shortest match.</summary>
        public const int MinMatchSeconds = 30;

        /// <summary>The highest score to win.</summary>
        public const int MaxScore = 1_000_000;

        /// <summary>The most a held point gives a second.</summary>
        public const int MaxScorePerSecond = 1000;

        /// <summary>The longest wait before a respawn, in seconds.</summary>
        public const int MaxRespawnSeconds = 300;

        /// <summary>The longest respawn protection, in seconds: longer would be a way to stand on a point unharmed.</summary>
        public const int MaxProtectionSeconds = 30;

        /// <summary>Every problem of a definition by itself. Unknown ids are the reference rule's; the map and the crowd cap are checked against the content.</summary>
        public static IEnumerable<WarProblem> Problems(WarDef def)
        {
            if (def == null) throw new ArgumentNullException(nameof(def));
            if (string.IsNullOrWhiteSpace(def.Name)) yield return new WarProblem("name", "a war needs a name: the war panel shows it");
            if (string.IsNullOrWhiteSpace(def.Description)) yield return new WarProblem("description", "a war needs a description: what the fight is about");
            if (string.IsNullOrEmpty(def.ScheduleId)) yield return new WarProblem("schedule_id", "a war needs a schedule_id: its start opens the sign-up");
            if (string.IsNullOrEmpty(def.MapId)) yield return new WarProblem("map_id", "a war needs a map_id: where each pair of guilds fights");
            if (def.TeamSize < 1) yield return new WarProblem("team_size", "must be 1 or more");
            if (def.MinFighters < 1 || (def.TeamSize >= 1 && def.MinFighters > def.TeamSize))
                yield return new WarProblem("min_fighters", "must be from 1 to team_size (" + def.TeamSize + ")");
            if (def.LowTurnoutRewardPercent < 0 || def.LowTurnoutRewardPercent > 100) yield return new WarProblem("low_turnout_reward_percent", "must be from 0 to 100");
            if (def.SignupSeconds < MinSignupSeconds || def.SignupSeconds > MaxSeconds)
                yield return new WarProblem("signup_seconds", "must be from " + MinSignupSeconds + " to " + MaxSeconds);
            if (def.MatchSeconds < MinMatchSeconds || def.MatchSeconds > MaxSeconds)
                yield return new WarProblem("match_seconds", "must be from " + MinMatchSeconds + " to " + MaxSeconds);
            if (def.ScoreToWin < 1 || def.ScoreToWin > MaxScore) yield return new WarProblem("score_to_win", "must be from 1 to " + MaxScore);
            if (def.CaptureScorePerSecond < 1 || def.CaptureScorePerSecond > MaxScorePerSecond)
                yield return new WarProblem("capture_score_per_second", "must be from 1 to " + MaxScorePerSecond);
            if (def.RespawnSeconds < 0 || def.RespawnSeconds > MaxRespawnSeconds) yield return new WarProblem("respawn_seconds", "must be from 0 to " + MaxRespawnSeconds);
            if (def.RespawnProtectionSeconds < 0 || def.RespawnProtectionSeconds > MaxProtectionSeconds)
                yield return new WarProblem("respawn_protection_seconds", "must be from 0 to " + MaxProtectionSeconds);
            if (def.RespawnProtectionSeconds > 0 && string.IsNullOrEmpty(def.ProtectionStatusId))
                yield return new WarProblem("protection_status_id", "respawn_protection_seconds is set, but no protection_status_id names the status that protects");
            if (def.RespawnProtectionSeconds == 0 && !string.IsNullOrEmpty(def.ProtectionStatusId))
                yield return new WarProblem("protection_status_id", "is set, but respawn_protection_seconds is 0: the status would never be held");
            foreach (var problem in RewardProblems("rewards.winner", def.Rewards.Winner)) yield return problem;
            foreach (var problem in RewardProblems("rewards.loser", def.Rewards.Loser)) yield return problem;
        }

        private static IEnumerable<WarProblem> RewardProblems(string path, IReadOnlyList<RewardDef> rewards)
        {
            for (var i = 0; i < rewards.Count; i++)
            {
                var at = path + "[" + i + "]";
                switch (rewards[i])
                {
                    case CurrencyReward currency:
                        if (currency.Amount < 1) yield return new WarProblem(at + ".amount", "must be 1 or more");
                        break;
                    case ItemReward item:
                        if (item.Count < 1) yield return new WarProblem(at + ".count", "must be 1 or more");
                        break;
                    default:
                        yield return new WarProblem(at + ".type", "a war pays only " + RewardTypes.Currency + " and " + RewardTypes.Item + " rewards (one transaction in the bag), not '" +
                            rewards[i].Type + "'");
                        break;
                }
            }
        }

        /// <summary>Every problem of the <c>war</c> section of <c>balance.yaml</c>.</summary>
        public static IEnumerable<WarProblem> Problems(WarBalanceDef balance)
        {
            if (balance == null) throw new ArgumentNullException(nameof(balance));
            if (balance.PvpDamagePercent < 1 || balance.PvpDamagePercent > 100) yield return new WarProblem("war.pvp_damage_percent", "must be from 1 to 100");
            if (balance.RematchRewardPercent < 0 || balance.RematchRewardPercent > 100) yield return new WarProblem("war.rematch_reward_percent", "must be from 0 to 100");
        }

        /// <summary>
        /// Why two teams of <paramref name="teamSize"/> do not fit what a client is sent (<paramref name="maxVisible"/>, <c>aoi.max_visible</c>: the most entities
        /// one observer gets, itself included), or null when they do. The crowd cap is a phone budget (ARCHITECTURE §9), so a war never asks for more.
        /// </summary>
        public static string? CrowdProblem(int teamSize, int maxVisible)
        {
            if (teamSize < 1 || 2L * teamSize <= maxVisible) return null;
            return "team_size " + teamSize + " puts " + (2L * teamSize) + " fighters on one map, but a client is sent at most " + maxVisible +
                " entities (aoi.max_visible, the phone's crowd budget of ARCHITECTURE section 9): the largest team is " + (maxVisible / 2) +
                ". A larger war waits for device measurements (ADR-007)";
        }

        /// <summary>
        /// Pairs the guilds of <paramref name="signedUp"/> (in sign-up order, no guild twice). The first unpaired guild takes the next one it has not met
        /// (<paramref name="met"/>, both ways the same), and one it has met only when no other is left. With an odd number the one left over is
        /// <paramref name="bye"/> (0 when none).
        /// </summary>
        public static List<WarPair> Pair(IReadOnlyList<long> signedUp, Func<long, long, bool> met, out long bye)
        {
            if (signedUp == null) throw new ArgumentNullException(nameof(signedUp));
            if (met == null) throw new ArgumentNullException(nameof(met));
            var left = new List<long>(signedUp);
            var pairs = new List<WarPair>(left.Count / 2);
            while (left.Count >= 2)
            {
                var first = left[0];
                var pick = -1;
                for (var i = 1; i < left.Count && pick < 0; i++)
                    if (!met(first, left[i])) pick = i;
                var rematch = pick < 0;
                if (rematch) pick = 1;
                pairs.Add(new WarPair(first, left[pick], rematch));
                left.RemoveAt(pick);
                left.RemoveAt(0);
            }
            bye = left.Count == 1 ? left[0] : 0;
            return pairs;
        }

        /// <summary>Who holds a capture point with <paramref name="first"/> living fighters of team 1 and <paramref name="second"/> of team 2 standing in it: the team with more, or nobody.</summary>
        public static int Holder(int first, int second) => first > second ? WarTeams.First : second > first ? WarTeams.Second : WarTeams.None;

        /// <summary>
        /// Whether a match with these scores is over, and who won (<see cref="WarTeams.None"/>: a tie). Over when a team has <paramref name="scoreToWin"/> (both
        /// in the same second: the higher wins, equal is a tie) or when <paramref name="timeOver"/> (the higher score wins, equal is a tie).
        /// </summary>
        public static bool IsOver(long first, long second, int scoreToWin, bool timeOver, out int winner)
        {
            winner = first > second ? WarTeams.First : second > first ? WarTeams.Second : WarTeams.None;
            return timeOver || first >= scoreToWin || second >= scoreToWin;
        }

        /// <summary>What a match won by <paramref name="winner"/> was for <paramref name="team"/>: a "War outcomes" term.</summary>
        public static string OutcomeFor(int team, int winner) => winner == WarTeams.None ? WarOutcomes.Tie : winner == team ? WarOutcomes.Win : WarOutcomes.Loss;

        /// <summary>
        /// What a match pays, in percent of the content's rewards: 100, cut to <paramref name="lowTurnoutPercent"/> when either side had fewer than
        /// <paramref name="minFighters"/> fighters inside, and to <paramref name="rematchPercent"/> when it was a <paramref name="rematch"/>; the lower of the two when both hold.
        /// </summary>
        public static int RewardPercent(int minFighters, int firstFighters, int secondFighters, int lowTurnoutPercent, bool rematch, int rematchPercent)
        {
            var percent = 100;
            if (firstFighters < minFighters || secondFighters < minFighters) percent = Math.Min(percent, Clamp(lowTurnoutPercent));
            if (rematch) percent = Math.Min(percent, Clamp(rematchPercent));
            return percent;
        }

        /// <summary><paramref name="amount"/> at <paramref name="percent"/>, rounded down, never negative.</summary>
        public static long Scale(long amount, int percent) => amount <= 0 ? 0 : amount / 100 * Clamp(percent) + amount % 100 * Clamp(percent) / 100;

        /// <summary>
        /// The damage of a hit between players at <paramref name="percent"/> (<c>war.pvp_damage_percent</c>), rounded down; a hit that dealt damage deals at
        /// least 1, and 100 percent or more changes nothing.
        /// </summary>
        public static int PvpDamage(int damage, int percent)
        {
            if (damage <= 0 || percent >= 100) return damage;
            return (int)Math.Max(1, (long)damage * Math.Max(0, percent) / 100);
        }

        private static int Clamp(int percent) => percent < 0 ? 0 : percent > 100 ? 100 : percent;
    }
}
