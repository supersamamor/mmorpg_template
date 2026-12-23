using System;
using System.Collections.Generic;
using Game.Client.Core.Ui.Kit;

namespace Game.Client.Core.Ui;

/// <summary>
/// A skill slot's state on the HUD (T-1046). Not enough SP and too far are hints from what the client already holds (its own SP, the bundle's cost and range, the
/// positions it has): the press is still sent and the server decides.
/// </summary>
public static class SkillSlotRules
{
    /// <summary>
    /// The state to draw. <paramref name="cost"/> is the SP cost at the learned level; <paramref name="range"/> the skill's range in cells (0 or less: on the
    /// caster, never too far); <paramref name="targetDistance"/> the cells to the current target, or null with no target.
    /// </summary>
    public static SlotState StateOf(bool empty, bool waiting, double cooldownLeft, int sp, int cost, int range, double? targetDistance)
    {
        if (empty) return SlotState.Empty;
        if (waiting) return SlotState.Waiting;
        if (cooldownLeft > 0) return SlotState.Cooldown;
        if (cost > sp) return SlotState.NoSp;
        if (range > 0 && targetDistance is { } distance && distance > range + 0.5) return SlotState.TooFar;
        return SlotState.Ready;
    }

    /// <summary>The words above a slot for a state, or empty: "Too far", "Tap a target".</summary>
    public static string Words(SlotState state) => state switch
    {
        SlotState.TooFar => UiText.SlotTooFar,
        SlotState.Waiting => UiText.SlotTapTarget,
        SlotState.NeedsTarget => UiText.SlotTapTarget,
        _ => string.Empty,
    };

    /// <summary>
    /// The cost badge under a slot: the SP cost ("26"), with the currency cost when it has one ("16 · 22p"), and "SP 26" when the SP is short. Empty when the
    /// skill costs nothing.
    /// </summary>
    public static string CostText(int spCost, long currencyCost, bool shortOfSp, string currencyLetter) => UiText.SlotCost(spCost, currencyCost, shortOfSp, currencyLetter);

    /// <summary>True when the icon is dimmed: a state in which the skill would not go out now.</summary>
    public static bool Dimmed(SlotState state) => state is SlotState.Cooldown or SlotState.NoSp or SlotState.TooFar;

    /// <summary>The step of a cooldown sweep, 0 to <paramref name="steps"/>: the sweep is redrawn only when this number changes.</summary>
    public static int SweepStep(double fraction, int steps = 64) => (int)Math.Ceiling(Math.Max(0, Math.Min(1, fraction)) * steps);

    /// <summary>The distance in cells between two positions on the ground (the larger of the two axes, as ranges are counted on the grid).</summary>
    public static double Cells(double fromX, double fromZ, double toX, double toZ) => Math.Max(Math.Abs(fromX - toX), Math.Abs(fromZ - toZ));
}

/// <summary>How a status is drawn in a status row (T-1046): a buff and a debuff differ by the frame's shape and by a mark, never by colour alone.</summary>
public static class StatusRules
{
    /// <summary>The frame: rounded for a buff, cut corners for a debuff.</summary>
    public static string FrameOf(bool debuff) => debuff ? UiKeys.StatusDebuff : UiKeys.StatusBuff;

    /// <summary>The mark at the frame's corner: an arrow up for a buff, down for a debuff.</summary>
    public static string MarkOf(bool debuff) => debuff ? UiKeys.Glyphs.Down : UiKeys.Glyphs.Up;

    /// <summary>The time under an icon: whole seconds under a minute ("42s"), whole minutes above ("4m"), and "on" for a status held with no timer.</summary>
    public static string TimerText(int secondsLeft) => UiText.StatusTimer(secondsLeft);

    /// <summary>The stacks beside an icon ("×3"), or empty for one.</summary>
    public static string StacksText(int stacks) => stacks > 1 ? UiText.StatusStacks(stacks) : string.Empty;

    /// <summary>How many icons fit a row <paramref name="width"/> wide, each <paramref name="icon"/> wide with <paramref name="gap"/> between; at least one.</summary>
    public static int Fit(double width, double icon, double gap) => Math.Max(1, (int)Math.Floor((width + gap) / Math.Max(1, icon + gap)));
}

/// <summary>
/// The boss frame's rules (T-1046): the wide frame replaces the target frame for a monster the bundle marks as a boss; it shows a stamp for each phase that has
/// begun (the server sends the phase; nothing is shown for a phase to come); and a large cue lands when a phase begins while the player is watching.
/// </summary>
public static class BossFrameRules
{
    /// <summary>How many phase stamps to draw: one per phase from the second on.</summary>
    public static int Stamps(int phase) => Math.Max(0, phase - 1);

