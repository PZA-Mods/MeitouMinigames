// PZA's Cat Crawlers for Meitou. Author: PZA. Licence: GPLv3 or later.
// The wire form of the table commands and the tables view (multiplayer; the net shim's codecs call these). No Meitou networking types, so
// the fuzz harness round-trips them on any Meitou. Numbers are zig-zag varints (a table's counts are small: the view stays a few hundred
// bytes a seat at the snapshot's rate); every list and text is capped on read, so a bad packet can never allocate much.
using Meitou.Simulation;

namespace PZA.CatCrawlers;

public static class Wire
{
    public const byte Version = 2;   // 2: the view carries on/off and each seat's stake in play (admin commands)
    public const int MaxText = 160, MaxPlayers = 32, MaxList = 1024, MaxSeats = CrawlSystem.MaxSeats;

    // ---- numbers, ids, texts, lists

    public static void Long(BinaryWriter w, long v)
    {
        ulong u = (ulong)((v << 1) ^ (v >> 63));
        while (u >= 0x80) { w.Write((byte)(u | 0x80)); u >>= 7; }
        w.Write((byte)u);
    }

    public static long Long(BinaryReader r)
    {
        ulong u = 0;
        for (int shift = 0; ; shift += 7)
        {
            if (shift > 63) throw new InvalidDataException("varint too long");
            byte b = r.ReadByte();
            u |= (ulong)(b & 0x7F) << shift;
            if (b < 0x80) break;
        }
        return (long)(u >> 1) ^ -(long)(u & 1);
    }

    public static int Int(BinaryReader r, int min, int max)
    {
        long v = Long(r);
        if (v < min || v > max) throw new InvalidDataException($"{v} outside {min}..{max}");
        return (int)v;
    }

    public static void Id(BinaryWriter w, CharacterId id) { Long(w, id.Slot); Long(w, id.Generation); }
    public static CharacterId Id(BinaryReader r)
    {
        int slot = Int(r, int.MinValue, int.MaxValue), gen = Int(r, int.MinValue, int.MaxValue);
        return new CharacterId(slot, gen);
    }

    public static void Text(BinaryWriter w, string s)
    {
        if (s.Length > MaxText) s = s[..MaxText];
        Long(w, s.Length);
        foreach (char c in s) Long(w, c);
    }

    public static string Text(BinaryReader r)
    {
        int n = Int(r, 0, MaxText);
        var a = new char[n];
        for (int i = 0; i < n; i++) a[i] = (char)Int(r, 0, char.MaxValue);
        return new string(a);
    }

    public static void Longs(BinaryWriter w, long[]? a)
    {
        if (a is null) { Long(w, -1); return; }
        Long(w, a.Length);
        foreach (long v in a) Long(w, v);
    }

    /// <summary>A list written by Longs (null for -1); longer than <paramref name="max"/> is refused.</summary>
    public static long[] Longs(BinaryReader r, int max) => LongsOrNull(r, max) ?? [];

    public static long[]? LongsOrNull(BinaryReader r, int max)
    {
        int n = Int(r, -1, Math.Min(max, MaxList));
        if (n < 0) return null;
        var a = new long[n];
        for (int i = 0; i < n; i++) a[i] = Long(r);
        return a;
    }

    static void Float(BinaryWriter w, float f) => w.Write(f);
    static float Float(BinaryReader r) => r.ReadSingle();
    static void Enum<T>(BinaryWriter w, T e) where T : struct, System.Enum => Long(w, Convert.ToInt64(e));
    static T Enum<T>(BinaryReader r) where T : struct, System.Enum
    {
        long v = Long(r);
        if (!System.Enum.IsDefined(typeof(T), (int)Math.Clamp(v, int.MinValue, int.MaxValue))) throw new InvalidDataException($"{typeof(T).Name} {v}");
        return (T)System.Enum.ToObject(typeof(T), (int)v);
    }

    // ---- commands

    public static void WriteOpen(BinaryWriter w, OpenTable c)
    {
        Id(w, c.Dealer);
        Long(w, Math.Min(c.Players.Length, MaxPlayers));
        foreach (var p in c.Players.Take(MaxPlayers)) Id(w, p);
        Text(w, c.TooFar);
        Enum(w, c.GameOverride);
        Float(w, c.Reach);
    }

