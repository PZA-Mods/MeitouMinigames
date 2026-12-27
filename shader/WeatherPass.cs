// PZA's Cat Crawlers for Meitou: Sanjin's weather pass (2026-12-12). Author: PZA. Licence: GPLv3 or later.
// The GLSL is WeatherShader's. The board's state arrives each frame as a float array from the main mod (SanjinWeatherLink.Snapshot; the S*
// indexes below, window pixels as the post frame's). Post passes draw under the interface: the weathered lines' wells are see-through.
using System.Numerics;
using System.Runtime.CompilerServices;

namespace PZA.CatCrawlers.Shader;

/// <summary>
/// The pass's entry point and per-frame uniforms.
/// </summary>
public static class WeatherPass
{
    // ---- the snapshot's layout (SanjinWeatherLink in the main mod writes it)
    public const int SRows = 0, SKind = 24, SAge = 30, SClear = 36, SField = 37, Length = 41;

    static Func<float[]?>? s_snapshot;
    static Action<string>? s_log;
    static object? s_pass;
    static bool s_sizeLogged;

    /// <summary>
    /// Starts the pass when this Meitou has post passes: "on", or "off: why". Touches no Meitou type before that check.
    /// </summary>
    public static string Start(object context, Func<float[]?> snapshot, Action<string> log)
    {
        var asm = context.GetType().Assembly;
        if (asm.GetType("Meitou.Modding.PostPass") is null || context.GetType().GetMethod("AddPostPass") is null)
            return "off: this Meitou has no post passes (0.24.1+)";
        s_snapshot = snapshot;
        s_log = log;
        return Register(context);
    }

    /// <summary>
    /// Whether the pass is drawing.
    /// </summary>
    public static bool Running => s_pass is not null;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static string Register(object context)
    {
        var c = (Meitou.Modding.ModContext)context;
        var pass = new Meitou.Modding.PostPass("pza sanjin weather", WeatherShader.Fragment)
        {
            Stage = Meitou.Modding.PostStage.Picture,
            Order = 951,
            Prepare = Prepare,
            Enabled = true,
        };
        s_pass = c.AddPostPass(pass);
        return "on";
    }

    static void Prepare(Meitou.Modding.PostPassFrame f)
    {
        float[]? s = s_snapshot?.Invoke();
        if (s is null || s.Length < Length || f.Width <= 0 || f.Height <= 0)
        {
            f.Skip = true;
            return;
        }
        if (!s_sizeLogged)
        {
            s_sizeLogged = true;
            s_log?.Invoke($"sanjin weather shader: first frame {f.Width}x{f.Height}, field at {s[SField]:0},{s[SField + 1]:0} {s[SField + 2]:0}x{s[SField + 3]:0}");
        }
        float w = f.Width, h = f.Height;
        Vector4 R(int i) => new(s[SRows + i * 4] / w, s[SRows + i * 4 + 1] / h, s[SRows + i * 4 + 2] / w, s[SRows + i * 4 + 3] / h);
        f.Set("uRow0", R(0)); f.Set("uRow1", R(1)); f.Set("uRow2", R(2));
        f.Set("uRow3", R(3)); f.Set("uRow4", R(4)); f.Set("uRow5", R(5));
        f.Set("uKindA", new Vector4(s[SKind], s[SKind + 1], s[SKind + 2], s[SKind + 3]));
        f.Set("uKindB", new Vector4(s[SKind + 4], s[SKind + 5], s[SClear], (float)(f.Seconds % 3600.0)));
        f.Set("uAgeA", new Vector4(s[SAge], s[SAge + 1], s[SAge + 2], s[SAge + 3]));
        f.Set("uAgeB", new Vector4(s[SAge + 4], s[SAge + 5], 0, 0));
        f.Set("uField", new Vector4(s[SField] / w, s[SField + 1] / h, s[SField + 2] / w, s[SField + 3] / h));
        f.Set("uMisc", new Vector4(f.TopDown ? 1 : 0, f.Hdr ? 1 : 0, 0, 0));
    }

    /// <summary>
    /// The pass's GLSL (for the offline check).
    /// </summary>
    public static string Fragment => WeatherShader.Fragment;
}
