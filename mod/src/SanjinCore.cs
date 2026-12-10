// PZA's Cat Crawlers for Meitou: Sanjin (three battle lines) pure rules engine. Author: PZA. Licence: GPLv3 or later.
// Zero game/Meitou types: compiled directly into the fuzz harness.
// Classic 3-row card-duel rules:
//   - Best of 3 rounds (2 lives each), 10-card opening hand (+ up to 2 mulligans before Round 1), no automatic draw between rounds.
//   - 3 battle lines per side: Melee, Ranged, Siege.
//   - Scoring per non-hero unit: Weather sets base to 1 -> Tight Bond multiplies by copies on row -> Morale +1 per other Morale unit -> Horn x2.
//   - Heroes are immune to Weather, Bond, Morale, Horn, Scorch, Decoy, and Medic.
//   - Abilities: Spy (plays on foe's row, draw 2), Medic (revive non-hero from discard), Bond, Muster (pull matching group from hand & deck),
//     Morale, Scorch (destroy highest non-hero unit(s) across the entire board), Decoy (return own non-hero unit to hand), Horn (x2 row),
//     Weather (Melee/Ranged/Siege -> 1) and Clear Weather.
//   - 5 Kenshi factions with distinct passives and once-per-match Leader powers.
namespace PZA.CatCrawlers;

public enum SanjinFaction { Shek = 0, Holy = 1, Uc = 2, Flot = 3, Beast = 4, Neutral = 5 }
public enum SanjinRow { Melee = 0, Ranged = 1, Siege = 2 }
public enum SanjinKind { Unit = 0, Hero = 1, Leader = 2, Special = 3 }

public enum SanjinAbility
{
    None = 0,
    Spy = 1,
    Medic = 2,
    Bond = 3,
    Muster = 4,
    Morale = 5,
    Scorch = 6,
    Horn = 7,
    Decoy = 8,
    WeatherMelee = 9,
    WeatherRanged = 10,
    WeatherSiege = 11,
    ClearWeather = 12,
}

public enum LeaderPower
{
    None = 0,
    HornMelee = 1,
    HornRanged = 2,
    HornSiege = 3,
    ClearWeather = 4,
    WeatherMelee = 5,
    WeatherRanged = 6,
    WeatherSiege = 7,
    DrawCard = 8,
    ScorchRanged = 9,
    ScorchMelee = 10,
}

public enum SanjinPhase { Idle = 0, Mulligan = 1, Play = 2, RoundEnd = 3, MatchOver = 4 }
public enum SanjinResult { None = 0, PlayerWon = 1, EnemyWon = 2, Draw = 3 }

/// <summary>Static definition of one Sanjin card. <see cref="Id"/> is its stable index in <see cref="SanjinCards.All"/> (saved as int).</summary>
public sealed record SanjinCard(
    int Id,
    string FacKey,
    string File,
    string Name,
    SanjinFaction Faction,
    SanjinKind Kind,
    SanjinRow Row,
    int BaseStrength,
    SanjinAbility Ability = SanjinAbility.None,
    string Group = "",
    LeaderPower Power = LeaderPower.None,
    bool Agile = false)
{
    public bool IsHero => Kind == SanjinKind.Hero;
    public bool IsUnitOrHero => Kind is SanjinKind.Unit or SanjinKind.Hero;
    public bool IsSpecial => Kind == SanjinKind.Special;
    public bool IsDecoy => Ability == SanjinAbility.Decoy;
}

/// <summary>Every Sanjin card: all 59 painted faces from mod/art/duel/layout.json plus the 7 classic neutral specials.</summary>
public static class SanjinCards
{
    public static readonly SanjinCard[] All = BuildCatalog();
    /// <summary>Number of collectible painted cards (all non-generic-special cards = 59).</summary>
    public static readonly int CollectibleCount = All.Count(c => c.FacKey != "special");
    static readonly Dictionary<string, int> s_byKey = BuildIndex();

    public static SanjinCard ById(int id) => All[id];
    public static bool TryByKey(string fac, string file, out SanjinCard card)
    {
        if (s_byKey.TryGetValue(fac + "/" + file, out int id)) { card = All[id]; return true; }
        card = All[0];
        return false;
    }

    public static int IdOf(string fac, string file) => s_byKey[fac + "/" + file];

