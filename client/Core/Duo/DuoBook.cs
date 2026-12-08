using Game.Shared.Protocol;
using Game.Shared.Vocabulary;

namespace Game.Client.Core.Duo;

/// <summary>An ask waiting for an answer: who asks, and when it ends on the client's wall clock (seconds).</summary>
public sealed record DuoAskView(long From, string Name, double EndsAt);

/// <summary>
/// The duo bond as the client holds it (T-1019): what the server last said (<c>duo_profile</c>, <c>duo</c>, <c>duo_list</c>, <c>duo_asked</c>), and the card the
/// player is editing before it is sent. In memory only and emptied at every login. The client decides nothing: whether a card is valid, who is on the list, who
/// is near, what a level unlocks and when a cooldown is over are the server's; the cooldown shown is the server's number counted down from its arrival. Pure;
/// the panel redraws when <see cref="Version"/> moves.
/// </summary>
public sealed class DuoBook
{
    private static readonly DuoCardRecord NoCard = new DuoCardRecord(null, null, null, Array.Empty<string>(), false);
    private static readonly IReadOnlyList<DuoOptionRecord> NoOptions = Array.Empty<DuoOptionRecord>();
    private readonly List<string> _draftTags = new List<string>();
    private double _stateAt;

    /// <summary>Moves on every change.</summary>
    public int Version { get; private set; }

    /// <summary>What a card may say (empty until the server said).</summary>
    public IReadOnlyList<DuoOptionRecord> Playstyles { get; private set; } = NoOptions;

    /// <summary>The shift options.</summary>
    public IReadOnlyList<DuoOptionRecord> Shifts { get; private set; } = NoOptions;

    /// <summary>The voice chat options.</summary>
    public IReadOnlyList<DuoOptionRecord> Voices { get; private set; } = NoOptions;

    /// <summary>The department tags.</summary>
    public IReadOnlyList<DuoOptionRecord> Tags { get; private set; } = NoOptions;

    /// <summary>Most tags on one card.</summary>
    public int MaxTags { get; private set; }

    /// <summary>True once the server sent the options: the card can be edited.</summary>
    public bool HasProfile { get; private set; }

    /// <summary>This character's card as the server holds it.</summary>
    public DuoCardRecord Card { get; private set; } = NoCard;

    /// <summary>The card being edited: starts as <see cref="Card"/>; sent with <c>duo_card</c>.</summary>
    public DuoCardRecord Draft => new DuoCardRecord(DraftPlaystyle, DraftShift, DraftVoice, _draftTags.ToArray(), DraftLooking);

    /// <summary>The draft's playstyle, or null.</summary>
    public string? DraftPlaystyle { get; private set; }

    /// <summary>The draft's shift, or null.</summary>
    public string? DraftShift { get; private set; }

    /// <summary>The draft's voice answer, or null.</summary>
    public string? DraftVoice { get; private set; }

    /// <summary>The draft's looking-for-duo flag.</summary>
    public bool DraftLooking { get; private set; }

    /// <summary>True when the draft differs from what the server holds (Save has something to send).</summary>
    public bool DraftChanged => DraftPlaystyle != Card.Playstyle || DraftShift != Card.Shift || DraftVoice != Card.Voice || DraftLooking != Card.Looking || !SameTags(_draftTags, Card.Tags);

    /// <summary>The bond (the partner is null without one; the unlocks are there either way).</summary>
    public DuoMessage? State { get; private set; }

    /// <summary>True while bonded.</summary>
    public bool Bonded => State?.Partner is not null;

    /// <summary>The last page of the discover list the server sent, or null before the first.</summary>
    public DuoListMessage? List { get; private set; }

    /// <summary>The ask waiting for an answer, or null.</summary>
    public DuoAskView? Ask { get; private set; }

    /// <summary>The last notice or refusal, as words (shown once in the flash line).</summary>
    public string? Notice { get; private set; }

    /// <summary>Moves when <see cref="Notice"/> is new.</summary>
    public int NoticeVersion { get; private set; }

    /// <summary>The options and the own card (a welcome, or a card that was stored): the draft starts again from the card.</summary>
    public void Apply(DuoProfileMessage profile)
    {
        Playstyles = profile.Playstyles;
        Shifts = profile.Shifts;
        Voices = profile.Voices;
        Tags = profile.Tags;
        MaxTags = profile.MaxTags;
        Card = profile.Card;
        HasProfile = true;
        ResetDraft();
    }

    /// <summary>The bond as it is now; its cooldowns count down from <paramref name="wallNow"/> (seconds).</summary>
    public void Apply(DuoMessage state, double wallNow)
    {
        State = state;
        _stateAt = wallNow;
        Version++;
    }

    /// <summary>A page of the discover list.</summary>
    public void Apply(DuoListMessage list)
    {
        List = list;
        Version++;
    }

    /// <summary>An ask came; it ends <c>expires_in</c> seconds from <paramref name="wallNow"/>.</summary>
    public void Apply(DuoAskedMessage asked, double wallNow)
    {
        Ask = new DuoAskView(asked.From, asked.Name, wallNow + asked.ExpiresInSeconds);
        Version++;
    }

