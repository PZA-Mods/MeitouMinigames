// PZA's Minigames for Meitou: pit fighting. Author: PZA. Licence: GPLv3 or later.
// A 1 v 1 dog fight in 3D, real time, fought by the game's own combat between two REAL animals that the pit makes for the fight and
// takes away after it: an instanced, sandboxed pit (user, 2026-12-20: "a 1v1 Bonedog 3D Bonedog fight, isometric camera over an
// instanced, sandboxed pit"). Nothing of the world is touched: the player's own dog never fights itself. Its kennel row does (its real
// stats and age, read from the animal each time), as an animal made from those numbers; a player without a dog is lent the pit's house
// dog, which lives only in the kennel's data.
//   PitSystem   (tick, serial) all through queued commands (PitOpen / PitStart / PitCallOff / PitLeave): the kennel (saved with the
//               world), the stake, the two animals (each its kind's own squad template spawned as a platoon of one, held, tagged, given
//               its age and stats), the game's own attack orders, who stands (PitBout), the payout, both despawned when it is over.
//   PitCamera   (camera modifier) isometric over the pit while the fight is on, clear of the window
//   PitRing     (frame) a ring of the game's own torch posts round the pit, drawn for the fight
//   PitPanel    the windows, on Meitou's native UI (MeitouUi.AddPanel): pick the fighter, the other dog and the stake; then both dogs' health
// Built against Meitou 0.39 (this assembly is loaded only where the game has it: SceneLink).
using System.Numerics;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay.Ai;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Population;

namespace PZA.CatCrawlers.Scene;

/// <summary>Selected: the player's characters the pit is asked for (the owner, and any dogs).</summary>
public sealed record PitOpen(CharacterId[] Selected, bool Anywhere) : SimCommand;
/// <summary>Fighter: a kennel key (the house dog's is -1). Kind / Age: the pit's dog.</summary>
public sealed record PitStart(long Fighter, string Kind, string Age, long Stake) : SimCommand;
public sealed record PitCallOff : SimCommand;
/// <summary>Looks for level, open ground for a pit round a pit town and writes the best places to the log (for placing a pit; changes nothing).</summary>
public sealed record PitSurvey : SimCommand;
public sealed record PitLeave : SimCommand;

public enum PitPhase { Closed, Lobby, Waiting, Fight, Over }

/// <summary>A dog of the kennel the owner may send in.</summary>
public sealed record PitEntry(long Key, string Name, string Kind, bool House, string Record, float Rating);

/// <summary>One fighter as the window shows it. Health: 0..1, how far it is from going down; Down: out of the fight.</summary>
public sealed record PitFighter(string Name, float Health, bool Down, string Record = "");

/// <summary>What the windows, the camera and the ring read (immutable; swapped whole in the serial step).</summary>
public sealed record PitView(int World, PitPhase Phase, int Serial, PitEntry[] Entries, PitFighter? Mine, PitFighter? Other, PitResult Result,
    long Fighter, string Kind, string Age, long Stake, float Ratio, long Money, string Note, float Left, long Paid, Vector3 Centre, Vector3 Focus, Vector3[] Ring)
{
    public static readonly PitView None = new(0, PitPhase.Closed, 0, [], null, null, PitResult.None, 0, "", "", 0, 0, 0, "", 0, 0, default, default, []);
}

public static class PitHook
{
    internal static ModContext Ctx = null!;
    internal static PitData? Data;
    internal static volatile PitView View = PitView.None;
    public const string Window = "pit", FightWindow = "pit-fight";
    /// <summary>The ring: the game's own BUILDINGs "Split-Rail Fence A / B / C" between "Large Torch Post"s.</summary>
    public const string TorchRecord = "44905-rebirth.mod";
    public static readonly string[] FenceRecords = ["18912-Newwworld.mod", "18916-Newwworld.mod", "18917-Newwworld.mod"];
    /// <summary>The ring's pieces (the fence's lengths; a torch stands at every other joint) and its radius.</summary>
    public const int RingPieces = 12;
    public static float RingRadius => (Data?.Rules.Ring ?? 45f) * T("ring_radius", 1.1f);
    /// <summary>The pit master's "Let's see the dogs." effect code (PZACatCrawlers.mod).</summary>
    public const int SeeTheDogs = 1003;

    internal static float T(string key, float fallback) => SceneLink.T("pit_" + key, fallback);

    public static string Register(ModContext ctx)
    {
        Ctx = ctx;
        string file = Path.Combine(ctx.Folder, "pit", "pit.json");
        if (!File.Exists(file)) return "off (no pit\\pit.json in the mod folder)";
        Data = PitData.Parse(File.ReadAllText(file), out string error);
        if (Data is null) return "off (pit.json: " + error + ")";
        var kinds = PitKinds.Build(ctx, Data);
        ctx.AddSystem("pza.catcrawlers.pit", b => new PitSystem(Data, kinds, b.Data, b.Find<PopulationSystem>(), b.Find<CombatSystem>()), SystemAnchor.End);
        // Meitou 0.39 to 0.41 register a panel under its bare id but open it by the mod-window key ("mod:<mod id>:<id>"), so the documented
        // OpenWindow(id) never finds it. Registered under both: the bare id for a game that has put that right, the key for these.
        var lobby = new MeitouPanelOptions(Strings.T("pit.title"), PitPanel.Width, PitPanel.Height, Draggable: true, Closable: true);
        ctx.MeitouUi.AddPanel(Window, lobby, PitPanel.Draw);
        ctx.MeitouUi.AddPanel("mod:" + ctx.Id + ":" + Window, lobby, PitPanel.Draw);
        // the fight's own small window: a native panel opens in the middle of the screen, so during the fight it is small and the camera
        // holds the pit above it
        var fight = new MeitouPanelOptions(Strings.T("pit.title"), PitPanel.FightWidth, PitPanel.FightHeight, Draggable: true, Closable: true);
        ctx.MeitouUi.AddPanel(FightWindow, fight, PitPanel.DrawFight);
        ctx.MeitouUi.AddPanel("mod:" + ctx.Id + ":" + FightWindow, fight, PitPanel.DrawFight);
        ctx.AddCombatMove(PitSystem.HurtMove);   // a bitten pit dog's reaction (PitHurt)
        ctx.AddCameraModifier(new PitCamera());
        SceneLink.Pit = Data.Pits.Select(p => p.At).FirstOrDefault(p => p is not null);
        // the pit master's own "Let's see the dogs.": the pit opens for the one who talked to him (single player and a server's host)
        ctx.AddDialogueEffect(SeeTheDogs, act =>
        {
            var table = act.World.Characters;
            bool speakerIsPlayer = table.TryResolveNext(act.Speaker, out int s) && table.Cold(s) is { IsPlayer: true };
            var player = speakerIsPlayer ? act.Speaker : act.Target;
            if (Multiplayer.NoTable(act.World) || Seats.OfCharacter(act.World, player) > 0) { Counters.Add("pit.talk.multiplayer"); return; }
            Counters.Add("pit.talk");
            Send(new PitOpen([player], false) { Tick = act.World.Tick + 1 });
        });
        ctx.AddUi(new PitMenu(kinds));
        ctx.AddFrame(_ => { PitPanel.Follow(); PitRing.Draw(); });
        ctx.AddDebugCommand("The Pit: a dog fight (the selected squad)", c => { Send(new PitOpen([.. c.Selected], false) { Tick = ctx.Tick }); return "asked"; });
        ctx.AddConsoleCommand("pit", "pit [status | survey | open [anywhere] | start <fighter: house | a number from status> <kind> <age> <stake> | calloff | leave]",
            "PZA's Minigames: pit fighting, 1 v 1 (your dog's kennel row, or the pit's house dog, against the pit's dog)", PitConsole.Run);
        return $"on (1 v 1, real time, instanced; {Data.Kinds.Count} kinds: {kinds.Summary}; {Data.Ages.Count} ages, stakes {string.Join(" / ", Data.Stakes)})";
    }

    internal static void Send(SimCommand c) => Ctx.Enqueue(c);
}

