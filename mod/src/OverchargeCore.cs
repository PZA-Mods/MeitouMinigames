// PZA's Cat Crawlers for Meitou. Author: PZA. Licence: GPLv3 or later.
// Overcharge (slice 1, 2026-11-28): the Tech Hunters' scrap-built slot machine at the Flats Lagoon casino. The rules only: no game
// types here, so the fuzz harness uses it alone. Definitions and the exact numbers: docs/overcharge-maths.md; the brute force and the
// balance runner: tools/balance/overcharge_maths.py (this file must match it; the fuzz target overcharge.maths recomputes its numbers).
//
// A SHIFT is bought for Price cats: up to Rounds rounds of PullsPerRound pulls against the Guild quota.
//   A pull stops three reels (25 stops each); the window shows each stop with its neighbours above and below (3 x 3).
//   Five lines (three rows, two diagonals) pay SCRAP: three of a kind (the Fog Prince is wild; three wilds pay as Pearls), or a plain
//     Cats pair from the left. Three or more guild crests anywhere add the Guild bonus.
//   CHARGE = 1 + heat before the pull: the pull's scrap times the charge goes on the round's UNBANKED pile.
//   HEAT then rises by 1 + the AI Cores in view; exactly two crests cool it by 2. Heat above HeatMax OVERLOADS: the unbanked pile is
//     lost and the heat drops to 0. VENT banks the pile and drops the heat to 0. The round's last pull vents by itself.
//   A round that banks its quota goes on: the player picks one of three TINKER MODS for the rest of the shift. A missed quota (or the
//     last round) ends the shift. CASH OUT turns the shift's banked scrap into cats at RatePermille / 1000 a scrap, at most Cap.
// Money never moves here: Start says what to take, CashOut what to pay; the caller queues both.
namespace PZA.CatCrawlers;

public enum Sym { Cats, Dustwich, Greenfruit, Beep, BeakThing, PackBull, Skeleton, HolyFlame, AICore, Pearl, FogPrince, Crest }
public enum ShiftPhase { Idle, Pulling, Picking, Over }

/// <summary>The tinker mods wired into the machine for the rest of a shift (the first seven; the other five art cards come later).</summary>
public enum Tinker
{
    None,
    /// <summary>Cats pay double (three of a kind and the pair).</summary>
    HiverFuse,
    /// <summary>After a winning pull the middle reel holds its stop.</summary>
    LogicCore,
    /// <summary>The charge is never below 2, but the machine overloads above heat 8.</summary>
    LeakyBattery,
    /// <summary>Holy Flame lines pay triple.</summary>
    ShrineBulb,
    /// <summary>Once a round, an overload keeps half the unbanked pile.</summary>
    LuckyBone,
    /// <summary>Every crest in view counts twice.</summary>
    MagnetCoil,
    /// <summary>The first pull after a vent (or a round's start) adds no heat of its own (AI Cores still heat).</summary>
    RustySpring,
}

public static class Reels
{
    public const int Length = 25;
    public const int Wild = (int)Sym.FogPrince, Scatter = (int)Sym.Crest;
    /// <summary>Three strips: each holds Cats 5, Dustwich 4, Greenfruit 4, Beep / Beak Thing / Pack Bull 2, the rest 1, in its own order.</summary>
    public static readonly Sym[][] Strips =
    [
        S(0, 1, 3, 0, 2, 8, 0, 4, 1, 11, 2, 0, 5, 6, 1, 3, 2, 0, 10, 4, 7, 5, 1, 9, 2),
        S(1, 0, 2, 4, 0, 6, 3, 1, 11, 0, 2, 5, 1, 9, 0, 3, 2, 8, 4, 0, 1, 10, 5, 7, 2),
        S(2, 0, 5, 1, 7, 0, 3, 2, 10, 4, 1, 0, 8, 2, 5, 11, 0, 1, 6, 3, 2, 0, 9, 4, 1),
    ];
    static Sym[] S(params int[] a) => [.. a.Select(i => (Sym)i)];

    /// <summary>Scrap for three of a kind on a line (Pearl for three wilds; nothing for the wild or the crest themselves).</summary>
    public static int Pay3(Sym s) => s switch
    {
        Sym.Cats => 4, Sym.Dustwich or Sym.Greenfruit => 6, Sym.Beep or Sym.BeakThing or Sym.PackBull => 15,
        Sym.Skeleton or Sym.HolyFlame or Sym.AICore => 40, Sym.Pearl => 100, _ => 0,
    };
    public const int CatsPair = 1, GuildBonus = 25, CrestCool = 2;

