// PZA's Cat Crawlers for Meitou. Author: PZA. Licence: GPLv3 or later.
// The table hosts the mod places in the world (records in PZACatCrawlers.mod; nothing in the original game
// spawns them): the Shady Dealer of the Hub (user, 2026-11-20: Dust Bandit kit, Trade Ninjas' faction, Looter's Rights) and the Shek
// Table Challenger of Squin (2026-11-22: Shek Arm Wrestling). One TableHost per host, from a HostSpec. In CrawlSystem's slow serial step:
// if no platoon carries the host's tag, he is spawned once at his town (Meitou's SpawnPlatoon: a ring round the town's centre, kept off
// screen, saved, and found again after a load by its ModTag) and held there (HoldPlatoon: no trips); then brought to the town's bar
// (Tend). A spawn that fails (no town, no record, no walkable point) is logged and tried again a game hour later.
using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Population;

namespace PZA.CatCrawlers;

/// <summary>A host the mod places: Key names his counters and log lines ("shady", "shek", "casino-swamper", ...).
/// Anchor overrides the spawn center (when a venue sits off the town marker, like the Flats Lagoon Casino); StandAt keeps a non-seated
/// role (barman, guards) at its post instead of taking a player/dealer stool. Sealed: the post is in a place no path leads into (the
/// casino's cashier cage, closed all round): the host is put there, not walked (TableHost.PutInside).</summary>
public sealed record HostSpec(string Key, string Name, string Template, string Character, string Tag, string Town, string TownName, string Faction,
    string FactionName, TableGame Game, Vector2? Anchor = null, Vector3? StandAt = null, Vector3? SitNear = null, bool Sealed = false)
{
    /// <summary>The pit master: only where pit fighting is on, standing at the edge of the pit (SceneLink.Pit).</summary>
    public bool AtPit { get; init; }
    /// <summary>The race master: only where the foot race is on, beside its start (SceneLink.RacePost).</summary>
    public bool AtTrack { get; init; }
    /// <summary>Where such a host stands; null for everyone else, and while his game is off.</summary>
    public (float X, float Z)? Post => AtPit ? SceneLink.Pit is { } p ? (p.X, p.Z - SceneLink.PitMasterOff) : null : AtTrack ? SceneLink.RacePost : null;
}

