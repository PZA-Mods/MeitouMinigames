// PZA's Cat Crawlers for Meitou: the table sounds. Author: PZA. Licence: GPLv3 or later.
// Loose 16-bit WAVs from the mod's sounds/ folder (tools/audio/SOURCES.md: Kenney's Casino Audio, the user's own arcade set, Pixabay),
// levelled by tools/audio/build_sounds.py to just over Kenshi's own interface click (user, 2026-11-28: "even them out ... match them").
//
// How they play, best first (each found by name, since this mod builds against Meitou 0.21.0):
//   1. ModContext.PostSound(sound, EffectAnchor.At(camera eye), volume): through the game's SFX bus, so the game's SFX slider and the
//      pause ducking take them, with our own volume on top (Settings > Mods > Table sounds volume). Placed at the camera's eye, read
//      each frame from ModFrame.CameraEye, so Meitou's distance fade leaves them whole. Meitou 0.22.2+ with CameraEye and EffectAnchor.
//   2. ModContext.PostInterfaceSound(sound): the master bus, no volume (the files' own level); the switch still turns them off.
//   3. Neither: silent, one log line.
// Display only: no table rule or saved value depends on a sound, and the variant pick uses its own Random, never the tables' draw.
using System.Reflection;
using Meitou.Modding;

namespace PZA.CatCrawlers;

/// <summary>Settings > Mods: the table sounds' switch and volume (kept by Meitou in meitou.user.json).</summary>
public sealed class TableSoundSettings
{
    public const string OnLabel = "Table sounds";
    public const string OnHint = "Card, chip and coin sounds at Cat Crawlers and Looter's Rights (the arm-wrestling table has none).";
    public const string VolumeLabel = "Table sounds volume";
    public const string VolumeHint = "100 is about as loud as the game's own interface clicks. The game's SFX volume applies on top (Meitou 0.22.2+).";

    [Setting(OnLabel, Hint = OnHint)]
    public bool On { get; set; } = true;

    [Setting(VolumeLabel, Hint = VolumeHint, Min = 0, Max = 200, Step = 10, VisibleWhen = nameof(On))]
    public int Volume { get; set; } = 100;

    public const string ShaderLabel = "Overcharge: shader-drawn machine (prototype)";
    public const string ShaderHint = "Meitou 0.27.1 or newer: the slot machine is drawn by a shader (neon glow, reel blur, heat shimmer, sparks). "
        + "Off, or on an older Meitou, it is drawn the old way.";

    [Setting(ShaderLabel, Hint = ShaderHint)]
    public bool ShaderMachine { get; set; } = true;

    public const string LiveLabel = "Arm wrestling: the real characters, seen from above";
    public const string LiveHint = "Meitou 0.39 or newer: you and the Shek lock your real arms over a table and the camera looks down on it. "
        + "Off, or on an older Meitou, the painted arms are shown.";

    [Setting(LiveLabel, Hint = LiveHint)]
    public bool LiveWrestling { get; set; } = true;
}

static class Sfx
{
    public static readonly TableSoundSettings Settings = new();

    static object? s_ctx;
    static MethodInfo? s_postAt, s_at, s_postUi;
    static object?[]? s_uiTail;
    static PropertyInfo? s_eyeProp;
    static object? s_eye;                       // the camera's eye as last drawn (a Vector3, boxed)
    static readonly Random s_pick = new();

    /// <summary>Finds the play calls on the mod's context and its per-frame camera read; logs which one the tables use.</summary>
    public static void Setup(ModContext context)
    {
        s_ctx = context;
        var methods = context.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance);
        static bool PlainTail(MethodInfo m, int from) => m.GetParameters().Skip(from).All(q => q.IsOptional && !q.IsOut && !q.ParameterType.IsByRef);

