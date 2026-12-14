// PZA's Cat Crawlers for Meitou. Author: PZA. Licence: GPLv3 or later.
// Overcharge at the casino cashier's cage (slice 2, 2026-11-28): the same conversation-style window (the cashier on top, the machine on the
// table, your answers), with the Tech Hunters' scrap-built slot machine on the table panel. The picture: tools/art/overcharge/mock_table.py
// draws it from the same rectangles (LAYOUT there = the fractions below).
//   the machine     a face (machine_back / machine_frame, drawn by make_machine.py) with three windows; behind each window a clipped reel
//                   whose four symbols really scroll: every frame UiBindings.Positions moves them along the strip, and each reel eases into
//                   its stop with a small kick back (the reels stop left to right); a blur strip fades in while a reel runs fast
//   the juice       the lever travels down and back; the neon tubes chase while the reels run; a win lights its symbols and the cells
//                   behind them, a "+scrap" pop rises out of the window and cats fly out of the coin slot in arcs, spinning; a banner slams
//                   down for a quota, a bonus or a big pull; an overload shakes the whole machine, sparks and smoke cross the glass and the
//                   neon dies for a moment
//   the board       the round, the Guild quota with a bar, what is banked, the pulls left, the wired tinker mods
//   the gauge       heat lit segment by segment (gauge_00 .. 10), the charge under it
//   the buttons     PULL / VENT / CASH OUT (and a click on the lever pulls); between rounds three tinker cards to wire one in
// Every action is also a row of the answers list (number keys, the pad's list walk: PZA's WASD & Controller Support).
// Rules: OverchargeCore (host-side, like the cards); money: TableEvents (ShiftBought / ShiftPaid); the shift itself: ShiftState for the save.
using System.Diagnostics;
using Meitou.Data.Ui;
using PZA.MeitouUi;

namespace PZA.CatCrawlers;

public static partial class CrawlWindow
{
    static Shift s_oc = new();
    static readonly Stopwatch s_ocClock = Stopwatch.StartNew();
    static readonly Random s_ocFx = new();

    // the face's geometry in its own pixels (make_machine.py)
    const float FaceW = 192, FaceH = 214, WinY = 34, WinW = 52, WinH = 150, Cell = 50;
    static readonly float[] WinX = [14, 70, 126];

    // a pull's animation
    static bool s_spinning;
    static double s_spinT0;
    static readonly double[] s_from = [0, 0, 0];
    static readonly double[] s_dist = [0, 0, 0];
    static Shift.PullResult s_last;
    static bool s_hasLast;
    static readonly bool[,] s_winCells = new bool[3, 3];
    static double s_settleT = -9, s_leverT = -9, s_bannerT = -9, s_overT = -9;
    static string s_banner = "";
    static readonly (double Vx, double Vy, double T0)[] s_coins = new (double, double, double)[12];
    static int s_coinCount;
    const double LeverSeconds = 0.6, SpinDelay = 0.15;
    static double ReelSeconds(int r) => 0.8 + 0.3 * r;
    static double SpinSeconds => SpinDelay + ReelSeconds(2);

    static readonly string[] s_ocButtons = ["BtnOPull", "BtnOVent", "BtnOCash", "BtnOLever", "BtnOCard0", "BtnOCard1", "BtnOCard2"];

    /// <summary>Hides the machine's buttons at the other tables.</summary>
    static void HideOverchargeButtons(UiBindings b)
    {
        foreach (var id in s_ocButtons) b.Hidden.Add(id);
    }

    #region Layout

    static string Invisible(string name, double x, double y, double w, double h) =>
        Box("Button", "Kenshi_Button1", name, x, y, w, h, "<Property key=\"Alpha\" value=\"0\"/>");

