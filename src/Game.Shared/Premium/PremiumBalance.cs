using System;

namespace Game.Shared.Premium
{
    /// <summary>How much of a change was paid currency (store orders) and how much earned (ads, the pass, staff), ADR-008 R11.</summary>
    public readonly struct PremiumParts : IEquatable<PremiumParts>
    {
        /// <summary>Creates the parts.</summary>
        public PremiumParts(long paid, long earned)
        {
            Paid = paid;
            Earned = earned;
        }

        /// <summary>Paid currency.</summary>
        public long Paid { get; }

        /// <summary>Earned currency.</summary>
        public long Earned { get; }

        /// <summary>Both together.</summary>
        public long Total => Paid + Earned;

        /// <inheritdoc />
        public bool Equals(PremiumParts other) => Paid == other.Paid && Earned == other.Earned;

        /// <inheritdoc />
        public override bool Equals(object? obj) => obj is PremiumParts other && Equals(other);

        /// <inheritdoc />
        public override int GetHashCode() => HashCode.Combine(Paid, Earned);

        /// <inheritdoc />
        public override string ToString() => $"{Total} (paid {Paid}, earned {Earned})";
    }

    /// <summary>What a revoke took: the parts taken and what it could not take because it was already spent (the shortfall, ADR-008 R17).</summary>
    public readonly struct PremiumRevoked
    {
        /// <summary>Creates it.</summary>
        public PremiumRevoked(PremiumParts taken, long unrecovered, PremiumBalance after)
        {
            Taken = taken;
            Unrecovered = unrecovered;
            After = after;
        }

        /// <summary>What was taken.</summary>
        public PremiumParts Taken { get; }

        /// <summary>What was asked for and is no longer there (spent already): written on the revoke row and flagged for staff.</summary>
        public long Unrecovered { get; }

        /// <summary>The balance after.</summary>
        public PremiumBalance After { get; }
    }

    /// <summary>
    /// An account's premium currency (T-1053, ADR-008 R9-R13): paid and earned amounts, both never below zero. The rules of every change are here, so the stores (memory and PostgreSQL) do
    /// the same thing: a grant adds to one part; a spend takes earned currency first, then paid (to confirm with T-1060's accounting questions: paid currency stays longest, so a refund finds
    /// most of it); a revoke takes paid first, then earned, down to zero, and says what it could not take. Immutable: each change gives a new balance.
    /// </summary>
    public readonly struct PremiumBalance : IEquatable<PremiumBalance>
    {
        /// <summary>The most an account holds, paid and earned together; a grant past it is refused. A safety bound, far above any pack.</summary>
        public const long MaxBalance = 1_000_000_000;

        /// <summary>The most one change (a grant, spend or revoke) moves.</summary>
        public const long MaxChange = 100_000_000;

        /// <summary>A balance of <paramref name="paid"/> and <paramref name="earned"/>; throws for a negative part.</summary>
        public PremiumBalance(long paid, long earned)
        {
            if (paid < 0) throw new ArgumentOutOfRangeException(nameof(paid), paid, "A premium balance is never below zero.");
            if (earned < 0) throw new ArgumentOutOfRangeException(nameof(earned), earned, "A premium balance is never below zero.");
            Paid = paid;
            Earned = earned;
        }

        /// <summary>No currency.</summary>
        public static PremiumBalance Zero => default;

        /// <summary>Paid currency held.</summary>
        public long Paid { get; }

        /// <summary>Earned currency held.</summary>
        public long Earned { get; }

        /// <summary>What the player sees: both together.</summary>
        public long Total => Paid + Earned;

        /// <summary>True when <paramref name="amount"/> is one a change may move.</summary>
        public static bool IsValidAmount(long amount) => amount >= 1 && amount <= MaxChange;

        /// <summary>Adds <paramref name="amount"/> as paid or earned. False (and this balance) when the amount is invalid or the balance would pass <see cref="MaxBalance"/>.</summary>
        public bool TryGrant(long amount, bool paid, out PremiumBalance after)
        {
            after = this;
            if (!IsValidAmount(amount) || amount > MaxBalance - Total) return false;
            after = paid ? new PremiumBalance(Paid + amount, Earned) : new PremiumBalance(Paid, Earned + amount);
            return true;
        }

        /// <summary>Takes <paramref name="amount"/>, earned first. False (and nothing taken) when the amount is invalid or more than the balance: it never goes below zero.</summary>
        public bool TrySpend(long amount, out PremiumParts taken, out PremiumBalance after)
        {
            taken = default;
            after = this;
            if (!IsValidAmount(amount) || amount > Total) return false;
            var earned = Math.Min(Earned, amount);
            taken = new PremiumParts(amount - earned, earned);
            after = new PremiumBalance(Paid - taken.Paid, Earned - earned);
            return true;
        }

        /// <summary>Takes up to <paramref name="amount"/>, paid first, down to zero; what is not there is <see cref="PremiumRevoked.Unrecovered"/>. Throws for an invalid amount.</summary>
        public PremiumRevoked Revoke(long amount)
        {
            if (!IsValidAmount(amount)) throw new ArgumentOutOfRangeException(nameof(amount), amount, "Not an amount a change may move.");
            var paid = Math.Min(Paid, amount);
            var earned = Math.Min(Earned, amount - paid);
            var taken = new PremiumParts(paid, earned);
            return new PremiumRevoked(taken, amount - taken.Total, new PremiumBalance(Paid - paid, Earned - earned));
        }

        /// <inheritdoc />
        public bool Equals(PremiumBalance other) => Paid == other.Paid && Earned == other.Earned;

        /// <inheritdoc />
        public override bool Equals(object? obj) => obj is PremiumBalance other && Equals(other);

        /// <inheritdoc />
        public override int GetHashCode() => HashCode.Combine(Paid, Earned);

        /// <inheritdoc />
        public override string ToString() => $"{Total} (paid {Paid}, earned {Earned})";
    }
}