    static Dictionary<string, int> BuildIndex()
    {
        var d = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var c in All) d[c.FacKey + "/" + c.File] = c.Id;
        return d;
    }

    static SanjinCard[] BuildCatalog()
    {
        var list = new List<SanjinCard>(70);
        void Add(string facKey, string file, string name, SanjinFaction fac, SanjinKind kind, SanjinRow row, int str,
            SanjinAbility ab = SanjinAbility.None, string group = "", LeaderPower power = LeaderPower.None, bool agile = false)
            => list.Add(new SanjinCard(list.Count, facKey, file, name, fac, kind, row, str, ab, group, power, agile));

        // --- Shek Kingdom (shek, 11 painted) ---
        Add("shek", "esata", "Esata the Stone Golem", SanjinFaction.Shek, SanjinKind.Leader, SanjinRow.Melee, 0, power: LeaderPower.HornMelee);
        Add("shek", "seto", "Seto", SanjinFaction.Shek, SanjinKind.Leader, SanjinRow.Melee, 0, power: LeaderPower.ClearWeather);
        Add("shek", "bayan", "Bayan", SanjinFaction.Shek, SanjinKind.Leader, SanjinRow.Ranged, 0, power: LeaderPower.DrawCard);
        Add("shek", "chosen", "Kral's Chosen", SanjinFaction.Shek, SanjinKind.Hero, SanjinRow.Melee, 10);
        Add("shek", "warrior", "Shek Warrior", SanjinFaction.Shek, SanjinKind.Unit, SanjinRow.Melee, 6, SanjinAbility.Bond, "shek_warrior");
        Add("shek", "berserker", "Berserker", SanjinFaction.Shek, SanjinKind.Unit, SanjinRow.Melee, 5, SanjinAbility.Muster, "berserker");
        Add("shek", "crossbow", "Admag Gate Crossbowman", SanjinFaction.Shek, SanjinKind.Unit, SanjinRow.Ranged, 5);
        Add("shek", "scout", "Shek Scout", SanjinFaction.Shek, SanjinKind.Unit, SanjinRow.Ranged, 4, SanjinAbility.Spy);
        Add("shek", "harpoon", "Admag Harpoon Crew", SanjinFaction.Shek, SanjinKind.Unit, SanjinRow.Siege, 6, SanjinAbility.Bond, "harpoon");
        Add("shek", "legacy", "Kral's Legacy", SanjinFaction.Shek, SanjinKind.Special, SanjinRow.Melee, 0, SanjinAbility.Horn);
        Add("shek", "village", "Berserker Village", SanjinFaction.Shek, SanjinKind.Special, SanjinRow.Melee, 0, SanjinAbility.Scorch);

        // --- Holy Nation (holy, 9 painted) ---
        Add("holy", "holylordphoenix", "Holy Lord Phoenix", SanjinFaction.Holy, SanjinKind.Leader, SanjinRow.Melee, 0, power: LeaderPower.ClearWeather);
        Add("holy", "highinquisitorseta", "High Inquisitor Seta", SanjinFaction.Holy, SanjinKind.Leader, SanjinRow.Melee, 0, power: LeaderPower.HornMelee);
        Add("holy", "highinquisitorvaltena", "High Inquisitor Valtena", SanjinFaction.Holy, SanjinKind.Leader, SanjinRow.Siege, 0, power: LeaderPower.HornSiege);
        Add("holy", "highpaladin", "High Paladin", SanjinFaction.Holy, SanjinKind.Hero, SanjinRow.Melee, 10);
        Add("holy", "paladinguardian", "Paladin Guardian", SanjinFaction.Holy, SanjinKind.Unit, SanjinRow.Melee, 6, SanjinAbility.Bond, "paladin_guard");
        Add("holy", "paladin", "Paladin", SanjinFaction.Holy, SanjinKind.Unit, SanjinRow.Melee, 5, SanjinAbility.Bond, "paladin");
        Add("holy", "inquisitor", "Inquisitor", SanjinFaction.Holy, SanjinKind.Unit, SanjinRow.Ranged, 5, SanjinAbility.Medic);
        Add("holy", "holysentinel", "Holy Sentinel", SanjinFaction.Holy, SanjinKind.Unit, SanjinRow.Ranged, 4, SanjinAbility.Morale);
        Add("holy", "strayedpaladin", "Strayed Paladin", SanjinFaction.Holy, SanjinKind.Unit, SanjinRow.Siege, 4, SanjinAbility.Spy);

        // --- United Cities (uc, 12 painted) ---
        Add("uc", "emperortengu", "Emperor Tengu", SanjinFaction.Uc, SanjinKind.Leader, SanjinRow.Melee, 0, power: LeaderPower.DrawCard);
        Add("uc", "lordnagata", "Lord Nagata", SanjinFaction.Uc, SanjinKind.Leader, SanjinRow.Ranged, 0, power: LeaderPower.WeatherRanged);
        Add("uc", "ladymerin", "Lady Merin", SanjinFaction.Uc, SanjinKind.Leader, SanjinRow.Siege, 0, power: LeaderPower.ClearWeather);
        Add("uc", "longen", "Longen", SanjinFaction.Uc, SanjinKind.Leader, SanjinRow.Ranged, 0, power: LeaderPower.ScorchRanged);
        Add("uc", "samuraiheavy", "Samurai Heavy", SanjinFaction.Uc, SanjinKind.Hero, SanjinRow.Melee, 10);
        Add("uc", "samuraicaptain", "Samurai Captain", SanjinFaction.Uc, SanjinKind.Unit, SanjinRow.Melee, 6, SanjinAbility.Morale);
        Add("uc", "samurai", "Samurai", SanjinFaction.Uc, SanjinKind.Unit, SanjinRow.Melee, 4, SanjinAbility.Bond, "samurai");
        Add("uc", "noblecaptain", "Noble Captain", SanjinFaction.Uc, SanjinKind.Unit, SanjinRow.Melee, 5);
        Add("uc", "empirenoble", "Empire Noble", SanjinFaction.Uc, SanjinKind.Unit, SanjinRow.Siege, 4, SanjinAbility.Medic);
        Add("uc", "ninjaguard", "Ninja Guard", SanjinFaction.Uc, SanjinKind.Unit, SanjinRow.Ranged, 5, SanjinAbility.Spy);
        Add("uc", "slavehunter", "Slave Hunter", SanjinFaction.Uc, SanjinKind.Unit, SanjinRow.Ranged, 4, SanjinAbility.Muster, "slavers");
        Add("uc", "manhunter", "Manhunter", SanjinFaction.Uc, SanjinKind.Unit, SanjinRow.Ranged, 4, SanjinAbility.Muster, "slavers");

        // --- Flotsam & Anti-Slavers (flot, 6 painted) ---
        Add("flot", "moll", "Moll", SanjinFaction.Flot, SanjinKind.Leader, SanjinRow.Ranged, 0, power: LeaderPower.ScorchRanged);
        Add("flot", "tinfist", "Tinfist", SanjinFaction.Flot, SanjinKind.Leader, SanjinRow.Melee, 0, power: LeaderPower.HornMelee);
        Add("flot", "antislaverjonin", "Anti-Slaver Jonin", SanjinFaction.Flot, SanjinKind.Unit, SanjinRow.Ranged, 6, SanjinAbility.Spy);
        Add("flot", "antislaver", "Anti-Slaver", SanjinFaction.Flot, SanjinKind.Unit, SanjinRow.Melee, 5, SanjinAbility.Bond, "antislaver", agile: true);
        Add("flot", "antislaverunarmed", "Anti-Slaver Recruit", SanjinFaction.Flot, SanjinKind.Unit, SanjinRow.Melee, 4, SanjinAbility.Muster, "as_recruit");
        Add("flot", "flotsamninja", "Flotsam Ninja", SanjinFaction.Flot, SanjinKind.Unit, SanjinRow.Ranged, 5, SanjinAbility.Medic, agile: true);

        // --- Beasts & Fogmen (beast, 12 painted) ---
        Add("beast", "fogprince", "Fog Prince", SanjinFaction.Beast, SanjinKind.Leader, SanjinRow.Melee, 0, power: LeaderPower.WeatherRanged);
        Add("beast", "kinggorillo", "King Gorillo", SanjinFaction.Beast, SanjinKind.Leader, SanjinRow.Melee, 0, power: LeaderPower.HornMelee);
        Add("beast", "cannibalchief", "Cannibal Chief", SanjinFaction.Beast, SanjinKind.Leader, SanjinRow.Melee, 0, power: LeaderPower.ScorchMelee);
        Add("beast", "leviathan", "Leviathan", SanjinFaction.Beast, SanjinKind.Hero, SanjinRow.Siege, 12);
        Add("beast", "megacrab", "Megacrab", SanjinFaction.Beast, SanjinKind.Hero, SanjinRow.Melee, 10);
        Add("beast", "fogman", "Fogman", SanjinFaction.Beast, SanjinKind.Unit, SanjinRow.Melee, 3, SanjinAbility.Muster, "fogman");
        Add("beast", "bonedog", "Bonedog", SanjinFaction.Beast, SanjinKind.Unit, SanjinRow.Melee, 4, SanjinAbility.Muster, "bonedog");
        Add("beast", "crab", "Crab Raider", SanjinFaction.Beast, SanjinKind.Unit, SanjinRow.Melee, 5, SanjinAbility.Muster, "crab");
        Add("beast", "gorillo", "Gorillo", SanjinFaction.Beast, SanjinKind.Unit, SanjinRow.Melee, 6);
        Add("beast", "beakthing", "Beak Thing", SanjinFaction.Beast, SanjinKind.Unit, SanjinRow.Ranged, 6, agile: true);
        Add("beast", "cannibalgrandwizard", "Cannibal Grand Wizard", SanjinFaction.Beast, SanjinKind.Unit, SanjinRow.Siege, 5, SanjinAbility.Medic);
        Add("beast", "cannibalhunter", "Cannibal Hunter", SanjinFaction.Beast, SanjinKind.Unit, SanjinRow.Ranged, 4, SanjinAbility.Muster, "cannibal");

        // --- Neutral Heroes (neutral, 9 painted) ---
        Add("neutral", "madcatlon", "Mad Cat-Lon", SanjinFaction.Neutral, SanjinKind.Hero, SanjinRow.Siege, 15);
        Add("neutral", "burn", "Burn", SanjinFaction.Neutral, SanjinKind.Hero, SanjinRow.Siege, 8);
        Add("neutral", "mercenarycaptain", "Mercenary Captain", SanjinFaction.Neutral, SanjinKind.Hero, SanjinRow.Melee, 8);
        Add("neutral", "dustbanditboss", "Dust Boss", SanjinFaction.Neutral, SanjinKind.Hero, SanjinRow.Melee, 7);
        Add("neutral", "ruka", "Ruka", SanjinFaction.Neutral, SanjinKind.Hero, SanjinRow.Melee, 7, agile: true);
        Add("neutral", "skeletondrifter", "Skeleton Drifter", SanjinFaction.Neutral, SanjinKind.Hero, SanjinRow.Melee, 7);
        Add("neutral", "techhunter", "Tech Hunter", SanjinFaction.Neutral, SanjinKind.Hero, SanjinRow.Ranged, 7);
        Add("neutral", "hobbs", "Hobbs", SanjinFaction.Neutral, SanjinKind.Hero, SanjinRow.Ranged, 6, agile: true);
        Add("neutral", "beep", "Beep", SanjinFaction.Neutral, SanjinKind.Hero, SanjinRow.Melee, 2, SanjinAbility.Spy);

        // --- Classic Neutral Specials (7) ---
        Add("special", "weather_melee", "Sandblaster", SanjinFaction.Neutral, SanjinKind.Special, SanjinRow.Melee, 0, SanjinAbility.WeatherMelee);
        Add("special", "weather_ranged", "Dust Storm", SanjinFaction.Neutral, SanjinKind.Special, SanjinRow.Ranged, 0, SanjinAbility.WeatherRanged);
        Add("special", "weather_siege", "Acid Rain", SanjinFaction.Neutral, SanjinKind.Special, SanjinRow.Siege, 0, SanjinAbility.WeatherSiege);
        Add("special", "weather_clear", "Clear Skies", SanjinFaction.Neutral, SanjinKind.Special, SanjinRow.Melee, 0, SanjinAbility.ClearWeather);
        Add("special", "war_horn", "War Horn", SanjinFaction.Neutral, SanjinKind.Special, SanjinRow.Melee, 0, SanjinAbility.Horn);
        Add("special", "scorch", "Scorch", SanjinFaction.Neutral, SanjinKind.Special, SanjinRow.Melee, 0, SanjinAbility.Scorch);
        Add("special", "decoy", "Decoy", SanjinFaction.Neutral, SanjinKind.Special, SanjinRow.Melee, 0, SanjinAbility.Decoy);

        return [.. list];
    }
}

