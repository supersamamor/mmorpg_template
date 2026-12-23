using System.Collections.Generic;

namespace Game.Client.Core.Ui.Kit;

/// <summary>
/// Every UI asset key the kit draws (T-1046, hard rule 3: code holds keys, never file paths). The game's theme <c>themes/office</c> maps each to a region of its UI
/// atlas; a theme without a key gets a flat box in the token colours. The list is here in one place so a test can check that each resolves and a typo fails.
/// </summary>
public static class UiKeys
{
    /// <summary>The paper panel frame: plum outline, hard offset shadow.</summary>
    public const string PanelFrame = "ui.panel.frame";

    /// <summary>The manila title bar.</summary>
    public const string PanelTitle = "ui.panel.title";

    /// <summary>The binder clip over the title bar.</summary>
    public const string PanelClip = "ui.panel.clip";

    /// <summary>The chosen folder tab.</summary>
    public const string TabOn = "ui.tab.on";

    /// <summary>A folder tab that is not chosen.</summary>
    public const string TabOff = "ui.tab.off";

    /// <summary>The primary button's face.</summary>
    public const string ButtonPrimary = "ui.button.primary";

    /// <summary>The secondary button's face.</summary>
    public const string ButtonSecondary = "ui.button.secondary";

    /// <summary>The danger button's face.</summary>
    public const string ButtonDanger = "ui.button.danger";

    /// <summary>The face of a button that is off: dashed.</summary>
    public const string ButtonOff = "ui.button.off";

    /// <summary>The hard shadow under a button; a pressed button moves down onto it.</summary>
    public const string ButtonShadow = "ui.button.shadow";

    /// <summary>The focus ring around a button or a field.</summary>
    public const string ButtonFocus = "ui.button.focus";

    /// <summary>A content well.</summary>
    public const string Well = "ui.well";

    /// <summary>A text field and the stepper's value box.</summary>
    public const string Field = "ui.field";

    /// <summary>An item cell.</summary>
    public const string CellNormal = "ui.cell.normal";

    /// <summary>An empty item cell: dashed.</summary>
    public const string CellEmpty = "ui.cell.empty";

    /// <summary>The selection ring around a cell or a row.</summary>
    public const string CellRing = "ui.cell.ring";

    /// <summary>The tick on a selected cell.</summary>
    public const string CellTick = "ui.cell.tick";

    /// <summary>A list row.</summary>
    public const string RowNormal = "ui.row.normal";

    /// <summary>A locked list row: dashed.</summary>
    public const string RowLocked = "ui.row.locked";

    /// <summary>A HUD chip.</summary>
    public const string ChipSolid = "ui.chip.solid";

    /// <summary>A HUD chip with a dashed outline.</summary>
    public const string ChipDashed = "ui.chip.dashed";

    /// <summary>The sticky note of the quest tracker.</summary>
    public const string Note = "ui.note";

    /// <summary>The tape on the sticky note.</summary>
    public const string NoteTape = "ui.note.tape";

    /// <summary>The ID card's frame with its clip.</summary>
    public const string IdCardFrame = "ui.idcard.frame";

    /// <summary>The portrait's mask: the shape the still is cut to.</summary>
    public const string PortraitMask = "ui.portrait.mask";

    /// <summary>The outline over the portrait.</summary>
    public const string PortraitFrame = "ui.portrait.frame";

    /// <summary>The dark track of every bar.</summary>
    public const string BarTrack = "ui.bar.track";

    /// <summary>The HP fill.</summary>
    public const string BarHp = "ui.bar.hp";

    /// <summary>The SP fill: striped.</summary>
    public const string BarSp = "ui.bar.sp";

    /// <summary>The EXP fill.</summary>
    public const string BarExp = "ui.bar.exp";

    /// <summary>The weight fill.</summary>
    public const string BarWeight = "ui.bar.weight";

    /// <summary>The weight fill while heavy: striped.</summary>
    public const string BarHeavy = "ui.bar.heavy";

    /// <summary>The KPI fill (its ticks are drawn in code).</summary>
    public const string BarKpi = "ui.bar.kpi";

    /// <summary>The cast fill.</summary>
    public const string BarCast = "ui.bar.cast";

    /// <summary>The boss HP fill.</summary>
    public const string BarBoss = "ui.bar.boss";

