using System;
using System.Collections.Generic;
using Game.Shared.Definitions;
using Game.Shared.Progression;
using Game.Shared.Protocol;
using Game.Shared.Quests;
using Game.Shared.Vocabulary;

namespace Game.Shared.Tracks
{
    /// <summary>A past game day of a track that was not finished, kept so one voucher can make up for it (T-1016). Immutable.</summary>
    public sealed class TrackMissedDay
    {
        /// <summary>Creates the record of a missed day.</summary>
        public TrackMissedDay(long day, int points, IReadOnlyList<int> claimed)
        {
            Day = day;
            Points = points;
            Claimed = claimed ?? throw new ArgumentNullException(nameof(claimed));
        }

        /// <summary>The game day.</summary>
        public long Day { get; }

        /// <summary>The points that day ended with.</summary>
        public int Points { get; }

        /// <summary>The milestones (their points) claimed that day, rising.</summary>
        public IReadOnlyList<int> Claimed { get; }
    }

    /// <summary>
    /// A claim whose rewards the bag has been asked to take (T-1016): the turn-in number the bag pays under (<c>InventoryState.SettledTurnIns</c>), and what it is for.
    /// Saved with the track, so a copy made between asking and paying comes out right: paid means claimed, not paid means never asked.
    /// </summary>
    public sealed class TrackPending
    {
        /// <summary>Creates a pending claim.</summary>
        public TrackPending(long token, bool voucher, int points)
        {
            Token = token;
            Voucher = voucher;
            Points = points;
        }

        /// <summary>The turn-in number (<see cref="ProgressionState.TurnInSequence"/>), never reused.</summary>
        public long Token { get; }

        /// <summary>True for a voucher (the missed day's open milestones); false for one milestone of today.</summary>
        public bool Voucher { get; }

        /// <summary>The milestone's points; 0 for a voucher.</summary>
        public int Points { get; }

        /// <summary>Not persisted: when the host asked (its own count of time).</summary>
        public long AskedAt { get; set; }
    }

    /// <summary>
    /// One character's standing on one track (T-1016, ARCHITECTURE §6.14): the game day it is for, that day's points, completed entries and claimed milestones, the
    /// vouchers held and the game week of their last grant, the most recent missed day, and a claim being paid. Changed only by <see cref="TrackRules"/> and its host.
    /// Not thread-safe. Saved whole with the character.
    /// </summary>
    public sealed class TrackProgress
    {
        /// <summary>Creates an empty standing: no day seen yet.</summary>
        public TrackProgress(string trackId) => TrackId = trackId ?? throw new ArgumentNullException(nameof(trackId));

        /// <summary>The track (<c>track.*</c>).</summary>
        public string TrackId { get; }

        /// <summary>The game day the points, entries and claims are for; 0 before the first day was seen.</summary>
        public long Day { get; set; }

        /// <summary>The game week vouchers were last granted for; 0 before the first grant.</summary>
        public long Week { get; set; }

        /// <summary>Points earned on <see cref="Day"/>, never above the track's maximum.</summary>
        public int Points { get; set; }

        /// <summary>The entries (quest ids) completed on <see cref="Day"/>.</summary>
        public SortedSet<string> Done { get; } = new SortedSet<string>(StringComparer.Ordinal);

        /// <summary>The milestones (their points) claimed on <see cref="Day"/>.</summary>
        public SortedSet<int> Claimed { get; } = new SortedSet<int>();

        /// <summary>Catch-up vouchers held.</summary>
        public int Vouchers { get; set; }

        /// <summary>The most recent day that ended with a milestone unclaimed; null when there is none or it was made up for.</summary>
        public TrackMissedDay? Missed { get; set; }

        /// <summary>The claim the bag is paying, or null.</summary>
        public TrackPending? Pending { get; set; }
    }

    /// <summary>Something wrong with a track definition: where (a YAML path inside the definition) and what.</summary>
    public readonly struct TrackProblem
    {
        /// <summary>Creates a problem.</summary>
        public TrackProblem(string path, string message)
        {
            Path = path;
            Message = message;
        }

        /// <summary>YAML path inside the definition, e.g. <c>milestones[1].points</c>.</summary>
        public string Path { get; }

        /// <summary>What is wrong.</summary>
        public string Message { get; }
    }

