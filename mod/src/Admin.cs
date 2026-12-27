// PZA's Cat Crawlers for Meitou. Author: PZA. Licence: GPLv3 or later.
// The admin console command `minigames` (handoff multiplayer how-to, section 9):
//   anyone   help, status, tables (every open table: its seat, game, dealer, player, stake in play), ledger [seat]
//   admin    on | off (the tables for this world, saved with it), reset [--yes], reload, close <seat>
// The console runs on the host's thread and never touches the world: the read-only answers come from the immutable view CrawlSystem
// publishes (TablesView; on a replica the server's, from the snapshot). Everything that changes the world is queued as a PzaAdminCommand
// and run by CrawlSystem.Inputs on the simulation thread, logged, and answered in the message line. A local world (single player, a
// dedicated server's own console) runs it as seat 0; a joined player's goes through the net shim, whose check takes it only from a seat whose
// verified identity is on the server's pza-admins.txt. This mod builds against Meitou 0.21.0, so the console command (Meitou 0.25+) is
// registered by reflection; on an older Meitou there is none.
using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using Meitou.Modding;
using Meitou.Simulation;

namespace PZA.CatCrawlers;

/// <summary>An admin subcommand of the mod's console command, run by the world (and sent from a replica to the server).</summary>
public sealed record PzaAdminCommand : SimCommand
{
    /// <summary>The console command's name (here always "minigames").</summary>
    public string Key { get; init; } = "";

    /// <summary>The words after it, joined by spaces ("off", "reset --yes", "close 2").</summary>
    public string Args { get; init; } = "";

    public const int MaxKey = 32;
    public const int MaxArgs = 256;

    public static void Write(BinaryWriter w, PzaAdminCommand c)
    {
        w.Write((byte)1);
        w.Write(Cut(c.Key, MaxKey));
        w.Write(Cut(c.Args, MaxArgs));
    }

    /// <summary>Reads <see cref="Write"/>'s bytes back; throws InvalidDataException (or EndOfStreamException) on anything else.</summary>
    public static PzaAdminCommand Read(BinaryReader r, long tick)
    {
        try
        {
            if (r.ReadByte() is var v && v != 1) throw new InvalidDataException($"admin command version {v}");
            string key = r.ReadString(), args = r.ReadString();
            if (key.Length > MaxKey || args.Length > MaxArgs) throw new InvalidDataException("admin command too long");
            return new PzaAdminCommand { Tick = tick, Key = key, Args = args };
        }
        catch (FormatException e)
        {
            throw new InvalidDataException("a bad admin command: " + e.Message, e);
        }
    }

    static string Cut(string? s, int n)
    {
        if (s is null) return "";
        if (s.Length <= n) return s;
        return char.IsHighSurrogate(s[n - 1]) ? s[..(n - 1)] : s[..n];   // never split a surrogate pair
    }
}

/// <summary>A server's PZA admin list: one verified identity a line, text after '#' and blank lines ignored; re-read when the file changes;
/// a missing or unreadable file means nobody.</summary>
public sealed class AdminList(Func<string> path)
{
    readonly object _lock = new();
    HashSet<string> _ids = new(StringComparer.Ordinal);
    (bool Exists, DateTime Written, long Length) _stamp = (false, DateTime.MinValue, -1);

    public static HashSet<string> Parse(string text)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in text.Split('\n'))
        {
            int hash = raw.IndexOf('#');
            var line = (hash >= 0 ? raw[..hash] : raw).Trim();
            if (line.Length > 0 && line.Length <= 128) ids.Add(line);
        }
        return ids;
    }

    public bool Contains(string? identity)
    {
        if (string.IsNullOrEmpty(identity)) return false;
        lock (_lock)
        {
            Refresh(false);
            return _ids.Contains(identity);
        }
    }

    public int Count(bool force = false)
    {
        lock (_lock)
        {
            Refresh(force);
            return _ids.Count;
        }
    }

    void Refresh(bool force)
    {
        try
        {
            var p = path();
            var info = new FileInfo(p);
            var stamp = info.Exists ? (true, info.LastWriteTimeUtc, info.Length) : (false, DateTime.MinValue, -1L);
            if (!force && stamp == _stamp) return;
            _stamp = stamp;
            _ids = info.Exists && info.Length <= 1 << 20 ? Parse(File.ReadAllText(p)) : new HashSet<string>(StringComparer.Ordinal);
        }
        catch
        {
            _ids = new HashSet<string>(StringComparer.Ordinal);   // unreadable: nobody
            _stamp = (false, DateTime.MinValue, -1);
        }
    }
}

