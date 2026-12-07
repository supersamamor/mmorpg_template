using Game.Shared.Tracks;

namespace Game.Content.Validation.Rules;

/// <summary>
/// Daily tracks (T-1016): what <see cref="TrackRules.Problems"/> reports of a definition by itself (names, entries, milestones in reach of the entries' points,
/// rewards, catch-up numbers), and that every entry's quest comes back daily (<c>reset: daily</c>): a quest that stays completed would count once for ever.
/// A <c>quest_id</c> or a reward's id that names nothing is the reference rule's.
/// </summary>
public sealed class TrackRule : IValidationRule
{
    /// <inheritdoc />
    public string Name => "tracks";

    /// <inheritdoc />
    public void Validate(ValidationContext context)
    {
        var db = context.Database;
        foreach (var track in db.Tracks.All)
        {
            foreach (var problem in TrackRules.Problems(track))
                context.Error(track.Id, problem.Path, ValidationCodes.TrackInvalid, $"{track.Id}: {problem.Message}");
            for (var i = 0; i < track.Entries.Count; i++)
                if (db.Quests.TryGet(track.Entries[i].QuestId, out var quest) && quest.Reset != Game.Shared.Vocabulary.QuestResets.Daily)
                    context.Error(track.Id, $"entries[{i}].quest_id", ValidationCodes.TrackInvalid,
                        $"{track.Id}: {quest.Id} is not a daily quest (reset: daily), so it would count on one day only");
        }
    }
}
