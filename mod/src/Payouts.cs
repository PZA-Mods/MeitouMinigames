// PZA's Cat Crawlers for Meitou. Author: PZA. Licence: GPLv3 or later.
// The server's check on a remote seat's money (multiplayer). The cards are dealt in each player's own window, so a server cannot replay a
// hand; what it can do is hold every TableEvent to the table's own rules (no game types: fuzzed in tests/fuzz):
//   a stake       one of the stakes that game offers, while that game's table is open (a new stake ends the last one unpaid);
//   a payout      only after a stake of the same game, once, and never more than that game can pay on that stake:
//                   Cat Crawlers   Took <= the house limit's last ride (HouseLimit x 6) and <= stake x 6^chain
//                   Looter's Rights  RaidCarried <= every loot card in the dust, at the stake's unit
//                   Arm wrestling  WrestleWon = 2 x stake, WrestleRefund = the stake
//                   Overcharge     ShiftPaid <= Shift.Cap
//                   Sanjin         SanjinWon <= 2 x stake
//   in between    Lick / Girl / Dryout / Tie / RaidBust move no money.
// Single player and a server's own host (seat 0) are never checked: their game is the server.
namespace PZA.CatCrawlers;

public static class Payouts
{
    /// <summary>Sanjin's stakes (CrawlWindow.Sanjin s_stakes) and its pack price.</summary>
    public static readonly long[] SanjinStakes = [100, 250, 500];

    /// <summary>Every loot card's units in a fresh dust (the most one raid can carry).</summary>
    public static long RaidMaxUnits => RaidCards.Loot.Sum(d => (long)RaidCards.Copies(d) * RaidCards.Value(d));

    /// <summary>null: the event is taken (and <paramref name="escrow"/> moved on); else why it is refused (nothing changes).</summary>
    public static string? Check(bool open, TableGame game, ref (Outcome Kind, long Cats, int Tier) escrow, Outcome outcome, long cats, int chain)
    {
        if (!open) return "no table open";
        switch (outcome)
        {
            // ---- stakes: money in, from a stake the game offers
            case Outcome.Dealt:
                if (game != TableGame.CatCrawlers) return "not a Cat Crawlers table";
                if (!Table.Stakes.Contains((int)Math.Clamp(-cats, 0, int.MaxValue)) || cats >= 0) return "not a stake the table takes";
                return Stake(ref escrow, outcome, -cats, 0);
            case Outcome.RaidAnte:
                if (game != TableGame.LootersRights) return "not a Looter's Rights table";
                if (!Raid.Stakes.Contains((int)Math.Clamp(-cats, 0, int.MaxValue)) || cats >= 0) return "not a stake the table takes";
                return Stake(ref escrow, outcome, -cats, 0);
            case Outcome.WrestleStake:
                if (game != TableGame.ArmWrestling) return "not an arm-wrestling table";
                if (chain < 1 || chain > WrestleTiers.Count || !WrestleTiers.StakesOf(chain).Contains((int)Math.Clamp(-cats, 0, int.MaxValue)) || cats >= 0)
                    return "not a stake that tier takes";
                return Stake(ref escrow, outcome, -cats, chain);
            case Outcome.ShiftBought:
                if (game != TableGame.Overcharge) return "not an Overcharge machine";
                if (cats != -Shift.Price) return "not the shift's price";
                return Stake(ref escrow, outcome, Shift.Price, 0);
            case Outcome.SanjinStake:
                if (game != TableGame.Sanjin) return "not a Sanjin table";
                if (!SanjinStakes.Contains(-cats) || cats >= 0) return "not a stake the table takes";
                return Stake(ref escrow, outcome, -cats, 0);
            case Outcome.SanjinPack:
                return game == TableGame.Sanjin && cats == -SanjinPouch.PackPrice ? null : "not the pack's price";
            case Outcome.StakeBought:
                return game == TableGame.Overcharge && cats == -CatCrawlers.Stake.Price ? null : "not the casino stake's price";

            // ---- no money
            case Outcome.Lick or Outcome.Girl or Outcome.Dryout or Outcome.Tie or Outcome.RaidBust:
                if (cats != 0) return "this outcome moves no money";
                if (outcome is Outcome.Dryout or Outcome.Tie or Outcome.RaidBust) escrow = default;   // the stake is lost: nothing to pay
                return null;

            // ---- payouts: after a stake of that game, once, within what it can pay
            case Outcome.Took:
                return Pay(ref escrow, Outcome.Dealt, cats, s => Math.Min(Table.HouseLimit * (Crawl.Ranks - 1), Ride(s, chain)));
            case Outcome.RaidCarried:
                return Pay(ref escrow, Outcome.RaidAnte, cats, s => s * Raid.UnitPerStake / 100 * RaidMaxUnits);
            case Outcome.WrestleWon:
                return escrow.Kind == Outcome.WrestleStake && cats == 2 * escrow.Cats ? Paid(ref escrow) : "not twice the bout's stake";
            case Outcome.WrestleRefund:
                return escrow.Kind == Outcome.WrestleStake && cats == escrow.Cats ? Paid(ref escrow) : "not the bout's stake";
            case Outcome.ShiftPaid:
                return Pay(ref escrow, Outcome.ShiftBought, cats, _ => Shift.Cap);
            case Outcome.SanjinWon:
                return Pay(ref escrow, Outcome.SanjinStake, cats, s => 2 * s);
        }
        return "not a table event";
    }

    /// <summary>The most <paramref name="stake"/> can grow to in <paramref name="chain"/> licks (each pays at most x6).</summary>
    static long Ride(long stake, int chain)
    {
        long pot = stake;
        for (int i = 0; i < Math.Clamp(chain, 1, 16) && pot < long.MaxValue / 8; i++) pot *= Crawl.Ranks - 1;
        return pot;
    }

    static string? Stake(ref (Outcome Kind, long Cats, int Tier) escrow, Outcome kind, long cats, int tier)
    {
        escrow = (kind, cats, tier);   // a new stake ends the last one unpaid (an Overcharge shift that banked nothing sends no payout)
        return null;
    }

    static string? Pay(ref (Outcome Kind, long Cats, int Tier) escrow, Outcome stake, long cats, Func<long, long> most)
    {
        if (escrow.Kind != stake) return "no stake of this game in play";
        if (cats <= 0 || cats > most(escrow.Cats)) return $"more than the game pays on a {escrow.Cats}-cat stake";
        return Paid(ref escrow);
    }

    static string? Paid(ref (Outcome Kind, long Cats, int Tier) escrow)
    {
        escrow = default;
        return null;
    }
}
