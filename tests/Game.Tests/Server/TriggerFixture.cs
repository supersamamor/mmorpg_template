using Game.Content.Loading;
using Game.Content.Registry;
using Game.Content.Validation;
using Game.Shared.Effects;

namespace Game.Tests.Server;

/// <summary>
/// T-1006's test content, written as YAML and loaded by the real loader and validator: the sample content plus the nine passives of the task's
/// request ("Commission Driven", "Compound Interest", "Stack Overflow", "Root Cause Analysis", "Zero Variance", "Critical Path", "UAT",
/// "Milestone Bonus", "Thick Skin"), the statuses they use, and the probe skills the engine tests need. Nothing here is game content: it lives
/// in a temp folder for the test run. The wanderer's skill tree gets every fixture skill, so they can be learned for real.
/// </summary>
public static class TriggerFixture
{
    public const string Overflow = "status.t_overflow";
    public const string BlueScreen = "status.t_blue_screen";
    public const string Interest = "status.t_interest";
    public const string Insight = "status.t_insight";
    public const string ZeroVarianceBuff = "status.t_zero_variance";
    public const string CriticalPathBuff = "status.t_critical_path";
    public const string UatLink = "status.t_uat_link";
    public const string ThickSkinStack = "status.t_thick_skin";
    public const string Burn = "status.t_burn";
    public const string Grudge = "status.t_grudge";
    public const string Fury = "status.t_fury";

    /// <summary>What each trigger of <c>skill.t_probe</c> restores in SP, by its <c>on</c>: how a test tells which trigger fired.</summary>
    public static readonly IReadOnlyDictionary<string, int> ProbeSp = new Dictionary<string, int>
    {
        ["hit"] = 1, ["crit"] = 2, ["kill"] = 3, ["skill_used"] = 4, ["status_tick"] = 5, ["damaged"] = 6, ["interrupted_other"] = 7, ["weakness_hit"] = 8,
        ["boss_phase"] = 9,
    };