/// <summary>Balanced prebuilt starter decks (24-26 cards + default leader) for each of the 5 playable factions.</summary>
public static class SanjinDecks
{
    public static (int LeaderId, int[] Cards) Starter(SanjinFaction faction)
    {
        var deck = new List<int>(26);
        void Add(string fac, string file, int count = 1)
        {
            int id = SanjinCards.IdOf(fac, file);
            for (int i = 0; i < count; i++) deck.Add(id);
        }

        int leader;
        switch (faction)
        {
            case SanjinFaction.Shek:
                leader = SanjinCards.IdOf("shek", "esata");
                Add("shek", "chosen");
                Add("shek", "warrior", 3);
                Add("shek", "berserker", 3);
                Add("shek", "crossbow", 2);
                Add("shek", "scout", 2);
                Add("shek", "harpoon", 2);
                Add("shek", "legacy");
                Add("shek", "village");
                Add("neutral", "ruka");
                Add("neutral", "madcatlon");
                Add("neutral", "burn");
                Add("neutral", "beep");
                Add("special", "weather_ranged");
                Add("special", "weather_clear");
                Add("special", "decoy", 2);
                Add("special", "war_horn");
                break;

            case SanjinFaction.Holy:
                leader = SanjinCards.IdOf("holy", "holylordphoenix");
                Add("holy", "highpaladin");
                Add("holy", "paladinguardian", 3);
                Add("holy", "paladin", 3);
                Add("holy", "inquisitor", 2);
                Add("holy", "holysentinel", 3);
                Add("holy", "strayedpaladin", 2);
                Add("neutral", "mercenarycaptain");
                Add("neutral", "techhunter");
                Add("neutral", "hobbs");
                Add("neutral", "beep");
                Add("special", "weather_melee");
                Add("special", "weather_siege");
                Add("special", "weather_clear");
                Add("special", "war_horn", 2);
                Add("special", "scorch");
                Add("special", "decoy");
                break;

            case SanjinFaction.Uc:
                leader = SanjinCards.IdOf("uc", "emperortengu");
                Add("uc", "samuraiheavy");
                Add("uc", "samuraicaptain", 2);
                Add("uc", "samurai", 3);
                Add("uc", "noblecaptain", 2);
                Add("uc", "empirenoble", 2);
                Add("uc", "ninjaguard", 2);
                Add("uc", "slavehunter", 2);
                Add("uc", "manhunter", 2);
                Add("neutral", "mercenarycaptain");
                Add("neutral", "dustbanditboss");
                Add("neutral", "beep");
                Add("special", "weather_ranged");
                Add("special", "weather_clear");
                Add("special", "war_horn", 2);
                Add("special", "scorch");
                Add("special", "decoy", 2);
                break;

            case SanjinFaction.Flot:
                leader = SanjinCards.IdOf("flot", "moll");
                Add("flot", "antislaverjonin", 2);
                Add("flot", "antislaver", 3);
                Add("flot", "antislaverunarmed", 3);
                Add("flot", "flotsamninja", 3);
                Add("neutral", "burn");
                Add("neutral", "skeletondrifter");
                Add("neutral", "ruka");
                Add("neutral", "techhunter");
                Add("neutral", "hobbs");
                Add("neutral", "beep");
                Add("special", "weather_melee");
                Add("special", "weather_siege");
                Add("special", "weather_clear");
                Add("special", "war_horn", 2);
                Add("special", "scorch");
                Add("special", "decoy", 2);
                break;

            default: // Beast
                leader = SanjinCards.IdOf("beast", "fogprince");
                Add("beast", "leviathan");
                Add("beast", "megacrab");
                Add("beast", "fogman", 3);
                Add("beast", "bonedog", 3);
                Add("beast", "crab", 3);
                Add("beast", "gorillo", 2);
                Add("beast", "beakthing", 2);
                Add("beast", "cannibalgrandwizard", 2);
                Add("beast", "cannibalhunter", 2);
                Add("neutral", "dustbanditboss");
                Add("special", "weather_ranged");
                Add("special", "weather_siege");
                Add("special", "weather_clear");
                Add("special", "war_horn", 2);
                Add("special", "scorch");
                break;
        }
        return (leader, [.. deck]);
    }
}

/// <summary>One side of a Sanjin match (Player = 0, Enemy = 1).</summary>
public sealed class SanjinSide
{
    public SanjinFaction Faction;
    public int LeaderId;
    public bool LeaderUsed;
    public int Lives = 2;
    public bool Passed;
    public readonly List<int> Deck = [];
    public readonly List<int> Hand = [];
    public readonly List<int> Discard = [];
    public readonly List<int>[] Rows = [[], [], []];
    public readonly bool[] Horn = new bool[3];

    public void ClearBoardToDiscard(int keepRow = -1, int keepIdx = -1)
    {
        for (int r = 0; r < 3; r++)
        {
            int keptCard = -1;
            for (int i = 0; i < Rows[r].Count; i++)
            {
                if (r == keepRow && i == keepIdx) keptCard = Rows[r][i];
                else Discard.Add(Rows[r][i]);
            }
            Rows[r].Clear();
            if (keptCard >= 0) Rows[r].Add(keptCard);
            Horn[r] = false;
        }
    }
}

/// <summary>A full Sanjin (3-line card duel) match, deterministic for a given seed.</summary>
public sealed class SanjinMatch
{
    public const int SaveFormat = 1;
    public const int MaxMulligans = 2;

    public SanjinPhase Phase { get; private set; } = SanjinPhase.Idle;
    public SanjinResult Result { get; private set; } = SanjinResult.None;
    public long Stake { get; private set; }
    public int Round { get; private set; }
    public int Turn { get; private set; }           // 0 = player, 1 = enemy
    public int MulligansLeft { get; private set; }
    public readonly bool[] Weather = new bool[3];   // Melee, Ranged, Siege
    public readonly SanjinSide[] Sides = [new(), new()];
    public string LastLog { get; private set; } = "";

    ulong _rng;

    public SanjinSide Player => Sides[0];
    public SanjinSide Enemy => Sides[1];

    /// <summary>Starts a new match with starter decks for <paramref name="playerFaction"/> vs <paramref name="enemyFaction"/>.</summary>
    public bool Start(SanjinFaction playerFaction, SanjinFaction enemyFaction, long stake, ulong seed, bool? playerStarts = null)
    {
        if (playerFaction == SanjinFaction.Neutral || enemyFaction == SanjinFaction.Neutral || stake < 0) return false;
        var (pLeader, pDeck) = SanjinDecks.Starter(playerFaction);
        var (eLeader, eDeck) = SanjinDecks.Starter(enemyFaction);
        return StartCustom(playerFaction, pLeader, pDeck, enemyFaction, eLeader, eDeck, stake, seed, playerStarts);
    }

    /// <summary>Starts a match with explicit decks (used by tests and custom decks).</summary>
    public bool StartCustom(SanjinFaction playerFaction, int playerLeader, int[] playerDeck,
        SanjinFaction enemyFaction, int enemyLeader, int[] enemyDeck, long stake, ulong seed, bool? playerStarts = null)
    {
        if (stake < 0 || playerDeck.Length < 10 || enemyDeck.Length < 10) return false;
        if (!ValidLeader(playerLeader) || !ValidLeader(enemyLeader)) return false;
        foreach (int id in playerDeck) if (!ValidCard(id)) return false;
        foreach (int id in enemyDeck) if (!ValidCard(id)) return false;

        _rng = seed == 0 ? 0x9E3779B97F4A7C15UL : seed;
        Stake = stake;
        Round = 1;
        Result = SanjinResult.None;
        Array.Clear(Weather);
        LastLog = "";

        SetupSide(Sides[0], playerFaction, playerLeader, playerDeck);
        SetupSide(Sides[1], enemyFaction, enemyLeader, enemyDeck);

        // UC passive: 11-card opening hand; others: 10
        Draw(0, playerFaction == SanjinFaction.Uc ? 11 : 10);
        Draw(1, enemyFaction == SanjinFaction.Uc ? 11 : 10);

        // Who goes first: Flotsam passive lets player choose; otherwise coin flip (or explicit override)
        if (playerStarts is { } ps) Turn = ps ? 0 : 1;
        else if (playerFaction == SanjinFaction.Flot && enemyFaction != SanjinFaction.Flot) Turn = 0;
        else if (enemyFaction == SanjinFaction.Flot && playerFaction != SanjinFaction.Flot) Turn = 1;
        else Turn = (int)(NextU64() & 1);

        MulligansLeft = MaxMulligans;
        Phase = SanjinPhase.Mulligan;
        return true;
    }

