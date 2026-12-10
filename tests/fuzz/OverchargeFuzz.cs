// PZA's Cat Crawlers for Meitou: fuzz targets for Overcharge (OverchargeCore). Author: PZA. Licence: GPLv3 or later. Never shipped.
//   overcharge.maths  the brute force over all 25^3 windows of the base machine: the scrap sum, the hit count and the heat / crest
//                     distributions equal docs/overcharge-maths.md's numbers (and tools/balance/overcharge_maths.py's), and the heat
//                     distribution equals its closed form C(3,k) 3^k 22^(3-k); every strip holds the documented symbol counts
//   overcharge.shift  random shifts (random pulls, vents, picks, skips, leaves, refused actions, random tinker mods): a refused action
//                     changes nothing; a pull's gain is its scrap x the charge before it; the heat never ends above the heat cap; an
//                     overload empties the unbanked pile and drops the heat to 0; banked scrap never shrinks in a shift; an offer never
//                     repeats a mod or offers one already wired; the payout is min(Cap, banked x rate / 1000) and never negative
//   overcharge.save   Save / Load round trips at every point; nasty saves load as an idle machine and never throw
using PZA.CatCrawlers;
using PZA.MeitouUi.Fuzz;

static class OverchargeFuzz
{
    public static PzaFuzz.TargetDef[] Targets =>
    [
        new("overcharge.maths", 1, Maths),
        new("overcharge.shift", 3000, ShiftRun, fz =>
        {
            foreach (var rule in new[] { "pull", "overload", "vent", "cooled", "bonus", "held", "bone", "pick", "skip", "quota_met", "quota_missed",
                         "cashout", "capped", "leave", "refused", "leaky", "fuse", "spring" })
                fz.Expect(fz.Counted(rule) > 0, $"rule '{rule}' never fired (a rule that never fires is a failed test)");
        }),
        new("overcharge.save", 3000, SaveLoad, fz => fz.Expect(fz.Counted("bad_refused") > 0, "no nasty save was refused")),
    ];

    static void Maths(PzaFuzz fz)
    {
        long sum = 0, hits = 0;
        var heat = new long[6];
        var crest = new long[6];
        var none = Array.Empty<Tinker>();
        for (int a = 0; a < Reels.Length; a++)
        for (int b = 0; b < Reels.Length; b++)
        for (int c = 0; c < Reels.Length; c++)
        {
            var r = Pay.Read(Reels.Window([a, b, c]), none);
            sum += r.Scrap;
            if (r.Scrap > 0) hits++;
            heat[1 + r.Cores]++;
            crest[r.Crests]++;
        }
        fz.Expect(sum == 28715, $"scrap over all windows {sum}, the maths says 28715 (E = 5743/3125 a pull)");
        fz.Expect(hits == 4755, $"winning windows {hits}, the maths says 4755");
        long[] want = [0, 10648, 4356, 594, 27, 0];
        for (int k = 0; k < 6; k++)
        {
            fz.Expect(heat[k] == want[k], $"heat +{k} in {heat[k]} windows, the maths says {want[k]}");
        }
        for (int k = 0; k <= 3; k++)
        {
            long closed = Choose(3, k) * Pow(3, k) * Pow(22, 3 - k);
            fz.Expect(heat[k + 1] == closed, $"heat +{k + 1}: {heat[k + 1]} windows, the closed form C(3,{k}) 3^{k} 22^{3 - k} = {closed}");
            fz.Expect(crest[k] == closed, $"crests {k}: {crest[k]} windows, the closed form {closed}");
        }
        int[] counts = [5, 4, 4, 2, 2, 2, 1, 1, 1, 1, 1, 1];
        foreach (var strip in Reels.Strips)
        {
            fz.Expect(strip.Length == Reels.Length, "a strip is not 25 stops");
            for (int s = 0; s < 12; s++) fz.Expect(strip.Count(x => (int)x == s) == counts[s], $"a strip holds {strip.Count(x => (int)x == s)} x {(Sym)s}, the maths says {counts[s]}");
        }
        fz.Count("brute_force");
    }

