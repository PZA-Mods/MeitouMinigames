// PZA's Minigames for Meitou. Author: PZA. Licence: GPLv3 or later.
// The Holy Nation's foot race: the rules, with no game types (as PitCore). Five real characters run a straight track with the game's own
// movement; whoever crosses the line first wins. The game's run speed is constant, so the first second would settle it (lane test,
// 2026-12-22); the race gives each runner a PACE: a share of its own top speed, never more than all of it, that changes along the track.
//   FootData   the parsed data file (race.json), checked (Parse answers null and says why)
//   FootPlan   one runner's pace. With x the share of the track run and h a function whose mean over 0..1 is 0,
//                  pace(x) = base * form / (1 + swing * h(x))
//              so the time for the whole track is  T = L / (S * base * form)  EXACTLY, whatever the style: the integral of 1 / pace is
//              (1 + swing * 0) / (base * form). The style moves the runner about in the pack and never changes when it finishes.
//   FootOdds   form is uniform on [1 - w, 1 + w], drawn for each runner by itself, so runner i's S * form is uniform on an interval and
//                  P(i wins) = integral over its interval of the product over j of P(runner j is slower)
//              which is worked out by the midpoint rule; the payout is (1 - tithe) / P, within the data's bounds. The runner that is
//              backed is counted UrgePriced faster: its backer may urge it, and the house knows it (without that, good timing doubled every stake).
//   FootWind   the owner's part: an urge spends the runner's wind. Full wind is a burst, half gives nothing, less costs speed.
//   FootBook   who crossed when, places, the end.
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace PZA.CatCrawlers;

/// <summary>A class of runners: the servants' Athletics is drawn between Low and High.</summary>
public sealed record FootField(string Id, float Low, float High);

/// <summary>A straight track. Side: which side of it the camera looks from (+1 or -1); the race master stands on the other.</summary>
public sealed record FootTrack(string Id, string Town, float X0, float Z0, float X1, float Z1, int Side, float Radius)
{
    public float Length => MathF.Sqrt((X1 - X0) * (X1 - X0) + (Z1 - Z0) * (Z1 - Z0));
}

public sealed record FootRules(float LaneWidth, float Gather, float TimeLimit, float After, float Tithe, float OddsMin, float OddsMax,
    float Base, float Form, float Swing, float UrgeBoost, float UrgeTime, float WindTime, float UrgePriced);

public sealed class FootData
{
    public const int Lanes = 5, MaxEntries = 32;
    public required FootRules Rules { get; init; }
    public required IReadOnlyList<FootField> Fields { get; init; }
    public required IReadOnlyList<FootTrack> Tracks { get; init; }
    public required long[] Stakes { get; init; }
    public required string[] Names { get; init; }
    public required string Faction { get; init; }
    public required string Record { get; init; }
    public required string Template { get; init; }

    public FootField? Field(string id) => Fields.FirstOrDefault(f => f.Id == id);
    public bool StakeOk(long stake, long purse) => Array.IndexOf(Stakes, stake) >= 0 && stake <= purse;

