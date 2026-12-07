namespace Game.Shared.Vocabulary
{
    /// <summary>What a live event's bonus raises (T-1015): the <c>kind</c> of a <see cref="Game.Shared.Definitions.LiveEventBonusDef"/>. VOCABULARY.md: "Bonus kinds".</summary>
    public static class BonusKinds
    {
        /// <summary><c>exp</c>: base EXP, from kills and quest rewards.</summary>
        public const string Exp = "exp";

        /// <summary><c>job_exp</c>: job EXP, from kills and quest rewards.</summary>
        public const string JobExp = "job_exp";

        /// <summary><c>currency</c>: the currency of quest rewards.</summary>
        public const string Currency = "currency";

        /// <summary><c>drop_rate</c>: the chance of every drop table entry (never above 1).</summary>
        public const string DropRate = "drop_rate";

        /// <summary><c>affinity</c>: the duo bond's affinity. Declared and validated; nothing reads it until the duo bond exists (T-1019).</summary>
        public const string Affinity = "affinity";

        /// <summary>Every term in this category, in documentation order (a term's place is its <see cref="IndexOf"/>).</summary>
        public static readonly VocabularySet All = new VocabularySet(Exp, JobExp, Currency, DropRate, Affinity);

        /// <summary>The place of a kind in <see cref="All"/>; -1 when <paramref name="kind"/> is not a term.</summary>
        public static int IndexOf(string kind)
        {
            var i = 0;
            foreach (var term in All.Ordered)
            {
                if (string.Equals(term, kind, System.StringComparison.Ordinal)) return i;
                i++;
            }
            return -1;
        }
    }
}