/// <summary>Which ANIMAL_CHARACTER records are which kind: the kind's own records and every animal record of its races.</summary>
public sealed class PitKinds
{
    readonly Dictionary<string, PitKind> _byRecord = new(StringComparer.Ordinal);
    public string Summary { get; private set; } = "";

    public PitKind? Of(string record) => _byRecord.GetValueOrDefault(record);

    public static PitKinds Build(ModContext ctx, PitData data)
    {
        var kinds = new PitKinds();
        // a kind's own records first (a Mountain Dog is a Mountain Dog, though its race is the Bonedog's), then the races
        foreach (var kind in data.Kinds)
        {
            kinds._byRecord.TryAdd(kind.Record, kind);
            foreach (string r in kind.Records) kinds._byRecord.TryAdd(r, kind);
            if (ctx.Data.Find(kind.Record) is not { Type: FcsRecordType.AnimalCharacter })
                Log.Line($"pit: kind {kind.Id} names {kind.Record}, which is no animal of the game's data: the pit cannot field it");
            if (ctx.Data.Find(kind.Template) is not { Type: FcsRecordType.SquadTemplate })
                Log.Line($"pit: kind {kind.Id} names the squad template {kind.Template}, which is not in the game's data: the pit cannot field it");
        }
        foreach (var kind in data.Kinds)
            foreach (var a in ctx.Data.OfType(FcsRecordType.AnimalCharacter))
                if (a.GetReferences("race").Any(x => Array.IndexOf(kind.Races, x.TargetStringId) >= 0)) kinds._byRecord.TryAdd(a.StringId, kind);
        kinds.Summary = string.Join(", ", data.Kinds.Select(k => $"{k.Id} {kinds._byRecord.Count(p => ReferenceEquals(p.Value, k))} records"));
        return kinds;
    }
}

/// <summary>The right-click row on the pit master, and near a pit on the player's own animals of a pit kind.</summary>
public sealed class PitMenu(PitKinds kinds) : IUiExtension
{
    public string Id => "pza-catcrawlers-pit";

    public void Register(UiRegistration r) => r.AddCharacterMenuVerbs(c =>
    {
        if (c.Target.IsPlayer ? kinds.Of(c.Target.RecordId) is null : c.Target.RecordId != Hosts.PitMasterRecord || c.Selected.Count == 0) return [];
        if (Multiplayer.Joined()) return [];
        // on a dog only near a pit (the pit master stands at his)
        var at = c.Target.Position;
        if (PitHook.Data?.Pits.Any(p => p.At is { } spot && Vector2.Distance(new Vector2(spot.X, spot.Z), new Vector2(at.X, at.Z)) <= p.Radius) != true) return [];
        var id = c.Target.Id;
        var selected = c.Selected;
        return [new UiMenuVerb(Strings.T("pit.menu"), () => PitHook.Send(new PitOpen([id, .. selected], false) { Tick = PitHook.Ctx.Tick }))];
    });
}

/// <summary>The pit's side in the world.</summary>
public sealed class PitSystem(PitData data, PitKinds kinds, PopulationData? sites, PopulationSystem? population, CombatSystem? combat) : ITickSystem, ICombatEngageFilter, IHealthChangeObserver, IModSaveData, IWorldReady, IDisposable
{
    public const string Tag = "pza.catcrawlers:pit";
    static int s_worlds;
    static PitSystem? s_live;
    readonly int _world = Interlocked.Increment(ref s_worlds);

    readonly PitKennel _kennel = new();
    readonly PitHurt _hurt = new(combat);
    /// <summary>The world this system is in (the combat move is asked by world, on any thread).</summary>
    volatile World? _in;

    /// <summary>The mod's combat move: a pit dog's reaction to a bite, in the world whose pit it is.</summary>
    public static CombatMove? HurtMove(World world, CharacterId id, long tick) => s_live is { } p && ReferenceEquals(p._in, world) ? p._hurt.Move(id, tick) : null;

    public void HealthChanged(World world, in HealthChange change)
    {
        if (_phase == PitPhase.Fight && change.Kind == HealthChangeKind.Hit && (change.Value is HealthValue.Flesh or HealthValue.Stun) && change.Delta < 0)
            _hurt.Bitten(change.Character, -change.Delta, world.Tick);
    }

    /// <summary>The real animals of the rows opened this time, by their kennel key.</summary>
    readonly Dictionary<long, CharacterId> _real = [];
    PitPhase _phase;
    int _serial;
    /// <summary>The kennel rows the owner may send in this time (their own dogs standing near, and the house dog).</summary>
    readonly List<PitDog> _entries = [];
    PitDog? _fighter;
    PitKind? _kind;
    PitAge? _age;
    PitBout? _bout;
    /// <summary>The two animals of the fight (made by the pit), and the platoons they are.</summary>
    CharacterId _mine = CharacterId.None, _other = CharacterId.None;
    int _minePlatoon = -1, _otherPlatoon = -1;
    /// <summary>Platoons that must leave the world: despawned in the slow world (the game removes characters there only), tried again each
    /// tick while one is still being made.</summary>
    readonly List<int> _leaving = [];
    Vector3[] _ring = [];

    /// <summary>The pit is sealed: a fighter of the pit fights the other one and nobody else, and nobody outside takes on either (the game's
    /// engagement filter: town guards, passers-by, the player's own people). Asked on any thread; reads what the serial step settled.</summary>
    public bool Allows(World world, in EngageAsk ask)
    {
        // the pit master and the Shady Dealer are nobody's fight but the player's: they are Trade Ninjas in the Hub, and where a world's Trade Ninjas and Holy Nation
        // Outlaws have come to blows the squatters there cut them down (user, 2026-12-22)
        if (((IsMaster(world, ask.Target) && !IsPlayer(world, ask.Attacker)) || (IsMaster(world, ask.Attacker) && !IsPlayer(world, ask.Target))) && PitHook.T("master_open", 0f) <= 0)
        {
            Counters.Add("pit.master.left_alone");
            return false;
        }
        if (_minePlatoon < 0 && _leaving.Count == 0) return true;
        bool attacker = InPit(world, ask.Attacker), target = InPit(world, ask.Target);
        return attacker == target;
    }

    static bool IsMaster(World world, CharacterId id) =>
        world.Characters.TryResolveNext(id, out int s) && world.Characters.Cold(s)?.RecordId is { } r
        && (string.Equals(r, Hosts.PitMasterRecord, StringComparison.Ordinal) || string.Equals(r, Hosts.Shady.Character, StringComparison.Ordinal));

    static bool IsPlayer(World world, CharacterId id) => world.Characters.TryResolveNext(id, out int s) && world.Characters.Cold(s) is { IsPlayer: true };

    bool InPit(World world, CharacterId id)
    {
        if (id == _mine || id == _other) return !id.IsNone;
        if (!world.Characters.TryResolveNext(id, out int s) || world.Characters.Cold(s) is not { IsPlayer: false } c) return false;
        int platoon = world.Squads.Find(c.SquadId)?.PlatoonId ?? -1;
        return platoon >= 0 && (platoon == _minePlatoon || platoon == _otherPlatoon || _leaving.Contains(platoon));
    }
    long _stake, _paid, _askedAt, _nextOrders;
    float _ratio;
    string _note = "";
    Vector3 _centre, _pit, _axis = Vector3.UnitX;
    bool _dirty = true, _marked;
    long _money = long.MinValue;
    PitFighter? _lastMine, _lastOther;

    public void Write(Stream stream)
    {
        using var w = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        _kennel.Write(w);
    }

    public void Read(Stream stream)
    {
        using var r = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        bool ok = _kennel.Read(r);
        Log.Line(ok ? $"pit: the kennel loaded: {_kennel.Dogs.Count} dog(s){(_kennel.House is { } h ? $", the house dog {h.Name} ({h.Record}, rating {h.Rating:0.0})" : "")}"
            : "pit: the kennel in the save did not add up (it starts empty)");
        _dirty = true;
    }