    private static readonly Dictionary<string, string> Files = new()
    {
        // ---- the nine passives of the request, as data --------------------------------------------------------------------------------

        // "Commission Driven (Passive: crit reduces cooldowns, kill restores MP)"
        ["skills/t_commission_driven.yaml"] = """
            id: skill.t_commission_driven
            name: Commission Driven
            max_level: 5
            passive: true
            triggers:
              - on: crit
                target: self
                effects:
                  - type: reduce_cooldown
                    ms: 1000 * level
              - on: kill
                target: self
                effects:
                  - type: restore_sp
                    amount: 5 + level * 5
            """,

        // "Compound Interest (Passive: DoT ticks stack Spell Power)"
        ["skills/t_compound_interest.yaml"] = """
            id: skill.t_compound_interest
            name: Compound Interest
            max_level: 5
            passive: true
            triggers:
              - on: status_tick
                target: self
                effects:
                  - type: apply_status
                    status_id: status.t_interest
                    duration_ms: "8000"
            """,
        ["statuses/t_interest.yaml"] = """
            id: status.t_interest
            name: Interest
            max_stacks: 5
            on_apply:
              - type: modify_stat
                modifier: { stat: matk, op: flat, value: "4" }
            """,

        // "Stack Overflow (Passive: consecutive casts boost Magic Attack up to 4 stacks, 5th cast triggers 1.5s 'Blue Screen' self-stun)"
        // Both triggers read the stacks at the decision: with four, the first fires (chance exactly 1) and the second does not (exactly 0).
        ["skills/t_stack_overflow.yaml"] = """
            id: skill.t_stack_overflow
            name: Stack Overflow
            passive: true
            triggers:
              - on: skill_used
                target: self
                stacks_of: status.t_overflow
                chance: clamp(stacks - 3, 0, 1)
                effects:
                  - type: remove_status
                    status_ids: [status.t_overflow]
                  - type: apply_status
                    status_id: status.t_blue_screen
                    duration_ms: "1500"
              - on: skill_used
                target: self
                stacks_of: status.t_overflow
                chance: clamp(4 - stacks, 0, 1)
                effects:
                  - type: apply_status
                    status_id: status.t_overflow
                    duration_ms: "60000"
            """,
        ["statuses/t_overflow.yaml"] = """
            id: status.t_overflow
            name: Overflow
            max_stacks: 4
            on_apply:
              - type: modify_stat
                modifier: { stat: matk, op: percent, value: "5" }
            """,
        ["statuses/t_blue_screen.yaml"] = """
            id: status.t_blue_screen
            name: Blue Screen
            debuff: true
            prevents_move: true
            prevents_attack: true
            prevents_skills: true
            """,

        // "Root Cause Analysis (Passive: interrupting skills or hitting weaknesses stacks party Crit Damage)"
        ["skills/t_root_cause.yaml"] = """
            id: skill.t_root_cause
            name: Root Cause Analysis
            passive: true
            triggers:
              - on: interrupted_other
                target: party
                effects:
                  - type: apply_status
                    status_id: status.t_insight
                    duration_ms: "10000"
              - on: weakness_hit
                target: party
                effects:
                  - type: apply_status
                    status_id: status.t_insight
                    duration_ms: "10000"
            """,
        ["statuses/t_insight.yaml"] = """
            id: status.t_insight
            name: Insight
            max_stacks: 5
            on_apply:
              - type: modify_stat
                modifier: { stat: crit_damage, op: flat, value: "5" }
            """,

        // "Zero Variance (Passive: chance for party skills to cost 0 MP)". The party gets a status whenever the owner uses a skill (an aura will
        // hold it up without that, in a later task); the status refunds what a skill cost, by chance. At level 10 the chance is exactly 1.
        ["skills/t_zero_variance.yaml"] = """
            id: skill.t_zero_variance
            name: Zero Variance
            max_level: 10
            passive: true
            triggers:
              - on: skill_used
                target: party
                effects:
                  - type: apply_status
                    status_id: status.t_zero_variance
                    duration_ms: "30000"
            """,
        ["statuses/t_zero_variance.yaml"] = """
            id: status.t_zero_variance
            name: Zero Variance
            triggers:
              - on: skill_used
                target: self
                chance: level * 0.1
                effects:
                  - type: restore_sp
                    amount: event_sp_cost
            """,

        // "Critical Path (reduces party skill cooldowns and cast times by 25%)"
        ["skills/t_critical_path.yaml"] = """
            id: skill.t_critical_path
            name: Critical Path
            target: { range: 0, ground: false, friendly: true }
            effects:
              - type: area
                radius: 8
                friendly: true
                effects:
                  - type: apply_status
                    status_id: status.t_critical_path
                    duration_ms: "20000"
            """,
        ["statuses/t_critical_path.yaml"] = """
            id: status.t_critical_path
            name: Critical Path
            on_apply:
              - type: modify_stat
                modifier: { stat: cooldown_mod, op: flat, value: "-25" }
              - type: modify_stat
                modifier: { stat: cast_time_mod, op: percent, value: "-25" }
            """,

        // "UAT (links party members so 15% of their damage echoes as true damage onto the boss)"
        ["skills/t_uat.yaml"] = """
            id: skill.t_uat
            name: UAT
            target: { range: 0, ground: false, friendly: true }
            effects:
              - type: area
                radius: 8
                friendly: true
                effects:
                  - type: apply_status
                    status_id: status.t_uat_link
                    duration_ms: "20000"
            """,
        ["statuses/t_uat_link.yaml"] = """
            id: status.t_uat_link
            name: UAT Link
            triggers:
              - on: hit
                target: other
                effects:
                  - type: damage
                    amount: event_amount * 0.15
            """,

        // "Milestone Bonus (Passive: clearing waves or breaking boss phases restores 8% party HP/MP)". boss_phase is reserved: nothing raises it yet.
        ["skills/t_milestone_bonus.yaml"] = """
            id: skill.t_milestone_bonus
            name: Milestone Bonus
            passive: true
            triggers:
              - on: boss_phase
                target: party
                effects:
                  - type: heal
                    amount: t_max_hp * 0.08
                  - type: restore_sp
                    amount: t_max_sp * 0.08
            """,

        // "Thick Skin (Passive: Max HP + stacking defense per attacker)": max HP is a passive modifier; the defence stacks each time the owner loses HP.
        ["skills/t_thick_skin.yaml"] = """
            id: skill.t_thick_skin
            name: Thick Skin
            max_level: 5
            passive: true
            passive_modifiers:
              - stat: max_hp
                op: percent
                value: level * 5
            triggers:
              - on: damaged
                target: self
                effects:
                  - type: apply_status
                    status_id: status.t_thick_skin
                    duration_ms: "6000"
            """,
        ["statuses/t_thick_skin.yaml"] = """
            id: status.t_thick_skin
            name: Thick Skin
            max_stacks: 5
            on_apply:
              - type: modify_stat
                modifier: { stat: def, op: flat, value: "3" }
            """,

        // ---- probes for the engine tests ----------------------------------------------------------------------------------------------

        // One trigger per event, each restoring its own amount of SP.
        ["skills/t_probe.yaml"] = """
            id: skill.t_probe
            name: Probe
            passive: true
            triggers:
              - { on: hit, effects: [{ type: restore_sp, amount: "1" }] }
              - { on: crit, effects: [{ type: restore_sp, amount: "2" }] }
              - { on: kill, effects: [{ type: restore_sp, amount: "3" }] }
              - { on: skill_used, effects: [{ type: restore_sp, amount: "4" }] }
              - { on: status_tick, effects: [{ type: restore_sp, amount: "5" }] }
              - { on: damaged, effects: [{ type: restore_sp, amount: "6" }] }
              - { on: interrupted_other, effects: [{ type: restore_sp, amount: "7" }] }
              - { on: weakness_hit, effects: [{ type: restore_sp, amount: "8" }] }
              - { on: boss_phase, effects: [{ type: restore_sp, amount: "9" }] }
            """,
        ["skills/t_lucky.yaml"] = """
            id: skill.t_lucky
            name: Lucky
            max_level: 10
            passive: true
            triggers:
              - { on: hit, chance: level * 0.1, effects: [{ type: restore_sp, amount: "1" }] }
            """,
        ["skills/t_patient.yaml"] = """
            id: skill.t_patient
            name: Patient
            passive: true
            triggers:
              - { on: hit, cooldown_ms: 1000, effects: [{ type: restore_sp, amount: "1" }] }
            """,
        ["skills/t_many.yaml"] = """
            id: skill.t_many
            name: Many
            passive: true
            triggers:
              - { on: hit, effects: [{ type: restore_sp, amount: "1" }] }
              - { on: hit, effects: [{ type: restore_sp, amount: "1" }] }
              - { on: hit, effects: [{ type: restore_sp, amount: "1" }] }
              - { on: hit, effects: [{ type: restore_sp, amount: "1" }] }
            """,
        // An echo: its damage is a trigger's own doing and must fire nothing.
        ["skills/t_echo.yaml"] = """
            id: skill.t_echo
            name: Echo
            passive: true
            triggers:
              - { on: hit, target: other, effects: [{ type: damage, amount: "5" }] }
            """,
        // The other party of a kill is dead: an area takes the place it died on.
        ["skills/t_wake.yaml"] = """
            id: skill.t_wake
            name: Wake
            passive: true
            triggers:
              - on: kill
                target: other
                effects:
                  - type: area
                    radius: 2
                    effects:
                      - { type: damage, amount: "7" }
            """,
        // What the events carried: a tenth of the damage as SP, and the whole cost as HP.
        ["skills/t_meter.yaml"] = """
            id: skill.t_meter
            name: Meter
            passive: true
            triggers:
              - { on: hit, effects: [{ type: restore_sp, amount: event_amount * 0.1 }] }
              - { on: skill_used, effects: [{ type: heal, amount: event_sp_cost }] }
            """,

        ["skills/t_jab.yaml"] = """
            id: skill.t_jab
            name: Jab
            max_level: 5
            target: { range: 20, ground: false, friendly: false }
            sp_cost: "10"
            cooldown_ms: "5000"
            effects:
              - { type: damage, magic: true }
            """,
        ["skills/t_poke.yaml"] = """
            id: skill.t_poke
            name: Poke
            target: { range: 20, ground: false, friendly: false }
            effects:
              - { type: damage, magic: true }
            """,
        ["skills/t_crit.yaml"] = """
            id: skill.t_crit
            name: Sure Crit
            target: { range: 20, ground: false, friendly: false }
            effects:
              - { type: damage, magic: true, always_crit: true }
            """,
        ["skills/t_fire.yaml"] = """
            id: skill.t_fire
            name: Fire
            target: { range: 20, ground: false, friendly: false }
            effects:
              - { type: damage, magic: true, element: fire }
            """,
        ["skills/t_slow_bolt.yaml"] = """
            id: skill.t_slow_bolt
            name: Slow Bolt
            target: { range: 20, ground: false, friendly: false }
            cast_time_ms: "2000"
            effects:
              - { type: damage, magic: true }
            """,
        ["skills/t_ignite.yaml"] = """
            id: skill.t_ignite
            name: Ignite
            target: { range: 20, ground: false, friendly: false }
            effects:
              - { type: apply_status, status_id: status.t_burn, duration_ms: "600" }
            """,
        ["statuses/t_burn.yaml"] = """
            id: status.t_burn
            name: Burn
            debuff: true
            tick_interval_ms: 200
            on_tick:
              - { type: damage, magic: true }
            """,
        ["skills/t_cantrip.yaml"] = """
            id: skill.t_cantrip
            name: Cantrip
            target: { range: 0, ground: false, friendly: true }
            sp_cost: "2"
            effects:
              - { type: heal, amount: "1" }
            """,
        ["skills/t_refresh.yaml"] = """
            id: skill.t_refresh
            name: Refresh
            target: { range: 0, ground: false, friendly: true }
            effects:
              - { type: reduce_cooldown, percent: "50" }
            """,
        ["skills/t_refresh_jab.yaml"] = """
            id: skill.t_refresh_jab
            name: Refresh Jab
            target: { range: 0, ground: false, friendly: true }
            effects:
              - { type: reduce_cooldown, skill_id: skill.t_jab, ms: 100000 * level }
            """,
        ["skills/t_hurry.yaml"] = """
            id: skill.t_hurry
            name: Hurry
            target: { range: 20, ground: false, friendly: false }
            effects:
              - { type: reduce_cooldown, ms: "1000", percent: "10" }
            """,
        // A monster's own triggers come from a status: it answers whoever hurts it, and works itself up.
        ["skills/t_provoke.yaml"] = """
            id: skill.t_provoke
            name: Provoke
            max_level: 60
            target: { range: 20, ground: false, friendly: false }
            effects:
              - { type: apply_status, status_id: status.t_grudge, duration_ms: level * 1000 }
            """,
        ["statuses/t_grudge.yaml"] = """
            id: status.t_grudge
            name: Grudge
            triggers:
              - on: damaged
                target: self
                effects:
                  - { type: apply_status, status_id: status.t_fury, duration_ms: "60000" }
              - on: damaged
                target: other
                effects:
                  - { type: damage, amount: "3" }
            """,
        ["statuses/t_fury.yaml"] = """
            id: status.t_fury
            name: Fury
            max_stacks: 9
            on_apply:
              - type: modify_stat
                modifier: { stat: atk, op: flat, value: "1" }
            """,
    };

