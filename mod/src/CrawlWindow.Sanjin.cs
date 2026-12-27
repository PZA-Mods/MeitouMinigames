// PZA's Cat Crawlers for Meitou: Sanjin (three battle lines) table window. Author: PZA. Licence: GPLv3 or later.
// Implements Option B: Compact Tavern Slab (user pick, 2026-12-02, docs/mockups/sanjin-board-B.png):
//   - Left command rail: Opponent & Player leaders, totals, 2 round gems, Weather box, Leader ability & PASS buttons.
//   - Wide 6-row battlefield: 3 enemy lines (Siege/Ranged/Melee), brass divider, 3 player lines (Melee/Ranged/Siege),
//     each with live row total, Horn indicator/picker, row icon, and real Style A card faces with live strength overlays.
//   - Bottom hand tray: up to 11 clickable hand cards + Discard & Deck piles on the far right.
//   - Floating card preview plaque above the hand when a card is selected (no permanent right sidebar).
// Money and save state flow through CrawlSystem commands (TableEvent, SanjinState, CloseTable), matching the determinism contract.
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text;
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using Meitou.Localisation;
using Meitou.Modding;
using Meitou.Simulation;
using PZA.MeitouUi;

namespace PZA.CatCrawlers;

public static class SanjinWindow
{
    public const string Id = "pza.catcrawlers.sanjin";
    public static PzaWindow Window = null!;

    const int MaxRowSlots = 10;
    const int MaxHandSlots = 11;
    const double AiDelaySeconds = 0.55;

    static ModContext s_ctx = null!;
    static string s_art = "";
    static readonly Random s_rng = new();
    static readonly Purse s_purse = new();
    static readonly Stopwatch s_aiClock = Stopwatch.StartNew();

    static SanjinMatch s_match = new();
    static SanjinPouch s_pouch = new();
    static int s_world = -1, s_opened;
    static bool s_sitting;
    static Vector2? s_place;

    // Pre-match picker state
    static SanjinFaction s_playerFac = SanjinFaction.Shek;
    static SanjinFaction s_enemyFac = SanjinFaction.Uc;
    static long s_stake = 100;
    static readonly long[] s_stakes = [100, 250, 500];

    // Interactive UI state
    static int s_selectedHand = -1;
    static bool s_showRules;
    static bool s_showPouch;
    static int s_pouchFilter = -1;   // -1 = ALL, 0..5 = SanjinFaction
    static int s_pouchPage;
    static string s_pouchNote = "Click any owned card to include or bench it in your deck.";
    static string s_lastPrize = "";
    static bool s_pickingHorn;
    static bool s_pickingDecoy;
    static bool s_pickingMedic;
    static SanjinRow? s_medicRow;
    static bool s_settledPayout;
    static double s_aiNextAt;
    const int PouchPerPage = 10;
    const int MedicMaxSlots = 6;

