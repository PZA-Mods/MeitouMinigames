// PZA's Cat Crawlers for Meitou. Author: PZA. Licence: GPLv3 or later.
// The link to Meitou's official hooks (PZACatCrawlers.Hooks.dll, repo folder hooks/, built against a Meitou 0.23.0+): the dealer's "yes"
// through IDialogueChoiceFilter, the 1-9 answer keys through UiRegistration.AddKeyInput. This mod is built against 0.21.0 and cannot name
// them; the assembly is loaded by name only where both exist. Each hook that registers replaces one patch (DealerTalk); one that does not
// (an older Meitou, a missing file) leaves that patch in use. Never throws.
using System.Reflection;
using System.Runtime.Loader;
using Meitou.Game.Ui;
using Meitou.Modding;
using Meitou.Simulation;

namespace PZA.CatCrawlers;

public static class HookLink
{
    public const string Assembly = "PZACatCrawlers.Hooks";

    /// <summary>The dealer's "yes" goes through Meitou's dialogue choice filter: DialogueSystem.Choose is not patched.</summary>
    public static bool Choices { get; private set; }
    /// <summary>1-9 go through Meitou's interface keys: DialogueWindow.DialogueKey is not patched.</summary>
    public static bool Keys { get; private set; }

    public static void Start(ModContext context)
    {
        Choices = Keys = false;
        if (typeof(World).Assembly.GetType("Meitou.Simulation.Dialogue.IDialogueChoiceFilter") is null || typeof(UiRegistration).GetMethod("AddKeyInput") is null)
        {
            Log.Line("official hooks: this Meitou has none for dialogue choices and keys (0.23.0 adds them); the mod's own patches are used");
            return;
        }
        Type? hooks;
        try
        {
            var alc = AssemblyLoadContext.GetLoadContext(typeof(HookLink).Assembly) ?? AssemblyLoadContext.Default;
            var asm = alc.Assemblies.FirstOrDefault(a => a.GetName().Name == Assembly) ?? alc.LoadFromAssemblyName(new AssemblyName(Assembly));
            hooks = asm.GetType("PZA.CatCrawlers.Hooks.TableHooks");
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Log.Line($"official hooks: off ({e.GetType().Name}: {e.Message}); the mod's own patches are used");
            return;
        }
        Choices = Register(hooks, "Choices", context);
        Keys = Register(hooks, "Keys", context);
        Log.Line($"official hooks: dealer's \"yes\" {(Choices ? "on" : "OFF (patched instead)")}, answer keys 1-9 {(Keys ? "on" : "OFF (patched instead)")}");
    }

    static bool Register(Type? hooks, string name, ModContext context)
    {
        try
        {
            if (hooks?.GetMethod(name) is not { } method) return false;
            method.Invoke(null, [context]);
            return true;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            var inner = e is TargetInvocationException { InnerException: { } i } ? i : e;
            Log.Line($"official hooks: {name} not registered ({inner.GetType().Name}: {inner.Message})");
            return false;
        }
    }
}
