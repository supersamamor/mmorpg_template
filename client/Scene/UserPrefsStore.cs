using System.Collections.Generic;
using Game.Client.Core.Accounts;
using Game.Client.Core.Skills;
using Game.Client.Core.Ui;
using Godot;

namespace Game.Client.Scene;

/// <summary>
/// The player's choices on this device, in the engine's per-user storage (<see cref="UserPreferences"/>). It handles those and nothing else: the one place the
/// client writes a file (a test keeps it that way).
/// </summary>
public static class UserPrefsStore
{
    private const string PlayerPath = "user://preferences.json";
    private const string ScratchPath = "user://preferences.scripted.json";

    private static string Path = PlayerPath;

    /// <summary>
    /// A scripted run keeps its choices in a file of its own, empty at its start (T-710): however it ends, failed or killed half-way, the player's choices and the next
    /// run's are untouched.
    /// </summary>
    public static void UseScratch()
    {
        Path = ScratchPath;
        if (Godot.FileAccess.FileExists(Path)) DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(Path));
    }

    /// <summary>Reads the stored choices; defaults if there are none or they are damaged.</summary>
    public static UserPreferences Load() =>
        Godot.FileAccess.FileExists(Path) ? UserPreferences.Parse(Godot.FileAccess.GetFileAsBytes(Path)) : new UserPreferences();

    /// <summary>Stores the choices. A failure is logged and otherwise ignored: a preference is never worth stopping the game for.</summary>
    public static void Save(UserPreferences preferences)
    {
        using var file = Godot.FileAccess.Open(Path, Godot.FileAccess.ModeFlags.Write);
        if (file is null)
        {
            GD.PrintErr($"[client] cannot store preferences: {Godot.FileAccess.GetOpenError()}");
            return;
        }
        file.StoreBuffer(preferences.ToJson());
    }
}

/// <summary>
/// T-815: each character's skill bar order, in the same preferences file as the other choices. As the HUD and the sound settings do (ADR-002 row 537), a save reads what
/// is stored and writes only this character's order over it, so no copy of the file overwrites another's newer choice.
/// </summary>
public sealed class SkillBarPrefs : ISkillBarStore
{
    /// <inheritdoc />
    public IReadOnlyList<string?>? Load(string character) => UserPrefsStore.Load().SkillBars.TryGetValue(character, out var slots) ? slots : null;

    /// <inheritdoc />
    public IReadOnlyList<string>? LoadOff(string character) => UserPrefsStore.Load().SkillBarsOff.TryGetValue(character, out var off) ? off : null;

    /// <inheritdoc />
    public void Save(string character, IReadOnlyList<string?> slots, IReadOnlyList<string> off)
    {
        var stored = UserPrefsStore.Load();
        var copy = new string?[slots.Count];
        for (var i = 0; i < copy.Length; i++) copy[i] = slots[i];
        stored.SkillBars[character] = copy;
        var kept = new string[off.Count];
        for (var i = 0; i < kept.Length; i++) kept[i] = off[i];
        if (kept.Length > 0) stored.SkillBarsOff[character] = kept;
        else stored.SkillBarsOff.Remove(character);
        UserPrefsStore.Save(stored);
    }
}

/// <summary>
/// T-820: each account's last world, in the same preferences file; like the skill bar's order, a save reads what is stored and writes only this account's world over it.
/// </summary>
public sealed class WorldChoicePrefs : IWorldChoiceStore
{
    /// <inheritdoc />
    public string? Load(string accountKey) => UserPrefsStore.Load().LastWorlds.TryGetValue(accountKey, out var world) ? world : null;

    /// <inheritdoc />
    public void Save(string accountKey, string worldId)
    {
        var stored = UserPrefsStore.Load();
        if (stored.LastWorlds.TryGetValue(accountKey, out var kept) && kept == worldId) return;
        stored.LastWorlds[accountKey] = worldId;
        UserPrefsStore.Save(stored);
    }
}
