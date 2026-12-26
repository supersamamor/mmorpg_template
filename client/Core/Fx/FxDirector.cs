using System;

namespace Game.Client.Core.Fx;

/// <summary>
/// Decides which recipe effects play, and when (T-1092, D-1091): a skill's hit, a skill used that hit nothing, a status that starts, a ground zone that shows, a death.
/// The rules:
/// <list type="bullet">
/// <item>A bolt sets off when its hit swings and lands with it (<see cref="Swing"/>); its landing plays nothing more. A warp or a dash plays on the swing too, from
/// where its caster stood (batch b).</item>
/// <item>An area plays <b>once</b> per use at its centre, and a small star of its motif on every body it hit.</item>
/// <item>A chain's hits of one use (batch b) play one hop each, in the order they came: the first from the caster, each next from the target before, later and
/// thinner.</item>
/// <item>A ground zone's accent plays on its decal when the zone shows (<see cref="Zone"/>), never on the skill's hit or use as well.</item>
/// <item>Fights this client is not in take only half the pool (ARCHITECTURE §7.6, the same rule as the scene effects, counted together with them), so a crowd
/// never crowds out the player's own.</item>
/// </list>
/// Pure: the engine layer turns events into places and draws the batch.
/// </summary>
public sealed class FxDirector
{
    /// <summary>How long a bolt flies when a skill that hit nothing threw it (no impact moment to meet), in seconds.</summary>
    public const double UseFlightSeconds = 0.3;

    private readonly FxBatchModel _model;
    private readonly int _othersLimit;
    private readonly Func<int>? _busyElsewhere;
    // The uses whose hits have landed at the moment _usesAt (one attacker, one skill): an area's or a chain's hits of one use land together, and several uses may.
    private const int MaxUsesAtOnce = 16;
    private readonly UseGroup[] _groups = new UseGroup[MaxUsesAtOnce];
    private int _groupCount;
    private double _usesAt = double.NaN;

    /// <summary>
    /// Plays into <paramref name="model"/>. <paramref name="maxEffects"/> is the client's effect cap (half of it for others' fights); <paramref name="busyElsewhere"/>
    /// counts the scene effects playing beside the batch, so the half rule counts both.
    /// </summary>
    public FxDirector(FxBatchModel model, int maxEffects, Func<int>? busyElsewhere = null)
    {
        _model = model;
        _othersLimit = Math.Max(1, maxEffects / 2);
        _busyElsewhere = busyElsewhere;
    }

    /// <summary>The batch it plays into.</summary>
    public FxBatchModel Model => _model;

    /// <summary>Effects playing now, the batch's and the scenes'.</summary>
    public int Busy => _model.Count + (_busyElsewhere?.Invoke() ?? 0);

    /// <summary>Effects not played because others' fights had their half (for measuring).</summary>
    public long Skipped { get; private set; }

    /// <summary>
    /// A skill's hit swung at <paramref name="at"/> and lands at <paramref name="impactAt"/>: a bolt sets off now, and a warp or dash plays from where its caster stands
    /// (<paramref name="place"/>'s start) to its target. False for every other family.
    /// </summary>
    public bool Swing(FxLook look, in FxPlace place, double at, double impactAt, bool own)
    {
        if (!PlaysOnSwing(look.Family) || !Room(own)) return false;
        _model.Play(look, place, at, look.Family == FxFamily.Bolt ? impactAt - at : 0);
        return true;
    }

    /// <summary>The families that play when the hit swings, not when it lands: what flies, and what leaves before it strikes.</summary>
    public static bool PlaysOnSwing(FxFamily family) => family is FxFamily.Bolt or FxFamily.Warp;