    /// <summary>The words of a phase stamp.</summary>
    public static string StampText(int phase) => UiText.BossPhase(phase);

    /// <summary>The percentage beside the name: the share the server sends, rounded, never under 1 while the boss lives.</summary>
    public static string Percent(double fraction) => UiText.Percent(fraction);
}

/// <summary>
/// The phase cue (T-1046): the large stamp that lands at the top centre for a moment when a boss's phase begins. It follows the entity's count of phases begun
/// while watching, so a boss that was already in a later phase when it came into view fires none.
/// </summary>
public sealed class PhaseCue
{
    private long _entity = -1;
    private int _count;
    private double _ends;

    /// <summary>How long the cue shows, in seconds.</summary>
    public const double Seconds = 1.6;

    /// <summary>The phase the cue names.</summary>
    public int Phase { get; private set; }

    /// <summary>
    /// Takes the target's state. True when a cue starts now: the same entity as last time, and its count of phases begun went up. A new target never fires.
    /// </summary>
    public bool Update(long entity, int phase, int beganCount, double now)
    {
        if (entity != _entity)
        {
            _entity = entity;
            _count = beganCount;
            _ends = 0;
            return false;
        }
        if (beganCount == _count) return false;
        var began = beganCount > _count;
        _count = beganCount;
        if (!began) return false;
        Phase = phase;
        _ends = now + Seconds;
        return true;
    }

    /// <summary>How visible the cue is now, 0 to 1: full, then fading over its last third. 0 when none shows.</summary>
    public double Alpha(double now)
    {
        var left = _ends - now;
        if (_ends <= 0 || left <= 0) return 0;
        return Math.Min(1, left / (Seconds / 3));
    }

    /// <summary>Forgets the target (it left).</summary>
    public void Clear()
    {
        _entity = -1;
        _ends = 0;
    }
}

/// <summary>A tile of the Menu sheet (T-1046).</summary>
public enum MenuTile
{
    /// <summary>The bag.</summary>
    Bag,

    /// <summary>The skill panel.</summary>
    Skills,

    /// <summary>The quest log.</summary>
    Quests,

    /// <summary>The party panel.</summary>
    Party,

    /// <summary>The duo panel.</summary>
    Duo,

    /// <summary>The guild panel.</summary>
    Guild,

    /// <summary>The full map.</summary>
    Map,

    /// <summary>Options: sound, the UI size, the corner map.</summary>
    Options,

    /// <summary>The stats panel.</summary>
    Stats,

    /// <summary>The wardrobe.</summary>
    Outfits,

    /// <summary>The dungeon queue.</summary>
    Queue,

    /// <summary>The risk modes.</summary>
    Overtime,

    /// <summary>The guild war.</summary>
    War,

    /// <summary>The chat panel.</summary>
    Chat,
}

/// <summary>The Menu sheet's tiles (T-1046): every panel the HUD's old buttons reached, each with its glyph and word, and a count where something waits.</summary>
public static class MenuTiles
{
    /// <summary>The tiles in the order they are shown.</summary>
    public static readonly IReadOnlyList<MenuTile> All = new[]
    {
        MenuTile.Bag, MenuTile.Skills, MenuTile.Quests, MenuTile.Party, MenuTile.Duo, MenuTile.Guild, MenuTile.Map, MenuTile.Options, MenuTile.Stats, MenuTile.Outfits,
        MenuTile.Queue, MenuTile.Overtime, MenuTile.War, MenuTile.Chat,
    };

    /// <summary>A tile's word.</summary>
    public static string Word(MenuTile tile) => UiText.MenuTileWord(tile);

    /// <summary>A tile's glyph.</summary>
    public static string Glyph(MenuTile tile) => tile switch
    {
        MenuTile.Bag => UiKeys.Glyphs.Bag,
        MenuTile.Skills => UiKeys.Glyphs.Book,
        MenuTile.Quests => UiKeys.Glyphs.Quest,
        MenuTile.Party => UiKeys.Glyphs.Party,
        MenuTile.Duo => UiKeys.Glyphs.Duo,
        MenuTile.Guild => UiKeys.Glyphs.Guild,
        MenuTile.Map => UiKeys.Glyphs.Map,
        MenuTile.Options => UiKeys.Glyphs.Gear,
        MenuTile.Stats => UiKeys.Glyphs.Stats,
        MenuTile.Outfits => UiKeys.Glyphs.Shirt,
        MenuTile.Queue => UiKeys.Glyphs.People,
        MenuTile.Overtime => UiKeys.Glyphs.Fire,
        MenuTile.War => UiKeys.Glyphs.Shield,
        _ => UiKeys.Glyphs.Chat,
    };