    static string F(double v) => v.ToString("0.#####", CultureInfo.InvariantCulture);
    static string Box(string type, string skin, string name, double x, double y, double w, double h, string inner = "") =>
        $"<Widget type=\"{type}\" skin=\"{skin}\" position_real=\"{F(x)} {F(y)} {F(w)} {F(h)}\"{(name.Length > 0 ? $" name=\"{name}\"" : "")}>{inner}</Widget>";
    static string Img(string name, double x, double y, double w, double h) => Box("ImageBox", "ImageBox", name, x, y, w, h);
    static string Look(string? font, string? ink) =>
        (font is null ? "" : $"<Property key=\"FontName\" value=\"{font}\"/>") + (ink is null ? "" : $"<Property key=\"TextColour\" value=\"{ink}\"/>");
    static string Txt(string name, double x, double y, double w, double h, string align = "Left VCenter", bool wrap = false,
        string? font = null, string? ink = SanjinLook.Main) =>
        Box("TextBox", "Kenshi_TextboxStandardText", name, x, y, w, h,
            $"<Property key=\"TextAlign\" value=\"{align}\"/>" + (wrap ? "<Property key=\"WordWrap\" value=\"true\"/>" : "") + Look(font, ink));
    static string Btn(string name, double x, double y, double w, double h, string skin = "Kenshi_Button1", string? font = SanjinLook.SlabSmall,
        string? ink = SanjinLook.Main) => Box("Button", skin, name, x, y, w, h, Look(skin == "Kenshi_Button1" ? font : null, ink));
    static string Invisible(string name, double x, double y, double w, double h) =>
        Box("Button", "Kenshi_Button1", name, x, y, w, h, "<Property key=\"Alpha\" value=\"0\"/>");
    /// <summary>A picture of ours (art/...png) laid in the layout itself.</summary>
    static string Pic(string name, string rel, double x, double y, double w, double h) =>
        Box("ImageBox", "ImageBox", name, x, y, w, h, $"<Property key=\"ImageTexture\" value=\"file:{Path.Combine(s_art, rel + ".png")}\"/>");
    const string Ui = "duel/ui/meitou/";
    /// <summary>A Meitou plate floating over the world: a soft shadow under it, the plate picture, then its content. Hide the panel by name
    /// and Bind hides its shadow too (<see cref="Plated"/>).</summary>
    static string Plate(string name, string plate, double x, double y, double w, double h, string inner)
    {
        double mx = 0.012 * w + 0.006, my = 0.012 * h + 0.008;
        return Pic(name + "Sh", Ui + "shadow", x - mx, y - my + 0.006, w + 2 * mx, h + 2 * my)
            + Box("Widget", "PanelEmpty", name, x, y, w, h, Pic(name + "Bg", Ui + plate, 0, 0, 1, 1) + inner);
    }
    /// <summary>The one primary action of a screen: worn paper, its label, a clear button over both (Bind keeps the label = the button's text).</summary>
    static string PaperBtn(string name, double x, double y, double w, double h) =>
        Pic(name + "Pp", Ui + "paper", x, y, w, h)
        + Txt(name + "Lb", x, y, w, h, "HCenter VCenter", font: SanjinLook.Slab, ink: SanjinLook.Paper)
        + Invisible(name, x, y, w, h);
    static readonly string[] Plated = ["SHeader", "SLeftRail", "SHandTray", "SPrev", "SSetup", "SMedic", "SOverlay", "SPouch"];
    static readonly string[] Papers = ["BtnSPlay", "BtnSStart", "BtnSOverA"];

    // Root at 1080 lines: 0.886 x 0.912 of 1920 x 1080 = 1701 x 985 px. A square of p pixels in a box of (bw, bh) root fractions:
    const double RootW = 0.886 * 1920, RootH = 0.912 * 1080;
    static double SqW(double p, double parentW) => p / (parentW * RootW);
    static double SqH(double p, double parentH) => p / (parentH * RootH);

    static long Now => s_ctx.Tick;
    static void Send(SimCommand c) { if (!Multiplayer.Send(c)) s_ctx.Enqueue(c); }

    public static void Setup(ModContext context)
    {
        s_ctx = context;
        s_art = Path.Combine(context.Folder, "art");
        Window = new PzaWindow(Id, LayoutXml)
        {
            Bind = Bind,
            Event = OnEvent,
            LoadPlace = () => s_place,
            SavePlace = p => s_place = p,
            OpenChanged = open =>
            {
                if (!open) SanjinWeatherLink.Hide();
                if (open || !s_sitting) return;
                s_sitting = false;
                Send(new CloseTable("") { Tick = Now });
                Counters.Add("sanjin.stood_up");
            },
        };
        PzaUi.Add(Window);
    }

    const double FieldX = 0.193, FieldY = 0.058, FieldW = 0.799, FieldH = 0.728;
    const double RailW = 0.177, RailH = 0.930;
    const double RowPad = 0.012, DivH = 0.034, RowGap = 0.008;
    static readonly double RowH = (1 - 2 * RowPad - DivH - 5 * RowGap) / 6;   // in the field plate

    public static string LayoutXml()
    {
        var sb = new StringBuilder(24576);

        // Header: a slim floating plate, SANJIN in the slab type, the table's line beside it
        sb.Append(Plate("SHeader", "plate_header", 0.008, 0.002, 0.984, 0.050,
            Txt("STitleA", 0.012, 0.05, 0.08, 0.9, "Left VCenter", font: SanjinLook.SlabLarge, ink: SanjinLook.Brass)
            + Txt("STitle", 0.095, 0.05, 0.62, 0.9, "Left VCenter", ink: SanjinLook.Muted)
            + Btn("BtnSPouch", 0.720, 0.14, 0.118, 0.72)
            + Btn("BtnSRules", 0.845, 0.14, 0.122, 0.72)
            + Btn("BtnSClose", 0.974, 0.12, 0.020, 0.76, "Kenshi_CloseButtonSkin")));

        // Left command rail (x: 0.008..0.185, y: 0.058..0.988)
        double ringW = SqW(64, RailW), ringH = SqH(64, RailH), gemW = SqW(20, RailW), gemH = SqH(20, RailH);
        string Side(string p, double top)
        {
            double cx = 0.725, cy = top + 0.1225;
            return Txt($"S{p}Fac", 0.05, top, 0.9, 0.04, font: SanjinLook.Slab)
                + Txt(p == "E" ? "SEMeta" : "SPTurn", 0.05, top + 0.037, 0.9, 0.032, ink: SanjinLook.Muted)
                + Pic($"S{p}LeadWell", Ui + "well_slot", 0.04, top + 0.072, 0.44, 0.196)
                + Img($"S{p}Leader", 0.05, top + 0.077, 0.42, 0.186)
                + Pic($"S{p}Ring", Ui + "tote", cx - ringW / 2, cy - ringH / 2, ringW, ringH)
                + Txt($"S{p}Total", cx - ringW / 2, cy - ringH / 2, ringW, ringH, "HCenter VCenter", font: SanjinLook.Slab, ink: SanjinLook.Cream)
                + Img($"S{p}Life0", cx - 0.055 - gemW / 2, cy + ringH / 2 + 0.012, gemW, gemH)
                + Img($"S{p}Life1", cx + 0.055 - gemW / 2, cy + ringH / 2 + 0.012, gemW, gemH)
                + Txt($"S{p}Counts", 0.50, cy + ringH / 2 + 0.036, 0.45, 0.03, "HCenter VCenter", ink: SanjinLook.Muted);
        }
        var left = new StringBuilder();
        left.Append(Side("E", 0.015));
        left.Append(Txt("SWeatherHd", 0.05, 0.300, 0.9, 0.03, "HCenter VCenter", font: SanjinLook.SlabSmall, ink: SanjinLook.Muted));
        left.Append(Box("Widget", "PanelEmpty", "SWeatherBox", 0.05, 0.334, 0.9, 0.17,
            Img("SWeatherBg", 0, 0, 1, 1)
            + Txt("SWeatherTx", 0.06, 0.08, 0.88, 0.84, "HCenter VCenter", wrap: true, font: SanjinLook.Serif, ink: SanjinLook.Cream)));
        left.Append(Side("P", 0.525));
        left.Append(Btn("BtnSLeader", 0.05, 0.850, 0.9, 0.058, font: SanjinLook.SlabSmall, ink: SanjinLook.Brass));
        left.Append(Btn("BtnSPass", 0.05, 0.918, 0.9, 0.060, font: SanjinLook.SlabSmall, ink: SanjinLook.Bad));
        sb.Append(Plate("SLeftRail", "plate_rail", 0.008, FieldY, RailW, RailH, left.ToString()));

        // Battlefield: one plate, six wells (3 enemy lines, the divider, 3 player lines)
        var field = new StringBuilder();
        double y = RowPad, rowPx = RowH * FieldH * RootH, rowWpx = 0.984 * FieldW * RootW;
        double toteW = 62 / rowWpx, toteH = 62 / rowPx, iconW = 28 / rowWpx, iconH = 28 / rowPx;
        double cardH = 0.90, cardW = cardH * rowPx * 420 / 588 / rowWpx, cardStep = cardW + 8 / rowWpx, startX = 0.160;
        for (int r = 0; r < 6; r++)
        {
            if (r == 3)
            {
                field.Append(Pic("SDivBg", Ui + "plate_divider", 0.35, y + 0.002, 0.30, DivH - 0.004));
                field.Append(Txt("SDivider", 0.008, y, 0.984, DivH, "HCenter VCenter", font: SanjinLook.SlabSmall, ink: SanjinLook.Brass));
                y += DivH;
            }
            var row = new StringBuilder();
            row.Append(Img($"SRowBg{r}", 0, 0, 1, 1));
            row.Append(Img($"SRRing{r}", 0.008, (1 - toteH) / 2, toteW, toteH));
            row.Append(Txt($"SRSum{r}", 0.008, (1 - toteH) / 2, toteW, toteH, "HCenter VCenter", font: SanjinLook.Slab, ink: SanjinLook.Cream));
            row.Append(Btn($"BtnSHorn{r}", 0.060, 0.22, 0.044, 0.56, font: null));
            row.Append(Img($"SRIcon{r}", 0.118, 0.16, iconW, iconH));
            row.Append(Txt($"SRLab{r}", 0.100, 0.60, 0.056, 0.24, "HCenter VCenter", ink: SanjinLook.Muted));
            for (int c = 0; c < MaxRowSlots; c++)
            {
                double cx = startX + c * cardStep;
                row.Append(Img($"SC{r}_{c}", cx, 0.05, cardW, cardH));
                row.Append(Txt($"SS{r}_{c}", cx + cardW * 0.03, 0.05, cardW * 0.40, cardH * 0.31, "HCenter VCenter", font: SanjinLook.SlabSmall, ink: SanjinLook.Cream));
                if (r >= 3) row.Append(Invisible($"BtnSC{r}_{c}", cx, 0.05, cardW, cardH));
            }
            field.Append(Box("Widget", "PanelEmpty", $"SRow{r}", 0.008, y, 0.984, RowH, row.ToString()));
            y += RowH + RowGap;
        }
        // the field has no plate of its own: each line is one (well_row*), so a weathered line can let the weather pass show through
        sb.Append(Box("Widget", "PanelEmpty", "SField", FieldX, FieldY, FieldW, FieldH, field.ToString()));

        // Bottom hand tray (x: 0.193..0.992, y: 0.794..0.988)
        var handSb = new StringBuilder();
        double hw = 0.066, hStep = 0.070, hx0 = 0.014;
        for (int i = 0; i < MaxHandSlots; i++)
        {
            double hx = hx0 + i * hStep;
            handSb.Append(Img($"SH{i}", hx, 0.06, hw, 0.88));
            handSb.Append(Txt($"SHS{i}", hx + 0.002, 0.06, 0.024, 0.26, "HCenter VCenter", font: SanjinLook.SlabSmall, ink: SanjinLook.Cream));
            handSb.Append(Invisible($"BtnSH{i}", hx, 0.06, hw, 0.88));
        }
        handSb.Append(Img("SDisc", 0.835, 0.06, 0.066, 0.74));
        handSb.Append(Txt("SDiscN", 0.825, 0.81, 0.086, 0.16, "HCenter VCenter", ink: SanjinLook.Muted));
        handSb.Append(Img("SDeck", 0.914, 0.06, 0.066, 0.74));
        handSb.Append(Txt("SDeckN", 0.904, 0.81, 0.086, 0.16, "HCenter VCenter", ink: SanjinLook.Main));
        sb.Append(Plate("SHandTray", "plate_hand", FieldX, 0.794, FieldW, 0.194, handSb.ToString()));

        // Floating card preview above the hand: a plate with the card, its name in the slab type, its rule in the serif, PLAY on paper
        sb.Append(Plate("SPrev", "plate_prev", 0.35, 0.45, 0.37, 0.32,
            Img("SPrevArt", 0.03, 0.07, 0.34, 0.86)
            + Txt("SPrevName", 0.40, 0.06, 0.57, 0.15, font: SanjinLook.SlabLarge, ink: SanjinLook.Brass)
            + Txt("SPrevMeta", 0.40, 0.21, 0.57, 0.09, ink: SanjinLook.Muted)
            + Txt("SPrevDesc", 0.40, 0.33, 0.57, 0.36, "Left Top", wrap: true, font: SanjinLook.Serif, ink: SanjinLook.Cream)
            + PaperBtn("BtnSPlay", 0.40, 0.73, 0.24, 0.18)
            + Btn("BtnSPlayAlt", 0.65, 0.73, 0.21, 0.18)
            + Btn("BtnSCancel", 0.87, 0.73, 0.10, 0.18)));

        // Pre-match deck and stake set-up
        sb.Append(Plate("SSetup", "plate_setup", 0.26, 0.12, 0.60, 0.68,
            Txt("SSetupHd", 0.04, 0.03, 0.92, 0.08, "HCenter VCenter", font: SanjinLook.SlabLarge, ink: SanjinLook.Brass)
            + Txt("SSetupPurse", 0.04, 0.10, 0.92, 0.06, "HCenter VCenter", ink: SanjinLook.Muted)
            + Btn("BtnSPFac", 0.06, 0.18, 0.88, 0.10, font: SanjinLook.Slab)
            + Btn("BtnSLeadPick", 0.06, 0.30, 0.88, 0.10, font: SanjinLook.Slab)
            + Btn("BtnSEFac", 0.06, 0.42, 0.88, 0.10, font: SanjinLook.Slab)
            + Btn("BtnSStake", 0.06, 0.54, 0.88, 0.10, font: SanjinLook.Slab)
            + Txt("SSetupPassive", 0.06, 0.65, 0.88, 0.09, "HCenter Top", wrap: true, font: SanjinLook.Serif, ink: SanjinLook.Cream)
            + PaperBtn("BtnSStart", 0.06, 0.76, 0.49, 0.12)
            + Btn("BtnSPouchOpen", 0.58, 0.76, 0.36, 0.12)
            + Txt("SSetupDeckMode", 0.06, 0.90, 0.88, 0.07, "HCenter VCenter", ink: SanjinLook.Muted)));

        // Medic picker: the discard pile's units in wells
        var medSb = new StringBuilder();
        medSb.Append(Txt("SMedHd", 0.04, 0.04, 0.78, 0.10, "Left VCenter", font: SanjinLook.Slab, ink: SanjinLook.Brass));
        medSb.Append(Btn("BtnSMedCancel", 0.84, 0.04, 0.12, 0.10));
        for (int i = 0; i < MedicMaxSlots; i++)
        {
            double x = 0.03 + i * 0.158;
            medSb.Append(Box("Widget", "PanelEmpty", $"SMedBox{i}", x, 0.18, 0.148, 0.76,
                Pic($"SMedBg{i}", Ui + "well_card", 0, 0, 1, 1)
                + Img($"SMedArt{i}", 0.12, 0.04, 0.76, 0.62)
                + Txt($"SMedName{i}", 0.04, 0.68, 0.92, 0.14, "HCenter VCenter", ink: SanjinLook.Cream)
                + Btn($"BtnSMed{i}", 0.08, 0.83, 0.84, 0.13)));
        }
        sb.Append(Plate("SMedic", "plate_medic", 0.16, 0.24, 0.68, 0.48, medSb.ToString()));

        // Round end / match over / rules
        sb.Append(Plate("SOverlay", "plate_overlay", 0.30, 0.24, 0.52, 0.38,
            Txt("SOverHd", 0.05, 0.06, 0.90, 0.18, "HCenter VCenter", font: SanjinLook.SlabLarge, ink: SanjinLook.Brass)
            + Txt("SOverTx", 0.06, 0.27, 0.88, 0.44, "HCenter Top", wrap: true, font: SanjinLook.Serif, ink: SanjinLook.Cream)
            + PaperBtn("BtnSOverA", 0.12, 0.76, 0.36, 0.17)
            + Btn("BtnSOverB", 0.52, 0.76, 0.36, 0.17)));

        // Card Pouch (collection and deck builder)
        var pouchSb = new StringBuilder();
        pouchSb.Append(Txt("SPouchHd", 0.02, 0.02, 0.48, 0.06, "Left VCenter", font: SanjinLook.SlabLarge, ink: SanjinLook.Brass));
        pouchSb.Append(Txt("SPouchNote", 0.02, 0.08, 0.96, 0.045, "Left VCenter", font: SanjinLook.Serif, ink: SanjinLook.Cream));
        pouchSb.Append(Btn("BtnPFilter", 0.52, 0.02, 0.18, 0.055));
        pouchSb.Append(Btn("BtnPBuy", 0.71, 0.02, 0.17, 0.055, ink: SanjinLook.Brass));
        pouchSb.Append(Btn("BtnPClose", 0.89, 0.02, 0.09, 0.055));
        for (int i = 0; i < PouchPerPage; i++)
        {
            int col = i % 5, row = i / 5;
            double x = 0.025 + col * 0.193, cy = 0.14 + row * 0.39;
            pouchSb.Append(Box("Widget", "PanelEmpty", $"SPBox{i}", x, cy, 0.180, 0.37,
                Pic($"SPBg{i}", Ui + "well_pouch", 0, 0, 1, 1)
                + Img($"SPArt{i}", 0.16, 0.03, 0.68, 0.68)
                + Txt($"SPName{i}", 0.04, 0.72, 0.92, 0.12, "HCenter VCenter", font: SanjinLook.SlabSmall, ink: SanjinLook.Cream)
                + Btn($"BtnPSlot{i}", 0.08, 0.85, 0.84, 0.12)));
        }
        pouchSb.Append(Btn("BtnPPrev", 0.30, 0.925, 0.14, 0.055));
        pouchSb.Append(Txt("SPPage", 0.45, 0.925, 0.10, 0.055, "HCenter VCenter", font: SanjinLook.Slab, ink: SanjinLook.Main));
        pouchSb.Append(Btn("BtnPNext", 0.56, 0.925, 0.14, 0.055));
        sb.Append(Plate("SPouch", "plate_pouch", 0.06, 0.065, 0.88, 0.87, pouchSb.ToString()));

        // No window frame: Meitou's windows are plates floating over the world
        return "<MyGUI type=\"Layout\"><Widget type=\"Widget\" skin=\"PanelEmpty\" position_real=\"0.057 0.044 0.886 0.912\" layer=\"Window\" name=\"Root\">"
            + sb + "</Widget></MyGUI>";
    }

    /// <summary>After Bind: a hidden plate takes its shadow along; a paper button's label shows its button's text and hides with it; the
    /// fonts (the first frame) and the leader portraits' wells.</summary>
    static void Finish(UiBindings b)
    {
        foreach (var p in Plated)
            if (b.Hidden.Contains(p)) b.Hidden.Add(p + "Sh");
        foreach (var p in Papers)
        {
            if (b.Hidden.Contains(p)) { b.Hidden.Add(p + "Pp"); b.Hidden.Add(p + "Lb"); continue; }
            b.Text[p + "Lb"] = b.Text.TryGetValue(p, out var t) ? t : "";
        }
        foreach (var p in new[] { "E", "P" })
            if (b.Hidden.Contains($"S{p}Leader")) { b.Hidden.Add($"S{p}LeadWell"); b.Hidden.Add($"S{p}Ring"); b.Hidden.Add($"S{p}Life0"); b.Hidden.Add($"S{p}Life1"); }
    }

    static void Ink(UiBindings b, string widget, string colour) => PzaWindow.Props(b, widget, ("TextColour", colour));

    public static void EachFrame()
    {
        if (SanjinLook.Ensure(s_ctx.Folder, Loc.Language?.Code) is { } note) Log.Line(note);
        var pub = CrawlSystem.Pub;
        if (pub.World != s_world)
        {
            s_world = pub.World;
            s_match = new SanjinMatch();
            if (pub.Sanjin is { } saved && !s_match.Load(saved)) Log.Line("sanjin: saved match did not add up (idle)");
            s_pouch = new SanjinPouch();
            if (pub.SanjinPouch is { } savedPouch && !s_pouch.Load(savedPouch)) Log.Line("sanjin: saved pouch did not add up (starter)");
            s_purse.Reset(pub.Applied);
            s_opened = pub.Opened;
            s_sitting = false;
            s_selectedHand = -1;
            s_pickingHorn = false;
            s_pickingDecoy = false;
            s_showRules = false;
            s_showPouch = false;
            s_lastPrize = "";
            s_settledPayout = s_match.Phase == SanjinPhase.MatchOver;
            if (Window.IsOpen) Window.Close();
        }

        if (pub.Open && pub.Opened != s_opened)
        {
            s_opened = pub.Opened;
            if (pub.Game == TableGame.Sanjin)
            {
                s_sitting = true;
                s_selectedHand = -1;
                s_pickingHorn = false;
                s_pickingDecoy = false;
                s_showRules = false;
                s_aiNextAt = s_aiClock.Elapsed.TotalSeconds + AiDelaySeconds;
                Window.Open();
                Counters.Add("sanjin.sat_down");
                Sfx.Play("start_chime");
            }
            else if (s_sitting)
            {
                s_sitting = false;
                if (Window.IsOpen) Window.Close();
            }
        }
        else if (!pub.Open && s_sitting && pub.Opened == s_opened && pub.Closed.Length > 0)
        {
            s_sitting = false;
            if (Window.IsOpen) Window.Close();
        }

        // AI turn pacing
        if (Window.IsOpen && s_match.Phase == SanjinPhase.Play && s_match.Turn == 1 && s_aiClock.Elapsed.TotalSeconds >= s_aiNextAt)
        {
            if (s_match.AiStep())
            {
                Sfx.Play("card_flip");
                SyncMatch();
            }
            s_aiNextAt = s_aiClock.Elapsed.TotalSeconds + AiDelaySeconds;
        }

        // Payout + collectible card prize once when match finishes
        if (s_match.Phase == SanjinPhase.MatchOver && !s_settledPayout)
        {
            s_settledPayout = true;
            s_lastPrize = "";
            if (s_match.Result == SanjinResult.PlayerWon)
            {
                if (s_match.Stake > 0) QueueMoney(s_match.Stake * 2, Outcome.SanjinWon, s_match.Stake * 2);
                int prize = s_pouch.AwardCard(s_match.Enemy.Faction, s_rng.Next);
                if (prize >= 0)
                {
                    s_lastPrize = $"New card in Pouch: {SanjinCards.ById(prize).Name} ({s_pouch.UniqueCollected}/{s_pouch.TotalCollectible})";
                    SyncPouch();
                }
            }
            else if (s_match.Result == SanjinResult.Draw && s_match.Stake > 0)
                QueueMoney(s_match.Stake, Outcome.SanjinWon, s_match.Stake);
            SyncMatch();
        }
    }

    static void QueueMoney(long cats, Outcome outcome, long pot = 0)
    {
        long seq = s_purse.Queue(cats);
        Send(new TableEvent(seq, cats, outcome, pot, 0) { Tick = Now });
    }

    static void SyncMatch() => Send(new SanjinState(s_match.Save()) { Tick = Now });
    static void SyncPouch() => Send(new SanjinPouchState(s_pouch.Save()) { Tick = Now });

    static List<SanjinCard> FilteredPouchCards()
    {
        var list = new List<SanjinCard>(SanjinCards.CollectibleCount);
        foreach (var c in SanjinCards.All)
        {
            if (c.FacKey == "special") continue;
            if (s_pouchFilter >= 0 && (int)c.Faction != s_pouchFilter) continue;
            list.Add(c);
        }
        return list;
    }

    static void Image(UiBindings b, string widget, string rel) =>
        PzaWindow.Props(b, widget, ("ImageTexture", "file:" + Path.Combine(s_art, rel + ".png")));

    static string CardArtPath(SanjinCard c) =>
        c.IsSpecial && c.FacKey == "special" ? "duel/ui/tag_" + (c.Ability switch
        {
            SanjinAbility.WeatherMelee => "melee",
            SanjinAbility.WeatherRanged => "ranged",
            SanjinAbility.WeatherSiege => "siege",
            SanjinAbility.Horn => "bond",
            SanjinAbility.Scorch => "hero",
            SanjinAbility.Decoy => "spy",
            _ => "medic",
        }) : $"duel/{c.FacKey}/{c.File}";

    static string FactionLabel(SanjinFaction f) => f switch
    {
        SanjinFaction.Shek => "SHEK KINGDOM",
        SanjinFaction.Holy => "HOLY NATION",
        SanjinFaction.Uc => "UNITED CITIES",
        SanjinFaction.Flot => "FLOTSAM & ANTI-SLAVERS",
        SanjinFaction.Beast => "BEASTS & FOGMEN",
        _ => "NEUTRAL",
    };

    static string FactionPassiveText(SanjinFaction f) => f switch
    {
        SanjinFaction.Shek => "Shek Passive: Draw 1 card whenever you win a round.",
        SanjinFaction.Holy => "Holy Nation Passive: Win all round ties.",
        SanjinFaction.Uc => "United Cities Passive: Start with 11 cards in hand.",
        SanjinFaction.Flot => "Flotsam Passive: Always go first in Round 1.",
        SanjinFaction.Beast => "Beasts Passive: Keep 1 random unit on the board after each round.",
        _ => "",
    };

    static string LeaderPowerText(LeaderPower p) => p switch
    {
        LeaderPower.HornMelee => "Horn on Melee",
        LeaderPower.HornRanged => "Horn on Ranged",
        LeaderPower.HornSiege => "Horn on Siege",
        LeaderPower.ClearWeather => "Clear Weather",
        LeaderPower.WeatherMelee => "Summon Sandblaster",
        LeaderPower.WeatherRanged => "Summon Dust Storm",
        LeaderPower.WeatherSiege => "Summon Acid Rain",
        LeaderPower.DrawCard => "Draw 1 Card",
        LeaderPower.ScorchRanged => "Scorch Foe Ranged (10+)",
        LeaderPower.ScorchMelee => "Scorch Foe Melee (10+)",
        _ => "",
    };

    static List<int> MedicDiscardIndices()
    {
        var list = new List<int>();
        for (int i = 0; i < s_match.Player.Discard.Count; i++)
            if (s_match.IsValidMedicTarget(0, i)) list.Add(i);
        return list;
    }

    static string CardRuleText(SanjinCard c) => c.Ability switch
    {
        SanjinAbility.Spy => "Spy: plays on the enemy line; draw 2 cards.",
        SanjinAbility.Medic => "Medic: revives your strongest unit from discard.",
        SanjinAbility.Bond => "Tight Bond: multiplies strength with identical copies on the same line.",
        SanjinAbility.Muster => "Muster: calls all matching units from your hand and deck.",
        SanjinAbility.Morale => "Morale: gives +1 strength to other non-hero units on this line.",
        SanjinAbility.Scorch => "Scorch: destroys the highest-strength non-hero unit(s) on the entire board.",
        SanjinAbility.Horn => "War Horn: doubles all non-hero units on one of your lines.",
        SanjinAbility.Decoy => "Decoy: swaps one of your non-hero units back into your hand.",
        SanjinAbility.WeatherMelee => "Sandblaster: sets all non-hero Melee units on both sides to 1.",
        SanjinAbility.WeatherRanged => "Dust Storm: sets all non-hero Ranged units on both sides to 1.",
        SanjinAbility.WeatherSiege => "Acid Rain: sets all non-hero Siege units on both sides to 1.",
        SanjinAbility.ClearWeather => "Clear Skies: clears all active weather effects.",
        _ => c.IsHero ? "Hero: immune to weather, horns, scorch, and decoy." : "Standard unit.",
    };

    static string LivesText(int lives) => lives.ToString(CultureInfo.InvariantCulture) + " of 2";

    static void Lives(UiBindings b, string p, int lives)
    {
        Image(b, $"S{p}Life0", Ui + (lives >= 1 ? "gem_on" : "gem_off"));
        Image(b, $"S{p}Life1", Ui + (lives >= 2 ? "gem_on" : "gem_off"));
    }

    static void Bind(UiBindings b)
    {
        BindBoard(b);
        Finish(b);
        PublishWeather();
    }

    // ---- the weather pass (SanjinWeatherLink): each line's rectangle, its weather and since when; Clear Skies' sweep
    static readonly float[] s_weatherState = new float[SanjinWeatherLink.Length];
    static readonly double[] s_weatherSince = [-99, -99, -99];
    static readonly bool[] s_weatherWas = new bool[3];
    static double s_clearAt = -99;

    static UiRect? Last(string name) =>
        Window.Host?.LastFrame.FirstOrDefault(f => f.Id == Id)?.Controls.FirstOrDefault(c => c.Name == name)?.Bounds;

    /// <summary>Test row (Sanjin builds only): all three weathers on, or Clear Skies when any is on. Changes the match's scores.</summary>
    public static string DebugWeather()
    {
        if (s_match.Phase == SanjinPhase.Idle) return "no match on the table";
        bool any = s_match.Weather.Any(w => w);
        for (int i = 0; i < s_match.Weather.Length; i++) s_match.Weather[i] = !any;
        SyncMatch();
        return any ? "clear skies" : "weather on every line";
    }

    static void PublishWeather()
    {
        if (!SanjinWeatherLink.Running) return;
        double now = SanjinWeatherLink.Now;
        bool any = false, wasAny = false;
        for (int w = 0; w < 3; w++)
        {
            bool on = s_match.Phase != SanjinPhase.Idle && s_match.Weather[w];
            wasAny |= s_weatherWas[w];
            if (on && !s_weatherWas[w]) s_weatherSince[w] = now;
            s_weatherWas[w] = on;
            any |= on;
        }
        if (wasAny && !any && s_match.Phase != SanjinPhase.Idle) s_clearAt = now;
        if (s_showPouch || s_showRules || Last("SField") is not { } field) { SanjinWeatherLink.Hide(); return; }

        var v = s_weatherState;
        Array.Clear(v);
        // lines 0..5 = enemy Siege, Ranged, Melee, player Melee, Ranged, Siege (BindBoard's rowMap); weather index = SanjinRow
        int[] weatherOf = [2, 1, 0, 0, 1, 2];
        for (int r = 0; r < 6; r++)
        {
            int w = weatherOf[r];
            if (!s_weatherWas[w] || Last($"SRow{r}") is not { } at) continue;
            v[SanjinWeatherLink.SRows + r * 4] = at.X; v[SanjinWeatherLink.SRows + r * 4 + 1] = at.Y;
            v[SanjinWeatherLink.SRows + r * 4 + 2] = at.Width; v[SanjinWeatherLink.SRows + r * 4 + 3] = at.Height;
            v[SanjinWeatherLink.SKind + r] = w == 0 ? 1 : w == 1 ? 2 : 3;   // Sandblaster, Dust Storm, Acid Rain
            v[SanjinWeatherLink.SAge + r] = (float)Math.Min(99, now - s_weatherSince[w]);
        }
        v[SanjinWeatherLink.SClear] = (float)Math.Min(99, now - s_clearAt);
        v[SanjinWeatherLink.SField] = field.X; v[SanjinWeatherLink.SField + 1] = field.Y;
        v[SanjinWeatherLink.SField + 2] = field.Width; v[SanjinWeatherLink.SField + 3] = field.Height;
        SanjinWeatherLink.Publish(v);
    }

    static void BindBoard(UiBindings b)
    {
        var pub = CrawlSystem.Pub;
        long purse = s_purse.Shown(pub.Money, pub.Applied);
        PzaWindow.Enable(b, "BtnSPouch", "BtnSRules", "BtnSClose");
        string status = s_match.Phase == SanjinPhase.Idle
            ? $"Three battle lines · Purse c.{purse:N0}"
            : $"Round {s_match.Round} · Stake c.{s_match.Stake:N0} · Purse c.{purse:N0} · {s_match.LastLog}";
        b.Text["STitleA"] = "SANJIN";
        b.Text["STitle"] = status;
        b.Text["BtnSPouch"] = s_showPouch ? "BACK" : $"POUCH ({s_pouch.UniqueCollected}/{s_pouch.TotalCollectible})";
        b.Text["BtnSRules"] = s_showRules ? "BACK" : "HOW TO PLAY";
        b.Text["SDivider"] = s_pickingHorn ? "PICK A PLAYER ROW FOR WAR HORN"
            : s_pickingDecoy ? "CLICK A NON-HERO UNIT ON YOUR SIDE TO DECOY"
            : "SANJIN · THREE BATTLE LINES";

        bool idle = s_match.Phase == SanjinPhase.Idle;
        if (idle || s_showPouch) b.Hidden.Add("SPrev");
        if (!idle || s_showPouch) b.Hidden.Add("SSetup");

        // Pre-match setup overlay
        if (idle && !s_showPouch)
        {
            PzaWindow.Enable(b, "BtnSPFac", "BtnSLeadPick", "BtnSEFac", "BtnSStake", "BtnSStart", "BtnSPouchOpen");
            var (selLeaderId, builtDeck, isCustom) = s_pouch.BuildDeck(s_playerFac);
            var selLeader = SanjinCards.ById(selLeaderId);
            int ownedLeadCount = s_pouch.OwnedLeaders(s_playerFac).Count;
            b.Text["SSetupHd"] = "SANJIN — CHOOSE YOUR DECK & STAKE";
            b.Text["SSetupPurse"] = $"Your Purse: c.{purse:N0}   •   Card Pouch: {s_pouch.UniqueCollected}/{s_pouch.TotalCollectible}";
            b.Text["BtnSPFac"] = $"YOUR DECK:  {FactionLabel(s_playerFac)}";
            b.Text["BtnSLeadPick"] = $"LEADER:  {selLeader.Name} ({LeaderPowerText(selLeader.Power)})"
                + (ownedLeadCount > 1 ? $"  [{ownedLeadCount} owned — click to swap]" : "");
            b.Text["BtnSEFac"] = $"OPPONENT:   {FactionLabel(s_enemyFac)}";
            b.Text["BtnSStake"] = $"STAKE:  c.{s_stake:N0}  (pays c.{s_stake * 2:N0} on win)";
            b.Text["SSetupPassive"] = FactionPassiveText(s_playerFac);
            b.Text["BtnSStart"] = purse >= s_stake ? "DEAL MATCH" : "NOT ENOUGH CATS";
            b.Text["BtnSPouchOpen"] = $"CARD POUCH ({s_pouch.UniqueCollected}/{s_pouch.TotalCollectible})";
            b.Text["SSetupDeckMode"] = isCustom
                ? $"Using your Pouch Deck ({builtDeck.Length} cards)."
                : "Using House Loaner Deck (collect 12+ cards for this faction to customize).";
        }

        // Left rail
        if (!idle)
        {
            PzaWindow.Enable(b, "BtnSLeader", "BtnSPass");
            var eLeader = SanjinCards.ById(s_match.Enemy.LeaderId);
            var pLeader = SanjinCards.ById(s_match.Player.LeaderId);
            b.Text["SEFac"] = FactionLabel(s_match.Enemy.Faction);
            b.Text["SEMeta"] = s_match.Enemy.Passed ? "PASSED" : s_match.Turn == 1 ? "THINKING..." : "WAITING";
            Image(b, "SELeader", CardArtPath(eLeader));
            int eTot = s_match.TotalStrength(1), pTot = s_match.TotalStrength(0);
            Ink(b, "SEFac", SanjinLook.FactionInk(s_match.Enemy.Faction));
            Ink(b, "SPFac", SanjinLook.FactionInk(s_match.Player.Faction));
            b.Text["SETotal"] = eTot.ToString(CultureInfo.InvariantCulture);
            Image(b, "SERing", Ui + (eTot > pTot ? "tote_lead" : "tote"));
            Ink(b, "SETotal", eTot > pTot ? SanjinLook.Brass : SanjinLook.Cream);
            Lives(b, "E", s_match.Enemy.Lives);
            b.Text["SECounts"] = $"Hand {s_match.Enemy.Hand.Count} · Deck {s_match.Enemy.Deck.Count}";

            b.Text["SWeatherHd"] = "WEATHER";
            var wLines = new List<string>();
            if (s_match.Weather[0]) wLines.Add("Sandblaster: Melee is 1");
            if (s_match.Weather[1]) wLines.Add("Dust Storm: Ranged is 1");
            if (s_match.Weather[2]) wLines.Add("Acid Rain: Siege is 1");
            b.Text["SWeatherTx"] = wLines.Count == 0 ? "Clear Skies" : string.Join("\n", wLines);
            Image(b, "SWeatherBg", Ui + (wLines.Count == 0 ? "well_weather_clear" : "well_weather"));

            b.Text["SPFac"] = FactionLabel(s_match.Player.Faction);
            b.Text["SPTurn"] = s_match.Phase == SanjinPhase.Mulligan ? $"MULLIGAN ({s_match.MulligansLeft} LEFT)"
                : s_match.Player.Passed ? "PASSED"
                : s_match.Turn == 0 ? "YOUR TURN" : "OPPONENT TURN";
            Image(b, "SPLeader", CardArtPath(pLeader));
            b.Text["SPTotal"] = pTot.ToString(CultureInfo.InvariantCulture);
            Image(b, "SPRing", Ui + (pTot >= eTot && pTot > 0 ? "tote_lead" : "tote"));
            Ink(b, "SPTotal", pTot >= eTot && pTot > 0 ? SanjinLook.Brass : SanjinLook.Cream);
            Ink(b, "SPTurn", s_match.Turn == 0 && !s_match.Player.Passed ? SanjinLook.Brass : SanjinLook.Muted);
            Lives(b, "P", s_match.Player.Lives);
            b.Text["SPCounts"] = $"Hand {s_match.Player.Hand.Count} · Deck {s_match.Player.Deck.Count}";

            b.Text["BtnSLeader"] = s_match.Player.LeaderUsed ? "LEADER USED" : "LEADER: " + LeaderPowerText(pLeader.Power).ToUpperInvariant();
            b.Text["BtnSPass"] = s_match.Phase == SanjinPhase.Mulligan ? "START MATCH" : "PASS ROUND";
        }
        else
        {
            foreach (var k in new[] { "SEFac", "SEMeta", "SETotal", "SECounts", "SWeatherHd", "SWeatherTx", "SPFac", "SPTurn", "SPTotal", "SPCounts" })
                b.Text[k] = "";
            b.Hidden.Add("SWeatherBox");
            b.Hidden.Add("BtnSLeader");
            b.Hidden.Add("BtnSPass");
            b.Hidden.Add("SELeader");
            b.Hidden.Add("SPLeader");
        }

        // 6 battlefield rows: 0=Enemy Siege, 1=Enemy Ranged, 2=Enemy Melee, 3=Player Melee, 4=Player Ranged, 5=Player Siege
        (int side, SanjinRow row, string lab, string icon)[] rowMap =
        [
            (1, SanjinRow.Siege, "SIEGE", "duel/ui/tag_siege"),
            (1, SanjinRow.Ranged, "RANGED", "duel/ui/tag_ranged"),
            (1, SanjinRow.Melee, "MELEE", "duel/ui/tag_melee"),
            (0, SanjinRow.Melee, "MELEE", "duel/ui/tag_melee"),
            (0, SanjinRow.Ranged, "RANGED", "duel/ui/tag_ranged"),
            (0, SanjinRow.Siege, "SIEGE", "duel/ui/tag_siege"),
        ];

        for (int r = 0; r < 6; r++)
        {
            var (side, row, lab, icon) = rowMap[r];
            Image(b, $"SRIcon{r}", icon);
            b.Text[$"SRLab{r}"] = lab;
            if (idle)
            {
                b.Text[$"SRSum{r}"] = "0";
                Image(b, $"SRowBg{r}", Ui + "well_row");
                Image(b, $"SRRing{r}", Ui + "tote");
                b.Text[$"BtnSHorn{r}"] = "HORN";
                for (int c = 0; c < MaxRowSlots; c++)
                {
                    b.Hidden.Add($"SC{r}_{c}");
                    b.Hidden.Add($"SS{r}_{c}");
                    if (r >= 3) b.Hidden.Add($"BtnSC{r}_{c}");
                }
                continue;
            }

            b.Text[$"SRSum{r}"] = s_match.RowStrength(side, row).ToString(CultureInfo.InvariantCulture);
            bool horned = s_match.Sides[side].Horn[(int)row];
            bool weathered = s_match.Weather[(int)row];
            Image(b, $"SRowBg{r}", Ui + (weathered ? (SanjinWeatherLink.Running ? "well_row_weather_fx" : "well_row_weather") : horned ? "well_row_horn" : "well_row"));
            Image(b, $"SRRing{r}", Ui + (weathered ? "tote_bad" : horned ? "tote_good" : "tote"));
            Ink(b, $"SRSum{r}", weathered ? SanjinLook.Bad : horned ? SanjinLook.Good : SanjinLook.Cream);
            b.Text[$"BtnSHorn{r}"] = horned ? "x2" : (s_pickingHorn && side == 0 ? "HERE" : "HORN");
            if (horned) Ink(b, $"BtnSHorn{r}", SanjinLook.Good);
            else if (s_pickingHorn && side == 0) Ink(b, $"BtnSHorn{r}", SanjinLook.Brass);
            if (r >= 3) PzaWindow.Enable(b, $"BtnSHorn{r}");

            var list = s_match.Sides[side].Rows[(int)row];
            for (int c = 0; c < MaxRowSlots; c++)
            {
                if (c < list.Count)
                {
                    var card = SanjinCards.ById(list[c]);
                    Image(b, $"SC{r}_{c}", CardArtPath(card));
                    b.Text[$"SS{r}_{c}"] = card.IsDecoy ? "0" : s_match.CardStrength(side, row, c).ToString(CultureInfo.InvariantCulture);
                    if (r >= 3) PzaWindow.Enable(b, $"BtnSC{r}_{c}");
                }
                else
                {
                    b.Hidden.Add($"SC{r}_{c}");
                    b.Hidden.Add($"SS{r}_{c}");
                    if (r >= 3) b.Hidden.Add($"BtnSC{r}_{c}");
                }
            }
        }

        // Bottom hand tray + Discard / Deck
        if (idle)
        {
            for (int i = 0; i < MaxHandSlots; i++) { b.Hidden.Add($"SH{i}"); b.Hidden.Add($"SHS{i}"); b.Hidden.Add($"BtnSH{i}"); }
            b.Hidden.Add("SDisc");
            b.Hidden.Add("SDeck");
            b.Text["SDiscN"] = "";
            b.Text["SDeckN"] = "";
        }
        else
        {
            var hand = s_match.Player.Hand;
            if (s_selectedHand >= hand.Count) s_selectedHand = -1;
            for (int i = 0; i < MaxHandSlots; i++)
            {
                if (i < hand.Count)
                {
                    var card = SanjinCards.ById(hand[i]);
                    Image(b, $"SH{i}", CardArtPath(card));
                    b.Text[$"SHS{i}"] = card.IsSpecial ? "" : card.BaseStrength.ToString(CultureInfo.InvariantCulture);
                    PzaWindow.Enable(b, $"BtnSH{i}");
                }
                else
                {
                    b.Hidden.Add($"SH{i}");
                    b.Hidden.Add($"SHS{i}");
                    b.Hidden.Add($"BtnSH{i}");
                }
            }

            if (s_match.Player.Discard.Count > 0)
                Image(b, "SDisc", CardArtPath(SanjinCards.ById(s_match.Player.Discard[^1])));
            else
                b.Hidden.Add("SDisc");
            b.Text["SDiscN"] = $"DISCARD ({s_match.Player.Discard.Count})";

            if (s_match.Player.Deck.Count > 0)
                Image(b, "SDeck", "duel/shek/chosen"); // deck pile face-down stand-in until faction backs ship
            else
                b.Hidden.Add("SDeck");
            b.Text["SDeckN"] = $"DECK ({s_match.Player.Deck.Count})";
        }

        // Option B: Floating card preview plaque
        bool showPrev = !idle && !s_showRules && !s_showPouch && !s_pickingMedic && s_match.Phase is SanjinPhase.Play or SanjinPhase.Mulligan
            && s_selectedHand >= 0 && s_selectedHand < s_match.Player.Hand.Count && !s_pickingHorn && !s_pickingDecoy;
        if (!showPrev)
        {
            b.Hidden.Add("SPrev");
        }
        else
        {
            PzaWindow.Enable(b, "BtnSPlay", "BtnSCancel");
            var card = SanjinCards.ById(s_match.Player.Hand[s_selectedHand]);
            Image(b, "SPrevArt", CardArtPath(card));
            b.Text["SPrevName"] = card.Name.ToUpperInvariant();
            string rowText = card.Agile ? "AGILE (MELEE / RANGED)" : card.Row.ToString().ToUpperInvariant();
            b.Text["SPrevMeta"] = $"{FactionLabel(card.Faction)}  •  {rowText}" + (card.IsHero ? "  •  HERO" : "");
            b.Text["SPrevDesc"] = CardRuleText(card);
            bool agilePlay = card.Agile && s_match.Phase == SanjinPhase.Play && s_match.Turn == 0;
            if (agilePlay)
            {
                PzaWindow.Enable(b, "BtnSPlayAlt");
                b.Text["BtnSPlay"] = "PLAY MELEE";
                b.Text["BtnSPlayAlt"] = "PLAY RANGED";
            }
            else
            {
                b.Hidden.Add("BtnSPlayAlt");
                b.Text["BtnSPlay"] = s_match.Phase == SanjinPhase.Mulligan ? $"SWAP ({s_match.MulligansLeft} LEFT)"
                    : s_match.Turn != 0 ? "WAIT FOR TURN"
                    : !s_match.CanPlayCard(0, s_selectedHand) ? "NO TARGET"
                    : "PLAY CARD";
            }
            b.Text["BtnSCancel"] = "X";
        }

        // Medic discard picker overlay
        if (!s_pickingMedic || idle || s_showPouch || s_showRules)
        {
            b.Hidden.Add("SMedic");
        }
        else
        {
            PzaWindow.Enable(b, "BtnSMedCancel");
            b.Text["SMedHd"] = "MEDIC — CHOOSE A UNIT FROM YOUR DISCARD PILE TO REVIVE";
            b.Text["BtnSMedCancel"] = "CANCEL";
            var medIdx = MedicDiscardIndices();
            for (int i = 0; i < MedicMaxSlots; i++)
            {
                if (i < medIdx.Count)
                {
                    var card = SanjinCards.ById(s_match.Player.Discard[medIdx[i]]);
                    Image(b, $"SMedArt{i}", CardArtPath(card));
                    b.Text[$"SMedName{i}"] = $"{card.Name} ({card.BaseStrength})";
                    b.Text[$"BtnSMed{i}"] = "REVIVE";
                    PzaWindow.Enable(b, $"BtnSMed{i}");
                }
                else
                {
                    b.Hidden.Add($"SMedBox{i}");
                }
            }
        }

        // Overlay: Rules / RoundEnd / MatchOver
        if (s_showRules)
        {
            PzaWindow.Enable(b, "BtnSOverA");
            b.Text["SOverHd"] = "HOW TO PLAY SANJIN";
            b.Text["SOverTx"] = "Best of 3 rounds across three battle lines: Melee, Ranged, Siege.\n"
                + "You start with 10 cards (11 for United Cities) and up to 2 mulligans — no cards are drawn automatically between rounds.\n"
                + "Take turns playing 1 card or passing. Higher total wins the round; lose 2 lives and you lose the match.\n"
                + "Heroes are immune to Weather, Horns, Scorch, and Decoy. Spies play on the enemy side and draw you 2 cards.";
            b.Text["BtnSOverA"] = "BACK TO TABLE";
            b.Hidden.Add("BtnSOverB");
        }
        else if (s_match.Phase == SanjinPhase.RoundEnd)
        {
            PzaWindow.Enable(b, "BtnSOverA");
            b.Text["SOverHd"] = $"END OF ROUND {s_match.Round}";
            b.Text["SOverTx"] = $"{s_match.LastLog}\n\nYour Lives: {LivesText(s_match.Player.Lives)}    Opponent Lives: {LivesText(s_match.Enemy.Lives)}";
            b.Text["BtnSOverA"] = "NEXT ROUND";
            b.Hidden.Add("BtnSOverB");
        }
        else if (s_match.Phase == SanjinPhase.MatchOver)
        {
            PzaWindow.Enable(b, "BtnSOverA", "BtnSOverB");
            b.Text["SOverHd"] = s_match.Result switch
            {
                SanjinResult.PlayerWon => "VICTORY!",
                SanjinResult.EnemyWon => "DEFEAT",
                _ => "MATCH TIED",
            };
            string payout = s_match.Result == SanjinResult.PlayerWon ? $"You won c.{s_match.Stake * 2:N0}!"
                : s_match.Result == SanjinResult.Draw ? $"Stake refunded (c.{s_match.Stake:N0})."
                : $"You lost your c.{s_match.Stake:N0} stake.";
            b.Text["SOverTx"] = $"{s_match.LastLog}\n\n{payout}" + (s_lastPrize.Length > 0 ? $"\n{s_lastPrize}" : "");
            b.Text["BtnSOverA"] = "PLAY AGAIN";
            b.Text["BtnSOverB"] = "LEAVE TABLE";
        }
        else
        {
            b.Hidden.Add("SOverlay");
        }

        // Card Pouch overlay (x/59)
        if (!s_showPouch)
        {
            b.Hidden.Add("SPouch");
        }
        else
        {
            b.Hidden.Add("SOverlay");
            b.Hidden.Add("SPrev");
            PzaWindow.Enable(b, "BtnPFilter", "BtnPBuy", "BtnPClose", "BtnPPrev", "BtnPNext");
            var cards = FilteredPouchCards();
            int pages = Math.Max(1, (cards.Count + PouchPerPage - 1) / PouchPerPage);
            if (s_pouchPage >= pages) s_pouchPage = pages - 1;
            if (s_pouchPage < 0) s_pouchPage = 0;

            b.Text["SPouchHd"] = $"SANJIN CARD POUCH  —  {s_pouch.UniqueCollected} / {s_pouch.TotalCollectible} COLLECTED";
            b.Text["SPouchNote"] = s_pouchNote;
            b.Text["BtnPFilter"] = "FILTER: " + (s_pouchFilter < 0 ? "ALL" : FactionLabel((SanjinFaction)s_pouchFilter));
            b.Text["BtnPBuy"] = purse >= SanjinPouch.PackPrice ? $"BUY PACK (c.{SanjinPouch.PackPrice})" : $"PACK: c.{SanjinPouch.PackPrice}";
            b.Text["BtnPClose"] = "CLOSE";
            b.Text["BtnPPrev"] = "< PREV";
            b.Text["BtnPNext"] = "NEXT >";
            b.Text["SPPage"] = $"{s_pouchPage + 1} / {pages}";

            int start = s_pouchPage * PouchPerPage;
            for (int i = 0; i < PouchPerPage; i++)
            {
                int idx = start + i;
                if (idx < cards.Count)
                {
                    var card = cards[idx];
                    int owned = s_pouch.OwnedCount(card.Id);
                    Image(b, $"SPArt{i}", CardArtPath(card));
                    b.Text[$"SPName{i}"] = card.IsUnitOrHero ? $"{card.Name} ({card.BaseStrength})" : card.Name;
                    if (owned == 0) b.Text[$"BtnPSlot{i}"] = "UNOWNED";
                    else if (card.Kind == SanjinKind.Leader)
                        b.Text[$"BtnPSlot{i}"] = s_pouch.SelectedLeader(card.Faction) == card.Id ? "ACTIVE LEADER" : "EQUIP LEADER";
                    else
                        b.Text[$"BtnPSlot{i}"] = s_pouch.IsExcluded(card.Id) ? $"BENCHED (x{owned})" : $"IN DECK (x{owned})";
                    if (owned > 0) PzaWindow.Enable(b, $"BtnPSlot{i}");
                }
                else
                {
                    b.Hidden.Add($"SPBox{i}");
                }
            }
        }
    }

    static void OnEvent(MyGuiEvent e)
    {
        string a = e.Action;
        if (a == "BtnSClose") { Window.Close(); return; }
        if (a == "BtnSRules") { Sfx.Play("button"); s_showRules = !s_showRules; s_showPouch = false; return; }
        if (a is "BtnSPouch" or "BtnSPouchOpen") { Sfx.Play("button"); s_showPouch = !s_showPouch; s_showRules = false; return; }

        // Card Pouch controls
        if (s_showPouch)
        {
            if (a == "BtnPClose") { Sfx.Play("button"); s_showPouch = false; return; }
            if (a == "BtnPFilter")
            {
                Sfx.Play("button");
                s_pouchFilter = s_pouchFilter >= 5 ? -1 : s_pouchFilter + 1;
                s_pouchPage = 0;
                return;
            }
            if (a == "BtnPPrev") { Sfx.Play("button"); s_pouchPage = Math.Max(0, s_pouchPage - 1); return; }
            if (a == "BtnPNext") { Sfx.Play("button"); s_pouchPage++; return; }
            if (a == "BtnPBuy")
            {
                long purse = s_purse.Shown(CrawlSystem.Pub.Money, CrawlSystem.Pub.Applied);
                if (purse < SanjinPouch.PackPrice) { s_pouchNote = $"Need c.{SanjinPouch.PackPrice} to buy a card pack."; return; }
                var pref = s_pouchFilter is >= 0 and <= 4 ? (SanjinFaction)s_pouchFilter : s_playerFac;
                var got = s_pouch.OpenPack(pref, s_rng.Next);
                if (got.Length == 0) { s_pouchNote = "Your Card Pouch is already completely maxed!"; return; }
                Sfx.Play("card_flip");
                QueueMoney(-SanjinPouch.PackPrice, Outcome.SanjinPack);
                SyncPouch();
                s_pouchNote = "Pack opened: " + string.Join(", ", got.Select(id => "+" + SanjinCards.ById(id).Name))
                    + $" ({s_pouch.UniqueCollected}/{s_pouch.TotalCollectible})";
                return;
            }
            if (a.StartsWith("BtnPSlot", StringComparison.Ordinal) && int.TryParse(a[8..], out int slot))
            {
                var cards = FilteredPouchCards();
                int idx = s_pouchPage * PouchPerPage + slot;
                if (idx >= 0 && idx < cards.Count)
                {
                    var c = cards[idx];
                    if (c.Kind == SanjinKind.Leader && s_pouch.SetLeader(c.Id))
                    {
                        Sfx.Play("button");
                        s_pouchNote = $"Equipped {c.Name} as {FactionLabel(c.Faction)} leader ({LeaderPowerText(c.Power)}).";
                        SyncPouch();
                    }
                    else if (s_pouch.ToggleDeck(c.Id))
                    {
                        Sfx.Play("button");
                        s_pouchNote = s_pouch.IsExcluded(c.Id) ? $"Benched {c.Name}." : $"Added {c.Name} to your deck.";
                        SyncPouch();
                    }
                }
                return;
            }
            return;
        }

        // Overlay buttons
        if (a == "BtnSOverA")
        {
            Sfx.Play("button");
            if (s_showRules) { s_showRules = false; return; }
            if (s_match.Phase == SanjinPhase.RoundEnd) { s_match.NextRound(); s_aiNextAt = s_aiClock.Elapsed.TotalSeconds + AiDelaySeconds; SyncMatch(); return; }
            if (s_match.Phase == SanjinPhase.MatchOver) { s_match = new SanjinMatch(); s_settledPayout = false; SyncMatch(); return; }
            return;
        }
        if (a == "BtnSOverB" && s_match.Phase == SanjinPhase.MatchOver)
        {
            Sfx.Play("button");
            s_match = new SanjinMatch();
            SyncMatch();
            Window.Close();
            return;
        }

        // Pre-match deck & stake setup
        if (s_match.Phase == SanjinPhase.Idle)
        {
            if (a == "BtnSPFac") { Sfx.Play("button"); s_playerFac = (SanjinFaction)(((int)s_playerFac + 1) % 5); return; }
            if (a == "BtnSLeadPick") { Sfx.Play("button"); if (s_pouch.CycleLeader(s_playerFac)) SyncPouch(); return; }
            if (a == "BtnSEFac") { Sfx.Play("button"); s_enemyFac = (SanjinFaction)(((int)s_enemyFac + 1) % 5); return; }
            if (a == "BtnSStake")
            {
                Sfx.Play("button");
                int idx = Array.IndexOf(s_stakes, s_stake);
                s_stake = s_stakes[(idx + 1) % s_stakes.Length];
                return;
            }
            if (a == "BtnSStart")
            {
                long purse = s_purse.Shown(CrawlSystem.Pub.Money, CrawlSystem.Pub.Applied);
                if (purse < s_stake) return;
                Sfx.Play("card_flip");
                if (s_stake > 0) QueueMoney(-s_stake, Outcome.SanjinStake);
                ulong seed = ((ulong)(uint)s_rng.Next() << 32) | (uint)s_rng.Next();
                var (pLeader, pDeck, _) = s_pouch.BuildDeck(s_playerFac);
                var (eLeader, eDeck) = SanjinDecks.Starter(s_enemyFac);
                s_match.StartCustom(s_playerFac, pLeader, pDeck, s_enemyFac, eLeader, eDeck, s_stake, seed);
                s_settledPayout = false;
                s_lastPrize = "";
                s_selectedHand = -1;
                s_pickingHorn = false;
                s_pickingDecoy = false;
                SyncMatch();
            }
            return;
        }

        // Hand selection
        if (a.StartsWith("BtnSH", StringComparison.Ordinal) && int.TryParse(a[5..], out int hi))
        {
            if (hi < 0 || hi >= s_match.Player.Hand.Count) return;
            Sfx.Play("button");
            s_pickingHorn = false;
            s_pickingDecoy = false;
            if (s_selectedHand == hi) TryPlaySelected();
            else s_selectedHand = hi;
            return;
        }

        // Medic discard picker events
        if (s_pickingMedic)
        {
            if (a == "BtnSMedCancel") { Sfx.Play("button"); s_pickingMedic = false; s_medicRow = null; return; }
            if (a.StartsWith("BtnSMed", StringComparison.Ordinal) && int.TryParse(a[7..], out int mi))
            {
                var medIdx = MedicDiscardIndices();
                if (mi >= 0 && mi < medIdx.Count && s_selectedHand >= 0 && s_match.PlayCard(s_selectedHand, targetRow: s_medicRow, targetIndex: medIdx[mi]))
                {
                    Sfx.Play("card_flip");
                    s_selectedHand = -1;
                    s_pickingMedic = false;
                    s_medicRow = null;
                    s_aiNextAt = s_aiClock.Elapsed.TotalSeconds + AiDelaySeconds;
                    SyncMatch();
                }
            }
            return;
        }

        if (a == "BtnSCancel") { Sfx.Play("button"); s_selectedHand = -1; s_pickingHorn = false; s_pickingDecoy = false; s_pickingMedic = false; return; }
        if (a == "BtnSPlay") { TryPlaySelected(SanjinRow.Melee); return; }
        if (a == "BtnSPlayAlt") { TryPlaySelected(SanjinRow.Ranged); return; }

        // Horn row pick (player rows 3=Melee, 4=Ranged, 5=Siege)
        if (s_pickingHorn && a.StartsWith("BtnSHorn", StringComparison.Ordinal) && int.TryParse(a[8..], out int hr) && hr is >= 3 and <= 5)
        {
            var row = (SanjinRow)(hr - 3);
            if (s_selectedHand >= 0 && s_match.PlayCard(s_selectedHand, targetRow: row))
            {
                Sfx.Play("card_flip");
                s_selectedHand = -1;
                s_pickingHorn = false;
                s_aiNextAt = s_aiClock.Elapsed.TotalSeconds + AiDelaySeconds;
                SyncMatch();
            }
            return;
        }

        // Decoy unit pick on player rows 3..5
        if (s_pickingDecoy && a.StartsWith("BtnSC", StringComparison.Ordinal))
        {
            var parts = a[5..].Split('_');
            if (parts.Length == 2 && int.TryParse(parts[0], out int dr) && int.TryParse(parts[1], out int dc) && dr is >= 3 and <= 5)
            {
                var row = (SanjinRow)(dr - 3);
                if (s_selectedHand >= 0 && s_match.PlayCard(s_selectedHand, targetRow: row, targetIndex: dc))
                {
                    Sfx.Play("card_flip");
                    s_selectedHand = -1;
                    s_pickingDecoy = false;
                    s_aiNextAt = s_aiClock.Elapsed.TotalSeconds + AiDelaySeconds;
                    SyncMatch();
                }
            }
            return;
        }

        // Leader & Pass buttons
        if (a == "BtnSLeader" && s_match.Phase == SanjinPhase.Play && s_match.Turn == 0)
        {
            if (s_match.UseLeader())
            {
                Sfx.Play("card_flip");
                s_selectedHand = -1;
                s_pickingHorn = false;
                s_pickingDecoy = false;
                s_aiNextAt = s_aiClock.Elapsed.TotalSeconds + AiDelaySeconds;
                SyncMatch();
            }
            return;
        }
        if (a == "BtnSPass")
        {
            Sfx.Play("button");
            s_selectedHand = -1;
            s_pickingHorn = false;
            s_pickingDecoy = false;
            if (s_match.Phase == SanjinPhase.Mulligan)
            {
                s_match.FinishMulligan();
                s_aiNextAt = s_aiClock.Elapsed.TotalSeconds + AiDelaySeconds;
                SyncMatch();
            }
            else if (s_match.Phase == SanjinPhase.Play && s_match.Turn == 0 && s_match.Pass())
            {
                s_aiNextAt = s_aiClock.Elapsed.TotalSeconds + AiDelaySeconds;
                SyncMatch();
            }
        }
    }

    static void TryPlaySelected(SanjinRow? agileRow = null)
    {
        if (s_selectedHand < 0 || s_selectedHand >= s_match.Player.Hand.Count) return;
        if (s_match.Phase == SanjinPhase.Mulligan)
        {
            if (s_match.Mulligan(s_selectedHand))
            {
                Sfx.Play("card_flip");
                s_selectedHand = -1;
                SyncMatch();
            }
            return;
        }
        if (s_match.Phase != SanjinPhase.Play || s_match.Turn != 0) return;
        if (!s_match.CanPlayCard(0, s_selectedHand)) return;

        var c = SanjinCards.ById(s_match.Player.Hand[s_selectedHand]);
        if (c.Ability == SanjinAbility.Horn) { Sfx.Play("button"); s_pickingHorn = true; return; }
        if (c.Ability == SanjinAbility.Decoy) { Sfx.Play("button"); s_pickingDecoy = true; return; }

        SanjinRow? chosenRow = c.Agile ? (agileRow ?? c.Row) : null;
        if (c.Ability == SanjinAbility.Medic && MedicDiscardIndices().Count > 0)
        {
            Sfx.Play("button");
            s_pickingMedic = true;
            s_medicRow = chosenRow;
            return;
        }

        if (s_match.PlayCard(s_selectedHand, targetRow: chosenRow, targetIndex: -1))
        {
            Sfx.Play("card_flip");
            s_selectedHand = -1;
            s_aiNextAt = s_aiClock.Elapsed.TotalSeconds + AiDelaySeconds;
            SyncMatch();
        }
    }
}
