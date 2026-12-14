// PZA's Cat Crawlers for Meitou: the shader-drawn Overcharge machine (prototype, 2026-12-08). Author: PZA. Licence: GPLv3 or later.
// A Picture-stage post pass draws the whole slot machine (face, reels, frame, neon) from one atlas PostTexture into the rectangle the
// table window leaves open for it, with what stacked interface pictures cannot do: a neon glow, reel motion blur, heat shimmer that
// grows as the machine overheats, sparks, a white flash and a screen kick on an overload. Post passes draw under the interface: the
// window shows a felt with a hole there (felt_wide_hole), so the answers list, the lever, the gauge and the buttons stay on top.
// The machine's state arrives each frame as a float array from the main mod (ShaderLink.Snapshot; the S* indexes below).
using System.IO.Compression;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace PZA.CatCrawlers.Shader;

/// <summary>
/// The pass's entry point and per-frame uniforms.
/// </summary>
public static class MachinePass
{
    // ---- the snapshot's layout (ShaderLink in the main mod writes it)
    public const int SRect = 0, SSym = 4, SFrac = 16, SSpeed = 19, SWin = 22, SNeon = 31, SOverAge = 34, SHeat = 35, SSpin = 36, Length = 40;

    const int AtlasSize = 1024;
    static Func<float[]?>? s_snapshot;
    static Action<string>? s_log;
    static object? s_pass, s_atlas;
    static bool s_sizeLogged;

    /// <summary>
    /// Starts the pass when this Meitou has PostTexture (0.27.1+): "on", or "off: why". Touches no Meitou type before that check.
    /// </summary>
    public static string Start(object context, string folder, Func<float[]?> snapshot, Action<string> log)
    {
        var asm = context.GetType().Assembly;
        var texType = asm.GetType("Meitou.Modding.PostTexture");
        var frameType = asm.GetType("Meitou.Modding.PostPassFrame");
        if (asm.GetType("Meitou.Modding.PostPass") is null || context.GetType().GetMethod("AddPostPass") is null)
            return "off: this Meitou has no post passes (0.24.1+)";
        if (texType is null || frameType?.GetMethod("Bind", [typeof(string), texType]) is null)
            return "off: this Meitou has no PostTexture (0.27.1+)";

        string path = Path.Combine(folder, "art", "overcharge", "shader_atlas.rgba.gz");
        if (!File.Exists(path)) return "off: art/overcharge/shader_atlas.rgba.gz is missing";
        byte[] atlas = Unzip(path);
        if (atlas.Length != AtlasSize * AtlasSize * 4) return $"off: the atlas has {atlas.Length} bytes, not {AtlasSize * AtlasSize * 4}";

        s_snapshot = snapshot;
        s_log = log;
        return Register(context, atlas);
    }

    /// <summary>
    /// Whether the pass is drawing (for the main mod's log and the check).
    /// </summary>
    public static bool Running => s_pass is not null;

    static byte[] Unzip(string path)
    {
        using var file = File.OpenRead(path);
        using var gz = new GZipStream(file, CompressionMode.Decompress);
        using var mem = new MemoryStream(AtlasSize * AtlasSize * 4);
        gz.CopyTo(mem);
        return mem.ToArray();
    }

    // ---- everything below names Meitou's post-pass types: out of line, reached only after the checks above

    [MethodImpl(MethodImplOptions.NoInlining)]
    static string Register(object context, byte[] atlasPixels)
    {
        var c = (Meitou.Modding.ModContext)context;
        var atlas = new Meitou.Modding.PostTexture(AtlasSize, AtlasSize, Meitou.Modding.PostTextureFormat.Rgba8, Meitou.Modding.PostTextureFilter.Nearest);
        atlas.SetPixels(atlasPixels);
        s_atlas = atlas;
        var pass = new Meitou.Modding.PostPass("pza overcharge machine", MachineShader.Fragment)
        {
            Stage = Meitou.Modding.PostStage.Picture,
            Order = 950,
            Prepare = Prepare,
            Enabled = true,
        };
        s_pass = c.AddPostPass(pass);
        return "on";
    }

    static void Prepare(Meitou.Modding.PostPassFrame f)
    {
        float[]? s = s_snapshot?.Invoke();
        if (s is null || s.Length < Length || s_atlas is not Meitou.Modding.PostTexture atlas || f.Width <= 0 || f.Height <= 0)
        {
            f.Skip = true;
            return;
        }
        if (!s_sizeLogged)
        {
            s_sizeLogged = true;
            s_log?.Invoke($"overcharge shader: first frame {f.Width}x{f.Height}, machine at {s[0]:0},{s[1]:0} {s[2]:0}x{s[3]:0} (window pixels)");
        }

        f.Bind("uAtlas", atlas);
        f.Set("uRect", new Vector4(s[SRect] / f.Width, s[SRect + 1] / f.Height, s[SRect + 2] / f.Width, s[SRect + 3] / f.Height));
        f.Set("uSym0", new Vector4(s[SSym], s[SSym + 1], s[SSym + 2], s[SSym + 3]));
        f.Set("uSym1", new Vector4(s[SSym + 4], s[SSym + 5], s[SSym + 6], s[SSym + 7]));
        f.Set("uSym2", new Vector4(s[SSym + 8], s[SSym + 9], s[SSym + 10], s[SSym + 11]));
        f.Set("uFrac", new Vector4(s[SFrac], s[SFrac + 1], s[SFrac + 2], (float)(f.Seconds % 3600.0)));
        f.Set("uSpeed", new Vector4(s[SSpeed], s[SSpeed + 1], s[SSpeed + 2], s[SHeat]));
        f.Set("uWin0", new Vector4(s[SWin], s[SWin + 1], s[SWin + 2], 0));
        f.Set("uWin1", new Vector4(s[SWin + 3], s[SWin + 4], s[SWin + 5], 0));
        f.Set("uWin2", new Vector4(s[SWin + 6], s[SWin + 7], s[SWin + 8], 0));
        f.Set("uNeon", new Vector4(s[SNeon], s[SNeon + 1], s[SNeon + 2], s[SOverAge]));
        f.Set("uMisc", new Vector4(f.TopDown ? 1 : 0, f.Hdr ? 1 : 0, s[SSpin], 1));
    }

    /// <summary>
    /// The pass's GLSL (for the offline check).
    /// </summary>
    public static string Fragment => MachineShader.Fragment;

    /// <summary>
    /// The assembly's informational version.
    /// </summary>
    public static string Version => typeof(MachinePass).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";
}
