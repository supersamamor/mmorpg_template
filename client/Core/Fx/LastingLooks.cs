using System;
using System.Collections.Generic;
using Game.Client.Core.World;
using Game.Content.Themes;

namespace Game.Client.Core.Fx;

/// <summary>
/// T-1092 batch c (D-1091 status rules 2, 3 and 6): which <b>lasting looks</b> show this frame. A status whose theme recipe has a <c>lasting</c> place keeps its look on
/// its bearer while it lasts: a control's motifs circle over the head (a root's coil at the feet), a shield's bubble stays round the body (a cheat-death ring over the
/// head). An aura's lasting look is its ring on the ground, drawn with the decals (<see cref="AuraRings"/>), so it is not counted here.
/// <list type="bullet">
/// <item><b>One per place:</b> at most one look over the head or round the body (a control before a shield; of two of one family, the first applied) and one at the
/// feet per character. The others wait and show when the first ends.</item>
/// <item><b>The cap:</b> at most <see cref="MaxShown"/> looks on screen, the own character's first, then the target's, the party's, and the nearest.</item>
/// <item><b>Reduced effects</b> (the player's choice in Options, on this device only): only the own character's looks show.</item>
/// </list>
/// Display only: the statuses are the server's, the look is the theme's. Pure: one pass over the entities a frame (a comparison for one with no status), a cached
/// lookup per status id, no allocation after the first sight of each status.
/// </summary>
public sealed class LastingLooks
{
    /// <summary>The most lasting looks on screen at once (D-1091 rule 6).</summary>
    public const int MaxShown = 8;

    /// <summary>The most looks considered in one frame before the cap (two places on each of 32 characters).</summary>
    public const int MaxCandidates = 64;

    private const int RankOwn = 0, RankTarget = 1, RankParty = 2, RankOther = 3;
    private const int PriorityControl = 2, PriorityShield = 1, PriorityOther = 0;

    private readonly Func<string, FxLook?> _lookOf;
    private readonly Dictionary<string, FxLook?> _looks = new(StringComparer.Ordinal);
    private readonly Shown[] _candidates = new Shown[MaxCandidates];
    private readonly Shown[] _shown = new Shown[MaxShown];
    // T-1092 batch c review: when each look that wanted to show began, kept a moment after it was last wanted, so a look that drops under the cap or off the
    // screen edge for a frame goes on where it was instead of fading in again.
    private const int MaxMemos = 2 * MaxCandidates;
    private Memo[] _memos = new Memo[MaxMemos];
    private Memo[] _nextMemos = new Memo[MaxMemos];
    private int _memoCount;

    /// <summary>How long a look is remembered after it last wanted to show, in seconds: back within it, its loop goes on; later, it begins again.</summary>
    public const double GraceSeconds = 1.0;

    /// <summary><paramref name="lookOf"/> gives a status's look (its vfx key's recipe), or null for a status with none; asked once per status id.</summary>
    public LastingLooks(Func<string, FxLook?> lookOf) => _lookOf = lookOf;

    /// <summary>Only the own character's lasting looks show (Options, "Reduced effects").</summary>
    public bool Reduced { get; set; }

    /// <summary>Looks shown by the last <see cref="Collect"/>, at most <see cref="MaxShown"/>.</summary>
    public int Count { get; private set; }

    /// <summary>Looks that wanted to show in the last <see cref="Collect"/>, before the cap and Reduced effects (for measuring).</summary>
    public int Wanted { get; private set; }

    /// <summary>Look <paramref name="index"/> of the last <see cref="Collect"/>, in the order of the cap (the own first).</summary>
    public Shown this[int index] => _shown[index];