    /// <summary>The five lines as (reel, row) triples: rows 0-2, then the two diagonals.</summary>
    public static readonly (int Reel, int Row)[][] Lines =
    [
        [(0, 0), (1, 0), (2, 0)], [(0, 1), (1, 1), (2, 1)], [(0, 2), (1, 2), (2, 2)], [(0, 0), (1, 1), (2, 2)], [(0, 2), (1, 1), (2, 0)],
    ];

    /// <summary>window[reel, row]: the stop's symbol in the middle row, its neighbours above and below (the strip wraps).</summary>
    public static Sym[,] Window(ReadOnlySpan<int> stops)
    {
        var w = new Sym[3, 3];
        for (int r = 0; r < 3; r++)
        {
            int s = Mod(stops[r]);
            for (int d = -1; d <= 1; d++) w[r, d + 1] = Strips[r][Mod(s + d)];
        }
        return w;
    }
    public static int Mod(int v) => ((v % Length) + Length) % Length;
}

/// <summary>What one pull's window is worth before the charge (the brute force sums these).</summary>
public readonly record struct Reading(int Scrap, int LinesWon, int Cores, int Crests, bool Bonus, int FlameLines);

public static class Pay
{
    /// <summary>One line: three of a kind (wild stands in), three wilds as Pearls, or Cats, Cats, other from the left. Crests never pay on a line.</summary>
    public static int Line(Sym a, Sym b, Sym c, IReadOnlyCollection<Tinker> mods)
    {
        if (a == Sym.Crest || b == Sym.Crest || c == Sym.Crest) return 0;
        Sym? only = null;
        bool same = true;
        foreach (var s in (ReadOnlySpan<Sym>)[a, b, c])
        {
            if (s == Sym.FogPrince) continue;
            if (only is null) only = s;
            else if (only != s) { same = false; break; }
        }
        int fuse = mods.Contains(Tinker.HiverFuse) ? 2 : 1;
        if (same)
        {
            var kind = only ?? Sym.Pearl;
            int p = Reels.Pay3(kind);
            if (kind == Sym.Cats) p *= fuse;
            if (kind == Sym.HolyFlame && mods.Contains(Tinker.ShrineBulb)) p *= 3;
            return p;
        }
        return a == Sym.Cats && b == Sym.Cats ? Reels.CatsPair * fuse : 0;
    }

    public static Reading Read(Sym[,] w, IReadOnlyCollection<Tinker> mods)
    {
        int scrap = 0, won = 0, flames = 0;
        foreach (var ln in Reels.Lines)
        {
            var (a, b, c) = (w[ln[0].Reel, ln[0].Row], w[ln[1].Reel, ln[1].Row], w[ln[2].Reel, ln[2].Row]);
            int p = Line(a, b, c, mods);
            if (p > 0) { scrap += p; won++; if (a is Sym.HolyFlame || b is Sym.HolyFlame || c is Sym.HolyFlame) flames++; }
        }
        int cores = 0, crests = 0;
        foreach (var s in w) { if (s == Sym.AICore) cores++; else if (s == Sym.Crest) crests++; }
        if (mods.Contains(Tinker.MagnetCoil)) crests *= 2;
        bool bonus = crests >= 3;
        if (bonus) scrap += Reels.GuildBonus;
        return new(scrap, won, cores, crests, bonus, flames);
    }
}

/// <summary>One shift at the machine. Every refused action changes nothing.</summary>
public sealed class Shift
{
    public const int Price = 100, Rounds = 3, PullsPerRound = 12, Cap = 2500;
    /// <summary>Cats per 1000 scrap at the cage. Rebalanced 2026-11-30 (user: "the payout? Absolutely abysmal and no point in playing"): 0.8 cats a
    /// scrap, quotas 15 / 50 / 120, 12 pulls a round, cap 2,500. tools/balance/overcharge_maths.py: careful play (vent at heat 7-9) returns more
    /// than the price on average and about half the shifts beat it; reckless play (vent at 3-4) still loses. Table: docs/overcharge-maths.md.</summary>
    public const int RatePermille = 800;
    public static readonly int[] Quotas = [15, 50, 120];
    /// <summary>The mods a round's pick may offer (in this order for the save).</summary>
    public static readonly Tinker[] Wired = [Tinker.HiverFuse, Tinker.LogicCore, Tinker.LeakyBattery, Tinker.ShrineBulb, Tinker.LuckyBone, Tinker.MagnetCoil, Tinker.RustySpring];

    public readonly record struct PullResult(bool Ok, int[] Stops, Reading Reading, int Charge, long Gained, int HeatAfter, bool Cooled,
        bool Overloaded, long Lost, bool BoneSaved, bool Held, bool RoundOver, bool QuotaMet, bool ShiftOver);

