// PZA's Minigames for Meitou. Author: PZA. Licence: GPLv3 or later.
// Pit fighting: the rules, with no game types (as CrawlCore / WrestleCore). A REAL-TIME 1 v 1 between two animals the pit makes for the
// fight, fought by the game's own combat (user, 2026-12-20: the turn-based draft, commit a36d0ad, was "too slow"). What is left to
// rule on is small and exact: who may enter, what the pit fields, the odds, when it is over, the money. Everything that names an animal
// or a number is DATA (pit.json in the mod folder): a new animal is a "kinds" entry, not code. docs/pit-fighting-design.md.
//   PitData    the parsed data file, checked (Parse answers null and says why)
//   PitOdds    the payout for a win, from the two sides' ratings (a harder pack pays more)
//   PitBout    one fight's state: who stands on each side, the clock; Result says when it is over
using System.Globalization;
using System.Text.Json;
using System.IO;

namespace PZA.CatCrawlers;

/// <summary>An animal the pit knows: Record is the ANIMAL_CHARACTER the pit fields, Template the SQUAD_TEMPLATE it is spawned from (a
/// squad of that animal alone; the spawn is capped to the number wanted); Races / Records say which of the player's animals are of
/// this kind; Weight is its worth in the odds (a Bonedog 1).</summary>
public sealed record PitKind(string Id, string Record, string Template, string[] Races, string[] Records, float Weight);

public sealed record PitAge(string Id, float Age, float Weight);

/// <summary>A pit: At is where its ring stands (null: not placed yet: the pit is asked for near it and nothing opens), Radius how far from it
/// the owner may be when they open it.</summary>
public sealed record PitPlace(string Id, string Town, float Radius, (float X, float Z)? At);

public sealed record PitRules(int MaxOwn, int MaxPack, float TimeLimit, float Ring, float Near, float Stray, float OddsMin, float OddsMax, float BaseRating);

public sealed class PitData
{
    public required PitRules Rules { get; init; }
    public required IReadOnlyList<PitKind> Kinds { get; init; }
    public required IReadOnlyList<PitAge> Ages { get; init; }
    public required long[] Stakes { get; init; }
    public required IReadOnlyList<PitPlace> Pits { get; init; }
    public required string Faction { get; init; }
    /// <summary>The faction a house dog fights under (the pit's keepers: not the player's, so it can leave the world after the fight).</summary>
    public required string HouseFaction { get; init; }

    public const int MaxEntries = 64;

    public PitKind? Kind(string id) => Kinds.FirstOrDefault(k => k.Id == id);
    public PitAge? Age(string id) => Ages.FirstOrDefault(a => a.Id == id);

