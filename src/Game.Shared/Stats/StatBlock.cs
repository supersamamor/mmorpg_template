using System;

namespace Game.Shared.Stats
{
    /// <summary>
    /// The unmodified inputs of a stat sheet: base primary stats (allocated points), the level context
    /// derived formulas read (<c>base_level</c>, <c>job_level</c>), and any <b>listed</b> derived stats: base values
    /// given outright (a monster's <c>max_hp</c>, <c>atk</c>, <c>def</c>) that stand in for the stat's formula
    /// (<see cref="SetListed(int, double)"/>). Not thread-safe.
    /// </summary>
    public sealed class StatBlock
    {
        private readonly int[] _primary = new int[StatIndex.PrimaryCount];
        private readonly double[] _listed = new double[StatIndex.Count];
        private readonly bool[] _isListed = new bool[StatIndex.Count];
        private int _baseLevel;
        private int _jobLevel;

        /// <summary>Incremented on every change that alters a value.</summary>
        public long Version { get; private set; }

        /// <summary>Base level (<c>base_level</c> in formulas).</summary>
        public int BaseLevel
        {
            get => _baseLevel;
            set
            {
                if (_baseLevel == value) return;
                _baseLevel = value;
                Version++;
            }
        }

        /// <summary>Job level (<c>job_level</c> in formulas).</summary>
        public int JobLevel
        {
            get => _jobLevel;
            set
            {
                if (_jobLevel == value) return;
                _jobLevel = value;
                Version++;
            }
        }

        /// <summary>Base value of a primary stat by index (<c>0 .. StatIndex.PrimaryCount-1</c>).</summary>
        /// <param name="primaryIndex">Primary stat index.</param>
        public int this[int primaryIndex]
        {
            get => _primary[CheckPrimary(primaryIndex)];
            set
            {
                if (_primary[CheckPrimary(primaryIndex)] == value) return;
                _primary[primaryIndex] = value;
                Version++;
            }
        }

        /// <summary>Base value of a primary stat by id; derived stat ids throw <see cref="ArgumentException"/>.</summary>
        /// <param name="primaryStat">Primary stat id, e.g. <c>str</c>.</param>
        public int this[string primaryStat]
        {
            get => this[PrimaryIndexOf(primaryStat)];
            set => this[PrimaryIndexOf(primaryStat)] = value;
        }

        /// <summary>
        /// Lists a derived stat: <paramref name="value"/> becomes the stat's base in place of its formula, and flat and
        /// percent modifiers still count on top of it (ARCHITECTURE §6.1). Unlike an <c>override</c> modifier, which
        /// replaces the final value. A primary stat throws: its base is the indexer.
        /// </summary>
        /// <param name="derivedIndex">Derived stat index (<see cref="StatIndex"/>).</param>
        /// <param name="value">The base value; a non-finite value is stored as 0.</param>
        public void SetListed(int derivedIndex, double value)
        {
            CheckDerived(derivedIndex);
            if (double.IsNaN(value) || double.IsInfinity(value)) value = 0;
            if (_isListed[derivedIndex] && _listed[derivedIndex].Equals(value)) return;
            _listed[derivedIndex] = value;
            _isListed[derivedIndex] = true;
            Version++;
        }

        /// <summary>Lists a derived stat by id; see <see cref="SetListed(int, double)"/>.</summary>
        /// <param name="derivedStat">Derived stat id, e.g. <c>def</c>.</param>
        /// <param name="value">The base value.</param>
        public void SetListed(string derivedStat, double value) => SetListed(StatIndex.IndexOf(derivedStat), value);

        /// <summary>Removes a listed value, so the stat's base is its formula again. Nothing happens if it was not listed.</summary>
        /// <param name="derivedIndex">Derived stat index.</param>
        public void ClearListed(int derivedIndex)
        {
            if (!_isListed[CheckDerived(derivedIndex)]) return;
            _isListed[derivedIndex] = false;
            _listed[derivedIndex] = 0;
            Version++;
        }

        /// <summary>The listed base of a derived stat, if it has one.</summary>
        /// <param name="statIndex">Stat index; a primary stat is never listed.</param>
        /// <param name="value">The listed value, or 0.</param>
        public bool TryGetListed(int statIndex, out double value)
        {
            if (statIndex < 0 || statIndex >= _isListed.Length) throw new ArgumentOutOfRangeException(nameof(statIndex));
            value = _listed[statIndex];
            return _isListed[statIndex];
        }

        private static int CheckDerived(int index)
        {
            if (index < 0 || index >= StatIndex.Count) throw new ArgumentOutOfRangeException(nameof(index));
            if (StatIndex.IsPrimary(index)) throw new ArgumentException("'" + StatIndex.NameOf(index) + "' is a primary stat: set its base value instead.", nameof(index));
            return index;
        }

        private static int PrimaryIndexOf(string stat)
        {
            var index = StatIndex.IndexOf(stat);
            if (!StatIndex.IsPrimary(index)) throw new ArgumentException("'" + stat + "' is not a primary stat.", nameof(stat));
            return index;
        }

        private static int CheckPrimary(int index)
        {
            if (!StatIndex.IsPrimary(index)) throw new ArgumentOutOfRangeException(nameof(index));
            return index;
        }
    }
}
