namespace Game.Tests.Server;

// T-1008: ground zones, chains and random picks. The mechanics of the eight skills of the task's request ("Firewall", "Ping Spike 999ms", "Gap
// Analysis", "Emergency Restock", "Deploy on Friday", "Infinite Loop", "Canvass & Bid", "Bulk Order Barrage") as YAML, the statuses they use, and
// the probe skills the engine tests need. Loaded with the rest of the fixture by the real loader and validator; nothing here is game content.
public static partial class TriggerFixture
{
    public const string Rooted = "status.t_rooted";
    public const string Lag = "status.t_lag";
    public const string Stunned = "status.t_stunned";
    public const string Restocked = "status.t_restocked";
    public const string Chill = "status.t_chill";
    public const string FlaskFire = "status.t_flask_fire";
    public const string FlaskIce = "status.t_flask_ice";
    public const string FlaskShock = "status.t_flask_shock";

    /// <summary>What a tick of the Firewall takes at level 1 (3 + level).</summary>
    public const int FirewallBurn = 4;

    /// <summary>What "Deploy on Friday" deals per level when its time is up.</summary>
    public const int DeployDamage = 40;

    /// <summary>What the first target of "Infinite Loop" takes; each jump multiplies it by 0.8.</summary>
    public const int LoopDamage = 100;

    /// <summary>The weights of the three flasks of "Canvass &amp; Bid", in list order (fire, ice, shock).</summary>
    public static readonly int[] FlaskWeights = [5, 3, 2];

