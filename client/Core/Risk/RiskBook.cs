using System;
using System.Collections.Generic;
using Game.Shared.Protocol;

namespace Game.Client.Core.Risk;

/// <summary>
/// The risk mode and its pouch as the client holds them (T-1023): what the server last said (<c>risk</c>), in memory only and emptied at every login. The client
/// decides nothing: whether a switch is taken, what goes to the pouch, when it is banked and when it is lost are the server's. Pure; the HUD redraws when
/// <see cref="Version"/> moves.
/// </summary>
public sealed class RiskBook
{
    private static readonly IReadOnlyList<RiskModeRecord> NoModes = Array.Empty<RiskModeRecord>();
    private static readonly IReadOnlyList<RiskPouchRecord> NoPouch = Array.Empty<RiskPouchRecord>();
    private double _readyAt;

    /// <summary>Moves on every change.</summary>
    public int Version { get; private set; }

    /// <summary>The modes the game has; empty until the server has said, and in a game without any.</summary>
    public IReadOnlyList<RiskModeRecord> Modes { get; private set; } = NoModes;

    /// <summary>The mode that is on, or null.</summary>
    public RiskModeRecord? On { get; private set; }

    /// <summary>How many different items the pouch holds.</summary>
    public int PouchSlots { get; private set; }

    /// <summary>What is in the pouch.</summary>
    public IReadOnlyList<RiskPouchRecord> Pouch { get; private set; } = NoPouch;

    /// <summary>The last notice the server gave with a message (a "Risk notices" term), or null.</summary>
    public string? Notice { get; private set; }

    /// <summary>The mode whose pouch name and texts the panel shows: the one that is on, else the first.</summary>
    public RiskModeRecord? Shown => On ?? (Modes.Count > 0 ? Modes[0] : null);

    /// <summary>Seconds until the server takes the next switch, by its count and the client's clock since; 0 when it takes one now.</summary>
    public double CooldownLeft(double wallNow) => Math.Max(0, _readyAt - wallNow);

    /// <summary>The state as it stands (replaces what was there).</summary>
    public void Apply(RiskMessage risk, double wallNow)
    {
        if (risk == null) throw new ArgumentNullException(nameof(risk));
        Modes = risk.Modes;
        On = null;
        for (var i = 0; i < risk.Modes.Count; i++)
            if (risk.Modes[i].Id == risk.On) On = risk.Modes[i];
        PouchSlots = risk.PouchSlots;
        Pouch = risk.Pouch;
        Notice = risk.Notice;
        _readyAt = wallNow + risk.CooldownMs / 1000.0;
        Version++;
    }

    /// <summary>Forgets everything (a new login, back on the login screen).</summary>
    public void Clear()
    {
        Modes = NoModes;
        On = null;
        PouchSlots = 0;
        Pouch = NoPouch;
        Notice = null;
        _readyAt = 0;
        Version++;
    }
}
