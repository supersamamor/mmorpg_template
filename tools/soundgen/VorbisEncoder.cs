using System.Numerics;
using System.Text;

namespace Game.SoundGen;

/// <summary>
/// A small Ogg Vorbis I encoder, because the client plays OGG Vorbis and the tool must not need ffmpeg, a native library or a package download (T-813).
/// It keeps to one corner of the format: one block size (1024), one floor (type 1, 31 inner points), one residue (type 1) with lattice books, no channel
/// coupling, and Huffman codes built from each file's own symbols. Quality comes from one number, <c>snr</c>: how many dB under each band's level the
/// quantisation noise is put. <see cref="Encode(Pcm, int, bool)"/> lowers it until the file fits its size budget. The output depends only on the input.
/// </summary>
public static class VorbisEncoder
{
    private const int Block = 1024;
    private const int Half = Block / 2;
    private const int PartitionSize = 32;
    private const double BestSnr = 24;
    private const double WorstSnr = 2;

    /// <summary>The floor's inner points (spectral lines of 512), denser at low frequencies.</summary>
    private static readonly int[] Posts = { 2, 4, 6, 8, 10, 12, 14, 17, 20, 24, 28, 33, 39, 46, 54, 63, 74, 87, 102, 119, 139, 162, 188, 217, 249, 283, 319, 356, 394, 434, 474 };

    /// <summary>One residue class: the largest absolute value it holds, and its books by cascade pass as (dimensions, lattice values per dimension, step).</summary>
    private static readonly (int Max, (int Dim, int Values, int Step)[] Books)[] Classes =
    {
        (0, Array.Empty<(int, int, int)>()),
        (1, new[] { (4, 3, 1) }),
        (2, new[] { (4, 5, 1) }),
        (4, new[] { (2, 9, 1) }),
        (8, new[] { (2, 17, 1) }),
        (16, new[] { (2, 33, 1) }),
        (263, new[] { (1, 33, 16), (2, 17, 1) }), // two passes: sixteens, then the rest
    };

    private static readonly float[] Window = Enumerable.Range(0, Block)
        .Select(i => { var s = Math.Sin(Math.PI * (i + 0.5) / Block); return (float)Math.Sin(Math.PI / 2 * s * s); }).ToArray();

    private static readonly float[][] Basis = Enumerable.Range(0, Half)
        .Select(k => Enumerable.Range(0, Block).Select(n => (float)(Math.Cos(2 * Math.PI / Block * (n + 0.5 + Block / 4.0) * (k + 0.5)) * 4 / Block)).ToArray()).ToArray();

    /// <summary>The floor's value table: 256 steps, even in dB, up to 1.</summary>
    private const double FloorBottom = 1.0649863e-07;
    private static readonly double FloorRatio = Math.Pow(1 / FloorBottom, 1.0 / 255);
    private static readonly double[] FloorValue = Enumerable.Range(0, 256).Select(i => FloorBottom * Math.Pow(FloorRatio, i)).ToArray();

    /// <summary>The file at the best quality that fits <paramref name="maxBytes"/>.</summary>
    public static byte[] Encode(Pcm audio, int maxBytes, bool loop)
    {
        var spectra = Analyse(audio, loop);
        var best = Write(audio, spectra, BestSnr);
        if (best.Length <= maxBytes) return best;
        var worst = Write(audio, spectra, WorstSnr);
        if (worst.Length > maxBytes)
            throw new SoundGenException($"{audio.Seconds:0.0} s of {audio.Channels.Length}-channel audio is {worst.Length / 1024} KB even at the lowest quality, over its budget of {maxBytes / 1024} KB; make the sound shorter in the sheet");
        double low = WorstSnr, high = BestSnr;
        var fit = worst;
        for (var i = 0; i < 6; i++)
        {
            var middle = (low + high) / 2;
            var bytes = Write(audio, spectra, middle);
            if (bytes.Length <= maxBytes) (low, fit) = (middle, bytes);
            else high = middle;
        }
        return fit;
    }

