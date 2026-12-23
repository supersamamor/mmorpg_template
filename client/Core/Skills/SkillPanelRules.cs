using System;
using System.Collections.Generic;
using Game.Client.Core.Bundle;
using Game.Client.Core.Ui.Kit;

namespace Game.Client.Core.Skills;

/// <summary>One tag of a skill's node or row: its words and its look (T-1046). The words carry the meaning.</summary>
/// <param name="Text">The words.</param>
/// <param name="Kind">The look.</param>
public readonly record struct SkillTag(string Text, TagKind Kind);

/// <summary>What a skill's node shows for its state (T-1046): tags in words, and for a locked skill a dashed frame, a padlock and a grey icon.</summary>
public sealed class SkillNodeView
{
    /// <summary>The tags, in order.</summary>
    public List<SkillTag> Tags { get; } = new();

    /// <summary>The marks other than tags (<see cref="KitMark"/>): a locked node has a dashed frame, a padlock and a grey icon.</summary>
    public List<KitMark> Marks { get; } = new();

    /// <summary>True for a skill not learned whose requirements are not met.</summary>
    public bool Locked { get; private set; }

    /// <summary>
    /// Fills the view for a row. <paramref name="passive"/> is the bundle's word; <paramref name="canPlace"/> and <paramref name="slot"/> are the book's
    /// (<see cref="SkillBook.CanPlace"/>, <see cref="SkillBook.SlotOf"/>).
    /// </summary>
    public void Fill(SkillRow row, bool passive, bool canPlace, int slot)
    {
        Tags.Clear();
        Marks.Clear();
        Locked = row.Level <= 0 && row.Missing.Count > 0;
        if (Locked)
        {
            Tags.Add(new SkillTag(UiText.SkillLocked, TagKind.Outlined));
            Marks.Add(KitMark.DashedFrame);
            Marks.Add(KitMark.LockGlyph);
            Marks.Add(KitMark.GreyIcon);
        }
        if (passive) Tags.Add(new SkillTag(UiText.Passive, TagKind.Outlined));
        if (row.State == SkillState.Maxed) Tags.Add(new SkillTag(UiText.SkillMax, TagKind.Ok));
        else if (row.State == SkillState.Learnable) Tags.Add(new SkillTag(UiText.SkillCanLearn, TagKind.Sun));
        if (canPlace) Tags.Add(slot >= 0 ? new SkillTag(UiText.OnBarSlot(slot), TagKind.Dark) : new SkillTag(UiText.OffTheBar, TagKind.Outlined));
        if (Tags.Count > 0) Marks.Add(KitMark.StateWords);
    }
}

/// <summary>One row of the detail's "Now / Next" table (T-1046).</summary>
/// <param name="Label">What the row is (SP cost, the currency per use, cooldown).</param>
/// <param name="Now">The value at the learned level, or null when nothing is learned.</param>
/// <param name="Next">The value at the next level, or null at the highest level.</param>
/// <param name="Difference">How Next differs from Now with its sign (<c>+2</c>), or empty when one is absent or they are equal.</param>
/// <param name="Kind">Whether the difference is good for the player: a cost or a cooldown that rises is <see cref="CompareKind.Worse"/>.</param>
/// <param name="Up">True when the number rises: the arrow points up.</param>
public readonly record struct SkillCostRow(string Label, string? Now, string? Next, string Difference, CompareKind Kind, bool Up);

/// <summary>
/// The detail's "Now · Lv x / Next · Lv x+1" table (T-1046): what a use costs at the learned level and at the next, from the display bundle's per-level lists
/// (base values, without the caster's modifiers). A row whose data the bundle does not state at either level is left out. At level 0 there is no "Now"; at the
/// highest level no "Next". Display only: the server charges what it computes.
/// </summary>
public static class SkillCostTable
{
    /// <summary>True when the table has a "Now" column.</summary>
    public static bool HasNow(int level) => level > 0;

    /// <summary>True when the table has a "Next" column.</summary>
    public static bool HasNext(int level, int max) => level < max;

    /// <summary>Fills <paramref name="into"/> (cleared first) for <paramref name="skill"/> at <paramref name="level"/> of <paramref name="max"/>.</summary>
    public static void Fill(SkillDisplay skill, int level, int max, string currencyName, List<SkillCostRow> into)
    {
        into.Clear();
        if (skill.Passive) return;
        var now = HasNow(level);
        var next = HasNext(level, max);
        Add(into, UiText.SkillSpCost, now ? skill.SpCostAt(level) : (long?)null, next ? skill.SpCostAt(level + 1) : (long?)null, false);
        Add(into, UiText.SkillCurrencyPerUse(currencyName), now ? skill.CurrencyCostAt(level) : (long?)null, next ? skill.CurrencyCostAt(level + 1) : (long?)null, false);
        Add(into, UiText.SkillCooldown, now ? skill.CooldownMsAt(level) : (long?)null, next ? skill.CooldownMsAt(level + 1) : (long?)null, true);
    }

