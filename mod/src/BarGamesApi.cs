// PZA's Cat Crawlers for Meitou. Author: PZA. Licence: GPLv3 or later.
// What other mods may read of the bar tables (asked for by TWR's author, 2026-11-25: titles from the ledger and the wrestling record,
// and a host's game left uninterrupted). Read it by name, so your mod does not depend on this one:
//   var t = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "PZACatCrawlers.Meitou")?.GetType("PZA.CatCrawlers.BarGamesApi");
//   int version = (int)t.GetField("Version").GetValue(null);                       // 1
//   var totals = t.GetProperty("Totals").GetValue(null);                           // a BarTotals: its properties by name (Net, WrestleWon, ...)
//   bool busy = (bool)t.GetMethod("IsBusy").Invoke(null, [characterId]);          // a host at an open table: leave him be
// Version 1: Totals, IsBusy(CharacterId), BusyNow, Changes. Version 2 (2026-11-28): Pad(caller, input), a controller press for the
// arm-wrestling bout (PZA's WASD & Controller Support), and Totals.BeatHundredGuardian. Version 3 (2026-12-02): Ledger(), Wrestling(),
// AtTable(CharacterId) (read-only dictionaries / table check for reflection callers; IsBusy/AtTable now cover both dealer and player),
// and Totals.Dryouts. Version 4 (2026-12-23): RegisterHost(characterRecordId, game), so another mod's own character can host a table.
// Members are never removed or changed; a later version adds members.
// The values are set in this mod's serial steps and swapped whole: read them from any thread.
using Meitou.Simulation;

namespace PZA.CatCrawlers;

/// <summary>The player's record at the bar tables (this save's).</summary>
/// <param name="Hands">Cat Crawlers hands dealt.</param>
/// <param name="Licks">Calls won.</param>
/// <param name="Girls">Long shots won ("gets the girl").</param>
/// <param name="BestChain">The longest hot chain.</param>
/// <param name="BiggestPot">The biggest pot taken home.</param>
/// <param name="Raids">Looter's Rights raids gone out on.</param>
/// <param name="RaidBusts">Raids busted.</param>
/// <param name="RaidBest">The most cats carried home from one raid.</param>
/// <param name="Staked">All cats staked at every table.</param>
/// <param name="Paid">All cats paid out at every table.</param>
/// <param name="WrestleWon">Arm-wrestling bouts won.</param>
/// <param name="WrestleLost">Arm-wrestling bouts lost.</param>
/// <param name="BeatRetainer">The Shek Retainer beaten at least once.</param>
/// <param name="BeatWarrior">The Shek Warrior beaten at least once.</param>
/// <param name="BeatChampion">The Admag champion beaten at least once (the Flats Lagoon casino's table, since 2026-11-28).</param>
/// <param name="BeatHundredGuardian">The Hundred Guardian (the casino's top challenger) beaten at least once (Version 2).</param>
/// <param name="ShekRespect">Shek Kingdom relation earned at the arm-wrestling table (capped at 15).</param>
/// <param name="Dryouts">Cat Crawlers hands lost to a dryout or tie (Version 3).</param>
public sealed record BarTotals(long Hands, long Licks, long Girls, long BestChain, long BiggestPot, long Raids, long RaidBusts, long RaidBest,
    long Staked, long Paid, long WrestleWon, long WrestleLost, bool BeatRetainer, bool BeatWarrior, bool BeatChampion, int ShekRespect,
    bool BeatHundredGuardian = false, long Dryouts = 0)
{
    /// <summary>Cats won (negative: lost) at all the tables.</summary>
    public long Net => Paid - Staked;

    public static readonly BarTotals Empty = new(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, false, false, false, 0);
}

public static class BarGamesApi
{
    public const int Version = 4;

    /// <summary>
    /// v2: a controller press for the table (PZA's WASD & Controller Support calls it, on the host's thread, while this mod's window is on top).
    /// input: "up" | "down" | "left" | "right" | "a" | "x" | "y". During an arm-wrestling bout the D-pad's left / up / right are the three
    /// prompts, A is PUSH, X is BRACE, Y is HOLD PUSH. True when the press was used here; false leaves it to the caller (its list walk,
    /// its A on the highlighted answer).
    /// </summary>
    public static bool Pad(string caller, string input)
    {
        try { return CrawlWindow.PadInput(input); }
        catch (Exception e) { Log.Few("pad.throw", $"pad from {caller}: {e.GetType().Name}: {e.Message}"); return false; }
    }