    static string S(JsonElement e, string key) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    static double N(JsonElement e, string key, double fallback) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d) && double.IsFinite(d) ? d : fallback;
    static IEnumerable<JsonElement> A(JsonElement e, string key) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().Take(MaxEntries) : [];
    static float F(JsonElement e, string key, float fallback, float min, float max) => (float)Math.Clamp(N(e, key, fallback), min, max);
    static bool Id(string s) => s.Length is > 0 and <= 64 && s.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>Reads the data file. Null, with the reason, when it is not JSON or does not add up. Numbers out of range are clamped; a pace
    /// that could ask for more than a runner's top speed is brought down (Base).</summary>
    public static FootData? Parse(string json, out string error)
    {
        error = "";
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, MaxDepth = 16 }); }
        catch (JsonException e) { error = "not JSON: " + e.Message; return null; }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { error = "the file's root is not an object"; return null; }
            var r = root.TryGetProperty("rules", out var rr) ? rr : default;
            float form = F(r, "form", 0.07f, 0.005f, 0.3f), swing = F(r, "swing", 0.1f, 0, 0.4f);
            float top = (1 - swing) / (1 + form);   // the greatest base whose fastest moment is still the runner's own top speed
            var rules = new FootRules(F(r, "laneWidth", 14, 8, 40), F(r, "gather", 60, 10, 300), F(r, "timeLimit", 120, 20, 600), F(r, "after", 12, 0, 60),
                F(r, "tithe", 0.1f, 0, 0.5f), F(r, "oddsMin", 1.05f, 1, 3), F(r, "oddsMax", 12, 3, 100), MathF.Min(F(r, "base", 0.84f, 0.3f, 1), top), form, swing,
                F(r, "urgeBoost", 0.08f, 0, 0.5f), F(r, "urgeTime", 2.5f, 0.2f, 20), F(r, "windTime", 6, 0.5f, 120), F(r, "urgePriced", 0.008f, 0, 0.2f));
            var fields = new List<FootField>();
            foreach (var f in A(root, "fields"))
            {
                string id = S(f, "id");
                float low = F(f, "low", 10, 0, 100), high = F(f, "high", 20, 0, 100);
                if (Id(id) && low <= high && fields.All(x => x.Id != id)) fields.Add(new FootField(id, low, high));
            }
            if (fields.Count == 0) { error = "no class of runners"; return null; }
            var tracks = new List<FootTrack>();
            foreach (var t in A(root, "tracks"))
            {
                double x0 = N(t, "x0", double.NaN), z0 = N(t, "z0", double.NaN), x1 = N(t, "x1", double.NaN), z1 = N(t, "z1", double.NaN);
                if (!double.IsFinite(x0 + z0 + x1 + z1)) continue;
                var track = new FootTrack(S(t, "id"), S(t, "town"), (float)x0, (float)z0, (float)x1, (float)z1, N(t, "side", 1) < 0 ? -1 : 1, F(t, "radius", 300, 50, 5000));
                if (Id(track.Id) && track.Town.Length is > 0 and <= 128 && track.Length is >= 200 and <= 6000) tracks.Add(track);
            }
            if (tracks.Count == 0) { error = "no track"; return null; }
            long[] stakes = [.. A(root, "stakes").Where(x => x.ValueKind == JsonValueKind.Number && x.TryGetInt64(out long v) && v is > 0 and <= 1_000_000).Select(x => x.GetInt64()).Distinct().Take(8)];
            if (stakes.Length == 0) { error = "no stake"; return null; }
            string[] names = [.. A(root, "names").Where(x => x.ValueKind == JsonValueKind.String).Select(x => (x.GetString() ?? "").Trim()).Where(x => x.Length is > 0 and <= 24).Distinct()];
            if (names.Length < Lanes) { error = $"fewer than {Lanes} names"; return null; }
            string faction = S(root, "faction"), record = S(root, "record"), template = S(root, "template");
            if (faction.Length is 0 or > 128 || record.Length is 0 or > 128 || template.Length is 0 or > 128) { error = "no faction, record or template for the runners"; return null; }
            return new FootData { Rules = rules, Fields = fields, Tracks = tracks, Stakes = stakes, Names = names, Faction = faction, Record = record, Template = template };
        }
    }
}

/// <summary>Front goes out fast and fades; Closer the other way; Surger comes and goes; Steady holds one pace.</summary>
public enum FootStyle { Steady, Front, Closer, Surger }

