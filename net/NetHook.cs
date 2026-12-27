// PZA's Cat Crawlers for Meitou: multiplayer (the net shim). Author: PZA. Licence: GPLv3 or later.
// Registers what a server needs to run the card tables for every player (MeitouClient's networked mod API, code-mod API 9):
//   commands   OpenTable, CloseTable, TableEvent, TableState, RaidState, ShiftState, SanjinState, SanjinPouchState, WrestleResult, Say:
//              each with a codec (a version byte first, lists and texts capped on read) and an allow: the seat owns the characters it
//              names. The money itself is checked again in CrawlSystem.Apply (Payouts: a remote seat's stakes and payouts follow the rules).
//   the view   "tables": every seat's table (TablesView), published by a small system (ViewSource) from CrawlSystem.View
//   the seats  Seats' hooks read World.Players: a command's seat, a seat's faction, its purse and its message line
// Loaded only on a Meitou that has the API (NetLink.cs in the main mod).
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Network;

namespace PZA.CatCrawlers.Net;

public static class NetHook
{
    public static string Register(ModContext ctx)
    {
        ctx.RegisterCommand("open", Codec.Of<OpenTable>(Wire.WriteOpen, Wire.ReadOpen), (w, c) => c.Players.Length <= Wire.MaxPlayers && c.Players.All(p => Owns(w, c, p)));
        ctx.RegisterCommand("close", Codec.Of<CloseTable>((b, c) => Wire.Text(b, c.Bye), (r, t) => new CloseTable(Wire.Text(r)) { Tick = t }), (_, _) => true);
        ctx.RegisterCommand("event", Codec.Of<TableEvent>(Wire.WriteEvent, Wire.ReadEvent), (_, _) => true);
        ctx.RegisterCommand("table", Codec.Of<TableState>((b, c) => Wire.Longs(b, c.Table), (r, t) => new TableState(Wire.Longs(r, 64)) { Tick = t }), (_, c) => c.Table.Length <= 64);
        ctx.RegisterCommand("raid", Codec.Of<RaidState>((b, c) => Wire.Longs(b, c.Raid), (r, t) => new RaidState(Wire.Longs(r, 96)) { Tick = t }), (_, c) => c.Raid.Length <= 96);
        ctx.RegisterCommand("shift", Codec.Of<ShiftState>((b, c) => Wire.Longs(b, c.Shift), (r, t) => new ShiftState(Wire.Longs(r, 32)) { Tick = t }), (_, c) => c.Shift.Length <= 32);
        ctx.RegisterCommand("sanjin", Codec.Of<SanjinState>((b, c) => Wire.Longs(b, c.Sanjin), (r, t) => new SanjinState(Wire.Longs(r, 256)) { Tick = t }), (_, c) => c.Sanjin.Length <= 256);
        ctx.RegisterCommand("pouch", Codec.Of<SanjinPouchState>((b, c) => Wire.Longs(b, c.Pouch), (r, t) => new SanjinPouchState(Wire.Longs(r, 140)) { Tick = t }), (_, c) => c.Pouch.Length <= 140);
        ctx.RegisterCommand("wrestle", Codec.Of<WrestleResult>(Wire.WriteWrestle, Wire.ReadWrestle), (w, c) => Owns(w, c, c.Player));
        ctx.RegisterCommand("say", Codec.Of<Say>((b, c) => { Wire.Id(b, c.Who); Wire.Text(b, c.Text); }, (r, t) => new Say(Wire.Id(r), Wire.Text(r)) { Tick = t }), (_, c) => c.Text.Length <= Wire.MaxText);
        ctx.RegisterCommand("admin", new AdminCodec(), AllowAdmin);
        ctx.RegisterSnapshotExtra("tables", Codec.View());
        ctx.AddSystem("pza.catcrawlers.net", _ => new ViewSource(), SystemAnchor.End);

        // the seat hooks last: until here every table is seat 0's (single player)
        Seats.Of = c => c.Seat;
        Seats.FactionOf = (w, seat) => Faction(w, seat)?.Index ?? (seat == 0 ? w.Player.Faction : -1);
        Seats.MoneyOf = (w, seat) => Faction(w, seat) is { } f ? f.Money : seat == 0 ? w.Player.Money : 0;
        Seats.SetMoney = (w, seat, cats) =>
        {
            if (Faction(w, seat) is { } f) f.Money = cats;
            else if (seat == 0) w.Player.Money = cats;
        };
        Seats.Post = (w, seat, text) =>
        {
            if (Faction(w, seat) is { } f) w.Post(f, text);
            else if (seat == 0) w.Post(text);
        };
        Seats.OfFaction = (w, faction) =>
        {
            try { foreach (var s in w.Players.Seats) if (s.Faction?.Index == faction) return s.Id; }
            catch { }
            return faction == w.Player.Faction ? 0 : -1;
        };
        Seats.OfTalk = static (w, npc, player) =>
        {
            try
            {
                if (w.SystemOf<Meitou.Simulation.Dialogue.DialogueSystem>() is { } talks)
                    foreach (var s in w.Players.Seats)
                        if (talks.PublishConversation(w, s) is { } view && view.Npc == npc && view.Player == player) return s.Id;
            }
            catch { }
            return Math.Max(0, Seats.OfCharacter(w, player));
        };
        Seats.All = w =>
        {
            try { return [.. w.Players.Seats.Select(s => s.Id)]; }
            catch { return [0]; }
        };
        Admin.WhoOf = static (w, c) => { try { return w.Players.SeatOf(c) is { Id: > 0 } s ? s.PlayerId ?? $"seat {s.Id} with no identity" : "server"; } catch { return "server"; } };
        Admin.Reply = static (w, c, text) => w.Post(c, text);
        Seats.Net = true;
        return "on (10 table commands with server checks, the admin command, the \"tables\" snapshot extra; tables kept per seat)";
    }

