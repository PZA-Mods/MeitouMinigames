// PZA's Cat Crawlers for Meitou. Author: PZA. Licence: GPLv3 or later.
// The tables a server shows its players (multiplayer, Meitou 0.27.1 nightlies on). The server's CrawlSystem keeps one table per seat and
// publishes them all as one snapshot extra (TablesView, written by the net shim's codec); each player's window reads the server's snapshot
// from its own session and picks its own seat's table: the one of its own faction, found from its own squads (WorldSnapshot.PlayerSquads,
// which a replica's snapshot holds for its own seat only). Every member is read by name; a failure answers "no table" (never throws).
using System.Reflection;
using Meitou.Simulation;

namespace PZA.CatCrawlers;

/// <summary>One seat's table as the server sees it; Stake: the stake in play the server holds a payout to (0: none).</summary>
public sealed record SeatPub(int Seat, int Faction, Published Pub, long Stake = 0);

/// <summary>Every seat's table (the snapshot extra "tables"); On: the tables are on for this world (`minigames on|off`).</summary>
public sealed record TablesView(int World, SeatPub[] Seats, bool On = true);

public static class NetView
{
    static PropertyInfo? s_snapshot;
    static Type? s_sessionType;
    static object? s_lastSession;
    static int s_lastWorld = int.MinValue;
    static int s_faction = -1;
    static long s_factionTick = long.MinValue;

    static void ResetForSession(object? session)
    {
        if (ReferenceEquals(session, s_lastSession)) return;
        s_lastSession = session;
        s_lastWorld = int.MinValue;
        s_faction = -1;
        s_factionTick = long.MinValue;
        s_last = null;
    }

    /// <summary>The server's snapshot this game shows (the joined session's CurrentSnapshot), or null.</summary>
    public static WorldSnapshot? Snapshot()
    {
        try
        {
            var session = Multiplayer.RawSession();
            ResetForSession(session);
            if (session is null) return null;
            var type = session.GetType();
            if (type != s_sessionType) { s_sessionType = type; s_snapshot = type.GetProperty("CurrentSnapshot"); }
            return s_snapshot?.GetValue(session) as WorldSnapshot;
        }
        catch { return null; }
    }

    /// <summary>The server's tables in this game's snapshot, or null.</summary>
    public static TablesView? View() => Snapshot() is { } snap ? Tables(snap) : null;

    // WorldSnapshot.Extras (0.24+), found by name: this mod builds against 0.21.0
    static readonly PropertyInfo? s_extras = typeof(WorldSnapshot).GetProperty("Extras");

    static TablesView? Tables(WorldSnapshot snap)
    {
        try { return (s_extras?.GetValue(snap) as System.Collections.IEnumerable)?.OfType<TablesView>().FirstOrDefault(); }
        catch { return null; }
    }

    /// <summary>This player's own faction, from the first of its squads' members the snapshot shows (-1: unknown).</summary>
    public static int MyFaction(WorldSnapshot snap)
    {
        if (snap.Tick == s_factionTick) return s_faction;
        s_factionTick = snap.Tick;
        try
        {
            var mine = new HashSet<CharacterId>();
            foreach (var squad in snap.PlayerSquads ?? []) foreach (var id in squad.Members ?? []) mine.Add(id);
            foreach (var c in snap.Characters)
                if (mine.Contains(c.Id)) return s_faction = c.Faction;
        }
        catch { }
        return s_faction = -1;
    }

    static Published? s_last;

    /// <summary>This player's own table in the server's view (null: no server snapshot). A snapshot that does not show it (its squads not
    /// known yet) answers the last one seen, so the window does not close and reopen. Players sharing one faction (a clan) share its first
    /// seat's table: one table per faction.</summary>
    public static Published? Mine()
    {
        if (Snapshot() is not { } snap) return s_last = null;
        if (Tables(snap) is not { } view) return s_last;
        if (view.World != s_lastWorld)
        {
            s_lastWorld = view.World;
            s_faction = -1;
            s_factionTick = long.MinValue;
            s_last = null;
        }
        int faction = MyFaction(snap);
        if (faction < 0) return s_last;
        foreach (var s in view.Seats) if (s.Faction == faction) return s_last = s.Pub;
        return s_last;
    }
}
