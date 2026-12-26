using Game.Shared.Vocabulary;

namespace Game.Client.Core.Combat;

/// <summary>How a hit came out, as a closed set (the wire has the <c>HitResults</c> terms).</summary>
public enum HitKind
{
    /// <summary>A normal hit.</summary>
    Hit = 0,

    /// <summary>A critical hit.</summary>
    Crit = 1,

    /// <summary>The attack missed.</summary>
    Miss = 2,

    /// <summary>Damage from a status tick (poison, T-501): not an attack, so the source does not swing and no hit effect plays; the number shows.</summary>
    Status = 3,
}

/// <summary>Whose fight a hit is, from this client's point of view.</summary>
public enum HitSide
{
    /// <summary>Neither side is this client's character.</summary>
    Other = 0,

    /// <summary>This client's character dealt it.</summary>
    Dealt = 1,

    /// <summary>This client's character took it.</summary>
    Taken = 2,
}

/// <summary>
/// One hit at its impact moment: the single timing source for everything that reacts to a hit landing (hit reaction, damage number, effect, and the audio task).
/// Subscribe to <c>WorldView.Combat.Impact</c>. Presentation only; the server decided the outcome.
/// </summary>
/// <param name="Attacker">Attacker entity id.</param>
/// <param name="Target">Target entity id.</param>
/// <param name="Amount">Damage shown (0 for a miss).</param>
/// <param name="Kind">Hit, crit or miss.</param>
/// <param name="Side">Dealt by, taken by, or neither of this client's character.</param>
/// <param name="X">World X of the target when it landed.</param>
/// <param name="Z">World Z of the target when it landed.</param>
/// <param name="At">View-clock time of the impact, in seconds.</param>
/// <param name="Skill">T-1092: the skill that dealt it (the wire's fifth element), or null for an auto-attack, a status tick or a zone.</param>
public readonly record struct HitImpact(long Attacker, long Target, int Amount, HitKind Kind, HitSide Side, double X, double Z, double At, string? Skill = null);

/// <summary>Receives an impact. An <c>in</c> parameter keeps it allocation-free.</summary>
public delegate void ImpactHandler(in HitImpact impact);

/// <summary>
/// T-1092: a skill's hit swung at <paramref name="At"/> and lands at <paramref name="ImpactAt"/>: what a bolt needs to fly from the caster and arrive with the hit.
/// Positions are world X and Z of the attacker and the target when it swung.
/// </summary>
public readonly record struct SkillSwing(long Attacker, long Target, string Skill, HitSide Side, double FromX, double FromZ, double ToX, double ToZ, double At, double ImpactAt);

/// <summary>Receives a skill swing.</summary>
public delegate void SkillSwingHandler(in SkillSwing swing);

/// <summary>
/// T-1092: a skill used in view that hit nothing (a delta's <c>uses</c>: a heal, a buff, a status-only or ground skill), at the moment it shows: render time has
/// reached the tick it happened in. <paramref name="X"/>/<paramref name="Z"/> is where it was aimed (the target, or the ground cell's centre), <paramref name="FromX"/>/
/// <paramref name="FromZ"/> the caster (its aim spot when the caster is not in view). <paramref name="CellX"/>/<paramref name="CellZ"/> (T-1092 batch b) is the centre of
/// the cell the server named, which for a warp is where its caster lands, while <paramref name="X"/>/<paramref name="Z"/> follow a target still drawn where it was.
/// </summary>
public readonly record struct SkillUseShown(long Caster, string Skill, long? Target, HitSide Side, double FromX, double FromZ, double X, double Z, double At,
    double CellX = 0, double CellZ = 0);

/// <summary>Receives a skill use.</summary>
public delegate void SkillUseHandler(in SkillUseShown use);

/// <summary>Maps wire terms to <see cref="HitKind"/>.</summary>
public static class HitKinds
{
    /// <summary>The kind of a <c>HitResults</c> term; anything unknown counts as a plain hit.</summary>
    public static HitKind Of(string result) => result == HitResults.Crit ? HitKind.Crit : result == HitResults.Miss ? HitKind.Miss
        : result == HitResults.Status ? HitKind.Status : HitKind.Hit;
}
