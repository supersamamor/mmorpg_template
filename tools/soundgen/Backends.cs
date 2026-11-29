namespace Game.SoundGen;

/// <summary>What a back-end is asked for. <paramref name="Seconds"/> already includes what a loop's cross-fade needs.</summary>
public sealed record SoundRequest(string Key, string Kind, string Prompt, double Seconds, bool Loop, int Take, int SampleRate);

/// <summary>What a back-end says about what it made, for the licence record.</summary>
public sealed record SoundSource(string Backend, string Service, string Version, string Licence);

/// <summary>A source of sounds. <see cref="Prepare"/> refuses early, with what the owner has to do, before anything is generated.</summary>
public interface ISoundBackend
{
    string Name { get; }

    /// <summary>False for a back-end that cannot make music.</summary>
    bool MakesMusic { get; }

    /// <summary>Throws <see cref="SoundGenException"/> when it cannot run. Never installs, downloads or creates anything.</summary>
    SoundSource Prepare();

    /// <summary>Raw audio for each request, in order, handed over as it is made.</summary>
    IEnumerable<(SoundRequest Request, Pcm Audio)> Generate(IReadOnlyList<SoundRequest> requests);
}

/// <summary>
/// Plain synthesized sounds: tones and noise bursts, with no network and no model, so the whole pipeline runs anywhere. What a key gets follows from its kind
/// and a hash of the key and the take, so the same request always sounds the same.
/// </summary>
public sealed class PlaceholderBackend : ISoundBackend
{
    public const string BackendName = "placeholder";

    public string Name => BackendName;

    public bool MakesMusic => true;

    public SoundSource Prepare() => new(BackendName, "tools/soundgen synthesizer", "1", "Synthesized by this repository's code from tones and noise; no third-party material");

    public IEnumerable<(SoundRequest Request, Pcm Audio)> Generate(IReadOnlyList<SoundRequest> requests) => requests.Select(r => (r, Synthesize(r)));

    private static Pcm Synthesize(SoundRequest request)
    {
        var rate = request.SampleRate;
        var length = (int)(request.Seconds * rate);
        var random = new Noise(Hash(request.Key + "#" + request.Take));
        var samples = new float[length];
        var root = 220.0 * Math.Pow(2, random.Below(12) / 12.0);
        switch (request.Kind)
        {
            case "music": // a slow arpeggio over four chords
                var chords = new[] { 0, 5, 7, 5 };
                var intervals = new[] { 0, 4, 7, 12, 7, 4 };
                for (var n = 0; n < length; n++)
                {
                    var t = (double)n / rate;
                    var note = (int)(t / 0.4);
                    var into = t - note * 0.4;
                    var f = root * Math.Pow(2, (chords[note / 12 % 4] + intervals[note % 6]) / 12.0);
                    var env = Math.Min(1, into / 0.02) * Math.Exp(-into * 4);
                    var pad = Math.Sin(Math.PI * 2 * root / 2 * Math.Pow(2, chords[note / 12 % 4] / 12.0) * t);
                    samples[n] = (float)(0.35 * env * Math.Sin(Math.PI * 2 * f * t) + 0.12 * pad);
                }
                break;
            case "ambience": // low-passed noise that swells slowly
                var held = 0.0;
                var keep = 0.90 + 0.08 * random.Unit();
                for (var n = 0; n < length; n++)
                {
                    held = held * keep + (random.Unit() * 2 - 1) * (1 - keep);
                    var swell = 0.7 + 0.3 * Math.Sin(Math.PI * 2 * n / rate / 6.3);
                    samples[n] = (float)(held * swell * 1.5);
                }
                break;
            case "ui": // a short tone that bends up or down
                var bend = random.Below(2) == 0 ? 0.5 : -0.3;
                var phase = 0.0;
                for (var n = 0; n < length; n++)
                {
                    var x = (double)n / length;
                    phase += Math.PI * 2 * root * 3 * (1 + bend * x) / rate;
                    samples[n] = (float)(0.5 * Math.Sin(phase) * Math.Min(1, n / (0.004 * rate)) * Math.Exp(-x * 4));
                }
                break;
            default: // a noise burst over a falling tone
                var smooth = 0.0;
                var angle = 0.0;
                var mix = 0.2 + 0.6 * random.Unit();
                for (var n = 0; n < length; n++)
                {
                    var x = (double)n / length;
                    smooth = smooth * 0.6 + (random.Unit() * 2 - 1) * 0.4;
                    angle += Math.PI * 2 * root * (1.5 - x) / rate;
                    var env = Math.Min(1, n / (0.003 * rate)) * Math.Exp(-x * 3.5);
                    samples[n] = (float)(env * (mix * smooth + (1 - mix) * 0.6 * Math.Sin(angle)));
                }
                break;
        }
        return new Pcm(rate, new[] { samples });
    }

    private static uint Hash(string text)
    {
        var hash = 2166136261u;
        foreach (var c in text) hash = (hash ^ c) * 16777619u;
        return hash;
    }

    /// <summary>xorshift32: the same numbers on every machine and runtime.</summary>
    private sealed class Noise
    {
        private uint _state;

        public Noise(uint seed) => _state = seed == 0 ? 1 : seed;

        private uint Next()
        {
            _state ^= _state << 13;
            _state ^= _state >> 17;
            _state ^= _state << 5;
            return _state;
        }

        public double Unit() => Next() / (double)uint.MaxValue;

        public int Below(int count) => (int)(Next() % (uint)count);
    }
}