    private static readonly Lazy<(ContentDatabase Db, ValidationReport Report, EffectLibrary Effects)> Loaded = new(Load);

    /// <summary>The fixture as a loaded database (the sample content with the files above).</summary>
    public static ContentDatabase Db => Loaded.Value.Db;

    /// <summary>What the validator says of it: no errors, or the engine tests would run on content a server refuses.</summary>
    public static ValidationReport Report => Loaded.Value.Report;

    /// <summary>Its compiled effects, as the server compiles them.</summary>
    public static EffectLibrary Effects => Loaded.Value.Effects;

    /// <summary>The YAML of one fixture file (for the tests that break it).</summary>
    public static string Yaml(string file) => Text(Files[file]);

    /// <summary>The sample content plus the fixture files in <paramref name="directory"/>, with every fixture skill in the wanderer's tree.</summary>
    public static void WriteTo(string directory)
    {
        var root = RepoRoot();
        var content = Path.Combine(root, "content");
        foreach (var file in Directory.GetFiles(content, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(directory, Path.GetRelativePath(content, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
        foreach (var (file, yaml) in Files) File.WriteAllText(Path.Combine(directory, file), Text(yaml));
        var job = Path.Combine(directory, "jobs", "wanderer.yaml");
        const string Last = "  - skill_id: skill.return_home\n    max_level: 1\n";
        var text = File.ReadAllText(job).Replace("\r\n", "\n");
        text.ShouldContain(Last);
        var tree = string.Concat(Files.Keys.Where(f => f.StartsWith("skills/", StringComparison.Ordinal)).OrderBy(f => f, StringComparer.Ordinal)
            .Select(f => $"  - skill_id: skill.{Path.GetFileNameWithoutExtension(f)}\n"));
        File.WriteAllText(job, text.Replace(Last, Last + tree));
    }

    private static (ContentDatabase, ValidationReport, EffectLibrary) Load()
    {
        var temp = Path.Combine(Path.GetTempPath(), "triggers_" + Guid.NewGuid().ToString("N"));
        try
        {
            WriteTo(temp);
            var load = ContentLoader.Load(temp);
            load.Errors.ShouldBeEmpty(string.Join("\n", load.Errors));
            var db = load.Database!;
            var keys = AssetManifest.LoadKeys(AssetManifest.PathFor(Path.Combine(RepoRoot(), "themes"), "default"));
            var report = ContentValidator.Validate(db, temp, keys, ContentValidator.DefaultRules);
            return (db, report, new EffectLibrary(db.Skills.All, db.Items.All, db.Statuses.All, db.Dialogue.All, db.Quests.All));
        }
        finally
        {
            if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
        }
    }

    private static string Text(string yaml) => yaml.Replace("\r\n", "\n") + "\n";

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Game.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Game.sln not found above " + AppContext.BaseDirectory);
    }
}