    /// <summary>A skill slot's ring.</summary>
    public const string SlotRing = "ui.slot.ring";

    /// <summary>The shape of a skill slot's cooldown sweep.</summary>
    public const string SlotMask = "ui.slot.mask";

    /// <summary>The Attack button.</summary>
    public const string AttackUp = "ui.attack.up";

    /// <summary>The Attack button, pressed.</summary>
    public const string AttackPressed = "ui.attack.pressed";

    /// <summary>A buff's frame: rounded.</summary>
    public const string StatusBuff = "ui.status.buff";

    /// <summary>A debuff's frame: cut corners.</summary>
    public const string StatusDebuff = "ui.status.debuff";

    /// <summary>A stamp's frame, white: tinted in code.</summary>
    public const string Stamp = "ui.stamp";

    /// <summary>A toast: solid outline.</summary>
    public const string ToastSolid = "ui.toast.solid";

    /// <summary>A refusal: dashed outline.</summary>
    public const string ToastDashed = "ui.toast.dashed";

    /// <summary>An announcement: a navy band.</summary>
    public const string ToastBand = "ui.toast.band";

    /// <summary>The corner map's frame.</summary>
    public const string MinimapFrame = "ui.minimap.frame";

    /// <summary>A tag's pill, white: tinted in code.</summary>
    public const string TagPill = "ui.tag";

    /// <summary>An outlined tag, white: tinted in code.</summary>
    public const string TagOutline = "ui.tag.outline";

    /// <summary>A count dot, white: tinted in code.</summary>
    public const string Dot = "ui.dot";

    /// <summary>A warning line: dashed.</summary>
    public const string WarnLine = "ui.warn";

    /// <summary>A pip that is on.</summary>
    public const string PipOn = "ui.pip.on";

    /// <summary>A pip that is off.</summary>
    public const string PipOff = "ui.pip.off";

    /// <summary>A scroll bar's grabber.</summary>
    public const string ScrollGrabber = "ui.scroll.grabber";

    /// <summary>The optional UI font (regular weight). No file ships yet: the engine's font is used while a theme has no entry.</summary>
    public const string FontRegular = "font.ui.regular";

    /// <summary>The optional UI font (bold weight).</summary>
    public const string FontBold = "font.ui.bold";

    /// <summary>The prefix of every one-colour UI glyph.</summary>
    public const string GlyphPrefix = "ui.glyph.";

    /// <summary>The names of the one-colour UI glyphs (white on clear, tinted in code): <c>ui.glyph.&lt;name&gt;</c>.</summary>
    public static readonly IReadOnlyList<string> GlyphNames = new[]
    {
        "bag", "book", "quest", "party", "duo", "guild", "gear", "door", "chat", "menu", "weight", "lock", "notrade", "clock", "hit", "x", "plus", "minus", "check",
        "up", "down", "left", "right", "star", "shirt", "stats", "map", "shield", "heal", "crown", "info", "warn", "target", "store", "drag", "fire", "skull", "trash",
        "people", "coin",
    };

    /// <summary>The key of a glyph by its name (<see cref="Glyphs"/> has a constant for each).</summary>
    public static string Glyph(string name) => GlyphPrefix + name;

    /// <summary>The nine-patch frames and sprites, without the glyphs.</summary>
    public static readonly IReadOnlyList<string> Frames = new[]
    {
        PanelFrame, PanelTitle, PanelClip, TabOn, TabOff, ButtonPrimary, ButtonSecondary, ButtonDanger, ButtonOff, ButtonShadow, ButtonFocus, Well, Field, CellNormal,
        CellEmpty, CellRing, CellTick, RowNormal, RowLocked, ChipSolid, ChipDashed, Note, NoteTape, IdCardFrame, PortraitMask, PortraitFrame, BarTrack, BarHp, BarSp,
        BarExp, BarWeight, BarHeavy, BarKpi, BarCast, BarBoss, SlotRing, SlotMask, AttackUp, AttackPressed, StatusBuff, StatusDebuff, Stamp, ToastSolid, ToastDashed,
        ToastBand, MinimapFrame, TagPill, TagOutline, Dot, WarnLine, PipOn, PipOff, ScrollGrabber,
    };

    /// <summary>Every <c>ui.*</c> key the kit uses: the frames, then the glyphs. The optional font keys are not in it.</summary>
    public static readonly IReadOnlyList<string> All = Build();