    /// <summary>The MDCT of every block, [block][channel][line].</summary>
    private static float[][][] Analyse(Pcm audio, bool loop)
    {
        if (audio.Channels.Length is < 1 or > 2) throw new SoundGenException("only mono and stereo are encoded");
        if (audio.Length == 0) throw new SoundGenException("there is no audio to encode");
        var blocks = (audio.Length + Half - 1) / Half + 1;
        var padded = audio.Channels.Select(c =>
        {
            var p = new float[(blocks + 1) * Half];
            // Block i starts at i * Half here; the decoder gives back the samples from Half on. A loop is continued across both ends, so the seam is coded
            // as the continuous signal it is.
            for (var n = 0; n < p.Length; n++)
            {
                var at = n - Half;
                p[n] = at >= 0 && at < c.Length ? c[at] : loop ? c[((at % c.Length) + c.Length) % c.Length] : 0f;
            }
            return p;
        }).ToArray();

        var result = new float[blocks][][];
        Parallel.For(0, blocks, b =>
        {
            result[b] = new float[padded.Length][];
            var windowed = new float[Block];
            for (var c = 0; c < padded.Length; c++)
            {
                for (var n = 0; n < Block; n++) windowed[n] = padded[c][b * Half + n] * Window[n];
                var lines = result[b][c] = new float[Half];
                for (var k = 0; k < Half; k++) lines[k] = Dot(windowed, Basis[k]);
            }
        });
        return result;
    }

    private static float Dot(float[] a, float[] b)
    {
        var sum = Vector<float>.Zero;
        var width = Vector<float>.Count;
        var n = 0;
        for (; n <= a.Length - width; n += width) sum += new Vector<float>(a, n) * new Vector<float>(b, n);
        var total = Vector.Sum(sum);
        for (; n < a.Length; n++) total += a[n] * b[n];
        return total;
    }

    // ---------------- quantisation ----------------

    private sealed class Channel
    {
        public bool Silent;
        public int[] FloorCodes = Array.Empty<int>(); // as written: two end points, then one coded value per inner point
        public int[] Residue = new int[Half];
        public int[] Class = Array.Empty<int>();
    }

    private static byte[] Write(Pcm audio, float[][][] spectra, double snr)
    {
        var channels = audio.Channels.Length;
        var rate = audio.SampleRate;
        // Lines above 16 kHz are not coded; the residue covers whole partitions.
        var coded = Math.Min(Half, (int)Math.Ceiling(Math.Min(16000.0, rate / 2.0) / (rate / 2.0) * Half / PartitionSize) * PartitionSize);
        var partitions = coded / PartitionSize;

        var blocks = spectra.Select(block => block.Select(lines => Quantise(lines, rate, coded, snr)).ToArray()).ToArray();

        // First pass: count every Huffman symbol, so each book's code lengths fit this file.
        var floorCounts = new long[256];
        var classCounts = new long[Classes.Length * Classes.Length];
        var books = Classes.SelectMany(c => c.Books).ToArray();
        var bookCounts = books.Select(b => new long[Pow(b.Values, b.Dim)]).ToArray();
        foreach (var block in blocks)
        {
            foreach (var channel in block.Where(c => !c.Silent))
                for (var i = 2; i < channel.FloorCodes.Length; i++) floorCounts[channel.FloorCodes[i]]++;
            VisitResidue(block, partitions, classword => classCounts[classword]++, (book, entry) => bookCounts[book][entry]++);
        }

        var floorBook = new Huffman(floorCounts);
        var classBook = new Huffman(classCounts);
        var residueBooks = bookCounts.Select(c => new Huffman(c)).ToArray();

        var packets = new List<byte[]>(blocks.Length);
        var bits = new BitWriter();
        foreach (var block in blocks)
        {
            bits.Clear();
            bits.Write(0, 1); // an audio packet; with one mode there are no mode bits
            foreach (var channel in block)
            {
                bits.Write(channel.Silent ? 0u : 1u, 1);
                if (channel.Silent) continue;
                bits.Write((uint)channel.FloorCodes[0], 8);
                bits.Write((uint)channel.FloorCodes[1], 8);
                for (var i = 2; i < channel.FloorCodes.Length; i++) floorBook.Write(bits, channel.FloorCodes[i]);
            }
            VisitResidue(block, partitions, classword => classBook.Write(bits, classword), (book, entry) => residueBooks[book].Write(bits, entry));
            packets.Add(bits.ToArray());
        }

        var ogg = new OggWriter();
        ogg.Packets(new[] { Identification(channels, rate) }, 0, first: true);
        ogg.Packets(new[] { Comment(), Setup(coded, floorBook, classBook, books, residueBooks) }, 0);
        // Packet i completes the samples up to i * Half; the last page's position cuts the stream to the exact length.
        for (var start = 0; start < packets.Count;)
        {
            var count = 0;
            var segments = 0;
            // The first audio page is short, so a decoder never has to guess whether the last page's position cuts the start or the end.
            var most = start == 0 && packets.Count > 2 ? 2 : 64;
            while (start + count < packets.Count && count < most && segments + packets[start + count].Length / 255 + 1 <= 255)
                segments += packets[start + count++].Length / 255 + 1;
            if (count == 0) throw new InvalidOperationException("an audio packet does not fit one Ogg page");
            var last = start + count == packets.Count;
            ogg.Packets(packets.GetRange(start, count), last ? audio.Length : (long)(start + count - 1) * Half, last: last);
            start += count;
        }
        return ogg.ToArray();
    }