    public void Ready(World world, bool fromSave)
    {
        s_live = this;
        _in = world;
        // pit animals left by a save made during a fight: they go (the fight itself is not saved)
        foreach (var p in world.Platoons.All.Where(p => !p.Dead && string.Equals(p.ModTag, Tag, StringComparison.Ordinal)).ToList())
        {
            _leaving.Add(p.Id);
            Counters.Add("pit.leftover");
            Log.Line($"pit: a pit animal was left in the save (platoon {p.Id}): it is sent away");
        }
        _dirty = true;
        Publish(world);
    }

    public void Dispose()
    {
        if (!ReferenceEquals(s_live, this)) return;
        s_live = null;
        PitHook.View = PitView.None;
    }

    int Ticks(float seconds, World world) => Math.Max(1, (int)MathF.Ceiling(seconds / Math.Max(1e-3f, world.TickSeconds)));

    static string Name(World world, CharacterId id, string fallback)
    {
        string n = world.Characters.NameOf(id).Trim();
        return n.Length > 0 ? n : fallback;
    }

    static bool Standing(CharacterTable table, CharacterId id, out int slot)
    {
        slot = -1;
        return !id.IsNone && table.TryResolveNext(id, out slot) && table.Cold(slot) is { Medical: { Dead: false, Incapacitated: false }, CarriedBy.IsNone: true };
    }

    /// <summary>The blood each of the two came in with (an animal the game has just made is full).</summary>
    float _mineBlood = 1, _otherBlood = 1;

    /// <summary>How far a fighter is from going down, 1..0: the worst of its vital parts and of its blood (the game knocks out at a vital part
    /// under 0, or at no blood left).</summary>
    static float Health(CharacterCold? cold, float fullBlood)
    {
        if (cold?.Medical is not { Dead: false } m || m.Parts.Count == 0) return 0;
        float worst = fullBlood > 0 ? m.Blood / fullBlood : 1;
        foreach (var p in m.Parts) if (p.IsVital) worst = MathF.Min(worst, p.Fraction);
        return float.IsFinite(worst) ? Math.Clamp(worst, 0, 1) : 0;
    }

    public void Inputs(World world, IReadOnlyList<SimCommand> commands)
    {
        for (int i = 0; i < commands.Count; i++)
        {
            switch (commands[i])
            {
                case PitOpen o: Open(world, o); break;
                case PitStart s: Start(world, s); break;
                case PitCallOff: CallOff(world); break;
                case PitLeave: Leave(world, "left"); break;
                case PitSurvey: Survey(world); break;
            }
        }
        if (_phase is PitPhase.Waiting or PitPhase.Fight) Tend(world);
        if (_dirty || world.Player.Money != _money || _phase == PitPhase.Fight && world.Tick % 6 == 0) Publish(world);
    }

    void Note(string text) { _note = text; _dirty = true; }

    static long KeyOf(World world, CharacterId id) => (long)(world.LastingIds.GetOrGive(id).Value & 0x7FFFFFFFFFFFFFFFUL);