    /// <summary>The machine's widgets on the table (appended to the layout; blank at the other tables). Fractions of the table panel,
    /// the same as mock_table.py's LAYOUT, each sized to its picture's own shape at 1920 x 1080.</summary>
    static string OverchargeWidgets()
    {
        var sb = new System.Text.StringBuilder();
        // the board, its bar and the wired mods
        sb.Append(Img("OBoard", 0.025, 0.04, 0.235, 0.569));
        sb.Append(Txt("OBoardHd", 0.05, 0.155, 0.2, 0.07));
        sb.Append(Txt("OBoardTx", 0.05, 0.225, 0.2, 0.25, "Left Top", wrap: true));
        sb.Append(Img("OBar", 0.06, 0.515, 0.165, 0.03));
        sb.Append(Txt("OWired", 0.025, 0.635, 0.235, 0.06));
        for (int i = 0; i < Shift.Wired.Length; i++) sb.Append(Img("OMod" + i, 0.025 + i * 0.033, 0.7, 0.03, 0.084));

        // the machine: a still anchor, then the machine itself (it shakes), its reels (clipped), frame, neon, plate and overlay
        static double Fx(float v) => v / FaceW;
        static double Fy(float v) => v / FaceH;
        sb.Append(Box("Widget", "PanelEmpty", "OMachA", 0.332, 0.025, 0.3056, 0.95));
        var m = new System.Text.StringBuilder();
        m.Append(Img("OMBack", 0, 0, 1, 1));
        for (int r = 0; r < 3; r++)
        {
            var reel = new System.Text.StringBuilder();
            for (int row = 0; row < 3; row++) reel.Append(Img($"OG{r}{row}", 0, row * Cell / WinH, 1, Cell / WinH));
            for (int k = 0; k < 4; k++) reel.Append(Img($"OS{r}{k}", 2 / WinW, ((k - 1) * Cell + 1) / WinH, 48 / WinW, 48 / WinH));
            reel.Append(Img($"OBl{r}", 0, 0, 1, 1));
            m.Append(Box("Widget", "PanelEmpty", "OReel" + r, Fx(WinX[r]), Fy(WinY), Fx(WinW), Fy(WinH), reel.ToString()));
        }
        m.Append(Img("OMFrame", 0, 0, 1, 1));
        foreach (var k in "car") m.Append(Img("ONeon" + k, 0, 0, 1, 1));
        m.Append(Img("OOver", Fx(10), Fy(30), Fx(172), Fy(158)));
        m.Append(Txt("OPlate", Fx(42), Fy(190), Fx(108), Fy(18), "HCenter VCenter"));
        sb.Append(Box("Widget", "PanelEmpty", "OMach", 0.332, 0.025, 0.3056, 0.95, m.ToString()));

        // the lever (a click on it pulls), the gauge and the charge
        sb.Append(Img("OLever", 0.643, 0.3, 0.108, 0.56));
        sb.Append(Img("OGauge", 0.75, 0.03, 0.161, 0.45));
        sb.Append(Txt("OCharge", 0.73, 0.49, 0.2, 0.11, "HCenter VCenter"));
        sb.Append(Txt("OHeat", 0.73, 0.59, 0.2, 0.06, "HCenter VCenter"));

        // the three buttons: the plate picture, its word, then the invisible button over both
        for (int i = 0; i < 3; i++)
        {
            double x = 0.745 + i * 0.085;
            sb.Append(Img("OBtnI" + i, x, 0.66, 0.072, 0.176));
            sb.Append(Txt("OBtnT" + i, x - 0.01, 0.66, 0.092, 0.176, "HCenter VCenter"));
        }

        // between rounds: three tinker cards
        for (int i = 0; i < 3; i++)
        {
            double x = 0.12 + i * 0.27;
            sb.Append(Img("OCard" + i, x, 0.04, 0.215, 0.8));
            sb.Append(Img("OCardI" + i, x + 0.07, 0.3, 0.075, 0.21));
            sb.Append(Txt("OCardN" + i, x + 0.02, 0.105, 0.175, 0.07, "HCenter VCenter"));
            sb.Append(Txt("OCardD" + i, x - 0.02, 0.85, 0.255, 0.13, "HCenter Top", wrap: true));
        }

        // the flying things: coins, the pop, the banner (all moved every frame)
        for (int i = 0; i < s_coins.Length; i++) sb.Append(Img("OCoin" + i, 0.47, 0.8, 0.016, 0.044));
        sb.Append(Txt("OPop", 0.38, 0.3, 0.2, 0.12, "HCenter VCenter"));
        sb.Append(Img("OBanner", 0.26, 0.3, 0.44, 0.276));
        sb.Append(Txt("OBannerT", 0.28, 0.33, 0.4, 0.2, "HCenter VCenter"));

        // Every picture and word above lets the mouse through (user, 2026-11-28: "the lever and buttons ... are not something you can
        // click": the blank tinker-card pictures lay over the lever and the buttons and took their clicks), and the invisible buttons
        // come last, on top of everything.
        string shown = System.Text.RegularExpressions.Regex.Replace(sb.ToString(), "(<Widget [^>]*>)",
            "$1<Property key=\"NeedMouse\" value=\"false\"/>");
        var buttons = new System.Text.StringBuilder();
        buttons.Append(Invisible("BtnOPull", 0.745, 0.66, 0.072, 0.176));
        buttons.Append(Invisible("BtnOVent", 0.83, 0.66, 0.072, 0.176));
        buttons.Append(Invisible("BtnOCash", 0.915, 0.66, 0.072, 0.176));
        buttons.Append(Invisible("BtnOLever", 0.655, 0.3, 0.08, 0.56));
        for (int i = 0; i < 3; i++) buttons.Append(Invisible("BtnOCard" + i, 0.12 + i * 0.27, 0.04, 0.215, 0.8));
        return shown + buttons.ToString();
    }

    #endregion

    #region Actions

    /// <summary>A button of the machine (true when the event was one).</summary>
    static bool OverchargeEvent(string action)
    {
        if (s_game != TableGame.Overcharge || s_view != View.Table) return false;
        switch (action)
        {
            case "BtnOPull" or "BtnOLever": OcPull(); return true;
            case "BtnOVent": OcVent(); return true;
            case "BtnOCash": OcCash(); return true;
            case "BtnOCard0" or "BtnOCard1" or "BtnOCard2": OcPick(action[^1] - '0'); return true;
        }
        return false;
    }

    static double OcNow => s_ocClock.Elapsed.TotalSeconds;
    static bool OcBusy => s_spinning || OcNow - s_leverT < SpinDelay;

    static void OcPush() => Send(new ShiftState(s_oc.Save()) { Tick = Now });

    static void OcBuy()
    {
        var pub = CrawlSystem.Pub;
        long take = s_oc.Start(PurseShown(pub));
        if (take <= 0) { Counters.Add("oc.buy_refused"); return; }
        Send(new TableEvent(s_purse.Queue(-take), -take, Outcome.ShiftBought, take, 0) { Tick = Now });
        OcPush();
        s_hasLast = false;
        Array.Clear(s_winCells);
        s_call = Strings.T("oc.call.bought");
        Sfx.Play("start_arcade");
        Counters.Add("oc.shift_bought");
    }

