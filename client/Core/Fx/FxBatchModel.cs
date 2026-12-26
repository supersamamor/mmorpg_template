using System;

namespace Game.Client.Core.Fx;

/// <summary>
/// The effects playing now (T-1092, D-1091 choice 2 B): a fixed pool of one-shots, and once a frame the sprites they show, written into one buffer that the engine
/// layer copies into one multimesh (one draw call however many play). At the cap the oldest ends early (ARCHITECTURE §7.6, as the scene effects). Allocates
/// nothing after it is made; a frame with nothing playing costs one comparison.
/// </summary>
public sealed class FxBatchModel
{
    private readonly Shot[] _shots;
    private int _count;
    private int _serial;

    /// <summary>
    /// A pool of at most <paramref name="maxShots"/> effects at once, and room in the frame's sprites for <paramref name="loops"/> lasting looks (T-1092 batch c,
    /// <see cref="Loop"/>).
    /// </summary>
    public FxBatchModel(int maxShots, int loops = 0)
    {
        _shots = new Shot[Math.Max(1, maxShots)];
        Sprites = new FxSprite[_shots.Length * FxFamilies.MaxSprites + Math.Max(0, loops) * FxFamilies.MaxLoopSprites];
    }

    /// <summary>The most effects at once.</summary>
    public int Capacity => _shots.Length;

    /// <summary>Effects playing now.</summary>
    public int Count => _count;

    /// <summary>This frame's sprites: the first <see cref="SpriteCount"/> are valid until the next <see cref="Update"/>.</summary>
    public FxSprite[] Sprites { get; }

    /// <summary>How many of <see cref="Sprites"/> this frame shows.</summary>
    public int SpriteCount { get; private set; }

    /// <summary>Effects ever started (for measuring).</summary>
    public long Started { get; private set; }

    /// <summary>Effects that ended early for the cap (for measuring).</summary>
    public long EndedEarly { get; private set; }

    /// <summary>
    /// Starts <paramref name="look"/> at <paramref name="place"/> at view time <paramref name="now"/>. <paramref name="flightSeconds"/> is a bolt's flight before it
    /// lands (0 for everything else), added to its family's life.
    /// </summary>
    public void Play(FxLook look, in FxPlace place, double now, double flightSeconds = 0)
    {
        if (_count == _shots.Length)
        {
            Array.Copy(_shots, 1, _shots, 0, _count - 1);   // the oldest ends early
            _count--;
            EndedEarly++;
        }
        var life = FxFamilies.SecondsOf(look.Family);
        var flight = look.Family == FxFamily.Bolt ? Math.Max(FxFamilies.MinFlightSeconds, flightSeconds) : 0;
        _shots[_count++] = new Shot
        {
            Look = look,
            Place = place,
            Start = now,
            Seconds = life + flight,
            ImpactShare = flight <= 0 ? 0 : (float)(flight / (life + flight)),
            Seed = ++_serial,
        };
        Started++;
    }

    /// <summary>Ends every effect (a map change, a snapshot).</summary>
    public void Clear()
    {
        Array.Clear(_shots, 0, _count);
        _count = 0;
        SpriteCount = 0;
    }

    /// <summary>Drops the effects that are over and writes the sprites of the rest at view time <paramref name="now"/>. Returns the sprite count.</summary>
    public int Update(double now)
    {
        if (_count == 0)
        {
            SpriteCount = 0;
            return 0;
        }
        var kept = 0;
        var sprites = 0;
        for (var i = 0; i < _count; i++)
        {
            var shot = _shots[i];
            var t = (now - shot.Start) / shot.Seconds;
            if (t >= 1) continue;
            _shots[kept++] = shot;
            if (t < 0) continue;   // not yet (never happens with view time, kept for safety)
            FxFamilies.Emit(shot.Look, shot.Place, (float)t, shot.ImpactShare, shot.Seed, Sprites, ref sprites);
        }
        if (kept < _count) Array.Clear(_shots, kept, _count - kept);
        _count = kept;
        SpriteCount = sprites;
        return sprites;
    }

    /// <summary>
    /// T-1092 batch c: after <see cref="Update"/>, adds this frame's sprites of a lasting look <paramref name="seconds"/> after it began, at its bearer's
    /// <paramref name="place"/> (<see cref="FxFamilies.EmitLoop"/>), behind the one-shots in the same buffer, so it draws in the same one call. Nothing past the room
    /// the pool was made with.
    /// </summary>
    public void Loop(FxLook look, in FxPlace place, double seconds, int seed)
    {
        var sprites = SpriteCount;
        FxFamilies.EmitLoop(look, place, (float)seconds, seed, Sprites, ref sprites);
        SpriteCount = sprites;
    }

    /// <summary>The look of the effect at <paramref name="index"/> (0 the oldest), for tests and the scripted run's log.</summary>
    public FxLook LookAt(int index) => _shots[index].Look;

    /// <summary>The place of the effect at <paramref name="index"/>.</summary>
    public FxPlace PlaceAt(int index) => _shots[index].Place;

    private struct Shot
    {
        public FxLook Look;
        public FxPlace Place;
        public double Start;
        public double Seconds;
        public float ImpactShare;
        public int Seed;
    }
}