    /// <summary>A notice: its words for the flash line; an expired ask is gone.</summary>
    public void Apply(DuoNoticeMessage notice)
    {
        if (notice.Notice is DuoNotices.Expired or DuoNotices.Bonded && Ask is { } ask && (notice.Notice == DuoNotices.Bonded || ask.Name == notice.Name)) Ask = null;
        Say(UiText.DuoNotice(notice.Notice, notice.Name));
    }

    /// <summary>A refusal: its words for the flash line; an answer refused leaves no ask to answer.</summary>
    public void Apply(DuoRefusedMessage refused)
    {
        if (refused.Intent == MessageTypes.DuoAnswer) Ask = null;
        Say(UiText.DuoRefused(refused.Intent, refused.Reason, refused.RetryAfterSeconds, refused.Name));
    }

    /// <summary>The ask was answered (the answer is on its way): it is no longer shown.</summary>
    public void Answered()
    {
        Ask = null;
        Version++;
    }

    /// <summary>The ask is past its end on the client's clock (the server's word follows).</summary>
    public void Expire(double wallNow)
    {
        if (Ask is { } ask && wallNow >= ask.EndsAt) Answered();
    }

    /// <summary>How long the unlock <paramref name="kind"/> (a "Duo unlocks" term) is still on cooldown, in seconds at <paramref name="wallNow"/>; 0 when ready or unknown.</summary>
    public double CooldownLeft(string kind, double wallNow)
    {
        if (State is null) return 0;
        var unlocks = State.Unlocks;
        for (var i = 0; i < unlocks.Count; i++)   // by index: the open panel asks every frame, and an enumerator of the interface would be garbage
            if (unlocks[i].Kind == kind) return Math.Max(0, unlocks[i].CooldownMs / 1000.0 - (wallNow - _stateAt));
        return 0;
    }

    /// <summary>How long this character still waits before a new bond, in seconds at <paramref name="wallNow"/>; 0 when it may bond.</summary>
    public double RebondLeft(double wallNow) => State is null ? 0 : Math.Max(0, State.RebondMs / 1000.0 - (wallNow - _stateAt));

    // ---- the card being edited: a tap moves a field to its next option; the server checks what is sent ----

    /// <summary>The draft's playstyle moves to the next option, then to "not said", then round again.</summary>
    public void NextPlaystyle() => Change(() => DraftPlaystyle = Next(Playstyles, DraftPlaystyle));

    /// <summary>The draft's shift moves on likewise.</summary>
    public void NextShift() => Change(() => DraftShift = Next(Shifts, DraftShift));

    /// <summary>The draft's voice answer moves on likewise.</summary>
    public void NextVoice() => Change(() => DraftVoice = Next(Voices, DraftVoice));

    /// <summary>The draft's looking-for-duo flag flips.</summary>
    public void ToggleLooking() => Change(() => DraftLooking = !DraftLooking);

    /// <summary>True when the draft has <paramref name="tag"/>.</summary>
    public bool HasDraftTag(string tag) => _draftTags.Contains(tag);

    /// <summary>The draft gains or loses <paramref name="tag"/>; a tag beyond <see cref="MaxTags"/> is not added (the button says so; the server would refuse it).</summary>
    public void ToggleTag(string tag) => Change(() =>
    {
        if (_draftTags.Remove(tag)) return;
        if (_draftTags.Count < MaxTags) _draftTags.Add(tag);
    });

    /// <summary>The draft goes back to the card the server holds.</summary>
    public void ResetDraft()
    {
        DraftPlaystyle = Card.Playstyle;
        DraftShift = Card.Shift;
        DraftVoice = Card.Voice;
        DraftLooking = Card.Looking;
        _draftTags.Clear();
        _draftTags.AddRange(Card.Tags);
        Version++;
    }

    /// <summary>The display name of the option <paramref name="id"/> of <paramref name="options"/>, or null when there is none (not said, or the content changed).</summary>
    public static string? NameOf(IReadOnlyList<DuoOptionRecord> options, string? id)
    {
        if (id is null) return null;
        foreach (var option in options)
            if (option.Id == id) return option.Name;
        return null;
    }

    /// <summary>Forgets everything (a new login, back on the login screen).</summary>
    public void Clear()
    {
        Playstyles = Shifts = Voices = Tags = NoOptions;
        MaxTags = 0;
        HasProfile = false;
        Card = NoCard;
        State = null;
        List = null;
        Ask = null;
        Notice = null;
        ResetDraft();
    }

    private void Change(Action change)
    {
        change();
        Version++;
    }

    private static string? Next(IReadOnlyList<DuoOptionRecord> options, string? current)
    {
        if (options.Count == 0) return null;
        if (current is null) return options[0].Id;
        for (var i = 0; i < options.Count; i++)
            if (options[i].Id == current) return i + 1 < options.Count ? options[i + 1].Id : null;
        return options[0].Id;
    }

    private static bool SameTags(List<string> draft, IReadOnlyList<string> card)
    {
        if (draft.Count != card.Count) return false;
        foreach (var tag in card)
            if (!draft.Contains(tag)) return false;
        return true;
    }

    private void Say(string words)
    {
        Notice = words;
        NoticeVersion++;
        Version++;
    }
}
