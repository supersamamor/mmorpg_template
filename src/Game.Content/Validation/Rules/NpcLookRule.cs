using System.Text.RegularExpressions;
using Game.Shared.Definitions;
using Game.Shared.Vocabulary;

namespace Game.Content.Validation.Rules;

/// <summary>
/// Checks an NPC's look (T-1100, D-1093 option A): its gender is a <see cref="Genders"/> term of <c>appearance.yaml</c>, its face and hairstyle are that gender's,
/// its skin tone and hair colour are in the palettes, and it takes its cloth colour from a job or gives one as <c>#RRGGBB</c>, not both. The job is a cross-reference
/// (<see cref="ContentWalker"/>) and the pieces are asset keys checked with the theme (<see cref="ThemeCheck"/>), so a missing one is a load error there.
/// </summary>
public sealed class NpcLookRule : IValidationRule
{
    private static readonly Regex Hex = new("^#[0-9A-Fa-f]{6}$", RegexOptions.Compiled);

    /// <inheritdoc />
    public string Name => "npc-look";

    /// <inheritdoc />
    public void Validate(ValidationContext context)
    {
        var appearance = context.Database.Appearance;
        foreach (var npc in context.Database.Npcs.All)
        {
            if (npc.Look is not { } look) continue;
            void Error(string field, string message) => context.Error(npc.Id, "look." + field, ValidationCodes.NpcLook, $"{npc.Id} look.{field}: {message}");

            if (!Genders.All.Contains(look.Gender) || !appearance.Genders.TryGetValue(look.Gender, out var gender))
                Error("gender", $"'{look.Gender}' is not a gender of appearance.yaml ({string.Join(", ", Genders.All.Ordered)}).");
            else
            {
                if (!gender.Faces.Any(f => f.Id == look.Face)) Error("face", $"'{look.Face}' is not a face of the {look.Gender} gender in appearance.yaml.");
                if (!gender.Hairstyles.Any(h => h.Id == look.Hair)) Error("hair", $"'{look.Hair}' is not a hairstyle of the {look.Gender} gender in appearance.yaml.");
            }
            if (!appearance.SkinTones.Any(s => s.Id == look.Skin)) Error("skin", $"'{look.Skin}' is not a skin tone of appearance.yaml.");
            if (!appearance.HairColors.Any(c => c.Id == look.HairColor)) Error("hair_color", $"'{look.HairColor}' is not a hair colour of appearance.yaml.");
            if (look.ClothColor is { } cloth)
            {
                if (!Hex.IsMatch(cloth)) Error("cloth_color", $"'{cloth}' must be a hex colour like #RRGGBB.");
                if (look.JobId is not null) Error("cloth_color", "give a job (its colour) or a cloth colour, not both.");
            }
        }
    }
}