    /// <summary>The kennel's book is opened: every dog of the player's of a pit kind standing within Near of the selection gets its row
    /// brought up to date from the real animal (so a dog that got better is better in the pit); those rows and the house dog are what
    /// the owner may send in.</summary>
    void Open(World world, PitOpen o)
    {
        if (_phase is PitPhase.Fight or PitPhase.Waiting) { Counters.Add("pit.open.busy"); return; }
        if (!world.Player.Exists) return;
        if (!CrawlSystem.WorldOn) { Counters.Add("pit.open.off"); Log.Few("pit.off", "pit: asked, but the minigames are off in this world (minigames on)", 2); return; }
        var table = world.Characters;
        var around = new List<Vector3>();
        foreach (var id in o.Selected.Take(64))
            if (table.TryResolveNext(id, out int s) && table.Cold(s) is { IsPlayer: true, Medical.Dead: false }) around.Add(table.Next[s].Position);
        _entries.Clear();
        _fighter = null;
        _bout = null;
        _lastMine = _lastOther = null;
        _note = "";
        _paid = 0;
        _phase = PitPhase.Lobby;
        _serial++;
        _dirty = true;
        if (around.Count == 0) { Counters.Add("pit.open.nobody"); Note(Strings.T("pit.note.nodog")); return; }
        _centre = around[0];
        _pit = o.Anywhere ? _centre + new Vector3(PitHook.T("dx", 60f), 0, PitHook.T("dz", 0f)) : PitNear(_centre) ?? _centre;
        if (!o.Anywhere && PitNear(_centre) is null) { Counters.Add("pit.open.far"); Note(Strings.T("pit.note.far")); Log.Few("pit.far", $"pit: asked at {_centre.X:0}, {_centre.Z:0}, which is at no pit", 3); return; }
        _pit.Y = world.Walkability.GroundHeight(_pit.X, _pit.Z);
        _ring = Joints(world, _pit);
        _real.Clear();
        float near2 = data.Rules.Near * data.Rules.Near;
        var line = new System.Text.StringBuilder();
        for (int s = 0; s < table.HighWater && _entries.Count < 6; s++)
        {
            if (table.Cold(s) is not { IsPlayer: true, Medical.Dead: false } cold || kinds.Of(cold.RecordId) is not { } kind) continue;
            var p = table.Next[s].Position;
            if (!around.Any(a => Vector3.DistanceSquared(a, p) <= near2)) continue;
            var id = table.IdOf(s);
            var (row, better) = Sync(world, s, kind);
            _real[row.Key] = id;
            if (better) Counters.Add("pit.kennel.better");
            _entries.Add(row);
            line.Append($" {row.Name} ({row.Kind}, age {row.Age:0.00}, strength {row.Strength:0.#}, toughness {row.Toughness:0.#}, attack {row.Attack:0.#}, defence {row.Defence:0.#}: "
                + $"rating {row.Rating:0.0}, record {row.Record}{(better ? ", BETTER than its row was: the row follows the animal" : "")});");
        }
        var house = _kennel.HouseDog(data.Kinds[0].Id, world.Seed);
        _entries.Add(house);
        Counters.Add("pit.open");
        Log.Line($"pit: the kennel's book:{(line.Length > 0 ? line.ToString() : " none of the player's own dogs stands near;")} the house dog {house.Name} (data only: rating {house.Rating:0.0}, record {house.Record})");
    }

    /// <summary>One of the player's own animals as it is now, into its kennel row.</summary>
    (PitDog Dog, bool Better) Sync(World world, int slot, PitKind kind)
    {
        var id = world.Characters.IdOf(slot);
        var cold = world.Characters.Cold(slot)!;
        var st = cold.Stats;
        return _kennel.Sync(KeyOf(world, id), Name(world, id, Strings.T("pit.dog." + kind.Id)), kind.Id, cold.Age,
            st?.Strength ?? 1, st?.Toughness ?? 1, st?[StatsEnumerated.MeleeAttack] ?? 1, st?[StatsEnumerated.MeleeDefence] ?? 1);
    }

    /// <summary>The stats a fight can teach (the game's combat experience), and what the fighter had of each when it came in.</summary>
    static readonly StatsEnumerated[] s_trained = [StatsEnumerated.Strength, StatsEnumerated.Toughness, StatsEnumerated.Dexterity, StatsEnumerated.Athletics,
        StatsEnumerated.MeleeAttack, StatsEnumerated.MeleeDefence, StatsEnumerated.Dodge, StatsEnumerated.MartialArts];
    float[]? _cameWith;

    /// <summary>The real dog of a row, alive and in the world.</summary>
    bool Real(World world, PitDog dog, out int slot, out CharacterStats stats, out PitKind kind)
    {
        (slot, stats, kind) = (-1, null!, null!);
        if (dog.House || !_real.TryGetValue(dog.Key, out var id) || !world.Characters.TryResolveNext(id, out slot)
            || world.Characters.Cold(slot) is not { IsPlayer: true, Medical.Dead: false, Stats: { } st } cold || kinds.Of(cold.RecordId) is not { } k) return false;
        (stats, kind) = (st, k);
        return true;
    }

    /// <summary>How many times faster the player's squad learns a stat than the fighter did (the game's "Squad XP" and "Others XP" settings).</summary>
    static float Rate(CharacterStats real, CharacterStats fighter, StatsEnumerated stat)
    {
        static float Of(CharacterStats s, StatsEnumerated stat) => s.SkillXpRates is { } r && (int)stat < r.Count && r[(int)stat] >= 0 ? r[(int)stat] : s.XpRate;
        float mine = Of(real, stat), its = Of(fighter, stat);
        return its > 0 && float.IsFinite(mine / its) ? Math.Clamp(mine / its, 0, 100) : 1;
    }

    /// <summary>Won or lost: the real dog keeps what its fighter really earned in the fight, bite by bite, by the game's own rules (PitTraining's day
    /// share); its row follows. Whether it learned. What the fighter earned is logged for every fight.</summary>
    bool Train(World world, PitDog dog, PitResult result, bool calledOff)
    {
        if (_cameWith is null || !world.Characters.TryResolveNext(_mine, out int f) || world.Characters.Cold(f)?.Stats is not { } fought) return false;
        var had = _cameWith;
        Log.Line($"pit: {dog.Name}'s fighter earned: " + string.Join(", ", s_trained.Select((x, i) => (x, d: fought.Stored(x) - had[i])).Where(g => g.d > 0.0005f).Select(g => $"{g.x} +{g.d:0.000}").DefaultIfEmpty("nothing")));
        if (dog.House && !calledOff)
        {
            float Earned(StatsEnumerated x) => fought.Stored(x) - had[Array.IndexOf(s_trained, x)];
            PitKennel.HouseLearned(dog, Earned(StatsEnumerated.Strength), Earned(StatsEnumerated.Toughness), Earned(StatsEnumerated.MeleeAttack), Earned(StatsEnumerated.MeleeDefence));
        }
        if (dog.House || calledOff || result == PitResult.None) return false;
        if (!Real(world, dog, out int s, out var st, out var kind)) { Counters.Add("pit.train.gone"); return false; }
        float share = PitTraining.Take(dog, result, calledOff, (long)Math.Floor(Math.Max(0, world.GameHours) / 24.0));
        if (share <= 0) { Counters.Add("pit.train.capped"); Log.Line($"pit: {dog.Name} has learned all the pit can teach today"); return false; }
        var told = new List<string>();
        for (int i = 0; i < s_trained.Length; i++)
        {
            var x = s_trained[i];
            float now = st.Stored(x), next = PitTraining.Learned(now, had[i], fought.Stored(x), share, Rate(st, fought, x));
            if (next <= now) continue;
            st[x] = next;
            told.Add($"{x} {now:0.00} -> {next:0.00}");
        }
        Sync(world, s, kind);
        Counters.Add("pit.trained");
        Log.Line($"pit: the real {dog.Name} learns from the fight ({result}, share {share:0.#}, fight {dog.TrainFights} today): {(told.Count > 0 ? string.Join(", ", told) : "nothing from that one")}");
        return told.Count > 0;
    }

    /// <summary>The middle of the pit whose radius <paramref name="at"/> is in; null: no pit here.</summary>
    Vector3? PitNear(Vector3 at)
    {
        foreach (var pit in data.Pits)
            if (pit.At is { } p && Vector2.Distance(new Vector2(p.X, p.Z), new Vector2(at.X, at.Z)) <= pit.Radius) return new Vector3(p.X, at.Y, p.Z);
        return null;
    }

    /// <summary>The ground under the ring's joints (X, height, Z), so every fence and torch stands on it.</summary>
    static Vector3[] Joints(World world, Vector3 middle)
    {
        var ring = new Vector3[PitHook.RingPieces];
        for (int i = 0; i < ring.Length; i++)
        {
            float a = MathF.Tau * i / ring.Length, x = middle.X + MathF.Cos(a) * PitHook.RingRadius, z = middle.Z + MathF.Sin(a) * PitHook.RingRadius;
            ring[i] = new Vector3(x, world.Walkability.GroundHeight(x, z), z);
        }
        return ring;
    }

    /// <summary>Round each pit town: places whose whole disc (the ring and a margin) is walkable and nearly level, the nearest first, to the log.</summary>
    void Survey(World world)
    {
        var walk = world.Walkability;
        foreach (var pit in data.Pits)
        {
            if (sites?.Sites.FirstOrDefault(s => string.Equals(s.Record.Id, pit.Town, StringComparison.Ordinal)) is not { } site) continue;
            var found = new List<(float Far, float X, float Z, float Rise)>();
            for (float dx = -900; dx <= 900; dx += 30)
                for (float dz = -900; dz <= 900; dz += 30)
                {
                    float x = site.Position.X + dx, z = site.Position.Z + dz, low = float.MaxValue, high = float.MinValue;
                    bool ok = true;
                    for (int ring = 0; ring <= 5 && ok; ring++)
                        for (int k = 0; k < (ring == 0 ? 1 : 16) && ok; k++)
                        {
                            float a = MathF.Tau * k / 16, r = ring * 17f, px = x + MathF.Cos(a) * r, pz = z + MathF.Sin(a) * r;
                            if (!walk.IsWalkable(px, pz)) { ok = false; break; }
                            float h = walk.GroundHeight(px, pz);
                            low = MathF.Min(low, h); high = MathF.Max(high, h);
                        }
                    if (ok && high - low < 14) found.Add((MathF.Sqrt(dx * dx + dz * dz), x, z, high - low));
                }
            Log.Line($"pit survey: {pit.Id} at {site.Position.X:0}, {site.Position.Z:0}: {found.Count} places; nearest: "
                + string.Join("; ", found.OrderBy(f => f.Far + f.Rise * 15).Take(12).Select(f => $"{f.X:0}, {f.Z:0} ({f.Far:0} out, rise {f.Rise:0.0})")));
        }
    }

    /// <summary>One animal of a kind as a platoon of <paramref name="factionId"/> round a spot (the kind's own squad template, capped to
    /// one), tagged and held. The platoon's id, or -1 when the population refuses (no such template or faction, no walkable point).</summary>
    int Spawn(World world, PitKind kind, string factionId, Vector3 at, string what)
    {
        if (population is null || sites is null) return -1;
        int faction = sites.FactionIndex(factionId);
        var home = sites.Sites.OrderBy(x => Vector2.DistanceSquared(new Vector2(x.Position.X, x.Position.Z), new Vector2(at.X, at.Z))).FirstOrDefault();
        int id = faction < 0 || home is null ? -1
            : population.SpawnPlatoon(world, faction, kind.Template, home.Index, new Vector2(at.X, at.Z), 0, PitHook.T("spawn_ring", 6f), new SpawnOptions { MaxMembers = 1 });
        if (id < 0 || world.Platoons.Find(id) is not { } platoon)
        {
            Counters.Add("pit.spawn_failed");
            Log.Line($"pit: the spawn of {what} failed (template {kind.Template}, faction {factionId} index {faction}, home {(home is null ? "none" : home.Record.Id)})");
            return -1;
        }
        platoon.ModTag = Tag;
        PopulationSystem.HoldPlatoon(world, id, true);
        Counters.Add("pit.spawned");
        Log.Line($"pit: {what}: platoon {id} of {kind.Template} near {at.X:0}, {at.Z:0}");
        return id;
    }

    void Start(World world, PitStart s)
    {
        if (_phase is not (PitPhase.Lobby or PitPhase.Over) || _entries.Count == 0) { Counters.Add("pit.start.refused"); return; }
        var fighter = _entries.FirstOrDefault(e => e.Key == s.Fighter);
        var kind = data.Kind(s.Kind);
        var age = data.Age(s.Age);
        if (fighter is null || kind is null || age is null) { Counters.Add("pit.start.bad"); Note("The pit has no such dog."); return; }
        if (!PitOdds.StakeOk(data, s.Stake, world.Player.Money)) { Counters.Add("pit.start.no_stake"); Note(Strings.T("pit.note.poor")); return; }
        var mineKind = data.Kind(fighter.Kind) ?? data.Kinds[0];
        // the two come in from the pit's two ends
        var pit = _pit with { Y = world.Walkability.GroundHeight(_pit.X, _pit.Z) };
        _ring = Joints(world, pit);
        float half = data.Rules.Ring * 0.5f * PitHook.T("ring", 1f);
        _minePlatoon = Spawn(world, mineKind, data.HouseFaction, pit - _axis * half, $"{fighter.Name} (from its kennel row)");
        _otherPlatoon = _minePlatoon < 0 ? -1 : Spawn(world, kind, data.Faction, pit + _axis * half, "the pit's dog");
        if (_otherPlatoon < 0) { Dismiss(world); Note("The pit has no dog to send in right now."); return; }
        _pit = pit;
        _fighter = fighter; _kind = kind; _age = age;
        _stake = s.Stake;
        _ratio = PitOdds.Ratio(data.Rules, PitOdds.Pack(data.Rules, kind, age, 1), fighter.Rating);
        world.Player.Money -= s.Stake;   // the stake is on the pit's edge from now on
        _mine = _other = CharacterId.None;
        _cameWith = null;
        _lastMine = _lastOther = null;
        _askedAt = world.Tick;
        _paid = 0;
        _phase = PitPhase.Waiting;
        _serial++;
        _note = "";
        _dirty = true;
        Counters.Add("pit.start");
        Log.Line($"pit: {fighter.Name} ({(fighter.House ? "the house dog" : "the kennel row of the player's dog")}, rating {fighter.Rating:0.0}) against a {age.Id} {kind.Id} "
            + $"(rating {PitOdds.Pack(data.Rules, kind, age, 1):0.0}) for {PitOdds.Cats(s.Stake)}: a win pays {_ratio:0.00} to 1");
    }

    /// <summary>The platoon's one animal, once the game has made it (a few seconds after the spawn) and finished it (for a tick it has no
    /// body and counts as down). Known by its platoon alone: slots are reused, so "a slot that was free before" missed a dog that took the
    /// place of someone who had just left (seen headless).</summary>
    static int Member(World world, int platoon, PitKind kind)
    {
        var table = world.Characters;
        if (world.Platoons.Find(platoon) is null) return -1;
        for (int s = 0; s < table.HighWater; s++)
            if (table.Cold(s) is { IsPlayer: false } c && string.Equals(c.RecordId, kind.Record, StringComparison.Ordinal)
                && world.Squads.Find(c.SquadId)?.PlatoonId == platoon && Standing(table, table.IdOf(s), out _) && Health(c, 0) > 0) return s;
        return -1;
    }

    static void Grow(World world, int slot, float age) => BodySystem.SetAnimalAge(world.Characters.Cold(slot)!, age, refreshLook: true);

    /// <summary>Full health and blood for the size it has now. The game makes the animal grown and a change of age moves only the maximum: without
    /// this a pup fought with a grown dog's health (170 of 70 a part) and an old one came in hurt (seen headless).</summary>
    void Heal(World world, int slot)
    {
        var cold = world.Characters.Cold(slot)!;
        if (sites is null || cold.Medical is not { } medical || cold.Race is not { } race) { Counters.Add("pit.heal.none"); return; }
        medical.Heal(new MedicalContext(sites.Bodies.Constants, sites.Bodies.Options, race)
        {
            Toughness = cold.Stats?.ScaledToughness ?? 0, Strength = cold.Stats?.Strength ?? 50, HasStats = cold.Stats is not null, Seed = world.Seed,
        });
        if (medical.Parts.FirstOrDefault(p => p.IsVital) is { } part)
            Log.Line($"pit: slot {slot} comes in whole for its age {world.Characters.Cold(slot)!.Age:0.00}: {part.Flesh:0.#} of {part.MaxHp:0.#} a part, blood {medical.Blood:0.#}");
    }

    /// <summary>Both animals are in the world: the fighter gets its kennel row's numbers (age and the four stats), the pit's dog its age;
    /// the fight is on.</summary>
    bool Begin(World world)
    {
        if (_fighter is null || _kind is null || _age is null) return false;
        var table = world.Characters;
        var mineKind = data.Kind(_fighter.Kind) ?? data.Kinds[0];
        if (_mine.IsNone && Member(world, _minePlatoon, mineKind) is >= 0 and var ms)
        {
            var cold = table.Cold(ms)!;
            Grow(world, ms, _fighter.Age);
            if (cold.Stats is { } st)
            {
                st[StatsEnumerated.Strength] = _fighter.Strength;
                st[StatsEnumerated.Toughness] = _fighter.Toughness;
                st[StatsEnumerated.MeleeAttack] = _fighter.Attack;
                st[StatsEnumerated.MeleeDefence] = _fighter.Defence;
                // one of the player's own: a full copy, every fighting stat as the real dog has it now (dexterity, dodge... were a stranger's)
                if (Real(world, _fighter, out _, out var real, out _)) foreach (var x in s_trained) st[x] = real.Stored(x);
                _cameWith = [.. s_trained.Select(st.Stored)];
            }
            Heal(world, ms);
            _mineBlood = cold.Medical?.Blood ?? 1;
            _mine = table.IdOf(ms);
            Log.Line($"pit: {_fighter.Name} is in the pit (slot {ms}) with its kennel row's numbers: age {cold.Age:0.00}, strength {cold.Stats?.Strength:0.#}, toughness {cold.Stats?.Toughness:0.#}, "
                + $"attack {cold.Stats?[StatsEnumerated.MeleeAttack]:0.#}, defence {cold.Stats?[StatsEnumerated.MeleeDefence]:0.#}");
        }
        if (_other.IsNone && Member(world, _otherPlatoon, _kind) is >= 0 and var os)
        {
            Grow(world, os, _age.Age);
            Heal(world, os);
            _otherBlood = table.Cold(os)!.Medical?.Blood ?? 1;
            _other = table.IdOf(os);
        }
        if (_mine.IsNone || _other.IsNone) return false;
        _bout = new PitBout(data.Rules, 1, 1);
        _hurt.Begin(_mine, _other);
        _phase = PitPhase.Fight;
        _nextOrders = world.Tick;
        _marked = false;
        _dirty = true;
        Counters.Add("pit.fight");
        table.TryResolveNext(_mine, out int a); table.TryResolveNext(_other, out int b);
        Log.Line($"pit: the fight is on, {world.Tick - _askedAt} ticks after the call: the two are {Vector3.Distance(table.Next[a].Position, table.Next[b].Position):0} apart "
            + $"(platoons {_minePlatoon} and {_otherPlatoon})");
        return true;
    }

    void Tend(World world)
    {
        var table = world.Characters;
        if (_phase == PitPhase.Waiting)
        {
            if (Begin(world)) return;
            if ((world.Tick - _askedAt) % 30 == 15 && world.Platoons.Find(_otherPlatoon) is { } waiting)
                Log.Few("pit.waiting", $"pit: waiting for platoon {waiting.Id}: {waiting.State}, held {waiting.Held} ({world.Tick - _askedAt} ticks)", 8);
            // the game makes a new platoon's animals a few seconds after the spawn (a dwell, then a background build)
            if (world.Tick - _askedAt > Ticks(PitHook.T("wait", 25f), world))
            {
                world.Player.Money += _stake;   // they never came: the stake goes back
                Counters.Add("pit.spawn_timeout");
                Log.Line($"pit: the dogs never appeared (platoons {_minePlatoon}: {world.Platoons.Find(_minePlatoon)?.State}, {_otherPlatoon}: {world.Platoons.Find(_otherPlatoon)?.State}; "
                    + $"found {(_mine.IsNone ? "not mine" : "mine")}, {(_other.IsNone ? "not the other" : "the other")}); {PitOdds.Cats(_stake)} given back");
                _stake = 0;
                Dismiss(world);
                _phase = PitPhase.Lobby;
                Note("The pit has no dog to send in right now.");
            }
            return;
        }
        if (_bout is null) return;
        _hurt.Tick(world);
        bool mine = Standing(table, _mine, out _), other = Standing(table, _other, out _);
        // each is set on the other with the game's own attack order, and again every few seconds while both stand (an order ends when
        // its mark is knocked back or out of reach)
        if (mine && other && world.Tick >= _nextOrders)
        {
            _nextOrders = world.Tick + Ticks(_marked ? 4f : 0.5f, world);
            var a = world.GiveOrder(_mine, TaskType.FocusedMeleeAttack, _other);
            var b = world.GiveOrder(_other, TaskType.FocusedMeleeAttack, _mine);
            Counters.Add("pit.order." + a.Verdict);
            Counters.Add("pit.order." + b.Verdict);
            Log.Few("pit.order", $"pit: each set on the other ({a.Verdict}, {b.Verdict})", 6);
            _marked = true;
        }
        if (_bout.Seconds == 0 && !(mine && other)) { Counters.Add("pit.not_ready"); return; }   // never decided before both have stood
        if (_bout.Tick(mine ? 1 : 0, other ? 1 : 0, world.TickSeconds) != PitResult.None) Settle(world, "the fight");
    }

    void CallOff(World world)
    {
        if (_phase != PitPhase.Fight || _bout is null || _bout.Result != PitResult.None) return;
        _bout.CallOff();
        Counters.Add("pit.called_off");
        Settle(world, "called off");
    }

    /// <summary>Over: the money, the kennel's row, the message, and both animals leave at once.</summary>
    void Settle(World world, string why)
    {
        if (_bout is null || _fighter is null) return;
        var table = world.Characters;
        long pay = PitOdds.Payout(_bout.Result, _stake, _ratio);
        if (pay > 0) world.Player.Money += pay;
        _paid = pay;
        float h1 = table.TryResolveNext(_mine, out int a) ? Health(table.Cold(a), _mineBlood) : 0, h2 = table.TryResolveNext(_other, out int b) ? Health(table.Cold(b), _otherBlood) : 0;
        float was = _fighter.Rating;
        PitKennel.Fought(_fighter, _bout.Result);
        bool learned = Train(world, _fighter, _bout.Result, calledOff: why != "the fight");
        if (_bout.Result == PitResult.Won) world.Post(Strings.TF(learned ? "pit.post.learned" : "pit.post.won", _fighter.Name, PitOdds.Cats(pay - _stake)));
        else if (_bout.Result == PitResult.Lost) world.Post(Strings.TF(learned ? "pit.post.lost.learned" : "pit.post.lost", _fighter.Name, PitOdds.Cats(_stake)));
        else world.Post(Strings.T("pit.post.draw"));
        Counters.Add("pit.end." + _bout.Result);
        Log.Line($"pit: {_bout.Result} ({why}) after {_bout.Seconds:0.0} s: {_fighter.Name} at {h1 * 100:0}% health, the pit's dog at {h2 * 100:0}%; stake {PitOdds.Cats(_stake)}, paid {PitOdds.Cats(pay)}, "
            + $"purse {PitOdds.Cats(world.Player.Money)}; the kennel: {_fighter.Name} record {_fighter.Record}, rating {was:0.0} -> {_fighter.Rating:0.0}{(_fighter.House ? " (the house dog keeps what it earned)" : "")}");
        _lastMine = new PitFighter(_fighter.Name, h1, _bout.Result == PitResult.Lost, _fighter.Record);
        _lastOther = new PitFighter(Strings.T("pit.dog." + (_kind?.Id ?? "bonedog")), h2, _bout.Result == PitResult.Won);
        Dismiss(world);
        _phase = PitPhase.Over;
        _dirty = true;
    }

    /// <summary>Both animals leave the world this tick (SlowWorld despawns their platoons: they vanish where they stand, fallen or not).</summary>
    void Dismiss(World world)
    {
        foreach (int p in new[] { _minePlatoon, _otherPlatoon }) if (p >= 0) _leaving.Add(p);
        if (_phase == PitPhase.Fight) Log.Line($"pit: moves in this fight: {_hurt.Summary}");
        _hurt.Clear();
        _minePlatoon = _otherPlatoon = -1;
        _mine = _other = CharacterId.None;
    }

    /// <summary>The pit closes. A fight still on is lost with it (its stake stays with the pit).</summary>
    void Leave(World world, string why)
    {
        if (_phase == PitPhase.Closed) return;
        if (_phase == PitPhase.Fight && _bout is { Result: PitResult.None }) { _bout.CallOff(); Settle(world, "closed during the fight: " + why); }
        else if (_phase == PitPhase.Waiting) { world.Player.Money += _stake; Log.Line($"pit: closed before the dogs came ({why}): {PitOdds.Cats(_stake)} given back"); Dismiss(world); }
        else Log.Line($"pit: closed ({why})");
        _phase = PitPhase.Closed;
        _serial++;
        _bout = null;
        _fighter = null;
        _entries.Clear();
        _stake = 0;
        _dirty = true;
        Counters.Add("pit.closed");
    }

    void Publish(World world)
    {
        _dirty = false;
        _money = world.Player.Money;
        var table = world.Characters;
        PitFighter? mine = _lastMine, other = _lastOther;
        var focus = _pit;
        if (_phase is PitPhase.Fight or PitPhase.Waiting)
        {
            mine = _fighter is null ? null : table.TryResolveNext(_mine, out int a)
                ? new PitFighter(_fighter.Name, Health(table.Cold(a), _mineBlood), !Standing(table, _mine, out _), _fighter.Record) : new PitFighter(_fighter.Name, 1, false, _fighter.Record);
            string otherName = Strings.T("pit.dog." + (_kind?.Id ?? "bonedog"));
            other = table.TryResolveNext(_other, out int b) ? new PitFighter(otherName, Health(table.Cold(b), _otherBlood), !Standing(table, _other, out _)) : new PitFighter(otherName, 1, false);
            if (!_mine.IsNone && !_other.IsNone && table.TryResolveNext(_mine, out a) && table.TryResolveNext(_other, out b))
                focus = (table.Next[a].Position + table.Next[b].Position) * 0.5f;
        }
        else if (_phase != PitPhase.Over) mine = other = null;
        PitHook.View = new PitView(_world, _phase, _serial, [.. _entries.Select(e => new PitEntry(e.Key, e.Name, e.Kind, e.House, e.Record, e.Rating))], mine, other,
            _bout?.Result ?? PitResult.None, _fighter?.Key ?? 0, _kind?.Id ?? "", _age?.Id ?? "", _stake, _ratio, _money, _note, _bout?.Left ?? data.Rules.TimeLimit, _paid, _pit, focus, _ring);
    }

    public void Schedule(World world) { }
    public void Think(World world, Partition partition) { }
    public void Move(World world, Partition partition) { }
    public void BeforeAct(World world, Partition partition) { }
    public void Act(World world, Partition partition, EffectBuffer effects) { }
    public void Apply(World world, ref Effect effect) { }
    public void SlowWorld(World world)
    {
        for (int i = _leaving.Count - 1; i >= 0; i--)
        {
            int p = _leaving[i];
            if (world.Platoons.Find(p) is { Dead: false })
            {
                if (!(population?.DespawnPlatoon(world, p) ?? false)) { Log.Few("pit.leaving", $"pit: platoon {p} cannot leave yet; tried again", 3); continue; }
                Counters.Add("pit.despawned");
                Log.Line($"pit: the pit's animal (platoon {p}) leaves");
            }
            else Log.Line($"pit: the pit's animal (platoon {p}) is already gone");
            _leaving.RemoveAt(i);
        }
    }
}

/// <summary>Isometric over the pit while the fight is on (and while the dogs come in): a fixed turn and tilt, the pit held in the upper
/// part of the screen, clear of the small window in the middle. The free camera, the cinema and photo mode are left alone;
/// `minigames tune pit_cam_off 1` turns it off.</summary>
sealed class PitCamera : ICameraModifier
{
    Vector3 _at;
    int _serial = -1;