    public ShiftPhase Phase { get; private set; } = ShiftPhase.Idle;
    public int Round { get; private set; }            // 0-based
    public int PullsLeft { get; private set; }
    public int Heat { get; private set; }
    public long Unbanked { get; private set; }
    public long BankedRound { get; private set; }
    public long BankedShift { get; private set; }
    /// <summary>What the round just ended banked (for the quota board between rounds).</summary>
    public long LastRoundBanked { get; private set; }
    public List<Tinker> Mods { get; } = [];
    public Tinker[] Offer { get; private set; } = [];
    public int[] Stops { get; private set; } = [0, 0, 0];
    bool _lastWon, _freshHeat, _boneUsed;

    public int HeatMax => Mods.Contains(Tinker.LeakyBattery) ? 8 : 10;
    public int Charge => Math.Max(Mods.Contains(Tinker.LeakyBattery) ? 2 : 1, 1 + Heat);
    public int Quota => Quotas[Math.Clamp(Round, 0, Rounds - 1)];
    public long Payout => Math.Min(Cap, BankedShift * RatePermille / 1000);
    public bool CanStart => Phase == ShiftPhase.Idle;

    /// <summary>Buys a shift: the cats to take (Price), or 0 when refused (not idle, or the purse is short).</summary>
    public long Start(long purse)
    {
        if (!CanStart || purse < Price) return 0;
        Phase = ShiftPhase.Pulling;
        Round = 0; BankedShift = 0; Mods.Clear(); Offer = [];
        StartRound();
        return Price;
    }

    void StartRound()
    {
        PullsLeft = PullsPerRound; Heat = 0; Unbanked = 0; BankedRound = 0; _lastWon = false; _freshHeat = true; _boneUsed = false;
    }

    /// <summary>One pull: three numbers from <paramref name="next"/> stop the reels (the middle reel holds after a win with the Logic Core).</summary>
    public PullResult Pull(Func<int> next)
    {
        if (Phase != ShiftPhase.Pulling || PullsLeft <= 0) return default;
        int[] stops = [Reels.Mod(next()), Reels.Mod(next()), Reels.Mod(next())];
        bool held = Mods.Contains(Tinker.LogicCore) && _lastWon;
        if (held) stops[1] = Stops[1];
        Stops = stops;
        var r = Pay.Read(Reels.Window(stops), Mods);
        int charge = Charge;
        long gained = (long)r.Scrap * charge;
        Unbanked += gained;
        int own = Mods.Contains(Tinker.RustySpring) && _freshHeat ? 0 : 1;
        Heat += own + r.Cores;
        bool cooled = r.Crests == 2;
        if (cooled) Heat = Math.Max(0, Heat - Reels.CrestCool);
        _freshHeat = false;
        _lastWon = r.Scrap > 0;
        bool over = false, bone = false;
        long lost = 0;
        if (Heat > HeatMax)
        {
            over = true;
            if (Mods.Contains(Tinker.LuckyBone) && !_boneUsed) { _boneUsed = true; bone = true; BankedRound += Unbanked / 2; lost = Unbanked - Unbanked / 2; }
            else lost = Unbanked;
            Unbanked = 0; Heat = 0; _freshHeat = true;
        }
        PullsLeft--;
        bool roundOver = PullsLeft == 0, met = false, shiftOver = false;
        if (roundOver) (met, shiftOver) = EndRound(next);
        return new(true, stops, r, charge, gained, Heat, cooled, over, lost, bone, held, roundOver, met, shiftOver);
    }

    /// <summary>Banks the unbanked pile and drops the heat to 0. False (nothing changes) when not pulling or nothing to vent.</summary>
    public bool Vent()
    {
        if (Phase != ShiftPhase.Pulling || (Unbanked == 0 && Heat == 0)) return false;
        BankedRound += Unbanked; Unbanked = 0; Heat = 0; _freshHeat = true;
        return true;
    }

    (bool Met, bool ShiftOver) EndRound(Func<int> next)
    {
        BankedRound += Unbanked; Unbanked = 0; Heat = 0;
        LastRoundBanked = BankedRound;
        BankedShift += BankedRound; BankedRound = 0;   // moved, not copied: the round's bank is the shift's now
        bool met = LastRoundBanked >= Quota;
        if (!met || Round >= Rounds - 1) { Phase = ShiftPhase.Over; Offer = []; return (met, true); }
        var pool = Wired.Where(t => !Mods.Contains(t)).ToList();
        var offer = new List<Tinker>();
        while (offer.Count < 3 && pool.Count > 0)
        {
            int i = (int)((uint)next() % (uint)pool.Count);
            offer.Add(pool[i]); pool.RemoveAt(i);
        }
        Offer = [.. offer];
        Phase = offer.Count > 0 ? ShiftPhase.Picking : ShiftPhase.Pulling;
        Round++;
        if (Phase == ShiftPhase.Pulling) StartRound();
        return (true, false);
    }

