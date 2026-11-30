using System;
using System.Collections.Generic;

namespace Game.Client.Core.Skills;

/// <summary>
/// Which skill sits on which skill bar slot (T-815): the player's order, kept per character on the device. Pure: the store is outside.
/// <list type="bullet">
/// <item>A new device (nothing stored) shows the learned active skills in tree order, as before T-815.</item>
/// <item>A newly learned skill goes to the first empty slot; with none empty it waits off the bar and takes the first slot that empties.</item>
/// <item>A skill no longer on the list (forgotten by a skill reset, or gone from content) leaves its slot empty; the rest stay where the player put them.</item>
/// <item>T-816: a skill the player took off the bar (or that a skill from the Skills panel pushed off) is <see cref="Off"/>: it stays learned and is never put back
/// by itself, only by a drag from the panel. Forgetting it forgets that too.</item>
/// </list>
/// </summary>
public sealed class SkillBarLayout
{
    /// <summary>The most entries a stored order may have; a longer one is damaged and is cut here.</summary>
    public const int MaxStored = 64;

    private readonly string?[] _slots;
    private readonly List<string> _off = new();

    /// <summary>Creates an empty bar of <paramref name="count"/> slots.</summary>
    public SkillBarLayout(int count) => _slots = new string?[Math.Max(0, count)];

    /// <summary>T-816: the learned skills the player keeps off the bar (taken off, or pushed off by a skill from the panel), for the store. Never on a slot.</summary>
    public IReadOnlyList<string> Off => _off;

    /// <summary>T-816: true when <paramref name="skillId"/> is kept off the bar by the player.</summary>
    public bool IsOff(string skillId) => Contains(_off, skillId);

    /// <summary>The number of slots.</summary>
    public int Count => _slots.Length;

    /// <summary>Moves on every change to what a slot holds.</summary>
    public int Version { get; private set; }

    /// <summary>The skill on slot <paramref name="index"/>, or null for an empty slot or an index out of range.</summary>
    public string? this[int index] => index >= 0 && index < _slots.Length ? _slots[index] : null;

    /// <summary>The slots as they are now, for the store.</summary>
    public IReadOnlyList<string?> Slots => _slots;

    /// <summary>The slot that holds <paramref name="skillId"/>, or -1.</summary>
    public int IndexOf(string skillId)
    {
        for (var i = 0; i < _slots.Length; i++)
            if (string.Equals(_slots[i], skillId, StringComparison.Ordinal)) return i;
        return -1;
    }

    /// <summary>
    /// Takes a stored order (null: nothing stored, so every slot is empty and <see cref="Arrange"/> fills them in tree order). Entries past the slot count are dropped,
    /// a repeated or blank id is an empty slot, and an id that is not learned (or not in content) is emptied by the next <see cref="Arrange"/>.
    /// </summary>
    public void Restore(IReadOnlyList<string?>? stored, IReadOnlyList<string>? off = null)
    {
        Array.Clear(_slots, 0, _slots.Length);
        _off.Clear();
        if (stored is not null)
            for (var i = 0; i < _slots.Length && i < stored.Count; i++)
                if (stored[i] is { Length: > 0 } id && IndexOf(id) < 0) _slots[i] = id;
        // T-816: the skills kept off; one that is also on a slot is on the bar (the slot wins), a repeat counts once.
        if (off is not null)
            for (var i = 0; i < off.Count && _off.Count < MaxStored; i++)
                if (off[i] is { Length: > 0 } id && IndexOf(id) < 0 && !Contains(_off, id)) _off.Add(id);
        Version++;
    }