    public int Priority => -40;

    public void OnPhotoModeChanged(bool active) { }

    public void ModifyCamera(ref CameraModifierContext context)
    {
        var view = PitHook.View;
        if (view.Phase is not (PitPhase.Fight or PitPhase.Waiting) || !SceneLink.Running || PitHook.T("cam_off", 0f) > 0) { _serial = -1; return; }
        if (context.IsPhotoModeActive || context.IsCinemaActive || context.IsFreeCamera) return;
        var camera = context.Camera;
        float yaw = PitHook.T("cam_yaw", 45f) * MathF.PI / 180f, distance = PitHook.T("cam_dist", 235f);
        // the way the camera looks along the ground; the target is pulled back along it, so the pit sits above the screen's middle
        var look = new Vector3(-MathF.Sin(yaw), 0, -MathF.Cos(yaw));
        var want = view.Focus - look * PitHook.T("cam_back", 26f) + new Vector3(0, PitHook.T("cam_up", 3f), 0);
        if (!float.IsFinite(want.X) || !float.IsFinite(want.Z)) return;
        if (_serial != view.Serial) { _serial = view.Serial; _at = want; }
        float k = 1 - MathF.Exp(-(float)Math.Clamp(context.DeltaTime, 0.0, 0.25) * PitHook.T("cam_ease", 3f));
        _at = Vector3.Lerp(_at, want, k);
        camera.Target = _at;
        camera.Yaw = yaw;
        camera.Pitch = PitHook.T("cam_pitch", 38f) * MathF.PI / 180f;
        camera.Distance = distance;
        camera.Roll = 0;
        context.FieldOfViewOverride = PitHook.T("cam_fov", 22f) * MathF.PI / 180f;   // a long lens from far off: nearly parallel lines, the isometric look
        context.Exclusive = true;
    }
}

/// <summary>The pit's ring: the game's own split-rail fences in a circle, a torch post at every other joint, drawn while the pit is open
/// (display only: nothing is built).</summary>
static class PitRing
{
    public static void Draw()
    {
        var view = PitHook.View;
        if (view.Phase == PitPhase.Closed || !SceneLink.Running || PitHook.T("ring_off", 0f) > 0) return;
        var ring = view.Ring;
        float length = PitHook.T("fence_len", 25f), turn = PitHook.T("fence_turn", 0f) * MathF.PI / 180f;
        for (int i = 0; i < ring.Length; i++)
        {
            Vector3 a = ring[i], b = ring[(i + 1) % ring.Length], d = b - a;
            float flat = MathF.Sqrt(d.X * d.X + d.Z * d.Z);
            if (flat < 1) continue;
            // the fence's length along the joint-to-joint line, stretched to it and sloped with the ground
            var m = Matrix4x4.CreateRotationY(turn) * Matrix4x4.CreateScale(flat / length, 1, 1) * Matrix4x4.CreateRotationZ(MathF.Atan2(d.Y, flat))
                * Matrix4x4.CreateRotationY(MathF.Atan2(-d.Z, d.X)) * Matrix4x4.CreateTranslation((a + b) * 0.5f + new Vector3(0, PitHook.T("fence_y", 0f), 0));
            PitHook.Ctx.Meshes.DrawBuilding("pza.catcrawlers.pit.fence." + i, PitHook.FenceRecords[i % PitHook.FenceRecords.Length], m, null);
            if (i % 2 == 0)
                PitHook.Ctx.Meshes.DrawBuilding("pza.catcrawlers.pit.torch." + i, PitHook.TorchRecord,
                    Matrix4x4.CreateScale(PitHook.T("torch_scale", 0.7f)) * Matrix4x4.CreateTranslation(a), null);
        }
    }
}

/// <summary>The windows on Meitou's native UI: panels (plates, wells, forged buttons). Every action is a button.</summary>
static class PitPanel
{
    public const float Width = 700, Height = 300, FightWidth = 600, FightHeight = 132;
    static string s_kind = "", s_age = "";
    static long s_stake, s_fighter;
    static int s_serial = -1;
    static bool s_help, s_wasOpen;
    static PitPhase s_shown;

