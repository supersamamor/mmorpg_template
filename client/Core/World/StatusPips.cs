using System;
using System.Collections.Generic;

namespace Game.Client.Core.World;

/// <summary>The kinds of status pip over a head (T-1092 batch c, D-1091 status rule 4), in the order they are drawn. Told apart by shape as well as colour.</summary>
public enum PipKind
{
    /// <summary>A diamond: something stops the character acting (a status whose theme look is of the control family).</summary>
    Control = 0,

    /// <summary>A triangle pointing down: a debuff.</summary>
    Debuff = 1,

    /// <summary>A triangle pointing up: a buff.</summary>
    Buff = 2,
}

/// <summary>
/// T-1092 batch c (D-1091 status rule 4): the pips over every other character's head that replace T-501's single dot: one per kind of status it has, control, then
/// debuff, then buff; a kind whose status stacks (Thermal Buildup, New Ticket) shows one pip per stack, up to <see cref="MaxStackPips"/>. At most
/// <see cref="MaxPips"/> in all, every kind it has keeping at least one. Full icons stay in the HUD (rule 5). Display only. Pure, no allocation.
/// </summary>
public static class StatusPips
{
    /// <summary>The most pips one kind shows (its most stacked status's stacks).</summary>
    public const int MaxStackPips = 5;

    /// <summary>The most pips over one head.</summary>
    public const int MaxPips = 7;

    /// <summary>
    /// Writes the pips of <paramref name="statuses"/> into <paramref name="into"/> (at least <see cref="MaxPips"/> long), in drawing order, and returns how many.
    /// <paramref name="isControl"/> says whether a status's look is a control (theme data, never a status id in code).
    /// </summary>
    public static int Of(IReadOnlyList<ShownStatus> statuses, Func<string, bool>? isControl, PipKind[] into)
    {
        int control = 0, debuff = 0, buff = 0;
        for (var i = 0; i < statuses.Count; i++)
        {
            var status = statuses[i];
            var stacks = Math.Max(1, Math.Min(MaxStackPips, status.Stacks));
            if (isControl?.Invoke(status.Id) == true) control = Math.Max(control, stacks);
            else if (status.Debuff) debuff = Math.Max(debuff, stacks);
            else buff = Math.Max(buff, stacks);
        }
        // Too many: the largest kind gives one up until they fit (a kind is never dropped).
        while (control + debuff + buff > MaxPips)
        {
            if (debuff >= control && debuff >= buff) debuff--;
            else if (buff >= control) buff--;
            else control--;
        }
        var count = 0;
        for (var i = 0; i < control; i++) into[count++] = PipKind.Control;
        for (var i = 0; i < debuff; i++) into[count++] = PipKind.Debuff;
        for (var i = 0; i < buff; i++) into[count++] = PipKind.Buff;
        return count;
    }
}
