namespace Game.SoundGen;

/// <summary>What one finished sound must be (from the sheet).</summary>
public sealed record ProcessTarget(
    int SampleRate, int MaxChannels, double Seconds, bool Loop, double LoudnessLufs, double PeakDb, double TrimDb, double LoopFadeSeconds);

/// <summary>The finished samples and what was measured on them. <paramref name="Lufs"/> may sit under the target when the peak ceiling does not allow it.</summary>
public sealed record Processed(Pcm Audio, double Lufs, double PeakDb);

/// <summary>
/// Downmix, resample, trim silence, cut to the target length, make a loop seamless (or fade a one-shot's ends), then bring the loudness to the target under a
/// peak ceiling.
/// </summary>
public static class PostProcess
{
    /// <summary>How close to the target loudness the result is brought, in LU, when the ceiling allows it.</summary>
    public const double LoudnessTolerance = 0.3;

    private const double PreRollSeconds = 0.005;
    private const double TailSeconds = 0.030;
    private const double FadeInSeconds = 0.002;
    private const double FadeOutSeconds = 0.015;

    public static Processed Run(Pcm source, ProcessTarget target)
    {
        var audio = Trim(source.Downmix(target.MaxChannels).Resample(target.SampleRate), target.TrimDb);
        var wanted = (int)Math.Round(target.Seconds * target.SampleRate);
        audio = target.Loop ? MakeLoop(audio, wanted, (int)Math.Round(target.LoopFadeSeconds * target.SampleRate)) : OneShot(audio, wanted);
        return Normalise(audio, target);
    }

    /// <summary>
    /// A finished recording made to repeat (T-1049, an imported music loop): only brought to the target's channels, rate and loudness under the ceiling. Nothing is
    /// trimmed, cut or cross-faded, because its own end already runs into its start.
    /// </summary>
    public static Processed Whole(Pcm source, ProcessTarget target)
    {
        var audio = source.Downmix(target.MaxChannels).Resample(target.SampleRate);
        if (audio.Peak() < 1e-4f) throw new SoundGenException("the recording is silent");
        return Normalise(audio, target);
    }

    /// <summary>Cuts what is quieter than <paramref name="thresholdDb"/> under the loudest sample from both ends, keeping a little room around the sound.</summary>
    public static Pcm Trim(Pcm audio, double thresholdDb)
    {
        var peak = audio.Peak();
        if (peak < 1e-4f) throw new SoundGenException("the generated sound is silent; generate it again");
        var threshold = peak * (float)Math.Pow(10, thresholdDb / 20);
        bool Loud(int n) => audio.Channels.Any(c => Math.Abs(c[n]) >= threshold);
        var first = 0;
        while (!Loud(first)) first++;
        var last = audio.Length - 1;
        while (!Loud(last)) last--;
        first = Math.Max(0, first - (int)(PreRollSeconds * audio.SampleRate));
        last = Math.Min(audio.Length - 1, last + (int)(TailSeconds * audio.SampleRate));
        return audio.Slice(first, last - first + 1);
    }

    /// <summary>A one-shot is never longer than its target; a shorter sound stays as long as it is. Both ends are faded so neither clicks.</summary>
    private static Pcm OneShot(Pcm audio, int wanted)
    {
        var cut = audio.Length > wanted;
        var result = audio.Slice(0, Math.Min(audio.Length, wanted));
        // A cut sound needs a longer fade than one that had already died away.
        var fadeIn = Math.Min(result.Length / 4, (int)(FadeInSeconds * audio.SampleRate));
        var fadeOut = Math.Min(result.Length / 2, Math.Max((int)(FadeOutSeconds * audio.SampleRate), cut ? result.Length / 5 : 0));
        foreach (var channel in result.Channels)
        {
            for (var n = 0; n < fadeIn; n++) channel[n] *= (float)n / fadeIn;
            for (var n = 0; n < fadeOut; n++) channel[channel.Length - 1 - n] *= (float)n / fadeOut;
        }
        return result;
    }

