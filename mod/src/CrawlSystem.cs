// PZA's Cat Crawlers for Meitou. Author: PZA. Licence: GPLv3 or later.
// The table's side in the world: a tick system (registered at SystemAnchor.End). Everything that touches the world happens here, in the
// serial steps, from queued commands (MeitouClient docs/modding.md "Determinism contract": no World access outside the tick, outside
// input through Enqueue). The cards themselves are not world state: the window deals them (CrawlWindow), and only their money comes here.
//   OpenTable      a right-click row on a dealer: checked here (a dealer record, awake, one of the selected people close), then published
//   CloseTable     the player stood up
//   TableEvent     cats to take or pay (clamped: the purse never goes below 0) and the hand's outcome for the ledger
//   TableState     the table as numbers, so the save holds the hand in play and the crawl
//   Say            a speech bubble over the dealer or the player (the calls are heard in the world, not only in the window)
// Each slow step it publishes the player's money and, while a table is open, checks the dealer is still awake and someone is still close.
// Saved (IModSaveData, the mod's sidecar; vanilla saves stay byte-exact): the ledger and the table. A save that does not add up loads
// as an empty table (CrawlCore) and never pays out.
using System.Numerics;
using Meitou.Modding;
using Meitou.Simulation;

namespace PZA.CatCrawlers;

/// <summary>TooFar: the line the dealer says when nobody stands close (chosen by the host, so the tick rolls nothing).</summary>
public sealed record OpenTable(CharacterId Dealer, CharacterId[] Players, string TooFar, TableGame GameOverride = TableGame.None) : SimCommand
{
    /// <summary>How far the one who sits may be from the dealer (Range; a slot machine's stool is farther from the cashier: SlotReach).</summary>
    public float Reach { get; init; } = CrawlSystem.Range;
}
/// <summary>Bye: the dealer's parting line ("" for none).</summary>
public sealed record CloseTable(string Bye) : SimCommand;
public sealed record TableEvent(long Seq, long Cats, Outcome Outcome, long Pot, int Chain) : SimCommand;
public sealed record TableState(long[] Table) : SimCommand;
/// <summary>The Hub's raid as numbers (Raid.Save), so the save holds a raid in play.</summary>
public sealed record RaidState(long[] Raid) : SimCommand;
/// <summary>Overcharge's shift as numbers (Shift.Save), so the save holds a shift in play.</summary>
public sealed record ShiftState(long[] Shift) : SimCommand;
/// <summary>Sanjin's match as numbers (SanjinMatch.Save), so the save holds a match in play.</summary>
public sealed record SanjinState(long[] Sanjin) : SimCommand;
/// <summary>Sanjin's Card Pouch as numbers (SanjinPouch.Save), so the player's x/59 collection persists in the sidecar save.</summary>
public sealed record SanjinPouchState(long[] Pouch) : SimCommand;
public sealed record Say(CharacterId Who, string Text) : SimCommand;

/// <summary>What the window reads (immutable; swapped whole).</summary>
public sealed record Published(int World, long Money, long Applied, bool Open, CharacterId Dealer, CharacterId Player, int Opened, string Closed,
    long[]? Table, long[] Ledger, float Distance, string DealerName = "", string PlayerName = "", TableGame Game = TableGame.None, long[]? Raid = null,
    float PlayerStrength = 1, float PlayerToughness = 1, string PlayerRace = "", bool ArmHurt = false, long[]? Wrestle = null,
    bool AtCasino = false, long[]? Shift = null, long[]? Stake = null, long[]? Sanjin = null, long[]? SanjinPouch = null);