    /// <summary>
    /// Finds the looks of <paramref name="entities"/> at view time <paramref name="now"/>. <paramref name="ownId"/> is this client's character,
    /// <paramref name="target"/> its target, <paramref name="isParty"/> says who is in its party, and <paramref name="inView"/> (when given) whether a spot is on the
    /// screen. Returns how many show.
    /// </summary>
    public int Collect(IReadOnlyList<EntityView> entities, long ownId, long? target, Func<long, bool>? isParty, double now, Func<double, double, bool>? inView = null)
    {
        EntityView? own = null;
        for (var i = 0; i < entities.Count && own is null; i++)
            if (entities[i].Id == ownId) own = entities[i];
        var wanted = 0;
        var candidates = 0;
        var next = 0;
        for (var i = 0; i < entities.Count; i++)
        {
            var entity = entities[i];
            var statuses = entity.Statuses;
            if (statuses.Count == 0 || entity.Dead) continue;
            FxLook? top = null, ground = null;
            string? topStatus = null, groundStatus = null;
            var topPriority = -1;
            for (var s = 0; s < statuses.Count; s++)
            {
                var id = statuses[s].Id;
                if (LookOf(id) is not { } look) continue;
                if (look.Lasting == EffectRecipe.LastingGround)
                {
                    if (ground is null)
                    {
                        ground = look;
                        groundStatus = id;
                    }
                    continue;
                }
                var priority = look.Family == FxFamily.Control ? PriorityControl : look.Family == FxFamily.Shield ? PriorityShield : PriorityOther;
                if (priority <= topPriority) continue;   // of equals, the first applied
                top = look;
                topStatus = id;
                topPriority = priority;
            }
            if (top is null && ground is null) continue;
            var rank = entity.Id == ownId ? RankOwn : entity.Id == target ? RankTarget : isParty?.Invoke(entity.Id) == true ? RankParty : RankOther;
            var topSince = top is null ? now : SinceOf(entity.Id, topStatus!, now, ref next);
            var groundSince = ground is null ? now : SinceOf(entity.Id, groundStatus!, now, ref next);
            if (top is not null) wanted++;
            if (ground is not null) wanted++;
            if (rank != RankOwn && (Reduced || (inView is not null && !inView(entity.X, entity.Z)))) continue;
            var distance = own is null ? 0 : (float)((entity.X - own.X) * (entity.X - own.X) + (entity.Z - own.Z) * (entity.Z - own.Z));
            if (top is not null && candidates < MaxCandidates) _candidates[candidates++] = new Shown(entity, top, topStatus!, topSince, rank, distance);
            if (ground is not null && candidates < MaxCandidates) _candidates[candidates++] = new Shown(entity, ground, groundStatus!, groundSince, rank, distance);
        }
        Wanted = wanted;
        KeepRecent(now, next);

        // The cap: the best MaxShown by rank, then distance; kept in that order (an insertion into a short sorted list).
        var count = 0;
        for (var c = 0; c < candidates; c++)
        {
            var candidate = _candidates[c];
            var at = count;
            while (at > 0 && Before(candidate, _shown[at - 1])) at--;
            if (at >= MaxShown) continue;
            for (var j = Math.Min(count, MaxShown - 1); j > at; j--) _shown[j] = _shown[j - 1];
            _shown[at] = candidate;
            if (count < MaxShown) count++;
        }
        Array.Clear(_candidates, 0, candidates);

        if (count < Count) Array.Clear(_shown, count, Count - count);
        Count = count;
        return count;
    }

    /// <summary>When the look of <paramref name="status"/> on <paramref name="bearer"/> began: remembered, or <paramref name="now"/> for a new one; noted for the next frame.</summary>
    private double SinceOf(long bearer, string status, double now, ref int next)
    {
        var since = now;
        for (var i = 0; i < _memoCount; i++)
        {
            ref readonly var memo = ref _memos[i];
            if (memo.Bearer != bearer || !string.Equals(memo.Status, status, StringComparison.Ordinal)) continue;
            if (now - memo.Seen <= GraceSeconds) since = memo.Since;   // gone longer than the grace: it begins again
            break;
        }
        if (next < MaxMemos) _nextMemos[next++] = new Memo { Bearer = bearer, Status = status, Since = since, Seen = now };
        return since;
    }

    /// <summary>Carries over the looks not wanted this frame but wanted within <see cref="GraceSeconds"/>, then makes the next frame's memory the current one.</summary>
    private void KeepRecent(double now, int next)
    {
        var fresh = next;
        for (var i = 0; i < _memoCount && next < MaxMemos; i++)
        {
            ref readonly var memo = ref _memos[i];
            if (now - memo.Seen > GraceSeconds) continue;
            var again = false;
            for (var j = 0; j < fresh && !again; j++) again = _nextMemos[j].Bearer == memo.Bearer && string.Equals(_nextMemos[j].Status, memo.Status, StringComparison.Ordinal);
            if (!again) _nextMemos[next++] = memo;
        }
        Array.Clear(_memos, 0, _memoCount);
        (_memos, _nextMemos) = (_nextMemos, _memos);
        _memoCount = next;
    }

    /// <summary>When a look on one bearer began, and when it last wanted to show.</summary>
    private struct Memo
    {
        public long Bearer;
        public string? Status;
        public double Since;
        public double Seen;
    }

    /// <summary>True when <paramref name="a"/> goes before <paramref name="b"/> under the cap: a closer rank, then a shorter way from the own character.</summary>
    private static bool Before(in Shown a, in Shown b) => a.Rank != b.Rank ? a.Rank < b.Rank : a.Distance < b.Distance;

    private FxLook? LookOf(string status)
    {
        if (_looks.TryGetValue(status, out var known)) return known;
        var look = _lookOf(status);
        if (look is { Lasting: null } || look is { Family: FxFamily.Aura }) look = null;   // a one-shot, or an aura (its ring is the decals')
        _looks[status] = look;
        return look;
    }

    /// <summary>One lasting look on screen: whose, which, from which status, since when (view time), and where it stands under the cap.</summary>
    public readonly struct Shown
    {
        /// <summary>A look.</summary>
        public Shown(EntityView bearer, FxLook look, string status, double since, int rank, float distance)
        {
            Bearer = bearer;
            Look = look;
            Status = status;
            Since = since;
            Rank = rank;
            Distance = distance;
        }

        /// <summary>The character it shows on.</summary>
        public EntityView Bearer { get; }

        /// <summary>The status's look (its recipe).</summary>
        public FxLook Look { get; }

        /// <summary>The status it belongs to.</summary>
        public string Status { get; }

        /// <summary>The view time it began showing (its loop runs from there).</summary>
        public double Since { get; }

        /// <summary>0 the own character, 1 the target, 2 a party member, 3 anyone else.</summary>
        public int Rank { get; }

        /// <summary>The squared way from the own character, in world units.</summary>
        public float Distance { get; }
    }
}
