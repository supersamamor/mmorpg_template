using System;
using System.Collections.Generic;
using Game.Shared.Definitions;

namespace Game.Shared.World
{
    /// <summary>One open channel of a map as the arrival rule sees it (T-1025): its number and how many characters it holds or is about to receive.</summary>
    public readonly struct ChannelLoad
    {
        /// <summary>Creates one.</summary>
        public ChannelLoad(int number, int players)
        {
            Number = number;
            Players = players;
        }

        /// <summary>The channel's number, from 1.</summary>
        public int Number { get; }

        /// <summary>Characters inside or on their way in.</summary>
        public int Players { get; }
    }

    /// <summary>A problem of a <c>channels</c> block or section (T-1025): where, and what.</summary>
    public readonly struct ChannelProblem
    {
        /// <summary>Creates one.</summary>
        public ChannelProblem(string path, string message)
        {
            Path = path;
            Message = message;
        }

        /// <summary>The path in the document, e.g. <c>channels.players</c>.</summary>
        public string Path { get; }

        /// <summary>What is wrong.</summary>
        public string Message { get; }
    }

    /// <summary>
    /// Channels of a shared map (T-1025, ARCHITECTURE §5.3.3): the ranges the content may ask for and the pure rule that says which channel an arriving
    /// character goes to. No I/O, no clock, no random number: the same loads give the same answer.
    /// </summary>
    public static class ChannelRules
    {
        /// <summary>The number of the channel that always exists.</summary>
        public const int First = 1;

        /// <summary>What <see cref="Choose"/> answers when a new channel is to be opened.</summary>
        public const int OpenNew = 0;

        /// <summary>The fewest characters a channel may be set to hold.</summary>
        public const int MinPlayers = 1;

        /// <summary>The most characters a channel may be set to hold.</summary>
        public const int MaxPlayers = 1000;

        /// <summary>The fewest channels a channeled map may allow: with one there is nothing to choose.</summary>
        public const int MinChannels = 2;

        /// <summary>The most channels a map may allow: each is a tick thread and a full copy of the map.</summary>
        public const int MaxChannels = 20;

        /// <summary>Every problem of a map's <c>channels</c> block by itself.</summary>
        public static IEnumerable<ChannelProblem> Problems(MapChannelsDef channels)
        {
            if (channels == null) throw new ArgumentNullException(nameof(channels));
            if (channels.Players < MinPlayers || channels.Players > MaxPlayers)
                yield return new ChannelProblem("channels.players", "must be from " + MinPlayers + " to " + MaxPlayers + " (got " + channels.Players + ")");
            if (channels.Max < MinChannels || channels.Max > MaxChannels)
                yield return new ChannelProblem("channels.max", "must be from " + MinChannels + " to " + MaxChannels + " (got " + channels.Max + ")");
        }

        /// <summary>Every problem of the <c>channels</c> section of <c>balance.yaml</c> by itself.</summary>
        public static IEnumerable<ChannelProblem> Problems(ChannelsBalanceDef balance)
        {
            if (balance == null) throw new ArgumentNullException(nameof(balance));
            const int longest = ChannelsBalanceDef.LongestSeconds;
            if (balance.SwitchCooldownSeconds < 0 || balance.SwitchCooldownSeconds > longest)
                yield return new ChannelProblem("channels.switch_cooldown_seconds", "must be from 0 to " + longest + ".");
            if (balance.EmptyCloseSeconds < 1 || balance.EmptyCloseSeconds > longest)
                yield return new ChannelProblem("channels.empty_close_seconds", "must be from 1 to " + longest + ".");
            if (balance.RememberSeconds < 0 || balance.RememberSeconds > longest)
                yield return new ChannelProblem("channels.remember_seconds", "must be from 0 to " + longest + ".");
        }

        /// <summary>True when a channel that holds <paramref name="players"/> takes one more without passing <paramref name="capacity"/>.</summary>
        public static bool HasRoom(int players, int capacity) => players < capacity;

        /// <summary>
        /// Which channel an arriving character goes to. In this order: the first of <paramref name="preferred"/> (the channels of the party leader and the duo
        /// partner, then the one it was on before) that is open and has room; else the fullest open channel that has room, so channels fill before another
        /// opens (the lowest number among equals); else <see cref="OpenNew"/> while fewer than <paramref name="max"/> are open; else the least full channel
        /// (the lowest number among equals): a soft cap, nobody is refused entry.
        /// </summary>
        /// <param name="open">The open channels, in any order; never empty (channel 1 always exists).</param>
        /// <param name="capacity">Characters a channel holds before arrivals go elsewhere.</param>
        /// <param name="max">The most channels open at once.</param>
        /// <param name="preferred">Channel numbers to try first, in order; numbers that are not open are passed over.</param>
        public static int Choose(IReadOnlyList<ChannelLoad> open, int capacity, int max, IReadOnlyList<int> preferred)
        {
            if (open == null) throw new ArgumentNullException(nameof(open));
            if (open.Count == 0) throw new ArgumentException("A channeled map always has channel 1.", nameof(open));
            if (preferred != null)
            {
                for (var p = 0; p < preferred.Count; p++)
                    for (var i = 0; i < open.Count; i++)
                        if (open[i].Number == preferred[p] && HasRoom(open[i].Players, capacity)) return open[i].Number;
            }
            var best = -1;
            for (var i = 0; i < open.Count; i++)
            {
                if (!HasRoom(open[i].Players, capacity)) continue;
                if (best < 0 || open[i].Players > open[best].Players || (open[i].Players == open[best].Players && open[i].Number < open[best].Number)) best = i;
            }
            if (best >= 0) return open[best].Number;
            if (open.Count < max) return OpenNew;
            var least = 0;
            for (var i = 1; i < open.Count; i++)
                if (open[i].Players < open[least].Players || (open[i].Players == open[least].Players && open[i].Number < open[least].Number)) least = i;
            return open[least].Number;
        }

        /// <summary>The number a new channel gets: the lowest from 2 that no open channel has.</summary>
        public static int NextNumber(IReadOnlyList<ChannelLoad> open)
        {
            if (open == null) throw new ArgumentNullException(nameof(open));
            for (var number = First + 1; ; number++)
            {
                var taken = false;
                for (var i = 0; i < open.Count && !taken; i++) taken = open[i].Number == number;
                if (!taken) return number;
            }
        }
    }
}