public static class Admin
{
    public const string Key = "minigames";
    public const string Usage = "minigames [help | status | tables | ledger [seat] | on | off | reset [--yes] | reload | close <seat>]";

    /// <summary>The server's PZA admins (beside Meitou's own multiplayer allowlist.txt).</summary>
    public static readonly AdminList Admins = new(AdminsPath);

    /// <summary>Meitou.Content.DataFolder.Folder("multiplayer", "pza-admins.txt"), found by name (this mod builds against 0.21.0); "" without it.</summary>
    static string AdminsPath()
    {
        try
        {
            // DataFolder lives in Meitou.Core.dll, not MeitouClient.dll (0.4.4 looked in the wrong assembly: the list was always empty)
            var type = Type.GetType("Meitou.Content.DataFolder, Meitou.Core")
                ?? AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("Meitou.Content.DataFolder")).FirstOrDefault(t => t is not null);
            var folder = type?.GetMethod("Folder", [typeof(string[])]);
            return folder?.Invoke(null, [new[] { "multiplayer", "pza-admins.txt" }]) as string ?? "";
        }
        catch { return ""; }
    }

    /// <summary>Who gave a command: set by the net shim (a seat's verified identity, "server" for seat 0); null before 0.27.1.</summary>
    public static Func<World, SimCommand, string>? WhoOf;

    /// <summary>Answers the seat that gave a command in its message line (world.Post(command, text)): set by the net shim; null before 0.27.1.</summary>
    public static Action<World, SimCommand, string>? Reply;

    /// <summary>Answers to post at the next inputs phase (the shim's refusals: its check runs between ticks).</summary>
    public static readonly ConcurrentQueue<(SimCommand Command, string Text)> PendingReplies = new();

    /// <summary>The newest admin result in this process, for `minigames status`.</summary>
    public static volatile string? LastResult;

    static string s_folder = "";
    static string s_version = "?";

    // ---- registration (by reflection: ModContext.AddConsoleCommand is Meitou 0.25+, this mod builds against 0.21.0)

    static PropertyInfo? s_args, s_selected, s_tick, s_enqueue;

    public static void Register(ModContext context, string version)
    {
        s_folder = context.Folder;
        s_version = version;
        try
        {
            var add = context.GetType().GetMethod("AddConsoleCommand");
            var funcType = add?.GetParameters() is { Length: 4 } ps ? ps[3].ParameterType : null;
            var ctxType = funcType is { IsGenericType: true } ? funcType.GetGenericArguments()[0] : null;
            if (add is null || funcType is null || ctxType is null) { Log.Line("admin: no console commands on this Meitou (needs 0.25+)"); return; }
            s_args = ctxType.GetProperty("Arguments");
            s_selected = ctxType.GetProperty("Selected");
            s_tick = ctxType.GetProperty("Tick");
            s_enqueue = ctxType.GetProperty("Enqueue");
            var p = Expression.Parameter(ctxType, "c");
            var body = Expression.Call(typeof(Admin).GetMethod(nameof(ConsoleBoxed), BindingFlags.NonPublic | BindingFlags.Static)!, Expression.Convert(p, typeof(object)));
            var del = Expression.Lambda(funcType, body, p).Compile();
            add.Invoke(context, [Key, Usage, Strings.T("cmd.summary"), del]);
            Log.Line($"admin: console command '{Key}' ({Usage})");
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            var inner = e is TargetInvocationException { InnerException: { } i } ? i : e;
            Log.Line($"admin: console command off ({inner.GetType().Name}: {inner.Message})");
        }
    }

    [ThreadStatic] static object? s_lastCtx;

    static string ConsoleBoxed(object ctx)
    {
        try
        {
            s_lastCtx = ctx;
            var args = (s_args?.GetValue(ctx) as IEnumerable<string> ?? []).Select(a => a.Trim()).Where(a => a.Length > 0).ToList();
            long tick = s_tick?.GetValue(ctx) is long t ? t : 0;
            var enqueue = s_enqueue?.GetValue(ctx) as Action<SimCommand>;
            return Console(args, tick, enqueue, Multiplayer.Joined());
        }
        catch (Exception e)
        {
            return $"minigames: {e.GetType().Name}: {e.Message}";
        }
    }

    /// <summary>The console command (host's thread). <paramref name="joined"/>: this game is a replica of a server.</summary>
    public static string Console(IReadOnlyList<string> args, long tick, Action<SimCommand>? enqueue, bool joined)
    {
        string sub = args.Count == 0 ? "help" : args[0].ToLowerInvariant();
        var rest = args.Skip(1).ToList();
        var view = joined ? NetView.View() : CrawlSystem.View;
        switch (sub)
        {
            case "help": return Help();
            case "status": return Status(view, joined);
            case "tables": return Tables(view);
            case "sit":    // as the F10 row: the selected character sits at the nearest dealer's table (this game's own seat; for tests and pads)
                if (s_selected?.GetValue(s_lastCtx) is IReadOnlyList<CharacterId> sel && sel.Count > 0) { CrawlWindow.Ask(CharacterId.None, sel); return "minigames sit: asked"; }
                return "minigames sit: select one of your characters first";
            case "tune":   // the live arm-wrestling scene's numbers (display only, this game only, never saved)
                if (rest.Count == 0) return "minigames tune: " + (SceneLink.Tune.IsEmpty ? "nothing set" : string.Join(", ", SceneLink.Tune.OrderBy(k => k.Key).Select(k => $"{k.Key}={k.Value:0.###}")));
                if (rest.Count == 2 && rest[1] == "off") { SceneLink.Tune.TryRemove(rest[0], out _); return $"minigames tune: {rest[0]} back to its default"; }
                if (rest.Count != 2 || !float.TryParse(rest[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float tv))
                    return "minigames tune <key> <number | off>";
                SceneLink.Tune[rest[0]] = tv;
                return $"minigames tune: {rest[0]} = {tv:0.###}";
            case "ledger": return Ledger(view, rest.FirstOrDefault());
            case "on" or "off" or "reload":
                return Send(enqueue, tick, joined, sub);
            case "close":
                if (rest.Count == 0 || !int.TryParse(rest[0], out int seat) || seat < 0) return "minigames close: name the table by its seat number (minigames tables lists them)";
                return Send(enqueue, tick, joined, "close " + seat);
            case "reset":
                if (!rest.Any(a => a == "--yes"))
                    return $"minigames reset: would close every table, drop every hand, raid, shift and Sanjin match in play and clear every seat's ledger "
                         + $"({view?.Seats.Length ?? 0} seats now); casino stakes and arm-wrestling records stay. Add --yes to do it.";
                return Send(enqueue, tick, joined, "reset --yes");
            default:
                return $"minigames: no subcommand '{sub}'.\n" + Help();
        }
    }

    static string Send(Action<SimCommand>? enqueue, long tick, bool joined, string args)
    {
        if (joined && !Seats.Net)
            return $"minigames {args}: admin commands from a joined game need Meitou 0.27.1+ (the networked mod API) on both sides.";
        var cmd = new PzaAdminCommand { Tick = tick, Key = Key, Args = args };
        if (!Multiplayer.Send(cmd))
        {
            if (enqueue is null) return $"minigames {args}: this console cannot queue commands";
            enqueue(cmd);
        }
        return joined
            ? $"minigames {args}: sent to the server; its answer comes in the message line (only an admin on the server's pza-admins.txt is taken)."
            : $"minigames {args}: queued for the next tick; the result goes to the message line and the log (and `minigames status`).";
    }

    public static string Help() => Strings.T("cmd.help");

    static string GameName(TableGame g) => g switch
    {
        TableGame.CatCrawlers => "Cat Crawlers", TableGame.LootersRights => "Looter's Rights", TableGame.ArmWrestling => "Arm Wrestling",
        TableGame.Overcharge => "Overcharge", TableGame.Sanjin => "Sanjin", _ => g.ToString(),
    };

    static string Status(TablesView? view, bool joined)
    {
        var sb = new StringBuilder($"PZA's Minigames {s_version}: ");
        sb.Append(joined ? "joined game (the tables run on the server); " : "");
        if (view is null || view.World == 0) sb.Append(joined ? "no tables received from the server yet (is the mod on there?)" : "no world running");
        else
        {
            int open = view.Seats.Count(s => s.Pub.Open);
            sb.Append($"world {view.World}: tables {(view.On ? "ON" : "OFF")} (saved with the world); {view.Seats.Length} seat(s), {open} table(s) open");
        }
        sb.Append($"; multiplayer: {(Seats.Net ? "on (tables per seat, money checked by the server)" : "single player only on this Meitou (needs 0.27.1+)")}");
        if (Seats.Net && !joined) sb.Append($"; pza-admins.txt: {Admins.Count()} identities");
        sb.Append("; counters: ").Append(Counters.Dump() is { Length: > 0 } c ? (c.Length > 400 ? c[..400] + "..." : c) : "none");
        if (LastResult is { } last) sb.Append($"; last admin command: {last}");
        return sb.ToString();
    }

    public static string Tables(TablesView? view)
    {
        if (view is null || view.World == 0) return "minigames tables: no world running (or nothing received from the server yet)";
        var open = view.Seats.Where(s => s.Pub.Open).ToList();
        if (open.Count == 0) return $"minigames tables: none open ({view.Seats.Length} seat(s)); tables {(view.On ? "on" : "OFF")}";
        return "minigames tables:\n" + string.Join("\n", open.Select(s =>
            $"  seat {s.Seat}: {GameName(s.Pub.Game)}, dealer {Name(s.Pub.DealerName)}, player {Name(s.Pub.PlayerName)}, purse c.{s.Pub.Money}, "
            + $"stake in play {(s.Stake > 0 ? "c." + s.Stake : "none")}"));
    }

    static string Name(string n) => n.Length > 0 ? n : "(unnamed)";

    public static string Ledger(TablesView? view, string? seatArg)
    {
        if (view is null || view.World == 0) return "minigames ledger: no world running (or nothing received from the server yet)";
        IEnumerable<SeatPub> seats = view.Seats;
        if (seatArg is not null)
        {
            if (!int.TryParse(seatArg, out int seat)) return "minigames ledger: name a seat by its number, or none for every seat";
            seats = seats.Where(s => s.Seat == seat);
        }
        var lines = seats.Select(s =>
        {
            var l = new Ledger();
            if (!l.Load(s.Pub.Ledger)) return $"  seat {s.Seat}: no ledger";
            return $"  seat {s.Seat}: {l.Hands} hands, {l.Licks} licks, best chain {l.BestChain}, biggest pot c.{l.BiggestPot}, {l.Raids} raids, "
                   + $"staked c.{l.Staked}, paid c.{l.Paid}, net c.{l.Net}";
        }).ToList();
        return lines.Count == 0 ? $"minigames ledger: no seat {seatArg}" : "minigames ledger:\n" + string.Join("\n", lines);
    }

    /// <summary>The server's check of a remote seat's admin command (called by the net shim). Logs a refusal and queues its answer.</summary>
    public static bool Allowed(World world, SimCommand cmd, int seat, string? identity, string args)
    {
        if (seat == 0) return true;
        if (Admins.Contains(identity)) return true;
        Log.Line($"admin: refused \"{Key} {args}\" from {identity ?? $"seat {seat} with no identity"} (not on pza-admins.txt)");
        if (PendingReplies.Count < 64) PendingReplies.Enqueue((cmd, "admin command: you are not on this server's PZA admin list"));
        return false;
    }

    /// <summary>Who gave a command, for the log.</summary>
    public static string Who(World world, SimCommand cmd) => WhoOf?.Invoke(world, cmd) ?? (Seats.Net ? "server" : "single player");

    /// <summary>Logs and answers an admin result (CrawlSystem.Inputs, serial).</summary>
    public static void Done(World world, PzaAdminCommand cmd, string result)
    {
        Log.Line($"admin: {Who(world, cmd)} ran \"{cmd.Key} {cmd.Args}\" -> {result}");
        LastResult = $"{cmd.Key} {cmd.Args}: {result}";
        Answer(world, cmd, $"{cmd.Key} {cmd.Args}: {result}");
    }

    static void Answer(World world, SimCommand cmd, string text)
    {
        if (Reply is { } r) r(world, cmd, text);
        else Seats.Post(world, 0, text);
    }

    /// <summary>Posts the queued answers (CrawlSystem.Inputs, serial).</summary>
    public static void Drain(World world)
    {
        while (PendingReplies.TryDequeue(out var r)) Answer(world, r.Command, r.Text);
    }

    /// <summary>reload: re-reads pza-admins.txt and the language file.</summary>
    public static string Reload()
    {
        int admins = Admins.Count(force: true);
        foreach (var line in Strings.Init(s_folder, global::Meitou.Localisation.Loc.Language?.Code ?? "en")) Log.Line(line);
        return $"re-read pza-admins.txt ({admins} identities) and the language file; the tables have no other settings on the server";
    }
}
