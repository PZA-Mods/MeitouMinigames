// PZA's Cat Crawlers for Meitou: the link to the shader-drawn Overcharge machine (prototype, 2026-12-08). Author: PZA. Licence: GPLv3 or later.
// PZACatCrawlers.Shader.dll (repo folder shader/, built against a Meitou with PostTexture, 0.27.1+) holds the post pass. This mod stays built
// against 0.21.0: it finds that assembly in its own load context and calls MachinePass.Start by reflection; Start says "on" only when the
// game has PostTexture, so on an older Meitou (or with the setting off) the machine is drawn the old way, from stacked interface pictures.
// While it runs, BindMachine publishes the machine's state here once a frame (Publish) and the pass reads it on the render thread
// (Snapshot). The window says when the machine leaves the screen (Hide: closed, another table, the tinker cards); a state older than two
// seconds is dropped too. Not a shorter age: a frame that stalls (a screenshot, a hitch) would blink the machine out (headless 2026-12-08).
using System.Diagnostics;
using System.Runtime.Loader;
using Meitou.Modding;

namespace PZA.CatCrawlers;

static class ShaderLink
{
    // the snapshot's layout: MachinePass's S* constants (shader/MachinePass.cs)
    public const int SRect = 0, SSym = 4, SFrac = 16, SSpeed = 19, SWin = 22, SNeon = 31, SOverAge = 34, SHeat = 35, SSpin = 36, Length = 40;

    static readonly object s_lock = new();
    static readonly float[] s_state = new float[Length];
    static readonly float[] s_out = new float[Length];
    static readonly Stopwatch s_clock = Stopwatch.StartNew();
    static double s_stamp = -9;
    static bool s_shown;

    /// <summary>Whether the pass started (this Meitou has PostTexture and the shader assembly loaded).</summary>
    public static bool Running { get; private set; }

    /// <summary>Whether the machine is drawn by the pass now (running and the setting on).</summary>
    public static bool Active => Running && Sfx.Settings.ShaderMachine;

    /// <summary>Starts the pass when it can; logs why not otherwise. Never throws.</summary>
    public static void Start(ModContext context)
    {
        try
        {
            var alc = AssemblyLoadContext.GetLoadContext(typeof(ShaderLink).Assembly);
            var asm = alc?.Assemblies.FirstOrDefault(a => a.GetName().Name == "PZACatCrawlers.Shader");
            var start = asm?.GetType("PZA.CatCrawlers.Shader.MachinePass")?.GetMethod("Start");
            if (start is null) { Log.Line("overcharge shader: off (PZACatCrawlers.Shader.dll not loaded)"); return; }
            Func<float[]?> snapshot = Snapshot;
            Action<string> log = Log.Line;
            string result = start.Invoke(null, [context, context.Folder, snapshot, log]) as string ?? "off: no answer";
            Running = result == "on";
            Log.Line("overcharge shader: " + result + (Running && !Sfx.Settings.ShaderMachine ? " (the setting is off: the old machine is drawn)" : ""));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Running = false;
            var inner = e is System.Reflection.TargetInvocationException { InnerException: { } i } ? i : e;
            Log.Line($"overcharge shader: off ({inner.GetType().Name}: {inner.Message})");
        }
    }

    /// <summary>The machine's state for this frame (BindMachine).</summary>
    public static void Publish(float[] state)
    {
        lock (s_lock)
        {
            Array.Copy(state, s_state, Length);
            s_stamp = s_clock.Elapsed.TotalSeconds;
            s_shown = true;
        }
    }

    /// <summary>The machine is off the screen (the window closed, another table, the tinker cards): the pass stops drawing it.</summary>
    public static void Hide()
    {
        lock (s_lock) s_shown = false;
    }

    /// <summary>The render thread's copy, or null when the machine is not on screen.</summary>
    static float[]? Snapshot()
    {
        lock (s_lock)
        {
            if (!Active || !s_shown || s_clock.Elapsed.TotalSeconds - s_stamp > 2.0) return null;
            Array.Copy(s_state, s_out, Length);
            return s_out;
        }
    }
}
