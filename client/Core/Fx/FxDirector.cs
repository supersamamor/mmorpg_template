using System;

namespace Game.Client.Core.Fx;

/// <summary>
/// Decides which recipe effects play, and when (T-1092, D-1091): a skill's hit, a skill used that hit nothing, a status that starts, a death. The rules:
/// <list type="bullet">
/// <item>A bolt sets off when its hit swings and lands with it (<see cref="Swing"/>); its landing plays nothing more.</item>
/// <item>An area plays <b>once</b> per use at its centre, and a small star of its motif on every body it hit.</item>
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
    // The areas already played at the moment _areaAt (a moment's hits may come in any order, and several uses may land together).
    private const int MaxAreasAtOnce = 16;
    private readonly (long Attacker, string Skill)[] _areas = new (long, string)[MaxAreasAtOnce];
    private int _areaCount;
    private double _areaAt = double.NaN;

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

    /// <summary>A skill's hit swung at <paramref name="at"/> and lands at <paramref name="impactAt"/>: a bolt sets off now. False for every other family.</summary>
    public bool Swing(FxLook look, in FxPlace place, double at, double impactAt, bool own)
    {
        if (look.Family != FxFamily.Bolt || !Room(own)) return false;
        _model.Play(look, place, at, impactAt - at);
        return true;
    }

    /// <summary>
    /// A skill's hit landed at <paramref name="at"/> on <paramref name="target"/>. An area plays at <paramref name="centre"/> on its first hit of the use (same
    /// attacker, skill and moment) and a small star on every body; a bolt has played already; anything else plays on the target.
    /// </summary>
    public bool Hit(FxLook look, long attacker, string skill, in FxPlace centre, in FxPlace target, double at, bool own)
    {
        if (look.Family == FxFamily.Bolt) return false;
        if (!look.IsArea) return Play(look, target, at, own);
        var played = false;
        if (FirstAreaHit(attacker, skill, at)) played = Play(look, centre, at, own);
        return Play(look.BodyStar, target, at, own) | played;
    }

    /// <summary>True for the first hit of an area use at <paramref name="at"/> (one attacker, one skill), whatever order that moment's hits come in.</summary>
    private bool FirstAreaHit(long attacker, string skill, double at)
    {
        if (at != _areaAt)
        {
            _areaAt = at;
            _areaCount = 0;
        }
        for (var i = 0; i < _areaCount; i++)
            if (_areas[i].Attacker == attacker && string.Equals(_areas[i].Skill, skill, StringComparison.Ordinal)) return false;
        if (_areaCount < _areas.Length) _areas[_areaCount++] = (attacker, skill);
        return true;
    }

    /// <summary>A skill used that hit nothing (a <c>uses</c> entry) at <paramref name="place"/>: a heal, a buff, a status-only skill, a bolt that missed nobody.</summary>
    public bool Use(FxLook look, in FxPlace place, double at, bool own)
    {
        if (!Room(own)) return false;
        _model.Play(look, place, at, look.Family == FxFamily.Bolt ? UseFlightSeconds : 0);
        return true;
    }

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
}