    static string S(JsonElement e, string key) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    static double N(JsonElement e, string key, double fallback) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d) && double.IsFinite(d) ? d : fallback;
    static IEnumerable<JsonElement> A(JsonElement e, string key) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().Take(MaxEntries) : [];
    static string[] Strs(JsonElement e, string key) => [.. A(e, key).Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString() ?? "").Where(x => x.Length is > 0 and <= 128)];
    static float F(JsonElement e, string key, float fallback, float min, float max) => (float)Math.Clamp(N(e, key, fallback), min, max);
    static bool Id(string s) => s.Length is > 0 and <= 64 && s.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>Reads the data file. Null, with the reason, when it is not JSON or does not add up (no kind, no age, no stake, no
    /// faction). Numbers out of range are clamped, never trusted.</summary>
    public static PitData? Parse(string json, out string error)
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
            var rules = new PitRules((int)F(r, "maxOwn", 4, 1, 12), (int)F(r, "maxPack", 6, 1, 12), F(r, "timeLimit", 240, 20, 3600), F(r, "ring", 45, 10, 400),
                F(r, "near", 120, 20, 1000), F(r, "stray", 320, 50, 5000), F(r, "oddsMin", 0.25f, 0.05f, 1), F(r, "oddsMax", 4, 1, 20), F(r, "baseRating", 20, 1, 200));
            var kinds = new List<PitKind>();
            foreach (var k in A(root, "kinds"))
            {
                string id = S(k, "id"), record = S(k, "record"), template = S(k, "template");
                if (!Id(id) || record.Length is 0 or > 128 || template.Length is 0 or > 128 || kinds.Any(x => x.Id == id)) continue;
                kinds.Add(new PitKind(id, record, template, Strs(k, "races"), Strs(k, "records"), F(k, "weight", 1, 0.05f, 50)));
            }
            if (kinds.Count == 0) { error = "no kind of animal"; return null; }
            var ages = new List<PitAge>();
            foreach (var a in A(root, "ages"))
            {
                string id = S(a, "id");
                if (!Id(id) || ages.Any(x => x.Id == id)) continue;
                ages.Add(new PitAge(id, F(a, "age", 1, 0f, 2), F(a, "weight", 1, 0.05f, 50)));
            }
            if (ages.Count == 0) { error = "no age"; return null; }
            long[] stakes = [.. A(root, "stakes").Where(x => x.ValueKind == JsonValueKind.Number && x.TryGetInt64(out long v) && v is > 0 and <= 1_000_000).Select(x => x.GetInt64()).Distinct().Take(8)];
            if (stakes.Length == 0) { error = "no stake"; return null; }
            string faction = S(root, "faction");
            if (faction.Length is 0 or > 128) { error = "no faction for the pit's animals"; return null; }
            List<PitPlace> pits = [.. A(root, "pits").Select(p => new PitPlace(S(p, "id"), S(p, "town"), F(p, "radius", 900, 50, 10000), N(p, "x", double.NaN) is var x && N(p, "z", double.NaN) is var z && double.IsFinite(x) && double.IsFinite(z) ? ((float)x, (float)z) : null)).Where(p => p.Id.Length > 0 && p.Town.Length > 0)];
            string house = S(root, "houseFaction");
            if (house.Length is 0 or > 128) house = faction;
            return new PitData { Rules = rules, Kinds = kinds, Ages = ages, Stakes = stakes, Pits = pits, Faction = faction, HouseFaction = house };
        }
    }
}

public enum PitResult { None, Won, Lost, Draw }

/// <summary>The odds. A side's rating is the sum of its animals' ratings; the pit pays stake x clamp(pack / own, min, max) on top of the
/// stake for a win, so a pack worth twice the player's animals pays 2 : 1 and an easy one pays little.</summary>
public static class PitOdds
{
    /// <summary>What an animal's age is worth: the game multiplies every combat stat of an animal by it (0 a newborn, 1 grown), so the
    /// rating does too; never under 0.15 (a newborn still bites) nor over 1.5.</summary>
    public static float AgeFactor(float age) => float.IsFinite(age) ? Math.Clamp(age, 0.15f, 1.5f) : 1;

    /// <summary>One of the player's animals: the mean of its four fighting stats x its age's worth.</summary>
    public static float Own(float strength, float toughness, float attack, float defence, float age)
    {
        static float C(float v) => float.IsFinite(v) ? Math.Clamp(v, 0, 200) : 0;
        return MathF.Max(1, (C(strength) + C(toughness) + C(attack) + C(defence)) / 4 * AgeFactor(age));
    }

    /// <summary>The pit's side: count x the base rating (a vanilla Bonedog's stats) x the kind's weight x the age's worth x the data's own
    /// correction for that age (1 unless play shows otherwise).</summary>
    public static float Pack(PitRules rules, PitKind kind, PitAge age, int count) =>
        MathF.Max(1, Math.Clamp(count, 1, rules.MaxPack) * kind.Weight * AgeFactor(age.Age) * age.Weight * rules.BaseRating);

    public static float Ratio(PitRules rules, float pack, float own) =>
        float.IsFinite(pack) && float.IsFinite(own) && own > 0 ? Math.Clamp(pack / own, rules.OddsMin, rules.OddsMax) : rules.OddsMin;

    /// <summary>What a win adds to the stake (whole cats, at least 1).</summary>
    public static long Winnings(long stake, float ratio) => Math.Max(1, (long)Math.Floor(stake * (double)ratio));