/// <summary>The hosts (their records live in PZACatCrawlers.mod).</summary>
public static class Hosts
{
    public static readonly Vector2 CasinoCenter = new(19029f, 47325f);  // the building sits at 19020, 47325 (moved 45 to world +Z = its own right, off a tree, 2026-11-27); posts scaled x1.5 with it
    public static readonly HostSpec Shady = new("shady", "shady dealer", "10-PZACatCrawlers.mod", "9-PZACatCrawlers.mod", "pza.catcrawlers:shady-dealer",
        "18919-Newwworld.mod", "the Hub", "40551-rebirth.mod", "Trade Ninjas", TableGame.LootersRights);
    public static readonly HostSpec Shek = new("shek", "shek challenger", "20-PZACatCrawlers.mod", "19-PZACatCrawlers.mod", "pza.catcrawlers:shek-challenger",
        "1079-gamedata.base", "Squin", "11624-Dialogue (10).mod", "Shek Kingdom", TableGame.ArmWrestling);
    // Flats Lagoon Tech Hunter Casino: barman, all three game hosts in one room, and two Tech Hunter guards outside the door
    public static readonly HostSpec CasinoBarman = new("casino-barman", "casino barman", "27-PZACatCrawlers.mod", "44860-rebirth.mod", "pza.catcrawlers:casino-barman",
        "1082-gamedata.base", "Flats Lagoon", "1233-gamedata.base", "Tech Hunters", TableGame.None, CasinoCenter, new Vector3(19066f, 153.3f, 47355f));   // just behind the counter (building-local 30, -46: the counter's back edge is -41.6 since 2026-11-30, the shelves' front -54.4), in talking reach across it (user 2026-11-28: he was out of reach)
    public static readonly HostSpec CasinoSwamper = new("casino-swamper", "casino swamper dealer", "28-PZACatCrawlers.mod", "49317-Dialogue.mod", "pza.catcrawlers:casino-swamper",
        "1082-gamedata.base", "Flats Lagoon", "1233-gamedata.base", "Tech Hunters", TableGame.CatCrawlers, CasinoCenter);
    public static readonly HostSpec CasinoShady = new("casino-shady", "casino shady dealer", "10-PZACatCrawlers.mod", "9-PZACatCrawlers.mod", "pza.catcrawlers:casino-shady",
        "1082-gamedata.base", "Flats Lagoon", "1233-gamedata.base", "Tech Hunters", TableGame.LootersRights, CasinoCenter);
    public static readonly HostSpec CasinoShek = new("casino-shek", "casino shek challenger", "20-PZACatCrawlers.mod", "19-PZACatCrawlers.mod", "pza.catcrawlers:casino-shek",
        "1082-gamedata.base", "Flats Lagoon", "1233-gamedata.base", "Tech Hunters", TableGame.ArmWrestling, CasinoCenter);
    public static readonly HostSpec CasinoGuards = new("casino-guards", "casino tech hunter guards", "29-PZACatCrawlers.mod", "50387-rebirth.mod", "pza.catcrawlers:casino-guards",
        "1082-gamedata.base", "Flats Lagoon", "1233-gamedata.base", "Tech Hunters", TableGame.None, new Vector2(18933f, 47298f), new Vector3(18933f, 148.3f, 47298f));  // x1.5 out from the building, +45 Z with it (2026-11-27)
    // The lean-to bar's drinkers (user, 2026-11-28: "nobody's at the outside bar"): two Travellers (not Tech Hunters: the door guards
    // are Tech Hunters and a host is told apart by his record), held at Flats Lagoon and sat on the lean-to's stools (interiors.level
    // pza_cas_f24-27). The lean-to stands by the casino's left wall: building-local (Ogre) x -133, z -22 -> world 19042, 47192.
    public static readonly Vector3 LeanTo = new(19042f, 148.3f, 47192f);
    public static readonly HostSpec CasinoPatrons = new("casino-patrons", "casino lean-to patrons", "37-PZACatCrawlers.mod", "62657-Dialogue.mod",
        "pza.catcrawlers:casino-patrons", "1082-gamedata.base", "Flats Lagoon", "1233-gamedata.base", "Tech Hunters", TableGame.None,
        new Vector2(LeanTo.X, LeanTo.Z), SitNear: LeanTo);
    // Overcharge's cashier (2026-11-28): a Tech Hunter shopkeeper in the cashier's cage; she sells the machine's shifts and cashes them
    // out. The cage stands on the right wall: building-local (Ogre) x 75, z -13 -> world 19033, 47400 (behind the customer's stool).
    // Since 2026-11-30 (user: "impossible to talk to unless I RUN THROUGH THE CAGE") the cage is furniture closed all round (walls 3 thick, no
    // door; its inside is off the navmesh), so she is put at her post (Sealed): building-local (68.44, -12.94), the cage's use node, 2.7 inside
    // the window wall (its outer face at 62.3). The player's Talk walks to the navmesh point nearest her: in front of the window.
    // Since 2026-12-02 (user: cage mesh/storage collider only offers "Loot", blocking clicks on the cashier inside): place her just
    // outside the cashier window (building-local x 57.5 -> world Z 47382.5, 4.8 units clear of the cage's outer face at 62.3).
    // Keep Sealed: true so existing saves where she was already inside the cage move her out onto the navmesh immediately.
    // Since 2026-12-05 the cage is TheIvoryDisaster's: its window is at one end of its front (building-local z -20.16, build_casino.py's
    // CASHIER WINDOW line), so she stands outside that window: building-local (57.5, -20.16) -> world (19040.16, 47382.5), 5.4 clear of
    // the cage's outer face at 62.9.
    public static readonly HostSpec CasinoCashier = new("casino-cashier", "casino cashier", "38-PZACatCrawlers.mod", "50388-rebirth.mod",
        "pza.catcrawlers:casino-cashier", "1082-gamedata.base", "Flats Lagoon", "1233-gamedata.base", "Tech Hunters", TableGame.Overcharge, CasinoCenter,
        new Vector3(19040.16f, 153.3f, 47382.5f), Sealed: true);
    // The pit master of the Hub (user, 2026-12-20: "Pit Master is an NPC, the first Pit can be ... the Hub for now"): he stands by the pit's
    // ring outside the bar; "Let's see the dogs." in his talk (code 1003) opens the pit (scene/PitScene.cs)
    public const string PitMasterRecord = "79-PZACatCrawlers.mod";
    public static readonly HostSpec PitMaster = new("pitmaster", "pit master", "80-PZACatCrawlers.mod", PitMasterRecord, "pza.catcrawlers:pit-master",
        "18919-Newwworld.mod", "the Hub", "40551-rebirth.mod", "Trade Ninjas", TableGame.None) { AtPit = true };
    // The race master outside Blister Hill (user, 2026-12-22: "Build it", the Holy Nation's foot race; 2026-12-23: "should be at Blister Hill,
    // since that's close to Rebirth"): "Take me to the runners." (code 1004) opens the race (scene/FootScene.cs). 0.7.0 had him at Stack under
    // RaceMasterAtStack: a save made then still has that one, and FootScene sends him away after the load.
    public const string RaceMasterAtStack = "pza.catcrawlers:race-master";
    public const string RaceMasterRecord = "102-PZACatCrawlers.mod";
    public static readonly HostSpec RaceMaster = new("racemaster", "race master", "103-PZACatCrawlers.mod", RaceMasterRecord, "pza.catcrawlers:race-master-blister-hill",
        "12628-Newwworld.mod", "Blister Hill", "1083-gamedata.base", "The Holy Nation", TableGame.None) { AtTrack = true };
    public static readonly HostSpec[] All = [PitMaster, RaceMaster, Shady, Shek, CasinoBarman, CasinoSwamper, CasinoShady, CasinoShek, CasinoGuards, CasinoPatrons, CasinoCashier];