    /// <summary>What waits on a tile: unspent skill points on Skills, unspent stat points on Stats, nothing elsewhere.</summary>
    public static int Count(MenuTile tile, int skillPoints, int statPoints) => tile switch
    {
        MenuTile.Skills => Math.Max(0, skillPoints),
        MenuTile.Stats => Math.Max(0, statPoints),
        _ => 0,
    };

    /// <summary>The count on the Menu button itself: everything that waits behind it.</summary>
    public static int Total(int skillPoints, int statPoints) => Math.Max(0, skillPoints) + Math.Max(0, statPoints);

    /// <summary>How many columns the sheet has in a row <paramref name="width"/> wide: as many tiles as fit, at least two, at most <paramref name="wanted"/>.</summary>
    public static int Columns(double width, double tile, double gap, int wanted) => Math.Max(2, Math.Min(wanted, (int)Math.Floor((width + gap) / Math.Max(1, tile + gap))));
}

/// <summary>Where a line of the HUD's message line came from (T-1046).</summary>
public enum MessageSource
{
    /// <summary>Something happened: a pick-up, a level, a quest step, a hit.</summary>
    Event,

    /// <summary>The server refused an intent, or the client could not send one.</summary>
    Refusal,

    /// <summary>Staff's announcement, or the notice that the content changed.</summary>
    Announcement,
}

/// <summary>The message line's rules (T-1046): one line at a time, in the server's words; an announcement has the line while it shows.</summary>
public static class MessageRules
{
    /// <summary>The look of a line by its source: a toast, a refusal (dashed, with a warning sign), or the announcement's band.</summary>
    public static MessageKind KindOf(MessageSource source) => source switch
    {
        MessageSource.Refusal => MessageKind.Refusal,
        MessageSource.Announcement => MessageKind.Announcement,
        _ => MessageKind.Toast,
    };

    /// <summary>
    /// What the message line shows: the announcement while there is one, else the flash, else nothing. <paramref name="text"/> is empty for nothing.
    /// </summary>
    public static MessageKind Pick(string announcement, string flash, MessageKind flashKind, out string text)
    {
        if (announcement.Length > 0)
        {
            text = announcement;
            return MessageKind.Announcement;
        }
        text = flash;
        return flashKind;
    }
}

/// <summary>Something the Attack button may pick (T-1046): what the client holds about an entity in view.</summary>
public readonly struct TargetCandidate
{
    /// <summary>A candidate.</summary>
    public TargetCandidate(long id, double x, double z, bool monster, bool alive, bool onScreen)
    {
        Id = id;
        X = x;
        Z = z;
        Monster = monster;
        Alive = alive;
        OnScreen = onScreen;
    }

    /// <summary>The entity's id.</summary>
    public long Id { get; }

    /// <summary>Where it is on the ground.</summary>
    public double X { get; }

    /// <summary>Where it is on the ground.</summary>
    public double Z { get; }

    /// <summary>It is a monster.</summary>
    public bool Monster { get; }

    /// <summary>It lives.</summary>
    public bool Alive { get; }

    /// <summary>It is on the screen.</summary>
    public bool OnScreen { get; }
}

/// <summary>
/// The Attack button's pick with no target (T-1046): the nearest living monster on the screen, by the positions the client has; of two as near, the lower id. The
/// client only asks: the usual attack intent goes out and the server decides. Players are never picked, in a guild war too.
/// </summary>
public static class NearestTarget
{
    /// <summary>The id to attack, or null when no living monster is in view.</summary>
    public static long? Pick(IReadOnlyList<TargetCandidate> candidates, double ownX, double ownZ)
    {
        long? best = null;
        var bestDistance = double.MaxValue;
        for (var i = 0; i < candidates.Count; i++)
        {
            var c = candidates[i];
            if (!c.Monster || !c.Alive || !c.OnScreen) continue;
            var distance = (c.X - ownX) * (c.X - ownX) + (c.Z - ownZ) * (c.Z - ownZ);
            if (distance < bestDistance - 1e-9 || (Math.Abs(distance - bestDistance) <= 1e-9 && (best is null || c.Id < best.Value)))
            {
                bestDistance = distance;
                best = c.Id;
            }
        }
        return best;
    }
}
