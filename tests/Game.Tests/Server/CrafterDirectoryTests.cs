using Game.Server.Accounts;
using Game.Server.World.Inventory;
using Game.Server.World.Saving;
using Game.Shared.Items;
using Game.Tests.Accounts;
using Game.Tests.Saving;
using Game.Tests.World;

namespace Game.Tests.Server;

/// <summary>
/// T-1022: a crafter's stamp is an id, and <see cref="CrafterDirectory"/> is where it becomes the name shown ("Refined by ..."): the name the
/// character has now, nothing for a character that is deleted, erased or unknown, never a wrong name; and what the owner's item record carries. Also
/// that a saved item brings its stamp back when it is loaded, and a save from before the stamp loads without one.
/// </summary>
public class CrafterDirectoryTests
{
    private static readonly Guid Mika = new("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Tala = new("22222222-2222-2222-2222-222222222222");

    /// <summary>The characters table, as far as names go.</summary>
    private sealed class Names : ICrafterNameSource
    {
        public readonly Dictionary<Guid, string> Stored = new();
        public readonly List<Guid[]> Asked = new();
        public bool Away;

        public Task<IReadOnlyDictionary<Guid, string>> NamesOfAsync(IReadOnlyCollection<Guid> characters, CancellationToken cancellation)
        {
            Asked.Add(characters.ToArray());
            if (Away) throw new StoreUnavailableException("away");
            return Task.FromResult<IReadOnlyDictionary<Guid, string>>(characters.Where(Stored.ContainsKey).ToDictionary(c => c, c => Stored[c]));
        }
    }

    [Fact]
    public void A_stamp_shows_the_name_its_character_entered_with_and_nothing_for_no_stamp_or_an_unknown_id()
    {
        var directory = new CrafterDirectory(new Names());

        directory.Enter(Mika, "Mika").ShouldBe(Mika, "a stored character stamps its permanent id");

        directory.NameOf(Mika).ShouldBe("Mika");
        directory.NameOf(null).ShouldBeNull();
        directory.NameOf(Tala).ShouldBeNull("never heard of: nothing is shown, never a wrong name");
    }

    [Fact]
    public void A_renamed_character_is_shown_by_its_new_name_on_items_stamped_before()
    {
        var directory = new CrafterDirectory(new Names());
        directory.Enter(Mika, "Mika");
        var stamped = new InventoryEntry(7, "item.iron_blade", 1) { Refine = 2, Crafter = Mika };
        OwnInventory.Record(stamped, directory).Crafter.ShouldBe("Mika");

        directory.Enter(Mika, "Mikaela");   // it joins again under its new name: the item still holds the same id

        OwnInventory.Record(stamped, directory).Crafter.ShouldBe("Mikaela");
    }

    [Fact]
    public async Task A_name_from_the_store_is_read_again_after_its_lifetime_so_a_rename_or_a_deletion_elsewhere_shows()
    {
        var (names, time) = (new Names(), new FakeTime());
        names.Stored[Mika] = "Mika";
        names.Stored[Tala] = "Tala";
        var directory = new CrafterDirectory(names, time);
        await directory.PrimeAsync([Mika, Tala, null, Mika]);
        names.Asked.Single().ShouldBe([Mika, Tala], "each id once");
        (directory.NameOf(Mika), directory.NameOf(Tala)).ShouldBe(("Mika", "Tala"));

        names.Stored[Mika] = "Mikaela";   // renamed
        names.Stored.Remove(Tala);        // deleted or erased
        time.Now += CrafterDirectory.Lifetime;
        (directory.NameOf(Mika), directory.NameOf(Tala)).ShouldBe(("Mika", "Tala"), "within the lifetime nothing is asked");
        names.Asked.Count.ShouldBe(1);

        time.Now += TimeSpan.FromSeconds(1);
        directory.NameOf(Mika);   // the stale answer once more, and the store is asked
        directory.NameOf(Tala);
        (directory.NameOf(Mika), directory.NameOf(Tala)).ShouldBe(("Mikaela", null));
        names.Asked.Count.ShouldBe(3, "one question per stale id, not one per look");
    }

    [Fact]
    public async Task Priming_asks_only_for_what_is_unknown_or_stale_and_an_id_without_a_character_names_nobody()
    {
        var (names, time) = (new Names(), new FakeTime());
        names.Stored[Mika] = "Mika";
        var directory = new CrafterDirectory(names, time);
        directory.Enter(Mika, "Mika");

        await directory.PrimeAsync([Mika, Tala]);
        names.Asked.Single().ShouldBe([Tala]);
        directory.NameOf(Tala).ShouldBeNull();

        await directory.PrimeAsync([Mika, Tala]);
        await directory.PrimeAsync([null]);
        names.Asked.Count.ShouldBe(1, "both are known and fresh");
    }

    [Fact]
    public async Task A_store_that_does_not_answer_refuses_nothing_and_changes_nothing()
    {
        var (names, time) = (new Names { Away = true }, new FakeTime());
        var directory = new CrafterDirectory(names, time);
        directory.Enter(Mika, "Mika");

        await directory.PrimeAsync([Tala]);   // nothing thrown
        directory.NameOf(Tala).ShouldBeNull();

        time.Now += CrafterDirectory.Lifetime + TimeSpan.FromSeconds(1);
        directory.NameOf(Mika).ShouldBe("Mika");
        directory.NameOf(Mika).ShouldBe("Mika", "what was known is still shown");
    }

    [Fact]
    public void Without_a_database_a_dev_login_gets_an_id_from_its_name_and_with_one_an_unsaved_character_stamps_nothing()
    {
        var dev = new CrafterDirectory();
        var first = dev.Enter(null, "mika");
        first.ShouldNotBeNull();
        dev.Enter(null, "mika").ShouldBe(first, "the same name, the same id: two dev logins see each other's stamps for the run");
        dev.Enter(null, "tala").ShouldNotBe(first);
        dev.NameOf(first).ShouldBe("mika");
        dev.Enter(null, null).ShouldBeNull();
        dev.Enter(null, "").ShouldBeNull();

        var stored = new CrafterDirectory(new Names());
        stored.Enter(null, "mika").ShouldBeNull("not a stored character: its refines stamp nothing");
    }

    [Fact]
    public void The_owners_item_record_carries_the_name_only_through_a_directory_that_knows_it()
    {
        var directory = new CrafterDirectory();
        var id = directory.Enter(null, "mika");
        var stamped = new InventoryEntry(7, "item.iron_blade", 1, "weapon") { Refine = 2, Crafter = id };
        var plain = new InventoryEntry(8, "item.padded_vest", 1);

        OwnInventory.Record(stamped, directory).ShouldBe(new Game.Shared.Protocol.InventoryEntryRecord(7, "item.iron_blade", 1, "weapon", null, 2, "mika"));
        OwnInventory.Record(plain, directory).Crafter.ShouldBeNull();
        OwnInventory.Record(stamped).Crafter.ShouldBeNull("no directory: no name, and never the id");
        OwnInventory.Record(stamped with { Crafter = Tala }, directory).Crafter.ShouldBeNull("a stamp of somebody gone");
    }

    // ---- saved items ----

    [Fact]
    public void A_saved_item_comes_back_with_its_stamp_and_a_save_from_before_the_stamp_loads_with_none()
    {
        long last = 100;
        long NewId() => ++last;
        var at = new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);
        var loader = new CharacterLoader(TestGrids.SampleContent, NewId);
        var saved = SavedContent.Full(NewId, at);
        saved.Items.Single(i => i.Slot == "weapon").Crafter.ShouldBe(SavedContent.Crafter);

        var loaded = loader.Load(saved, at);
        loaded.Inventory.Entries.ShouldBe(saved.Items);
        loaded.Inventory.InSlot("weapon")!.Crafter.ShouldBe(SavedContent.Crafter);
        loaded.Inventory.Entries.Where(e => e.Slot is null).ShouldAllBe(e => e.Crafter == null);
        loaded.AsideItems.Single().Entry.Crafter.ShouldBe(SavedContent.Crafter, "an item set aside is kept whole");

        // Before T-1022 no entry had the field: it reads as null, and the item is what it was.
        var old = saved with { Items = saved.Items.Select(i => i with { Crafter = null }).ToList(), AsideItems = [] };
        var before = loader.Load(old, at);
        before.Notes.ShouldBeEmpty();
        before.Inventory.Entries.ShouldAllBe(e => e.Crafter == null);
        before.Inventory.InSlot("weapon")!.Refine.ShouldBe(3);
    }
}