    static void OcPull()
    {
        if (OcBusy || s_oc.Phase != ShiftPhase.Pulling) return;
        var before = s_oc.Stops.ToArray();
        s_heatBefore = s_oc.Heat;
        var r = s_oc.Pull(s_rng.Next);
        if (!r.Ok) return;
        s_last = r; s_hasLast = true;
        Array.Clear(s_winCells);
        s_leverT = OcNow;
        s_spinT0 = OcNow;
        s_spinning = true;
        for (int i = 0; i < 3; i++)
        {
            s_from[i] = before[i];
            // the reels scroll down: the position falls by whole stops to land on the new stop, with 2-4 full turns (a held reel stays)
            int down = ((before[i] - r.Stops[i]) % Reels.Length + Reels.Length) % Reels.Length;
            s_dist[i] = r.Held && i == 1 ? 0 : down + Reels.Length * (2 + i);
        }
        OcPush();
        Sfx.Play("arc_blast_charge");
        Counters.Add("oc.pull");
    }

    static void OcVent()
    {
        if (OcBusy) return;
        long pile = s_oc.Unbanked;
        if (!s_oc.Vent()) return;
        OcPush();
        s_call = Strings.TF("oc.call.vent", Strings.Cats(pile));
        Sfx.Play("woosh");
        Counters.Add("oc.vent");
    }

    static void OcPick(int i)
    {
        if (s_oc.Phase != ShiftPhase.Picking) return;
        var offered = s_oc.Offer;
        if (!s_oc.Pick(i)) return;
        OcPush();
        s_hasLast = false;
        Array.Clear(s_winCells);
        s_call = i >= 0 && i < offered.Length ? Strings.TF("oc.call.wired", Strings.T("oc.tinker." + offered[i])) : Strings.T("oc.call.skipped");
        Sfx.Play("arc_stamp_golden");
        Counters.Add(i < 0 ? "oc.skip" : "oc.pick");
    }

    /// <summary>Cash out: an over shift pays; a running one is walked away from first (what is banked counts, the pile is lost).</summary>
    static void OcCash()
    {
        if (OcBusy) return;
        if (s_oc.Phase is ShiftPhase.Pulling or ShiftPhase.Picking) s_oc.Leave();
        if (s_oc.Phase != ShiftPhase.Over) return;
        long banked = s_oc.BankedShift;
        long pay = s_oc.CashOut();
        if (pay > 0) Send(new TableEvent(s_purse.Queue(pay), pay, Outcome.ShiftPaid, banked, 0) { Tick = Now });
        OcPush();
        s_hasLast = false;
        s_call = Strings.TF("oc.call.cashed", Strings.Cats(pay), Strings.Cats(banked));
        Send(new Say(s_dealer, Strings.T("oc.say.cashed")) { Tick = Now });
        Sfx.Play(pay > 0 ? "arc_ui_victory_jingle" : "game_over_pixel");
        Counters.Add("oc.cashed");
    }

    /// <summary>Once per frame while the machine's table is open: the reels' stop, then what the pull did.</summary>
    static void OverchargeFrame()
    {
        if (!s_spinning) return;
        double t = OcNow - s_spinT0;
        // a click as each reel lands
        for (int r = 0; r < 3; r++)
        {
            double land = SpinDelay + ReelSeconds(r);
            if (t >= land && t - land < 0.05 && !s_landed[r]) { s_landed[r] = true; Sfx.Any("arc_token_clack", 2, twoDigits: true); }
        }
        if (t < SpinSeconds) return;
        s_spinning = false;
        Array.Clear(s_landed);
        Settle();
    }
    static readonly bool[] s_landed = new bool[3];

    /// <summary>The reels are still: light the winning lines, the pop, the coins, the banner, the overload.</summary>
    static void Settle()
    {
        var r = s_last;
        s_settleT = OcNow;
        var w = Reels.Window(r.Stops);
        foreach (var ln in Reels.Lines)
        {
            if (Pay.Line(w[ln[0].Reel, ln[0].Row], w[ln[1].Reel, ln[1].Row], w[ln[2].Reel, ln[2].Row], s_oc.Mods) <= 0) continue;
            foreach (var (reel, row) in ln) s_winCells[reel, row] = true;
        }
        s_banner = "";
        if (r.Overloaded)
        {
            s_overT = OcNow;
            s_banner = Strings.T("oc.banner.overload");
            s_call = r.BoneSaved ? Strings.TF("oc.call.bone", Strings.Cats(r.Lost)) : Strings.TF("oc.call.overload", Strings.Cats(r.Lost));
            Send(new Say(s_dealer, Strings.T("oc.say.overload")) { Tick = Now });
            Sfx.Any("arc_glass_shatter", 6, twoDigits: true);
            Sfx.Play("arc_blast_impact");
        }
        else if (r.Gained > 0)
        {
            s_coinCount = (int)Math.Clamp(r.Gained / 6 + 3, 3, s_coins.Length);
            for (int i = 0; i < s_coinCount; i++)
                s_coins[i] = (s_ocFx.NextDouble() * 2 - 1, 0.9 + s_ocFx.NextDouble() * 0.7, OcNow + i * 0.04);
            s_call = Strings.TF("oc.call.win", Strings.Cats(r.Reading.Scrap), r.Charge, Strings.Cats(r.Gained));
            if (r.Reading.Bonus) { s_banner = Strings.T("oc.banner.bonus"); Sfx.Play("bonus"); }
            else if (r.Gained >= 100) { s_banner = Strings.T("oc.banner.big"); Sfx.Play("arc_score_boost_02"); }
            else Sfx.Any("arc_coin_chime", 7, twoDigits: true);
        }
        else s_call = r.Cooled ? Strings.T("oc.call.cooled") : Strings.T("oc.call.nothing");
        if (r.RoundOver)
        {
            s_banner = r.ShiftOver ? Strings.T(r.QuotaMet ? "oc.banner.shift" : "oc.banner.missed") : Strings.T("oc.banner.quota");
            s_call = r.ShiftOver ? Strings.TF("oc.call.shift_over", Strings.Cats(s_oc.BankedShift), Strings.Cats(s_oc.Payout))
                : Strings.TF("oc.call.quota", Strings.Cats(s_oc.LastRoundBanked));
            Sfx.Play(r.ShiftOver && !r.QuotaMet ? "game_over_arcade" : "stage_clear");
        }
        if (s_banner.Length > 0) s_bannerT = OcNow;
        Counters.Add(r.Overloaded ? "oc.overload" : r.Gained > 0 ? "oc.win" : "oc.miss");
    }