    private static Channel Quantise(float[] lines, int rate, int coded, double snr)
    {
        var channel = new Channel { Class = new int[coded / PartitionSize] };
        var loudest = 0.0;
        for (var k = 0; k < coded; k++) loudest = Math.Max(loudest, Math.Abs(lines[k]));
        if (loudest < 3e-5) { channel.Silent = true; return channel; } // -90 dBFS

        // The wanted quantisation step at each floor point: under the band's level by snr dB, but no finer than what the louder parts of the block hide
        // (-50 dB under the loudest band) or what the ear hears at all (more at the top of the spectrum).
        var x = new int[Posts.Length + 2];
        x[0] = 0;
        x[1] = Half;
        Posts.CopyTo(x, 2);
        var sorted = x.OrderBy(v => v).ToArray();
        var level = new double[sorted.Length];
        for (var i = 0; i < sorted.Length; i++)
        {
            var from = i == 0 ? 0 : (sorted[i - 1] + sorted[i]) / 2;
            var to = i == sorted.Length - 1 ? Half : Math.Max(from + 1, (sorted[i] + sorted[i + 1] + 1) / 2);
            var sum = 0.0;
            for (var k = from; k < to && k < Half; k++) sum += lines[k] * lines[k];
            level[i] = Math.Sqrt(sum / Math.Max(1, Math.Min(to, Half) - from));
        }
        var strongest = level.Max();
        var target = new int[x.Length];
        for (var i = 0; i < x.Length; i++)
        {
            var at = Array.IndexOf(sorted, x[i]);
            var hertz = (double)x[i] / Half * rate / 2;
            var heard = 4e-5 * (1 + Math.Pow(hertz / 7000, 4)) * (hertz < 120 ? 120 / Math.Max(hertz, 30) : 1);
            var step = Math.Max(Math.Max(level[at] * Math.Pow(10, -snr / 20) * 2.2, strongest * Math.Pow(10, -(26 + snr) / 20)), heard);
            target[i] = Math.Clamp((int)Math.Round(Math.Log(step / FloorBottom) / Math.Log(FloorRatio)), 0, 255);
        }

        var curve = FloorCurve(x, target, out channel.FloorCodes);
        for (var k = 0; k < coded; k++)
        {
            var v = lines[k] / FloorValue[curve[k]];
            // Rounding leans to zero (0.6 instead of 0.5): fewer bits for noise nobody misses.
            var q = (int)(Math.Abs(v) + 0.4);
            channel.Residue[k] = Math.Min(q, Classes[^1].Max) * Math.Sign(v);
        }
        for (var p = 0; p < channel.Class.Length; p++)
        {
            var max = 0;
            for (var k = p * PartitionSize; k < (p + 1) * PartitionSize; k++) max = Math.Max(max, Math.Abs(channel.Residue[k]));
            var type = 0;
            while (Classes[type].Max < max) type++;
            channel.Class[p] = type;
        }
        return channel;
    }