    /// <summary>The bar keepers a host sits by: every character record named "...Barman..." or "...Bartender..." (the generic Barman, the
    /// Hub's, Squin's and Admag's own, the Swamp's, Waystations'...), found once in the game's data at load (FindBarmen); the generic
    /// Barman alone until then. A town's own barman is not always the generic one: Squin's is not (headless, 2026-11-22: no_barman).</summary>
    public static HashSet<string> Barmen { get; private set; } = [ShadyDealer.Barman];

    public static int FindBarmen(Meitou.Data.GameDatabase data)
    {
        var set = new HashSet<string>(StringComparer.Ordinal) { ShadyDealer.Barman };
        foreach (var r in data.OfType(Meitou.Data.Fcs.FcsRecordType.Character))
            if (r.Name.Contains("Barman", StringComparison.OrdinalIgnoreCase) || r.Name.Contains("Bartender", StringComparison.OrdinalIgnoreCase))
                set.Add(r.StringId);
        Barmen = set;
        return set.Count;
    }
}

/// <summary>The Shady Dealer's names, as the rest of the mod has always used them.</summary>
public static class ShadyDealer
{
    public const string Template = "10-PZACatCrawlers.mod";
    public const string Character = "9-PZACatCrawlers.mod";
    public const string Tag = "pza.catcrawlers:shady-dealer";
    /// <summary>The bars' barman (the generic "Barman": the Hub's "Bar blackmarket", Squin's bars): a host takes the free seat nearest to him.</summary>
    public const string Barman = "1187-gamedata.base";

    /// <summary>Is this character record a host of ours (the Swamper Casino Dealer's, the Shady Dealer's, the Shek challenger's) or one another mod registered? Which game.</summary>
    public static TableGame GameOf(string record) =>
        string.Equals(record, Calls.DealerRecord, StringComparison.Ordinal) ? TableGame.CatCrawlers
        : Hosts.All.FirstOrDefault(h => string.Equals(record, h.Character, StringComparison.Ordinal)) is { } h ? h.Game
        : GuestHosts.GameOf(record);

    /// <summary>The game a character of <paramref name="record"/> standing at <paramref name="at"/> hosts: as <see cref="GameOf"/>, but the
    /// casino's games only at the casino (the cashier is a vanilla Tech Hunter shopkeeper record: the shops elsewhere stay shops).</summary>
    public static TableGame GameAt(string record, Vector3 at)
    {
        var g = GameOf(record);
        return g == TableGame.Overcharge && Vector2.Distance(new Vector2(at.X, at.Z), Hosts.CasinoCenter) >= 500f ? TableGame.None : g;
    }
}

/// <summary>The hosts other mods bring (BarGamesApi.RegisterHost): character record -> game. Read every frame by the right-click menu and in
/// the serial steps, so the map is never changed, only swapped whole.</summary>
public static class GuestHosts
{
    static readonly object s_lock = new();
    static volatile Dictionary<string, TableGame> s_hosts = new(StringComparer.Ordinal);

    public static TableGame GameOf(string? record) => record is not null && s_hosts.TryGetValue(record, out var g) ? g : TableGame.None;

    /// <summary>The games another mod's character may host: Overcharge belongs to the casino's machine, Sanjin is not released.</summary>
    static TableGame Named(string? game) => game switch
    {
        nameof(TableGame.CatCrawlers) => TableGame.CatCrawlers,
        nameof(TableGame.LootersRights) => TableGame.LootersRights,
        nameof(TableGame.ArmWrestling) => TableGame.ArmWrestling,
        _ => TableGame.None,
    };

    public static bool Add(string? record, string? game)
    {
        var wanted = Named(game);
        if (wanted == TableGame.None || string.IsNullOrWhiteSpace(record)) return false;
        lock (s_lock)
        {
            // one record, one game; a record of this mod's own (a barman or guard with no game too) stays as it is
            if (ShadyDealer.GameOf(record) is var now && now != TableGame.None) return now == wanted;
            if (Hosts.All.Any(h => string.Equals(record, h.Character, StringComparison.Ordinal))) return false;
            s_hosts = new Dictionary<string, TableGame>(s_hosts, StringComparer.Ordinal) { [record] = wanted };
            return true;
        }
    }
}

