// PZA's Cat Crawlers for Meitou: a stake in the Tech Hunter Casino (2026-11-28, user: "it should be an exorbitant amount of cats and should
// net the player a fat daily cut for the investment"). Author: PZA. Licence: GPLv3 or later.
// The building itself is not for sale (a bought town building is emptied: its tables and stools would go); the cashier sells a partner's
// stake instead. The casino stays the Tech Hunters', and pays the partner a cut each game day. No game types here (fuzzed).
namespace PZA.CatCrawlers;

/// <summary>The player's stake in the casino: bought once, then a cut each game day.</summary>
public sealed class Stake
{
    /// <summary>What the stake costs (cats).</summary>
    public const long Price = 250_000;
    /// <summary>The cut a day (cats): the stake pays for itself in 100 game days.</summary>
    public const long Cut = 2_500;
    /// <summary>At most this many missed days are paid at once (a long sleep or wait); older days pass unpaid.</summary>
    public const long MaxBackDays = 7;

    /// <summary>Whether the player owns the stake.</summary>
    public bool Owned { get; private set; }
    /// <summary>The game day it was bought.</summary>
    public long Since { get; private set; }
    /// <summary>The last game day settled (paid, or passed while the Tech Hunters were hostile).</summary>
    public long PaidThrough { get; private set; }
    /// <summary>Everything the stake has paid so far (cats).</summary>
    public long TotalPaid { get; private set; }

    /// <summary>Buys the stake on <paramref name="today"/> with <paramref name="purse"/> cats; false (nothing changes) when owned already,
    /// short of the price or on a negative day. The first cut comes the next day.</summary>
    public bool Buy(long today, long purse)
    {
        if (Owned || purse < Price || today < 0) return false;
        Owned = true;
        Since = today;
        PaidThrough = today;
        return true;
    }

    /// <summary>Settles the days since the last one up to <paramref name="today"/>: the cats to pay (at most <see cref="MaxBackDays"/> days'
    /// worth); 0 when none is due, and 0 while <paramref name="friendly"/> is false (those days pass unpaid).</summary>
    public long Collect(long today, bool friendly)
    {
        if (!Owned || today <= PaidThrough) return 0;
        long days = Math.Min(today - PaidThrough, MaxBackDays);
        PaidThrough = today;
        if (!friendly) return 0;
        long pay = days * Cut;
        TotalPaid += pay;
        return pay;
    }

    /// <summary>The stake as numbers for the save: format 1, owned, since, paid through, total paid.</summary>
    public long[] Save() => [1, Owned ? 1 : 0, Since, PaidThrough, TotalPaid];

    /// <summary>Loads <see cref="Save"/>'s numbers; false (and no stake) for anything that does not add up.</summary>
    public bool Load(long[]? a)
    {
        Owned = false;
        Since = 0;
        PaidThrough = 0;
        TotalPaid = 0;
        if (a is not { Length: 5 } || a[0] != 1 || a[1] is not (0 or 1)) return false;
        if (a[1] == 0) return a[2] == 0 && a[3] == 0 && a[4] == 0;
        if (a[2] < 0 || a[3] < a[2] || a[4] < 0 || a[4] % Cut != 0 || a[4] / Cut > a[3] - a[2]) return false;
        (Owned, Since, PaidThrough, TotalPaid) = (true, a[2], a[3], a[4]);
        return true;
    }

    /// <summary>A stake read from a published list (no stake for null or a bad list).</summary>
    public static Stake From(long[]? a)
    {
        var s = new Stake();
        s.Load(a);
        return s;
    }
}