    /// <summary>Codes the floor points as the format predicts them (each from its neighbours so far) and draws the curve exactly as a decoder will.</summary>
    private static int[] FloorCurve(int[] x, int[] target, out int[] codes)
    {
        const int range = 256;
        var final = new int[x.Length];
        var used = new bool[x.Length];
        codes = new int[x.Length];
        codes[0] = final[0] = target[0];
        codes[1] = final[1] = target[1];
        used[0] = used[1] = true;
        for (var i = 2; i < x.Length; i++)
        {
            int low = -1, high = -1;
            for (var j = 0; j < i; j++)
            {
                if (x[j] < x[i] && (low < 0 || x[j] > x[low])) low = j;
                if (x[j] > x[i] && (high < 0 || x[j] < x[high])) high = j;
            }
            var predicted = Point(x[low], final[low], x[high], final[high], x[i]);
            var highRoom = range - predicted;
            var lowRoom = predicted;
            var room = Math.Min(highRoom, lowRoom) * 2;
            var difference = target[i] - predicted;
            if (Math.Abs(difference) <= 1) difference = 0; // half a dB is not worth bits
            int code;
            if (difference == 0) code = 0;
            else if (difference > 0 ? 2 * difference < room : -2 * difference <= room) code = difference > 0 ? 2 * difference : -2 * difference - 1;
            else code = highRoom > lowRoom ? difference + lowRoom : highRoom - difference - 1;
            codes[i] = code;
            final[i] = difference == 0 ? predicted : target[i];
            if (code != 0) used[i] = used[low] = used[high] = true;
        }

        var curve = new int[Half];
        var order = Enumerable.Range(0, x.Length).OrderBy(i => x[i]).ToArray();
        int lx = 0, ly = final[order[0]], hx = 0, hy = ly;
        foreach (var i in order.Skip(1))
        {
            if (!used[i]) continue;
            (hx, hy) = (x[i], final[i]);
            Line(curve, lx, ly, hx, hy);
            (lx, ly) = (hx, hy);
        }
        for (var k = hx; k < Half; k++) curve[k] = hy;
        return curve;
    }

    private static int Point(int x0, int y0, int x1, int y1, int x)
    {
        var offset = Math.Abs(y1 - y0) * (x - x0) / (x1 - x0);
        return y1 < y0 ? y0 - offset : y0 + offset;
    }

    private static void Line(int[] curve, int x0, int y0, int x1, int y1)
    {
        var dy = y1 - y0;
        var adx = x1 - x0;
        var step = dy / adx;
        var away = dy < 0 ? step - 1 : step + 1;
        var remainder = Math.Abs(dy) - Math.Abs(step) * adx;
        var y = y0;
        var error = 0;
        if (x0 < curve.Length) curve[x0] = y;
        for (var x = x0 + 1; x < x1; x++)
        {
            error += remainder;
            if (error >= adx) { error -= adx; y += away; }
            else y += step;
            if (x < curve.Length) curve[x] = y;
        }
    }