public sealed class TableHost(HostSpec spec, PopulationData? data, PopulationSystem? population, Meitou.Simulation.Production.ProductionSystem? seats = null)
{
    public HostSpec Spec => spec;
    string K => spec.Key;
    string N => spec.Name;
    /// <summary>The seat's row: our own task number (Meitou's mod codes start at 1000).</summary>
    public const int SitRow = 1717;
    long _nextSeat;
    bool _atBar;
    string _seat = "";
    const float Ring = 60;

    long _nextTry;
    bool _logged, _held;

    /// <summary>The world is ready (CrawlSystem.Ready): the hold on his platoon is not saved (docs/modding.md "Driving NPCs": find it by its
    /// tag and hold again after a load), so hold him again now if he is there; Keep spawns him otherwise.</summary>
    public void Ready(World world)
    {
        if (Find(world) is { } found) Hold(world, found.Id, "after the load");
    }

    void Hold(World world, int platoon, string why)
    {
        bool ok = PopulationSystem.HoldPlatoon(world, platoon, true);
        _held = ok;
        Counters.Add(ok ? $"{K}.held" : $"{K}.hold_refused");
        Log.Few($"{K}.hold", $"{N}: platoon {platoon} held ({why}; {(ok ? "ok" : "refused")})", 4);
    }

    /// <summary>The host's platoon, or null.</summary>
    public Meitou.Simulation.Factions.Platoon? Find(World world) =>
        world.Platoons.All.FirstOrDefault(p => !p.Dead && string.Equals(p.ModTag, spec.Tag, StringComparison.Ordinal));

    /// <summary>Spawns him when he is missing (serial phases only).</summary>
    public void Keep(World world)
    {
        // the main menu's background world (towns, no player: Meitou's NewGameLaunch.HandleMainMenu) is thrown away: no dealer there
        if (!world.Player.Exists) { Counters.Add($"{K}.no_player"); return; }
        if ((spec.AtPit || spec.AtTrack) && spec.Post is null) return;   // his game is off on this Meitou: no host
        if (world.Tick < _nextTry) return;
        _nextTry = world.Tick + (long)MathF.Ceiling(3600f / Math.Max(1e-3f, world.TickSeconds));   // about a game hour (or a real one) later
        if (Find(world) is { } found)
        {
            if (!_held) Hold(world, found.Id, "found by his tag");
            if (!_logged) { _logged = true; Log.Line($"{N}: at {spec.TownName} (found by his tag)"); }
            return;
        }
        if (data is null || population is null) { Log.Few($"{K}.none", $"{N}: OFF (no population system in this world)"); return; }
        var hub = data.Sites.FirstOrDefault(s => string.Equals(s.Record.Id, spec.Town, StringComparison.Ordinal));
        int faction = data.FactionIndex(spec.Faction);
        if (hub is null || faction < 0) { Log.Few($"{K}.nohub", $"{N}: not placed ({spec.TownName} {(hub is null ? "is not in this world" : "is there")}, {spec.FactionName} {(faction < 0 ? "missing" : "found")})"); return; }
        var around = spec.AtTrack && spec.Post is { } track ? new Vector2(track.X, track.Z) : spec.Anchor ?? new Vector2(hub.Position.X, hub.Position.Z);
        int id = Spawn(population, world, faction, spec.Template, hub.Index, around, 0, Ring, 200);
        if (id < 0 || world.Platoons.Find(id) is not { } platoon)
        {
            Counters.Add($"{K}.spawn_failed");
            Log.Few($"{K}.fail", $"{N}: the spawn at {spec.TownName} failed (template {spec.Template} missing from the data, or no walkable point); trying again later");
            return;
        }
        platoon.ModTag = spec.Tag;
        Hold(world, id, "spawned");
        Counters.Add($"{K}.spawned");
        Log.Line($"{N}: placed at {spec.TownName} (platoon {id}, near {hub.Position.X:0}, {hub.Position.Z:0})");
    }

    // Meitou's SpawnPlatoon gained an optional maxMembers parameter in 0.22.2-nightly.20261124.3 (binary-incompatible with 0.21 / 0.22.1):
    // found by name and shape, filling any trailing optional parameters with their defaults, so one build runs on both.
    static readonly System.Reflection.MethodInfo? s_spawnPlatoon = typeof(PopulationSystem)
        .GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
        .FirstOrDefault(m =>
        {
            if (m.Name != "SpawnPlatoon" || m.ReturnType != typeof(int)) return false;
            var ps = m.GetParameters();
            return ps.Length >= 8
                && ps[0].ParameterType == typeof(World) && ps[1].ParameterType == typeof(int)
                && ps[2].ParameterType == typeof(string) && ps[3].ParameterType == typeof(int)
                && ps[4].ParameterType == typeof(Vector2) && ps[5].ParameterType == typeof(float)
                && ps[6].ParameterType == typeof(float) && ps[7].ParameterType == typeof(long)
                && ps.Skip(8).All(p => p.HasDefaultValue);
        });