public readonly record struct FootPlan(float Form, FootStyle Style, float Phase)
{
    /// <summary>h(x): its mean over 0..1 is 0 for every style (the surger runs two whole waves). Below 0 is faster.</summary>
    public float Shape(float x) => Style switch
    {
        FootStyle.Front => 2 * x - 1,
        FootStyle.Closer => 1 - 2 * x,
        FootStyle.Surger => MathF.Cos(MathF.Tau * (2 * x + Phase)),
        _ => 0,
    };

    /// <summary>The share of its top speed the runner goes at, at <paramref name="x"/> of the track; in (0, 1].</summary>
    public float Pace(FootRules rules, float x)
    {
        x = float.IsFinite(x) ? Math.Clamp(x, 0, 1) : 0;
        return Math.Clamp(rules.Base * Form / (1 + rules.Swing * Shape(x)), 0.05f, 1);
    }

    /// <summary>The time for a track of <paramref name="length"/> with a top speed of <paramref name="top"/>.</summary>
    public double Time(FootRules rules, double length, double top) => length / (top * rules.Base * Form);

    /// <summary>A runner's day, from two numbers in [0, 1) for form and phase and any number for the style.</summary>
    public static FootPlan Draw(FootRules rules, double form, uint style, double phase) =>
        new((float)(1 - rules.Form + 2 * rules.Form * Math.Clamp(form, 0, 1)), (FootStyle)(style % 4), (float)Math.Clamp(phase, 0, 1));
}

/// <summary>Numbers for a race from its seed (SplitMix64): the same seed, the same race, on every machine.</summary>
public struct FootDice(ulong seed)
{
    ulong _s = seed;
    public ulong Next()
    {
        ulong z = _s += 0x9E3779B97F4A7C15;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EB;
        return z ^ (z >> 31);
    }
    /// <summary>In [0, 1).</summary>
    public double Unit() => (Next() >> 11) * (1.0 / (1UL << 53));
}

public static class FootOdds
{
    /// <summary>The chance of <paramref name="lane"/> to win, from everyone's top speeds (0 or less: not running).</summary>
    public static double Chance(FootRules rules, IReadOnlyList<float> top, int lane)
    {
        bool Runs(int i) => float.IsFinite(top[i]) && top[i] > 0;
        if (!Runs(lane)) return 0;
        double w = rules.Form, lo = top[lane] * (1 - w), width = 2 * w * top[lane], sum = 0;
        const int Steps = 4096;
        for (int k = 0; k < Steps; k++)
        {
            double v = lo + width * (k + 0.5) / Steps, all = 1;
            for (int j = 0; j < top.Count && all > 0; j++)
                if (j != lane && Runs(j)) all *= Math.Clamp((v - top[j] * (1 - w)) / (2 * w * top[j]), 0, 1);
            sum += all;
        }
        return sum / Steps;
    }

    public static double[] Chances(FootRules rules, IReadOnlyList<float> top) => [.. Enumerable.Range(0, top.Count).Select(i => Chance(rules, top, i))];

    /// <summary>What a win pays for one cat staked, the stake included, in steps of 0.05, rounded down.</summary>
    public static double Pays(FootRules rules, double chance)
    {
        double fair = chance > 0 ? (1 - rules.Tithe) / chance : rules.OddsMax;
        return Math.Floor(Math.Clamp(fair, rules.OddsMin, rules.OddsMax) * 20 + 1e-6) / 20;
    }

    /// <summary>What backing <paramref name="lane"/> pays: its chance with an ordinary backer's urging.</summary>
    public static (double Chance, double Pays) Quote(FootRules rules, IReadOnlyList<float> top, int lane)
    {
        float[] with = [.. top];
        with[lane] *= 1 + rules.UrgePriced;
        double p = Chance(rules, with, lane);
        return (p, Pays(rules, p));
    }

    public static long Payout(long stake, double pays) => (long)Math.Floor(stake * pays + 1e-6);
    public static string Cats(long v) => "c." + v.ToString("N0", CultureInfo.InvariantCulture);
}

/// <summary>A runner's wind, 0 to 1: starts half full, fills in WindTime. An urge spends all of it: the pace is multiplied by
/// 1 + UrgeBoost * (2 * wind - 1) for UrgeTime.</summary>
public sealed class FootWind(FootRules rules)
{
    public float Level { get; private set; } = 0.5f;
    public float Left { get; private set; }
    public float Power { get; private set; }
    public int Urges { get; private set; }
    public float Factor => Left > 0 ? 1 + rules.UrgeBoost * Power : 1;

