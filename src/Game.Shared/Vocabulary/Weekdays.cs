namespace Game.Shared.Vocabulary
{
    /// <summary>Days of the week, as a schedule window's <c>weekdays</c> and the calendar's <c>week_starts</c> name them (T-1014). VOCABULARY.md: "Weekdays".</summary>
    public static class Weekdays
    {
        /// <summary><c>mon</c>: Monday.</summary>
        public const string Mon = "mon";

        /// <summary><c>tue</c>: Tuesday.</summary>
        public const string Tue = "tue";

        /// <summary><c>wed</c>: Wednesday.</summary>
        public const string Wed = "wed";

        /// <summary><c>thu</c>: Thursday.</summary>
        public const string Thu = "thu";

        /// <summary><c>fri</c>: Friday.</summary>
        public const string Fri = "fri";

        /// <summary><c>sat</c>: Saturday.</summary>
        public const string Sat = "sat";

        /// <summary><c>sun</c>: Sunday.</summary>
        public const string Sun = "sun";

        /// <summary>Every term in this category, in documentation order (Monday first: a term's place is its <see cref="IndexOf"/>).</summary>
        public static readonly VocabularySet All = new VocabularySet(Mon, Tue, Wed, Thu, Fri, Sat, Sun);

        /// <summary>The place of a weekday in the week, 0 for Monday to 6 for Sunday; -1 when <paramref name="weekday"/> is not a term.</summary>
        public static int IndexOf(string weekday)
        {
            var i = 0;
            foreach (var term in All.Ordered)
            {
                if (string.Equals(term, weekday, System.StringComparison.Ordinal)) return i;
                i++;
            }
            return -1;
        }
    }
}