    void SetupSide(SanjinSide s, SanjinFaction fac, int leader, int[] cards)
    {
        s.Faction = fac;
        s.LeaderId = leader;
        s.LeaderUsed = false;
        s.Lives = 2;
        s.Passed = false;
        s.Deck.Clear();
        s.Hand.Clear();
        s.Discard.Clear();
        for (int r = 0; r < 3; r++) { s.Rows[r].Clear(); s.Horn[r] = false; }
        s.Deck.AddRange(cards);
        Shuffle(s.Deck);
    }

    // ---------------------------------------------------------------------------------------------------------------- Mulligan

    /// <summary>Redraws one card from the player's opening hand (up to 2 times before Round 1).</summary>
    public bool Mulligan(int handIndex)
    {
        if (Phase != SanjinPhase.Mulligan || MulligansLeft <= 0) return false;
        if (handIndex < 0 || handIndex >= Player.Hand.Count || Player.Deck.Count == 0) return false;
        int oldCard = Player.Hand[handIndex];
        int pick = NextInt(Player.Deck.Count);
        Player.Hand[handIndex] = Player.Deck[pick];
        Player.Deck[pick] = oldCard;
        Shuffle(Player.Deck);
        MulligansLeft--;
        if (MulligansLeft == 0) Phase = SanjinPhase.Play;
        return true;
    }

    public bool FinishMulligan()
    {
        if (Phase != SanjinPhase.Mulligan) return false;
        MulligansLeft = 0;
        Phase = SanjinPhase.Play;
        return true;
    }

    // ---------------------------------------------------------------------------------------------------------------- Scoring

    /// <summary>Live strength of one card on <paramref name="sideIndex"/>'s <paramref name="row"/>.</summary>
    public int CardStrength(int sideIndex, SanjinRow row, int cardIndex)
    {
        var s = Sides[sideIndex];
        int r = (int)row;
        var list = s.Rows[r];
        if (cardIndex < 0 || cardIndex >= list.Count) return 0;
        var c = SanjinCards.ById(list[cardIndex]);
        if (c.IsDecoy || c.IsSpecial) return 0;
        if (c.IsHero) return c.BaseStrength;

        int val = Weather[r] ? 1 : c.BaseStrength;

        // Tight Bond: multiply by number of non-hero cards with same Group on this row
        if (c.Ability == SanjinAbility.Bond && c.Group.Length > 0)
        {
            int copies = 0;
            foreach (int otherId in list)
            {
                var o = SanjinCards.ById(otherId);
                if (!o.IsHero && o.Ability == SanjinAbility.Bond && o.Group == c.Group) copies++;
            }
            if (copies > 1) val *= copies;
        }

        // Morale Boost: +1 for each OTHER non-hero Morale unit on this row
        int morale = 0;
        for (int i = 0; i < list.Count; i++)
        {
            if (i == cardIndex) continue;
            var o = SanjinCards.ById(list[i]);
            if (!o.IsHero && o.Ability == SanjinAbility.Morale) morale++;
        }
        val += morale;

        // War Horn / Leader Horn: x2 to all non-hero units on this row
        if (s.Horn[r]) val *= 2;
        return val;
    }

    public int RowStrength(int sideIndex, SanjinRow row)
    {
        var list = Sides[sideIndex].Rows[(int)row];
        int sum = 0;
        for (int i = 0; i < list.Count; i++) sum += CardStrength(sideIndex, row, i);
        return sum;
    }

    public int TotalStrength(int sideIndex) =>
        RowStrength(sideIndex, SanjinRow.Melee) + RowStrength(sideIndex, SanjinRow.Ranged) + RowStrength(sideIndex, SanjinRow.Siege);

    // ---------------------------------------------------------------------------------------------------------------- Play

    /// <summary>Plays a card from the active side's hand. Optional targets for Horn (<paramref name="targetRow"/>),
    /// Decoy (<paramref name="targetRow"/> + <paramref name="targetIndex"/>), or Medic (<paramref name="targetIndex"/> in discard).</summary>
    public bool PlayCard(int handIndex, SanjinRow? targetRow = null, int targetIndex = -1)
    {
        if (Phase != SanjinPhase.Play) return false;
        int actor = Turn;
        var s = Sides[actor];
        if (s.Passed || handIndex < 0 || handIndex >= s.Hand.Count) return false;

        int cardId = s.Hand[handIndex];
        var card = SanjinCards.ById(cardId);

        // Validate targeted specials before mutating state
        if (card.Ability == SanjinAbility.Decoy)
        {
            if (targetRow is not { } tr || !IsValidDecoyTarget(actor, tr, targetIndex)) return false;
        }
        else if (card.Ability == SanjinAbility.Horn)
        {
            if (targetRow is not { } tr || s.Horn[(int)tr]) return false;
        }

        s.Hand.RemoveAt(handIndex);
        ResolveCard(actor, cardId, targetRow, targetIndex, depth: 0);
        LastLog = $"{(actor == 0 ? "You" : "Foe")} played {card.Name}.";
        AfterAction(actor);
        return true;
    }

    /// <summary>Triggers the active side's once-per-match Leader ability.</summary>
    public bool UseLeader()
    {
        if (Phase != SanjinPhase.Play) return false;
        int actor = Turn;
        var s = Sides[actor];
        if (s.Passed || s.LeaderUsed) return false;
        var leader = SanjinCards.ById(s.LeaderId);
        if (leader.Power == LeaderPower.None) return false;

        // Don't waste a Horn leader on a row that already has a Horn
        if (leader.Power == LeaderPower.HornMelee && s.Horn[(int)SanjinRow.Melee]) return false;
        if (leader.Power == LeaderPower.HornRanged && s.Horn[(int)SanjinRow.Ranged]) return false;
        if (leader.Power == LeaderPower.HornSiege && s.Horn[(int)SanjinRow.Siege]) return false;

        s.LeaderUsed = true;
        int foe = 1 - actor;
        switch (leader.Power)
        {
            case LeaderPower.HornMelee: s.Horn[(int)SanjinRow.Melee] = true; break;
            case LeaderPower.HornRanged: s.Horn[(int)SanjinRow.Ranged] = true; break;
            case LeaderPower.HornSiege: s.Horn[(int)SanjinRow.Siege] = true; break;
            case LeaderPower.ClearWeather: Array.Clear(Weather); break;
            case LeaderPower.WeatherMelee: Weather[(int)SanjinRow.Melee] = true; break;
            case LeaderPower.WeatherRanged: Weather[(int)SanjinRow.Ranged] = true; break;
            case LeaderPower.WeatherSiege: Weather[(int)SanjinRow.Siege] = true; break;
            case LeaderPower.DrawCard: Draw(actor, 1); break;
            case LeaderPower.ScorchRanged: ScorchEnemyRow(foe, SanjinRow.Ranged, minRowSum: 10); break;
            case LeaderPower.ScorchMelee: ScorchEnemyRow(foe, SanjinRow.Melee, minRowSum: 10); break;
        }
        LastLog = $"{(actor == 0 ? "You" : "Foe")} used {leader.Name}.";
        AfterAction(actor);
        return true;
    }

    /// <summary>Active side passes the current round.</summary>
    public bool Pass()
    {
        if (Phase != SanjinPhase.Play) return false;
        int actor = Turn;
        var s = Sides[actor];
        if (s.Passed) return false;
        s.Passed = true;
        LastLog = $"{(actor == 0 ? "You" : "Foe")} passed.";
        AfterAction(actor);
        return true;
    }