    #endregion

    #region Bind

    static List<(string Caption, Action Do)> OverchargeAnswers(long purse)
    {
        var rows = new List<(string, Action)>();
        if (s_view != View.Table) return rows;
        if (OcBusy) { rows.Add((Strings.T("ans.wait"), () => { })); return rows; }
        switch (s_oc.Phase)
        {
            case ShiftPhase.Idle:
                if (purse >= Shift.Price) rows.Add((Strings.TF("oc.ans.buy", Strings.Cats(Shift.Price)), OcBuy));
                else rows.Add((Strings.TF("ans.broke", Strings.Cats(Shift.Price)), () => { }));
                // the casino stake: the cashier sells it between shifts
                if (s_casinoStake.Owned) rows.Add((Strings.TF("stake.ans.owned", Strings.Cats(s_casinoStake.TotalPaid), Strings.Cats(Stake.Cut)), () => { }));
                else if (purse >= Stake.Price) rows.Add((Strings.TF("stake.ans.buy", Strings.Cats(Stake.Price), Strings.Cats(Stake.Cut)), () => BuyStake(purse)));
                else rows.Add((Strings.TF("stake.ans.short", Strings.Cats(Stake.Price), Strings.Cats(Stake.Cut)), () => { }));
                break;
            case ShiftPhase.Pulling:
                rows.Add((Strings.TF("oc.ans.pull", s_oc.Charge), OcPull));
                if (s_oc.Unbanked > 0 || s_oc.Heat > 0) rows.Add((Strings.TF("oc.ans.vent", Strings.Cats(s_oc.Unbanked)), OcVent));
                long banked = s_oc.BankedShift + s_oc.BankedRound;
                rows.Add((Strings.TF("oc.ans.walk", Strings.Cats(banked), Strings.Cats(Math.Min(Shift.Cap, banked * Shift.RatePermille / 1000))), OcCash));
                break;
            case ShiftPhase.Picking:
                for (int i = 0; i < s_oc.Offer.Length; i++)
                {
                    int ix = i;
                    var t = s_oc.Offer[i];
                    rows.Add((Strings.TF("oc.ans.pick", Strings.T("oc.tinker." + t), Strings.T("oc.tinker." + t + ".desc")), () => OcPick(ix)));
                }
                rows.Add((Strings.T("oc.ans.skip"), () => OcPick(-1)));
                break;
            case ShiftPhase.Over:
                rows.Add((Strings.TF("oc.ans.cash", Strings.Cats(s_oc.BankedShift), Strings.Cats(s_oc.Payout)), OcCash));
                break;
        }
        rows.Add((Strings.T(s_oc.Phase is ShiftPhase.Pulling or ShiftPhase.Picking ? "oc.ans.step" : "ans.leave"), () => Window.Close()));
        return rows;
    }

    /// <summary>The screen rectangle a widget had in the last frame (null before the window was drawn once).</summary>
    static UiRect? Last(string name) =>
        Window.Host?.LastFrame.FirstOrDefault(f => f.Id == Id)?.Controls.FirstOrDefault(c => c.Name == name)?.Bounds;

    static void Place(UiBindings b, string name, float x, float y, float w, float h) => b.Positions[name] = new UiRect(x, y, w, h);

