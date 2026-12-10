// PZA's Cat Crawlers for Meitou: fuzz targets for the casino stake (StakeCore). Author: PZA. Licence: GPLv3 or later. Never shipped.
//   stake.run   random days (forward, standing still, jumps past the back-pay cap), friendly and hostile spells, buys with random purses:
//               a refused buy changes nothing; a buy needs the whole price and happens once; nothing is paid on the day of the buy; a cut is
//               a whole number of days x Cut, at most MaxBackDays' worth, and none while hostile; the total paid equals the sum of the cuts
//               and never exceeds (days owned) x Cut
//   stake.save  Save / Load round trips at every point; nasty lists load as no stake and never throw
using PZA.CatCrawlers;
using PZA.MeitouUi.Fuzz;

static class StakeFuzz
{
    public static PzaFuzz.TargetDef[] Targets =>
    [
        new("stake.run", 3000, Run, fz =>
        {
            foreach (var rule in new[] { "bought", "refused_short", "refused_owned", "cut", "backpay_capped", "hostile", "same_day" })
                fz.Expect(fz.Counted(rule) > 0, $"rule '{rule}' never fired (a rule that never fires is a failed test)");
        }),
        new("stake.save", 3000, SaveLoad, fz => fz.Expect(fz.Counted("bad_refused") > 0, "no nasty stake was refused")),
    ];

    static void Run(PzaFuzz fz)
    {
        var s = new Stake();
        long day = fz.Int(0, 50 - 1), sum = 0;
        for (int step = 0; step < 60; step++)
        {
            int op = fz.Below(10);
            if (op < 2)
            {
                long purse = fz.Below(3) == 0 ? Stake.Price - 1 - fz.Below(1000) : Stake.Price + fz.Below(100_000);
                var before = s.Save();
                bool ok = s.Buy(day, purse);
                if (!ok)
                {
                    fz.Count(s.Owned ? "refused_owned" : "refused_short");
                    fz.Expect(before.SequenceEqual(s.Save()), "a refused buy changed the stake");
                    continue;
                }
                fz.Count("bought");
                fz.Expect(purse >= Stake.Price && s.Since == day && s.PaidThrough == day, "a buy below the price, or on the wrong day");
                fz.Expect(s.Collect(day, true) == 0, "a cut on the day of the buy");
                continue;
            }
            long jump = op < 6 ? 1 : op < 8 ? 0 : fz.Int(2, 20 - 1);
            day += jump;
            bool friendly = fz.Below(4) != 0;
            long through = s.PaidThrough;
            bool owned = s.Owned;
            long pay = s.Collect(day, friendly);
            if (!owned || day <= through)
            {
                if (owned) fz.Count("same_day");
                fz.Expect(pay == 0, "a cut with nothing due");
                continue;
            }
            long due = Math.Min(day - through, Stake.MaxBackDays);
            if (day - through > Stake.MaxBackDays) fz.Count("backpay_capped");
            if (!friendly) { fz.Count("hostile"); fz.Expect(pay == 0, "a cut while hostile"); }
            else { fz.Count("cut"); fz.Expect(pay == due * Stake.Cut, $"a cut of {pay} for {due} days"); }
            fz.Expect(s.PaidThrough == day, "the days were not settled");
            sum += pay;
            fz.Expect(s.TotalPaid == sum, "the total paid is not the sum of the cuts");
            fz.Expect(s.TotalPaid <= (s.PaidThrough - s.Since) * Stake.Cut, "paid more than its days");
        }
    }

    static void SaveLoad(PzaFuzz fz)
    {
        var s = new Stake();
        long day = fz.Int(0, 30 - 1);
        if (fz.Below(3) != 0) s.Buy(day, Stake.Price);
        for (int i = 0; i < fz.Int(0, 12 - 1); i++) { day += fz.Int(0, 9 - 1); s.Collect(day, fz.Below(4) != 0); }
        var saved = s.Save();
        var back = new Stake();
        fz.Expect(back.Load(saved) && back.Save().SequenceEqual(saved), "a saved stake did not load back the same");

        // a nasty list: random lengths and numbers, or a good one nudged
        long[] bad = fz.Below(2) == 0
            ? [.. Enumerable.Range(0, fz.Int(0, 8 - 1)).Select(_ => (long)fz.Int(-5, 400_000 - 1))]
            : [.. saved];
        if (bad.Length == 5 && fz.Below(2) == 0) bad[fz.Below(5)] += fz.Int(1, 3 - 1) * (fz.Below(2) == 0 ? 1 : -1);
        var odd = new Stake();
        bool loaded = odd.Load(bad);
        if (!loaded)
        {
            fz.Count("bad_refused");
            fz.Expect(!odd.Owned && odd.TotalPaid == 0, "a refused list left a stake");
            return;
        }
        fz.Expect(odd.Save().SequenceEqual(bad), "a list that loaded does not save back the same");
        fz.Expect(odd.TotalPaid <= (odd.PaidThrough - odd.Since) * Stake.Cut && odd.Since >= 0, "a loaded stake that does not add up");
    }
}
