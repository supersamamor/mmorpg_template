using System;
using System.Collections.Generic;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;

namespace Game.Client.Core.DungeonQueue;

/// <summary>A group this character is asked to confirm (T-1021): the dungeon, when the asking ends (seconds of the client's wall clock), and whether the short-role bonus comes with it.</summary>
public sealed record QueueMatchView(string Id, string Name, double EndsAt, int Size, bool Bonus);

/// <summary>
/// The dungeon queue as the client holds it (T-1021): what the server last said (<c>queue</c>, <c>queue_match</c>), in memory only and emptied at every login.
/// The client decides nothing: which roles are short, who is matched and who carries the bonus are the server's. Pure; the HUD redraws when
/// <see cref="Version"/> moves.
/// </summary>
public sealed class QueueBook
{
    private static readonly IReadOnlyList<QueueDungeonRecord> None = Array.Empty<QueueDungeonRecord>();
    private double _queuedAt;

    /// <summary>Moves on every change.</summary>
    public int Version { get; private set; }

    /// <summary>True once the server has said how the queue stands.</summary>
    public bool Known { get; private set; }

    /// <summary>A "Queue states" term.</summary>
    public string State { get; private set; } = QueueStates.Idle;

    /// <summary>The role this character's job fills (a "Job roles" term), or null while unknown.</summary>
    public string? Role { get; private set; }

    /// <summary>Every dungeon with a queue.</summary>
    public IReadOnlyList<QueueDungeonRecord> Dungeons { get; private set; } = None;

    /// <summary>What a role in short supply gets, or null when the game has no such bonus.</summary>
    public QueueBonusRecord? Offer { get; private set; }

    /// <summary>The bonus this character carries on the run it is in, or null.</summary>
    public QueueBonusRecord? Bonus { get; private set; }

    /// <summary>The group waiting for this character's answer, or null.</summary>
    public QueueMatchView? Match { get; private set; }

    /// <summary>True while queued or asked to confirm.</summary>
    public bool Queued => State != QueueStates.Idle;

    /// <summary>The last notice or refusal, as words (shown once in the flash line).</summary>
    public string? Notice { get; private set; }

    /// <summary>Moves when <see cref="Notice"/> is new.</summary>
    public int NoticeVersion { get; private set; }

    /// <summary>How long this character has waited, in seconds, by the server's count and the client's clock since; 0 when not queued.</summary>
    public double Waited(double wallNow) => Queued ? Math.Max(0, wallNow - _queuedAt) : 0;

    /// <summary>The queue as it stands (replaces what was there).</summary>
    public void Apply(QueueMessage queue, double wallNow)
    {
        if (queue == null) throw new ArgumentNullException(nameof(queue));
        State = queue.State;
        Role = queue.Role ?? Role;
        Dungeons = queue.Dungeons;
        Offer = queue.Offer;
        Bonus = queue.Bonus;
        _queuedAt = wallNow - queue.WaitedSeconds;
        if (State != QueueStates.Matched) Match = null;
        Known = true;
        Version++;
    }

    /// <summary>A group was found; the asking ends <c>expires_in</c> seconds from <paramref name="wallNow"/>.</summary>
    public void Apply(QueueMatchMessage match, double wallNow)
    {
        if (match == null) throw new ArgumentNullException(nameof(match));
        Match = new QueueMatchView(match.Id, match.Name, wallNow + match.ExpiresInSeconds, match.Size, match.Bonus);
        Version++;
    }

    /// <summary>A notice: its words for the flash line.</summary>
    public void Apply(QueueNoticeMessage notice)
    {
        if (notice == null) throw new ArgumentNullException(nameof(notice));
        Say(UiText.QueueNotice(notice.Notice, notice.Name));
    }

    /// <summary>A refusal: its words for the flash line; an answer refused leaves no group to answer.</summary>
    public void Apply(QueueRefusedMessage refused)
    {
        if (refused == null) throw new ArgumentNullException(nameof(refused));
        if (refused.Intent == MessageTypes.QueueAnswer) Match = null;
        Say(UiText.QueueRefused(refused.Reason, refused.RetryAfterSeconds, refused.Name));
    }

    /// <summary>The group was answered (the answer is on its way): the prompt is no longer shown.</summary>
    public void Answered()
    {
        Match = null;
        Version++;
    }

    /// <summary>The asking is past its end on the client's clock (the server's word follows).</summary>
    public void Expire(double wallNow)
    {
        if (Match is { } match && wallNow >= match.EndsAt) Answered();
    }

    /// <summary>Forgets everything (a new login, back on the login screen).</summary>
    public void Clear()
    {
        State = QueueStates.Idle;
        Role = null;
        Dungeons = None;
        Offer = null;
        Bonus = null;
        Match = null;
        Notice = null;
        Known = false;
        Version++;
    }

    private void Say(string words)
    {
        Notice = words;
        NoticeVersion++;
        Version++;
    }
}
