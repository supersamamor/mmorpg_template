using System.Collections.Generic;

namespace Game.Shared.Protocol
{
    // ---- records (T-1023): display data only ----------------------------------------------------------------------------------------------------

    /// <summary>One risk mode a player may switch on, in a <see cref="RiskMessage"/> (T-1023): its id and the content's own texts. No number.</summary>
    /// <param name="Id">The mode (<c>risk_mode.*</c>).</param>
    /// <param name="Name">Its display name.</param>
    /// <param name="Description">What it gives, in the game's words.</param>
    /// <param name="RiskText">What is at risk: the confirmation shows it.</param>
    /// <param name="PouchName">The pouch's display name.</param>
    public sealed record RiskModeRecord(string Id, string Name, string Description, string RiskText, string PouchName);

    /// <summary>One item of the pouch in a <see cref="RiskMessage"/> (T-1023).</summary>
    /// <param name="ItemId">The item (<c>item.*</c>).</param>
    /// <param name="Quantity">How many.</param>
    public sealed record RiskPouchRecord(string ItemId, int Quantity);

    // ---- client to server ---------------------------------------------------------------------------------------------------------------

    /// <summary><c>risk_toggle</c> (T-1023): <c>{"type":"risk_toggle","mode":"risk_mode.overtime","on":true}</c>. Switch the risk mode <paramref name="ModeId"/> on or off. Refused with a "Risk reasons" term (<c>rejected</c>).</summary>
    public sealed record RiskToggleMessage(string ModeId, bool On) : ClientMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.RiskToggle;
    }

    // ---- server to client, own only ----------------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>risk</c> (T-1023): this character's risk mode and pouch as they stand, with every fresh view and after every change of them.
    /// </summary>
    /// <param name="Modes">The modes the content has, in id order.</param>
    /// <param name="On">The mode that is on (<c>risk_mode.*</c>), or null.</param>
    /// <param name="CooldownMs">Milliseconds until the next switch is taken; 0 when one is taken now.</param>
    /// <param name="PouchSlots">How many different items the pouch holds.</param>
    /// <param name="Pouch">What is in the pouch: lost when the character dies, moved to the bag in a safe zone.</param>
    /// <param name="Notice">What this message is about (a "Risk notices" term), or null for the state alone.</param>
    /// <param name="Reason">For <c>bank_refused</c>: why the rest did not fit (<c>inventory_full</c> or <c>too_heavy</c>); else null.</param>
    public sealed record RiskMessage(IReadOnlyList<RiskModeRecord> Modes, string? On, long CooldownMs, int PouchSlots, IReadOnlyList<RiskPouchRecord> Pouch,
        string? Notice = null, string? Reason = null) : ServerMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.Risk;
    }
}