/// <summary>The tables' side in the world. <paramref name="data"/> / <paramref name="population"/>: the Shady Dealer's spawn at the Hub (null: no spawn).</summary>
public sealed partial class CrawlSystem(Meitou.Simulation.Population.PopulationData? data = null, Meitou.Simulation.Population.PopulationSystem? population = null,
    Meitou.Simulation.Production.ProductionSystem? seats = null, Meitou.Data.Gameplay.FactionRelations? relations = null)
    : ITickSystem, IModSaveData, IWorldReady, IDisposable
{
    /// <summary>How close one of the player's people must stand to the dealer (world units, the agent channel's "m"; two people 20 apart stand a few steps from each other).</summary>
    public const float Range = 50;
    /// <summary>They may drift this far before the table closes.</summary>
    public const float LeaveRange = 100;
    /// <summary>Shek Arm Wrestling's table (slice 1, in work): false until its window is built.</summary>
    public static bool WrestleTableReady = true;

    static int s_worlds;
    /// <summary>What the window reads when no world is live (the title screen): world 0, so the window resets and closes.</summary>
    static Published NoWorld() => new(0, 0, 0, false, CharacterId.None, CharacterId.None, 0, "", null, new Ledger().Save(), 0);
    static volatile Published s_pub = NoWorld();
    public static Published Pub => s_pub;
    /// <summary>The live world's CrawlSystem and its talk hand-off queue (WorldSlot: a load makes the new world live before the old one is
    /// disposed; a seat asked for in the old world is never taken in the new one).</summary>
    static readonly WorldSlot<CrawlSystem, (CharacterId Dealer, CharacterId Player)> s_slot = new();

    /// <summary>The dealer's own "yes" in conversation (DealerTalk, in DialogueSystem's serial input step): seat the player in this same step.</summary>
    public static void SeatFromTalk(CharacterId dealer, CharacterId player)
    {
        if (!s_slot.Enqueue((dealer, player))) Counters.Add("open.from_talk_no_world");
    }

    /// <summary>The world is ready (a new game or a load, before its first tick): this one is live; publish at once, so a load made while
    /// paused shows this world's table, not the last one's; and hold the Shady Dealer again (the hold is not saved).</summary>
    public void Ready(World world, bool fromSave)
    {
        int dropped = s_slot.Ready(this);
        if (dropped > 0) { Counters.Add("world.talk_dropped"); Log.Line($"world {_world}: {dropped} seat(s) asked for in the last world dropped"); }
        foreach (var h in _hosts) h.Ready(world);
        _dirty = true;
        Publish(world);
        Counters.Add(fromSave ? "world.ready_load" : "world.ready_new");
    }

    /// <summary>The world is disposed. On a load the new world is already live and nothing changes; on the way to the title screen this was
    /// the live world: the window is told there is none, so it closes and does not come back with this world's table.</summary>
    public void Dispose()
    {
        if (!s_slot.Disposed(this)) return;
        s_pub = NoWorld();
        BarGamesApi.Clear();
        Counters.Add("world.disposed_live");
    }

    readonly int _world = Interlocked.Increment(ref s_worlds);
    readonly Ledger _ledger = new();
    long[]? _table, _raid, _shift, _sanjin, _sanjinPouch;
    readonly Stake _stake = new();
    TableGame _game;
    readonly Meitou.Simulation.Population.PopulationData? _data = data;
    readonly Meitou.Data.Gameplay.FactionRelations? _relations = relations;
    readonly TableHost[] _hosts = [.. Hosts.All.Select(h => new TableHost(h, data, population, seats))];
    long _applied;
    bool _open;
    CharacterId _dealer = CharacterId.None;
    bool _atCasino;
    CharacterId[] _players = [];
    int _opened;
    string _closed = "";
    bool _dirty = true;
    float _distance;

    public void Inputs(World world, IReadOnlyList<SimCommand> commands)
    {
        while (s_slot.TryTake(this, out var seat))
        {
            Counters.Add("open.from_talk");
            Open(world, new OpenTable(seat.Dealer, [seat.Player], "") { Tick = world.Tick });
            _dirty = true;
        }
        foreach (var c in commands)
        {
            switch (c)
            {
                case OpenTable o: Open(world, o); break;
                case CloseTable x:
                    if (_open)
                    {
                        if (x.Bye.Length > 0 && Awake(world, _dealer, out _, out _)) world.Bark(_dealer, x.Bye);
                        Close("left");
                    }
                    break;
                case TableEvent e: Apply(world, e); break;
                case TableState s: _table = s.Table; break;
                case RaidState s: _raid = s.Raid; break;
                case ShiftState s: _shift = s.Shift; break;
                case SanjinState s: _sanjin = s.Sanjin; break;
                case SanjinPouchState s: _sanjinPouch = s.Pouch; break;
                case WrestleResult r: Settle(world, r); break;
                case Say s:
                    if (s.Text.Length > 0 && world.Characters.TryResolveNext(s.Who, out _)) world.Bark(s.Who, s.Text.Length > 160 ? s.Text[..160] : s.Text);
                    break;
                default: continue;
            }
            _dirty = true;
        }
        Publish(world);
    }

    public void SlowWorld(World world)
    {
        foreach (var h in _hosts)
        {
            h.Keep(world);
            h.Tend(world, _open && _game == h.Spec.Game);
        }
        PayCut(world);
        SlotStools(world);
        if (_open)
        {
            if (!Awake(world, _dealer, out var at, out string why)) Close("dealer_" + why);
            else
            {
                _distance = Nearest(world, at, out _);
                if (_distance > LeaveRange) Close("walked_away");
            }
            _dirty = true;
        }
        Publish(world);
    }

    CharacterId Player() => _players.Length > 0 ? _players[0] : CharacterId.None;

    // ---- the casino's slot machines (2026-12-05, user: "you cannot interact with any of them"): Meitou gives mods no right-click row on a
    // town's plain furniture, so each machine has a stool (Casino Slot Stool, PZACatCrawlers.mod); a right click on it is Meitou's own Sit.
    // One of yours sitting on one (its operate site is the stool's seat id, and it is on the seat) opens Overcharge with the cashier as the
    // house, once per sitting down: stand up and sit again to open it again.
    public const string SlotStoolRecord = "59-PZACatCrawlers.mod";
    /// <summary>The stools are 53 to 72 from the cashier's place (TableHost.CasinoCashier.StandAt), farther than Range; LeaveRange is 100.</summary>
    public const float SlotReach = 90;
    // CharacterCold.OperateSite, found by name (the mod must still load where a Meitou lacks it: the stools then do nothing)
    static readonly System.Reflection.PropertyInfo? s_operateSite =
        typeof(Meitou.Simulation.CharacterCold).GetProperty("OperateSite");
    readonly HashSet<int> _slotSitters = [];
    long _nextSlotLook;

    void SlotStools(World world)
    {
        if (s_operateSite is null || world.Tick < _nextSlotLook) return;
        _nextSlotLook = world.Tick + (long)MathF.Max(1, MathF.Round(0.5f / Math.Max(1e-3f, world.TickSeconds)));
        var table = world.Characters;
        var seated = new HashSet<int>();
        foreach (var seat in world.Fixtures.SeatSpots)
        {
            if (seat.Record != SlotStoolRecord) continue;
            for (int s = 0; s < table.HighWater; s++)
            {
                if (!table.Next[s].Alive || table.Cold(s) is not { IsPlayer: true } cold) continue;
                if (s_operateSite.GetValue(cold) as string != seat.Id || Vector3.DistanceSquared(table.Next[s].Position, seat.Position) > 4f) continue;
                seated.Add(s);
                if (_slotSitters.Contains(s)) continue;
                Counters.Add("slot.sat");
                if (_open) { Counters.Add("slot.table_busy"); continue; }
                var cashier = Cashier(world);
                if (cashier.IsNone) { Counters.Add("slot.no_cashier"); Log.Few("slot.nocashier", "slot stool: nobody in the cashier's cage, no shift to work"); continue; }
                Log.Line($"slot stool: player slot {s} sat at {seat.Id}: Overcharge opens");
                Open(world, new OpenTable(cashier, [table.IdOf(s)], "", TableGame.Overcharge) { Tick = world.Tick, Reach = SlotReach });
                _dirty = true;
            }
        }
        _slotSitters.Clear();
        _slotSitters.UnionWith(seated);
    }

    /// <summary>The casino's cashier: the nearest character the casino's Overcharge belongs to (ShadyDealer.GameAt), within 200 of her place.</summary>
    static CharacterId Cashier(World world)
    {
        var table = world.Characters;
        var place = Hosts.CasinoCashier.StandAt ?? default;
        float best = 200f;
        var found = CharacterId.None;
        for (int s = 0; s < table.HighWater; s++)
        {
            if (!table.Next[s].Alive || table.Cold(s) is not { } c || c.IsPlayer) continue;
            if (ShadyDealer.GameAt(c.RecordId, table.Next[s].Position) != TableGame.Overcharge) continue;
            float d = Vector3.Distance(table.Next[s].Position, place);
            if (d < best) (best, found) = (d, table.IdOf(s));
        }
        return found;
    }

    void Publish(World world)
    {
        var player = Player();
        CharacterId[] busy = !_open ? [] :
            !_dealer.IsNone && !player.IsNone && player != _dealer ? [_dealer, player] :
            !_dealer.IsNone ? [_dealer] :
            !player.IsNone ? [player] : [];
        BarGamesApi.Publish(new BarTotals(_ledger.Hands, _ledger.Licks, _ledger.Girls, _ledger.BestChain, _ledger.BiggestPot, _ledger.Raids,
            _ledger.RaidBusts, _ledger.RaidBest, _ledger.Staked, _ledger.Paid, _wrestle.Won, _wrestle.Lost, _wrestle.FirstWin[0], _wrestle.FirstWin[1],
            _wrestle.FirstWin[2], _wrestle.RespectGiven, _wrestle.FirstWin[3], _ledger.Dryouts), busy);
        long money = world.Player.Money;
        var p = s_pub;
        if (!_dirty && p.World == _world && p.Money == money) return;
        _dirty = false;
        s_pub = new Published(_world, money, _applied, _open, _dealer, _players.Length > 0 ? _players[0] : CharacterId.None, _opened, _closed, _table,
            _ledger.Save(), _distance, world.Characters.NameOf(_dealer).Trim(), _players.Length > 0 ? world.Characters.NameOf(_players[0]).Trim() : "", _game, _raid)
        {
            Wrestle = _wrestle.Save(),
            AtCasino = _atCasino,
            Shift = _shift,
            Stake = _stake.Save(),
            Sanjin = _sanjin,
            SanjinPouch = _sanjinPouch,
        };
        // the one at the table (arm wrestling: his Strength / Toughness for the bout, his race for the arm pictures, a hurt arm)
        if (_players.Length > 0 && world.Characters.TryResolveNext(_players[0], out int ps) && world.Characters.Cold(ps) is { } pc)
        {
            var arm = RightArm(pc);
            s_pub = s_pub with
            {
                PlayerStrength = pc.Stats?.Strength ?? 1,
                PlayerToughness = pc.Stats?.Toughness ?? 1,
                PlayerRace = pc.Race?.Name ?? "",
                ArmHurt = arm is not null && arm.Flesh - arm.Stun < arm.Flesh * 0.75f,
            };
        }
    }

    void Open(World world, OpenTable o)
    {
        Counters.Add("open.asked");
        var table = world.Characters;
        if (o.Dealer.IsNone)
        {
            // the F10 row: the nearest dealer to the first of the selected people
            float best = float.MaxValue;
            var found = CharacterId.None;
            if (o.Players.Length > 0 && table.TryResolveNext(o.Players[0], out int me))
            {
                var here = table.Next[me].Position;
                for (int s = 0; s < table.HighWater; s++)
                {
                    if (table.Cold(s) is not { } c || c.IsPlayer || ShadyDealer.GameAt(c.RecordId, table.Next[s].Position) == TableGame.None) continue;
                    float dd = Vector3.Distance(table.Next[s].Position, here);
                    if (dd < best) (best, found) = (dd, table.IdOf(s));
                }
            }
            if (found.IsNone) { Counters.Add("open.refused.no_dealer"); Log.Few("open.none", "table refused: no dealer (Swamper Casino Dealer, Shady Dealer) in the loaded world"); return; }
            o = o with { Dealer = found };
        }
        if (!Awake(world, o.Dealer, out var at, out string why) || table.Cold(Slot(world, o.Dealer)) is not { } cold
            || ShadyDealer.GameAt(cold.RecordId, at) == TableGame.None || cold.IsPlayer)
        {
            Counters.Add("open.refused.dealer");
            Log.Few("open.dealer", $"table refused: not a dealer who can deal ({why})");
            return;
        }
        _players = [.. o.Players.Where(p => table.TryResolveNext(p, out int s) && table.Cold(s) is { IsPlayer: true })];
        float d = Nearest(world, at, out var who);
        if (_players.Length == 0 || d > o.Reach)
        {
            Counters.Add("open.refused.far");
            Log.Few("open.far", $"table refused: nobody of yours within {o.Reach:0} of the dealer (nearest {d:0})");
            if (o.TooFar.Length > 0) world.Bark(o.Dealer, o.TooFar);
            return;
        }
        var resolvedGame = o.GameOverride != TableGame.None ? o.GameOverride : ShadyDealer.GameOf(table.Cold(Slot(world, o.Dealer))!.RecordId);
        if (resolvedGame == TableGame.ArmWrestling && !WrestleTableReady)
        {
            // slice 1 in work: the arm-wrestling window is not built yet; never show the card table for the Shek
            Counters.Add("open.refused.wrestle_not_ready");
            Log.Few("open.wrestle", "table refused: arm wrestling is not playable in this build yet");
            return;
        }
        if (resolvedGame == TableGame.ArmWrestling && !ArmReady(world, who))
        {
            // a stump, a crushed right arm or one that is down: the Shek refuses, and no stake is taken (a prosthetic is welcome)
            Counters.Add("open.refused.arm");
            Log.Line("table refused: the right arm of the one who would sit does not work");
            world.Bark(o.Dealer, Strings.T("wrestle.no_arm"));
            return;
        }
        // the one who sits is the nearest; they are first in the list (their face, their speech bubbles)
        _players = [who, .. _players.Where(p => p != who)];
        _open = true;
        _dealer = o.Dealer;
        _game = resolvedGame;
        // the casino's tables (its Shek offers the tougher tiers 3-4): the host stands within 500 of the casino
        var hp = table.Next[Slot(world, o.Dealer)].Position;
        _atCasino = Vector2.Distance(new Vector2(hp.X, hp.Z), Hosts.CasinoCenter) < 500f;
        _distance = d;
        _opened++;
        _closed = "";
        Counters.Add("open.ok");
        Log.Line($"table open: {_game}, dealer slot {o.Dealer.Slot}, player slot {who.Slot}, distance {d:0.0}");
    }

    void Close(string why)
    {
        _open = false;
        _closed = why;
        Counters.Add("close." + why);
        Log.Line($"table closed: {why}");
    }

    // ---- the Wasteland's telling (TWR) and what other mods may read (BarGamesApi), 2026-11-27

    readonly MomentCap _cap = new();   // at most MomentCap.PerDay stories a game day to The Wasteland Remembers

    static long Day(World world) => (long)Math.Floor(Math.Max(0, world.GameHours) / 24.0);

    void Apply(World world, TableEvent e)
    {
        if (e.Seq <= _applied) { Counters.Add("event.stale"); return; }   // a command queued twice, or from before a load
        _applied = e.Seq;
        long before = world.Player.Money;
        // the stake: bought only whole (the world's money rechecked here, never clamped into a cheap stake)
        if (e.Outcome == Outcome.StakeBought && (e.Cats != -Stake.Price || !_stake.Buy(Day(world), before)))
        {
            Counters.Add("stake.refused");
            return;
        }
        long after = Math.Max(0, before + e.Cats);
        world.Player.Money = after;
        if (after != before + e.Cats) { Counters.Add("event.clamped"); Log.Few("clamp", $"purse clamped at 0 (had {before}, asked {e.Cats})"); }
        var (biggestPot, bestChain, raidBest) = (_ledger.BiggestPot, _ledger.BestChain, _ledger.RaidBest);   // before this outcome: for BarMoments
        switch (e.Outcome)
        {
            case Outcome.Dealt: _ledger.Hands++; _ledger.Staked += before - after; break;
            case Outcome.Lick: _ledger.Licks++; _ledger.BestChain = Math.Max(_ledger.BestChain, e.Chain); break;
            case Outcome.Girl:
                _ledger.Licks++; _ledger.Girls++; _ledger.BestChain = Math.Max(_ledger.BestChain, e.Chain);
                break;
            case Outcome.Dryout or Outcome.Tie: _ledger.Dryouts++; break;
            case Outcome.Took:
                _ledger.Paid += after - before;
                _ledger.BiggestPot = Math.Max(_ledger.BiggestPot, e.Pot);
                break;
            case Outcome.RaidAnte: _ledger.Raids++; _ledger.Staked += before - after; break;
            case Outcome.RaidCarried:
                _ledger.Paid += after - before; _ledger.RaidBest = Math.Max(_ledger.RaidBest, after - before);
                break;
            case Outcome.RaidBust: _ledger.RaidBusts++; break;
            case Outcome.WrestleStake: _ledger.Staked += before - after; break;
            case Outcome.WrestleWon or Outcome.WrestleRefund: _ledger.Paid += after - before; break;
            case Outcome.ShiftBought: _ledger.Staked += before - after; break;
            case Outcome.StakeBought:   // an investment, not a bet: outside the ledger
                world.Post(Strings.TF("stake.bought", Strings.Cats(Stake.Cut)));
                Log.Line($"stake bought on day {_stake.Since} for {Stake.Price}");
                break;
            case Outcome.ShiftPaid:
                _ledger.Paid += after - before;
                break;
            case Outcome.SanjinStake or Outcome.SanjinPack: _ledger.Staked += before - after; break;
            case Outcome.SanjinWon:
                _ledger.Paid += after - before;
                break;
        }
        Counters.Add("event." + e.Outcome);
        TellBigMoment(world, e, after - before, biggestPot, bestChain, raidBest);
    }

    /// <summary>A new best past BarMoments' floor goes to The Wasteland Remembers, when it is installed (WastelandLink): a History line and
    /// gossip in the table's town.</summary>
    void TellBigMoment(World world, TableEvent e, long carried, long biggestPot, long bestChain, long raidBest)
    {
        string who = _players.Length > 0 ? world.Characters.NameOf(_players[0]).Trim() : "";
        if (who.Length == 0) who = "The squad";
        string cats(long n) => n.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
        (string History, string Gossip, int Weight)? moment = e.Outcome switch
        {
            Outcome.Took when BarMoments.Pot(e.Pot, biggestPot) =>
                ($"{who} took a {cats(e.Pot)}-cat pot off the Cat Crawlers dealer.", $"someone took the Cat Crawlers dealer for {cats(e.Pot)} cats", 45),
            Outcome.Lick or Outcome.Girl when BarMoments.Chain(e.Chain, bestChain) =>
                ($"{who} called {e.Chain} in a row at Cat Crawlers.", $"someone called {e.Chain} in a row at the Cat Crawlers table", 35),
            Outcome.Girl when BarMoments.LongShot(e.Pot) =>
                ($"{who} won the long shot at Cat Crawlers with {cats(e.Pot)} cats on the table.", $"someone won the long shot at Cat Crawlers, {cats(e.Pot)} cats", 50),
            Outcome.RaidCarried when BarMoments.Haul(carried, raidBest) =>
                ($"{who} carried {cats(carried)} cats home from a Looter's Rights raid.", $"someone cleaned up at Looter's Rights, {cats(carried)} cats in one raid", 40),
            Outcome.ShiftPaid when carried >= BarMoments.BigPot =>
                ($"{who} cashed out {cats(carried)} cats from the Overcharge machine.", $"someone hit it big on the Overcharge machine, {cats(carried)} cats", 45),
            Outcome.SanjinWon when carried >= BarMoments.BigPot =>
                ($"{who} won {cats(carried)} cats at Sanjin.", $"someone won {cats(carried)} cats at the Sanjin table", 45),
            _ => null,
        };
        if (moment is not { } m || !world.Characters.TryResolveNext(_dealer, out int slot)) return;
        if (!_cap.Take(Day(world))) { Counters.Add("twr.capped"); return; }
        Counters.Add("twr.moment");
        WastelandLink.Tell(world, _data, world.Characters.Next[slot].Position, m.History, m.Gossip, m.Weight);
    }

    /// <summary>The casino stake's cut for the days since the last (SlowWorld): paid while the Tech Hunters are not hostile to the player.</summary>
    void PayCut(World world)
    {
        if (!_stake.Owned) return;
        long today = Day(world);
        if (today <= _stake.PaidThrough) return;
        int th = _data?.FactionIndex(Hosts.CasinoCashier.Faction) ?? -1;
        int mine = world.Player.Faction;
        bool friendly = _relations is null || th < 0 || mine < 0 || !_relations.IsHostile(th, mine);
        long pay = _stake.Collect(today, friendly);
        _dirty = true;
        if (pay <= 0)
        {
            Counters.Add("stake.unpaid_hostile");
            Log.Few("stake.hostile", "stake: the Tech Hunters are hostile: no cut today", 4);
            return;
        }
        world.Player.Money += pay;
        world.Post(Strings.TF("stake.cut", Strings.Cats(pay)));
        Counters.Add("stake.cut");
        Log.Few("stake.cut", $"stake: day {today}, paid {pay} (total {_stake.TotalPaid})", 6);
    }

    static int Slot(World world, CharacterId id) => world.Characters.TryResolveNext(id, out int slot) ? slot : -1;

    /// <summary>The character exists, is not dead, not out cold, not carried.</summary>
    static bool Awake(World world, CharacterId id, out Vector3 at, out string why)
    {
        at = default;
        var table = world.Characters;
        if (id.IsNone || !table.TryResolveNext(id, out int slot) || table.Cold(slot) is not { } cold) { why = "gone"; return false; }
        at = table.Next[slot].Position;
        if (cold.Medical is not { Dead: false, Incapacitated: false }) { why = "down"; return false; }
        if (!cold.CarriedBy.IsNone) { why = "carried"; return false; }
        why = "";
        return true;
    }

    /// <summary>The distance from <paramref name="at"/> to the nearest of the table's players who is awake (float.MaxValue: none).</summary>
    float Nearest(World world, Vector3 at, out CharacterId who)
    {
        float best = float.MaxValue;
        who = CharacterId.None;
        foreach (var p in _players)
        {
            if (!Awake(world, p, out var pos, out _)) continue;
            float d = Vector3.Distance(pos, at);
            if (d < best) (best, who) = (d, p);
        }
        return best;
    }

    #region Save

    public void Write(Stream stream)
    {
        using var w = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        w.Write(7);   // format 7 (2026-12-02): ledger, table, raid, arm wrestling's record, Overcharge's shift, the casino stake, Sanjin match, Sanjin Card Pouch
        var ledger = _ledger.Save();
        w.Write(ledger.Length);
        foreach (long v in ledger) w.Write(v);
        var table = _table ?? [];
        w.Write(table.Length);
        foreach (long v in table) w.Write(v);
        var raid = _raid ?? [];
        w.Write(raid.Length);
        foreach (long v in raid) w.Write(v);
        var wrestle = _wrestle.Save();
        w.Write(wrestle.Length);
        foreach (long v in wrestle) w.Write(v);
        var shift = _shift ?? [];
        w.Write(shift.Length);
        foreach (long v in shift) w.Write(v);
        var stake = _stake.Save();
        w.Write(stake.Length);
        foreach (long v in stake) w.Write(v);
        var sanjin = _sanjin ?? [];
        w.Write(sanjin.Length);
        foreach (long v in sanjin) w.Write(v);
        var pouch = _sanjinPouch ?? [];
        w.Write(pouch.Length);
        foreach (long v in pouch) w.Write(v);
    }

    public void Read(Stream stream)
    {
        var (ledger, table, raid, wrestle, shift, stake, sanjin, pouch) = Parse(stream);
        if (!_stake.Load(stake) && stake is not null) Log.Line("save: the casino stake did not add up (none)");
        if (wrestle is not null && !_wrestle.Load(wrestle)) Log.Line("save: arm wrestling's record did not load (starts empty)");
        if (ledger is null || !_ledger.Load(ledger)) Log.Line("save: the ledger did not load (starts empty)");
        _table = table;
        _raid = raid;
        _shift = shift;
        _sanjin = sanjin;
        _sanjinPouch = pouch;
        _dirty = true;
        Log.Line($"save: ledger {_ledger.Hands} hands, net {_ledger.Net}; table {(table is null ? "none" : "kept")}, raid {(raid is null ? "none" : "kept")}; "
            + $"arm wrestling {_wrestle.Won} won / {_wrestle.Lost} lost, respect +{_wrestle.RespectGiven}");
    }

    /// <summary>The save's number lists; nulls for anything unreadable (never throws: a broken sidecar must not stop a load).</summary>
    public static (long[]? Ledger, long[]? Table, long[]? Raid, long[]? Wrestle, long[]? Shift, long[]? Stake, long[]? Sanjin, long[]? SanjinPouch) Parse(Stream stream)
    {
        try
        {
            using var r = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
            int format = r.ReadInt32();
            if (format is not (1 or 2 or 3 or 4 or 5 or 6 or 7)) return (null, null, null, null, null, null, null, null);
            long[]? List(int max)
            {
                int n = r.ReadInt32();
                if (n < 0 || n > max) throw new InvalidDataException();
                var a = new long[n];
                for (int i = 0; i < n; i++) a[i] = r.ReadInt64();
                return a;
            }
            var ledger = List(64);
            var table = List(64);
            var raid = format >= 2 ? List(96) : null;
            var wrestle = format >= 3 ? List(8 + 3 * WrestleRecord.MaxCharacters) : null;
            var shift = format >= 4 ? List(32) : null;
            var stake = format >= 5 ? List(8) : null;
            var sanjin = format >= 6 ? List(256) : null;
            var pouch = format >= 7 ? List(140) : null;
            return (ledger, table is { Length: > 0 } ? table : null, raid is { Length: > 0 } ? raid : null, wrestle is { Length: > 0 } ? wrestle : null,
                shift is { Length: > 0 } ? shift : null, stake is { Length: > 0 } ? stake : null, sanjin is { Length: > 0 } ? sanjin : null,
                pouch is { Length: > 0 } ? pouch : null);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException)
        {
            return (null, null, null, null, null, null, null, null);
        }
    }

    #endregion
}