    static int Spawn(PopulationSystem population, World world, int faction, string template, int homeSite, Vector2 around, float minRadius, float maxRadius, long money)
    {
        if (s_spawnPlatoon is null) return -1;
        var ps = s_spawnPlatoon.GetParameters();
        var args = new object?[ps.Length];
        args[0] = world; args[1] = faction; args[2] = template; args[3] = homeSite;
        args[4] = around; args[5] = minRadius; args[6] = maxRadius; args[7] = money;
        for (int i = 8; i < ps.Length; i++) args[i] = ps[i].DefaultValue;
        return s_spawnPlatoon.Invoke(population, args) is int id ? id : -1;
    }

    // Meitou's seat API (ProductionSystem.CanSit / SitOn) arrived after 0.22.1: found by name, so the mod still loads on 0.21 / 0.22.1,
    // where he is walked to the barman instead (SendPlatoon, there since 0.21).
    static readonly System.Reflection.MethodInfo? s_canSit = typeof(Meitou.Simulation.Production.ProductionSystem).GetMethod("CanSit");
    static readonly System.Reflection.MethodInfo? s_sitOn = typeof(Meitou.Simulation.Production.ProductionSystem).GetMethod("SitOn");

    /// <summary>Brings him to the bar once he is loaded (every few seconds; serial phases): on a Meitou with the seat API, the free chair or
    /// stool nearest to the Hub's barman (he walks there and sits); otherwise his platoon is sent to stand by the barman. Not while a table
    /// with him is open.</summary>
    public void Tend(World world, bool tableOpen)
    {
        if (tableOpen || world.Tick < _nextSeat) return;
        _nextSeat = world.Tick + (long)MathF.Ceiling(5f / Math.Max(1e-3f, world.TickSeconds));
        if (spec.SitNear is { } near) { TendSitters(world, near); return; }
        var table = world.Characters;
        var anchor = spec.Anchor ?? (data?.Sites.FirstOrDefault(s => string.Equals(s.Record.Id, spec.Town, StringComparison.Ordinal)) is { } site
            ? new Vector2(site.Position.X, site.Position.Z) : (Vector2?)null);
        int me = -1;
        float bestD2 = float.MaxValue;
        var bars = new List<int>();
        for (int s = 0; s < table.HighWater; s++)
        {
            if (table.Cold(s) is not { } c || c.Medical is not { Dead: false, Incapacitated: false }) continue;
            if (string.Equals(c.RecordId, spec.Character, StringComparison.Ordinal))
            {
                var p = table.Next[s].Position;
                float d2 = anchor is { } a ? Vector2.DistanceSquared(new Vector2(p.X, p.Z), a) : 0f;
                // a race master left at another town by an older save is not walked across the map: he is on his way out (FootScene)
                if (spec.AtTrack && spec.Post is { } line && Vector2.Distance(new Vector2(p.X, p.Z), new Vector2(line.X, line.Z)) > 3000f) { Counters.Add($"{K}.tend.elsewhere"); continue; }
                // When multiple venues share a character record (e.g. Hub vs Flats Lagoon Casino), only claim the one near our venue
                if ((spec.Anchor is null || d2 < 500f * 500f) && d2 < bestD2) { bestD2 = d2; me = s; }
            }
            if (Hosts.Barmen.Contains(c.RecordId)) bars.Add(s);
        }
        if (me < 0) { Counters.Add($"{K}.tend.not_loaded"); return; }
        // Non-seated roles (Casino barman behind the counter, Tech Hunter guards at the door) stand at their assigned post
        Vector3? stand = spec.StandAt;
        if (spec.Post is { } own)
        {
            float px = own.X, pz = own.Z;
            stand = new Vector3(px, world.Walkability.GroundHeight(px, pz), pz);
        }
        if (stand is { } post)
        {
            float distPost = Vector2.Distance(new Vector2(table.Next[me].Position.X, table.Next[me].Position.Z), new Vector2(post.X, post.Z));
            if (spec.Sealed) PutInside(world, me, post, distPost);
            else if (s_giveOrder is not null) OrderToBar(world, me, post, distPost);
            else if (s_engaged is not null) EngagedWalk(world, me, new Vector2(post.X, post.Z), distPost);
            return;
        }
        if (bars.Count == 0) { Counters.Add($"{K}.tend.no_barman"); return; }
        // the barman nearest to him (a town with two bars: the one he is in; several towns loaded: his own)
        var mine = table.Next[me].Position;
        var at = bars.Select(b => table.Next[b].Position).OrderBy(p => Vector3.DistanceSquared(p, mine)).First();
        if (table.Next[me].Task == (byte)Meitou.Simulation.Movement.CharacterTask.Operate) return;   // seated (or on his way to the seat)
        if (TestNoSeat) Log.Few($"{K}.testnoseat", $"{N}: TEST switch PZA_CATCRAWLERS_TEST_NOSEAT is set: no seat, he goes by the standing route");
        if (!TestNoSeat && seats is not null && s_canSit is not null && s_sitOn is not null)
        {
            try
            {
                var task = (Meitou.Data.Gameplay.Ai.TaskType)SitRow;
                var source = Enum.ToObject(s_sitOn.GetParameters()[4].ParameterType, (byte)Meitou.Simulation.Ai.TaskSource.Goal);
                // Find the barman's own building from the seat/counter nearest to him so the host never sits in the building next door
                string? barBuilding = world.Fixtures.SeatSpots
                    .Where(sp => !string.IsNullOrEmpty(sp.Building) && MathF.Abs(sp.Position.Y - at.Y) < 15f && Vector3.Distance(sp.Position, at) < 120)
                    .OrderBy(sp => Vector3.Distance(sp.Position, at))
                    .Select(sp => sp.Building)
                    .FirstOrDefault();
                var free = world.Fixtures.SeatSpots
                    // not the barman's own corner (closer than 35 is behind the counter), same floor, and same building as the barman
                    .Where(sp => Vector3.Distance(sp.Position, at) is >= 35 and < 200
                        && MathF.Abs(sp.Position.Y - at.Y) < 15f
                        && (barBuilding is null || string.Equals(sp.Building, barBuilding, StringComparison.Ordinal)))
                    .OrderBy(sp => Vector3.Distance(sp.Position, at))
                    .FirstOrDefault(sp => s_canSit.Invoke(seats, [world, me, sp.Id])?.ToString() == "Seated");
                if (free is not null && s_sitOn.Invoke(seats, [world, me, free.Id, task, source])?.ToString() == "Seated")
                {
                    if (_seat != free.Id) Log.Line($"{N}: takes a seat at the bar ({free.Record}, {Vector3.Distance(free.Position, at):0} from the barman)");
                    _seat = free.Id;
                    Counters.Add($"{K}.seated");
                    return;
                }
                Log.Few($"{K}.noseat", $"{N}: no free seat near the barman; he stands by the bar");
            }
            catch (Exception e) { Log.Few($"{K}.seatthrow", $"{N}: seating failed ({e.GetType().Name}: {e.Message}); he stands by the bar"); }
        }
        // stand by the bar (docs/modding.md "Driving NPCs" / "Moving from the old hooks"). Code-mod API 3 (Meitou nightly 2026-11-21 on)
        // removed CharacterCold.Engaged and AiMind.Engine: there he is ordered to the spot (World.GiveOrder, the player's move command for
        // one character); older games have no GiveOrder and walk him engaged. Which: by name at load, so one build runs on both, and the
        // old route reaches Engaged / AiMind.Engine by name too, so the source also compiles against an API 3 game (the daily watch rebuilds it).
        var spot = new Vector2(at.X + 18, at.Z + 10);
        float far = Vector2.Distance(new Vector2(table.Next[me].Position.X, table.Next[me].Position.Z), spot);
        if (s_giveOrder is not null) OrderToBar(world, me, new Vector3(spot.X, at.Y, spot.Y), far);
        else if (s_engaged is not null) EngagedWalk(world, me, spot, far);
        else Log.Few($"{K}.noroute", $"{N}: this Meitou has neither World.GiveOrder nor CharacterCold.Engaged; he stays where he is");
    }