    /// <summary>Once a frame: the right window for the phase is open (the lobby, or the fight's small one); closing the lobby's window
    /// closes the pit; closing the fight's leaves the fight going.</summary>
    public static void Follow()
    {
        var view = PitHook.View;
        var ui = PitHook.Ctx.Interface;
        bool fighting = view.Phase is PitPhase.Fight or PitPhase.Waiting;
        string want = fighting ? PitHook.FightWindow : PitHook.Window, other = fighting ? PitHook.Window : PitHook.FightWindow;
        if (view.Phase == PitPhase.Closed)
        {
            if (ui.IsWindowOpen(PitHook.Window)) ui.CloseWindow(PitHook.Window);
            if (ui.IsWindowOpen(PitHook.FightWindow)) ui.CloseWindow(PitHook.FightWindow);
            s_serial = -1; s_shown = PitPhase.Closed;
            return;
        }
        if (ui.IsWindowOpen(other)) ui.CloseWindow(other);
        bool open = ui.IsWindowOpen(want);
        if (view.Serial != s_serial || fighting != (s_shown is PitPhase.Fight or PitPhase.Waiting))
        {
            s_serial = view.Serial;
            s_shown = view.Phase;
            s_wasOpen = false;
            if (!open && !ui.OpenWindow(want)) Log.Few("pit.nopanel", "pit: the window did not open (Meitou's own interface is needed)", 2);
            return;
        }
        if (open) s_wasOpen = true;
        else if (s_wasOpen && !fighting) { s_wasOpen = false; PitHook.Send(new PitLeave { Tick = PitHook.Ctx.Tick }); }
    }