    /// <summary>
    /// The rules of daily tracks (T-1016, ARCHITECTURE §6.14): pure and deterministic over a <see cref="TrackProgress"/>. The server's track system feeds it the game
    /// day and week of the calendar and what the event bus says; it decides the day's roll-over, points, what may be claimed and what a voucher makes up for.
    /// </summary>
    /// <remarks>
    /// <para><b>A day.</b> Points, completed entries and claimed milestones belong to one game day. When the day changes they start at nothing; what was reached and
    /// not claimed is gone, except through a voucher.</para>
    /// <para><b>A missed day</b> is a past game day that ended with a milestone unclaimed. Only the most recent one is remembered: when two or more days passed it is
    /// yesterday (with no points), else it is the day that just ended if it was not finished; a finished day leaves an older missed day standing. A character's very
    /// first day has no past.</para>
    /// <para><b>A voucher</b> makes up for the missed day, never for today: that day's points are raised to the track's maximum and every milestone it had not
    /// claimed is paid, each once. Then the day is no longer missed. Vouchers are granted when a new game week is first seen, up to a cap.</para>
    /// </remarks>
    public sealed class TrackRules
    {
        private readonly Dictionary<string, TrackDef> _tracks = new Dictionary<string, TrackDef>(StringComparer.Ordinal);
        private readonly List<TrackDef> _ordered;

        /// <summary>Creates the rules over every track.</summary>
        public TrackRules(IEnumerable<TrackDef> tracks)
        {
            if (tracks == null) throw new ArgumentNullException(nameof(tracks));
            foreach (var track in tracks) _tracks[track.Id] = track;
            _ordered = new List<TrackDef>(_tracks.Values);
            _ordered.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        }

        /// <summary>Every track, by id.</summary>
        public IReadOnlyList<TrackDef> All => _ordered;

        /// <summary>Finds a track.</summary>
        public bool TryGet(string trackId, out TrackDef track)
        {
            track = null!;
            return trackId != null && _tracks.TryGetValue(trackId, out track!);
        }

        /// <summary>The most points a day can hold: the sum of the entries' points.</summary>
        public static int MaxPoints(TrackDef def)
        {
            if (def == null) throw new ArgumentNullException(nameof(def));
            long sum = 0;
            for (var i = 0; i < def.Entries.Count; i++) sum += Math.Max(0, def.Entries[i].Points);
            return (int)Math.Min(int.MaxValue, sum);
        }

        /// <summary>
        /// Every problem of a definition by itself: names, entries with points and no quest twice, milestones in reach of the entries' points and no two at the same
        /// points, rewards in range and none of type <c>status</c>, and a catch-up with a voucher name, a grant of at least 1 and a cap not below the grant.
        /// Unknown ids and an entry whose quest is not daily are the content rules'.
        /// </summary>
        public static IEnumerable<TrackProblem> Problems(TrackDef def)
        {
            if (def == null) throw new ArgumentNullException(nameof(def));
            if (string.IsNullOrWhiteSpace(def.Name)) yield return new TrackProblem("name", "a track needs a name: players are shown it");
            if (string.IsNullOrWhiteSpace(def.PointsName)) yield return new TrackProblem("points_name", "a track needs a name for its points");
            if (def.Entries.Count == 0) yield return new TrackProblem("entries", "a track needs at least one entry");
            var quests = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < def.Entries.Count; i++)
            {
                if (def.Entries[i].Points < 1) yield return new TrackProblem("entries[" + i + "].points", "points must be at least 1");
                if (!quests.Add(def.Entries[i].QuestId)) yield return new TrackProblem("entries[" + i + "].quest_id", "'" + def.Entries[i].QuestId + "' is listed twice");
            }
            var max = MaxPoints(def);
            var seen = new HashSet<int>();
            for (var i = 0; i < def.Milestones.Count; i++)
            {
                var milestone = def.Milestones[i];
                var path = "milestones[" + i + "]";
                if (milestone.Points < 1) yield return new TrackProblem(path + ".points", "points must be at least 1");
                else if (milestone.Points > max) yield return new TrackProblem(path + ".points", "needs " + milestone.Points + " points, but the entries give " + max + " a day at most");
                else if (!seen.Add(milestone.Points)) yield return new TrackProblem(path + ".points", "two milestones at " + milestone.Points + " points");
                if (milestone.Name != null && milestone.Name.Trim().Length == 0) yield return new TrackProblem(path + ".name", "is empty: leave it out for no name");
                if (milestone.Rewards.Count == 0) yield return new TrackProblem(path + ".rewards", "a milestone needs at least one reward");
                for (var r = 0; r < milestone.Rewards.Count; r++)
                {
                    var p = path + ".rewards[" + r + "]";
                    switch (milestone.Rewards[r])
                    {
                        case ExpReward e when e.Base < 0 || e.Job < 0: yield return new TrackProblem(p, "EXP must not be negative"); break;
                        case ItemReward item when item.Count < 1: yield return new TrackProblem(p + ".count", "count must be at least 1"); break;
                        case CurrencyReward c when c.Amount < 1: yield return new TrackProblem(p + ".amount", "amount must be at least 1"); break;
                        case SkillPointReward s when s.Amount < 1: yield return new TrackProblem(p + ".amount", "amount must be at least 1"); break;
                        case StatPointReward s when s.Amount < 1: yield return new TrackProblem(p + ".amount", "amount must be at least 1"); break;
                        case StatusReward _: yield return new TrackProblem(p + ".type", "a milestone cannot pay a status (its rewards are paid from numbers alone)"); break;
                    }
                }
            }
            if (def.CatchUp is { } catchUp)
            {
                if (string.IsNullOrWhiteSpace(catchUp.VoucherName)) yield return new TrackProblem("catch_up.voucher_name", "a voucher needs a name");
                if (catchUp.VouchersPerWeek < 1) yield return new TrackProblem("catch_up.vouchers_per_week", "must be at least 1: leave catch_up out for no vouchers");
                if (catchUp.MaxVouchers < catchUp.VouchersPerWeek) yield return new TrackProblem("catch_up.max_vouchers", "must not be below vouchers_per_week");
                if (def.Milestones.Count == 0) yield return new TrackProblem("catch_up", "a track without milestones has nothing to catch up");
            }
        }

