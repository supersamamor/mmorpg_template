using System;
using System.Collections.Generic;

namespace Game.Content.Themes;

/// <summary>
/// A zlib stream with a small deflate of its own (LZ77 with fixed Huffman codes), written in integer code with no compression library, so the same input gives the same
/// bytes on every OS and runtime and a generator's <c>--check</c> (or <c>export-maps.ps1 -Check</c>) can compare files exactly. Any standard inflate reads it.
/// T-1046 wrote it for themegen's UI atlas (<c>UiPng</c>), T-1073 used it for themegen's placeholder pictures; T-1088 moved it here so the map export's minimap pictures
/// (<c>client/addons/map_authoring/Core/MinimapPicture.cs</c>, which links this file into the editor build) use the same one. Moved unchanged: the bytes are the same as before.
/// </summary>
public static class CanonicalZlib
{
    /// <summary>A zlib stream of <paramref name="data"/>: header 78 01, one fixed-Huffman deflate block, the Adler-32 of the data.</summary>
    public static byte[] Zlib(byte[] data)
    {
        var output = new BitWriter();
        output.Byte(0x78);
        output.Byte(0x01);
        Deflate(data, output);
        output.Flush();
        uint a = 1, b = 0;
        foreach (var v in data)
        {
            a = (a + v) % 65521;
            b = (b + a) % 65521;
        }
        var adler = (b << 16) | a;
        foreach (var v in new[] { (byte)(adler >> 24), (byte)(adler >> 16), (byte)(adler >> 8), (byte)adler }) output.Byte(v);
        return output.ToArray();
    }

    private static readonly int[] LengthBase = { 3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 15, 17, 19, 23, 27, 31, 35, 43, 51, 59, 67, 83, 99, 115, 131, 163, 195, 227, 258 };
    private static readonly int[] LengthExtra = { 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 0 };
    private static readonly int[] DistanceBase = { 1, 2, 3, 4, 5, 7, 9, 13, 17, 25, 33, 49, 65, 97, 129, 193, 257, 385, 513, 769, 1025, 1537, 2049, 3073, 4097, 6145, 8193, 12289, 16385, 24577 };
    private static readonly int[] DistanceExtra = { 0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13 };

    /// <summary>One deflate block with the fixed Huffman codes: a hash chain finds the longest earlier copy of the next bytes within 32 KB.</summary>
    private static void Deflate(byte[] data, BitWriter output)
    {
        const int window = 32768, minMatch = 3, maxMatch = 258, maxChain = 48, hashSize = 1 << 15;
        output.Bits(1, 1); // the last block
        output.Bits(1, 2); // fixed Huffman codes
        var head = new int[hashSize];
        Array.Fill(head, -1);
        var previous = new int[data.Length];
        int Hash(int i) => ((data[i] << 10) ^ (data[i + 1] << 5) ^ data[i + 2]) & (hashSize - 1);
        void Insert(int i)
        {
            if (i + minMatch > data.Length) return;
            var h = Hash(i);
            previous[i] = head[h];
            head[h] = i;
        }
        var at = 0;
        while (at < data.Length)
        {
            var bestLength = 0;
            var bestDistance = 0;
            if (at + minMatch <= data.Length)
            {
                var candidate = head[Hash(at)];
                var limit = Math.Min(maxMatch, data.Length - at);
                for (var chain = 0; candidate >= 0 && at - candidate <= window && chain < maxChain; chain++)
                {
                    var length = 0;
                    while (length < limit && data[candidate + length] == data[at + length]) length++;
                    if (length > bestLength)
                    {
                        bestLength = length;
                        bestDistance = at - candidate;
                        if (length == limit) break;
                    }
                    candidate = previous[candidate];
                }
            }
            if (bestLength >= minMatch)
            {
                var lengthCode = Array.FindLastIndex(LengthBase, b => b <= bestLength);
                Symbol(output, 257 + lengthCode);
                output.Bits(bestLength - LengthBase[lengthCode], LengthExtra[lengthCode]);
                var distanceCode = Array.FindLastIndex(DistanceBase, b => b <= bestDistance);
                output.Reversed(distanceCode, 5);
                output.Bits(bestDistance - DistanceBase[distanceCode], DistanceExtra[distanceCode]);
                for (var i = 0; i < bestLength; i++) Insert(at + i);
                at += bestLength;
            }
            else
            {
                Symbol(output, data[at]);
                Insert(at);
                at++;
            }
        }
        Symbol(output, 256);
    }

    private static void Symbol(BitWriter output, int symbol)
    {
        if (symbol < 144) output.Reversed(0x30 + symbol, 8);
        else if (symbol < 256) output.Reversed(0x190 + symbol - 144, 9);
        else if (symbol < 280) output.Reversed(symbol - 256, 7);
        else output.Reversed(0xC0 + symbol - 280, 8);
    }

    private sealed class BitWriter
    {
        private readonly List<byte> _bytes = new();
        private uint _buffer;
        private int _count;

        public void Bits(int value, int count)
        {
            _buffer |= (uint)value << _count;
            _count += count;
            while (_count >= 8)
            {
                _bytes.Add((byte)_buffer);
                _buffer >>= 8;
                _count -= 8;
            }
        }

        public void Reversed(int code, int count)
        {
            var reversed = 0;
            for (var i = 0; i < count; i++) reversed |= ((code >> i) & 1) << (count - 1 - i);
            Bits(reversed, count);
        }

        public void Flush()
        {
            if (_count > 0) _bytes.Add((byte)_buffer);
            _buffer = 0;
            _count = 0;
        }

        public void Byte(byte value) => _bytes.Add(value);

        public byte[] ToArray() => _bytes.ToArray();
    }
}