    /// <summary>Advances from <see cref="SanjinPhase.RoundEnd"/> to the next round.</summary>
    public bool NextRound()
    {
        if (Phase != SanjinPhase.RoundEnd) return false;
        Round++;
        Array.Clear(Weather);

        for (int i = 0; i < 2; i++)
        {
            int keepRow = -1, keepIdx = -1;
            // Beasts & Fogmen passive: keep 1 random non-hero unit on the board
            if (Sides[i].Faction == SanjinFaction.Beast)
            {
                var candidates = new List<(int r, int idx)>();
                for (int r = 0; r < 3; r++)
                    for (int k = 0; k < Sides[i].Rows[r].Count; k++)
                    {
                        var c = SanjinCards.ById(Sides[i].Rows[r][k]);
                        if (c.Kind == SanjinKind.Unit) candidates.Add((r, k));
                    }
                if (candidates.Count > 0) (keepRow, keepIdx) = candidates[NextInt(candidates.Count)];
            }
            Sides[i].ClearBoardToDiscard(keepRow, keepIdx);
            Sides[i].Passed = false;
        }

        // If a side has 0 cards AND cannot use leader, they auto-pass on their turn
        Phase = SanjinPhase.Play;
        CheckAutoPass();
        return true;
    }

    void ResolveCard(int actor, int cardId, SanjinRow? targetRow, int targetIndex, int depth)
    {
        var s = Sides[actor];
        int foe = 1 - actor;
        var c = SanjinCards.ById(cardId);

        if (c.IsSpecial)
        {
            switch (c.Ability)
            {
                case SanjinAbility.WeatherMelee: Weather[(int)SanjinRow.Melee] = true; s.Discard.Add(cardId); break;
                case SanjinAbility.WeatherRanged: Weather[(int)SanjinRow.Ranged] = true; s.Discard.Add(cardId); break;
                case SanjinAbility.WeatherSiege: Weather[(int)SanjinRow.Siege] = true; s.Discard.Add(cardId); break;
                case SanjinAbility.ClearWeather: Array.Clear(Weather); s.Discard.Add(cardId); break;
                case SanjinAbility.Horn: s.Horn[(int)targetRow!.Value] = true; s.Discard.Add(cardId); break;
                case SanjinAbility.Scorch: ScorchBoard(); s.Discard.Add(cardId); break;
                case SanjinAbility.Decoy:
                {
                    int r = (int)targetRow!.Value;
                    int swapped = s.Rows[r][targetIndex];
                    s.Rows[r][targetIndex] = cardId;
                    s.Hand.Add(swapped);
                    break;
                }
            }
            return;
        }

        // Unit or Hero
        var destRow = c.Agile && targetRow is SanjinRow.Melee or SanjinRow.Ranged ? targetRow.Value : c.Row;
        if (c.Ability == SanjinAbility.Spy)
        {
            Sides[foe].Rows[(int)destRow].Add(cardId);
            Draw(actor, 2);
            return;
        }

        s.Rows[(int)destRow].Add(cardId);

        if (c.Ability == SanjinAbility.Muster && c.Group.Length > 0 && depth < 4)
        {
            // Pull matching group from hand first, then deck
            for (int i = s.Hand.Count - 1; i >= 0; i--)
            {
                var other = SanjinCards.ById(s.Hand[i]);
                if (other.Ability == SanjinAbility.Muster && other.Group == c.Group)
                {
                    int id = s.Hand[i];
                    s.Hand.RemoveAt(i);
                    s.Rows[(int)other.Row].Add(id);
                }
            }
            for (int i = s.Deck.Count - 1; i >= 0; i--)
            {
                var other = SanjinCards.ById(s.Deck[i]);
                if (other.Ability == SanjinAbility.Muster && other.Group == c.Group)
                {
                    int id = s.Deck[i];
                    s.Deck.RemoveAt(i);
                    s.Rows[(int)other.Row].Add(id);
                }
            }
        }
        else if (c.Ability == SanjinAbility.Medic && depth < 6)
        {
            int pick = targetIndex;
            if (!IsValidMedicTarget(actor, pick)) pick = BestMedicTarget(actor);
            if (pick >= 0)
            {
                int revived = s.Discard[pick];
                s.Discard.RemoveAt(pick);
                ResolveCard(actor, revived, targetRow: null, targetIndex: -1, depth: depth + 1);
            }
        }
    }

    void ScorchBoard()
    {
        int maxStr = 0;
        for (int side = 0; side < 2; side++)
            for (int r = 0; r < 3; r++)
                for (int i = 0; i < Sides[side].Rows[r].Count; i++)
                {
                    var c = SanjinCards.ById(Sides[side].Rows[r][i]);
                    if (c.Kind != SanjinKind.Unit) continue;
                    int st = CardStrength(side, (SanjinRow)r, i);
                    if (st > maxStr) maxStr = st;
                }
        if (maxStr <= 0) return;

        for (int side = 0; side < 2; side++)
            for (int r = 0; r < 3; r++)
            {
                var row = Sides[side].Rows[r];
                var toRemove = new List<int>();
                for (int i = 0; i < row.Count; i++)
                {
                    var c = SanjinCards.ById(row[i]);
                    if (c.Kind == SanjinKind.Unit && CardStrength(side, (SanjinRow)r, i) == maxStr)
                        toRemove.Add(i);
                }
                for (int k = toRemove.Count - 1; k >= 0; k--)
                {
                    int idx = toRemove[k];
                    Sides[side].Discard.Add(row[idx]);
                    row.RemoveAt(idx);
                }
            }
    }

    void ScorchEnemyRow(int foe, SanjinRow row, int minRowSum)
    {
        if (RowStrength(foe, row) < minRowSum) return;
        var list = Sides[foe].Rows[(int)row];
        int maxStr = 0;
        for (int i = 0; i < list.Count; i++)
        {
            var c = SanjinCards.ById(list[i]);
            if (c.Kind != SanjinKind.Unit) continue;
            int st = CardStrength(foe, row, i);
            if (st > maxStr) maxStr = st;
        }
        if (maxStr <= 0) return;
        var toRemove = new List<int>();
        for (int i = 0; i < list.Count; i++)
            if (SanjinCards.ById(list[i]).Kind == SanjinKind.Unit && CardStrength(foe, row, i) == maxStr)
                toRemove.Add(i);
        for (int k = toRemove.Count - 1; k >= 0; k--)
        {
            int idx = toRemove[k];
            Sides[foe].Discard.Add(list[idx]);
            list.RemoveAt(idx);
        }
    }

    void AfterAction(int actor)
    {
        // Auto-pass actor if they have no cards left and no leader left
        if (!Sides[actor].Passed && !HasAnyAction(actor)) Sides[actor].Passed = true;

        if (Sides[0].Passed && Sides[1].Passed)
        {
            SettleRound();
            return;
        }

        int other = 1 - actor;
        if (!Sides[other].Passed) Turn = other;
        CheckAutoPass();
    }

    void CheckAutoPass()
    {
        if (Phase != SanjinPhase.Play) return;
        for (int guard = 0; guard < 3; guard++)
        {
            if (Sides[0].Passed && Sides[1].Passed) { SettleRound(); return; }
            if (!Sides[Turn].Passed && !HasAnyAction(Turn))
            {
                Sides[Turn].Passed = true;
                if (Sides[0].Passed && Sides[1].Passed) { SettleRound(); return; }
                Turn = 1 - Turn;
            }
            else break;
        }
    }

    void SettleRound()
    {
        int p = TotalStrength(0), e = TotalStrength(1);
        int winner; // 0 = player, 1 = enemy, -1 = tie
        if (p > e) winner = 0;
        else if (e > p) winner = 1;
        else if (Player.Faction == SanjinFaction.Holy && Enemy.Faction != SanjinFaction.Holy) winner = 0;
        else if (Enemy.Faction == SanjinFaction.Holy && Player.Faction != SanjinFaction.Holy) winner = 1;
        else winner = -1;

        if (winner == 0)
        {
            Enemy.Lives = Math.Max(0, Enemy.Lives - 1);
            if (Player.Faction == SanjinFaction.Shek) Draw(0, 1);
            Turn = 0; // round winner leads next round
            LastLog = $"You won Round {Round} ({p} to {e}).";
        }
        else if (winner == 1)
        {
            Player.Lives = Math.Max(0, Player.Lives - 1);
            if (Enemy.Faction == SanjinFaction.Shek) Draw(1, 1);
            Turn = 1;
            LastLog = $"Foe won Round {Round} ({e} to {p}).";
        }
        else
        {
            Player.Lives = Math.Max(0, Player.Lives - 1);
            Enemy.Lives = Math.Max(0, Enemy.Lives - 1);
            LastLog = $"Round {Round} tied ({p} to {e}).";
        }

        if (Player.Lives <= 0 && Enemy.Lives <= 0) { Result = SanjinResult.Draw; Phase = SanjinPhase.MatchOver; }
        else if (Enemy.Lives <= 0) { Result = SanjinResult.PlayerWon; Phase = SanjinPhase.MatchOver; }
        else if (Player.Lives <= 0) { Result = SanjinResult.EnemyWon; Phase = SanjinPhase.MatchOver; }
        else Phase = SanjinPhase.RoundEnd;
    }

