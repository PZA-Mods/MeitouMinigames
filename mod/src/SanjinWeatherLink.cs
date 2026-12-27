// PZA's Cat Crawlers for Meitou: the link to Sanjin's weather pass (2026-12-12). Author: PZA. Licence: GPLv3 or later.
// The pass lives in PZACatCrawlers.Shader.dll (shader/WeatherPass.cs), as the Overcharge machine's does (ShaderLink): found in this mod's
// load context and started by reflection, so a Meitou without post passes keeps the plain red wells. The board publishes the six lines'
// rectangles, which weather each holds and since when, once a frame (Publish); the pass reads a copy on the render thread (Snapshot).
// A closed window says Hide; a state older than two seconds is dropped too (a stalled frame must not blink it out: ShaderLink's lesson).
using System.Diagnostics;
using System.Runtime.Loader;
using Meitou.Modding;

namespace PZA.CatCrawlers;

static class SanjinWeatherLink
{
    // the snapshot's layout: WeatherPass's S* constants (shader/WeatherPass.cs)
    public const int SRows = 0, SKind = 24, SAge = 30, SClear = 36, SField = 37, Length = 41;

    static readonly object s_lock = new();
    static readonly float[] s_state = new float[Length];
    static readonly float[] s_out = new float[Length];
    static readonly Stopwatch s_clock = Stopwatch.StartNew();
    static double s_stamp = -9;
    static bool s_shown;

    /// <summary>Whether the pass started (this Meitou has post passes and the shader assembly loaded).</summary>
    public static bool Running { get; private set; }

    /// <summary>Seconds on the link's own clock (the board times the weather's fade-in and Clear Skies with it).</summary>
    public static double Now => s_clock.Elapsed.TotalSeconds;

    /// <summary>Starts the pass when it can; logs why not otherwise. Never throws.</summary>
    public static void Start(ModContext context)
    {
        try
        {
            var alc = AssemblyLoadContext.GetLoadContext(typeof(SanjinWeatherLink).Assembly);
            var asm = alc?.Assemblies.FirstOrDefault(a => a.GetName().Name == "PZACatCrawlers.Shader");
            var start = asm?.GetType("PZA.CatCrawlers.Shader.WeatherPass")?.GetMethod("Start");
            if (start is null) { Log.Line("sanjin weather shader: off (PZACatCrawlers.Shader.dll not loaded or too old)"); return; }
            Func<float[]?> snapshot = Snapshot;
            Action<string> log = Log.Line;
            string result = start.Invoke(null, [context, snapshot, log]) as string ?? "off: no answer";
            Running = result == "on";
            Log.Line("sanjin weather shader: " + result);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Running = false;
            var inner = e is System.Reflection.TargetInvocationException { InnerException: { } i } ? i : e;
            Log.Line($"sanjin weather shader: off ({inner.GetType().Name}: {inner.Message})");
        }
    }

    /// <summary>The board's weather for this frame.</summary>
    public static void Publish(float[] state)
    {
        lock (s_lock)
        {
            Array.Copy(state, s_state, Length);
            s_stamp = s_clock.Elapsed.TotalSeconds;
            s_shown = true;
        }
    }

    /// <summary>The board is off the screen: the pass stops drawing.</summary>
    public static void Hide()
    {
        lock (s_lock) s_shown = false;
    }

    static float[]? Snapshot()
    {
        lock (s_lock)
        {
            if (!Running || !s_shown || s_clock.Elapsed.TotalSeconds - s_stamp > 2.0) return null;
            Array.Copy(s_state, s_out, Length);
            return s_out;
        }
    }
}
