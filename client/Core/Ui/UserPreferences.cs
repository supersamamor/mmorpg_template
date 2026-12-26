using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using Game.Client.Core.Audio;

namespace Game.Client.Core.Ui;

/// <summary>
/// What the player chooses on this device (T-211, T-305): kept in the engine's per-user storage, never in <c>client_settings.json</c> (which ships with the build)
/// and never on the server. The UI scale, the sound volumes per bus with the mute switch, whether the corner minimap shows (T-812), and each character's skill bar
/// order (T-815), and each account's last world (T-820), and Reduced effects (T-1092).
/// </summary>
public sealed class UserPreferences
{
    /// <summary>The chosen UI scale; 0 means the player has not chosen and the configured default applies.</summary>
    public double UiScale { get; set; }

    /// <summary>The player muted all sound.</summary>
    public bool Muted { get; set; }

    /// <summary>T-812: the corner minimap shows (the default); off, the full map is still the chat panel's Map button.</summary>
    public bool Minimap { get; set; } = true;

    /// <summary>
    /// T-1092 batch c (D-1091 choice 7): the player chose "Reduced effects" in Options: others' lasting looks and the zones' accents do not play. Off by default. A look
    /// on this device only: it changes nothing the server decides.
    /// </summary>
    public bool ReducedEffects { get; set; }

    /// <summary>T-1064: the player turned the floating stick on (true) or off (false); null: not chosen, <c>joystick_enabled</c> applies.</summary>
    public bool? Joystick { get; set; }

    /// <summary>T-1064: the player put the stick on the right and the skill arc on the left (true) or kept them as drawn (false); null: <c>joystick_swap_sides</c> applies.</summary>
    public bool? StickRight { get; set; }

    /// <summary>T-1064: the stick shows: the player's choice, else the build's default.</summary>
    public bool EffectiveJoystick(ClientConfig config) => Joystick ?? config.JoystickEnabled;

    /// <summary>T-1064: the HUD is mirrored (the stick on the right): the player's choice, else the build's default.</summary>
    public bool EffectiveStickRight(ClientConfig config) => StickRight ?? config.JoystickSwapSides;