    static readonly Vector4 Gold = new(0.87f, 0.73f, 0.42f, 1), Dim = new(0.62f, 0.58f, 0.5f, 1), Red = new(0.85f, 0.35f, 0.28f, 1), Green = new(0.55f, 0.78f, 0.45f, 1);

    public static void Draw(MeitouHudContext ctx, IMeitouCanvas raw, UiRect px)
    {
        var ui = new PanelCanvas(raw);
        var body = ui.Body(px);
        var view = PitHook.View;
        var data = PitHook.Data;
        if (data is null || view.Phase is PitPhase.Fight or PitPhase.Waiting) return;
        long now = PitHook.Ctx.Tick;
        float x0 = body.X + 8, y0 = body.Y + 6, w = body.Width - 16;
        const float sideW = 215, sideH = 172;
        float by = y0 + sideH + 10;

        // the kennel: your dogs' rows and the house dog, one of them picked
        var entries = view.Entries;
        if (entries.Length > 0 && entries.All(e => e.Key != s_fighter)) s_fighter = entries[0].Key;
        ui.Well(new UiRect(x0, y0, sideW, sideH));
        ui.Text(Strings.T("pit.kennel"), x0 + 10, y0 + 6, 13, Gold);
        for (int i = 0; i < entries.Length && i < 6; i++)
        {
            var e = entries[i];
            string label = (e.House ? e.Name + " *" : e.Name) + "  " + e.Record;
            if (ui.Button("dog" + i, new UiRect(x0 + 8, y0 + 28 + i * 23, sideW - 16, 21), label, selected: e.Key == s_fighter,
                    tooltip: Strings.TF(e.House ? "pit.tip.house" : "pit.tip.own", e.Name, e.Rating.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)))) s_fighter = e.Key;
        }
        var mine = entries.FirstOrDefault(e => e.Key == s_fighter);