    /// <summary>A squad that sits where it was placed (the lean-to's drinkers): every member of the record within 400 of the spot who is not
    /// seated yet takes the nearest free seat within 45 of it (the seat API, Meitou 0.22.2+); counted and logged when it does.</summary>
    void TendSitters(World world, Vector3 near)
    {
        if (seats is null || s_canSit is null || s_sitOn is null) { Counters.Add($"{K}.no_seat_api"); return; }
        var table = world.Characters;
        var spots = world.Fixtures.SeatSpots.Where(sp => Vector3.Distance(sp.Position, near) < 45f)
            .OrderBy(sp => Vector3.Distance(sp.Position, near)).ToList();
        if (spots.Count == 0)
        {
            Counters.Add($"{K}.no_seats");
            var nearest = world.Fixtures.SeatSpots.OrderBy(sp => Vector3.Distance(sp.Position, near)).FirstOrDefault();
            Log.Few($"{K}.noseats", $"{N}: no seats within 45 of the lean-to ({near.X:0}, {near.Y:0}, {near.Z:0}); nearest seat "
                + (nearest is null ? "none" : $"at ({nearest.Position.X:0}, {nearest.Position.Y:0}, {nearest.Position.Z:0}), {Vector3.Distance(nearest.Position, near):0} away"));
            return;
        }
        int seated = 0, sat = 0;
        for (int s = 0; s < table.HighWater; s++)
        {
            if (table.Cold(s) is not { } c || c.Medical is not { Dead: false, Incapacitated: false }) continue;
            if (!string.Equals(c.RecordId, spec.Character, StringComparison.Ordinal)) continue;
            var p = table.Next[s].Position;
            if (Vector2.Distance(new Vector2(p.X, p.Z), new Vector2(near.X, near.Z)) > 400f) continue;
            if (table.Next[s].Task == (byte)Meitou.Simulation.Movement.CharacterTask.Operate) { seated++; continue; }
            try
            {
                var task = (Meitou.Data.Gameplay.Ai.TaskType)SitRow;
                var source = Enum.ToObject(s_sitOn.GetParameters()[4].ParameterType, (byte)Meitou.Simulation.Ai.TaskSource.Goal);
                var free = spots.FirstOrDefault(sp => s_canSit.Invoke(seats, [world, s, sp.Id])?.ToString() == "Seated");
                if (free is not null && s_sitOn.Invoke(seats, [world, s, free.Id, task, source])?.ToString() == "Seated") sat++;
            }
            catch (Exception e) { Log.Few($"{K}.seatthrow", $"{N}: seating failed ({e.GetType().Name}: {e.Message})"); return; }
        }
        if (sat > 0) { Counters.Add($"{K}.seated", sat); Log.Few($"{K}.sat", $"{N}: {sat} sat down at the lean-to ({seated} already seated)", 4); }
    }