    /// <summary>
    /// A skill's hit landed at <paramref name="at"/> on <paramref name="target"/> (its start the attacker). An area plays at <paramref name="centre"/> on its first hit
    /// of the use (same attacker, skill and moment) and a small star on every body; a chain plays one hop per hit, each from the target hit before; a bolt and a warp
    /// have played on the swing and a zone's accent plays on its decal; anything else plays on the target.
    /// </summary>
    public bool Hit(FxLook look, long attacker, string skill, in FxPlace centre, in FxPlace target, double at, bool own)
    {
        if (PlaysOnSwing(look.Family) || look.Family == FxFamily.Zone) return false;
        if (look.Family == FxFamily.Chain) return Hop(look, attacker, skill, target, at, own);
        if (!look.IsArea) return Play(look, target, at, own);
        var played = false;
        if (GroupOf(attacker, skill, at).Count++ == 0) played = Play(look, centre, at, own);
        return Play(look.BodyStar, target, at, own) | played;
    }

    /// <summary>One hop of a chain: the first from the caster, each next from the target the hop before hit, <see cref="FxFamilies.HopSeconds"/> later.</summary>
    private bool Hop(FxLook look, long attacker, string skill, in FxPlace target, double at, bool own)
    {
        ref var group = ref GroupOf(attacker, skill, at);
        var hop = group.Count++;
        var place = hop == 0 ? target.HopFrom(target.FromX, target.FromY, target.FromZ, 0) : target.HopFrom(group.LastX, group.LastY, group.LastZ, hop);
        (group.LastX, group.LastY, group.LastZ) = (target.ToX, target.ToY + target.Height * FxFamilies.ChainHeight, target.ToZ);   // the next hop leaves from this chest
        if (!Room(own)) return false;
        _model.Play(look, place, at + hop * FxFamilies.HopSeconds);
        return true;
    }

    /// <summary>The use of <paramref name="skill"/> by <paramref name="attacker"/> whose hits land at <paramref name="at"/>, whatever order that moment's hits come in.</summary>
    private ref UseGroup GroupOf(long attacker, string skill, double at)
    {
        if (at != _usesAt)
        {
            _usesAt = at;
            _groupCount = 0;
        }
        for (var i = 0; i < _groupCount; i++)
            if (_groups[i].Attacker == attacker && string.Equals(_groups[i].Skill, skill, StringComparison.Ordinal)) return ref _groups[i];
        var slot = _groupCount < _groups.Length ? _groupCount++ : _groups.Length - 1;   // past 16 uses in one moment the last slot is shared: a little wrong, never out of bounds
        _groups[slot] = new UseGroup { Attacker = attacker, Skill = skill };
        return ref _groups[slot];
    }

    /// <summary>
    /// A skill used that hit nothing (a <c>uses</c> entry) at <paramref name="place"/>: a heal, a buff, a status-only skill, a summon, a warp, a bolt that missed
    /// nobody. A zone's accent plays on its decal instead (<see cref="Zone"/>).
    /// </summary>
    public bool Use(FxLook look, in FxPlace place, double at, bool own)
    {
        if (look.Family == FxFamily.Zone || !Room(own)) return false;
        _model.Play(look, place, at, look.Family == FxFamily.Bolt ? UseFlightSeconds : 0);
        return true;
    }

    /// <summary>
    /// T-1092 batch b: a ground zone showed (T-1081): its accent plays once on its decal at <paramref name="place"/> (its centre, radius and side). It takes only half
    /// the pool, as the fights of others do, so zones cannot crowd out the player's own hits.
    /// </summary>
    public bool Zone(FxLook look, in FxPlace place, double at) => Play(look, place, at, own: false);

    /// <summary>A status started on someone (once, D-1091 status rule 1).</summary>
    public bool Status(FxLook look, in FxPlace place, double at, bool own) => Play(look, place, at, own);

    /// <summary>A death became visible: always shown (as the scene death effect was).</summary>
    public void Death(FxLook look, in FxPlace place, double at) => _model.Play(look, place, at);

    private bool Play(FxLook look, in FxPlace place, double at, bool own)
    {
        if (!Room(own)) return false;
        _model.Play(look, place, at);
        return true;
    }

    private bool Room(bool own)
    {
        if (own || Busy < _othersLimit) return true;
        Skipped++;
        return false;
    }

    /// <summary>The hits of one use landed so far at one moment, and where the last of them was (a chain's next hop starts there).</summary>
    private struct UseGroup
    {
        public long Attacker;
        public string? Skill;
        public int Count;
        public float LastX, LastY, LastZ;
    }
}