    /// <summary>
    /// v4: every character of the record <paramref name="characterRecordId"/> hosts <paramref name="game"/>: "CatCrawlers" | "LootersRights" |
    /// "ArmWrestling". The right-click row and the table then work on them as on this mod's own hosts. For a talk line that opens the table,
    /// give the player's reply the dialogue effect 1001 or 1002: either one opens the game of the character being talked to. Your mod brings
    /// the character, seats them and writes that talk. At the table they say this mod's own lines, and arm wrestling is still against the Shek
    /// challengers, with Shek Kingdom respect for a first win.
    /// Call it once at load, from any thread, and load after this mod: "loadAfter": ["pza.catcrawlers"] in your meitou.json (apiVersion 2).
    /// It is not saved. True when they host that game now (asked for twice: still true). False: an unknown game, no record, or a record that
    /// already hosts another game (this mod's own included).
    /// </summary>
    public static bool RegisterHost(string characterRecordId, string game)
    {
        bool ok = GuestHosts.Add(characterRecordId, game);
        Log.Few("host.register", $"host from another mod: {characterRecordId} -> {game}: {(ok ? "ok" : "refused")}", 20);
        return ok;
    }

    static volatile BarTotals s_totals = BarTotals.Empty;
    static volatile CharacterId[] s_busy = [];
    static volatile bool s_loaded;
    static int s_changes;

    /// <summary>The player's record (this save's; empty on the title screen).</summary>
    public static BarTotals Totals => s_totals;

    /// <summary>The characters at an open table now (the dealer and the player sitting with them).</summary>
    public static IReadOnlyList<CharacterId> BusyNow => s_busy;

    /// <summary>A character at an open table now (dealer or player): criers, bar talk and errands should leave them be until the table closes.</summary>
    public static bool IsBusy(CharacterId id) => !id.IsNone && Array.IndexOf(s_busy, id) >= 0;

    /// <summary>v3: alias of <see cref="IsBusy"/> — whether <paramref name="character"/> is dealing or playing at an open table now.</summary>
    public static bool AtTable(CharacterId character) => IsBusy(character);

    /// <summary>v3: the squad's ledger totals as a dictionary (Hands, Licks, Dryouts, Girls, BestChain, BiggestPot, Staked, Paid, Net,
    /// Raids, RaidBusts, RaidBest). Empty when no game is loaded.</summary>
    public static IReadOnlyDictionary<string, long> Ledger()
    {
        if (!s_loaded) return new Dictionary<string, long>();
        var t = s_totals;
        return new Dictionary<string, long>
        {
            ["Hands"] = t.Hands, ["Licks"] = t.Licks, ["Dryouts"] = t.Dryouts, ["Girls"] = t.Girls, ["BestChain"] = t.BestChain,
            ["BiggestPot"] = t.BiggestPot, ["Staked"] = t.Staked, ["Paid"] = t.Paid, ["Net"] = t.Net,
            ["Raids"] = t.Raids, ["RaidBusts"] = t.RaidBusts, ["RaidBest"] = t.RaidBest,
        };
    }

    /// <summary>v3: the squad's arm-wrestling record as a dictionary (Won, Lost, RespectGiven, and Tier1..Tier4 = 1 once that tier has been
    /// beaten). Empty when no game is loaded.</summary>
    public static IReadOnlyDictionary<string, long> Wrestling()
    {
        if (!s_loaded) return new Dictionary<string, long>();
        var t = s_totals;
        return new Dictionary<string, long>
        {
            ["Won"] = t.WrestleWon, ["Lost"] = t.WrestleLost, ["RespectGiven"] = t.ShekRespect,
            ["Tier1"] = t.BeatRetainer ? 1 : 0, ["Tier2"] = t.BeatWarrior ? 1 : 0,
            ["Tier3"] = t.BeatChampion ? 1 : 0, ["Tier4"] = t.BeatHundredGuardian ? 1 : 0,
        };
    }

    /// <summary>Goes up each time Totals or BusyNow change (poll it to see that something did).</summary>
    public static int Changes => s_changes;

    /// <summary>CrawlSystem's serial step.</summary>
    internal static void Publish(BarTotals totals, CharacterId[] busy)
    {
        bool changed = !s_loaded || !Equals(totals, s_totals) || !busy.AsSpan().SequenceEqual(s_busy);
        s_totals = totals;
        s_busy = busy;
        s_loaded = true;
        if (changed) Interlocked.Increment(ref s_changes);
    }

    /// <summary>The live world was disposed (back to the title screen).</summary>
    internal static void Clear()
    {
        bool changed = s_loaded || !Equals(BarTotals.Empty, s_totals) || s_busy.Length > 0;
        s_loaded = false;
        s_totals = BarTotals.Empty;
        s_busy = [];
        if (changed) Interlocked.Increment(ref s_changes);
    }
}