    static void BindOvercharge(UiBindings b, Published pub, long purse)
    {
        s_casinoStake = Stake.From(pub.Stake);
        var s = s_oc;
        double now = OcNow;
        bool picking = s.Phase == ShiftPhase.Picking && !s_spinning;
        // the shader machine (Meitou 0.27.1+) draws under the interface: the felt leaves a hole where the machine sits
        Image(b, "Felt", ShaderLink.Active && !picking ? "felt_wide_hole" : "felt_wide");

        // ---- the board
        if (!picking)
        {
            Image(b, "OBoard", "overcharge/quota_board");
            b.Text["OBoardHd"] = s.Phase == ShiftPhase.Idle ? Strings.T("oc.board.idle") : Strings.TF("oc.board.round", s.Round + 1, Shift.Rounds);
            b.Text["OBoardTx"] = s.Phase == ShiftPhase.Idle
                ? Strings.TF("oc.board.price", Strings.Cats(Shift.Price), Strings.Cats(Shift.Cap))
                : Strings.TF("oc.board.text", Strings.Cats(s.Quota), Strings.Cats(s.BankedRound), s.PullsLeft, Strings.Cats(s.BankedShift + s.BankedRound));
            PzaWindow.Props(b, "OBoardHd", ("TextColour", Gold));
            PzaWindow.Props(b, "OBoardTx", ("TextColour", Chalk));
            if (s.Phase == ShiftPhase.Pulling && Last("OBoard") is { } board)
            {
                Image(b, "OBar", "overcharge/bar_fill");
                float full = board.Width * 0.165f / 0.235f;
                float frac = (float)Math.Clamp((double)s.BankedRound / Math.Max(1, s.Quota), 0, 1);
                Place(b, "OBar", board.X + board.Width * (0.035f / 0.235f), board.Y + board.Height * (0.475f / 0.569f), Math.Max(1, full * frac), board.Height * (0.03f / 0.569f));
            }
            if (s.Mods.Count > 0) { b.Text["OWired"] = Strings.T("oc.wired"); PzaWindow.Props(b, "OWired", ("TextColour", Gold)); }
            for (int i = 0; i < s.Mods.Count && i < Shift.Wired.Length; i++)
            {
                Image(b, "OMod" + i, "overcharge/" + TinkerArt(s.Mods[i]));
                PzaWindow.Tooltip(b, "OMod" + i, Strings.T("oc.tinker." + s.Mods[i]) + ": " + Strings.T("oc.tinker." + s.Mods[i] + ".desc"));
            }
        }

        // ---- the machine
        if (!picking) BindMachine(b, s, now);
        else ShaderLink.Hide();

        // ---- the lever, the gauge, the buttons
        if (!picking)
        {
            double lt = now - s_leverT;
            int lever = lt < 0 || lt > LeverSeconds ? 1 : 1 + (int)Math.Round(4 * Math.Sin(Math.PI * Math.Clamp(lt / LeverSeconds, 0, 1)));
            Image(b, "OLever", "overcharge/lever_" + Math.Clamp(lever, 1, 5));
            PzaWindow.Tooltip(b, "BtnOLever", Strings.T("tip.oc.lever"));
            int heat = s_spinning ? s_heatBefore : s.Heat;   // the gauge moves when the reels have stopped
            Image(b, "OGauge", $"overcharge/gauge_{Math.Clamp(heat * 10 / s.HeatMax, 0, 10):00}");
            PzaWindow.Tooltip(b, "OGauge", Strings.TF("tip.oc.gauge", s.HeatMax));
            b.Text["OCharge"] = Strings.TF("oc.charge", s.Phase == ShiftPhase.Pulling ? Math.Max(s.Mods.Contains(Tinker.LeakyBattery) ? 2 : 1, 1 + heat) : 1);
            b.Text["OHeat"] = Strings.TF("oc.heat", heat, s.HeatMax);
            PzaWindow.Props(b, "OCharge", ("TextColour", heat >= s.HeatMax - 1 ? Red : Gold));
            PzaWindow.Props(b, "OHeat", ("TextColour", Chalk));
            string[] plates = ["red", "brass", "teal"];
            string[] words = ["oc.btn.pull", "oc.btn.vent", "oc.btn.cash"];
            bool[] can = [s.Phase == ShiftPhase.Pulling && !OcBusy, s.Phase == ShiftPhase.Pulling && !OcBusy && (s.Unbanked > 0 || s.Heat > 0),
                s.Phase is ShiftPhase.Pulling or ShiftPhase.Over && !OcBusy];
            for (int i = 0; i < 3; i++)
            {
                bool pressed = i == 0 && now - s_leverT < 0.2;
                Image(b, "OBtnI" + i, $"overcharge/btn_{plates[i]}_{(pressed ? "pressed" : can[i] ? "normal" : "pressed")}");
                b.Text["OBtnT" + i] = Strings.T(words[i]);
                PzaWindow.Props(b, "OBtnT" + i, ("TextColour", can[i] ? "1 0.96 0.88" : Faded));
            }
            PzaWindow.Tooltip(b, "BtnOPull", Strings.T("tip.oc.pull"));
            PzaWindow.Tooltip(b, "BtnOVent", Strings.T("tip.oc.vent"));
            PzaWindow.Tooltip(b, "BtnOCash", Strings.T("tip.oc.cash"));
            var enabled = new List<string>();
            if (can[0]) enabled.AddRange(["BtnOPull", "BtnOLever"]);
            if (can[1]) enabled.Add("BtnOVent");
            if (can[2]) enabled.Add("BtnOCash");
            if (enabled.Count > 0) PzaWindow.Enable(b, [.. enabled]);
            b.Hidden.Add("BtnOCard0"); b.Hidden.Add("BtnOCard1"); b.Hidden.Add("BtnOCard2");
        }
        else
        {
            // ---- between rounds: three tinker cards
            foreach (var id in new[] { "BtnOPull", "BtnOVent", "BtnOCash", "BtnOLever" }) b.Hidden.Add(id);
            var cards = new List<string>();
            for (int i = 0; i < 3; i++)
            {
                if (i >= s.Offer.Length) { b.Hidden.Add("BtnOCard" + i); continue; }
                var t = s.Offer[i];
                Image(b, "OCard" + i, "overcharge/card_frame");
                Image(b, "OCardI" + i, "overcharge/" + TinkerArt(t));
                b.Text["OCardN" + i] = Strings.T("oc.tinker." + t);
                b.Text["OCardD" + i] = Strings.T("oc.tinker." + t + ".desc");
                PzaWindow.Props(b, "OCardN" + i, ("TextColour", "0.16 0.1 0.05"));
                PzaWindow.Props(b, "OCardD" + i, ("TextColour", Chalk));
                PzaWindow.Tooltip(b, "BtnOCard" + i, Strings.TF("tip.oc.card", Strings.T("oc.tinker." + t)));
                cards.Add("BtnOCard" + i);
            }
            if (cards.Count > 0) PzaWindow.Enable(b, [.. cards]);
            if (now - s_bannerT > 2.2) { s_banner = Strings.T("oc.banner.pick"); s_bannerT = now - 0.3; }
        }

        BindBanner(b, now);
        BindCoins(b, now);

        // ---- the answers, or a page
        var rows = OverchargeAnswers(purse);
        s_rows.Clear();
        var lines = new List<string>();
        for (int i = 0; i < rows.Count; i++) { lines.Add($"{i + 1}. {rows[i].Caption}"); s_rows.Add(rows[i].Do); }
        if (s_view == View.Rules)
            lines.AddRange(PzaFit.Paragraphs(Window, "Answers", string.Join("\n\n", Enumerable.Range(1, 6).Select(i => Strings.T("oc.rules." + i)))));
        else if (s_view == View.Ledger)
        {
            var led = new Ledger();
            led.Load(pub.Ledger);
            lines.AddRange(Strings.TF("oc.ledger", Strings.Cats(led.Staked), Strings.Cats(led.Paid), Strings.Cats(led.Net)).Split('\n'));
        }
        PzaWindow.Lines(b, "Answers", lines);
    }