    private static readonly Dictionary<string, string> ZoneFiles = new()
    {
        // ---- the eight skills of the request, as data ---------------------------------------------------------------------------------

        // "Firewall (blocks projectiles and burns melee attackers)": a burning barrier. Nothing flies in this simulation, so nothing is blocked.
        ["skills/t_firewall.yaml"] = """
            id: skill.t_firewall
            name: Firewall
            max_level: 5
            target: { range: 8, ground: true, friendly: false }
            effects:
              - type: zone
                radius: 1
                duration_ms: "2000"
                tick_interval_ms: 500
                vfx_asset_key: vfx.skill.buff
                on_tick:
                  - { type: damage, amount: 3 + level }
            """,

        // "Ping Spike 999ms (invisible router trap that roots and slows enemy animations)": hidden, armed after half a second, used up by the first to step in.
        ["skills/t_ping_spike.yaml"] = """
            id: skill.t_ping_spike
            name: Ping Spike 999ms
            target: { range: 8, ground: true, friendly: false }
            effects:
              - type: zone
                radius: 1
                hidden: true
                arm_delay_ms: 500
                duration_ms: "20000"
                max_triggers: 1
                on_enter:
                  - { type: apply_status, status_id: status.t_rooted, duration_ms: "3000" }
                  - { type: apply_status, status_id: status.t_lag, duration_ms: "5000" }
            """,
        ["statuses/t_rooted.yaml"] = """
            id: status.t_rooted
            name: Rooted
            debuff: true
            prevents_move: true
            """,
        ["statuses/t_lag.yaml"] = """
            id: status.t_lag
            name: Lag
            debuff: true
            on_apply:
              - type: modify_stat
                modifier: { stat: aspd, op: percent, value: "-50" }
            """,

        // "Gap Analysis (Venn diagram trap that stuns moving/casting enemies)": whoever stands still in it is left alone.
        ["skills/t_gap_analysis.yaml"] = """
            id: skill.t_gap_analysis
            name: Gap Analysis
            target: { range: 8, ground: true, friendly: false }
            effects:
              - type: zone
                radius: 2
                duration_ms: "15000"
                only_moving: true
                only_casting: true
                max_triggers: 3
                on_enter:
                  - { type: apply_status, status_id: status.t_stunned, duration_ms: "2000" }
            """,
        ["statuses/t_stunned.yaml"] = """
            id: status.t_stunned
            name: Stunned
            debuff: true
            prevents_move: true
            prevents_attack: true
            prevents_skills: true
            """,

        // "Emergency Restock (drops HP/MP/buff supply crate)": for the caster's own side, three helpings.
        ["skills/t_restock.yaml"] = """
            id: skill.t_restock
            name: Emergency Restock
            target: { range: 8, ground: true, friendly: true }
            effects:
              - type: zone
                side: allies
                radius: 1
                duration_ms: "30000"
                max_triggers: 3
                on_enter:
                  - { type: heal, amount: "50" }
                  - { type: restore_sp, amount: "20" }
                  - { type: apply_status, status_id: status.t_restocked, duration_ms: "10000" }
            """,
        ["statuses/t_restocked.yaml"] = """
            id: status.t_restocked
            name: Restocked
            on_apply:
              - type: modify_stat
                modifier: { stat: atk, op: flat, value: "7" }
            """,

        // "Deploy on Friday (delayed meteor/crash AoE nuke)": a zone that does nothing but end. For three seconds it is the warning, then the blast.
        ["skills/t_deploy_friday.yaml"] = """
            id: skill.t_deploy_friday
            name: Deploy on Friday
            max_level: 5
            target: { range: 8, ground: true, friendly: false }
            effects:
              - type: zone
                radius: 2
                duration_ms: "3000"
                on_expire:
                  - { type: damage, amount: 40 * level }
            """,

        // "Infinite Loop (chain lightning jumping up to 6 targets)": the first target and six jumps, each a fifth weaker.
        ["skills/t_infinite_loop.yaml"] = """
            id: skill.t_infinite_loop
            name: Infinite Loop
            target: { range: 20, ground: false, friendly: false }
            effects:
              - type: chain
                jumps: 6
                range: 3
                falloff: "0.8"
                effects:
                  - { type: damage, amount: "100" }
            """,

        // "Canvass & Bid (random elemental/status debuff flasks)": one of three flasks, by weight.
        ["skills/t_canvass_bid.yaml"] = """
            id: skill.t_canvass_bid
            name: Canvass & Bid
            target: { range: 20, ground: false, friendly: false }
            effects:
              - type: random
                choices:
                  - weight: 5
                    effects:
                      - { type: apply_status, status_id: status.t_flask_fire, duration_ms: "60000" }
                  - weight: 3
                    effects:
                      - { type: apply_status, status_id: status.t_flask_ice, duration_ms: "60000" }
                  - weight: 2
                    effects:
                      - { type: apply_status, status_id: status.t_flask_shock, duration_ms: "60000" }
            """,
        ["statuses/t_flask_fire.yaml"] = """
            id: status.t_flask_fire
            name: Fire Flask
            debuff: true
            """,
        ["statuses/t_flask_ice.yaml"] = """
            id: status.t_flask_ice
            name: Ice Flask
            debuff: true
            """,
        ["statuses/t_flask_shock.yaml"] = """
            id: status.t_flask_shock
            name: Shock Flask
            debuff: true
            """,

        // "Bulk Order Barrage (AoE throw ... + slow)": the throw is an area, the slow a field that keeps a short slow on whoever stands in it.
        ["skills/t_bulk_order.yaml"] = """
            id: skill.t_bulk_order
            name: Bulk Order Barrage
            target: { range: 8, ground: true, friendly: false }
            effects:
              - type: area
                radius: 2
                effects:
                  - { type: damage, amount: "10" }
              - type: zone
                radius: 2
                duration_ms: "3000"
                tick_interval_ms: 500
                on_enter:
                  - { type: apply_status, status_id: status.t_chill, duration_ms: "800" }
                on_tick:
                  - { type: apply_status, status_id: status.t_chill, duration_ms: "800" }
            """,
        ["statuses/t_chill.yaml"] = """
            id: status.t_chill
            name: Chill
            debuff: true
            on_apply:
              - type: modify_stat
                modifier: { stat: move_speed, op: percent, value: "-50" }
            """,

        // ---- probes for the engine tests ----------------------------------------------------------------------------------------------

        // A zone that hurts whoever steps in, for a minute: entering, leaving and coming back, and the caps.
        ["skills/t_tripwire.yaml"] = """
            id: skill.t_tripwire
            name: Tripwire
            target: { range: 20, ground: true, friendly: false }
            effects:
              - type: zone
                radius: 1
                duration_ms: "60000"
                on_enter:
                  - { type: damage, amount: "5" }
            """,
        // A mine: the first to step on it sets off an area around itself.
        ["skills/t_mine.yaml"] = """
            id: skill.t_mine
            name: Mine
            target: { range: 20, ground: true, friendly: false }
            effects:
              - type: zone
                radius: 0
                duration_ms: "60000"
                max_triggers: 1
                on_enter:
                  - type: area
                    radius: 2
                    effects:
                      - { type: damage, amount: "9" }
            """,
        // A zone under the skill's target, and one under its caster.
        ["skills/t_brand.yaml"] = """
            id: skill.t_brand
            name: Brand
            target: { range: 20, ground: false, friendly: false }
            effects:
              - type: zone
                radius: 0
                duration_ms: "1000"
                tick_interval_ms: 200
                on_tick:
                  - { type: damage, amount: "2" }
            """,
        ["skills/t_campfire.yaml"] = """
            id: skill.t_campfire
            name: Campfire
            max_level: 10
            target: { range: 0, ground: false, friendly: true }
            effects:
              - type: zone
                side: allies
                radius: 2
                duration_ms: level * 1000
                tick_interval_ms: 500
                on_tick:
                  - { type: heal, amount: "6" }
            """,
        // A chain among friends: it starts on an ally and goes on to the allies near it.
        ["skills/t_group_hug.yaml"] = """
            id: skill.t_group_hug
            name: Group Hug
            target: { range: 20, ground: false, friendly: true }
            effects:
              - type: chain
                jumps: 2
                range: 3
                effects:
                  - { type: heal, amount: "25" }
            """,
        // A chain whose hits go through the damage formula, with a falloff that grows with the skill level.
        ["skills/t_arc.yaml"] = """
            id: skill.t_arc
            name: Arc
            max_level: 5
            target: { range: 20, ground: false, friendly: false }
            effects:
              - type: chain
                jumps: 2
                range: 4
                falloff: 0.5 + level * 0.1
                effects:
                  - { type: damage, magic: true, multiplier: "200" }
            """,
        // T-1105: a ground skill that hits at once and leaves a hidden trap behind, for the hidden-zone wire tests: its hits keep their damage, not its id.
        ["skills/t_ambush.yaml"] = """
            id: skill.t_ambush
            name: Ambush
            target: { range: 20, ground: true, friendly: false }
            effects:
              - type: area
                radius: 1
                effects:
                  - { type: damage, amount: "7" }
              - type: zone
                radius: 1
                hidden: true
                duration_ms: "5000"
                max_triggers: 1
                on_enter:
                  - { type: apply_status, status_id: status.t_rooted, duration_ms: "3000" }
            """,
    };
}
