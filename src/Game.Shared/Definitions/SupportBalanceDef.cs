namespace Game.Shared.Definitions
{
    /// <summary>
    /// Support mode (T-1097, ARCHITECTURE §6.4.4): the <c>support</c> section of <c>balance.yaml</c>. The autopilot's third mode follows a chosen party member and casts heals and buffs
    /// on the party. The rest of a run's numbers (searches, skills, the shared daily usage) are the quest autopilot's (<c>autopilot</c>): it is a mode of the same run. Times are
    /// simulated milliseconds, distances cells, shares percent.
    /// </summary>
    public sealed record SupportBalanceDef
    {
        /// <summary>False refuses every support start (<c>support_disabled</c>); the other modes are not affected.</summary>
        public bool Enabled { get; init; } = true;

        /// <summary>The follower keeps within this many cells (Chebyshev) of its leader; beyond it, it walks after them. From 1 to what every player is sure to see.</summary>
        public int FollowDistanceCells { get; init; } = 3;

        /// <summary>How often a run that waits for nothing looks at what to do next. Above 0.</summary>
        public int DecideIntervalMs { get; init; } = 300;

        /// <summary>A heal is cast on a party member (the follower included) below this share of the maximum HP, unless the player chose another share. From <see cref="HealBelowMinPercent"/> to <see cref="HealBelowMaxPercent"/>.</summary>
        public int HealBelowPercent { get; init; } = 70;

        /// <summary>The lowest share the player may choose. From 1 to 100.</summary>
        public int HealBelowMinPercent { get; init; } = 10;

        /// <summary>The highest share the player may choose. From <see cref="HealBelowMinPercent"/> to 100.</summary>
        public int HealBelowMaxPercent { get; init; } = 95;

        /// <summary>A buff still on a party member is cast again when it ends within this long. 0 or more.</summary>
        public int BuffRefreshMs { get; init; } = 3000;

        /// <summary>Below this share of its own maximum HP, with no heal it can cast, the follower stops (<c>low_hp</c>). 0 = never; at most 100.</summary>
        public int StopBelowHpPercent { get; init; } = 20;

        /// <summary>
        /// The anti-leech guard: a follower in support mode shares its party's EXP for a kill only if it healed or buffed somebody within this long before it. Above 0.
        /// </summary>
        public int ShareWindowMs { get; init; } = 30000;

        /// <summary>
        /// Support mode ends (<c>time_limit</c>), and may not start, once the day's autopilot time (every mode together, the usage saved with the character) reaches this many minutes.
        /// From 0 (no cap of its own) to 1440. <c>autopilot.daily_limit_minutes</c> applies too.
        /// </summary>
        public int DailyLimitMinutes { get; init; } = 240;
    }
}
