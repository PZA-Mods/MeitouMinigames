// PZA's Cat Crawlers for Meitou: the shader-drawn Overcharge machine's GLSL (prototype, 2026-12-08). Author: PZA. Licence: GPLv3 or later.
// The atlas (tools/art/overcharge/make_shader_atlas.py PLACES; change both together), in atlas pixels, top-left origins:
//   machine_back 0,0  machine_frame 192,0  neon c / a / r 384,0 / 576,0 / 768,0 (each 192 x 214)  cell_win 960,0 (52 x 50)
//   symbols 48 x 48 in Sym order along y 224 (lit ones along y 272)  fx_crack_arcs 0,320  fx_smoke 120,320  fx_spark 240,320 (120 wide)
//   the felt under the machine 0,512 (386 x 428)
// The machine's geometry is make_machine.py's (CrawlWindow.Overcharge: FaceW 192, FaceH 214, windows at x 14 / 70 / 126, y 34, 52 x 150,
// cells 50 tall, symbols 48 at +2): the shader draws in those face pixels, nearest texels, so the pixel art stays crisp at any size.
namespace PZA.CatCrawlers.Shader;

/// <summary>
/// The fragment shader of the machine pass.
/// </summary>
public static class MachineShader
{
    /// <summary>
    /// Whole GLSL for Meitou's post pass (#version 330 core, vUv, uImage).
    /// </summary>
    public const string Fragment = """
#version 330 core
in vec2 vUv;
out vec4 fragColor;
uniform sampler2D uImage;
uniform sampler2D uAtlas;
uniform vec4 uRect;                  // the machine: x, y from the top, w, h (fractions of the picture)
uniform vec4 uSym0, uSym1, uSym2;    // the four symbols each reel's strip shows (slots k 0..3, Sym numbers)
uniform vec4 uFrac;                  // each reel's fraction between stops; w: seconds
uniform vec4 uSpeed;                 // each reel's speed in stops a second; w: heat 0..1
uniform vec4 uWin0, uWin1, uWin2;    // per reel, rows 0..2: 0 dark, 1 a winning cell, 2 winning and its pulse on
uniform vec4 uNeon;                  // the cyan, amber and red tubes' strength 0..1; w: seconds since an overload (99: none)
uniform vec4 uMisc;                  // x: the picture is top-down, y: HDR, z: the reels run (motor hum)

const vec2 MACH = vec2(192.0, 214.0);
const float WIN_Y = 34.0;
const float CELL = 50.0;
const vec2 FELT_AT = vec2(0.0, 512.0);
const vec2 FELT_SIZE = vec2(386.0, 428.0);

vec4 piece(vec2 origin, vec2 size, vec2 q)
{
    if (q.x < 0.0 || q.y < 0.0 || q.x >= size.x || q.y >= size.y) return vec4(0.0);
    return texelFetch(uAtlas, ivec2(origin + floor(q)), 0);
}

vec4 over(vec4 dst, vec4 src)
{
    return vec4(mix(dst.rgb, src.rgb, src.a), src.a + dst.a * (1.0 - src.a));
}

float comp(vec4 v, int i)
{
    return i == 0 ? v.x : i == 1 ? v.y : i == 2 ? v.z : v.w;
}

float winX(int r) { return r == 0 ? 14.0 : r == 1 ? 70.0 : 126.0; }
vec4 syms(int r) { return r == 0 ? uSym0 : r == 1 ? uSym1 : uSym2; }
vec4 wins(int r) { return r == 0 ? uWin0 : r == 1 ? uWin1 : uWin2; }

float hash(float n)
{
    return fract(sin(n * 12.9898 + 78.233) * 43758.5453);
}

// one sample of reel r's strip at window-local (lx 0..52, ly 0..150): slot k's symbol tops at 51 + (k - 1 - f) * 50 (BindMachine's formula)
vec4 strip(int r, float lx, float ly, float f)
{
    float s = (ly - 51.0) / CELL + f;
    float j = floor(s);
    float within = ly - 51.0 - (j - f) * CELL;
    int k = int(j) + 1;
    if (k < 0 || k > 3 || within >= 48.0 || lx < 2.0 || lx >= 50.0) return vec4(0.0);
    bool lit = k <= 2 && comp(wins(r), k) > 1.5;
    vec2 origin = vec2(comp(syms(r), k) * 48.0, lit ? 272.0 : 224.0);
    return piece(origin, vec2(48.0), vec2(lx - 2.0, within));
}

// the reel windows at face pixel m: the win cells, then the symbols, smeared along the spin while the reel runs fast
vec4 reels(vec2 m)
{
    for (int r = 0; r < 3; r++)
    {
        float lx = m.x - winX(r);
        float ly = m.y - WIN_Y;
        if (lx < 0.0 || lx >= 52.0 || ly < 0.0 || ly >= 150.0) continue;

        vec4 c = vec4(0.0);
        int row = int(floor(ly / CELL));
        if (comp(wins(r), row) > 0.5) c = piece(vec2(960.0, 0.0), vec2(52.0, 50.0), vec2(lx, ly - float(row) * CELL));

        float f = comp(uFrac, r);
        float smear = clamp(comp(uSpeed, r) * CELL / 60.0, 0.0, 44.0);   // face pixels the strip moves in one 60th of a second
        vec4 sym;
        if (smear < 0.75) sym = strip(r, lx, ly, f);
        else
        {
            vec3 acc = vec3(0.0);
            float a = 0.0;
            for (int i = 0; i < 9; i++)
            {
                float o = (float(i) / 8.0 - 0.5) * smear;
                vec4 s = strip(r, lx, ly + o, f);
                acc += s.rgb * s.a;
                a += s.a;
            }
            sym = a > 0.0 ? vec4(acc / a, a / 9.0) : vec4(0.0);
            sym.rgb *= 1.0 - 0.18 * clamp(smear / 40.0, 0.0, 1.0);
        }
        return over(c, sym);
    }
    return vec4(0.0);
}

// the machine at face pixel m: back, reels, frame, neon tubes, and the heat in the frame
vec4 machine(vec2 m, float t, float heat)
{
    vec4 col = piece(vec2(0.0), MACH, m);
    col = over(col, reels(m));
    vec4 frame = piece(vec2(192.0, 0.0), MACH, m);
    col = over(col, frame);
    for (int i = 0; i < 3; i++)
    {
        float a = comp(uNeon, i);
        vec4 tube = piece(vec2(384.0 + 192.0 * float(i), 0.0), MACH, m);
        col = over(col, vec4(tube.rgb * (1.0 + 0.6 * a), tube.a * a));
    }
    float hot = heat * heat * (0.75 + 0.25 * sin(t * 6.0 + m.y * 0.05));
    col.rgb += vec3(1.0, 0.32, 0.08) * hot * 0.32 * frame.a;
    return col;
}

// the neon's glow: each tube's light spread over three rings round the pixel
vec3 neonGlow(vec2 m)
{
    vec3 g = vec3(0.0);
    for (int i = 0; i < 3; i++)
    {
        float a = comp(uNeon, i);
        if (a <= 0.01) continue;
        vec2 origin = vec2(384.0 + 192.0 * float(i), 0.0);
        for (int ring = 0; ring < 3; ring++)
        {
            float rad = ring == 0 ? 2.5 : ring == 1 ? 5.5 : 10.0;
            float w = ring == 0 ? 0.05 : ring == 1 ? 0.035 : 0.02;
            for (int k = 0; k < 12; k++)
            {
                float ang = float(k) * 0.5236 + float(ring) * 0.26;
                vec4 s = piece(origin, MACH, m + rad * vec2(cos(ang), sin(ang)));
                g += s.rgb * s.a * a * w;
            }
        }
    }
    return g;
}

// an overload's sparks: hot streaks thrown out of the reel windows, falling
vec3 sparks(vec2 m, float age)
{
    vec3 g = vec3(0.0);
    if (age > 0.95) return g;
    for (int i = 0; i < 18; i++)
    {
        float n = float(i);
        vec2 origin = vec2(24.0 + hash(n) * 144.0, 50.0 + hash(n + 0.31) * 110.0);
        vec2 vel = vec2((hash(n + 0.73) - 0.5) * 280.0, -(110.0 + hash(n + 0.91) * 240.0));
        float life = 1.0 - age / (0.5 + 0.4 * hash(n + 0.57));
        if (life <= 0.0) continue;
        vec2 v = vel + vec2(0.0, 560.0 * age);
        vec2 p = origin + vel * age + vec2(0.0, 280.0 * age * age);
        vec2 tail = p - v * 0.03;
        vec2 pa = m - tail;
        vec2 ba = p - tail;
        float h = clamp(dot(pa, ba) / max(dot(ba, ba), 1e-4), 0.0, 1.0);
        float d = length(pa - ba * h);
        g += (vec3(1.0, 0.72, 0.3) * exp(-d * d / 1.4) + vec3(1.0) * exp(-d * d / 0.25) * 0.6) * life * (0.4 + 0.6 * h);
    }
    return g * 1.5;
}

// an overload's crack, sparks and smoke pictures over the glass (BindMachine's timeline)
vec4 overloadArt(vec2 m, float age)
{
    if (age < 0.0 || age >= 1.7) return vec4(0.0);
    vec2 q = (m - vec2(10.0, 30.0)) / vec2(172.0, 158.0);
    if (q.x < 0.0 || q.y < 0.0 || q.x >= 1.0 || q.y >= 1.0) return vec4(0.0);
    vec4 s = age < 0.3 ? piece(vec2(0.0, 320.0), vec2(120.0, 80.0), q * vec2(120.0, 80.0))
        : age < 0.5 ? piece(vec2(240.0, 320.0), vec2(120.0, 94.0), q * vec2(120.0, 94.0))
        : piece(vec2(120.0, 320.0), vec2(120.0, 92.0), q * vec2(120.0, 92.0));
    s.a *= age < 1.2 ? 0.95 : (1.7 - age) / 0.5 * 0.95;
    return s;
}

void main()
{
    vec4 image = texture(uImage, vUv);
    float yTop = uMisc.x > 0.5 ? vUv.y : 1.0 - vUv.y;
    vec2 local = (vec2(vUv.x, yTop) - uRect.xy) / uRect.zw;
    if (local.x < 0.0 || local.y < 0.0 || local.x >= 1.0 || local.y >= 1.0)
    {
        fragColor = image;
        return;
    }

    float t = uFrac.w;
    float heat = clamp(uSpeed.w, 0.0, 1.0);
    float age = uNeon.w;
    vec2 m = local * MACH;

    // the felt stays still; the machine hums while the reels run, kicks after an overload and shimmers as it heats up
    vec3 felt = texelFetch(uAtlas, ivec2(FELT_AT + floor(clamp(local, 0.0, 0.9999) * FELT_SIZE)), 0).rgb;
    vec2 mk = m;
    if (uMisc.z > 0.5) mk.y += 0.4 * sin(t * 90.0);
    if (age >= 0.0 && age < 0.7)
    {
        float amp = 4.2 * (1.0 - age / 0.7);
        mk += amp * vec2(sin(age * 61.0), 0.6 * cos(age * 47.0));
    }
    float shimmer = 2.4 * heat * heat * (0.55 + 0.45 * (1.0 - m.y / MACH.y));
    mk += shimmer * vec2(sin(m.y * 0.31 + t * 11.0 + 2.0 * sin(m.x * 0.05 + t * 2.0)), 0.4 * cos(m.x * 0.23 + t * 7.0));

    // the machine; split into red and blue for a moment after an overload
    vec4 mc = machine(mk, t, heat);
    if (age >= 0.0 && age < 0.45)
    {
        float split = 2.5 * (1.0 - age / 0.45);
        mc.r = machine(mk + vec2(split, 0.0), t, heat).r;
        mc.b = machine(mk - vec2(split, 0.0), t, heat).b;
    }
    vec3 col = mix(felt, mc.rgb, mc.a);

    // light: the neon's glow, the overload's pictures, its sparks and its flash; a near-overheated machine stutters
    col += neonGlow(mk) * 1.6;
    vec4 fx = overloadArt(mk, age);
    col = mix(col, fx.rgb, fx.a);
    if (age >= 0.0)
    {
        col += sparks(m, age);
        col += vec3(1.0, 0.95, 0.85) * 0.75 * max(0.0, 1.0 - age / 0.12);
    }
    if (heat > 0.85) col *= 1.0 - 0.1 * step(0.88, hash(floor(t * 14.0))) * heat;
    col += vec3(0.9, 0.25, 0.05) * pow(heat, 3.0) * 0.08 * (1.0 - local.y);
    if (uMisc.y < 0.5) col = clamp(col, 0.0, 1.0);
    fragColor = vec4(col, 1.0);
}
""";
}
