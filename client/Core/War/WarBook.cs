using System;
using System.Collections.Generic;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;

namespace Game.Client.Core.War;

/// <summary>
/// Guild wars as the client holds them (T-1026): what the server last said (<c>war</c>, <c>war_match</c>, <c>war_result</c>), in memory only and emptied at
/// every login. The client decides nothing: who is paired with whom, who has a place, who holds a point, who is an enemy and what was paid are the
/// server's. Pure; the HUD redraws when <see cref="Version"/> moves.
/// </summary>
public sealed class WarBook
{
    private static readonly IReadOnlyList<WarRecord> NoWars = Array.Empty<WarRecord>();
    private static readonly IReadOnlyList<WarPointRecord> NoPoints = Array.Empty<WarPointRecord>();
    private readonly Dictionary<long, int> _teams = new();
    private double[] _phaseEnds = Array.Empty<double>();
    private double _matchEnds;

    /// <summary>Moves on every change.</summary>
    public int Version { get; private set; }

    /// <summary>Moves when the fighters of the match change (who is marked in the world).</summary>
    public int RosterVersion { get; private set; }

    /// <summary>True once the server has said how the wars stand.</summary>
    public bool Known { get; private set; }

    /// <summary>The name of this character's guild, or null: it is in none.</summary>
    public string? Guild { get; private set; }

    /// <summary>True when this character may sign its guild up.</summary>
    public bool Leader { get; private set; }

    /// <summary>Every war.</summary>
    public IReadOnlyList<WarRecord> Wars { get; private set; } = NoWars;

    /// <summary>True while this character is inside a match.</summary>
    public bool InMatch { get; private set; }

    /// <summary>The war of the match it is inside (<c>war.*</c>), or null.</summary>
    public string? MatchWar { get; private set; }

    /// <summary>Its own team in that match: 1 or 2; 0 outside one.</summary>
    public int Team { get; private set; }

    /// <summary>Team 1's score.</summary>
    public long First { get; private set; }

    /// <summary>Team 2's score.</summary>
    public long Second { get; private set; }

    /// <summary>The score that wins.</summary>
    public int Target { get; private set; }

    /// <summary>The capture points, by number.</summary>
    public IReadOnlyList<WarPointRecord> Points { get; private set; } = NoPoints;

    /// <summary>The result of the match this character was inside, until it has left it; null while the match runs.</summary>
    public WarResultMessage? Result { get; private set; }

    /// <summary>How many fighters the client knows of in the match.</summary>
    public int FighterCount => _teams.Count;

    /// <summary>The fighters of the match as the server last listed them: entity id and team.</summary>
    public IReadOnlyDictionary<long, int> Teams => _teams;

    /// <summary>The last notice or refusal, as words (shown once in the flash line).</summary>
    public string? Notice { get; private set; }

    /// <summary>The team of an entity in the match this character is inside; 0 for anybody else.</summary>
    public int TeamOf(long entity) => InMatch && _teams.TryGetValue(entity, out var team) ? team : WarTeams.None;

    /// <summary>
    /// True when a tap on <paramref name="entity"/> should ask to attack it: a fighter of the other team in a match that still runs. Only what the tap asks
    /// for: the server decides whether the attack lands.
    /// </summary>
    public bool IsEnemy(long entity) => InMatch && Result is null && TeamOf(entity) is var team && team != WarTeams.None && team != Team;

    /// <summary>Seconds of the match left, by the server's count and the client's clock since; 0 outside one and once it is over.</summary>
    public long SecondsLeft(double wallNow) => InMatch && Result is null ? (long)Math.Max(0, Math.Ceiling(_matchEnds - wallNow)) : 0;

    /// <summary>Seconds until the phase of war <paramref name="index"/> ends, the same way; 0 when the server gave no time.</summary>
    public long PhaseSeconds(int index, double wallNow) =>
        index >= 0 && index < _phaseEnds.Length && _phaseEnds[index] > 0 ? (long)Math.Max(0, Math.Ceiling(_phaseEnds[index] - wallNow)) : 0;

    /// <summary>The wars as they stand (replaces what was there). A character that is in no match any more has left the one it was inside.</summary>
    public void Apply(WarMessage war, double wallNow)
    {
        if (war == null) throw new ArgumentNullException(nameof(war));
        Guild = war.Guild;
        Leader = war.Leader;
        Wars = war.Wars;
        _phaseEnds = new double[war.Wars.Count];
        var inside = false;
        for (var i = 0; i < war.Wars.Count; i++)
        {
            _phaseEnds[i] = war.Wars[i].Seconds > 0 ? wallNow + war.Wars[i].Seconds : 0;
            inside |= war.Wars[i].Match is { Inside: true };
        }
        if (InMatch && !inside) LeaveMatch();
        Known = true;
        Version++;
    }

    /// <summary>The match this character is inside: scores, points, time left, and the fighters when they are given.</summary>
    public void Apply(WarMatchMessage match, double wallNow)
    {
        if (match == null) throw new ArgumentNullException(nameof(match));
        if (!InMatch || MatchWar != match.War)
        {
            Result = null;   // a new match
            _teams.Clear();
            RosterVersion++;
        }
        InMatch = true;
        MatchWar = match.War;
        Team = match.Team;
        First = match.First;
        Second = match.Second;
        Target = match.Target;
        Points = match.Points;
        _matchEnds = wallNow + match.Seconds;
        if (match.Fighters is { } fighters)
        {
            _teams.Clear();
            for (var i = 0; i < fighters.Count; i++) _teams[fighters[i].Entity] = fighters[i].Team;
            RosterVersion++;
        }
        Version++;
    }

    /// <summary>The match ended: its outcome and what this character was paid.</summary>
    public void Apply(WarResultMessage result)
    {
        Result = result ?? throw new ArgumentNullException(nameof(result));
        First = result.First;
        Second = result.Second;
        Version++;
    }

    /// <summary>A notice: its words for the flash line.</summary>
    public void Apply(WarNoticeMessage notice)
    {
        if (notice == null) throw new ArgumentNullException(nameof(notice));
        Notice = UiText.WarNotice(notice.Notice, notice.Name);
        Version++;
    }

    /// <summary>A refusal: its words for the flash line.</summary>
    public void Apply(WarRefusedMessage refused)
    {
        if (refused == null) throw new ArgumentNullException(nameof(refused));
        Notice = UiText.WarRefused(refused.Reason, refused.RetryAfterSeconds);
        Version++;
    }

    /// <summary>The result was read (its prompt's button): it is no longer shown.</summary>
    public void DismissResult()
    {
        if (Result is null) return;
        Result = null;
        if (InMatch) LeaveMatch();
        Version++;
    }

    /// <summary>Forgets everything (a new login, back on the login screen).</summary>
    public void Clear()
    {
        Guild = null;
        Leader = false;
        Wars = NoWars;
        _phaseEnds = Array.Empty<double>();
        Known = false;
        Notice = null;
        Result = null;
        LeaveMatch();
        Version++;
    }

    private void LeaveMatch()
    {
        InMatch = false;
        MatchWar = null;
        Team = WarTeams.None;
        First = Second = 0;
        Target = 0;
        Points = NoPoints;
        if (_teams.Count > 0) _teams.Clear();
        RosterVersion++;
    }
}