        float midX = x0 + sideW + 8, midW = w - sideW - 8, y = y0;
        if (s_kind.Length == 0 || data.Kind(s_kind) is null) s_kind = data.Kinds[0].Id;
        if (s_age.Length == 0 || data.Age(s_age) is null) s_age = data.Ages[0].Id;
        if (Array.IndexOf(data.Stakes, s_stake) < 0) s_stake = data.Stakes[0];
        if (view.Phase == PitPhase.Over)
        {
            string end = view.Result switch
            {
                PitResult.Won => Strings.TF("pit.end.won", view.Mine?.Name ?? "", PitOdds.Cats(view.Paid)),
                PitResult.Draw => Strings.T("pit.end.draw"),
                _ => Strings.TF("pit.end.lost", view.Mine?.Name ?? ""),
            };
            ui.Text(end, midX, y, 14, view.Result == PitResult.Won ? Green : view.Result == PitResult.Lost ? Red : Gold);
            y += 24;
        }
        void Row<TItem>(string label, IReadOnlyList<TItem> items, Func<TItem, string> text, Func<TItem, bool> selected, Action<TItem> pick, Func<TItem, bool>? off = null, float h = 28)
        {
            ui.Text(label, midX, y + 6, 12, Dim);
            float lx = midX + 72, bw = (midW - 72 - 5 * (items.Count - 1)) / items.Count;
            for (int i = 0; i < items.Count; i++)
                if (ui.Button(label + i, new UiRect(lx + i * (bw + 5), y, bw, h), text(items[i]), selected: selected(items[i]), disabled: off?.Invoke(items[i]) ?? false)) pick(items[i]);
            y += h + 7;
        }
        Row(Strings.T("pit.pick.kind"), data.Kinds, k => Strings.T("pit.dog." + k.Id), k => k.Id == s_kind, k => s_kind = k.Id);
        Row(Strings.T("pit.pick.age"), data.Ages, a => Strings.T("pit.age." + a.Id), a => a.Id == s_age, a => s_age = a.Id);
        Row(Strings.T("pit.pick.stake"), data.Stakes, PitOdds.Cats, v => v == s_stake, v => s_stake = v, v => v > view.Money);
        float ratio = mine is null ? 0 : PitOdds.Ratio(data.Rules, PitOdds.Pack(data.Rules, data.Kind(s_kind)!, data.Age(s_age)!, 1), MathF.Max(1, mine.Rating));
        ui.Text(Strings.TF("pit.pays.line", PitOdds.Cats(PitOdds.Winnings(s_stake, ratio))) + "    " + Strings.TF("pit.purse", PitOdds.Cats(view.Money)), midX, y + 2, 12, Gold);
        bool can = mine is not null && s_stake <= view.Money;
        if (ui.PaperButton("start", new UiRect(x0, by, 250, 38), view.Phase == PitPhase.Over ? Strings.T("pit.btn.again") : Strings.T("pit.btn.start"), disabled: !can))
            PitHook.Send(new PitStart(s_fighter, s_kind, s_age, s_stake) { Tick = now });
        if (ui.Button("help", new UiRect(x0 + 260, by, 100, 38), "?  " + Strings.T("pit.btn.rules"), selected: s_help)) s_help = !s_help;
        if (ui.Button("leave", new UiRect(x0 + w - 190, by, 190, 38), Strings.T("pit.btn.leave"))) PitHook.Send(new PitLeave { Tick = now });
        bool outmatched = ratio >= 2, lent = entries.All(e => e.House) && mine is not null;
        string note = s_help ? Strings.T("pit.help") : view.Note.Length > 0 ? view.Note
            : (lent ? Strings.TF("pit.lent", mine!.Name) + " " : "") + (outmatched ? Strings.TF("pit.outmatched", mine!.Name) : lent ? "" : Strings.T("pit.safe"));
        WrapText(ui, note, x0, by + 44, w, 11, !s_help && (view.Note.Length > 0 || outmatched) ? Red : Dim);
    }

    static void Side(PanelCanvas ui, UiRect r, PitFighter? f, string id)
    {
        ui.Well(r);
        if (f is null) return;
        ui.Text(f.Record.Length > 0 ? $"{f.Name}  {f.Record}" : f.Name, r.X + 10, r.Y + 6, 13, f.Down ? Dim : Gold);
        if (f.Down) ui.Text(Strings.T("pit.down"), r.X + 10, r.Y + 30, 13, Red);
        else ui.ProgressBar(id, new UiRect(r.X + 10, r.Y + 30, r.Width - 20, 14), f.Health);
    }

    /// <summary>The fight's window: the two dogs' health, the stake, the time left, Call it off. Small: the pit is above it.</summary>
    public static void DrawFight(MeitouHudContext ctx, IMeitouCanvas raw, UiRect px)
    {
        var ui = new PanelCanvas(raw);
        var body = ui.Body(px);
        var view = PitHook.View;
        if (PitHook.Data is null || view.Phase is not (PitPhase.Fight or PitPhase.Waiting)) return;
        float x0 = body.X + 8, y0 = body.Y + 6, w = body.Width - 16, h = body.Height - 12;
        const float sideW = 185;
        Side(ui, new UiRect(x0, y0, sideW, 54), view.Mine, "mine");
        Side(ui, new UiRect(x0 + w - sideW, y0, sideW, 54), view.Other, "other");
        float cx = x0 + sideW + 10;
        ui.Text(view.Phase == PitPhase.Waiting ? Strings.T("pit.coming") : Strings.T("pit.fighting"), cx, y0 + 2, 14, Gold);
        ui.Text(Strings.TF("pit.stake.line", PitOdds.Cats(view.Stake)) + "   " + Strings.TF("pit.pays.short", PitOdds.Cats(PitOdds.Winnings(view.Stake, view.Ratio))), cx, y0 + 24, 11);
        ui.Text(Strings.TF("pit.time.line", (int)MathF.Ceiling(view.Left)), cx, y0 + 40, 11, Dim);
        if (ui.Button("calloff", new UiRect(x0 + (w - 260) / 2, y0 + h - 30, 260, 28), Strings.T("pit.btn.calloff"), danger: true, disabled: view.Phase != PitPhase.Fight))
            PitHook.Send(new PitCallOff { Tick = PitHook.Ctx.Tick });
    }

    internal static void WrapText(PanelCanvas ui, string text, float x, float y, float width, float size, Vector4 colour)
    {
        int perLine = Math.Max(20, (int)(width / (size * 0.5f)));
        var line = new System.Text.StringBuilder();
        foreach (string word in text.Split(' '))
        {
            if (line.Length + word.Length + 1 > perLine) { ui.Text(line.ToString(), x, y, size, colour); y += size + 4; line.Clear(); }
            if (line.Length > 0) line.Append(' ');
            line.Append(word);
        }
        if (line.Length > 0) ui.Text(line.ToString(), x, y, size, colour);
    }
}

/// <summary>The console command `pit` (host thread: only reads what was published and queues commands).</summary>
static class PitConsole
{
    public static string Run(ConsoleCommandContext c)
    {
        var a = c.Arguments.Select(x => x.Trim().ToLowerInvariant()).Where(x => x.Length > 0).ToList();
        string sub = a.Count == 0 ? "status" : a[0];
        var view = PitHook.View;
        switch (sub)
        {
            case "open":
                PitHook.Send(new PitOpen([.. c.Selected], a.Contains("anywhere")) { Tick = c.Tick });
                return "pit open: asked";
            case "start":
            {
                if (a.Count < 5 || !long.TryParse(a[4], out long stake)) return "pit start <fighter: house | 1.. (the status's entries)> <kind> <age> <stake>";
                var entry = a[1] == "house" ? view.Entries.FirstOrDefault(e => e.House) : int.TryParse(a[1], out int n) && n >= 1 && n <= view.Entries.Length ? view.Entries[n - 1] : null;
                if (entry is null) return "pit start: no such fighter (pit status lists them)";
                PitHook.Send(new PitStart(entry.Key, a[2], a[3], stake) { Tick = c.Tick });
                return $"pit start: asked ({entry.Name} against a {a[3]} {a[2]}, {stake})";
            }
            case "survey": PitHook.Send(new PitSurvey { Tick = c.Tick }); return "pit survey: asked (see the log)";
            case "calloff": PitHook.Send(new PitCallOff { Tick = c.Tick }); return "pit calloff: asked";
            case "leave": PitHook.Send(new PitLeave { Tick = c.Tick }); return "pit leave: asked";
            default:
                static string F(PitFighter? f) => f is null ? "none" : $"{f.Name}:{f.Health * 100:0}{(f.Down ? ":down" : "")}";
                string entries = string.Join(";", view.Entries.Select(e => $"{e.Name}:{e.Kind}:{(e.House ? "house" : "own")}:{e.Record}:{e.Rating:0.0}"));
                var ui = PitHook.Ctx.Interface;
                return $"pit: phase={view.Phase} result={view.Result} kind={view.Kind} age={view.Age} stake={view.Stake} ratio={view.Ratio:0.00} paid={view.Paid} money={view.Money} left={view.Left:0} "
                    + $"mine=[{F(view.Mine)}] other=[{F(view.Other)}] kennel=[{entries}] note=[{view.Note}] window={(ui.IsWindowOpen(PitHook.Window) ? "lobby" : ui.IsWindowOpen(PitHook.FightWindow) ? "fight" : "closed")}";
        }
    }
}
