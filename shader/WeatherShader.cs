// PZA's Cat Crawlers for Meitou: Sanjin's weather on the battle lines (2026-12-12, the user: "you're gonna need to do some shaders for the
// weather effects"). Author: PZA. Licence: GPLv3 or later.
// One Picture-stage pass draws every weathered line: the line's well is see-through while this runs (well_row_weather_fx), so the effect
// plays behind the cards, over a darkened picture of the world:
//   Sandblaster (Melee): sand driven sideways in thin fast streaks, grit, the picture shoved by the wind
//   Dust Storm (Ranged): rolling dust clouds (warped value noise) drifting across, motes in them
//   Acid Rain (Siege):   slanted green rain, splashes along the line's floor, a sour haze
//   Clear Skies:         a warm band of light sweeping the whole field once (1.2 s)
// Each line fades in over 0.6 s from the moment its weather fell. Pixel units are the picture's, so the look is the same at any size.
namespace PZA.CatCrawlers.Shader;

/// <summary>
/// The fragment shader of the weather pass.
/// </summary>
public static class WeatherShader
{
    /// <summary>
    /// Whole GLSL for Meitou's post pass (#version 330 core, vUv, uImage, uViewport).
    /// </summary>
    public const string Fragment = """
#version 330 core
in vec2 vUv;
out vec4 fragColor;
uniform sampler2D uImage;
uniform vec2 uViewport;
uniform vec4 uRow0, uRow1, uRow2, uRow3, uRow4, uRow5;   // each line: x, y from the top, w, h (fractions of the picture)
uniform vec4 uKindA;     // lines 0..3: 0 none, 1 Sandblaster, 2 Dust Storm, 3 Acid Rain
uniform vec4 uKindB;     // x, y: lines 4, 5; z: seconds since Clear Skies (99: none); w: seconds
uniform vec4 uAgeA;      // lines 0..3: seconds since the weather fell
uniform vec4 uAgeB;      // x, y: lines 4, 5
uniform vec4 uField;     // the whole field (for Clear Skies)
uniform vec4 uMisc;      // x: the picture is top-down, y: HDR

float hash(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }
float hash1(float n) { return fract(sin(n * 12.9898 + 78.233) * 43758.5453); }

float vnoise(vec2 p)
{
    vec2 i = floor(p), f = fract(p);
    vec2 u = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), u.x), mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0, 1.0)), u.x), u.y);
}

float fbm(vec2 p)
{
    float v = 0.0, a = 0.5;
    for (int i = 0; i < 5; i++) { v += a * vnoise(p); p = p * 2.03 + vec2(17.1, 9.2); a *= 0.5; }
    return v;
}

// rounded box: < 0 inside (q, half size in pixels)
float roundBox(vec2 q, vec2 halfSize, float r)
{
    vec2 d = abs(q) - halfSize + r;
    return length(max(d, 0.0)) + min(max(d.x, d.y), 0.0) - r;
}

vec4 rowRect(int i) { return i == 0 ? uRow0 : i == 1 ? uRow1 : i == 2 ? uRow2 : i == 3 ? uRow3 : i == 4 ? uRow4 : uRow5; }
float rowKind(int i) { return i < 4 ? (i == 0 ? uKindA.x : i == 1 ? uKindA.y : i == 2 ? uKindA.z : uKindA.w) : (i == 4 ? uKindB.x : uKindB.y); }
float rowAge(int i) { return i < 4 ? (i == 0 ? uAgeA.x : i == 1 ? uAgeA.y : i == 2 ? uAgeA.z : uAgeA.w) : (i == 4 ? uAgeB.x : uAgeB.y); }

// Sandblaster: q in line pixels (0..size), t seconds; rgb + coverage
vec4 sand(vec2 q, vec2 size, float t)
{
    vec3 ochre = vec3(0.82, 0.63, 0.40);
    float a = 0.0;
    for (int l = 0; l < 3; l++)
    {
        float fl = float(l);
        float band = 3.0 + fl * 2.0;                       // streak thickness band in pixels
        float row = floor(q.y / band);
        float speed = 420.0 + 380.0 * hash1(row * 7.3 + fl * 31.0) + fl * 260.0;
        float len = 40.0 + 90.0 * hash1(row * 3.1 + fl);
        float x = q.x - t * speed + hash1(row + fl * 13.0) * 900.0;
        float cell = floor(x / (len * 3.2));
        float within = fract(x / (len * 3.2)) * 3.2;
        float on = step(hash1(cell * 5.7 + row * 1.3 + fl * 19.0), 0.55);
        float streak = on * smoothstep(0.0, 0.15, within) * (1.0 - smoothstep(0.55, 1.0, within));
        float thin = 1.0 - abs(fract(q.y / band) - 0.5) * 2.0;
        a += streak * smoothstep(0.2, 0.9, thin) * (0.35 - fl * 0.08);
    }
    // grit: bright specks rushing past
    vec2 g = vec2(q.x - t * 900.0, q.y);
    float grit = step(0.985, hash(floor(g / vec2(3.0, 2.0))));
    a += grit * 0.6;
    // the gusts' body
    float gust = fbm(vec2(q.x * 0.006 - t * 2.4, q.y * 0.03));
    a += smoothstep(0.45, 0.85, gust) * 0.25;
    return vec4(ochre * (0.85 + 0.3 * gust), clamp(a, 0.0, 0.9));
}

vec4 dust(vec2 q, vec2 size, float t)
{
    vec2 p = q * vec2(0.0045, 0.012);
    vec2 warp = vec2(fbm(p * 1.7 + vec2(t * 0.25, 0.0)), fbm(p * 1.7 + vec2(4.0, t * 0.18)));
    float cloud = fbm(p + warp * 1.6 - vec2(t * 0.35, 0.0));
    vec3 brown = mix(vec3(0.42, 0.33, 0.24), vec3(0.74, 0.61, 0.46), cloud);
    float a = smoothstep(0.30, 0.80, cloud) * 0.78;
    // motes caught in it
    vec2 m = vec2(q.x - t * 60.0, q.y + sin(q.x * 0.02 + t) * 4.0);
    float mote = step(0.992, hash(floor(m / 2.0))) * 0.5;
    return vec4(brown, clamp(a + mote, 0.0, 0.85));
}

vec4 acid(vec2 q, vec2 size, float t)
{
    vec3 green = vec3(0.64, 0.88, 0.28);
    // slanted rain: shear x by y, columns 7 px apart, each a falling streak
    float slant = 0.32;
    vec2 r = vec2(q.x + q.y * slant, q.y);
    float col = floor(r.x / 7.0);
    float speed = 520.0 + 260.0 * hash1(col);
    float len = 18.0 + 22.0 * hash1(col * 1.7);
    float y = r.y + t * speed + hash1(col * 3.3) * 400.0;
    float within = fract(y / (len * 4.0)) * 4.0;
    float drop = step(within, 1.0) * smoothstep(0.0, 1.0, within);
    float xin = abs(fract(r.x / 7.0) - 0.5) * 7.0;
    float a = drop * (1.0 - smoothstep(0.3, 1.1, xin)) * 0.55;
    // splashes along the floor: little rings born and spreading
    float floorY = size.y - 6.0;
    float sx = floor(q.x / 26.0);
    float phase = fract(t * (1.2 + hash1(sx)) + hash1(sx * 9.1));
    vec2 c = vec2((sx + 0.5 + (hash1(sx * 4.4) - 0.5) * 0.6) * 26.0, floorY);
    float ring = abs(length((q - c) * vec2(1.0, 2.6)) - phase * 12.0);
    a += (1.0 - smoothstep(0.0, 1.4, ring)) * (1.0 - phase) * 0.7 * step(q.y, size.y);
    // sour haze, heavier low
    float haze = fbm(q * vec2(0.008, 0.02) + vec2(t * 0.1, 0.0)) * (0.15 + 0.25 * (q.y / size.y));
    return vec4(green, clamp(a + haze, 0.0, 0.85));
}

void main()
{
    vec2 px = vec2(vUv.x, uMisc.x > 0.5 ? vUv.y : 1.0 - vUv.y);   // 0..1, y from the top (as the window's rectangles)
    vec4 base = texture(uImage, vUv);
    vec3 col = base.rgb;
    float t = uKindB.w;

    for (int i = 0; i < 6; i++)
    {
        float kind = rowKind(i);
        if (kind < 0.5) continue;
        vec4 r = rowRect(i);
        vec2 size = r.zw * uViewport;
        vec2 q = (px - r.xy) * uViewport;                       // line pixels from its top-left
        float inside = roundBox(q - size * 0.5, size * 0.5, 6.0);
        if (inside > 0.0) continue;
        float fade = smoothstep(0.0, 0.6, rowAge(i));
        vec4 fx = kind < 1.5 ? sand(q, size, t) : kind < 2.5 ? dust(q, size, t) : acid(q, size, t);
        vec3 world = col;
        if (kind < 1.5)
        {
            // the wind shoves the picture a little
            vec2 shove = vec2(sin(q.y * 0.15 + t * 30.0) * 2.0 + 3.0, 0.0) / uViewport;
            world = texture(uImage, vUv + shove * vec2(1.0, uMisc.x > 0.5 ? 1.0 : -1.0)).rgb;
        }
        vec3 field = world * 0.32;                              // a dark field, as the well would be
        vec3 lit = mix(field, fx.rgb, fx.a);
        // the line's edge: a thin glow of its weather's colour
        float edge = 1.0 - smoothstep(0.0, 2.0, -inside);
        lit = mix(lit, fx.rgb, edge * 0.5);
        col = mix(col, lit, fade);
    }

    // Clear Skies: a warm band sweeping the field once
    float ca = uKindB.z;
    if (ca < 1.2)
    {
        vec2 q = (px - uField.xy) / uField.zw;
        if (q.x >= 0.0 && q.y >= 0.0 && q.x <= 1.0 && q.y <= 1.0)
        {
            float sweep = ca / 1.2 * 1.6 - 0.3;
            float band = exp(-pow((q.x - sweep - (q.y - 0.5) * 0.25) * 7.0, 2.0));
            col += vec3(1.0, 0.86, 0.55) * band * (1.0 - ca / 1.2) * 0.55;
        }
    }

    if (uMisc.y < 0.5) col = clamp(col, 0.0, 1.0);
    fragColor = vec4(col, base.a);
}
""";
}
