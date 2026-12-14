// PZA's Cat Crawlers for Meitou. Author: PZA. Licence: GPLv3 or later.
// The link to the net shim (PZACatCrawlers.Net.dll, repo folder net/, built against a Meitou 0.27.1 nightly with the networked mod API:
// RegisterCommand, RegisterSnapshotExtra). This mod is built against an older Meitou and cannot name that API; on a game that has it
// (ModContext.RegisterCommand found by reflection) the shim is loaded from the mod's own folder by name and registers the table commands
// with their codecs and server checks, the "tables" snapshot extra, and the seat hooks (Seats). On an older Meitou nothing of the shim is
// touched and the game is single player only, as before. Never throws.
using System.Reflection;
using System.Runtime.Loader;
using Meitou.Modding;

namespace PZA.CatCrawlers;

static class NetLink
{
    public const string Assembly = "PZACatCrawlers.Net";

    public static void Start(ModContext context)
    {
        if (context.GetType().GetMethod("RegisterCommand") is null)
        {
            Log.Line("multiplayer: this Meitou has no networked mod API; card tables are single player only");
            return;
        }
        try
        {
            var alc = AssemblyLoadContext.GetLoadContext(typeof(NetLink).Assembly) ?? AssemblyLoadContext.Default;
            var asm = alc.Assemblies.FirstOrDefault(a => a.GetName().Name == Assembly) ?? alc.LoadFromAssemblyName(new AssemblyName(Assembly));
            var register = asm.GetType("PZA.CatCrawlers.Net.NetHook")?.GetMethod("Register");
            if (register is null) { Log.Line($"multiplayer: off ({Assembly}.dll has no NetHook.Register)"); return; }
            Log.Line("multiplayer: " + (register.Invoke(null, [context]) as string ?? "no answer"));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Seats.Net = false;
            var inner = e is TargetInvocationException { InnerException: { } i } ? i : e;
            Log.Line($"multiplayer: off ({inner.GetType().Name}: {inner.Message}); card tables are single player only");
        }
    }
}