    static int s_heatBefore;
    /// <summary>The casino stake as the world last published it.</summary>
    static Stake s_casinoStake = new();

    /// <summary>Buys the casino stake (the world rechecks the money and that none is owned).</summary>
    static void BuyStake(long purse)
    {
        if (s_casinoStake.Owned || purse < Stake.Price) return;
        Send(new TableEvent(s_purse.Queue(-Stake.Price), -Stake.Price, Outcome.StakeBought, Stake.Price, 0) { Tick = Now });
        s_call = Strings.TF("stake.call.bought", Strings.Cats(Stake.Cut));
        Send(new Say(s_dealer, Strings.T("stake.say.bought")) { Tick = Now });
        Sfx.Play("stage_clear");
        Counters.Add("stake.bought");
    }

    static string TinkerArt(Tinker t) => t switch
    {
        Tinker.HiverFuse => "mod_hiver_fuse", Tinker.LogicCore => "mod_logic_core", Tinker.LeakyBattery => "mod_leaky_battery",
        Tinker.ShrineBulb => "mod_shrine_bulb", Tinker.LuckyBone => "mod_lucky_bone", Tinker.MagnetCoil => "mod_magnet_coil",
        Tinker.RustySpring => "mod_rusty_spring", _ => "mod_bent_gear",
    };

    static readonly string[] s_symArt =
        ["sym_cats", "sym_dustwich", "sym_greenfruit", "sym_beep", "sym_beakthing", "sym_packbull", "sym_skeleton", "sym_holyflame", "sym_aicore", "sym_pearl", "sym_fogprince", "sym_crest"];

    /// <summary>Ease out with a small kick back past the stop (0..1 -> 0..1, overshooting a little near the end).</summary>
    static double EaseBack(double u)
    {
        const double c1 = 0.9, c3 = c1 + 1;
        double v = u - 1;
        return 1 + c3 * v * v * v + c1 * v * v;
    }

    /// <summary>A reel's position in stops (falling: the symbols scroll down) at time <paramref name="t"/> after the pull.</summary>
    static double ReelPos(int r, double t)
    {
        if (!s_spinning) return s_oc.Stops[r];
        double tau = t - SpinDelay;
        if (tau <= 0 || s_dist[r] == 0) return s_from[r];
        double u = Math.Clamp(tau / ReelSeconds(r), 0, 1);
        return s_from[r] - s_dist[r] * EaseBack(u);
    }