    /// <summary>
    /// A seamless loop: the result is the first <c>length</c> samples, and its head is cross-faded (equal power) with what followed its end. So the sample after the
    /// last is the one that came after it in the source. A source too short for the target gives a shorter loop.
    /// </summary>
    private static Pcm MakeLoop(Pcm audio, int wanted, int fade)
    {
        fade = Math.Clamp(fade, 1, audio.Length / 4 > 0 ? audio.Length / 4 : 1);
        var length = Math.Min(wanted, audio.Length - fade);
        if (length <= fade) throw new SoundGenException("the generated sound is too short to loop");
        var channels = audio.Channels.Select(input =>
        {
            var output = input.AsSpan(0, length).ToArray();
            for (var n = 0; n < fade; n++)
            {
                var t = (n + 0.5) / fade * Math.PI / 2;
                output[n] = (float)(input[n] * Math.Sin(t) + input[length + n] * Math.Cos(t));
            }
            // The first sample is exactly the source's continuation, so the step from the last sample into it is the source's own.
            output[0] = input[length];
            return output;
        }).ToArray();
        return new Pcm(audio.SampleRate, channels);
    }

    private static Processed Normalise(Pcm audio, ProcessTarget target)
    {
        var start = Loudness.Integrated(audio);
        if (double.IsNegativeInfinity(start)) throw new SoundGenException("the generated sound is too quiet to measure; generate it again");
        var ceiling = (float)Math.Pow(10, target.PeakDb / 20);
        var gainDb = target.LoudnessLufs - start;
        Pcm result = audio;
        var lufs = start;
        // The limiter takes some loudness back when peaks are cut, so the gain is raised until the target is met or the limit stops it.
        for (var round = 0; round < 8; round++)
        {
            result = Limit(Gain(audio, (float)Math.Pow(10, gainDb / 20)), ceiling, target.Loop);
            lufs = Loudness.Integrated(result);
            var miss = target.LoudnessLufs - lufs;
            if (Math.Abs(miss) <= LoudnessTolerance / 2) break;
            gainDb += miss;
            if (gainDb - (target.LoudnessLufs - start) > 18) break; // 18 dB into the limiter is as far as a sound still sounds like itself
        }
        return new Processed(result, lufs, 20 * Math.Log10(Math.Max(result.Peak(), 1e-9f)));
    }

    private static Pcm Gain(Pcm audio, float gain) => new(audio.SampleRate, audio.Channels.Select(c => c.Select(v => v * gain).ToArray()).ToArray());

    /// <summary>A look-ahead peak limiter with one gain for all channels. For a loop the gain curve is computed around the seam, so it has no step there.</summary>
    private static Pcm Limit(Pcm audio, float ceiling, bool loop)
    {
        var length = audio.Length;
        var needed = new float[length];
        var over = false;
        for (var n = 0; n < length; n++)
        {
            var peak = 0f;
            foreach (var channel in audio.Channels) peak = Math.Max(peak, Math.Abs(channel[n]));
            needed[n] = peak > ceiling ? ceiling / peak : 1f;
            over |= peak > ceiling;
        }
        if (!over) return audio;

        var ahead = Math.Max(1, audio.SampleRate / 500); // 2 ms
        var release = (float)Math.Exp(-1.0 / (0.050 * audio.SampleRate));
        var gain = new float[length];
        var held = 1f;
        // Release runs forward, the approach to a peak runs backward; a loop goes round twice so the state at the seam is the state after the end.
        for (var i = 0; i < (loop ? 2 : 1) * length; i++)
        {
            var n = i % length;
            held = Math.Min(needed[n], 1 - (1 - held) * release);
            gain[n] = held;
        }
        var attack = 1f / ahead;
        held = 1f;
        for (var i = (loop ? 2 : 1) * length - 1; i >= 0; i--)
        {
            var n = i % length;
            held = Math.Min(gain[n], held + attack);
            gain[n] = held;
        }
        return new Pcm(audio.SampleRate, audio.Channels.Select(c => c.Select((v, n) => v * gain[n]).ToArray()).ToArray());
    }
}