    /// <summary>Walks one block's residue symbols in the order a type 1 residue is read: two partitions share a class word, then each pass's books.</summary>
    private static void VisitResidue(Channel[] block, int partitions, Action<int> classword, Action<int, int> entry)
    {
        var sounding = block.Where(c => !c.Silent).ToArray();
        var passes = Classes.Max(c => c.Books.Length);
        for (var pass = 0; pass < passes; pass++)
            for (var p = 0; p < partitions;)
            {
                if (pass == 0)
                    foreach (var c in sounding)
                        classword(c.Class[p] * Classes.Length + (p + 1 < partitions ? c.Class[p + 1] : 0));
                for (var i = 0; i < 2 && p < partitions; i++, p++)
                    foreach (var c in sounding)
                    {
                        var type = c.Class[p];
                        if (pass >= Classes[type].Books.Length) continue;
                        var book = Classes.Take(type).Sum(k => k.Books.Length) + pass;
                        var (dim, values, step) = Classes[type].Books[pass];
                        for (var at = p * PartitionSize; at < (p + 1) * PartitionSize; at += dim)
                        {
                            var index = 0;
                            for (var d = dim - 1; d >= 0; d--) index = index * values + (Part(type, pass, c.Residue[at + d]) / step + values / 2);
                            entry(book, index);
                        }
                    }
            }
    }

    /// <summary>What one pass of a class carries of a residue value.</summary>
    private static int Part(int type, int pass, int value)
    {
        var books = Classes[type].Books;
        if (books.Length == 1) return value;
        var step = books[0].Step;
        var coarse = Math.Clamp((int)Math.Round((double)value / step, MidpointRounding.AwayFromZero), -(books[0].Values / 2), books[0].Values / 2) * step;
        var reach = books[1].Values / 2;
        return pass == 0 ? coarse : Math.Clamp(value - coarse, -reach, reach);
    }

    private static int Pow(int value, int times)
    {
        var result = 1;
        for (var i = 0; i < times; i++) result *= value;
        return result;
    }

    // ---------------- headers ----------------

    private static byte[] Identification(int channels, int rate)
    {
        var bytes = new MemoryStream();
        var w = new BinaryWriter(bytes);
        w.Write((byte)1);
        w.Write("vorbis"u8);
        w.Write(0u);              // version
        w.Write((byte)channels);
        w.Write((uint)rate);
        w.Write(0);
        w.Write(0);
        w.Write(0);               // no declared bit rates
        w.Write((byte)0xAA);      // both block sizes 2^10
        w.Write((byte)1);         // framing
        w.Flush();
        return bytes.ToArray();
    }

    private static byte[] Comment()
    {
        var bytes = new MemoryStream();
        var w = new BinaryWriter(bytes);
        w.Write((byte)3);
        w.Write("vorbis"u8);
        var vendor = "soundgen"u8;
        w.Write((uint)vendor.Length);
        w.Write(vendor);
        w.Write(0u);
        w.Write((byte)1);
        w.Flush();
        return bytes.ToArray();
    }