    public static OpenTable ReadOpen(BinaryReader r, long tick)
    {
        var dealer = Id(r);
        var players = new CharacterId[Int(r, 0, MaxPlayers)];
        for (int i = 0; i < players.Length; i++) players[i] = Id(r);
        string tooFar = Text(r);
        var game = Enum<TableGame>(r);
        float reach = Float(r);
        // a remote reach is never wider than the casino's slot stools
        if (!float.IsFinite(reach) || reach < 0) reach = CrawlSystem.Range;
        return new OpenTable(dealer, players, tooFar, game) { Tick = tick, Reach = Math.Min(reach, CrawlSystem.SlotReach) };
    }

    public static void WriteEvent(BinaryWriter w, TableEvent c) { Long(w, c.Seq); Long(w, c.Cats); Enum(w, c.Outcome); Long(w, c.Pot); Long(w, c.Chain); }
    public static TableEvent ReadEvent(BinaryReader r, long tick) =>
        new(Long(r), Long(r), Enum<Outcome>(r), Long(r), Int(r, int.MinValue, int.MaxValue)) { Tick = tick };

    public static void WriteWrestle(BinaryWriter w, WrestleResult c)
    {
        Long(w, c.Seq); Id(w, c.Player); Long(w, c.Tier); Enum(w, c.End); Float(w, c.Seconds); Float(w, c.Grit);
    }

    public static WrestleResult ReadWrestle(BinaryReader r, long tick) =>
        new(Long(r), Id(r), Int(r, int.MinValue, int.MaxValue), Enum<WrestleEnd>(r), Float(r), Float(r)) { Tick = tick };

    // ---- the tables view

    public static void WriteView(BinaryWriter w, TablesView v)
    {
        Long(w, v.World);
        w.Write(v.On);
        Long(w, Math.Min(v.Seats.Length, MaxSeats));
        foreach (var s in v.Seats.Take(MaxSeats)) { Long(w, s.Seat); Long(w, s.Faction); Long(w, s.Stake); WritePub(w, s.Pub); }
    }

    public static TablesView ReadView(BinaryReader r)
    {
        int world = Int(r, int.MinValue, int.MaxValue);
        bool on = r.ReadBoolean();
        var seats = new SeatPub[Int(r, 0, MaxSeats)];
        for (int i = 0; i < seats.Length; i++)
        {
            int seat = Int(r, int.MinValue, int.MaxValue), faction = Int(r, int.MinValue, int.MaxValue);
            long stake = Long(r);
            seats[i] = new SeatPub(seat, faction, ReadPub(r), stake);
        }
        return new TablesView(world, seats, on);
    }

    public static void WritePub(BinaryWriter w, Published p)
    {
        Long(w, p.World); Long(w, p.Money); Long(w, p.Applied); w.Write(p.Open); Id(w, p.Dealer); Id(w, p.Player); Long(w, p.Opened); Text(w, p.Closed);
        Longs(w, p.Table); Longs(w, p.Ledger); Float(w, p.Distance); Text(w, p.DealerName); Text(w, p.PlayerName); Enum(w, p.Game); Longs(w, p.Raid);
        Float(w, p.PlayerStrength); Float(w, p.PlayerToughness); Text(w, p.PlayerRace); w.Write(p.ArmHurt); Longs(w, p.Wrestle);
        w.Write(p.AtCasino); Longs(w, p.Shift); Longs(w, p.Stake); Longs(w, p.Sanjin); Longs(w, p.SanjinPouch);
    }

    public static Published ReadPub(BinaryReader r)
    {
        int world = Int(r, int.MinValue, int.MaxValue);
        long money = Long(r), applied = Long(r);
        bool open = r.ReadBoolean();
        var dealer = Id(r);
        var player = Id(r);
        int opened = Int(r, int.MinValue, int.MaxValue);
        string closed = Text(r);
        var table = LongsOrNull(r, 64);
        var ledger = Longs(r, 64);
        float distance = Float(r);
        string dealerName = Text(r), playerName = Text(r);
        var game = Enum<TableGame>(r);
        var raid = LongsOrNull(r, 96);
        float strength = Float(r), toughness = Float(r);
        string race = Text(r);
        bool armHurt = r.ReadBoolean();
        var wrestle = LongsOrNull(r, 8 + 3 * WrestleRecord.MaxCharacters);
        bool atCasino = r.ReadBoolean();
        var shift = LongsOrNull(r, 32);
        var stake = LongsOrNull(r, 8);
        var sanjin = LongsOrNull(r, 256);
        var pouch = LongsOrNull(r, 140);
        return new Published(world, money, applied, open, dealer, player, opened, closed, table, ledger, distance, dealerName, playerName, game, raid,
            strength, toughness, race, armHurt, wrestle, atCasino, shift, stake, sanjin, pouch);
    }
}
