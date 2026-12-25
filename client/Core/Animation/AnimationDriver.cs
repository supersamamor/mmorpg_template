using System;
using Game.Shared.Vocabulary;

namespace Game.Client.Core.Animation;

/// <summary>The clips every animated model is expected to have (VOCABULARY "Animation ids"; a theme maps each to a clip name in its own library).</summary>
public enum AnimClip
{
    /// <summary>Standing.</summary>
    Idle = 0,

    /// <summary>Walking.</summary>
    Walk = 1,

    /// <summary>An attack, once.</summary>
    Attack = 2,

    /// <summary>Being hit, once.</summary>
    Hit = 3,

    /// <summary>Dying, once; the last pose holds.</summary>
    Die = 4,

    /// <summary>Casting (T-1090): loops while the entity's cast bar runs a skill whose <c>animation_id</c> is <c>cast</c>.</summary>
    Cast = 5,

    /// <summary>Sitting (T-1090): plays while the entity's cast bar runs a skill whose <c>animation_id</c> is <c>sit</c>; the last pose holds.</summary>
    Sit = 6,
}

/// <summary>Facts about <see cref="AnimClip"/>.</summary>
public static class AnimClips
{
    /// <summary>Number of clips.</summary>
    public const int Count = 7;

    /// <summary>The animation id (VOCABULARY) of a clip.</summary>
    public static string IdOf(AnimClip clip)
    {
        switch (clip)
        {
            case AnimClip.Walk: return AnimationIds.Walk;
            case AnimClip.Attack: return AnimationIds.Attack;
            case AnimClip.Hit: return AnimationIds.Hit;
            case AnimClip.Die: return AnimationIds.Die;
            case AnimClip.Cast: return AnimationIds.Cast;
            case AnimClip.Sit: return AnimationIds.Sit;
            default: return AnimationIds.Idle;
        }
    }

    /// <summary>True for the clips that repeat until something else replaces them (a cast lasts as long as its bar, longer than its clip).</summary>
    public static bool Loops(AnimClip clip) => clip == AnimClip.Idle || clip == AnimClip.Walk || clip == AnimClip.Cast;

    /// <summary>
    /// T-1090: the clip held while a cast bar runs a skill with <paramref name="animationId"/>: <see cref="AnimClip.Cast"/> or <see cref="AnimClip.Sit"/>; null
    /// for anything else (an <c>attack</c> skill swings when its hit lands, as an auto-attack does; no id, or one this client does not know, keeps walking or idling).
    /// </summary>
    public static AnimClip? HeldFor(string? animationId)
    {
        if (animationId == AnimationIds.Cast) return AnimClip.Cast;
        if (animationId == AnimationIds.Sit) return AnimClip.Sit;
        return null;
    }

    /// <summary>T-1090: what plays when a rig's library lacks <paramref name="clip"/>: a cast falls back to the attack, sitting to idling; null for the others.</summary>
    public static AnimClip? FallbackOf(AnimClip clip)
    {
        switch (clip)
        {
            case AnimClip.Cast: return AnimClip.Attack;
            case AnimClip.Sit: return AnimClip.Idle;
            default: return null;
        }
    }

    /// <summary>
    /// T-1090: the library clip name that plays for <paramref name="clip"/>, from clip names by <see cref="AnimClip"/> (null where the library has none): the
    /// clip's own, else its <see cref="FallbackOf"/>'s, else null.
    /// </summary>
    public static string? NameIn(string?[] names, AnimClip clip)
    {
        var name = names[(int)clip];
        if (name is not null) return name;
        return FallbackOf(clip) is { } fallback ? names[(int)fallback] : null;
    }
}

/// <summary>
/// Decides which clip an entity plays from what the view model says: dead, walking, a held clip (T-1090: casting or sitting while a cast bar runs), and
/// counters that go up on every attack or hit it is part of. Dying beats everything and holds; a hit interrupts an attack; an attack waits for a hit that is
/// playing; the held clip, else walking or idling, resumes when a one-shot ends. Pure: the Godot layer asks it, plays the clip, and calls <see cref="OnFinished"/> when a one-shot ends.
/// </summary>
public sealed class AnimationDriver
{
    private AnimClip _current;
    private bool _hasCurrent;
    private bool _oneShot;
    private int _seenAttacks;
    private int _seenHits;

    /// <summary>The clip being played, once one has started.</summary>
    public AnimClip Current => _current;

    /// <summary>True while a one-shot (attack, hit or die) plays.</summary>
    public bool OneShotActive => _oneShot;

    /// <summary>Forgets everything; the counters given are taken as already seen (a pooled visual meeting a new entity).</summary>
    public void Reset(int attackCount, int hitCount)
    {
        _hasCurrent = false;
        _oneShot = false;
        _seenAttacks = attackCount;
        _seenHits = hitCount;
    }

    /// <summary>One look at the entity. True when a new clip must start: it is in <paramref name="clip"/>.</summary>
    public bool Update(bool dead, bool walking, int attackCount, int hitCount, out AnimClip clip) => Update(dead, walking, null, attackCount, hitCount, out clip);

    /// <summary>
    /// One look at the entity, with <paramref name="held"/> (T-1090: <see cref="AnimClip.Cast"/> or <see cref="AnimClip.Sit"/> while a cast bar runs, else null)
    /// playing in place of walking or idling. True when a new clip must start: it is in <paramref name="clip"/>.
    /// </summary>
    public bool Update(bool dead, bool walking, AnimClip? held, int attackCount, int hitCount, out AnimClip clip)
    {
        var attacked = attackCount != _seenAttacks;
        var hit = hitCount != _seenHits;
        _seenAttacks = attackCount;
        _seenHits = hitCount;

        if (dead)
        {
            if (_hasCurrent && _current == AnimClip.Die)
            {
                clip = AnimClip.Die;
                return false;
            }
            return Start(AnimClip.Die, true, out clip);
        }
        if (_hasCurrent && _current == AnimClip.Die) _oneShot = false; // it came back to life

        if (hit) return Start(AnimClip.Hit, true, out clip);
        if (attacked && !(_oneShot && _current == AnimClip.Hit)) return Start(AnimClip.Attack, true, out clip);
        if (!_oneShot)
        {
            var steady = held ?? (walking ? AnimClip.Walk : AnimClip.Idle);
            if (!_hasCurrent || _current != steady) return Start(steady, false, out clip);
        }
        clip = _current;
        return false;
    }

    /// <summary>The engine says the clip that was playing ended. A one-shot hands back to the held clip, walking or idling; dying and sitting hold.</summary>
    public void OnFinished()
    {
        if (!_hasCurrent || _current == AnimClip.Die) return;
        if (_oneShot)
        {
            _oneShot = false;
            _hasCurrent = false; // the next Update picks walking or idling
        }
    }

    private bool Start(AnimClip clip, bool oneShot, out AnimClip started)
    {
        _current = clip;
        _hasCurrent = true;
        _oneShot = oneShot;
        started = clip;
        return true;
    }
}