    public static bool StakeOk(PitData data, long stake, long purse) => Array.IndexOf(data.Stakes, stake) >= 0 && stake <= purse;

    /// <summary>What comes back to the purse at the end: a win the stake and the winnings, a draw the stake, a loss nothing.</summary>
    public static long Payout(PitResult result, long stake, float ratio) => result switch
    {
        PitResult.Won => checked(stake + Winnings(stake, ratio)),
        PitResult.Draw => stake,
        _ => 0,
    };

    public static string Cats(long v) => "c." + v.ToString("N0", CultureInfo.InvariantCulture);
}

/// <summary>One fight. The world tells it each tick how many of each side still stand; it says when it is over.
/// Won: none of the pack stands. Lost: none of the player's stands, or the owner called it off. Both at once (the last two fall in the
/// same tick), or the time limit: a draw.</summary>
public sealed class PitBout(PitRules rules, int own, int pack)
{
    public int Own { get; } = own;
    public int Pack { get; } = pack;
    public int OwnStanding { get; private set; } = own;
    public int PackStanding { get; private set; } = pack;
    public float Seconds { get; private set; }
    public PitResult Result { get; private set; }
    public float Left => MathF.Max(0, rules.TimeLimit - Seconds);

    public PitResult Tick(int ownStanding, int packStanding, float dt)
    {
        if (Result != PitResult.None) return Result;
        OwnStanding = Math.Clamp(ownStanding, 0, Own);
        PackStanding = Math.Clamp(packStanding, 0, Pack);
        if (float.IsFinite(dt) && dt > 0) Seconds += MathF.Min(dt, 1);
        Result = OwnStanding == 0 && PackStanding == 0 ? PitResult.Draw
            : PackStanding == 0 ? PitResult.Won
            : OwnStanding == 0 ? PitResult.Lost
            : Seconds >= rules.TimeLimit ? PitResult.Draw
            : PitResult.None;
        return Result;
    }

    public void CallOff() { if (Result == PitResult.None) Result = PitResult.Lost; }
}

/// <summary>One dog of the kennel, as the save keeps it. A HOUSE dog (House: the pit lends it to an owner who has none) exists only
/// here: it is made for a fight from these numbers and gone after it. One of the player's OWN animals has a row too, keyed by the
/// game's lasting id of the animal, and the row is brought up to date from the real animal every time it enters and leaves the pit
/// (the game trains the real animal in the fight; the row follows).</summary>
public sealed class PitDog
{
    public long Key;
    public bool House;
    public string Name = "";
    public string Kind = "";
    public float Age, Strength, Toughness, Attack, Defence;
    public int Fights, Wins, Losses;
    /// <summary>The game day of the last fight that trained the real dog, and how many fights that day.</summary>
    public long TrainDay;
    public int TrainFights;

    public float Rating => PitOdds.Own(Strength, Toughness, Attack, Defence, Age);
    public string Record => $"{Wins}-{Losses}";
}

/// <summary>What the pit teaches the player's REAL dog (user, 2026-12-21): what its fighter, a full copy of it, really earned in the fight
/// by the game's own combat experience (no made-up amount), won or lost ("Losses teach too"), as in the game. A fight called off teaches
/// nothing. By the day's share: the first three fights of a game day in full, the next two half, then none.</summary>
public static class PitTraining
{
    public const int FullFights = 3, HalfFights = 5;
    /// <summary>No stat is trained past this (the game's own curve ends there), and no single fight gives more than MaxGain.</summary>
    public const float Top = 100, MaxGain = 10;

    public static float Share(int fightsBeforeToday) => fightsBeforeToday < FullFights ? 1f : fightsBeforeToday < HalfFights ? 0.5f : 0f;

    /// <summary>The share of its fighter's gains the real dog keeps, counted on its row; 0 for the house dog (it learns in its data) and for a
    /// fight called off.</summary>
    public static float Take(PitDog dog, PitResult result, bool calledOff, long day)
    {
        if (dog.House || calledOff || result == PitResult.None) return 0;
        if (dog.TrainDay != day) { dog.TrainDay = day; dog.TrainFights = 0; }
        float share = Share(dog.TrainFights);
        if (dog.TrainFights < HalfFights) dog.TrainFights++;
        return share;
    }

