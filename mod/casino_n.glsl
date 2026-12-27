// PZA's Cat Crawlers for Meitou: the casino sign's dying N breathes. Author: PZA. Licence: GPLv3 or later.
//
// User, 2026-12-05: "The light flickering on the N could pulse slower and feel like an actual pulse"; then (2026-12-06) "doesn't pulse
// fast enough or bright enough now": period 3.2 -> 1.6 s, strength 1.5 -> 4, radius 72 -> 90 (meitou.json). The game's own LIGHT effect PULSE
// is 0.5 + 0.5 sin 4t at one fixed rate for every light, so the N's light comes from here instead: Meitou's lighting hook (meitou.json
// "lighting"), an orange point light at the N that rises and falls once every PARAM_period seconds of the game clock (hookSeconds), soft
// at its crest and its trough, with now and then a short sputter in the middle of a breath (a dying tube). Night only, as the sign's
// other lights (the sun below the horizon). PARAM_x/y/z: the light's world point, set by the mod from the casino's placement.

float pzaBreath()
{
    float ph = fract(hookSeconds / PARAM_period);
    float b = 0.5 - 0.5 * cos(6.2831853 * ph);
    b = b * b * (3.0 - 2.0 * b);
    // a sputter: about one breath in four, a quick dip at the crest (seeded by the breath's number, the same for every pixel)
    float cycle = floor(hookSeconds / PARAM_period);
    float r = fract(sin(cycle * 12.9898 + 78.233) * 43758.5453);
    float dip = (r > 0.75 && ph > 0.46 && ph < 0.54) ? PARAM_sputter : 1.0;
    return mix(PARAM_low, 1.0, b) * dip;
}

float pzaNight()
{
    return clamp((0.05 - hookSunDirection.y) / 0.15, 0.0, 1.0);
}

vec3 hookLight(vec3 light, vec3 sun, vec3 sky, vec3 n, vec3 v)
{
    if (PARAM_strength <= 0.0) return light;
    vec3 toLight = vec3(PARAM_x, PARAM_y, PARAM_z) - hookWorld;
    float d = length(toLight);
    if (d >= PARAM_radius) return light;
    float fall = 1.0 - d / PARAM_radius;
    fall *= fall;
    float facing = max(dot(n, toLight / max(d, 0.001)), 0.0);
    float k = PARAM_strength * fall * facing * pzaBreath() * pzaNight();
    return light + vec3(PARAM_r, PARAM_g, PARAM_b) * k;
}