    static void BindMachine(UiBindings b, Shift s, double now)
    {
        if (ShaderLink.Active && Last("OMachA") is { } shaderAt)
        {
            PublishMachine(b, s, now, shaderAt);
            BindMachineText(b, s, now);
            return;
        }
        Image(b, "OMBack", "overcharge/machine_back");
        Image(b, "OMFrame", "overcharge/machine_frame");
        double t = now - s_spinT0;
        bool lit = !s_spinning && s_hasLast && now - s_settleT < 30;

        // the whole machine shakes after an overload (decaying), moved against the still anchor
        if (Last("OMachA") is { } anchor)
        {
            double st = now - s_overT;
            float dx = 0, dy = 0;
            if (st >= 0 && st < 0.7)
            {
                double amp = anchor.Width * 0.022 * (1 - st / 0.7);
                dx = (float)(amp * Math.Sin(st * 61)); dy = (float)(amp * 0.6 * Math.Cos(st * 47));
            }
            else if (s_spinning && t > SpinDelay && t < SpinSeconds) dy = (float)(anchor.Height * 0.002 * Math.Sin(t * 90));   // the motor hums
            if (dx != 0 || dy != 0) Place(b, "OMach", anchor.X + dx, anchor.Y + dy, anchor.Width, anchor.Height);
        }

        // the reels: four symbols each, moved along the strip; a blur while fast; the winning cells lit
        for (int r = 0; r < 3; r++)
        {
            double p = ReelPos(r, t);
            double speed = s_spinning ? Math.Abs(ReelPos(r, t + 0.02) - p) / 0.02 : 0;
            double fl = Math.Floor(p), f = p - fl;
            int bas = (int)fl;
            var win = Last("OReel" + r);
            for (int k = 0; k < 4; k++)
            {
                int j = k - 1;
                var sym = Reels.Strips[r][Reels.Mod(bas + j)];
                int row = j + 1;   // the row this slot shows when the reel is still (0..2; 3 is below)
                bool hot = lit && f < 1e-6 && row is >= 0 and <= 2 && s_winCells[r, row];
                bool pulse = hot && ((int)((now - s_settleT) / 0.18) % 2 == 0);
                Image(b, $"OS{r}{k}", "overcharge/" + s_symArt[(int)sym] + (pulse ? "_lit" : ""));
                if (win is { } w)
                {
                    float sc = w.Height / WinH;
                    float y = (float)(w.Y + (WinH / 2 + (j - f) * Cell - 24) * sc);
                    Place(b, $"OS{r}{k}", w.X + 2 * sc, y, 48 * sc, 48 * sc);
                }
                if (hot && row <= 2) Image(b, $"OG{r}{row}", "overcharge/cell_win");
                if (row is >= 0 and <= 2) PzaWindow.Tooltip(b, $"OS{r}{k}", Strings.T("oc.sym." + sym));
            }
            if (speed > 4)
            {
                Image(b, "OBl" + r, "overcharge/reel_blur_" + (r + 1));
                PzaWindow.Props(b, "OBl" + r, ("Alpha", F(Math.Clamp((speed - 4) / 30, 0, 0.75))));
            }
        }

        // the neon: idle hum, a chase while the reels run, dark for a moment after an overload
        double ot = now - s_overT;
        string[] tubes = ["c", "a", "r"];
        for (int i = 0; i < 3; i++)
        {
            double alpha = NeonAlpha(i, now, t, lit);
            if (alpha <= 0.01) continue;
            Image(b, "ONeon" + tubes[i], "overcharge/neon_" + tubes[i]);
            PzaWindow.Props(b, "ONeon" + tubes[i], ("Alpha", F(Math.Clamp(alpha, 0, 1))));
        }

        // an overload's sparks and smoke across the glass
        if (ot >= 0 && ot < 1.7)
        {
            string fx = ot < 0.15 ? "fx_crack_arcs" : ot < 0.3 ? "fx_arcs" : ot < 0.5 ? "fx_spark" : ot < 0.95 ? "fx_smoke" : "fx_burnt";
            Image(b, "OOver", "overcharge/" + fx);
            PzaWindow.Props(b, "OOver", ("Alpha", F(ot < 1.2 ? 0.95 : (1.7 - ot) / 0.5 * 0.95)));
        }

        BindMachineText(b, s, now);
    }

    /// <summary>A neon tube's strength (0..1): idle hum, a chase while the reels run, a flash on a win, dark for a moment after an overload.</summary>
    static double NeonAlpha(int i, double now, double t, bool lit)
    {
        double ot = now - s_overT;
        if (ot >= 0 && ot < 1.6) return ot < 1.2 ? (s_ocFx.NextDouble() < 0.12 ? 0.6 : 0) : (ot - 1.2) / 0.4;
        if (s_spinning) return ((int)(t / 0.09) % 3) == i ? 1 : 0.25;
        if (lit && s_last.Gained > 0 && now - s_settleT < 1.2) return ((int)((now - s_settleT) / 0.1) % 2) == 0 ? 1 : 0.4;
        return 0.82 + 0.18 * Math.Sin(now * (2.1 + i * 0.7) + i);
    }

    /// <summary>The machine's words over it, drawn by the interface in both ways: the plate and the pop rising out of the window.</summary>
    static void BindMachineText(UiBindings b, Shift s, double now)
    {
        // the plate: what the last pull made, and the pile at risk
        b.Text["OPlate"] = s.Phase == ShiftPhase.Idle ? Strings.T("oc.plate.idle")
            : s_hasLast && !s_spinning && s_last.Gained > 0 ? Strings.TF("oc.plate.win", Strings.Cats(s_last.Reading.Scrap), s_last.Charge, Strings.Cats(s.Unbanked))
            : Strings.TF("oc.plate", Strings.Cats(s.Unbanked));
        PzaWindow.Props(b, "OPlate", ("TextColour", "0.16 0.1 0.05"));

        // the pop rising out of the window
        double pt = now - s_settleT;
        if (s_hasLast && !s_spinning && s_last.Gained > 0 && pt < 1.3 && Last("OMachA") is { } a)
        {
            float rise = (float)(a.Height * 0.12 * EaseBack(Math.Clamp(pt / 0.5, 0, 1)) + a.Height * 0.04 * pt);
            b.Text["OPop"] = Strings.TF("oc.pop", Strings.Cats(s_last.Gained));
            PzaWindow.Props(b, "OPop", ("TextColour", "0.98 0.9 0.47"), ("Alpha", F(pt < 0.9 ? 1 : (1.3 - pt) / 0.4)));
            Place(b, "OPop", a.X, a.Y + a.Height * 0.35f - rise, a.Width, a.Height * 0.14f);
        }
    }