    private static byte[] Setup(int coded, Huffman floorBook, Huffman classBook, (int Dim, int Values, int Step)[] books, Huffman[] residueBooks)
    {
        var s = new BitWriter();
        s.Write(5, 8);
        foreach (var c in Encoding.ASCII.GetBytes("vorbis")) s.Write(c, 8);

        s.Write((uint)(2 + books.Length - 1), 8); // codebooks: 0 floor, 1 class words, 2.. residue
        floorBook.Describe(s, 1);
        s.Write(0, 4);
        classBook.Describe(s, 2);
        s.Write(0, 4);
        for (var i = 0; i < books.Length; i++)
        {
            var (dim, values, step) = books[i];
            residueBooks[i].Describe(s, dim);
            s.Write(1, 4);                                  // lattice lookup
            s.Write(PackFloat(-(values / 2) * step), 32);   // minimum
            s.Write(PackFloat(step), 32);                   // delta
            var width = 32 - BitOperations.LeadingZeroCount((uint)(values - 1));
            s.Write((uint)(width - 1), 4);
            s.Write(0, 1);                                  // not a sequence
            for (var v = 0; v < values; v++) s.Write((uint)v, width);
        }

        s.Write(0, 6); s.Write(0, 16);                      // one time-domain placeholder

        s.Write(0, 6); s.Write(1, 16);                      // one floor, type 1
        s.Write((uint)Posts.Length, 5);                     // partitions
        for (var i = 0; i < Posts.Length; i++) s.Write(0, 4); // all of class 0
        s.Write(0, 3); s.Write(0, 2);                       // class 0: one point, no subclasses
        s.Write(1, 8);                                      // its book (0), written as book + 1
        s.Write(0, 2);                                      // multiplier 1
        s.Write(9, 4);                                      // x values are 9 bits: 0 to 512
        foreach (var post in Posts) s.Write((uint)post, 9);

        s.Write(0, 6); s.Write(1, 16);                      // one residue, type 1
        s.Write(0, 24); s.Write((uint)coded, 24); s.Write(PartitionSize - 1, 24);
        s.Write((uint)(Classes.Length - 1), 6);
        s.Write(1, 8);                                      // the class book
        foreach (var c in Classes)
        {
            s.Write((uint)((1 << c.Books.Length) - 1), 3);  // cascade: a book for each of the first passes
            s.Write(0, 1);
        }
        var book = 2;
        foreach (var c in Classes)
            for (var pass = 0; pass < c.Books.Length; pass++) s.Write((uint)book++, 8);

        s.Write(0, 6); s.Write(0, 16);                      // one mapping, type 0
        s.Write(0, 1); s.Write(0, 1); s.Write(0, 2);        // one submap, no coupling
        s.Write(0, 8); s.Write(0, 8); s.Write(0, 8);        // floor 0, residue 0

        s.Write(0, 6);                                      // one mode: short block, mapping 0
        s.Write(0, 1); s.Write(0, 16); s.Write(0, 16); s.Write(0, 8);
        s.Write(1, 1);
        return s.ToArray();
    }

    /// <summary>The format's own 32-bit float: sign, 10 bits of exponent biased by 788, 21 bits of whole mantissa.</summary>
    private static uint PackFloat(int value) => (value < 0 ? 0x80000000u : 0u) | (788u << 21) | (uint)Math.Abs(value);

    /// <summary>One codebook's Huffman code: lengths from the file's symbol counts, code words as the format assigns them from the lengths.</summary>
    private sealed class Huffman
    {
        private readonly int[] _length;
        private readonly uint[] _word;

        public Huffman(long[] counts)
        {
            var weights = (long[])counts.Clone();
            // A code needs two words at least to be complete.
            for (var i = 0; i < weights.Length && weights.Count(w => w > 0) < 2; i++)
                if (weights[i] == 0) weights[i] = 1;
            while (true)
            {
                _length = Lengths(weights);
                if (_length.Max() <= 24) break;
                for (var i = 0; i < weights.Length; i++)
                    if (weights[i] > 0) weights[i] = (weights[i] >> 1) + 1;
            }
            _word = Words(_length);
        }

        private static int[] Lengths(long[] weights)
        {
            var parents = new List<int>();
            var queue = new PriorityQueue<int, (long, int)>();
            var leaf = new int[weights.Length];
            for (var i = 0; i < weights.Length; i++)
            {
                leaf[i] = -1;
                if (weights[i] <= 0) continue;
                leaf[i] = parents.Count;
                queue.Enqueue(parents.Count, (weights[i], parents.Count));
                parents.Add(-1);
            }
            while (queue.Count > 1)
            {
                queue.TryDequeue(out var a, out var wa);
                queue.TryDequeue(out var b, out var wb);
                var node = parents.Count;
                parents.Add(-1);
                parents[a] = parents[b] = node;
                queue.Enqueue(node, (wa.Item1 + wb.Item1, node));
            }
            return leaf.Select(l =>
            {
                if (l < 0) return 0;
                var depth = 0;
                for (var at = l; parents[at] >= 0; at = parents[at]) depth++;
                return depth;
            }).ToArray();
        }