        // 1. PostSound(string sound, EffectAnchor at, float volume = 1)
        s_postAt = methods.FirstOrDefault(m =>
        {
            var p = m.GetParameters();
            return m.Name == "PostSound" && p.Length == 3 && p[0].ParameterType == typeof(string)
                && p[1].ParameterType.Name == "EffectAnchor" && p[2].ParameterType == typeof(float);
        });
        if (s_postAt is not null)
            s_at = s_postAt.GetParameters()[1].ParameterType.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .FirstOrDefault(m => m.Name == "At" && m.GetParameters().Length >= 1 && PlainTail(m, 1));
        if (s_at is not null)
        {
            // AddFrame(Action<ModFrame>): ModFrame is newer than the 0.21.0 build, so the handler is made for whatever frame type it has
            var add = methods.FirstOrDefault(m => m.Name == "AddFrame" && m.GetParameters() is { Length: 1 } p
                && p[0].ParameterType.IsGenericType && p[0].ParameterType.GetGenericTypeDefinition() == typeof(Action<>));
            try
            {
                if (add is null) throw new MissingMethodException("AddFrame");
                var actionType = add.GetParameters()[0].ParameterType;
                var handler = typeof(Sfx).GetMethod(nameof(OnFrameOf), BindingFlags.NonPublic | BindingFlags.Static)!
                    .MakeGenericMethod(actionType.GetGenericArguments()[0]).CreateDelegate(actionType);
                add.Invoke(context, new object[] { handler });
            }
            catch (Exception e) { Log.Line($"sounds: no per-frame camera read ({e.GetType().Name}): on the interface instead"); s_at = null; }
        }

        // 2. PostInterfaceSound(string, optional...)
        s_postUi = methods.Where(m => m.Name == "PostInterfaceSound" && m.GetParameters() is { Length: >= 1 } p && p[0].ParameterType == typeof(string) && PlainTail(m, 1))
            .OrderBy(m => m.GetParameters().Length).FirstOrDefault();
        if (s_postUi is not null) s_uiTail = s_postUi.GetParameters().Skip(1).Select(p => p.HasDefaultValue ? p.DefaultValue : null).ToArray();

        Log.Line(s_at is not null ? "sounds: at the camera through the SFX bus, with the Table sounds volume"
            : s_postUi is not null ? "sounds: on the interface (this Meitou has no sound anchors): the volume setting only turns them off at 0"
            : "sounds: this Meitou cannot play a mod's sounds (0.22.2+): the tables stay silent");
    }

    static void OnFrameOf<T>(T frame) { if (frame is not null) OnFrame(frame); }

    /// <summary>Each frame: the camera's eye (ModFrame.CameraEye, found by name once).</summary>
    static void OnFrame(object frame)
    {
        if (s_at is null) return;
        s_eyeProp ??= frame.GetType().GetProperty("CameraEye");
        if (s_eyeProp is null) { s_at = null; Log.Line("sounds: ModFrame has no CameraEye: on the interface instead"); return; }
        s_eye = s_eyeProp.GetValue(frame);
    }

    /// <summary>Plays sounds/&lt;name&gt;.wav at the Table sounds volume. Never throws.</summary>
    public static void Play(string name)
    {
        if (s_ctx is null || !Settings.On || Settings.Volume <= 0) return;
        string file = "sounds/" + name + ".wav";
        try
        {
            if (s_at is not null && s_eye is not null)
            {
                var at = s_at.GetParameters();
                var args = new object?[at.Length];
                args[0] = s_eye;
                for (int i = 1; i < at.Length; i++) args[i] = at[i].HasDefaultValue ? at[i].DefaultValue : null;
                object? anchor = s_at.Invoke(null, args);
                float volume = Math.Clamp(Settings.Volume / 100f, 0f, 4f);
                s_postAt!.Invoke(s_ctx, new[] { file, anchor, (object)volume });
            }
            else if (s_postUi is not null)
            {
                var args = new object?[1 + s_uiTail!.Length];
                args[0] = file;
                Array.Copy(s_uiTail, 0, args, 1, s_uiTail.Length);
                s_postUi.Invoke(s_ctx, args);
            }
            else return;
            Counters.Add("sound.played");
        }
        catch (Exception e)
        {
            Counters.Add("sound.failed");
            Log.Few("sound.failed", $"sounds: {name} did not play: {e.InnerException?.Message ?? e.Message}", 3);
        }
    }

    /// <summary>One of a numbered set: Any("card_place", 4) plays card_place_1..4 at random; twoDigits for _01.._07.</summary>
    public static void Any(string prefix, int count, bool twoDigits = false)
    {
        int n = s_pick.Next(1, count + 1);
        Play($"{prefix}_{(twoDigits ? n.ToString("00") : n.ToString())}");
    }
}
