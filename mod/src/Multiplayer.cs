// PZA's Cat Crawlers for Meitou. Author: PZA. Licence: GPLv3 or later.
// Multiplayer (Meitou 0.27.1 nightlies on). With the networked mod API (the net shim registered: Seats.Net) a joined game sends its table
// commands through its session (Send) and reads its own seat's table from the server's snapshot (NetView). Without it (a Meitou that has
// multiplayer but not the API) nobody can see a table on a server: the dialogue hooks pass the conversation on to the vanilla game there
// (the dealer's "Sure, why not." plays his own text game), and a joined player's window says the tables are off. Single player (seat 0, a
// WorldSession, no server scaling) answers false to every test here: today's behaviour.
// Every member is found by name and optional; a failure to read = "not multiplayer". Nothing here throws.
using System.Reflection;
using HarmonyLib;
using Meitou.Game.Host;
using Meitou.Simulation;
using PZA.MeitouUi;

namespace PZA.CatCrawlers;

public static class Multiplayer
{
    static bool s_bound, s_serverBound;
    static FieldInfo? s_sessionField;
    static PropertyInfo? s_sessionProp, s_server;
    static bool s_noted;

    /// <summary>The log line, once per joined game (again after a WorldSession is back, e.g. leaving to the title).</summary>
    public const string NoteLine = "multiplayer: card tables are not available in a joined game (it needs the game's own world); it stays off until you play single player.";

    static void Bind()
    {
        try
        {
            if (!s_serverBound)
            {
                s_serverBound = true;
                s_server = AccessTools.Property(typeof(WorldSettings), "Server");   // a dedicated server's scaling (0.27.1 nightlies); null in single player
            }
            // PZA's Meitou UI resolves PlayerInterface at install: bind once it is there
            if (s_bound || Access.PlayerInterface is not { } pi) return;
            s_bound = true;
            s_sessionField = AccessTools.Field(pi, "Session");
            if (s_sessionField is null || s_sessionField.IsStatic) { s_sessionField = null; s_sessionProp = AccessTools.Property(pi, "Session"); }
            if (s_sessionProp is not null && (s_sessionProp.GetMethod is not { IsStatic: false } || s_sessionProp.GetIndexParameters().Length != 0)) s_sessionProp = null;
        }
        catch { s_sessionField = null; s_sessionProp = null; }
    }

    /// <summary>PlayerInterface.Session as an object (a WorldSession in single player, a ClientSession in a joined game), or null.</summary>
    public static object? RawSession()
    {
        try
        {
            Bind();
            if (PzaUi.Player is not { } p) return null;
            return s_sessionField is not null ? s_sessionField.GetValue(p) : s_sessionProp?.GetValue(p);
        }
        catch { return null; }
    }

    /// <summary>This game shows a server's world it joined (the session is not a WorldSession). False when it cannot tell.</summary>
    public static bool Joined() => RawSession() is { } raw && raw is not WorldSession;

    static Type? s_sendType;
    static MethodInfo? s_enqueue;
    static PropertyInfo? s_commandTick;

    /// <summary>A joined game sends a command through its session (ClientSession.Enqueue, stamped with its CommandTick): the server takes it
    /// when the net shim registered it. False: not joined, or the session cannot send (the caller uses ModContext.Enqueue).</summary>
    public static bool Send(SimCommand c)
    {
        try
        {
            if (RawSession() is not { } session || session is WorldSession) return false;
            var type = session.GetType();
            if (type != s_sendType)
            {
                s_sendType = type;
                s_enqueue = type.GetMethod("Enqueue", [typeof(SimCommand)]);
                s_commandTick = type.GetProperty("CommandTick");
            }
            if (s_enqueue is null) return false;
            if (s_commandTick?.GetValue(session) is long tick) c = c with { Tick = tick };
            s_enqueue.Invoke(session, [c]);
            return true;
        }
        catch (Exception e)
        {
            Log.Few("mp.send", $"multiplayer: a table command could not be sent ({e.GetType().Name})", 3);
            return false;
        }
    }

    /// <summary>The world is a server's (WorldSettings.Server set): its players see it only as replicas. False when it cannot tell.</summary>
    public static bool ServerWorld(World? world)
    {
        try
        {
            Bind();
            return world is not null && s_server?.GetValue(world.Settings) is not null;
        }
        catch { return false; }
    }

    /// <summary>A table cannot be shown for this world's conversation: a server's world, or a joined game in this process, on a Meitou
    /// without the networked mod API (the net shim did not register: Seats.Net is false).</summary>
    public static bool NoTable(World? world) => !Seats.Net && (ServerWorld(world) || Joined());

    /// <summary>Whether the joined-game off notice should be logged (joined game without the net shim; pure for checks).</summary>
    public static bool ShouldNoteOff(bool joined, bool netOn) => joined && !netOn;

    /// <summary>The log line once per joined game without the net shim (call it when the tables are asked for while joined).</summary>
    public static void Note()
    {
        if (Seats.Net || s_noted) return;
        s_noted = true;
        Log.Line(NoteLine);
    }

    /// <summary>Once a frame: a joined game without the net shim is noted once at its start; the note is armed again once a WorldSession is back.</summary>
    public static void Frame()
    {
        if (ShouldNoteOff(Joined(), Seats.Net)) Note();
        else s_noted = false;
    }
}