    /// <summary>A stat after the fight: what the real dog has now, and the share of what its fighter earned (never a loss, never past Top).</summary>
    public static float Learned(float now, float fighterBefore, float fighterAfter, float share, float rate)
    {
        float gain = (fighterAfter - fighterBefore) * share * rate;
        if (!float.IsFinite(now) || !float.IsFinite(gain) || gain <= 0 || now >= Top) return now;
        return MathF.Min(Top, now + MathF.Min(gain, MaxGain));
    }
}

/// <summary>The kennel: every dog the pit knows in this world. Saved with the world (PitSystem, the mod's sidecar).</summary>
public sealed class PitKennel
{
    public const int MaxDogs = 64, Format = 2;   // 2 (2026-12-21): the training day and its wins
    // The house dog starts grown with a vanilla dog's 20s: an even fight with a grown Bonedog. It was a pup with 10s, which lost to anything
    // grown in seconds (2026-12-22, a player without a dog: "lost instantly").
    public const float HouseStart = 20, HouseAge = 1f, HouseCap = 80, HouseAgeCap = 1.2f;
    public static readonly string[] HouseNames = ["Rustjaw", "Cinder", "Old Scrap", "Burr", "Ashtail", "Gravel", "Dustmop", "Knuckle"];

    readonly List<PitDog> _dogs = [];
    public IReadOnlyList<PitDog> Dogs => _dogs;

    static float C(float v, float min, float max) => float.IsFinite(v) ? Math.Clamp(v, min, max) : min;
    static string Clean(string s, int max) => new string([.. (s ?? "").Where(c => !char.IsControl(c)).Take(max)]).Trim();

    public PitDog? House => _dogs.FirstOrDefault(d => d.House);
    public PitDog? Find(long key) => key == 0 ? null : _dogs.FirstOrDefault(d => !d.House && d.Key == key);

    /// <summary>The pit's own dog for an owner without one: made once per world (its name by the seed), then kept and trained.</summary>
    public PitDog HouseDog(string kind, ulong seed)
    {
        if (House is { } have) return have;
        var dog = new PitDog { House = true, Key = -1, Kind = kind, Name = HouseNames[(int)(seed % (ulong)HouseNames.Length)], Age = HouseAge,
            Strength = HouseStart, Toughness = HouseStart, Attack = HouseStart, Defence = HouseStart };
        Add(dog);
        return dog;
    }

    void Add(PitDog dog)
    {
        // full: the own dog that fought least goes (never the house dog)
        if (_dogs.Count >= MaxDogs && _dogs.Where(d => !d.House).OrderBy(d => d.Fights).FirstOrDefault() is { } least) _dogs.Remove(least);
        if (_dogs.Count < MaxDogs) _dogs.Add(dog);
    }

    /// <summary>One of the player's own animals as it is now: its row is made or brought up to date. Answers the row and whether any
    /// of its numbers rose since the last time.</summary>
    public (PitDog Dog, bool Better) Sync(long key, string name, string kind, float age, float strength, float toughness, float attack, float defence)
    {
        var dog = Find(key);
        bool better = false;
        if (dog is null)
        {
            dog = new PitDog { Key = key };
            Add(dog);
        }
        else better = strength > dog.Strength + 0.005f || toughness > dog.Toughness + 0.005f || attack > dog.Attack + 0.005f || defence > dog.Defence + 0.005f;
        dog.Name = Clean(name, 48);
        dog.Kind = Clean(kind, 64);
        dog.Age = C(age, 0, 2);
        dog.Strength = C(strength, 0, 200); dog.Toughness = C(toughness, 0, 200); dog.Attack = C(attack, 0, 200); dog.Defence = C(defence, 0, 200);
        return (dog, better);
    }

    /// <summary>A fight's end on a dog's row: the count.</summary>
    public static void Fought(PitDog dog, PitResult result)
    {
        if (result == PitResult.None) return;
        dog.Fights++;
        if (result == PitResult.Won) dog.Wins++;
        else if (result == PitResult.Lost) dog.Losses++;
    }