        // Vorbis gives each entry, in order, the lowest free place in the tree at its length; the bits go out in tree order, so the word is bit-reversed here.
        private static uint[] Words(int[] lengths)
        {
            var next = new uint[33];
            var words = new uint[lengths.Length];
            for (var i = 0; i < lengths.Length; i++)
            {
                var length = lengths[i];
                if (length == 0) continue;
                var entry = next[length];
                var word = 0u;
                for (var b = 0; b < length; b++) word = (word << 1) | ((entry >> b) & 1);
                words[i] = word;
                for (var j = length; j > 0; j--)
                {
                    if ((next[j] & 1) != 0)
                    {
                        if (j == 1) next[1]++;
                        else next[j] = next[j - 1] << 1;
                        break;
                    }
                    next[j]++;
                }
                for (var j = length + 1; j < 33; j++)
                {
                    if (next[j] >> 1 != entry) break;
                    entry = next[j];
                    next[j] = next[j - 1] << 1;
                }
            }
            return words;
        }

        public void Write(BitWriter bits, int symbol)
        {
            if (_length[symbol] == 0) throw new InvalidOperationException("a symbol without a code word");
            bits.Write(_word[symbol], _length[symbol]);
        }

        /// <summary>The codebook header up to its lookup type: sync, dimensions, entries and the sparse list of lengths.</summary>
        public void Describe(BitWriter s, int dimensions)
        {
            s.Write(0x564342, 24);
            s.Write((uint)dimensions, 16);
            s.Write((uint)_length.Length, 24);
            s.Write(0, 1); // not ordered
            s.Write(1, 1); // sparse
            foreach (var length in _length)
            {
                s.Write(length > 0 ? 1u : 0u, 1);
                if (length > 0) s.Write((uint)(length - 1), 5);
            }
        }
    }

    /// <summary>Bits from the least significant end, as Vorbis packs them.</summary>
    private sealed class BitWriter
    {
        private readonly List<byte> _bytes = new();
        private int _bit;

        public void Clear()
        {
            _bytes.Clear();
            _bit = 0;
        }

        public void Write(uint value, int count)
        {
            for (var i = 0; i < count; i++)
            {
                if (_bit == 0) _bytes.Add(0);
                if (((value >> i) & 1) != 0) _bytes[^1] |= (byte)(1 << _bit);
                _bit = (_bit + 1) % 8;
            }
        }

        public byte[] ToArray() => _bytes.ToArray();
    }

    private sealed class OggWriter
    {
        private const uint Serial = 0x5047534D;
        private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(i =>
        {
            var c = (uint)i << 24;
            for (var k = 0; k < 8; k++) c = (c & 0x80000000u) != 0 ? (c << 1) ^ 0x04C11DB7u : c << 1;
            return c;
        }).ToArray();

        private readonly MemoryStream _out = new();
        private uint _sequence;

        /// <summary>Writes whole packets as one page.</summary>
        public void Packets(IReadOnlyList<byte[]> packets, long position, bool first = false, bool last = false)
        {
            var segments = new List<byte>();
            foreach (var packet in packets)
            {
                var left = packet.Length;
                for (; left >= 255; left -= 255) segments.Add(255);
                segments.Add((byte)left);
            }
            if (segments.Count > 255) throw new InvalidOperationException("an Ogg page holds 255 segments");
            var page = new MemoryStream();
            var w = new BinaryWriter(page);
            w.Write("OggS"u8);
            w.Write((byte)0);
            w.Write((byte)((first ? 2 : 0) | (last ? 4 : 0)));
            w.Write(position);
            w.Write(Serial);
            w.Write(_sequence++);
            w.Write(0u);
            w.Write((byte)segments.Count);
            w.Write(segments.ToArray());
            foreach (var packet in packets) w.Write(packet);
            w.Flush();
            var bytes = page.ToArray();
            var crc = 0u;
            foreach (var b in bytes) crc = (crc << 8) ^ CrcTable[(crc >> 24) ^ b];
            BitConverter.TryWriteBytes(bytes.AsSpan(22), crc);
            _out.Write(bytes);
        }

        public byte[] ToArray() => _out.ToArray();
    }
}