    static readonly float[] s_shaderState = new float[ShaderLink.Length];
    static readonly string[] s_shaderHidden = ["OMBack", "OReel0", "OReel1", "OReel2", "OMFrame", "ONeonc", "ONeona", "ONeonr", "OOver"];

    /// <summary>The shader machine's frame: the old machine's pictures hidden, its state handed to the pass (ShaderLink; the same reel
    /// positions, win cells and neon as the pictures would show).</summary>
    static void PublishMachine(UiBindings b, Shift s, double now, UiRect at)
    {
        foreach (var id in s_shaderHidden) b.Hidden.Add(id);
        var v = s_shaderState;
        double t = now - s_spinT0;
        bool lit = !s_spinning && s_hasLast && now - s_settleT < 30;
        v[ShaderLink.SRect] = at.X; v[ShaderLink.SRect + 1] = at.Y; v[ShaderLink.SRect + 2] = at.Width; v[ShaderLink.SRect + 3] = at.Height;
        for (int r = 0; r < 3; r++)
        {
            double p = ReelPos(r, t);
            double speed = s_spinning ? Math.Abs(ReelPos(r, t + 0.02) - p) / 0.02 : 0;
            double fl = Math.Floor(p), f = p - fl;
            int bas = (int)fl;
            for (int k = 0; k < 4; k++) v[ShaderLink.SSym + r * 4 + k] = (int)Reels.Strips[r][Reels.Mod(bas + k - 1)];
            v[ShaderLink.SFrac + r] = (float)f;
            v[ShaderLink.SSpeed + r] = (float)speed;
            for (int row = 0; row < 3; row++)
            {
                bool hot = lit && f < 1e-6 && s_winCells[r, row];
                bool pulse = hot && ((int)((now - s_settleT) / 0.18) % 2 == 0);
                v[ShaderLink.SWin + r * 3 + row] = hot ? (pulse ? 2 : 1) : 0;
            }
        }
        for (int i = 0; i < 3; i++) v[ShaderLink.SNeon + i] = (float)Math.Clamp(NeonAlpha(i, now, t, lit), 0, 1);
        double ot = now - s_overT;
        v[ShaderLink.SOverAge] = ot >= 0 && ot < 1.7 ? (float)ot : 99f;
        int heat = s_spinning ? s_heatBefore : s.Heat;
        v[ShaderLink.SHeat] = (float)Math.Clamp((double)heat / Math.Max(1, s.HeatMax), 0, 1);
        v[ShaderLink.SSpin] = s_spinning && t > SpinDelay && t < SpinSeconds ? 1 : 0;
        ShaderLink.Publish(v);
    }

    /// <summary>The banner slams down over the machine, holds, and fades.</summary>
    static void BindBanner(UiBindings b, double now)
    {
        double bt = now - s_bannerT;
        if (s_banner.Length == 0 || bt < 0 || bt > 2.2 || Last("OMachA") is not { } a) return;
        float w = a.Width * 1.44f, h = w * 54f / 240f;
        float x = a.X + (a.Width - w) / 2;
        float y0 = a.Y + a.Height * 0.3f;
        double drop = bt < 0.2 ? 1 - EaseBack(bt / 0.2) : 0;   // falls in from above with a bounce
        float y = y0 - (float)(drop * a.Height * 0.5);
        double alpha = bt < 1.8 ? 1 : (2.2 - bt) / 0.4;
        Image(b, "OBanner", "overcharge/banner_big");
        Place(b, "OBanner", x, y, w, h);
        b.Text["OBannerT"] = s_banner;
        Place(b, "OBannerT", x, y, w, h);
        PzaWindow.Props(b, "OBanner", ("Alpha", F(alpha)));
        PzaWindow.Props(b, "OBannerT", ("TextColour", "0.16 0.1 0.05"), ("Alpha", F(alpha)));
    }

    /// <summary>Cats fly out of the coin slot in arcs, spinning (face, tilted, edge, tilted).</summary>
    static void BindCoins(UiBindings b, double now)
    {
        if (Last("OMachA") is not { } a) return;
        float sz = a.Width * 0.06f;
        float ox = a.X + a.Width * (168f / FaceW), oy = a.Y + a.Height * (199f / FaceH);
        string[] spin = ["coin_face", "coin_tilt", "coin_edge", "coin_tilt"];
        for (int i = 0; i < s_coinCount; i++)
        {
            var (vx, vy, t0) = s_coins[i];
            double ct = now - t0;
            if (ct < 0 || ct > 1.4) continue;
            float x = ox + (float)(vx * a.Width * 0.6 * ct);
            float y = oy - (float)((vy * ct - 1.1 * ct * ct) * a.Height * 0.9);
            Image(b, "OCoin" + i, "overcharge/" + spin[(int)(ct / 0.07 + i) % 4]);
            Place(b, "OCoin" + i, x - sz / 2, y - sz / 2, sz, sz);
            PzaWindow.Props(b, "OCoin" + i, ("Alpha", F(ct < 1.1 ? 1 : (1.4 - ct) / 0.3)));
        }
    }

    #endregion
}
