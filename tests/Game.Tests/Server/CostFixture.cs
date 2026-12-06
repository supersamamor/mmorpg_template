namespace Game.Tests.Server;

// T-1009: a skill's currency cost, the shop price stats and the item-effect stats. The mechanics of the three skills of the task's request ("Petty
// Cash Liquidation", the shop part of "BIR Tax Exemption", "Wholesale Master") as YAML, and the probe skills the engine tests need. Loaded with the
// rest of the fixture by the real loader and validator; nothing here is game content.
public static partial class TriggerFixture
{
    public const string PettyCash = "skill.t_petty_cash";
    public const string AuditFee = "skill.t_audit_fee";
    public const string Tip = "skill.t_tip";
    public const string Heckle = "skill.t_heckle";
    public const string TaxBreak = "skill.t_tax_break";
    public const string WholesaleMaster = "skill.t_wholesale_master";

    /// <summary>What "Petty Cash Liquidation" costs per level, in currency, and what it costs in SP.</summary>
    public const int PettyCashPerLevel = 100;
    public const int PettyCashSp = 10;
    public const int PettyCashCooldownMs = 3000;

    /// <summary>The probe with a cast time: its currency cost, its SP cost and its cast time.</summary>
    public const int AuditFeeCost = 50;
    public const int AuditFeeSp = 10;

    /// <summary>The probe without a cooldown: its currency cost.</summary>
    public const int TipCost = 40;

    /// <summary>What a level of the tax break takes off a shop's price and adds to what it pays, in percent points.</summary>
    public const int TaxBreakPerLevel = 5;

    private static readonly Dictionary<string, string> CostFiles = new()
    {
        // "Petty Cash Liquidation (spend gold for high armor-piercing burst)": the cost is the skill's own field, the burst an ordinary damage effect.
        ["skills/t_petty_cash.yaml"] = """
            id: skill.t_petty_cash
            name: Petty Cash Liquidation
            max_level: 5
            target: { range: 20, ground: false, friendly: false }
            sp_cost: "10"
            currency_cost: 100 * level
            cooldown_ms: "3000"
            effects:
              - { type: damage, multiplier: "3", ignore_def: "0.8" }
            """,
        // A cost on a skill with a cast time: what an interrupted, a cancelled and a no longer affordable cast do.
        ["skills/t_audit_fee.yaml"] = """
            id: skill.t_audit_fee
            name: Audit Fee
            target: { range: 20, ground: false, friendly: false }
            sp_cost: "10"
            currency_cost: "50"
            cast_time_ms: "1000"
            effects:
              - { type: damage, amount: "25" }
            """,
        // A cost without a cooldown or a cast time: cast after cast, as fast as the server takes orders.
        ["skills/t_tip.yaml"] = """
            id: skill.t_tip
            name: Tip
            target: { range: 20, ground: false, friendly: false }
            currency_cost: "40"
            effects:
              - { type: damage, amount: "5" }
            """,
        // What ends somebody's cast.
        ["skills/t_heckle.yaml"] = """
            id: skill.t_heckle
            name: Heckle
            target: { range: 20, ground: false, friendly: false }
            effects:
              - { type: interrupt }
            """,
        // "BIR Tax Exemption (Passive: NPC shop discount, higher sell value ...)": the shop part (its aura is skill.t_tax_exemption, T-1007).
        ["skills/t_tax_break.yaml"] = """
            id: skill.t_tax_break
            name: Tax Break
            max_level: 5
            passive: true
            passive_modifiers:
              - { stat: shop_buy_mod, op: flat, value: -5 * level }
              - { stat: shop_sell_mod, op: flat, value: 5 * level }
            """,
        // "Wholesale Master (Passive: +50% potion effectiveness, -50% item cooldown)".
        ["skills/t_wholesale_master.yaml"] = """
            id: skill.t_wholesale_master
            name: Wholesale Master
            passive: true
            passive_modifiers:
              - { stat: item_power, op: flat, value: "50" }
              - { stat: item_cooldown_mod, op: flat, value: "-50" }
            """,
    };
}
