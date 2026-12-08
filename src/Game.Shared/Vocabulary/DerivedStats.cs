namespace Game.Shared.Vocabulary
{
    /// <summary>
    /// Derived stat ids. Their values come from formulas in <c>content/formulas.yaml</c>; the <see cref="Bonuses"/> need none and are 0 without one.
    /// VOCABULARY.md: "Derived stats".
    /// </summary>
    public static class DerivedStats
    {
        /// <summary><c>max_hp</c>: Maximum HP.</summary>
        public const string MaxHp = "max_hp";

        /// <summary><c>max_sp</c>: Maximum SP.</summary>
        public const string MaxSp = "max_sp";

        /// <summary><c>atk</c>: Physical attack.</summary>
        public const string Atk = "atk";

        /// <summary><c>matk</c>: Magic attack.</summary>
        public const string Matk = "matk";

        /// <summary><c>def</c>: Physical defense.</summary>
        public const string Def = "def";

        /// <summary><c>mdef</c>: Magic defense.</summary>
        public const string Mdef = "mdef";

        /// <summary><c>hit</c>: Accuracy.</summary>
        public const string Hit = "hit";

        /// <summary><c>flee</c>: Evasion.</summary>
        public const string Flee = "flee";

        /// <summary><c>crit</c>: Critical rate.</summary>
        public const string Crit = "crit";

        /// <summary><c>aspd</c>: Attack speed.</summary>
        public const string Aspd = "aspd";

        /// <summary><c>move_speed</c>: Movement speed in cells per second.</summary>
        public const string MoveSpeed = "move_speed";

        /// <summary><c>cast_time_mod</c>: Cast time modifier.</summary>
        public const string CastTimeMod = "cast_time_mod";

        /// <summary><c>hp_regen</c>: HP regeneration.</summary>
        public const string HpRegen = "hp_regen";

        /// <summary><c>sp_regen</c>: SP regeneration.</summary>
        public const string SpRegen = "sp_regen";

        /// <summary><c>weight_limit</c>: Carry weight limit.</summary>
        public const string WeightLimit = "weight_limit";

        /// <summary><c>crit_damage</c>: percent points added to the critical multiplier (25 turns 1.5 into 1.75). Base 0.</summary>
        public const string CritDamage = "crit_damage";

        /// <summary><c>damage_dealt</c>: percent more (or, negative, less) damage its bearer deals. Base 0.</summary>
        public const string DamageDealt = "damage_dealt";

        /// <summary><c>damage_taken</c>: percent more (or, negative, less) damage its bearer takes. Base 0.</summary>
        public const string DamageTaken = "damage_taken";

        /// <summary><c>heal_power</c>: percent more (or less) HP its bearer's <c>heal</c> effects restore. Base 0.</summary>
        public const string HealPower = "heal_power";

        /// <summary><c>heal_taken</c>: percent more (or less) HP a <c>heal</c> effect restores on its bearer. Base 0.</summary>
        public const string HealTaken = "heal_taken";

        /// <summary><c>skill_range</c>: cells added to the range of its bearer's skills that have one (<c>target.range</c> above 0). Base 0.</summary>
        public const string SkillRange = "skill_range";

        /// <summary>
        /// <c>threat</c>: percent more (or, negative, less) of its bearer's damage a monster counts as threat when it chooses between its
        /// attackers (T-1004). Base 0: no threat, the monster keeps the target it has.
        /// </summary>
        public const string Threat = "threat";

        /// <summary>
        /// <c>cooldown_mod</c>: percent longer (or, negative, shorter) cooldowns of its bearer's skills (T-1006), within
        /// <c>skills.cooldown_mod_min</c> .. <c>skills.cooldown_mod_max</c> of <c>balance.yaml</c>. Base 0.
        /// </summary>
        public const string CooldownMod = "cooldown_mod";

        /// <summary>
        /// <c>sp_cost_mod</c>: percent more (or, negative, less) SP its bearer's skills cost (T-1006), within <c>skills.sp_cost_mod_min</c> ..
        /// <c>skills.sp_cost_mod_max</c> of <c>balance.yaml</c>. Base 0.
        /// </summary>
        public const string SpCostMod = "sp_cost_mod";

        /// <summary>
        /// <c>shop_buy_mod</c>: percent more (or, negative, less: a discount) its bearer pays an NPC shop per unit (T-1009), within
        /// <c>shop.buy_mod_min</c> .. <c>shop.buy_mod_max</c> of <c>balance.yaml</c>. Base 0.
        /// </summary>
        public const string ShopBuyMod = "shop_buy_mod";

        /// <summary>
        /// <c>shop_sell_mod</c>: percent more (or, negative, less) an NPC shop pays its bearer per unit sold (T-1009), within
        /// <c>shop.sell_mod_min</c> .. <c>shop.sell_mod_max</c> of <c>balance.yaml</c>. Base 0.
        /// </summary>
        public const string ShopSellMod = "shop_sell_mod";

        /// <summary>
        /// <c>item_power</c>: percent more (or, negative, less) HP and SP the <c>heal</c> and <c>restore_sp</c> effects of a consumable its
        /// bearer uses restore (T-1009), before <c>heal_power</c> and <c>heal_taken</c>. Base 0.
        /// </summary>
        public const string ItemPower = "item_power";

        /// <summary>
        /// <c>item_cooldown_mod</c>: percent longer (or, negative, shorter) cooldowns of the consumables its bearer uses (T-1009), within
        /// <c>inventory.item_cooldown_mod_min</c> .. <c>inventory.item_cooldown_mod_max</c> of <c>balance.yaml</c>. Base 0.
        /// </summary>
        public const string ItemCooldownMod = "item_cooldown_mod";

        /// <summary>
        /// <c>exp_gain</c>: percent more (or, negative, less) base and job EXP its bearer gets from a kill (T-1019), on top of the live events'
        /// bonuses: the share × (100 + value) / 100, floored, never below 0. Not quest EXP. Base 0.
        /// </summary>
        public const string ExpGain = "exp_gain";

        /// <summary>
        /// <c>refine_bonus</c>: percentage points added to the success chance of a refine its bearer opened through a skill (T-1022: the
        /// <c>open_service</c> effect), within 0 .. <c>skill_bonus_cap</c> of <c>refine.yaml</c>; the chance never passes 100 and a failure does what
        /// the step says. An NPC's refine never counts it. Base 0.
        /// </summary>
        public const string RefineBonus = "refine_bonus";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(
            MaxHp,
            MaxSp,
            Atk,
            Matk,
            Def,
            Mdef,
            Hit,
            Flee,
            Crit,
            Aspd,
            MoveSpeed,
            CastTimeMod,
            HpRegen,
            SpRegen,
            WeightLimit,
            CritDamage,
            DamageDealt,
            DamageTaken,
            HealPower,
            HealTaken,
            SkillRange,
            Threat,
            CooldownMod,
            SpCostMod,
            ShopBuyMod,
            ShopSellMod,
            ItemPower,
            ItemCooldownMod,
            ExpGain,
            RefineBonus);

        /// <summary>
        /// The bonus stats (T-1001; <c>threat</c> T-1004; <c>cooldown_mod</c> and <c>sp_cost_mod</c> T-1006; <c>shop_buy_mod</c>, <c>shop_sell_mod</c>, <c>item_power</c> and <c>item_cooldown_mod</c> T-1009; <c>exp_gain</c> T-1019; <c>refine_bonus</c> T-1022): they need no formula in <c>formulas.yaml</c>. Without one their base is 0, which is neutral (no bonus), so only
        /// modifiers move them; use <c>flat</c> modifiers, since a percent of 0 is 0.
        /// </summary>
        public static readonly VocabularySet Bonuses = new VocabularySet(CritDamage, DamageDealt, DamageTaken, HealPower, HealTaken, SkillRange, Threat, CooldownMod, SpCostMod,
            ShopBuyMod, ShopSellMod, ItemPower, ItemCooldownMod, ExpGain, RefineBonus);

        /// <summary>The derived stats the stats panel shows and the <c>stats</c> message carries (T-503), in display order.</summary>
        public static readonly VocabularySet Panel = new VocabularySet(Atk, Matk, Def, Hit, Flee, Aspd, MaxHp, MaxSp);
    }
}
