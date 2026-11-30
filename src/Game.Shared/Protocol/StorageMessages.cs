using System.Collections.Generic;

namespace Game.Shared.Protocol
{
    // ---- personal storage (T-818): a bank at an NPC, shared by the account's characters ----------------------------------------------------------

    /// <summary>
    /// <c>storage_deposit</c> (T-818, while a <c>storage</c> service is open): an entry of the bag, whole or part of a stack (<c>{"type":"storage_deposit","entry":981,"quantity":5}</c>), or
    /// currency (<c>{"type":"storage_deposit","currency":300}</c>): exactly one of the two. Worn items and items content marks not tradeable stay in the bag. A refusal is a <c>rejected</c>
    /// with a "Storage reasons" term.
    /// </summary>
    /// <param name="Entry">The bag entry's id, or null for currency.</param>
    /// <param name="Quantity">Units of that entry (all of it, or part of a stack).</param>
    /// <param name="Currency">Currency, when no entry is named.</param>
    public sealed record StorageDepositMessage(long? Entry, int Quantity, long Currency) : ClientMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.StorageDeposit;
    }

    /// <summary>
    /// <c>storage_withdraw</c> (T-818, while a <c>storage</c> service is open): a storage entry, whole or part of a stack (<c>{"type":"storage_withdraw","entry":981,"quantity":5}</c>), or
    /// currency (<c>{"type":"storage_withdraw","currency":300}</c>): exactly one of the two. The bag's room and weight decide; a refusal is a <c>rejected</c> with a "Storage reasons" term.
    /// </summary>
    /// <param name="Entry">The storage entry's id, or null for currency.</param>
    /// <param name="Quantity">Units of that entry.</param>
    /// <param name="Currency">Currency, when no entry is named.</param>
    public sealed record StorageWithdrawMessage(long? Entry, int Quantity, long Currency) : ClientMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.StorageWithdraw;
    }

    /// <summary>
    /// <c>storage</c> (T-818, own only): <c>{"type":"storage","size":100,"currency":1200,"entries":[{"id":981,"item":"item.herb","quantity":5}]}</c>, sent when a <c>storage</c> service opens
    /// and after every move that landed. The storage is the account's: every character of it sees the same one.
    /// </summary>
    /// <param name="Size">Most entries the storage holds (<c>storage.max_entries</c>).</param>
    /// <param name="Currency">The storage's currency.</param>
    /// <param name="Entries">Its entries, oldest first.</param>
    public sealed record StorageMessage(int Size, long Currency, IReadOnlyList<InventoryEntryRecord> Entries) : ServerMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.Storage;
    }
}
