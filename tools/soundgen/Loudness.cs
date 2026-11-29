namespace Game.SoundGen;

/// <summary>
/// Programme loudness after ITU-R BS.1770: K-weighting, 400 ms blocks every 100 ms, an absolute gate at -70 LUFS and a relative gate 10 LU under the mean.
/// A sound shorter than one block is measured as one block, so a tap of 0.1 s has a number too.
/// </summary>
public static class Loudness
{
    private const double Offset = -0.691;
    private const double AbsoluteGate = -70;
    private const double RelativeGate = -10;

    /// <summary>Loudness in LUFS, or negative infinity for silence.</summary>
    public static double Integrated(Pcm audio)
    {
        var weighted = audio.Channels.Select(c => KWeight(c, audio.SampleRate)).ToArray();
        var block = Math.Min(audio.Length, (int)Math.Round(audio.SampleRate * 0.4));
        if (block == 0) return double.NegativeInfinity;
        var step = Math.Max(1, (int)Math.Round(audio.SampleRate * 0.1));
        var powers = new List<double>();
        for (var start = 0; start + block <= audio.Length; start += step)
        {
            var power = 0.0;
            foreach (var channel in weighted)
            {
                var sum = 0.0;
                for (var n = start; n < start + block; n++) sum += channel[n] * channel[n];
                power += sum / block;
            }
            powers.Add(power);
        }
        var loud = powers.Where(p => ToLufs(p) > AbsoluteGate).ToList();
        if (loud.Count == 0) return double.NegativeInfinity;
        var gate = ToLufs(loud.Average()) + RelativeGate;
        return ToLufs(loud.Where(p => ToLufs(p) > gate).Average());
    }

    private static double ToLufs(double power) => Offset + 10 * Math.Log10(Math.Max(power, 1e-20));

    // The two filters of BS.1770, designed for any sample rate (the standard lists their coefficients at 48 kHz only).
    private static double[] KWeight(float[] input, int rate)
    {
        var k = Math.Tan(Math.PI * 1681.974450955533 / rate);
        const double q = 0.7071752369554196;
        var vh = Math.Pow(10, 3.999843853973347 / 20);
        var vb = Math.Pow(vh, 0.4996667741545416);
        var a0 = 1 + k / q + k * k;
        var shelved = Biquad(input.Select(v => (double)v).ToArray(),
            (vh + vb * k / q + k * k) / a0, 2 * (k * k - vh) / a0, (vh - vb * k / q + k * k) / a0, 2 * (k * k - 1) / a0, (1 - k / q + k * k) / a0);

        k = Math.Tan(Math.PI * 38.13547087602444 / rate);
        const double q2 = 0.5003270373238773;
        a0 = 1 + k / q2 + k * k;
        return Biquad(shelved, 1, -2, 1, 2 * (k * k - 1) / a0, (1 - k / q2 + k * k) / a0);
    }

    private static double[] Biquad(double[] input, double b0, double b1, double b2, double a1, double a2)
    {
        var output = new double[input.Length];
        double x1 = 0, x2 = 0, y1 = 0, y2 = 0;
        for (var n = 0; n < input.Length; n++)
        {
            var y = b0 * input[n] + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
            (x2, x1, y2, y1) = (x1, input[n], y1, y);
            output[n] = y;
        }
        return output;
    }
}