    /// <summary>Wires in the offered mod at <paramref name="index"/> (or skips with -1) and starts the next round.</summary>
    public bool Pick(int index)
    {
        if (Phase != ShiftPhase.Picking || index < -1 || index >= Offer.Length) return false;
        if (index >= 0) Mods.Add(Offer[index]);
        Offer = [];
        Phase = ShiftPhase.Pulling;
        StartRound();
        return true;
    }

    /// <summary>Ends an over shift: the cats to pay (never above Cap), and the machine is idle again. 0 when there is no shift to cash.</summary>
    public long CashOut()
    {
        if (Phase != ShiftPhase.Over) return 0;
        long pay = Payout;
        Phase = ShiftPhase.Idle; BankedShift = 0; Mods.Clear(); Offer = [];
        return pay;
    }

    /// <summary>Walking away mid-shift: what is banked so far counts (the unbanked pile is lost) and the shift is over, ready to cash.</summary>
    public bool Leave()
    {
        if (Phase is ShiftPhase.Idle or ShiftPhase.Over) return false;
        BankedShift += BankedRound; BankedRound = 0; Unbanked = 0; Heat = 0; Offer = [];
        Phase = ShiftPhase.Over;
        return true;
    }

    // ---- save: [Format, phase, round, pullsLeft, heat, unbanked, bankedRound, bankedShift, stops x3, flags, mods bitmask, offer x3] ----
    public const long Format = 1;

    public long[] Save()
    {
        long mods = 0;
        foreach (var t in Mods) mods |= 1L << (int)t;
        long flags = (_lastWon ? 1 : 0) | (_freshHeat ? 2 : 0) | (_boneUsed ? 4 : 0);
        var off = new long[3];
        for (int i = 0; i < 3; i++) off[i] = i < Offer.Length ? (long)Offer[i] : 0;
        return [Format, (long)Phase, Round, PullsLeft, Heat, Unbanked, BankedRound, BankedShift, Stops[0], Stops[1], Stops[2], flags, mods, .. off];
    }

    /// <summary>Loads a saved shift; anything out of range loads as an idle machine (false). A shift is never lost to a bad number: the
    /// banked scrap of a readable save is kept even when its round state is not.</summary>
    public bool Load(IReadOnlyList<long>? a)
    {
        var fresh = new Shift();
        try
        {
            if (a is null || a.Count != 16 || a[0] != Format) throw new InvalidDataException();
            if (a[1] is < 0 or > 3 || a[2] is < 0 or >= Rounds || a[3] is < 0 or > PullsPerRound || a[4] is < 0 or > 12) throw new InvalidDataException();
            if (a[5] < 0 || a[6] < 0 || a[7] < 0 || a[5] > 1L << 40 || a[6] > 1L << 40 || a[7] > 1L << 40) throw new InvalidDataException();
            for (int i = 8; i < 11; i++) if (a[i] is < 0 or >= Reels.Length) throw new InvalidDataException();
            if (a[11] is < 0 or > 7) throw new InvalidDataException();
            long allowed = Wired.Aggregate(0L, (m, t) => m | 1L << (int)t);
            if ((a[12] & ~allowed) != 0) throw new InvalidDataException();
            var phase = (ShiftPhase)a[1];
            var offer = new List<Tinker>();
            for (int i = 13; i < 16; i++)
            {
                if (a[i] == 0) continue;
                var t = (Tinker)a[i];
                if (!Wired.Contains(t) || offer.Contains(t) || (a[12] & 1L << (int)t) != 0) throw new InvalidDataException();
                offer.Add(t);
            }
            if ((phase == ShiftPhase.Picking) != (offer.Count > 0)) throw new InvalidDataException();
            if (phase == ShiftPhase.Pulling && a[3] == 0) throw new InvalidDataException();
            Phase = phase; Round = (int)a[2]; PullsLeft = (int)a[3]; Heat = (int)a[4];
            Unbanked = a[5]; BankedRound = a[6]; BankedShift = a[7];
            Stops = [(int)a[8], (int)a[9], (int)a[10]];
            _lastWon = (a[11] & 1) != 0; _freshHeat = (a[11] & 2) != 0; _boneUsed = (a[11] & 4) != 0;
            Mods.Clear();
            foreach (var t in Wired) if ((a[12] & 1L << (int)t) != 0) Mods.Add(t);
            Offer = [.. offer];
            if (Heat > HeatMax) throw new InvalidDataException();
            return true;
        }
        catch (InvalidDataException)
        {
            Phase = fresh.Phase; Round = 0; PullsLeft = 0; Heat = 0; Unbanked = 0; BankedRound = 0; BankedShift = 0;
            Stops = [0, 0, 0]; _lastWon = _freshHeat = _boneUsed = false; Mods.Clear(); Offer = [];
            return false;
        }
    }
}