    private static IReadOnlyList<string> Build()
    {
        var all = new List<string>(Frames);
        foreach (var name in GlyphNames) all.Add(Glyph(name));
        return all;
    }

    /// <summary>The glyph keys by name, so a call site reads <c>UiKeys.Glyphs.Bag</c>.</summary>
    public static class Glyphs
    {
        /// <summary>The bag.</summary>
        public const string Bag = "ui.glyph.bag";
        /// <summary>The skill book.</summary>
        public const string Book = "ui.glyph.book";
        /// <summary>The quest sheet.</summary>
        public const string Quest = "ui.glyph.quest";
        /// <summary>Two people: a party.</summary>
        public const string Party = "ui.glyph.party";
        /// <summary>Two rings: a duo.</summary>
        public const string Duo = "ui.glyph.duo";
        /// <summary>A flag: a guild.</summary>
        public const string Guild = "ui.glyph.guild";
        /// <summary>A gear: options.</summary>
        public const string Gear = "ui.glyph.gear";
        /// <summary>A door: log out.</summary>
        public const string Door = "ui.glyph.door";
        /// <summary>A speech bubble: chat.</summary>
        public const string Chat = "ui.glyph.chat";
        /// <summary>Four squares: the menu.</summary>
        public const string Menu = "ui.glyph.menu";
        /// <summary>A weight.</summary>
        public const string Weight = "ui.glyph.weight";
        /// <summary>A padlock: locked.</summary>
        public const string Lock = "ui.glyph.lock";
        /// <summary>Crossed arrows: cannot be traded.</summary>
        public const string NoTrade = "ui.glyph.notrade";
        /// <summary>A clock: time left.</summary>
        public const string Clock = "ui.glyph.clock";
        /// <summary>A burst: attack.</summary>
        public const string Hit = "ui.glyph.hit";
        /// <summary>A cross: close.</summary>
        public const string X = "ui.glyph.x";
        /// <summary>Plus.</summary>
        public const string Plus = "ui.glyph.plus";
        /// <summary>Minus.</summary>
        public const string Minus = "ui.glyph.minus";
        /// <summary>A tick.</summary>
        public const string Check = "ui.glyph.check";
        /// <summary>An arrow up: more, a buff.</summary>
        public const string Up = "ui.glyph.up";
        /// <summary>An arrow down: less, a debuff.</summary>
        public const string Down = "ui.glyph.down";
        /// <summary>An arrow left.</summary>
        public const string Left = "ui.glyph.left";
        /// <summary>An arrow right.</summary>
        public const string Right = "ui.glyph.right";
        /// <summary>A star.</summary>
        public const string Star = "ui.glyph.star";
        /// <summary>A shirt: the wardrobe.</summary>
        public const string Shirt = "ui.glyph.shirt";
        /// <summary>Bars: stats.</summary>
        public const string Stats = "ui.glyph.stats";
        /// <summary>A folded map.</summary>
        public const string Map = "ui.glyph.map";
        /// <summary>A shield.</summary>
        public const string Shield = "ui.glyph.shield";
        /// <summary>A plaster: healing.</summary>
        public const string Heal = "ui.glyph.heal";
        /// <summary>A crown: the leader.</summary>
        public const string Crown = "ui.glyph.crown";
        /// <summary>An "i" in a circle.</summary>
        public const string Info = "ui.glyph.info";
        /// <summary>A warning triangle.</summary>
        public const string Warn = "ui.glyph.warn";
        /// <summary>A target ring.</summary>
        public const string Target = "ui.glyph.target";
        /// <summary>A box: storage, a shop.</summary>
        public const string Store = "ui.glyph.store";
        /// <summary>Six dots: a drag handle.</summary>
        public const string Drag = "ui.glyph.drag";
        /// <summary>A flame.</summary>
        public const string Fire = "ui.glyph.fire";
        /// <summary>A skull.</summary>
        public const string Skull = "ui.glyph.skull";
        /// <summary>A bin: drop, delete.</summary>
        public const string Trash = "ui.glyph.trash";
        /// <summary>One person.</summary>
        public const string People = "ui.glyph.people";
        /// <summary>A coin: money.</summary>
        public const string Coin = "ui.glyph.coin";
    }
}