    public void Tick(float dt)
    {
        if (!float.IsFinite(dt) || dt <= 0) return;
        if (Left > 0) Left = MathF.Max(0, Left - dt);
        Level = MathF.Min(1, Level + dt / rules.WindTime);
    }

    /// <summary>False while the last urge still runs.</summary>
    public bool Urge()
    {
        if (Left > 0) return false;
        Power = 2 * Level - 1;
        Left = rules.UrgeTime;
        Level = 0;
        Urges++;
        return true;
    }
}

/// <summary>One race's book: who is in it, how far each has run, who crossed when.</summary>
public sealed class FootBook
{
    readonly float _length;
    readonly float[] _along;
    readonly double[] _time;
    readonly bool[] _out;

    /// <summary>All runners are behind the line (0).</summary>
    public FootBook(float length, int lanes)
    {
        _length = length;
        _along = new float[lanes];
        _time = new double[lanes];
        Array.Fill(_time, double.PositiveInfinity);
        _out = new bool[lanes];
    }

    public double Seconds { get; private set; }
    public bool Finished(int lane) => !double.IsInfinity(_time[lane]);
    public double TimeOf(int lane) => _time[lane];
    public bool IsOut(int lane) => _out[lane];
    public float Along(int lane) => _along[lane];
    /// <summary>The winner's lane, or -1.</summary>
    public int Winner { get; private set; } = -1;
    /// <summary>Nobody is still running.</summary>
    public bool AllIn => Enumerable.Range(0, _along.Length).All(i => _out[i] || Finished(i));

    /// <summary>Out of the race: gone, down or carried.</summary>
    public void Drop(int lane) { if (!Finished(lane)) _out[lane] = true; }

    /// <summary>One tick: how far each runner now is. A crossing's time is interpolated within the tick; the earliest crossing wins, and of
    /// two at the very same moment the lower lane.</summary>
    public void Tick(IReadOnlyList<float> along, double dt)
    {
        for (int i = 0; i < _along.Length; i++)
        {
            if (_out[i] || Finished(i) || !float.IsFinite(along[i])) continue;
            float was = _along[i], now = along[i];
            if (now >= _length) _time[i] = Seconds + dt * (now > was ? Math.Clamp((_length - was) / (now - was), 0, 1) : 1);
            _along[i] = now;
        }
        Seconds += dt;
        if (Winner >= 0) return;
        for (int i = 0; i < _time.Length; i++)
            if (Finished(i) && (Winner < 0 || _time[i] < _time[Winner])) Winner = i;
    }

    /// <summary>The lanes in their order now: those in by their time, those running by how far they are, those out last.</summary>
    public int[] Order() => [.. Enumerable.Range(0, _along.Length).OrderBy(i => _out[i] ? 2 : Finished(i) ? 0 : 1).ThenBy(i => Finished(i) ? _time[i] : -_along[i]).ThenBy(i => i)];
    /// <summary>1 for the first.</summary>
    public int Place(int lane) => Array.IndexOf(Order(), lane) + 1;
}

/// <summary>What a save made during a race keeps: the stake, given back after the load (the race itself is not saved).</summary>
public static class FootSave
{
    public const int Format = 1;
    public const long MaxStake = 1_000_000;
    public static void Write(BinaryWriter w, long stake, int races, int wins) { w.Write(Format); w.Write(stake); w.Write(races); w.Write(wins); }
    public static bool Read(BinaryReader r, out long stake, out int races, out int wins)
    {
        (stake, races, wins) = (0, 0, 0);
        try
        {
            if (r.ReadInt32() != Format) return false;
            long s = r.ReadInt64(); int a = r.ReadInt32(), b = r.ReadInt32();
            if (s is < 0 or > MaxStake || a < 0 || b < 0 || b > a) return false;
            (stake, races, wins) = (s, a, b);
            return true;
        }
        catch (Exception e) when (e is IOException or ArgumentException) { return false; }
    }
}