    public bool HasAnyAction(int side)
    {
        var s = Sides[side];
        if (!s.LeaderUsed)
        {
            var p = SanjinCards.ById(s.LeaderId).Power;
            bool ok = p switch
            {
                LeaderPower.HornMelee => !s.Horn[(int)SanjinRow.Melee],
                LeaderPower.HornRanged => !s.Horn[(int)SanjinRow.Ranged],
                LeaderPower.HornSiege => !s.Horn[(int)SanjinRow.Siege],
                LeaderPower.None => false,
                _ => true,
            };
            if (ok) return true;
        }
        for (int i = 0; i < s.Hand.Count; i++)
            if (CanPlayCard(side, i)) return true;
        return false;
    }

    public bool CanPlayCard(int side, int handIndex)
    {
        var s = Sides[side];
        if (handIndex < 0 || handIndex >= s.Hand.Count) return false;
        var c = SanjinCards.ById(s.Hand[handIndex]);
        if (c.Ability == SanjinAbility.Decoy) return AnyDecoyTarget(side);
        if (c.Ability == SanjinAbility.Horn) return !s.Horn[0] || !s.Horn[1] || !s.Horn[2];
        return true;
    }

    public bool AnyDecoyTarget(int side)
    {
        for (int r = 0; r < 3; r++)
            for (int i = 0; i < Sides[side].Rows[r].Count; i++)
                if (IsValidDecoyTarget(side, (SanjinRow)r, i)) return true;
        return false;
    }

    public bool IsValidDecoyTarget(int side, SanjinRow row, int idx)
    {
        var list = Sides[side].Rows[(int)row];
        return idx >= 0 && idx < list.Count && SanjinCards.ById(list[idx]).Kind == SanjinKind.Unit;
    }

    public bool IsValidMedicTarget(int side, int idx)
    {
        var disc = Sides[side].Discard;
        return idx >= 0 && idx < disc.Count && SanjinCards.ById(disc[idx]).Kind == SanjinKind.Unit;
    }

    public int BestMedicTarget(int side)
    {
        var disc = Sides[side].Discard;
        int best = -1, bestStr = -1;
        for (int i = 0; i < disc.Count; i++)
        {
            var c = SanjinCards.ById(disc[i]);
            if (c.Kind == SanjinKind.Unit && c.BaseStrength > bestStr) { bestStr = c.BaseStrength; best = i; }
        }
        return best;
    }

    // ---------------------------------------------------------------------------------------------------------------- AI

    /// <summary>Executes one legal move for the enemy (side 1) when it is the enemy's turn.</summary>
    public bool AiStep()
    {
        if (Phase != SanjinPhase.Play || Turn != 1) return false;
        var ai = Enemy;
        var pl = Player;
        int myScore = TotalStrength(1), foeScore = TotalStrength(0);

        // 1. If player already passed and we are ahead (or tied as Holy), pass immediately to save cards
        if (pl.Passed)
        {
            bool ahead = myScore > foeScore || (myScore == foeScore && ai.Faction == SanjinFaction.Holy && pl.Faction != SanjinFaction.Holy);
            if (ahead) return Pass();
        }

        // 2. If we have 2 lives, player has NOT passed, and we are way behind (>22 pts) in Round 1, pass to save cards
        if (!pl.Passed && Round == 1 && ai.Lives == 2 && foeScore - myScore >= 24 && ai.Hand.Count <= pl.Hand.Count + 1)
            return Pass();

        // 3. Play Spies first (always strong for card advantage)
        for (int i = 0; i < ai.Hand.Count; i++)
            if (SanjinCards.ById(ai.Hand[i]).Ability == SanjinAbility.Spy && ai.Deck.Count > 0)
                return PlayCard(i);

        // 4. If we're behind and have a strong Scorch opportunity (only hits foe's max unit, not ours)
        for (int i = 0; i < ai.Hand.Count; i++)
        {
            if (SanjinCards.ById(ai.Hand[i]).Ability == SanjinAbility.Scorch && ScorchFavors(1))
                return PlayCard(i);
        }

        // 5. Pick the best playable card (prioritize Muster, Bond, Medic with discard, Weather that hurts foe more, Horn on strong row, then units)
        int bestIdx = -1, bestVal = int.MinValue;
        SanjinRow? bestRow = null;
        int bestTarget = -1;

        for (int i = 0; i < ai.Hand.Count; i++)
        {
            if (!CanPlayCard(1, i)) continue;
            var c = SanjinCards.ById(ai.Hand[i]);
            int val = c.BaseStrength;
            SanjinRow? tr = null;
            int ti = -1;

            if (c.Agile)
            {
                // Pick whichever of Melee or Ranged scores higher (avoid active weather, prefer horned row)
                int ScoreRow(SanjinRow r)
                {
                    int b = c.IsHero ? c.BaseStrength : (Weather[(int)r] ? 1 : c.BaseStrength);
                    if (!c.IsHero && ai.Horn[(int)r]) b *= 2;
                    return b;
                }
                tr = ScoreRow(SanjinRow.Ranged) > ScoreRow(SanjinRow.Melee) ? SanjinRow.Ranged : SanjinRow.Melee;
            }

            if (c.IsHero) val += 2;
            else if (c.Ability == SanjinAbility.Muster) val += 8;
            else if (c.Ability == SanjinAbility.Bond) val += 5;
            else if (c.Ability == SanjinAbility.Medic) { ti = BestMedicTarget(1); val += ti >= 0 ? SanjinCards.ById(ai.Discard[ti]).BaseStrength + 3 : -2; }
            else if (c.Ability == SanjinAbility.Horn)
            {
                int bestGain = 0;
                for (int r = 0; r < 3; r++)
                    if (!ai.Horn[r])
                    {
                        int gain = NonHeroRowStrength(1, (SanjinRow)r);
                        if (gain > bestGain) { bestGain = gain; tr = (SanjinRow)r; }
                    }
                if (tr is null) continue;
                val = bestGain - 1;
            }
            else if (c.Ability is SanjinAbility.WeatherMelee or SanjinAbility.WeatherRanged or SanjinAbility.WeatherSiege)
            {
                var wr = c.Ability == SanjinAbility.WeatherMelee ? SanjinRow.Melee : c.Ability == SanjinAbility.WeatherRanged ? SanjinRow.Ranged : SanjinRow.Siege;
                if (Weather[(int)wr]) val = -10;
                else val = NonHeroRowStrength(0, wr) - NonHeroRowStrength(1, wr) - 2;
            }
            else if (c.Ability == SanjinAbility.ClearWeather)
            {
                int myLoss = 0, foeLoss = 0;
                for (int r = 0; r < 3; r++)
                    if (Weather[r]) { myLoss += WeatherLoss(1, (SanjinRow)r); foeLoss += WeatherLoss(0, (SanjinRow)r); }
                val = myLoss - foeLoss - 2;
            }
            else if (c.Ability == SanjinAbility.Decoy)
            {
                // Bounce a spy or medic if we have one on our board, else lowest unit only if desperate
                val = -5;
                for (int r = 0; r < 3; r++)
                    for (int k = 0; k < ai.Rows[r].Count; k++)
                    {
                        var bc = SanjinCards.ById(ai.Rows[r][k]);
                        if (bc.Kind != SanjinKind.Unit) continue;
                        int score = bc.Ability is SanjinAbility.Spy or SanjinAbility.Medic ? 12 : -4;
                        if (score > val) { val = score; tr = (SanjinRow)r; ti = k; }
                    }
                if (tr is null) continue;
            }
            else if (c.Ability == SanjinAbility.Scorch)
            {
                val = ScorchFavors(1) ? 10 : -20;
            }

            if (val > bestVal) { bestVal = val; bestIdx = i; bestRow = tr; bestTarget = ti; }
        }

        // If player passed and our best card still won't help or we have no good move and 2 lives, pass
        if (bestIdx >= 0 && bestVal >= 0) return PlayCard(bestIdx, bestRow, bestTarget);
        if (!ai.LeaderUsed && UseLeader()) return true;
        if (bestIdx >= 0 && (ai.Lives == 1 || pl.Passed)) return PlayCard(bestIdx, bestRow, bestTarget);
        return Pass();
    }