    /// <summary>The house dog keeps in its data what it really earned in the fight (the game's own combat experience), won or lost, to its cap,
    /// and gets a little older. Not from a fight called off: a stake would buy training without a fight.</summary>
    public static void HouseLearned(PitDog dog, float strength, float toughness, float attack, float defence)
    {
        if (!dog.House) return;
        static float Up(float now, float gain) => MathF.Min(HouseCap, now + C(gain, 0, PitTraining.MaxGain));
        dog.Strength = Up(dog.Strength, strength); dog.Toughness = Up(dog.Toughness, toughness);
        dog.Attack = Up(dog.Attack, attack); dog.Defence = Up(dog.Defence, defence);
        dog.Age = MathF.Min(HouseAgeCap, dog.Age + 0.02f);
    }

    public void Write(BinaryWriter w)
    {
        w.Write(Format);
        w.Write(_dogs.Count);
        foreach (var d in _dogs)
        {
            w.Write(d.Key); w.Write(d.House); w.Write(d.Name); w.Write(d.Kind);
            w.Write(d.Age); w.Write(d.Strength); w.Write(d.Toughness); w.Write(d.Attack); w.Write(d.Defence);
            w.Write(d.Fights); w.Write(d.Wins); w.Write(d.Losses); w.Write(d.TrainDay); w.Write(d.TrainFights);
        }
    }

    /// <summary>Reads a kennel. False (and an empty kennel) for anything that does not add up: a broken save never stops a load, never
    /// makes a dog stronger than the caps, and keeps one house dog at most.</summary>
    public bool Read(BinaryReader r)
    {
        _dogs.Clear();
        try
        {
            int format = r.ReadInt32();
            if (format is not (1 or 2)) return false;
            int n = r.ReadInt32();
            if (n is < 0 or > MaxDogs) return false;
            for (int i = 0; i < n; i++)
            {
                var d = new PitDog { Key = r.ReadInt64(), House = r.ReadBoolean(), Name = Clean(r.ReadString(), 48), Kind = Clean(r.ReadString(), 64),
                    Age = C(r.ReadSingle(), 0, 2), Strength = C(r.ReadSingle(), 0, 200), Toughness = C(r.ReadSingle(), 0, 200), Attack = C(r.ReadSingle(), 0, 200),
                    Defence = C(r.ReadSingle(), 0, 200), Fights = Math.Clamp(r.ReadInt32(), 0, 1_000_000), Wins = Math.Clamp(r.ReadInt32(), 0, 1_000_000), Losses = Math.Clamp(r.ReadInt32(), 0, 1_000_000) };
                if (format >= 2) { d.TrainDay = r.ReadInt64(); d.TrainFights = Math.Clamp(r.ReadInt32(), 0, PitTraining.HalfFights); }
                if (d.House)
                {
                    if (House is not null) continue;
                    d.Key = -1;
                    d.Strength = MathF.Min(d.Strength, HouseCap); d.Toughness = MathF.Min(d.Toughness, HouseCap); d.Attack = MathF.Min(d.Attack, HouseCap); d.Defence = MathF.Min(d.Defence, HouseCap);
                    d.Age = MathF.Min(d.Age, HouseAgeCap);
                    // a pup from before 0.6.2 grows up to today's start; its name and record stay
                    d.Strength = MathF.Max(d.Strength, HouseStart); d.Toughness = MathF.Max(d.Toughness, HouseStart); d.Attack = MathF.Max(d.Attack, HouseStart); d.Defence = MathF.Max(d.Defence, HouseStart);
                    d.Age = MathF.Max(d.Age, HouseAge);
                }
                else if (d.Key == 0 || Find(d.Key) is not null) continue;
                if (d.Wins + d.Losses > d.Fights) d.Fights = d.Wins + d.Losses;
                _dogs.Add(d);
            }
            return true;
        }
        catch (Exception e) when (e is IOException or EndOfStreamException or FormatException or ArgumentException)
        {
            _dogs.Clear();
            return false;
        }
    }
}