    /// <summary>Headless tests only: the environment variable PZA_CATCRAWLERS_TEST_NOSEAT=1 (set for crawl_run.py start)
    /// skips the seats, so the standing route (GiveOrder, or the engaged walk) runs even where a seat is free. Logged when set.</summary>
    static readonly bool TestNoSeat = Environment.GetEnvironmentVariable("PZA_CATCRAWLERS_TEST_NOSEAT") == "1";

    /// <summary>World.GiveOrder (code-mod API 3), found by name; null on a game without it (the engaged walk then).</summary>
    static readonly System.Reflection.MethodInfo? s_giveOrder = typeof(World).GetMethod("GiveOrder",
        [typeof(CharacterId), typeof(Meitou.Data.Gameplay.Ai.TaskType), typeof(CharacterId?), typeof(string), typeof(Vector3), typeof(bool)]);

    /// <summary>API 3: the order holds him while he walks; once the queue is empty his package's chooser has him again, so a few seconds
    /// later this step orders him back if he wandered (and never while he is on his way or within 25 of the spot).</summary>
    void OrderToBar(World world, int me, Vector3 spot, float far)
    {
        var table = world.Characters;
        if (far < 25) { if (!_atBar) { _atBar = true; Log.Line($"{N}: stands at the bar"); } return; }
        _atBar = false;
        if (table.Next[me].Task == (byte)Meitou.Simulation.Movement.CharacterTask.GoTo) return;   // on his way
        var cold = table.Cold(me)!;
        if (cold.Fleeing || cold.InCombat || cold.IsImprisoned || !cold.CarriedBy.IsNone || !cold.Carrying.IsNone)
        {
            Counters.Add($"{K}.order.not_calm");
            return;
        }
        string answer;
        try
        {
            answer = s_giveOrder!.Invoke(world, [table.IdOf(me), Meitou.Data.Gameplay.Ai.TaskType.MoveCusOrdered, null, null, spot, false])?.ToString() ?? "null";
        }
        catch (System.Reflection.TargetInvocationException e) { answer = "threw " + e.InnerException?.GetType().Name; }
        // OrderCheck is a record ("OrderCheck { Verdict = Run, ... }"): the counter keeps only the verdict
        int v = answer.IndexOf("Verdict = ", StringComparison.Ordinal);
        string verdict = v < 0 ? answer : answer[(v + 10)..].Split(',', ' ', '}')[0];
        Counters.Add($"{K}.order." + verdict);
        Log.Few($"{K}.order", $"{N}: ordered to the bar ({far:0} away; {answer})", 5);
    }

    /// <summary>How far (units, X/Z) a sealed host may stand from her post before she is put back.</summary>
    public const float SealedSlack = 3;