    int NonHeroRowStrength(int side, SanjinRow row)
    {
        var list = Sides[side].Rows[(int)row];
        int sum = 0;
        for (int i = 0; i < list.Count; i++)
            if (SanjinCards.ById(list[i]).Kind == SanjinKind.Unit) sum += CardStrength(side, row, i);
        return sum;
    }

    int WeatherLoss(int side, SanjinRow row)
    {
        var list = Sides[side].Rows[(int)row];
        int loss = 0;
        for (int i = 0; i < list.Count; i++)
        {
            var c = SanjinCards.ById(list[i]);
            if (c.Kind == SanjinKind.Unit && c.BaseStrength > 1) loss += c.BaseStrength - 1;
        }
        return loss;
    }

    bool ScorchFavors(int side)
    {
        int myMax = 0, foeMax = 0;
        for (int s = 0; s < 2; s++)
            for (int r = 0; r < 3; r++)
                for (int i = 0; i < Sides[s].Rows[r].Count; i++)
                {
                    if (SanjinCards.ById(Sides[s].Rows[r][i]).Kind != SanjinKind.Unit) continue;
                    int st = CardStrength(s, (SanjinRow)r, i);
                    if (s == side && st > myMax) myMax = st;
                    if (s != side && st > foeMax) foeMax = st;
                }
        return foeMax >= 6 && foeMax > myMax;
    }

    // ---------------------------------------------------------------------------------------------------------------- Save / Load

    public long[] Save()
    {
        var a = new List<long>(128)
        {
            SaveFormat, (long)Phase, (long)Result, Stake, Round, Turn, MulligansLeft,
            unchecked((long)_rng),
            Weather[0] ? 1 : 0, Weather[1] ? 1 : 0, Weather[2] ? 1 : 0,
        };
        foreach (var s in Sides)
        {
            a.Add((long)s.Faction);
            a.Add(s.LeaderId);
            a.Add(s.LeaderUsed ? 1 : 0);
            a.Add(s.Lives);
            a.Add(s.Passed ? 1 : 0);
            a.Add(s.Horn[0] ? 1 : 0);
            a.Add(s.Horn[1] ? 1 : 0);
            a.Add(s.Horn[2] ? 1 : 0);
            WriteList(a, s.Deck);
            WriteList(a, s.Hand);
            WriteList(a, s.Discard);
            for (int r = 0; r < 3; r++) WriteList(a, s.Rows[r]);
        }
        return [.. a];
    }

    public bool Load(long[]? a)
    {
        if (a is null || a.Length < 11 || a[0] != SaveFormat) { ResetIdle(); return false; }
        int at = 1;
        long phase = a[at++], result = a[at++], stake = a[at++], round = a[at++], turn = a[at++], mull = a[at++];
        ulong rng = unchecked((ulong)a[at++]);
        long w0 = a[at++], w1 = a[at++], w2 = a[at++];

        if (phase is < 0 or > 4 || result is < 0 or > 3 || stake < 0 || round is < 0 or > 20 || turn is < 0 or > 1 || mull is < 0 or > MaxMulligans)
        { ResetIdle(); return false; }
        if ((w0 | w1 | w2) is < 0 or > 1) { ResetIdle(); return false; }

        var parsed = new SanjinSide[2];
        for (int i = 0; i < 2; i++)
        {
            if (at + 8 > a.Length) { ResetIdle(); return false; }
            var s = new SanjinSide();
            long fac = a[at++], leader = a[at++], lUsed = a[at++], lives = a[at++], passed = a[at++];
            long h0 = a[at++], h1 = a[at++], h2 = a[at++];
            if (fac is < 0 or > 5 || (phase != 0 && !ValidLeader((int)leader)) || lUsed is < 0 or > 1 || lives is < 0 or > 2 || passed is < 0 or > 1
                || (h0 | h1 | h2) is < 0 or > 1)
            { ResetIdle(); return false; }

            s.Faction = (SanjinFaction)fac;
            s.LeaderId = (int)leader;
            s.LeaderUsed = lUsed != 0;
            s.Lives = (int)lives;
            s.Passed = passed != 0;
            s.Horn[0] = h0 != 0; s.Horn[1] = h1 != 0; s.Horn[2] = h2 != 0;

            if (!ReadList(a, ref at, s.Deck) || !ReadList(a, ref at, s.Hand) || !ReadList(a, ref at, s.Discard)) { ResetIdle(); return false; }
            for (int r = 0; r < 3; r++)
                if (!ReadList(a, ref at, s.Rows[r])) { ResetIdle(); return false; }
            parsed[i] = s;
        }
        if (at != a.Length) { ResetIdle(); return false; }

        Phase = (SanjinPhase)phase;
        Result = (SanjinResult)result;
        Stake = stake;
        Round = (int)round;
        Turn = (int)turn;
        MulligansLeft = (int)mull;
        _rng = rng;
        Weather[0] = w0 != 0; Weather[1] = w1 != 0; Weather[2] = w2 != 0;
        Sides[0] = parsed[0];
        Sides[1] = parsed[1];
        LastLog = "";
        return true;
    }

    void ResetIdle()
    {
        Phase = SanjinPhase.Idle;
        Result = SanjinResult.None;
        Stake = 0;
        Round = 0;
        Turn = 0;
        MulligansLeft = 0;
        Array.Clear(Weather);
        Sides[0] = new();
        Sides[1] = new();
        LastLog = "";
    }

    static void WriteList(List<long> a, List<int> list)
    {
        a.Add(list.Count);
        foreach (int id in list) a.Add(id);
    }

    static bool ReadList(long[] a, ref int at, List<int> dst)
    {
        if (at >= a.Length) return false;
        long n = a[at++];
        if (n < 0 || n > 64 || at + n > a.Length) return false;
        for (int i = 0; i < n; i++)
        {
            long id = a[at++];
            if (id < 0 || id >= SanjinCards.All.Length) return false;
            dst.Add((int)id);
        }
        return true;
    }

    // ---------------------------------------------------------------------------------------------------------------- RNG & helpers

    void Draw(int side, int count)
    {
        var s = Sides[side];
        for (int i = 0; i < count && s.Deck.Count > 0; i++)
        {
            int last = s.Deck.Count - 1;
            s.Hand.Add(s.Deck[last]);
            s.Deck.RemoveAt(last);
        }
    }