        // ---- the state ------------------------------------------------------------------------------------------------------------------

        /// <summary>The character's standing on a track, made empty on first use.</summary>
        public static TrackProgress Of(ProgressionState state, TrackDef def)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (def == null) throw new ArgumentNullException(nameof(def));
            if (!state.Tracks.TryGetValue(def.Id, out var progress)) state.Tracks[def.Id] = progress = new TrackProgress(def.Id);
            return progress;
        }

        /// <summary>
        /// Brings the standing to game day <paramref name="day"/> of game week <paramref name="week"/>. A new day empties points, entries and claims and settles which
        /// day is the missed one (see the remarks); a new week grants <c>vouchers_per_week</c> once, up to <c>max_vouchers</c>, however many weeks passed. A day that
        /// went backwards (a clock set back) starts clean with no missed day. True when anything changed. A claim being paid must be settled first.
        /// </summary>
        public bool Roll(TrackProgress progress, TrackDef def, long day, long week)
        {
            if (progress == null) throw new ArgumentNullException(nameof(progress));
            if (def == null) throw new ArgumentNullException(nameof(def));
            var changed = false;
            if (progress.Day != day)
            {
                if (progress.Day == 0 || day < progress.Day || def.CatchUp == null || def.Milestones.Count == 0) progress.Missed = null;
                else if (day - progress.Day >= 2) progress.Missed = new TrackMissedDay(day - 1, 0, Array.Empty<int>());
                else if (!AllClaimed(def, progress.Claimed)) progress.Missed = new TrackMissedDay(progress.Day, progress.Points, new List<int>(progress.Claimed));
                progress.Day = day;
                progress.Points = 0;
                progress.Done.Clear();
                progress.Claimed.Clear();
                changed = true;
            }
            if (progress.Week != week)
            {
                progress.Week = week;
                if (def.CatchUp is { } catchUp)
                    progress.Vouchers = Math.Max(progress.Vouchers, Math.Min(Math.Max(0, catchUp.MaxVouchers), progress.Vouchers + Math.Max(0, catchUp.VouchersPerWeek)));
                changed = true;
            }
            return changed;
        }

        /// <summary>The character completed a quest: when it is an entry not yet done today, it is done and its points are added, never past the maximum. True when it counted.</summary>
        public bool Credit(TrackProgress progress, TrackDef def, string questId)
        {
            if (progress == null) throw new ArgumentNullException(nameof(progress));
            if (def == null) throw new ArgumentNullException(nameof(def));
            for (var i = 0; i < def.Entries.Count; i++)
            {
                if (!string.Equals(def.Entries[i].QuestId, questId, StringComparison.Ordinal)) continue;
                if (!progress.Done.Add(questId)) return false;
                progress.Points = (int)Math.Min(MaxPoints(def), (long)progress.Points + Math.Max(0, def.Entries[i].Points));
                return true;
            }
            return false;
        }

        // ---- claiming -------------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// Why the milestone at <paramref name="points"/> cannot be claimed now (a "Track reasons" term), or null when it can. In this order: a claim is being paid,
        /// the milestone exists, it is not claimed today, today's points reach it.
        /// </summary>
        public string? CheckClaim(TrackProgress progress, TrackDef def, int points)
        {
            if (progress == null) throw new ArgumentNullException(nameof(progress));
            if (progress.Pending != null) return TrackReasons.Busy;
            if (Milestone(def, points) == null) return TrackReasons.UnknownMilestone;
            if (progress.Claimed.Contains(points)) return TrackReasons.AlreadyClaimed;
            return progress.Points < points ? TrackReasons.NotEnoughPoints : null;
        }

        /// <summary>
        /// Why a voucher cannot be used now, or null when it can. In this order: a claim is being paid, the track has vouchers and one is held, there is a missed day.
        /// Today is never the missed day, however few points it has.
        /// </summary>
        public string? CheckVoucher(TrackProgress progress, TrackDef def)
        {
            if (progress == null) throw new ArgumentNullException(nameof(progress));
            if (def == null) throw new ArgumentNullException(nameof(def));
            if (progress.Pending != null) return TrackReasons.Busy;
            if (def.CatchUp == null || progress.Vouchers < 1) return TrackReasons.NoVoucher;
            return progress.Missed == null || progress.Missed.Day >= progress.Day ? TrackReasons.NoMissedDay : null;
        }

        /// <summary>The rewards of the milestone at <paramref name="points"/>, split by who pays them.</summary>
        public QuestRewardSplit ClaimRewards(TrackDef def, int points)
        {
            var split = new QuestRewardSplit();
            if (Milestone(def, points) is { } milestone) QuestRules.Split(milestone.Rewards, split);
            return split;
        }

        /// <summary>What a voucher pays: the rewards of every milestone the missed day had not claimed, added up. Empty without a missed day.</summary>
        public QuestRewardSplit VoucherRewards(TrackProgress progress, TrackDef def)
        {
            if (progress == null) throw new ArgumentNullException(nameof(progress));
            if (def == null) throw new ArgumentNullException(nameof(def));
            var split = new QuestRewardSplit();
            if (progress.Missed is { } missed)
                for (var i = 0; i < def.Milestones.Count; i++)
                    if (!Contains(missed.Claimed, def.Milestones[i].Points)) QuestRules.Split(def.Milestones[i].Rewards, split);
            return split;
        }

        /// <summary>The pending claim is paid (or had nothing for the bag): a milestone is claimed for today; a voucher is spent and the missed day is made up for.</summary>
        public void Settle(TrackProgress progress, bool voucher, int points)
        {
            if (progress == null) throw new ArgumentNullException(nameof(progress));
            progress.Pending = null;
            if (!voucher)
            {
                progress.Claimed.Add(points);
                return;
            }
            progress.Vouchers = Math.Max(0, progress.Vouchers - 1);
            progress.Missed = null;
        }

        // ---- what the owner sees --------------------------------------------------------------------------------------------------------

        /// <summary>
        /// The wire record of a track for its owner: names, today's points and maximum, each entry with its done mark, each milestone with its claimed mark, the
        /// vouchers and the missed day's points when a voucher has something to make up for. <paramref name="resetsAt"/> is when the day ends (Unix milliseconds), or null.
        /// </summary>
        public TrackRecord Record(TrackProgress progress, TrackDef def, long? resetsAt)
        {
            if (progress == null) throw new ArgumentNullException(nameof(progress));
            if (def == null) throw new ArgumentNullException(nameof(def));
            var entries = new TrackEntryRecord[def.Entries.Count];
            for (var i = 0; i < entries.Length; i++)
                entries[i] = new TrackEntryRecord(def.Entries[i].QuestId, def.Entries[i].Points, progress.Done.Contains(def.Entries[i].QuestId));
            var milestones = new List<TrackMilestoneDef>(def.Milestones);
            milestones.Sort((a, b) => a.Points.CompareTo(b.Points));
            var records = new TrackMilestoneRecord[milestones.Count];
            for (var i = 0; i < records.Length; i++)
                records[i] = new TrackMilestoneRecord(milestones[i].Points, milestones[i].Name, progress.Claimed.Contains(milestones[i].Points));
            var missed = def.CatchUp != null && progress.Missed != null && progress.Missed.Day < progress.Day ? progress.Missed.Points : (int?)null;
            return new TrackRecord(def.Id, def.Name, def.PointsName, progress.Points, MaxPoints(def), entries, records, def.CatchUp?.VoucherName,
                def.CatchUp != null ? progress.Vouchers : 0, missed, resetsAt);
        }

        // ---- helpers --------------------------------------------------------------------------------------------------------------------

        private static TrackMilestoneDef? Milestone(TrackDef def, int points)
        {
            if (def == null) throw new ArgumentNullException(nameof(def));
            for (var i = 0; i < def.Milestones.Count; i++)
                if (def.Milestones[i].Points == points) return def.Milestones[i];
            return null;
        }

        private static bool AllClaimed(TrackDef def, SortedSet<int> claimed)
        {
            for (var i = 0; i < def.Milestones.Count; i++)
                if (!claimed.Contains(def.Milestones[i].Points)) return false;
            return true;
        }

        private static bool Contains(IReadOnlyList<int> list, int value)
        {
            for (var i = 0; i < list.Count; i++)
                if (list[i] == value) return true;
            return false;
        }
    }
}