    static long Choose(int n, int k) => k == 0 ? 1 : Choose(n, k - 1) * (n - k + 1) / k;
    static long Pow(long b, int e) { long r = 1; while (e-- > 0) r *= b; return r; }

    static void ShiftRun(PzaFuzz fz)
    {
        var s = new Shift();
        // some shifts start from a loaded one with mods already wired and a big bank (the cap, the bone, the leaky battery)
        if (fz.Chance(0.3))
        {
            long mods = 0;
            foreach (var t in Shift.Wired) if (fz.Chance(0.4)) mods |= 1L << (int)t;
            long banked = fz.Chance(0.3) ? fz.Int(1000, 5000) : fz.Int(0, 300);
            s.Load([Shift.Format, (long)ShiftPhase.Pulling, fz.Below(Shift.Rounds), fz.Int(1, Shift.PullsPerRound), 0, 0, 0, banked, 0, 0, 0, 2, mods, 0, 0, 0]);
        }
        else
        {
            long purse = fz.Chance(0.1) ? fz.Int(0, 99) : fz.Int(100, 100000);
            var before = s.Save();
            long take = s.Start(purse);
            if (purse < Shift.Price) { fz.Expect(take == 0 && s.Save().SequenceEqual(before), "a short purse bought a shift"); fz.Count("refused"); return; }
            fz.Expect(take == Shift.Price, $"a shift took {take}, not the price");
        }
        if (s.Mods.Contains(Tinker.LeakyBattery)) fz.Count("leaky");
        long lastBanked = s.BankedShift + s.BankedRound;
        Func<int> next = () => fz.Chance(0.05) ? fz.IntNasty(int.MinValue, int.MaxValue) : fz.Int(0, 1000);
        for (int step = 0; step < 200 && s.Phase != ShiftPhase.Idle; step++)
        {
            switch (s.Phase)
            {
                case ShiftPhase.Pulling:
                {
                    if (fz.Chance(0.05))
                    {
                        // refused actions in the middle of a round
                        var snap = s.Save();
                        fz.Expect(!s.Pick(fz.Int(-3, 5)) && s.CashOut() == 0 && s.Start(1_000_000) == 0, "a refused action was taken");
                        fz.Expect(s.Save().SequenceEqual(snap), "a refused action changed the shift");
                        fz.Count("refused");
                    }
                    if (fz.Chance(0.03)) { fz.Expect(s.Leave(), "leaving a pulling shift was refused"); fz.Count("leave"); break; }
                    int heatBefore = s.Heat, charge = s.Charge;
                    bool leaky = s.Mods.Contains(Tinker.LeakyBattery);
                    fz.Expect(charge == Math.Max(leaky ? 2 : 1, 1 + heatBefore), $"charge {charge} at heat {heatBefore}");
                    var r = s.Pull(next);
                    fz.Expect(r.Ok, "a pull while pulling was refused");
                    fz.Count("pull");
                    fz.Expect(r.Gained == (long)r.Reading.Scrap * charge, $"a pull gained {r.Gained}, not scrap {r.Reading.Scrap} x charge {charge}");
                    fz.Expect(r.Reading.Scrap >= 0 && r.Gained >= 0, "a pull lost scrap");
                    fz.Expect(s.Heat <= s.HeatMax && s.Heat >= 0, $"heat {s.Heat} outside 0..{s.HeatMax}");
                    if (r.Overloaded)
                    {
                        fz.Count("overload");
                        fz.Expect(s.Unbanked == 0 && (r.RoundOver || s.Heat == 0), "an overload left scrap or heat");
                        if (r.BoneSaved) fz.Count("bone");
                    }
                    if (r.Cooled) fz.Count("cooled");
                    if (r.Reading.Bonus) fz.Count("bonus");
                    if (r.Held) fz.Count("held");
                    if (s.Mods.Contains(Tinker.HiverFuse) && r.Reading.Scrap > 0) fz.Count("fuse");
                    if (s.Mods.Contains(Tinker.RustySpring)) fz.Count("spring");
                    if (r.RoundOver) fz.Count(r.QuotaMet ? "quota_met" : "quota_missed");
                    if (!r.RoundOver && !r.Overloaded && fz.Chance(s.Heat >= 7 ? 0.6 : 0.1))
                    {
                        long pile = s.Unbanked, bankedBefore = s.BankedRound;
                        if (s.Vent()) { fz.Count("vent"); fz.Expect(s.Heat == 0 && s.Unbanked == 0 && s.BankedRound == bankedBefore + pile, "a vent did not bank the pile"); }
                    }
                    break;
                }
                case ShiftPhase.Picking:
                {
                    fz.Expect(s.Offer.Length is > 0 and <= 3 && s.Offer.Distinct().Count() == s.Offer.Length, "an offer repeats a mod");
                    fz.Expect(!s.Offer.Any(s.Mods.Contains), "an offer holds a wired mod");
                    var snap = s.Save();
                    fz.Expect(!s.Pick(s.Offer.Length) && s.Pull(next).Ok == false && !s.Vent(), "an action other than a pick was taken while picking");
                    fz.Expect(s.Save().SequenceEqual(snap), "a refused pick changed the shift");
                    int i = fz.Chance(0.15) ? -1 : fz.Below(s.Offer.Length);
                    int had = s.Mods.Count;
                    fz.Expect(s.Pick(i), "a pick was refused");
                    fz.Count(i < 0 ? "skip" : "pick");
                    fz.Expect(s.Mods.Count == had + (i < 0 ? 0 : 1) && s.Mods.Distinct().Count() == s.Mods.Count, "a pick did not wire exactly one new mod");
                    break;
                }
                case ShiftPhase.Over:
                {
                    long banked = s.BankedShift, want = Math.Min(Shift.Cap, banked * Shift.RatePermille / 1000);
                    long pay = s.CashOut();
                    fz.Expect(pay == want && pay >= 0 && pay <= Shift.Cap, $"cashed out {pay} for {banked} scrap, want {want}");
                    if (banked * Shift.RatePermille / 1000 > Shift.Cap) fz.Count("capped");
                    fz.Expect(s.Phase == ShiftPhase.Idle && s.CashOut() == 0, "a shift cashed out twice");
                    fz.Count("cashout");
                    break;
                }
            }
            long nowBanked = s.BankedShift + s.BankedRound;
            if (s.Phase != ShiftPhase.Idle) { fz.Expect(nowBanked >= lastBanked, $"banked scrap shrank {lastBanked} -> {nowBanked}"); lastBanked = nowBanked; }
        }
    }