    /// <summary>
    /// Fits the bar to the learned active skills, <paramref name="active"/> in tree order: slots whose skill is not in it empty, and each skill not on the bar goes to the
    /// first empty slot. True when a slot changed (the caller stores the order then). Allocates nothing.
    /// </summary>
    public bool Arrange(IReadOnlyList<string> active)
    {
        var changed = false;
        for (var i = 0; i < _slots.Length; i++)
        {
            if (_slots[i] is not { } id || Contains(active, id)) continue;
            _slots[i] = null;
            changed = true;
        }
        // T-816: a skill kept off that is no longer learned is forgotten there too, so relearning it puts it on the bar as a new skill.
        for (var i = _off.Count - 1; i >= 0; i--)
        {
            if (Contains(active, _off[i])) continue;
            _off.RemoveAt(i);
            changed = true;
        }
        var free = 0;
        for (var a = 0; a < active.Count; a++)
        {
            if (IndexOf(active[a]) >= 0 || Contains(_off, active[a])) continue;
            while (free < _slots.Length && _slots[free] is not null) free++;
            if (free == _slots.Length) break;
            _slots[free] = active[a];
            changed = true;
        }
        if (changed) Version++;
        return changed;
    }

    /// <summary>
    /// Drags the skill on <paramref name="from"/> onto <paramref name="to"/>: the two swap, or the skill moves when <paramref name="to"/> is empty. False (nothing changes)
    /// for an empty <paramref name="from"/>, the same slot, or an index out of range.
    /// </summary>
    public bool Move(int from, int to)
    {
        if (from < 0 || from >= _slots.Length || to < 0 || to >= _slots.Length || from == to || _slots[from] is null) return false;
        (_slots[from], _slots[to]) = (_slots[to], _slots[from]);
        Version++;
        return true;
    }

    /// <summary>
    /// T-816: a skill dragged from the Skills panel and dropped on slot <paramref name="to"/>. <paramref name="active"/> is the learned active skills: anything else
    /// (passive, unlearned, unknown) is refused. On the bar already, it moves there as a drag on the bar does (the two swap). Not on it, it takes the slot and the
    /// skill that was there goes off the bar (kept learned, <see cref="Off"/>). False when nothing changed. A skill is never on two slots.
    /// </summary>
    public bool Place(string skillId, int to, IReadOnlyList<string> active)
    {
        if (to < 0 || to >= _slots.Length || !Contains(active, skillId)) return false;
        var from = IndexOf(skillId);
        if (from >= 0) return Move(from, to);
        var pushed = _slots[to];
        _slots[to] = skillId;
        RemoveOff(skillId);
        if (pushed is not null && !Contains(_off, pushed) && _off.Count < MaxStored) _off.Add(pushed);
        Version++;
        return true;
    }

    /// <summary>
    /// T-816: the skill on <paramref name="slot"/> comes off the bar and stays learned (<see cref="Off"/>). Every other learned skill not on the bar (one waiting for a
    /// free slot, row 562) is kept off too, so none jumps into the slot the player just emptied. False for an empty slot or an index out of range.
    /// </summary>
    public bool TakeOff(int slot, IReadOnlyList<string> active)
    {
        if (slot < 0 || slot >= _slots.Length || _slots[slot] is not { } id) return false;
        _slots[slot] = null;
        if (!Contains(_off, id) && _off.Count < MaxStored) _off.Add(id);
        for (var a = 0; a < active.Count && _off.Count < MaxStored; a++)
            if (IndexOf(active[a]) < 0 && !Contains(_off, active[a])) _off.Add(active[a]);
        Version++;
        return true;
    }

    private void RemoveOff(string id)
    {
        for (var i = _off.Count - 1; i >= 0; i--)
            if (string.Equals(_off[i], id, StringComparison.Ordinal)) _off.RemoveAt(i);
    }

    private static bool Contains(IReadOnlyList<string> list, string id)
    {
        for (var i = 0; i < list.Count; i++)
            if (string.Equals(list[i], id, StringComparison.Ordinal)) return true;
        return false;
    }
}

/// <summary>Where the skill bar's order is kept between sessions (T-815): the device's preferences, per character. Never the server.</summary>
public interface ISkillBarStore
{
    /// <summary>The stored order of <paramref name="character"/>, or null when this device has none.</summary>
    IReadOnlyList<string?>? Load(string character);

    /// <summary>T-816: the skills <paramref name="character"/> keeps off the bar, or null when this device has none.</summary>
    IReadOnlyList<string>? LoadOff(string character);

    /// <summary>Stores the order of <paramref name="character"/> and (T-816) the skills it keeps off the bar.</summary>
    void Save(string character, IReadOnlyList<string?> slots, IReadOnlyList<string> off);
}