    /// <summary>A sealed post (the cashier's cage, closed all round: no path leads in): she is put there, standing, facing the window (world -Z:
    /// the cage's window faces building-local -X, and the building is turned -90 degrees), as Meitou's own debug teleport puts a character
    /// (DebugCheats.Teleport: TaskStart.Stand, then the position), in this serial step. Inside the cage no navmesh is kept, so her own AI
    /// cannot walk her out (a step must end on a surface, MovementSystem.EscapesToward); a walk it starts is stopped here, and she is put back
    /// if anything moved her more than SealedSlack. Not while she fights, flees, is carried or carries. Counted and logged.</summary>
    void PutInside(World world, int me, Vector3 post, float far)
    {
        var table = world.Characters;
        bool walking = table.Next[me].Task == (byte)Meitou.Simulation.Movement.CharacterTask.GoTo;
        if (far < SealedSlack && !walking)
        {
            if (!_atBar) { _atBar = true; Log.Line($"{N}: in the cage at the window"); }
            return;
        }
        var cold = table.Cold(me)!;
        if (cold.Fleeing || cold.InCombat || cold.IsImprisoned || !cold.CarriedBy.IsNone || !cold.Carrying.IsNone)
        {
            Counters.Add($"{K}.place.not_calm");
            return;
        }
        Meitou.Simulation.Ai.TaskStart.Stand(table, me);
        if (far < SealedSlack) { Counters.Add($"{K}.place.walk_stopped"); return; }
        _atBar = false;
        table.Next[me].Position = post;
        table.Next[me].Velocity = Vector3.Zero;
        table.Next[me].Yaw = MathF.PI;
        Counters.Add($"{K}.place.put");
        Log.Few($"{K}.place", $"{N}: put in the cage at the window ({far:0} away; {post.X:0}, {post.Y:0.0}, {post.Z:0})", 5);
    }

    /// <summary>CharacterCold.Engaged and AiMind.Engine (gone in code-mod API 3), found by name; null where they are gone.</summary>
    static readonly System.Reflection.PropertyInfo? s_engaged = typeof(CharacterCold).GetProperty("Engaged", typeof(bool));
    static readonly System.Reflection.PropertyInfo? s_engine = typeof(Meitou.Simulation.Ai.AiMind).GetProperty("Engine", typeof(bool));

    static bool EngineMind(CharacterCold cold) => cold.Ai is { } mind && s_engine?.GetValue(mind) is true;

    /// <summary>Before API 3: engage him (keeps the AI off him) and start the engine's own walk. Only called where CharacterCold.Engaged exists.</summary>
    bool EngagedWalk(World world, int me, Vector2 spot, float far)
    {
        var table = world.Characters;
        var cold = table.Cold(me)!;
        if (s_engaged!.GetValue(cold) is not true)
        {
            // the AI's own (docs: engage only one it holds), or one no AI mind runs and nothing else holds (no fight, flight, order, carry)
            // or, the usual case: a member of our held platoon has an engine-run mind (AiMind.Engine: the population's squad, which the AI does
            // not run), and Holds is false for those whatever they do; on the engine's own routine (stand, wander, follow) he is ours to engage
            var task = (Meitou.Simulation.Movement.CharacterTask)table.Next[me].Task;
            bool routine = task is Meitou.Simulation.Movement.CharacterTask.Idle or Meitou.Simulation.Movement.CharacterTask.Wander
                or Meitou.Simulation.Movement.CharacterTask.Follow;
            bool calm = !cold.Fleeing && !cold.InCombat && !cold.IsImprisoned && cold.CarriedBy.IsNone && cold.Carrying.IsNone;
            bool free = Meitou.Simulation.Ai.AiSystem.Holds(table.Next[me], cold)
                || (calm && routine && (cold.Ai is null || EngineMind(cold)));
            if (!free)
            {
                Counters.Add($"{K}.tend.not_free.{task}.{(cold.Ai is null ? "nomind" : EngineMind(cold) ? "engine" : "ai")}");
                return false;
            }
            s_engaged.SetValue(cold, true);
            Counters.Add($"{K}.engaged");
        }
        if (far < 25) { if (!_atBar) { _atBar = true; Log.Line($"{N}: stands at the bar"); } return true; }
        _atBar = false;
        if (table.Next[me].Task == (byte)Meitou.Simulation.Movement.CharacterTask.GoTo) return true;   // on his way
        var started = Meitou.Simulation.Ai.TaskStart.Walk(world, me, spot, Meitou.Simulation.Movement.SpeedMode.Walk,
            (Meitou.Data.Gameplay.Ai.TaskType)SitRow, Meitou.Simulation.Ai.TaskSource.Goal);
        Counters.Add($"{K}.walk." + started);
        Log.Few($"{K}.walk", $"{N}: walks to the bar ({far:0} away; {started})", 5);
        return true;
    }
}

public enum TableGame { None, CatCrawlers, LootersRights, ArmWrestling, Overcharge, Sanjin }