    private static void Add(List<SkillCostRow> into, string label, long? now, long? next, bool time)
    {
        if ((now ?? 0) <= 0 && (next ?? 0) <= 0) return;   // the bundle states none: the row is left out
        string Value(long v) => time ? UiText.Seconds(v) : UiText.Grouped(v);
        var delta = now is { } a && next is { } b ? b - a : 0;
        var difference = delta == 0 ? string.Empty : time ? UiText.SkillDiffSeconds(delta) : UiText.SkillDiff(delta);
        var kind = delta == 0 ? CompareKind.Same : delta > 0 ? CompareKind.Worse : CompareKind.Better;
        into.Add(new SkillCostRow(label, now is { } n ? Value(n) : null, next is { } x ? Value(x) : null, difference, kind, delta > 0));
    }

    /// <summary>The Target line: whom the skill is used on, from how many cells, and its cast time at the level shown; empty for a passive skill.</summary>
    public static string TargetLine(SkillDisplay skill, int level)
    {
        if (skill.Passive) return string.Empty;
        var cast = skill.CastTimeMsAt(Math.Max(1, level)) ?? 0;
        return UiText.SkillTargetLine(UiText.SkillTargetKind(skill.Ground, skill.OnSelf, skill.Friendly), skill.OnSelf ? 0 : skill.Range, cast);
    }
}

/// <summary>What the Learn button shows (T-1046).</summary>
/// <param name="Visible">False at the highest level: there is nothing to learn.</param>
/// <param name="Off">True when a press would be refused: the button is dashed and takes no touch.</param>
/// <param name="Words">The button's words: what a press does, or what to do instead.</param>
/// <param name="Reason">Why it is off, in a sentence; empty while it is on.</param>
public readonly record struct SkillLearnView(bool Visible, bool Off, string Words, string Reason);

/// <summary>
/// The Learn button's state and words (T-1046) from what the client knows: the row, the unspent points and the bundle's names. A hint only: the press sends
/// <c>learn_skill</c> and the server decides.
/// </summary>
public static class SkillLearnRules
{
    /// <summary>The button for <paramref name="row"/> with <paramref name="points"/> unspent; <paramref name="nameOf"/> gives a skill's display name; <paramref name="shortWords"/> where there is little room.</summary>
    public static SkillLearnView For(SkillRow row, int points, Func<string, string> nameOf, bool shortWords = false)
    {
        if (row.Level >= row.Max) return new SkillLearnView(false, true, string.Empty, string.Empty);
        var next = row.Level + 1;
        if (row.Missing.Count > 0)
        {
            var need = row.Missing[0];
            // The requirement lines above the button say what is missing; the button names what to do instead.
            return new SkillLearnView(true, true, UiText.LearnFirst(nameOf(need.SkillId)), string.Empty);
        }
        if (points <= 0) return new SkillLearnView(true, true, UiText.LearnNeedsPoint(next), UiText.NoSkillPoints);
        return new SkillLearnView(true, false, shortWords ? UiText.LearnShort(next) : UiText.LearnUses(next, points), string.Empty);
    }
}

/// <summary>
/// "Put on bar" without a drag (T-1046): a tap on the button arms it for the selected skill, a tap on a slot then places the skill there, and a second tap on the
/// button gives up. Only a learned active skill can be armed. <see cref="Version"/> moves on every change, so the panel redraws only then. It decides nothing:
/// the placing is the bar's own rule (<see cref="SkillBook.PlaceOnBar"/>).
/// </summary>
public sealed class BarPlacement
{
    /// <summary>The skill waiting for a slot, or null.</summary>
    public string? Skill { get; private set; }

    /// <summary>True while a tap on a slot would place <see cref="Skill"/>.</summary>
    public bool Armed => Skill is not null;

    /// <summary>Counts changes.</summary>
    public int Version { get; private set; }

    /// <summary>A tap on the button: arms it for <paramref name="skillId"/> when it may be placed, or gives up when it was armed. True when armed now.</summary>
    public bool Toggle(string? skillId, bool canPlace)
    {
        if (Armed)
        {
            Clear();
            return false;
        }
        if (skillId is null || !canPlace) return false;
        Skill = skillId;
        Version++;
        return true;
    }

    /// <summary>A tap on a slot: the skill to place there, or null when nothing waits. The wait ends either way.</summary>
    public string? Take()
    {
        var skill = Skill;
        Clear();
        return skill;
    }

    /// <summary>Gives up (another skill was selected, the panel closed, the skill can no longer be placed).</summary>
    public void Clear()
    {
        if (Skill is null) return;
        Skill = null;
        Version++;
    }

    /// <summary>The selection or the book changed: a wait for a skill that is no longer the selected one, or can no longer be placed, ends.</summary>
    public void Sync(string? selected, bool canPlace)
    {
        if (Skill is not null && (Skill != selected || !canPlace)) Clear();
    }
}
