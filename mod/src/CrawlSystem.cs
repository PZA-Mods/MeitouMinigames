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
    /// <summary>Every seat's table for the snapshot extra (multiplayer, Seats.Net); null in single player.</summary>
    static volatile TablesView? s_view;
    /// <summary>What this game's window reads: in a joined game its own seat's table from the server's snapshot (NetView), else the live
    /// world's seat 0.</summary>
    public static Published Pub => Multiplayer.Joined() ? NetView.Mine() ?? NoWorld() : s_pub;
    /// <summary>The live world's CrawlSystem and its talk hand-off queue (WorldSlot: a load makes the new world live before the old one is
    /// disposed; a seat asked for in the old world is never taken in the new one).</summary>
    static readonly WorldSlot<CrawlSystem, (CharacterId Dealer, CharacterId Player, int Seat)> s_slot = new();

    /// <summary>The dealer's own "yes" in conversation (DealerTalk, in DialogueSystem's serial input step): seat the player in this same step.</summary>
    public static void SeatFromTalk(CharacterId dealer, CharacterId player, int seat = 0)
    {
        if (!s_slot.Enqueue((dealer, player, seat))) Counters.Add("open.from_talk_no_world");
    }

    /// <summary>The world is ready (a new game or a load, before its first tick): this one is live; publish at once, so a load made while
    /// paused shows this world's table, not the last one's; and hold the Shady Dealer again (the hold is not saved).</summary>
    public void Ready(World world, bool fromSave)
    {
        int dropped = s_slot.Ready(this);
        if (dropped > 0) { Counters.Add("world.talk_dropped"); Log.Line($"world {_world}: {dropped} seat(s) asked for in the last world dropped"); }
        foreach (var h in _hosts) h.Ready(world);
        foreach (var t in _seats.Values) t.Dirty = true;
        Refresh(world);
        Counters.Add(fromSave ? "world.ready_load" : "world.ready_new");
    }

    /// <summary>The world is disposed. On a load the new world is already live and nothing changes; on the way to the title screen this was
    /// the live world: the window is told there is none, so it closes and does not come back with this world's table.</summary>
    public void Dispose()
    {
        if (!s_slot.Disposed(this)) return;
        s_pub = NoWorld();
        s_view = null;
        BarGamesApi.Clear();
        Counters.Add("world.disposed_live");
    }

    /// <summary>One seat's table (seat 0: single player and a server's host; saved). Other seats live as long as the server's world.</summary>
    sealed class SeatTable(int seat)
    {
        public readonly int Seat = seat;
        public readonly Ledger Ledger = new();
        public long[]? Table, Raid, Shift, Sanjin, SanjinPouch;
        public readonly Stake Stake = new();
        public readonly WrestleRecord Wrestle = new();
        public long WrestleApplied;
        public TableGame Game;
        public long Applied;
        public bool Open;
        public CharacterId Dealer = CharacterId.None;
        public bool AtCasino;
        public CharacterId[] Players = [];
        public int Opened;
        public string Closed = "";
        public bool Dirty = true;
        public float Distance;
        public long Money = long.MinValue;
        /// <summary>A remote seat's open stake (Outcome, cats) a payout is checked against (Escrow); none: Outcome.None.</summary>
        public (Outcome Kind, long Cats, int Tier) Escrow;
        public Published Pub = NoWorld();
        public CharacterId Player => Players.Length > 0 ? Players[0] : CharacterId.None;
    }

    readonly int _world = Interlocked.Increment(ref s_worlds);
    /// <summary>The tables are on for this world (`minigames on|off`, saved with it). Off: no table opens, the open ones close, the dealers'
    /// own talk runs as vanilla.</summary>
    bool _on = true;
    static volatile bool s_on = true;
    /// <summary>The live world's tables are on (DealerTalk reads it: off leaves the dealer's talk vanilla).</summary>
    public static bool WorldOn => s_on;
    readonly Dictionary<int, SeatTable> _seats = new() { [0] = new SeatTable(0) };
    SeatTable Host => _seats[0];
    readonly Meitou.Simulation.Population.PopulationData? _data = data;
    readonly Meitou.Data.Gameplay.FactionRelations? _relations = relations;
    readonly TableHost[] _hosts = [.. Hosts.All.Select(h => new TableHost(h, data, population, seats))];
    /// <summary>At most this many seats keep a table (a server's player count is far below it; a flood of seat numbers cannot grow it).</summary>
    public const int MaxSeats = 64;

    SeatTable? SeatOf(World world, int seat)
    {
        if (_seats.TryGetValue(seat, out var t)) return t;
        if (seat < 0 || _seats.Count >= MaxSeats || Seats.FactionOf(world, seat) < 0) return null;
        return _seats[seat] = new SeatTable(seat);
    }

    public void Inputs(World world, IReadOnlyList<SimCommand> commands)
    {
        while (s_slot.TryTake(this, out var ask))
        {
            Counters.Add("open.from_talk");
            if (SeatOf(world, ask.Seat) is not { } t) { Counters.Add("open.from_talk_no_seat"); continue; }
            Open(world, t, new OpenTable(ask.Dealer, [ask.Player], "") { Tick = world.Tick });
            t.Dirty = true;
        }
        if (!Admin.PendingReplies.IsEmpty) Admin.Drain(world);
        foreach (var c in commands)
        {
            if (c is PzaAdminCommand { Key: Admin.Key } admin)
            {
                try { RunAdmin(world, admin); }
                catch (Exception e) { Admin.Done(world, admin, $"failed: {e.GetType().Name}: {e.Message}"); }
                continue;
            }
            if (c is not (OpenTable or CloseTable or TableEvent or TableState or RaidState or ShiftState or SanjinState or SanjinPouchState or WrestleResult or Say)) continue;
            if (SeatOf(world, Seats.Of(c)) is not { } t) { Counters.Add("command.no_seat"); continue; }
            switch (c)
            {
                case OpenTable o: Open(world, t, o); break;
                case CloseTable x:
                    if (t.Open)
                    {
                        if (x.Bye.Length > 0 && Awake(world, t.Dealer, out _, out _)) world.Bark(t.Dealer, x.Bye);
                        Close(t, "left");
                    }
                    break;
                case TableEvent e: Apply(world, t, e); break;
                case TableState s: t.Table = s.Table; break;
                case RaidState s: t.Raid = s.Raid; break;
                case ShiftState s: t.Shift = s.Shift; break;
                case SanjinState s: t.Sanjin = s.Sanjin; break;
                case SanjinPouchState s: t.SanjinPouch = s.Pouch; break;
                case WrestleResult r: Settle(world, t, r); break;
                case Say s:
                    // a remote seat speaks only through its own people or its own table's dealer
                    if (t.Seat != 0 && !Seats.Owns(world, t.Seat, s.Who) && !(t.Open && s.Who == t.Dealer)) { Counters.Add("say.refused"); break; }
                    if (s.Text.Length > 0 && world.Characters.TryResolveNext(s.Who, out _)) world.Bark(s.Who, s.Text.Length > 160 ? s.Text[..160] : s.Text);
                    break;
            }
            t.Dirty = true;
        }
        Refresh(world);
    }

    public void SlowWorld(World world)
    {
        foreach (var h in _hosts)
        {
            h.Keep(world);
            h.Tend(world, _seats.Values.Any(t => t.Open && t.Game == h.Spec.Game));
        }
        foreach (var t in _seats.Values)
        {
            PayCut(world, t);
            if (!t.Open) continue;
            if (!Awake(world, t.Dealer, out var at, out string why)) Close(t, "dealer_" + why);
            else
            {
                t.Distance = Nearest(world, t, at, out _);
                if (t.Distance > LeaveRange) Close(t, "walked_away");
            }
            t.Dirty = true;
        }
        SlotStools(world);
        Refresh(world);
    }

    // ---- the casino's slot machines (2026-12-05, user: "you cannot interact with any of them"): Meitou gives mods no right-click row on a
    // town's plain furniture, so each machine has a stool (Casino Slot Stool, PZACatCrawlers.mod); a right click on it is Meitou's own Sit.
    // One of yours sitting on one (its operate site is the stool's seat id, and it is on the seat) opens Overcharge with the cashier as the
    // house, once per sitting down: stand up and sit again to open it again. Multiplayer: the sitter's own seat's table.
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
                if (SeatOf(world, Seats.OfFaction(world, cold.Faction)) is not { } t) { Counters.Add("slot.no_seat"); continue; }
                if (t.Open) { Counters.Add("slot.table_busy"); continue; }
                var cashier = Cashier(world);
                if (cashier.IsNone) { Counters.Add("slot.no_cashier"); Log.Few("slot.nocashier", "slot stool: nobody in the cashier's cage, no shift to work"); continue; }
                Log.Line($"slot stool: player slot {s} (seat {t.Seat}) sat at {seat.Id}: Overcharge opens");
                Open(world, t, new OpenTable(cashier, [table.IdOf(s)], "", TableGame.Overcharge) { Tick = world.Tick, Reach = SlotReach });
                t.Dirty = true;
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

    void Refresh(World world)
    {
        var host = Host;
        var player = host.Player;
        CharacterId[] busy = !host.Open ? [] :
            !host.Dealer.IsNone && !player.IsNone && player != host.Dealer ? [host.Dealer, player] :
            !host.Dealer.IsNone ? [host.Dealer] :
            !player.IsNone ? [player] : [];
        BarGamesApi.Publish(new BarTotals(host.Ledger.Hands, host.Ledger.Licks, host.Ledger.Girls, host.Ledger.BestChain, host.Ledger.BiggestPot, host.Ledger.Raids,
            host.Ledger.RaidBusts, host.Ledger.RaidBest, host.Ledger.Staked, host.Ledger.Paid, host.Wrestle.Won, host.Wrestle.Lost, host.Wrestle.FirstWin[0], host.Wrestle.FirstWin[1],
            host.Wrestle.FirstWin[2], host.Wrestle.RespectGiven, host.Wrestle.FirstWin[3], host.Ledger.Dryouts), busy);
        bool changed = false;
        if (Seats.Net)
            foreach (int seat in Seats.All(world))   // every seat present gets its purse in the view, a table or not
                if (SeatOf(world, seat) is null) Counters.Add("publish.no_seat");
        foreach (var t in _seats.Values) changed |= PublishSeat(world, t);
        s_pub = host.Pub;
        s_on = _on;
        if (changed || s_view is not { } v || v.World != _world || v.On != _on)
            s_view = new TablesView(_world, [.. _seats.Values.Where(t => t.Seat == 0 || Seats.FactionOf(world, t.Seat) >= 0).Take(MaxSeats)
                .Select(t => new SeatPub(t.Seat, Seats.FactionOf(world, t.Seat), t.Pub, t.Escrow.Kind == Outcome.None ? 0 : t.Escrow.Cats))], _on);
    }

    /// <summary>Every seat's table, rebuilt only when one changed: the snapshot extra in multiplayer (the net shim's ISnapshotSource returns
    /// it) and what `minigames status / tables / ledger` read.</summary>
    public static TablesView? View => s_view;

    /// <summary>Is this character playing at an open table of the live world? (DealerTalk's quiet-table prefix, in the dialogue system's serial step.)</summary>
    public static bool AtOpenTable(CharacterId player) =>
        s_slot.Current is { } live && live._seats.Values.Any(t => t.Open && !t.Player.IsNone && t.Player == player);

    /// <summary>The live world's open arm-wrestling tables (the scene's tick system reads it in its own serial step, after this system's).</summary>
    public static IReadOnlyList<(int Seat, CharacterId Dealer, CharacterId Player)> WrestleTables(World world)
    {
        if (s_slot.Current is not { } live) return [];
        return [.. live._seats.Values.Where(t => t.Open && t.Game == TableGame.ArmWrestling && !t.Dealer.IsNone && !t.Player.IsNone)
            .Select(t => (t.Seat, t.Dealer, t.Player))];
    }

    bool PublishSeat(World world, SeatTable t)
    {
        long money = Seats.MoneyOf(world, t.Seat);
        if (!t.Dirty && t.Pub.World == _world && t.Money == money) return false;
        t.Dirty = false;
        t.Money = money;
        var pub = new Published(_world, money, t.Applied, t.Open, t.Dealer, t.Player, t.Opened, t.Closed, t.Table,
            t.Ledger.Save(), t.Distance, world.Characters.NameOf(t.Dealer).Trim(), t.Players.Length > 0 ? world.Characters.NameOf(t.Player).Trim() : "", t.Game, t.Raid)
        {
            Wrestle = t.Wrestle.Save(),
            AtCasino = t.AtCasino,
            Shift = t.Shift,
            Stake = t.Stake.Save(),
            Sanjin = t.Sanjin,
            SanjinPouch = t.SanjinPouch,
        };
        // the one at the table (arm wrestling: his Strength / Toughness for the bout, his race for the arm pictures, a hurt arm)
        if (t.Players.Length > 0 && world.Characters.TryResolveNext(t.Player, out int ps) && world.Characters.Cold(ps) is { } pc)
        {
            var arm = RightArm(pc);
            pub = pub with
            {
                PlayerStrength = pc.Stats?.Strength ?? 1,
                PlayerToughness = pc.Stats?.Toughness ?? 1,
                PlayerRace = pc.Race?.Name ?? "",
                ArmHurt = arm is not null && arm.Flesh - arm.Stun < arm.Flesh * 0.75f,
            };
        }
        t.Pub = pub;
        return true;
    }

    void Open(World world, SeatTable t, OpenTable o)
    {
        Counters.Add("open.asked");
        if (!_on) { Counters.Add("open.refused.off"); Log.Few("open.off", $"table refused (seat {t.Seat}): the tables are off for this world (minigames on)"); return; }
        var table = world.Characters;
        int faction = Seats.FactionOf(world, t.Seat);
        bool Mine(CharacterId p) => table.TryResolveNext(p, out int s) && table.Cold(s) is { IsPlayer: true } c && (!Seats.Net || c.Faction == faction);
        if (o.Dealer.IsNone)
        {
            // the F10 row: the nearest dealer to the first of the selected people
            float best = float.MaxValue;
            var found = CharacterId.None;
            if (o.Players.Length > 0 && Mine(o.Players[0]) && table.TryResolveNext(o.Players[0], out int me))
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
        // one dealer, one table: another seat's player already sits with him
        if (_seats.Values.Any(other => other != t && other.Open && other.Dealer == o.Dealer))
        {
            Counters.Add("open.refused.dealer_busy");
            Log.Few("open.busy", $"table refused (seat {t.Seat}): the dealer is playing with another player");
            if (o.TooFar.Length > 0) world.Bark(o.Dealer, o.TooFar);
            return;
        }
        t.Players = [.. o.Players.Where(Mine).Take(32)];
        float d = Nearest(world, t, at, out var who);
        if (t.Players.Length == 0 || d > o.Reach)
        {
            Counters.Add("open.refused.far");
            Log.Few("open.far", $"table refused: nobody of yours within {o.Reach:0} of the dealer (nearest {d:0})");
            if (o.TooFar.Length > 0) world.Bark(o.Dealer, o.TooFar.Length > 160 ? o.TooFar[..160] : o.TooFar);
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
        t.Players = [who, .. t.Players.Where(p => p != who)];
        t.Open = true;
        t.Dealer = o.Dealer;
        t.Game = resolvedGame;
        // the casino's tables (its Shek offers the tougher tiers 3-4): the host stands within 500 of the casino
        var hp = table.Next[Slot(world, o.Dealer)].Position;
        t.AtCasino = Vector2.Distance(new Vector2(hp.X, hp.Z), Hosts.CasinoCenter) < 500f;
        t.Distance = d;
        t.Opened++;
        t.Closed = "";
        t.Escrow = default;
        Counters.Add("open.ok");
        Log.Line($"table open (seat {t.Seat}): {t.Game}, dealer slot {o.Dealer.Slot}, player slot {who.Slot}, distance {d:0.0}");
    }

    static void Close(SeatTable t, string why)
    {
        t.Open = false;
        t.Closed = why;
        t.Escrow = default;
        Counters.Add("close." + why);
        Log.Line($"table closed (seat {t.Seat}): {why}");
    }

    // ---- the Wasteland's telling (TWR) and what other mods may read (BarGamesApi), 2026-11-27

    readonly MomentCap _cap = new();   // at most MomentCap.PerDay stories a game day to The Wasteland Remembers

    static long Day(World world) => (long)Math.Floor(Math.Max(0, world.GameHours) / 24.0);

    void Apply(World world, SeatTable t, TableEvent e)
    {
        if (e.Seq <= t.Applied) { Counters.Add("event.stale"); return; }   // a command queued twice, or from before a load
        t.Applied = e.Seq;
        // a remote seat's money is the server's call: a stake must be a stake the table offers, a payout follows one stake and stays within
        // what that game can pay on it (Payouts). Seat 0 (single player, a server's own host) is trusted as before.
        if (t.Seat != 0 && Payouts.Check(t.Open, t.Game, ref t.Escrow, e.Outcome, e.Cats, e.Chain) is { } refusal)
        {
            Counters.Add("event.refused." + e.Outcome);
            Log.Few("event.refused", $"seat {t.Seat}: {e.Outcome} {e.Cats} refused ({refusal})", 8);
            return;
        }
        long before = Seats.MoneyOf(world, t.Seat);
        // the stake: bought only whole (the world's money rechecked here, never clamped into a cheap stake)
        if (e.Outcome == Outcome.StakeBought && (e.Cats != -Stake.Price || !t.Stake.Buy(Day(world), before)))
        {
            Counters.Add("stake.refused");
            return;
        }
        long after = Math.Max(0, before + e.Cats);
        Seats.SetMoney(world, t.Seat, after);
        if (after != before + e.Cats) { Counters.Add("event.clamped"); Log.Few("clamp", $"purse clamped at 0 (had {before}, asked {e.Cats})"); }
        var ledger = t.Ledger;
        var (biggestPot, bestChain, raidBest) = (ledger.BiggestPot, ledger.BestChain, ledger.RaidBest);   // before this outcome: for BarMoments
        switch (e.Outcome)
        {
            case Outcome.Dealt: ledger.Hands++; ledger.Staked += before - after; break;
            case Outcome.Lick: ledger.Licks++; ledger.BestChain = Math.Max(ledger.BestChain, e.Chain); break;
            case Outcome.Girl:
                ledger.Licks++; ledger.Girls++; ledger.BestChain = Math.Max(ledger.BestChain, e.Chain);
                break;
            case Outcome.Dryout or Outcome.Tie: ledger.Dryouts++; break;
            case Outcome.Took:
                ledger.Paid += after - before;
                ledger.BiggestPot = Math.Max(ledger.BiggestPot, e.Pot);
                break;
            case Outcome.RaidAnte: ledger.Raids++; ledger.Staked += before - after; break;
            case Outcome.RaidCarried:
                ledger.Paid += after - before; ledger.RaidBest = Math.Max(ledger.RaidBest, after - before);
                break;
            case Outcome.RaidBust: ledger.RaidBusts++; break;
            case Outcome.WrestleStake: ledger.Staked += before - after; break;
            case Outcome.WrestleWon or Outcome.WrestleRefund: ledger.Paid += after - before; break;
            case Outcome.ShiftBought: ledger.Staked += before - after; break;
            case Outcome.StakeBought:   // an investment, not a bet: outside the ledger
                Seats.Post(world, t.Seat, Strings.TF("stake.bought", Strings.Cats(Stake.Cut)));
                Log.Line($"stake bought on day {t.Stake.Since} for {Stake.Price} (seat {t.Seat})");
                break;
            case Outcome.ShiftPaid:
                ledger.Paid += after - before;
                break;
            case Outcome.SanjinStake or Outcome.SanjinPack: ledger.Staked += before - after; break;
            case Outcome.SanjinWon:
                ledger.Paid += after - before;
                break;
        }
        Counters.Add("event." + e.Outcome);
        TellBigMoment(world, t, e, after - before, biggestPot, bestChain, raidBest);
    }

    /// <summary>A new best past BarMoments' floor goes to The Wasteland Remembers, when it is installed (WastelandLink): a History line and
    /// gossip in the table's town.</summary>
    void TellBigMoment(World world, SeatTable t, TableEvent e, long carried, long biggestPot, long bestChain, long raidBest)
    {
        string who = t.Players.Length > 0 ? world.Characters.NameOf(t.Player).Trim() : "";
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
        if (moment is not { } m || !world.Characters.TryResolveNext(t.Dealer, out int slot)) return;
        if (!_cap.Take(Day(world))) { Counters.Add("twr.capped"); return; }
        Counters.Add("twr.moment");
        WastelandLink.Tell(world, _data, world.Characters.Next[slot].Position, m.History, m.Gossip, m.Weight);
    }

    /// <summary>The casino stake's cut for the days since the last (SlowWorld): paid while the Tech Hunters are not hostile to the seat's faction.</summary>
    void PayCut(World world, SeatTable t)
    {
        if (!t.Stake.Owned) return;
        long today = Day(world);
        if (today <= t.Stake.PaidThrough) return;
        int th = _data?.FactionIndex(Hosts.CasinoCashier.Faction) ?? -1;
        int mine = Seats.FactionOf(world, t.Seat);
        if (mine < 0 && t.Seat != 0) return;   // the seat's player left: the cut waits for them
        bool friendly = _relations is null || th < 0 || mine < 0 || !_relations.IsHostile(th, mine);
        long pay = t.Stake.Collect(today, friendly);
        t.Dirty = true;
        if (pay <= 0)
        {
            Counters.Add("stake.unpaid_hostile");
            Log.Few("stake.hostile", "stake: the Tech Hunters are hostile: no cut today", 4);
            return;
        }
        Seats.SetMoney(world, t.Seat, Seats.MoneyOf(world, t.Seat) + pay);
        Seats.Post(world, t.Seat, Strings.TF("stake.cut", Strings.Cats(pay)));
        Counters.Add("stake.cut");
        Log.Few("stake.cut", $"stake: day {today}, seat {t.Seat}, paid {pay} (total {t.Stake.TotalPaid})", 6);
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
    static float Nearest(World world, SeatTable t, Vector3 at, out CharacterId who)
    {
        float best = float.MaxValue;
        who = CharacterId.None;
        foreach (var p in t.Players)
        {
            if (!Awake(world, p, out var pos, out _)) continue;
            float d = Vector3.Distance(pos, at);
            if (d < best) (best, who) = (d, p);
        }
        return best;
    }

    /// <summary>An admin subcommand (Admin.cs), on the simulation thread; the server's check already took it.</summary>
    void RunAdmin(World world, PzaAdminCommand cmd)
    {
        var words = cmd.Args.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string sub = words.Length == 0 ? "" : words[0].ToLowerInvariant();
        string result;
        switch (sub)
        {
            case "on" or "off":
            {
                bool was = _on;
                _on = sub == "on";
                int closed = 0;
                if (!_on) foreach (var t in _seats.Values.Where(t => t.Open)) { Close(t, "admin_off"); t.Dirty = true; closed++; }
                result = was == _on ? $"the tables are already {sub} for this world" : $"the tables are {sub.ToUpperInvariant()} for this world (saved with it)"
                    + (closed > 0 ? $"; {closed} open table(s) closed" : "");
                break;
            }
            case "close":
                if (words.Length < 2 || !int.TryParse(words[1], out int seat)) { result = "name the table by its seat number"; break; }
                if (!_seats.TryGetValue(seat, out var st) || !st.Open) { result = $"seat {seat} has no table open"; break; }
                Close(st, "admin_closed");
                st.Dirty = true;
                result = $"closed seat {seat}'s table ({st.Game}); a stake in play is lost, as when a player walks away";
                break;
            case "reset":
            {
                if (!words.Contains("--yes")) { result = $"would close every table and clear {_seats.Count} seat(s)' hands and ledgers; add --yes"; break; }
                int n = _seats.Count;
                foreach (var t in _seats.Values)
                {
                    if (t.Open) Close(t, "admin_reset");
                    t.Table = t.Raid = t.Shift = t.Sanjin = null;
                    t.Ledger.Load(new Ledger().Save());
                    t.Escrow = default;
                    t.Dirty = true;
                }
                // a remote seat's table is dropped whole (made again when its player sits down); seat 0 keeps its stake and records
                foreach (int s in _seats.Keys.Where(k => k != 0).ToList()) if (!_seats[s].Stake.Owned) _seats.Remove(s);
                result = $"closed every table and cleared the hands in play and the ledgers of {n} seat(s); casino stakes, Sanjin pouches and arm-wrestling records stay";
                break;
            }
            case "reload":
                result = Admin.Reload();
                break;
            default:
                result = $"no admin subcommand '{sub}' (help: minigames help)";
                break;
        }
        Admin.Done(world, cmd, result);
    }

    #region Save

    public void Write(Stream stream)
    {
        var h = Host;
        using var w = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        w.Write(8);   // format 8 (2026-12-13): format 7 (ledger, table, raid, arm wrestling's record, Overcharge's shift, the casino stake, Sanjin match,
                      // Sanjin Card Pouch) + the tables on/off (minigames on|off)
        var ledger = h.Ledger.Save();
        w.Write(ledger.Length);
        foreach (long v in ledger) w.Write(v);
        var table = h.Table ?? [];
        w.Write(table.Length);
        foreach (long v in table) w.Write(v);
        var raid = h.Raid ?? [];
        w.Write(raid.Length);
        foreach (long v in raid) w.Write(v);
        var wrestle = h.Wrestle.Save();
        w.Write(wrestle.Length);
        foreach (long v in wrestle) w.Write(v);
        var shift = h.Shift ?? [];
        w.Write(shift.Length);
        foreach (long v in shift) w.Write(v);
        var stake = h.Stake.Save();
        w.Write(stake.Length);
        foreach (long v in stake) w.Write(v);
        var sanjin = h.Sanjin ?? [];
        w.Write(sanjin.Length);
        foreach (long v in sanjin) w.Write(v);
        var pouch = h.SanjinPouch ?? [];
        w.Write(pouch.Length);
        foreach (long v in pouch) w.Write(v);
        w.Write(_on);
    }

    public void Read(Stream stream)
    {
        var h = Host;
        var (ledger, table, raid, wrestle, shift, stake, sanjin, pouch) = Parse(stream);
        // format 8's last byte: the tables on/off (older saves end before it: on)
        try { if (stream.CanSeek && stream.Position < stream.Length && stream.ReadByte() is 0) { _on = false; Log.Line("save: the tables are off for this world (minigames on)"); } }
        catch (Exception e) when (e is IOException or NotSupportedException) { }
        if (!h.Stake.Load(stake) && stake is not null) Log.Line("save: the casino stake did not add up (none)");
        if (wrestle is not null && !h.Wrestle.Load(wrestle)) Log.Line("save: arm wrestling's record did not load (starts empty)");
        if (ledger is null || !h.Ledger.Load(ledger)) Log.Line("save: the ledger did not load (starts empty)");
        h.Table = table;
        h.Raid = raid;
        h.Shift = shift;
        h.Sanjin = sanjin;
        h.SanjinPouch = pouch;
        h.Dirty = true;
        Log.Line($"save: ledger {h.Ledger.Hands} hands, net {h.Ledger.Net}; table {(table is null ? "none" : "kept")}, raid {(raid is null ? "none" : "kept")}; "
            + $"arm wrestling {h.Wrestle.Won} won / {h.Wrestle.Lost} lost, respect +{h.Wrestle.RespectGiven}");
    }

    /// <summary>The save's number lists; nulls for anything unreadable (never throws: a broken sidecar must not stop a load).</summary>
    public static (long[]? Ledger, long[]? Table, long[]? Raid, long[]? Wrestle, long[]? Shift, long[]? Stake, long[]? Sanjin, long[]? SanjinPouch) Parse(Stream stream)
    {
        try
        {
            using var r = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
            int format = r.ReadInt32();
            if (format is not (1 or 2 or 3 or 4 or 5 or 6 or 7 or 8)) return (null, null, null, null, null, null, null, null);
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
