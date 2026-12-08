namespace Game.Tests.Server;

// T-1022: a skill that opens the refine service for its caster and grants refine_bonus by level. The mechanics of the task's request ("Asset
// Appraisal") as YAML, loaded with the rest of the fixture by the real loader and validator; nothing here is game content.
public static partial class TriggerFixture
{
    public const string Appraise = "skill.t_appraise";

    /// <summary>What a level of the appraisal adds to <c>refine_bonus</c>, its top level and its SP cost.</summary>
    public const int AppraiseBonusPerLevel = 2;
    public const int AppraiseMaxLevel = 5;
    public const int AppraiseSp = 10;

    private static readonly Dictionary<string, string> RefineFiles = new()
    {
        ["skills/t_appraise.yaml"] = """
            id: skill.t_appraise
            name: Appraise
            max_level: 5
            target: { range: 0, ground: false, friendly: true }
            sp_cost: "10"
            effects:
              - type: open_service
                service: refine
            passive_modifiers:
              - { stat: refine_bonus, op: flat, value: 2 * level }
            """,
    };
}
