using System.Buffers.Binary;

namespace Game.SoundGen;

/// <summary>Audio samples in memory: one array per channel, all the same length, nominally in -1 to 1.</summary>
public sealed class Pcm
{
    public Pcm(int sampleRate, float[][] channels)
    {
        if (sampleRate <= 0) throw new SoundGenException($"sample rate {sampleRate} is not above 0");
        if (channels.Length == 0 || channels.Any(c => c.Length != channels[0].Length)) throw new SoundGenException("audio needs at least one channel, all of one length");
        SampleRate = sampleRate;
        Channels = channels;
    }

    public int SampleRate { get; }

    public float[][] Channels { get; }

    public int Length => Channels[0].Length;

    public double Seconds => (double)Length / SampleRate;

    public float Peak()
    {
        var peak = 0f;
        foreach (var channel in Channels)
            foreach (var v in channel)
                peak = Math.Max(peak, Math.Abs(v));
        return peak;
    }

    public Pcm Slice(int start, int count) => new(SampleRate, Channels.Select(c => c.AsSpan(start, count).ToArray()).ToArray());

    /// <summary>At most <paramref name="max"/> channels. Extra channels are averaged into the kept ones; a mono source stays mono.</summary>
    public Pcm Downmix(int max)
    {
        if (Channels.Length <= max) return this;
        var mixed = new float[max][];
        for (var o = 0; o < max; o++)
        {
            var sources = Channels.Where((_, i) => i % max == o).ToArray();
            mixed[o] = new float[Length];
            for (var n = 0; n < Length; n++) mixed[o][n] = sources.Sum(c => c[n]) / sources.Length;
        }
        return new Pcm(SampleRate, mixed);
    }

    /// <summary>Resamples with a windowed-sinc filter (32 zero crossings, Blackman window).</summary>
    public Pcm Resample(int rate)
    {
        if (rate == SampleRate) return this;
        const int zeros = 32;
        var ratio = (double)rate / SampleRate;
        var cutoff = Math.Min(1.0, ratio) * 0.97;
        var reach = zeros / cutoff;
        var length = (int)Math.Round(Length * ratio);
        var output = new float[Channels.Length][];
        for (var c = 0; c < Channels.Length; c++)
        {
            var input = Channels[c];
            var result = new float[length];
            for (var n = 0; n < length; n++)
            {
                var at = n / ratio;
                var from = Math.Max(0, (int)Math.Ceiling(at - reach));
                var to = Math.Min(input.Length - 1, (int)Math.Floor(at + reach));
                var sum = 0.0;
                for (var i = from; i <= to; i++)
                {
                    var x = (at - i) * cutoff;
                    var sinc = Math.Abs(x) < 1e-9 ? 1.0 : Math.Sin(Math.PI * x) / (Math.PI * x);
                    var w = x / zeros; // -1 to 1
                    var window = 0.42 + 0.5 * Math.Cos(Math.PI * w) + 0.08 * Math.Cos(2 * Math.PI * w);
                    sum += input[i] * sinc * window * cutoff;
                }
                result[n] = (float)sum;
            }
            output[c] = result;
        }
        return new Pcm(rate, output);
    }

    // ---------------- WAV (what the local model's runner writes) and raw 16-bit PCM (what the hosted API returns) ----------------

    public static Pcm FromRaw16(byte[] bytes, int sampleRate, int channels = 1)
    {
        var frames = bytes.Length / 2 / channels;
        var result = new float[channels][];
        for (var c = 0; c < channels; c++)
        {
            result[c] = new float[frames];
            for (var n = 0; n < frames; n++) result[c][n] = BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan((n * channels + c) * 2)) / 32768f;
        }
        return new Pcm(sampleRate, result);
    }

    /// <summary>Reads a RIFF WAVE file: 16 or 24 bit integers, or 32 bit floats.</summary>
    public static Pcm FromWav(byte[] bytes)
    {
        if (bytes.Length < 44 || !bytes.AsSpan(0, 4).SequenceEqual("RIFF"u8) || !bytes.AsSpan(8, 4).SequenceEqual("WAVE"u8))
            throw new SoundGenException("not a WAV file");
        int format = 0, channels = 0, rate = 0, bits = 0;
        for (var at = 12; at + 8 <= bytes.Length;)
        {
            var id = bytes.AsSpan(at, 4);
            var size = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(at + 4));
            var body = at + 8;
            if (size < 0 || body + size > bytes.Length) size = bytes.Length - body;
            if (id.SequenceEqual("fmt "u8))
            {
                format = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(body));
                channels = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(body + 2));
                rate = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(body + 4));
                bits = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(body + 14));
                if (format == 0xFFFE && size >= 26) format = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(body + 24)); // WAVE_FORMAT_EXTENSIBLE
            }
            else if (id.SequenceEqual("data"u8))
            {
                var isFloat = format == 3 && bits == 32;
                if (channels <= 0 || !(isFloat || (format == 1 && bits is 16 or 24))) throw new SoundGenException($"WAV format {format} with {bits} bits is not read");
                var width = bits / 8;
                var frames = size / width / channels;
                var result = new float[channels][];
                for (var c = 0; c < channels; c++)
                {
                    result[c] = new float[frames];
                    for (var n = 0; n < frames; n++)
                    {
                        var p = bytes.AsSpan(body + (n * channels + c) * width);
                        var v = isFloat ? BinaryPrimitives.ReadSingleLittleEndian(p)
                            : width == 2 ? BinaryPrimitives.ReadInt16LittleEndian(p) / 32768f
                            : ((p[0] << 8 | p[1] << 16 | p[2] << 24) >> 8) / 8388608f;
                        result[c][n] = float.IsFinite(v) ? v : 0f;
                    }
                }
                return new Pcm(rate, result);
            }
            at = body + size + (size & 1);
        }
        throw new SoundGenException("the WAV file has no data chunk");
    }
}

/// <summary>A refusal or failure the tool reports as one message, with no stack trace.</summary>
public sealed class SoundGenException : Exception
{
    public SoundGenException(string message) : base(message) { }
}