    void Shuffle(List<int> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = NextInt(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    ulong NextU64()
    {
        ulong z = _rng += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    int NextInt(int maxExclusive) => (int)(NextU64() % (ulong)maxExclusive);
    static bool ValidCard(int id) => id >= 0 && id < SanjinCards.All.Length && SanjinCards.ById(id).Kind != SanjinKind.Leader;
    static bool ValidLeader(int id) => id >= 0 && id < SanjinCards.All.Length && SanjinCards.ById(id).Kind == SanjinKind.Leader;
}

/// <summary>The player's Sanjin Card Pouch (x/59 collectible painted cards + custom deck toggles, saved in the mod's sidecar).
/// Keeps every card out of Kenshi's inventory grid while giving a real collection journey from starter deck to 59/59.</summary>
public sealed class SanjinPouch
{
    public const int SaveFormat = 2;   // v2: adds 5 per-faction selected leader ids (v1 still loads)
    public const long PackPrice = 150;
    public const int MaxCopiesUnit = 3;
    public const int MaxCopiesUnique = 1;

    readonly int[] _owned = new int[SanjinCards.All.Length];
    readonly bool[] _excluded = new bool[SanjinCards.All.Length]; // true = owned but benched from custom deck
    readonly int[] _selectedLeader = [-1, -1, -1, -1, -1];        // per playable faction (0..4); -1 = default

    public SanjinPouch() => SeedStarter();

    /// <summary>Seeds a fresh pouch with the Shek Kingdom starter set so a new save can play immediately.</summary>
    public void SeedStarter()
    {
        Array.Clear(_owned);
        Array.Clear(_excluded);
        Array.Fill(_selectedLeader, -1);
        var (leader, cards) = SanjinDecks.Starter(SanjinFaction.Shek);
        Add(leader);
        foreach (int id in cards) Add(id);
        // Basic neutral specials are always available in the pouch (up to 2 of each)
        foreach (var c in SanjinCards.All)
            if (c.FacKey == "special") _owned[c.Id] = Math.Max(_owned[c.Id], 2);
    }

    public static int MaxCopiesOf(int cardId)
    {
        var c = SanjinCards.ById(cardId);
        if (c.FacKey == "special") return 3;
        return c.Kind == SanjinKind.Unit ? MaxCopiesUnit : MaxCopiesUnique;
    }

    public int OwnedCount(int cardId) => cardId >= 0 && cardId < _owned.Length ? _owned[cardId] : 0;
    public bool IsExcluded(int cardId) => cardId >= 0 && cardId < _excluded.Length && _excluded[cardId];

    /// <summary>Unique collectible painted cards owned (0..59).</summary>
    public int UniqueCollected
    {
        get
        {
            int n = 0;
            foreach (var c in SanjinCards.All)
                if (c.FacKey != "special" && _owned[c.Id] > 0) n++;
            return n;
        }
    }

    /// <summary>Total collectible painted cards in the game (59).</summary>
    public int TotalCollectible => SanjinCards.CollectibleCount;

    /// <summary>Adds one copy of <paramref name="cardId"/> up to its copy cap. Returns true if the count increased.</summary>
    public bool Add(int cardId)
    {
        if (cardId < 0 || cardId >= _owned.Length) return false;
        int cap = MaxCopiesOf(cardId);
        if (_owned[cardId] >= cap) return false;
        _owned[cardId]++;
        return true;
    }

    /// <summary>Toggles whether an owned card is included in your custom deck or benched.</summary>
    public bool ToggleDeck(int cardId)
    {
        if (cardId < 0 || cardId >= _owned.Length || _owned[cardId] <= 0) return false;
        _excluded[cardId] = !_excluded[cardId];
        return true;
    }

    /// <summary>Awards 1 unowned collectible card (preferring <paramref name="preferredFaction"/>, then Neutral, then any unowned;
    /// if all 59 are owned, awards an extra unit copy if below cap). Returns the awarded card id, or -1 if completely maxed.</summary>
    public int AwardCard(SanjinFaction preferredFaction, Func<int, int> nextInt)
    {
        int PickFrom(Func<SanjinCard, bool> pred)
        {
            var pool = new List<int>();
            foreach (var c in SanjinCards.All)
                if (c.FacKey != "special" && pred(c)) pool.Add(c.Id);
            return pool.Count > 0 ? pool[nextInt(pool.Count)] : -1;
        }

        int pick = PickFrom(c => c.Faction == preferredFaction && _owned[c.Id] == 0);
        if (pick < 0) pick = PickFrom(c => c.Faction == SanjinFaction.Neutral && _owned[c.Id] == 0);
        if (pick < 0) pick = PickFrom(c => _owned[c.Id] == 0);
        if (pick < 0) pick = PickFrom(c => _owned[c.Id] < MaxCopiesOf(c.Id));
        if (pick >= 0) Add(pick);
        return pick;
    }

    /// <summary>Opens a 2-card booster pack (at least 1 unowned collectible card while any remain). Returns awarded card ids.</summary>
    public int[] OpenPack(SanjinFaction preferredFaction, Func<int, int> nextInt)
    {
        var got = new List<int>(2);
        int a = AwardCard(preferredFaction, nextInt);
        if (a >= 0) got.Add(a);
        // Second card: any collectible card below its copy cap
        var pool = new List<int>();
        foreach (var c in SanjinCards.All)
            if (c.FacKey != "special" && _owned[c.Id] < MaxCopiesOf(c.Id)) pool.Add(c.Id);
        if (pool.Count > 0)
        {
            int b = pool[nextInt(pool.Count)];
            if (Add(b)) got.Add(b);
        }
        return [.. got];
    }

    /// <summary>All leaders of <paramref name="faction"/> currently owned in this pouch.</summary>
    public List<int> OwnedLeaders(SanjinFaction faction)
    {
        var list = new List<int>(4);
        if (faction == SanjinFaction.Neutral) return list;
        foreach (var c in SanjinCards.All)
            if (c.Kind == SanjinKind.Leader && c.Faction == faction && _owned[c.Id] > 0) list.Add(c.Id);
        return list;
    }

    /// <summary>Active leader for <paramref name="faction"/>: the player's chosen owned leader, or first owned, or faction starter leader.</summary>
    public int SelectedLeader(SanjinFaction faction)
    {
        if (faction == SanjinFaction.Neutral) return SanjinDecks.Starter(SanjinFaction.Shek).LeaderId;
        int fi = (int)faction;
        int chosen = _selectedLeader[fi];
        if (chosen >= 0 && chosen < _owned.Length && _owned[chosen] > 0 && SanjinCards.ById(chosen).Kind == SanjinKind.Leader && SanjinCards.ById(chosen).Faction == faction)
            return chosen;
        var owned = OwnedLeaders(faction);
        if (owned.Count > 0) return owned[0];
        return SanjinDecks.Starter(faction).LeaderId;
    }

    /// <summary>Equips an owned leader card for its faction.</summary>
    public bool SetLeader(int leaderCardId)
    {
        if (leaderCardId < 0 || leaderCardId >= _owned.Length || _owned[leaderCardId] <= 0) return false;
        var c = SanjinCards.ById(leaderCardId);
        if (c.Kind != SanjinKind.Leader || c.Faction == SanjinFaction.Neutral) return false;
        _selectedLeader[(int)c.Faction] = leaderCardId;
        return true;
    }

    /// <summary>Cycles to the next owned leader for <paramref name="faction"/> (returns false if 0 or 1 owned).</summary>
    public bool CycleLeader(SanjinFaction faction)
    {
        var owned = OwnedLeaders(faction);
        if (owned.Count < 2) return false;
        int cur = SelectedLeader(faction);
        int idx = owned.IndexOf(cur);
        _selectedLeader[(int)faction] = owned[(idx + 1) % owned.Count];
        return true;
    }

    /// <summary>Builds a playable deck for <paramref name="faction"/> from the pouch's owned (non-excluded) cards; falls back to
    /// the House Loaner starter deck if fewer than 12 playable cards are owned for that faction.</summary>
    public (int LeaderId, int[] Cards, bool IsCustom) BuildDeck(SanjinFaction faction)
    {
        var (_, starterCards) = SanjinDecks.Starter(faction);
        int leader = SelectedLeader(faction);
        var deck = new List<int>(30);
        foreach (var c in SanjinCards.All)
        {
            int count = _owned[c.Id];
            if (count <= 0 || _excluded[c.Id] || c.Kind == SanjinKind.Leader) continue;
            if (c.Faction != faction && c.Faction != SanjinFaction.Neutral) continue;
            int take = c.FacKey == "special" ? Math.Min(count, 1) : count;
            for (int k = 0; k < take; k++) deck.Add(c.Id);
        }

        if (deck.Count >= 12)
            return (leader, [.. deck], true);
        return (leader, starterCards, false);
    }

    public long[] Save()
    {
        var a = new long[2 + _owned.Length + 5];
        a[0] = SaveFormat;
        a[1] = _owned.Length;
        for (int i = 0; i < _owned.Length; i++)
            a[2 + i] = (uint)_owned[i] | (_excluded[i] ? 16L : 0L);
        for (int f = 0; f < 5; f++)
            a[2 + _owned.Length + f] = _selectedLeader[f];
        return a;
    }

    public bool Load(long[]? a)
    {
        if (a is null || a.Length < 2 || a[0] is not (1 or SaveFormat)) { SeedStarter(); return false; }
        long fmt = a[0], n = a[1];
        long expectedLen = fmt == 1 ? 2 + n : 2 + n + 5;
        if (n < 1 || n > 128 || a.Length != expectedLen) { SeedStarter(); return false; }
        var owned = new int[_owned.Length];
        var excl = new bool[_excluded.Length];
        int copy = (int)Math.Min(n, _owned.Length);
        for (int i = 0; i < copy; i++)
        {
            long v = a[2 + i];
            int cnt = (int)(v & 15L);
            bool ex = (v & 16L) != 0;
            if (v < 0 || (v & ~31L) != 0 || cnt > MaxCopiesOf(i)) { SeedStarter(); return false; }
            owned[i] = cnt;
            excl[i] = ex;
        }
        var sel = new int[] { -1, -1, -1, -1, -1 };
        if (fmt >= 2)
        {
            for (int f = 0; f < 5; f++)
            {
                long lid = a[2 + n + f];
                if (lid < -1 || lid >= _owned.Length) { SeedStarter(); return false; }
                sel[f] = (int)lid;
            }
        }
        Array.Copy(owned, _owned, _owned.Length);
        Array.Copy(excl, _excluded, _excluded.Length);
        Array.Copy(sel, _selectedLeader, 5);
        return true;
    }
}
