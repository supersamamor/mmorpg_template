namespace Game.Shared.Protocol
{
    // ---- premium currency (T-1053, ADR-008 R9-R11): display only --------------------------------------------------------------------------------

    /// <summary>
    /// <c>premium_balance</c> (T-1053, own only): <c>{"type":"premium_balance","balance":120}</c>, the account's premium currency (paid and earned together), sent when a game starts and
    /// after every change. Display only: the client never sends an amount, a price or a balance (ADR-008 R12), and no client message moves premium currency. It is the account's, not the
    /// bag's: it never appears in <c>inventory</c>, a trade, a stall or a storage message.
    /// </summary>
    /// <param name="Balance">The account's premium currency.</param>
    public sealed record PremiumBalanceMessage(long Balance) : ServerMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.PremiumBalance;
    }
}