    /// <summary>The server's check of a remote seat's admin command: seat 0, or a verified identity on pza-admins.txt (Admin.Allowed logs a refusal).</summary>
    static bool AllowAdmin(World w, PzaAdminCommand c)
    {
        try
        {
            if (c.Key != Admin.Key || w.Players.SeatOf(c) is not { } seat) return false;
            return Admin.Allowed(w, c, seat.Id, seat.PlayerId, c.Args);
        }
        catch { return false; }
    }

    static Meitou.Simulation.Player.PlayerFaction? Faction(World w, int seat)
    {
        try { return w.Players.Seat(seat)?.Faction; }
        catch { return null; }
    }

    /// <summary>The command's seat may name this character: seat 0 (the host, the world itself) always; another seat only its own faction's.</summary>
    static bool Owns(World w, SimCommand c, CharacterId id)
    {
        try
        {
            if (w.Players.SeatOf(c) is not { } seat) return false;
            if (seat.Id == 0) return true;
            return seat.Faction is { } f && w.Characters.TryResolveNext(id, out int slot) && w.Characters.Cold(slot) is { } cold && cold.Faction == f.Index;
        }
        catch { return false; }
    }
}

/// <summary>Publishes the tables (CrawlSystem.View) as the "tables" snapshot extra; it changes nothing in the world.</summary>
sealed class ViewSource : ISnapshotSource
{
    public object Publish(World world) => CrawlSystem.View ?? new TablesView(0, []);
    public void Inputs(World world, IReadOnlyList<SimCommand> commands) { }
    public void Schedule(World world) { }
    public void Think(World world, Partition partition) { }
    public void Move(World world, Partition partition) { }
    public void BeforeAct(World world, Partition partition) { }
    public void Act(World world, Partition partition, EffectBuffer effects) { }
    public void Apply(World world, ref Effect effect) { }
    public void SlowWorld(World world) { }
}

sealed class AdminCodec : ICommandCodec<PzaAdminCommand>
{
    public void Write(BinaryWriter w, PzaAdminCommand c) => PzaAdminCommand.Write(w, c);
    public PzaAdminCommand Read(BinaryReader r, long tick) => PzaAdminCommand.Read(r, tick);
}

/// <summary>Codecs from two delegates.</summary>
static class Codec
{
    sealed class Command<T>(Action<BinaryWriter, T> write, Func<BinaryReader, long, T> read) : ICommandCodec<T> where T : SimCommand
    {
        public void Write(BinaryWriter w, T c) { w.Write(Wire.Version); write(w, c); }
        public T Read(BinaryReader r, long tick)
        {
            byte v = r.ReadByte();
            if (v != Wire.Version) throw new InvalidDataException($"PZA Cat Crawlers command version {v} (this build reads {Wire.Version})");
            return read(r, tick);
        }
    }

    public static ICommandCodec<T> Of<T>(Action<BinaryWriter, T> write, Func<BinaryReader, long, T> read) where T : SimCommand => new Command<T>(write, read);

    sealed class Tables : ISnapshotExtraCodec<TablesView>
    {
        public void Write(BinaryWriter w, TablesView v) { w.Write(Wire.Version); Wire.WriteView(w, v); }
        public TablesView Read(BinaryReader r)
        {
            byte v = r.ReadByte();
            if (v != Wire.Version) throw new InvalidDataException($"PZA Cat Crawlers tables version {v} (this build reads {Wire.Version})");
            return Wire.ReadView(r);
        }
    }

    public static ISnapshotExtraCodec<TablesView> View() => new Tables();
}