    static void SaveLoad(PzaFuzz fz)
    {
        var s = new Shift();
        s.Start(1000);
        Func<int> next = () => fz.Int(0, 1000);
        for (int i = fz.Int(0, 40); i > 0 && s.Phase != ShiftPhase.Idle; i--)
        {
            if (s.Phase == ShiftPhase.Pulling) { s.Pull(next); if (fz.Chance(0.2)) s.Vent(); }
            else if (s.Phase == ShiftPhase.Picking) s.Pick(fz.Below(s.Offer.Length + 1) - 1);
            else s.CashOut();
        }
        var a = s.Save();
        var b = new Shift();
        fz.Expect(b.Load(a) && b.Save().SequenceEqual(a), "a saved shift did not load back the same");
        // nasty saves
        var bad = a.ToArray();
        switch (fz.Below(5))
        {
            case 0: bad[fz.Below(bad.Length)] = fz.Chance(0.5) ? -fz.Int(1, 1000) : long.MaxValue; break;
            case 1: bad = [.. bad.Take(fz.Below(bad.Length))]; break;
            case 2: bad[0] = 99; break;
            case 3: bad[12] = -1; break;
            default: bad[fz.Below(bad.Length)] = fz.IntNasty(int.MinValue, int.MaxValue); break;
        }
        var c = new Shift();
        bool ok;
        try { ok = c.Load(bad); } catch (Exception e) { fz.Expect(false, $"a nasty save threw {e.GetType().Name}"); return; }
        if (!ok)
        {
            fz.Count("bad_refused");
            fz.Expect(c.Phase == ShiftPhase.Idle && c.Payout == 0 && c.Mods.Count == 0, "a refused save left a shift behind");
        }
        else fz.Expect(c.Heat <= c.HeatMax && c.BankedShift >= 0, "a loaded save holds an impossible shift");
    }
}
