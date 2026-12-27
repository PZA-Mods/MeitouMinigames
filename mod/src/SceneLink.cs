// PZA's Cat Crawlers for Meitou. Author: PZA. Licence: GPLv3 or later.
// The link to the live arm-wrestling scene (PZACatCrawlers.Scene.dll, repo folder scene/, built against a Meitou with pose and camera
// modifiers, 0.39+). With it the bout is not a picture: the two REAL characters stand across one of the game's own small tables, the scene
// assembly bends their real right arms (Meitou's pose modifiers: the characters' own bodies, sized by their Strength as the game sizes
// them, their skin, race, gear and prosthetics) and holds the camera over the table, looking down. This mod stays built against an older
// Meitou: the scene assembly is loaded by name only where ModContext.AddPoseModifier exists; elsewhere the painted frames are shown.
//   Local    what this game's own window is playing (host thread -> the scene's pose and camera): who wrestles and how far the arms lean
//   Tune     the scene's numbers (angles, distances), changeable live with `minigames tune <key> <value>` (display only, never saved)
using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.Loader;
using Meitou.Modding;
using Meitou.Simulation;

namespace PZA.CatCrawlers;

/// <summary>This game's own bout for the scene. Tilt: -1 the player's hand pinned .. 0 locked upright .. +1 the Shek's hand pinned.</summary>
public sealed record LocalBout(CharacterId Dealer, CharacterId Player, float Tilt, bool Gripped);

public static class SceneLink
{
    public const string Assembly = "PZACatCrawlers.Scene";

    /// <summary>The scene assembly registered its pose modifier, camera and table (this Meitou has them).</summary>
    public static volatile bool Running;
    /// <summary>The scene draws the bout (running and the setting on): the window leaves the middle of the screen free.</summary>
    public static bool Active => Running && Sfx.Settings.LiveWrestling;

    public static volatile LocalBout? Local;

    /// <summary>Pit fighting is on (PitScene registered it) and the first pit's ring stands here (world X, Z): the pit master is only kept in a
    /// world where this is set, at its edge (TableHost).</summary>
    public static (float X, float Z)? Pit;
    /// <summary>How far from the ring's middle the pit master stands.</summary>
    public const float PitMasterOff = 66;
    /// <summary>The foot race is on (FootScene registered it): the race master stands here, beside the first track's start.</summary>
    public static (float X, float Z)? RacePost;

    public static readonly ConcurrentDictionary<string, float> Tune = new(StringComparer.OrdinalIgnoreCase);
    public static float T(string key, float fallback) => Tune.TryGetValue(key, out float v) && float.IsFinite(v) ? v : fallback;

    public static void Start(ModContext context)
    {
        if (context.GetType().GetMethod("AddPoseModifier") is null || context.GetType().GetMethod("AddCameraModifier") is null)
        {
            Log.Line("arm wrestling scene: off (this Meitou has no pose / camera modifiers, 0.39+): the painted arms are shown");
            return;
        }
        try
        {
            var alc = AssemblyLoadContext.GetLoadContext(typeof(SceneLink).Assembly) ?? AssemblyLoadContext.Default;
            var asm = alc.Assemblies.FirstOrDefault(a => a.GetName().Name == Assembly) ?? alc.LoadFromAssemblyName(new AssemblyName(Assembly));
            var register = asm.GetType("PZA.CatCrawlers.Scene.SceneHook")?.GetMethod("Register");
            if (register is null) { Log.Line($"arm wrestling scene: off ({Assembly}.dll has no SceneHook.Register)"); return; }
            string result = register.Invoke(null, [context]) as string ?? "off: no answer";
            Running = result.StartsWith("on", StringComparison.Ordinal);
            Log.Line("arm wrestling scene: " + result + (Running && !Sfx.Settings.LiveWrestling ? " (the setting is off: the painted arms are shown)" : ""));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Running = false;
            var inner = e is TargetInvocationException { InnerException: { } i } ? i : e;
            Log.Line($"arm wrestling scene: off ({inner.GetType().Name}: {inner.Message}): the painted arms are shown");
        }
    }
}