    /// <summary>
    /// T-815: the skill bar order of each character played on this device, by <c>ClientSession.SkillBarKey</c>: a skill id per slot, null for an empty one. Kept
    /// as written: a skill that is no longer learned is emptied when the bar is fitted to the server's list, not here.
    /// </summary>
    public Dictionary<string, string?[]> SkillBars { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// T-816: the learned skills each character keeps off its skill bar (taken off by the player, or pushed off by a skill from the Skills panel), by the same key as
    /// <see cref="SkillBars"/>. Without an entry nothing is kept off, so an older file reads as before. A skill no longer learned is forgotten when the bar is fitted.
    /// </summary>
    public Dictionary<string, string[]> SkillBarsOff { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// T-820: the world last played by each account on this device, by <see cref="Accounts.AccountFlow.AccountKey"/> (a hash: the file names no account); the server select
    /// chooses it by default. A world id that is not one is left out when read.
    /// </summary>
    public Dictionary<string, string> LastWorlds { get; } = new(StringComparer.Ordinal);

    /// <summary>The volumes the player chose per bus (0–1), in the order of <see cref="BusMixer.Buses"/>; the mixer's defaults where none was chosen.</summary>
    public double[] Volumes { get; } = DefaultVolumes();

    /// <summary>The UI scale to use: the stored choice, else the default, clamped to the configured range.</summary>
    public double EffectiveUiScale(ClientConfig config) =>
        Ui.UiScale.Clamp(UiScale > 0 ? UiScale : config.UiScaleDefault, config.UiScaleMin, config.UiScaleMax, config.UiScaleDefault);

    /// <summary>Copies the sound choices into a mixer.</summary>
    public void ApplyTo(BusMixer mixer)
    {
        mixer.Muted = Muted;
        for (var i = 0; i < BusMixer.Buses.Length; i++) mixer.SetVolume(BusMixer.Buses[i], Volumes[i]);
    }

    /// <summary>Takes the sound choices from a mixer.</summary>
    public void TakeFrom(BusMixer mixer)
    {
        Muted = mixer.Muted;
        for (var i = 0; i < BusMixer.Buses.Length; i++) Volumes[i] = mixer.Volume(BusMixer.Buses[i]);
    }

    /// <summary>Reads a preferences document. A missing, empty or damaged document gives the defaults; this never throws.</summary>
    public static UserPreferences Parse(ReadOnlySpan<byte> utf8)
    {
        var result = new UserPreferences();
        try
        {
            var reader = new Utf8JsonReader(utf8, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return result;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var key = reader.GetString() ?? string.Empty;
                reader.Read();
                if (key == "skill_bars" && reader.TokenType == JsonTokenType.StartObject)
                {
                    ReadSkillBars(ref reader, result.SkillBars);
                    continue;
                }
                if (key == "skill_bars_off" && reader.TokenType == JsonTokenType.StartObject)
                {
                    var off = new Dictionary<string, string?[]>(StringComparer.Ordinal);
                    ReadSkillBars(ref reader, off);
                    foreach (var pair in off)
                    {
                        var ids = new List<string>();
                        foreach (var id in pair.Value)
                            if (id is not null) ids.Add(id);
                        result.SkillBarsOff[pair.Key] = ids.ToArray();
                    }
                    continue;
                }
                if (key == "last_worlds" && reader.TokenType == JsonTokenType.StartObject)
                {
                    while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                    {
                        var account = reader.GetString() ?? string.Empty;
                        reader.Read();
                        if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray) reader.Skip();
                        else if (reader.TokenType == JsonTokenType.String && reader.GetString() is { } world && account.Length > 0 && Game.Shared.Vocabulary.WorldIds.IsValid(world))
                            result.LastWorlds[account] = world;
                    }
                    continue;
                }
                if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
                {
                    reader.Skip();
                    continue;
                }
                if (key == "sound_muted" && reader.TokenType is JsonTokenType.True or JsonTokenType.False)
                {
                    result.Muted = reader.TokenType == JsonTokenType.True;
                    continue;
                }
                if (key == "minimap" && reader.TokenType is JsonTokenType.True or JsonTokenType.False)
                {
                    result.Minimap = reader.TokenType == JsonTokenType.True;
                    continue;
                }
                if (key == "reduced_effects" && reader.TokenType is JsonTokenType.True or JsonTokenType.False)
                {
                    result.ReducedEffects = reader.TokenType == JsonTokenType.True;
                    continue;
                }
                if (key == "joystick" && reader.TokenType is JsonTokenType.True or JsonTokenType.False)
                {
                    result.Joystick = reader.TokenType == JsonTokenType.True;
                    continue;
                }
                if (key == "stick_right" && reader.TokenType is JsonTokenType.True or JsonTokenType.False)
                {
                    result.StickRight = reader.TokenType == JsonTokenType.True;
                    continue;
                }
                if (reader.TokenType != JsonTokenType.Number || !reader.TryGetDouble(out var number) || double.IsNaN(number) || double.IsInfinity(number)) continue;
                if (key == "ui_scale") result.UiScale = number;
                else if (key.StartsWith("volume_", StringComparison.Ordinal) && BusMixer.IndexOf(key.Substring(7)) is var bus and >= 0)
                    result.Volumes[bus] = Math.Max(0, Math.Min(1, number));
            }
        }
        catch (JsonException)
        {
            return new UserPreferences();
        }
        return result;
    }

    /// <summary>The preferences as a JSON document.</summary>
    public byte[] ToJson()
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("ui_scale", Math.Round(UiScale, 3));
            writer.WriteBoolean("sound_muted", Muted);
            writer.WriteBoolean("minimap", Minimap);
            if (ReducedEffects) writer.WriteBoolean("reduced_effects", true);
            if (Joystick is { } joystick) writer.WriteBoolean("joystick", joystick);
            if (StickRight is { } right) writer.WriteBoolean("stick_right", right);
            for (var i = 0; i < BusMixer.Buses.Length; i++) writer.WriteNumber("volume_" + BusMixer.Buses[i], Math.Round(Volumes[i], 3));
            if (SkillBars.Count > 0)
            {
                writer.WriteStartObject("skill_bars");
                var keys = new List<string>(SkillBars.Keys);
                keys.Sort(StringComparer.Ordinal);
                foreach (var character in keys)
                {
                    writer.WriteStartArray(character);
                    foreach (var skill in SkillBars[character])
                        if (skill is null) writer.WriteNullValue();
                        else writer.WriteStringValue(skill);
                    writer.WriteEndArray();
                }
                writer.WriteEndObject();
            }
            if (LastWorlds.Count > 0)
            {
                writer.WriteStartObject("last_worlds");
                var accounts = new List<string>(LastWorlds.Keys);
                accounts.Sort(StringComparer.Ordinal);
                foreach (var account in accounts) writer.WriteString(account, LastWorlds[account]);
                writer.WriteEndObject();
            }
            if (SkillBarsOff.Count > 0)
            {
                writer.WriteStartObject("skill_bars_off");
                var keys = new List<string>(SkillBarsOff.Keys);
                keys.Sort(StringComparer.Ordinal);
                foreach (var character in keys)
                {
                    writer.WriteStartArray(character);
                    foreach (var skill in SkillBarsOff[character]) writer.WriteStringValue(skill);
                    writer.WriteEndArray();
                }
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
        }
        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>
    /// Reads <c>"skill_bars": { "character": [skill id or null, ...] }</c>, the reader on the object's start. A character whose value is not a list is left out; an entry
    /// that is not a string is an empty slot; a list is cut at <see cref="Skills.SkillBarLayout.MaxStored"/>.
    /// </summary>
    private static void ReadSkillBars(ref Utf8JsonReader reader, Dictionary<string, string?[]> bars)
    {
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var character = reader.GetString() ?? string.Empty;
            reader.Read();
            if (reader.TokenType != JsonTokenType.StartArray)
            {
                reader.Skip();
                continue;
            }
            var slots = new List<string?>();
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                string? skill = null;
                if (reader.TokenType == JsonTokenType.String) skill = reader.GetString();
                else reader.Skip();
                if (slots.Count < Skills.SkillBarLayout.MaxStored) slots.Add(skill is { Length: > 0 } ? skill : null);
            }
            if (character.Length > 0) bars[character] = slots.ToArray();
        }
    }

    /// <inheritdoc />
    public override string ToString() => "ui_scale=" + UiScale.ToString("R", CultureInfo.InvariantCulture);

    private static double[] DefaultVolumes()
    {
        var mixer = new BusMixer();
        var volumes = new double[BusMixer.Buses.Length];
        for (var i = 0; i < volumes.Length; i++) volumes[i] = mixer.Volume(BusMixer.Buses[i]);
        return volumes;
    }
}
