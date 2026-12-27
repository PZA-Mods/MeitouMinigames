// PZA's Minigames for Meitou: the Holy Nation's foot race. Author: PZA. Licence: GPLv3 or later.
// Five REAL characters on a straight track outside Blister Hill: four or five of the Holy Nation's servants made for the race, and in the fifth
// lane one of the player's own if they like. The game moves them (a move order past the finish); the race sets each one's pace through
// the game's own speed caps, always a share of the runner's own top speed (FootCore.cs), so Athletics, load, wounds and hunger count as
// they do everywhere. First over the line wins.
//   FootSystem  (tick, serial) all through queued commands: the runners, the marks, the stake, the race, the payout, the servants leave
//   FootCamera  (camera modifier) from the side while a race is on, the whole pack in view (a character out of view runs on twice the time,
//               the original's rule, which would undo the race)
//   FootTrackside (frame) banners and torches at the start and the finish, the game's own buildings, drawn
//   FootPanel   the windows on Meitou's native UI
// What the lane test of 2026-12-22 taught: an order ends when its walker arrives, so the runners get the race's order behind the line and
// a speed cap of 0 holds them on it; "go" lifts the cap.
using System.Globalization;
using System.Numerics;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay.Ai;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Movement;
using Meitou.Simulation.Population;

namespace PZA.CatCrawlers.Scene;

public sealed record FootOpen(CharacterId[] Selected) : SimCommand;
/// <summary>Another class of servants.</summary>
public sealed record FootPickField(string Field) : SimCommand;
/// <summary>The fifth lane: one of the player's own, or None for a servant.</summary>
public sealed record FootEnter(CharacterId Own) : SimCommand;
public sealed record FootStart(int Lane, long Stake) : SimCommand;
public sealed record FootUrge : SimCommand;
public sealed record FootLeave : SimCommand;

public enum FootPhase { Closed, Lobby, Set, Run, Over }

public sealed record FootRow(string Name, bool Own, bool Here, FootStyle Style, float Top, double Pays, float Share, int Place, double Time, bool Out);
public sealed record FootCandidate(CharacterId Id, string Name);

/// <summary>What the windows, the camera and the trackside read (immutable; swapped whole in the serial step).</summary>
public sealed record FootView(FootPhase Phase, int Serial, FootRow[] Rows, FootCandidate[] Candidates, CharacterId Own, string Field, bool Ready, int Backed, long Stake,
    double Pays, long Paid, bool Void, long Money, string Note, float Wind, float Urging, int Count, double Seconds, Vector3 Focus, float Rise, float Spread, float Yaw, int Races, int Wins)
{
    public static readonly FootView None = new(FootPhase.Closed, 0, [], [], CharacterId.None, "", false, -1, 0, 0, 0, false, 0, "", 0, 0, 0, 0, default, 0, 0, 0, 0, 0);
}

public static class FootHook
{
    internal static ModContext Ctx = null!;
    internal static FootData? Data;
    internal static volatile FootView View = FootView.None;
    /// <summary>The trackside's pieces, once the ground under them is known.</summary>
    internal static volatile (string Record, Matrix4x4 At)[] Props = [];
    public const string Window = "race", RunWindow = "race-run";
    /// <summary>The race master's "Take me to the runners." effect code (PZACatCrawlers.mod).</summary>
    public const int SeeTheRunners = 1004;

    internal static float T(string key, float fallback) => SceneLink.T("race_" + key, fallback);
    internal static void Send(SimCommand c) => Ctx.Enqueue(c);

    public static string Register(ModContext ctx)
    {
        Ctx = ctx;
        string file = Path.Combine(ctx.Folder, "race", "race.json");
        if (!File.Exists(file)) return "off (no race\\race.json in the mod folder)";
        Data = FootData.Parse(File.ReadAllText(file), out string error);
        if (Data is null) return "off (race.json: " + error + ")";
        if (ctx.Data.Find(Data.Record) is not { Type: FcsRecordType.Character } || ctx.Data.Find(Data.Template) is not { Type: FcsRecordType.SquadTemplate })
        {
            Data = null;
            return "off (the runners' records are not in the game's data)";
        }
        ctx.AddSystem("pza.catcrawlers.race", b => new FootSystem(Data, b.Data, b.Find<PopulationSystem>()), SystemAnchor.End);
        // under both names, as the pit's windows (PitHook.Register says why)
        foreach (string prefix in new[] { "", "mod:" + ctx.Id + ":" })
        {
            ctx.MeitouUi.AddPanel(prefix + Window, new MeitouPanelOptions(Strings.T("race.title"), FootPanel.Width, FootPanel.Height, Draggable: true, Closable: true), FootPanel.Draw);
            ctx.MeitouUi.AddPanel(prefix + RunWindow, new MeitouPanelOptions(Strings.T("race.title"), FootPanel.RunWidth, FootPanel.RunHeight, Draggable: true, Closable: true), FootPanel.DrawRun);
        }
        ctx.AddCameraModifier(new FootCamera());
        var t = Data.Tracks[0];
        var (u, v) = Axes(t);
        var post = new Vector2(t.X0, t.Z0) - u * 14 - v * (FootData.Lanes / 2f * Data.Rules.LaneWidth + 16);   // the far side of the line from the camera
        SceneLink.RacePost = (post.X, post.Y);
        ctx.AddDialogueEffect(SeeTheRunners, act =>
        {
            var table = act.World.Characters;
            bool speakerIsPlayer = table.TryResolveNext(act.Speaker, out int s) && table.Cold(s) is { IsPlayer: true };
            var player = speakerIsPlayer ? act.Speaker : act.Target;
            if (Multiplayer.NoTable(act.World) || Seats.OfCharacter(act.World, player) > 0) { Counters.Add("race.talk.multiplayer"); return; }
            Counters.Add("race.talk");
            Send(new FootOpen([player]) { Tick = act.World.Tick + 1 });
        });
        ctx.AddUi(new FootMenu());
        ctx.AddFrame(_ => { FootPanel.Follow(); FootTrackside.Draw(); });
        ctx.AddConsoleCommand("race", "race [status | open | field <class> | enter <n of the status's candidates, 0: a servant> | start <lane 1-5> <stake> | urge | leave]",
            "PZA's Minigames: the Holy Nation's foot race outside Blister Hill", FootConsole.Run);
        return $"on ({FootData.Lanes} lanes, {t.Length:0} units outside {t.Id}; classes {string.Join(" / ", Data.Fields.Select(f => f.Id))}, stakes {string.Join(" / ", Data.Stakes)})";
    }

    /// <summary>Along the track, and across it towards the camera (its +V side, or -V with the data's side -1).</summary>
    internal static (Vector2 U, Vector2 V) Axes(FootTrack t)
    {
        var u = Vector2.Normalize(new Vector2(t.X1 - t.X0, t.Z1 - t.Z0));
        return (u, new Vector2(-u.Y, u.X) * t.Side);
    }
}

/// <summary>The right-click row on the race master.</summary>
public sealed class FootMenu : IUiExtension
{
    public string Id => "pza-catcrawlers-race";
    public void Register(UiRegistration r) => r.AddCharacterMenuVerbs(c =>
    {
        if (c.Target.IsPlayer || c.Target.RecordId != Hosts.RaceMasterRecord || c.Selected.Count == 0 || Multiplayer.Joined()) return [];
        CharacterId[] selected = [.. c.Selected];
        return [new UiMenuVerb(Strings.T("race.menu"), () => FootHook.Send(new FootOpen(selected) { Tick = FootHook.Ctx.Tick }))];
    });
}

/// <summary>The race's side in the world.</summary>
public sealed class FootSystem(FootData data, PopulationData? sites, PopulationSystem? population) : ITickSystem, ICombatEngageFilter, IModSaveData, IWorldReady, IDisposable
{
    public const string Tag = "pza.catcrawlers:race", Cap = "pza.catcrawlers.race";
    const int Lanes = FootData.Lanes, OwnLane = Lanes - 1;   // the fifth lane is the nearest to the camera
    static FootSystem? s_live;

    sealed class Runner
    {
        public CharacterId Id = CharacterId.None;
        public int Platoon = -1;
        public string Name = "";
        public bool Own, Marked;
        public float Athletics, Top, Seen = float.MinValue;
        public byte Speed;
        public float? Road;   // its own road preference, while the race holds it at 0
        public long OrderAt;
        public FootPlan Plan;
    }

    readonly FootTrack _track = data.Tracks[0];
    readonly Vector2 _u = FootHook.Axes(data.Tracks[0]).U, _v = FootHook.Axes(data.Tracks[0]).V;
    readonly Runner?[] _runners = new Runner?[Lanes];
    readonly List<int> _leaving = [];
    readonly List<FootCandidate> _candidates = [];
    FootPhase _phase;
    FootBook? _book;
    FootWind? _wind;
    FootField _field = data.Fields[0];
    int _serial, _backed = -1, _races, _wins, _tries;
    long _stake, _paid, _since, _goAt, _wonAt, _refund, _money = long.MinValue;
    double _pays;
    bool _void, _dirty = true, _propsDone;
    string _note = "";
    double[] _quotes = new double[Lanes];
    readonly float[] _quotedFor = new float[Lanes];

    Vector2 At(int lane, float along) => new Vector2(_track.X0, _track.Z0) + _u * along + _v * ((lane - (Lanes - 1) / 2f) * data.Rules.LaneWidth);
    static int Ticks(float seconds, World world) => Math.Max(1, (int)MathF.Ceiling(seconds / Math.Max(1e-3f, world.TickSeconds)));
    void Note(string text) { _note = text; _dirty = true; }

    // ---- who may fight whom

    /// <summary>The race master fights nobody and only the player fights him; the race's servants fight nobody and nobody fights them.
    /// Asked on any thread; reads what the serial step settled.</summary>
    public bool Allows(World world, in EngageAsk ask)
    {
        if (IsMaster(world, ask.Attacker) || IsMaster(world, ask.Target) && !IsPlayer(world, ask.Attacker)) { Counters.Add("race.master.left_alone"); return false; }
        return !(IsServant(world, ask.Attacker) || IsServant(world, ask.Target));
    }

    static CharacterCold? Cold(World world, CharacterId id) => !id.IsNone && world.Characters.TryResolveNext(id, out int s) ? world.Characters.Cold(s) : null;
    static bool IsMaster(World world, CharacterId id) => string.Equals(Cold(world, id)?.RecordId, Hosts.RaceMasterRecord, StringComparison.Ordinal);
    static bool IsPlayer(World world, CharacterId id) => Cold(world, id) is { IsPlayer: true };
    bool IsServant(World world, CharacterId id) =>
        Cold(world, id) is { IsPlayer: false } c && string.Equals(c.RecordId, data.Record, StringComparison.Ordinal)
        && world.Squads.Find(c.SquadId)?.PlatoonId is { } p && world.Platoons.Find(p) is { } platoon && string.Equals(platoon.ModTag, Tag, StringComparison.Ordinal);

    // ---- the save: a race is not saved; a stake that was on it goes back to its owner

    public void Write(Stream stream)
    {
        using var w = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        FootSave.Write(w, _refund + (_phase is FootPhase.Set or FootPhase.Run && _book?.Winner is null or -1 ? _stake : 0), _races, _wins);
    }

    public void Read(Stream stream)
    {
        using var r = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        bool ok = FootSave.Read(r, out _refund, out _races, out _wins);
        Log.Line(ok ? $"race: the book loaded: {_races} race(s) backed, {_wins} won{(_refund > 0 ? $"; {FootOdds.Cats(_refund)} was on a race when this was saved" : "")}" : "race: the book in the save did not add up (it starts empty)");
    }

    public void Ready(World world, bool fromSave)
    {
        s_live = this;
        foreach (var p in world.Platoons.All.Where(p => !p.Dead && string.Equals(p.ModTag, Tag, StringComparison.Ordinal)).ToList())
        {
            _leaving.Add(p.Id);
            Log.Line($"race: a runner was left in the save (platoon {p.Id}): sent away");
        }
        foreach (var p in world.Platoons.All.Where(p => !p.Dead && string.Equals(p.ModTag, Hosts.RaceMasterAtStack, StringComparison.Ordinal)).ToList())
        {
            _leaving.Add(p.Id);
            Log.Line($"race: the race master of 0.7.0 was at Stack in the save (platoon {p.Id}): sent away; the race is at Blister Hill now");
        }
        Publish(world);
    }

    public void Dispose()
    {
        if (!ReferenceEquals(s_live, this)) return;
        s_live = null;
        FootHook.View = FootView.None;
        FootHook.Props = [];
    }

    // ---- the tick

    public void Inputs(World world, IReadOnlyList<SimCommand> commands)
    {
        for (int i = 0; i < commands.Count; i++)
            switch (commands[i])
            {
                case FootOpen o: Open(world, o); break;
                case FootPickField f: PickField(world, f.Field); break;
                case FootEnter e: Enter(world, e.Own); break;
                case FootStart s: Start(world, s); break;
                case FootUrge: Urge(); break;
                case FootLeave: Leave(world, "left"); break;
            }
        if (_refund > 0 && world.Player.Exists)
        {
            world.Player.Money += _refund;
            Log.Line($"race: {FootOdds.Cats(_refund)} given back: the save was made during a race");
            world.Post(Strings.TF("race.post.refund", FootOdds.Cats(_refund)));
            _refund = 0;
        }
        if (!_propsDone && world.Tick % 90 == 0) Trackside(world);
        if (_phase != FootPhase.Closed) Tend(world);
        if (_dirty || world.Player.Money != _money || _phase is FootPhase.Set or FootPhase.Run || _phase != FootPhase.Closed && world.Tick % 10 == 0) Publish(world);
    }

    void Open(World world, FootOpen o)
    {
        if (_phase is FootPhase.Set or FootPhase.Run) { Counters.Add("race.open.busy"); return; }
        if (!world.Player.Exists) return;
        if (!CrawlSystem.WorldOn) { Counters.Add("race.open.off"); Log.Few("race.off", "race: asked, but the minigames are off in this world (minigames on)", 2); return; }
        var table = world.Characters;
        var line = At(2, 0);
        _candidates.Clear();
        bool near = false;
        for (int s = 0; s < table.HighWater; s++)
        {
            if (table.Cold(s) is not { IsPlayer: true, Medical: { Dead: false, Incapacitated: false } } c) continue;
            var p = table.Next[s].Position;
            if (Vector2.Distance(new(p.X, p.Z), line) > _track.Radius) continue;
            near = true;
            if (_candidates.Count < 4 && FootHook.Ctx.Data.Find(c.RecordId) is not { Type: FcsRecordType.AnimalCharacter })
                _candidates.Add(new FootCandidate(table.IdOf(s), world.Characters.NameOf(table.IdOf(s)).Trim()));
        }
        Dismiss(world);
        _phase = FootPhase.Lobby;
        _serial++;
        _note = "";
        _tries = 0;
        Fresh();
        if (!near)
        {
            Counters.Add("race.open.far");
            Log.Few("race.far", "race: asked for, but nobody of the player's is at the start", 3);
            Note(Strings.T("race.note.far"));
            return;
        }
        Counters.Add("race.open");
        Field(world, CharacterId.None);
    }

    void Fresh() { _book = null; _wind = null; _backed = -1; _stake = _paid = 0; _pays = 0; _void = false; _since = 0; _goAt = 0; _wonAt = 0; _dirty = true; }

    /// <summary>Five new runners come to the start (four, and <paramref name="own"/>).</summary>
    void Field(World world, CharacterId own)
    {
        var dice = new FootDice(world.Seed ^ (ulong)world.Tick * 0x9E3779B97F4A7C15 ^ (ulong)_serial);
        var names = data.Names.OrderBy(_ => dice.Next()).Take(Lanes).ToArray();
        for (int i = 0; i < Lanes; i++)
        {
            float a = _field.Low + (_field.High - _field.Low) * (float)dice.Unit();
            var plan = FootPlan.Draw(data.Rules, dice.Unit(), (uint)(dice.Next() >> 32), dice.Unit());
            if (i == OwnLane && Cold(world, own) is { } c)
            {
                _runners[i] = new Runner { Id = own, Own = true, Name = world.Characters.NameOf(own).Trim(), Speed = c.RunSpeed, Plan = plan };
                Log.Line($"race: lane {i + 1}: the player's own {_runners[i]!.Name}");
                continue;
            }
            _runners[i] = new Runner { Name = names[i], Athletics = a, Plan = plan, Platoon = Spawn(world, i, names[i]) };
        }
        Array.Clear(_quotedFor);
        _since = world.Tick;
        _dirty = true;
    }

    int Spawn(World world, int lane, string name)
    {
        if (population is null || sites is null) return -1;
        int faction = sites.FactionIndex(data.Faction);
        var home = sites.Sites.FirstOrDefault(s => string.Equals(s.Record.Id, _track.Town, StringComparison.Ordinal));
        int id = faction < 0 || home is null ? -1 : population.SpawnPlatoon(world, faction, data.Template, home.Index, At(lane, -34), 0, 5, new SpawnOptions { MaxMembers = 1 });
        if (id < 0 || world.Platoons.Find(id) is not { } platoon)
        {
            Counters.Add("race.spawn_failed");
            Log.Few("race.spawn", $"race: the spawn of {name} failed (template {data.Template}, faction index {faction}, home {(home is null ? "none" : "found")})", 5);
            return -1;
        }
        platoon.ModTag = Tag;
        PopulationSystem.HoldPlatoon(world, id, true);
        Counters.Add("race.spawned");
        return id;
    }

    void PickField(World world, string id)
    {
        if (_phase is not (FootPhase.Lobby or FootPhase.Over) || data.Field(id) is not { } f) return;
        var own = _runners[OwnLane] is { Own: true } r ? r.Id : CharacterId.None;
        _field = f;
        Again(world, own);
    }

    void Enter(World world, CharacterId own)
    {
        if (_phase is not (FootPhase.Lobby or FootPhase.Over)) return;
        if (!own.IsNone && (_candidates.All(c => c.Id != own) || Fit(world, own) < 0)) { Note(Strings.T("race.note.unfit")); return; }
        Again(world, own);
    }

    /// <summary>A new line-up: whoever was here leaves.</summary>
    void Again(World world, CharacterId own)
    {
        Dismiss(world);
        _phase = FootPhase.Lobby;
        _serial++;
        _note = "";
        Fresh();
        Field(world, own);
    }

    /// <summary>The slot of a character that can run; -1 when it is gone, down or carried.</summary>
    static int Fit(World world, CharacterId id) =>
        !id.IsNone && world.Characters.TryResolveNext(id, out int s) && world.Characters.Cold(s) is { Medical: { Dead: false, Incapacitated: false }, CarriedBy.IsNone: true } ? s : -1;

    (float Along, float Off) Where(World world, int slot, int lane)
    {
        var p = world.Characters.Next[slot].Position;
        var d = new Vector2(p.X, p.Z) - At(lane, 0);
        return (Vector2.Dot(d, _u), Vector2.Dot(d, _v));
    }

    void Order(World world, Runner r, int slot, Vector2 to)
    {
        var cold = world.Characters.Cold(slot)!;
        cold.RunSpeed = SpeedMode.Free;
        // the game sends a long trip over the roads: with one beside the track (Blister Hill) the race's order led every runner off its mark to it
        r.Road ??= cold.RoadPreference;
        cold.RoadPreference = 0;
        if (!r.Own && cold.Ai?.Squad is { } mind) mind.ForceSpeed = SpeedMode.Free;   // else a servant's squad holds it at a jog
        var answer = world.GiveOrder(r.Id, TaskType.MoveCusOrdered, point: new Vector3(to.X, world.Walkability.GroundHeight(to.X, to.Y), to.Y));
        if (FootHook.T("trace", 0f) > 0) Log.Line($"race: order {r.Name} to {to.X:0},{to.Y:0} walkable {world.Walkability.IsWalkable(to.X, to.Y)}: {answer}");
        r.OrderAt = world.Tick;
    }

    /// <summary>To the marks, then held on them (a cap of 0; the race's own order is already given). True when standing there.</summary>
    bool Hold(World world, Runner r, int lane, int slot)
    {
        var (along, off) = Where(world, slot, lane);
        if (r.Marked && (along > 12 || MathF.Abs(off) > 9)) r.Marked = false;   // led away: to the marks again
        var caps = world.Characters.Cold(slot)!.SpeedCaps;
        if (!r.Marked)
        {
            caps.Remove(Cap);
            // anywhere behind the line in its own lane will do: from there the race's order takes it straight up to the line
            if (MathF.Abs(off) < 4 && along is > -100 and < -6) { r.Marked = true; Order(world, r, slot, At(lane, _track.Length + 90)); }
            else if (r.OrderAt == 0 || world.Tick - r.OrderAt >= 20)
            {
                // a walker counts as arrived about 8 short of its target, from whatever side it comes: aimed 9 beyond the mark it stops on
                // it, also when it comes in across the lanes
                var back = At(lane, -40);
                var way = back - new Vector2(world.Characters.Next[slot].Position.X, world.Characters.Next[slot].Position.Z);
                Order(world, r, slot, way.Length() < 1 ? At(lane, -70) : back + Vector2.Normalize(way) * 9);
                return false;
            }
            else return false;
        }
        if (world.Tick - r.OrderAt >= 45) Order(world, r, slot, At(lane, _track.Length + 90));   // one that does not move gives its path up
        caps.Set(Cap, along >= -0.5f ? 0 : MathF.Max(3, -along * 3));
        return along is > -2 and < 4 && MathF.Abs(off) < data.Rules.LaneWidth / 2;
    }

    void Tend(World world)
    {
        var table = world.Characters;
        if (FootHook.T("trace", 0f) > 0 && world.Tick % 30 == 0 && _phase is FootPhase.Lobby or FootPhase.Set)
            for (int i = 0; i < Lanes; i++)
                if (_runners[i] is { } r)
                    Log.Line($"race: mark {i + 1} {r.Name} id {r.Id} platoon {r.Platoon} fit {Fit(world, r.Id)} marked {r.Marked} order {r.OrderAt} " + (table.TryResolveNext(r.Id, out int k) && table.Cold(k) is { } d
                        ? $"steps {world.StepTicks(k)} dormant {table.Next[k].Dormant} top {d.TopSpeedNow?.ToString("0.0") ?? "null"} body {d.BodyStepTick} task {(Meitou.Simulation.Movement.CharacterTask)table.Next[k].Task} goal {d.Ai?.Goal} carried {!d.CarriedBy.IsNone} down {d.Medical?.Incapacitated} at {Where(world, k, i)}" : "unresolved"));
        // the servants, as the game makes them
        foreach (var r in _runners)
            if (r is { Own: false, Platoon: >= 0, Id.IsNone: true } && Member(world, r.Platoon) is >= 0 and var s
                && table.TryResolveNext(table.IdOf(s), out _))   // on the tick it is made, one in a reused slot still has the slot's old id
            {
                r.Id = table.IdOf(s);
                if (table.Cold(s)!.Stats is { } st)
                {
                    float born = st[StatsEnumerated.Athletics];
                    st[StatsEnumerated.Athletics] = r.Athletics;
                    Log.Few("race.athletics", $"race: {r.Name}: athletics {born:0.0} -> {st[StatsEnumerated.Athletics]:0.0}, top speed {table.Cold(s)!.TopSpeedNow ?? -1:0.0} as made", 10);
                }
                _dirty = true;
            }
        if (_phase is FootPhase.Lobby or FootPhase.Set) Marks(world);
        else if (_phase is FootPhase.Run or FootPhase.Over) Run(world);
    }

    static int Member(World world, int platoon)
    {
        var table = world.Characters;
        if (world.Platoons.Find(platoon) is null) return -1;
        for (int s = 0; s < table.HighWater; s++)
            if (table.Cold(s) is { IsPlayer: false, Medical: { Dead: false, Incapacitated: false } } c && world.Squads.Find(c.SquadId)?.PlatoonId == platoon) return s;
        return -1;
    }

    void Marks(World world)
    {
        if (_runners.All(r => r is null)) return;
        int ready = 0;
        for (int i = 0; i < Lanes; i++)
        {
            if (_runners[i] is not { } r) continue;
            int s = Fit(world, r.Id);
            if (s < 0)
            {
                if (r.Own) { Note(Strings.T("race.note.unfit")); if (_phase == FootPhase.Set) Void(world, "the player's runner cannot run"); Again(world, CharacterId.None); return; }
                continue;
            }
            r.Top = world.Characters.Cold(s)!.TopSpeedNow ?? 0;
            if (Hold(world, r, i, s)) ready++;
        }
        if (ready == Lanes) _since = world.Tick;
        if (_phase == FootPhase.Set)
        {
            if (ready < Lanes) _goAt = 0;
            else if (_goAt == 0) _goAt = world.Tick + Ticks(3, world);
            else if (world.Tick >= _goAt) { Go(world); return; }
        }
        // never in place: the servants are sent for again once, then the course is closed for now
        if (world.Tick - _since > Ticks(data.Rules.Gather, world))
        {
            Counters.Add("race.gather_timeout");
            Log.Line($"race: only {ready} of {Lanes} stood on the line after {data.Rules.Gather:0} s: " + string.Join("; ", _runners.Select((r, i) => r is null ? "-" : Fit(world, r.Id) is >= 0 and var s
                ? $"{r.Name} {Where(world, s, i).Along:0},{Where(world, s, i).Off:0}" : $"{r.Name} not here")));
            if (_phase == FootPhase.Set) Void(world, "the runners never lined up");
            if (_tries++ == 0) Again(world, CharacterId.None);
            else { Dismiss(world); Fresh(); _phase = FootPhase.Lobby; Note(Strings.T("race.note.norunners")); }
        }
    }

    float[] Tops() => [.. _runners.Select(r => r?.Top ?? 0)];

    void Start(World world, FootStart s)
    {
        if (_phase != FootPhase.Lobby || s.Lane is < 0 or >= Lanes || _runners.Any(r => r is null || Fit(world, r.Id) < 0 || r.Top <= 0)) { Counters.Add("race.start.refused"); return; }
        if (!data.StakeOk(s.Stake, world.Player.Money)) { Counters.Add("race.start.no_stake"); Note(Strings.T("race.note.poor")); return; }
        // whoever enters a runner backs that runner
        _backed = _runners[OwnLane]!.Own ? OwnLane : s.Lane;
        _stake = s.Stake;
        _pays = FootOdds.Quote(data.Rules, Tops(), _backed).Pays;
        world.Player.Money -= s.Stake;
        _phase = FootPhase.Set;
        _since = world.Tick;
        _goAt = 0;
        _note = "";
        _serial++;
        Counters.Add("race.start");
        Log.Line($"race: {FootOdds.Cats(_stake)} on lane {_backed + 1} {_runners[_backed]!.Name} at {_pays.ToString("0.00", CultureInfo.InvariantCulture)}: "
            + string.Join(", ", _runners.Select((r, i) => string.Create(CultureInfo.InvariantCulture, $"{i + 1} {r!.Name} top {r.Top:0.0} {r.Plan.Style} form {r.Plan.Form:0.000}"))));
    }

    void Go(World world)
    {
        _book = new FootBook(_track.Length, Lanes);
        _wind = new FootWind(data.Rules);
        _phase = FootPhase.Run;
        _goAt = world.Tick;
        for (int i = 0; i < Lanes; i++)
        {
            var r = _runners[i]!;
            r.Seen = float.MinValue;
            if (Fit(world, r.Id) is >= 0 and var s) Order(world, r, s, At(i, _track.Length + 90));
        }
        _dirty = true;
        Counters.Add("race.go");
        Log.Line($"race: they're off, at tick {world.Tick}");
    }

    void Urge()
    {
        if (_phase != FootPhase.Run || _wind is null || _book is null || _backed < 0 || _book.Finished(_backed) || _book.IsOut(_backed)) return;
        if (!_wind.Urge()) return;
        Counters.Add("race.urge");
        Log.Few("race.urged", $"race: urged with the wind behind it at {(_wind.Power + 1) / 2:0.00}", 12);
        _dirty = true;
    }

    readonly float[] _along = new float[Lanes];

    void Run(World world)
    {
        if (_book is null || _wind is null) return;
        bool racing = _phase == FootPhase.Run;
        if (racing) _wind.Tick(world.TickSeconds);
        for (int i = 0; i < Lanes; i++)
        {
            _along[i] = float.NaN;
            if (_runners[i] is not { } r) continue;
            int s = Fit(world, r.Id);
            if (s < 0)
            {
                if (racing && !_book.IsOut(i) && !_book.Finished(i)) { _book.Drop(i); Log.Line($"race: {r.Name} (lane {i + 1}) is out at {_book.Along(i):0}"); Counters.Add("race.out"); _dirty = true; }
                continue;
            }
            var (along, off) = Where(world, s, i);
            _along[i] = along;
            var cold = world.Characters.Cold(s)!;
            r.Top = cold.TopSpeedNow ?? r.Top;
            float cap = along >= _track.Length ? MathF.Max(0, (_track.Length + 60 - along) * 1.3f)   // over the line: they slow down and stand
                : r.Top * Math.Min(1, r.Plan.Pace(data.Rules, along / _track.Length) * (i == _backed ? _wind.Factor : 1));
            cold.SpeedCaps.Set(Cap, cap < 4 && along >= _track.Length ? 0 : cap);
            // an order that was lost (a player's click, a path given up) is given again
            if (world.Tick - r.OrderAt >= Ticks(1.5f, world))
            {
                if (along - r.Seen < 15) { Order(world, r, s, At(i, _track.Length + 90)); if (along < _track.Length && r.Seen > 0) Counters.Add("race.reordered"); }
                r.OrderAt = world.Tick;
                r.Seen = along;
            }
            if (racing && world.Tick % 30 == 0 && FootHook.T("trace", 0f) > 0) Log.Line($"race: t {(world.Tick - _goAt) * world.TickSeconds:0.0} lane {i + 1} {along:0.0} off {off:0.0}");
        }
        if (!racing) return;
        _book.Tick(_along, world.TickSeconds);
        if (_book.Winner >= 0 && _wonAt == 0) { _wonAt = world.Tick; Settle(world); }
        if (_wonAt == 0 && (_book.IsOut(_backed) || _book.AllIn || _book.Seconds > data.Rules.TimeLimit))
        {
            Void(world, _book.IsOut(_backed) ? "the backed runner is out" : "nobody finished");
            Over(world);
        }
        else if (_wonAt > 0 && (_book.AllIn || world.Tick - _wonAt > Ticks(data.Rules.After, world))) Over(world);
    }

    void Settle(World world)
    {
        bool won = _book!.Winner == _backed;
        _paid = won ? FootOdds.Payout(_stake, _pays) : 0;
        if (_paid > 0) world.Player.Money += _paid;
        _races++;
        if (won) _wins++;
        string first = _runners[_book.Winner]!.Name, mine = _runners[_backed]!.Name;
        world.Post(won ? Strings.TF("race.post.won", mine, FootOdds.Cats(_paid - _stake)) : Strings.TF("race.post.lost", first, FootOdds.Cats(_stake)));
        Counters.Add(won ? "race.end.Won" : "race.end.Lost");
        Log.Line($"race: {first} (lane {_book.Winner + 1}) wins in {_book.TimeOf(_book.Winner):0.00} s; the stake was on {mine}: {(won ? "won" : "lost")}, paid {FootOdds.Cats(_paid)}, purse {FootOdds.Cats(world.Player.Money)}, urged {_wind!.Urges} times");
        _dirty = true;
    }

    /// <summary>No race: the stake goes back.</summary>
    void Void(World world, string why)
    {
        if (_stake > 0) world.Player.Money += _stake;
        _void = true;
        _paid = _stake;
        Counters.Add("race.void");
        Log.Line($"race: void ({why}): {FootOdds.Cats(_stake)} given back");
        world.Post(Strings.TF("race.post.void", FootOdds.Cats(_stake)));
        _dirty = true;
    }

    void Over(World world)
    {
        _phase = FootPhase.Over;
        _serial++;
        _dirty = true;
        Log.Line("race: over: " + string.Join(", ", _book!.Order().Select((l, k) => string.Create(CultureInfo.InvariantCulture,
            $"{k + 1}. {_runners[l]!.Name} (lane {l + 1}) {(_book.IsOut(l) ? "out" : _book.Finished(l) ? _book.TimeOf(l).ToString("0.00", CultureInfo.InvariantCulture) + " s" : "still running")}"))));
    }

    /// <summary>Everyone is let go: the servants leave the world (SlowWorld), the player's own runner is as it was.</summary>
    void Dismiss(World world)
    {
        for (int i = 0; i < Lanes; i++)
        {
            if (_runners[i] is not { } r) continue;
            if (r.Platoon >= 0) _leaving.Add(r.Platoon);
            if (Cold(world, r.Id) is { } c)
            {
                c.SpeedCaps.Remove(Cap);
                if (r.Own)
                {
                    c.RunSpeed = r.Speed;
                    if (r.Road is { } road) c.RoadPreference = road;
                    // its order ends where it stands
                    if (world.Characters.TryResolveNext(r.Id, out int s) && Fit(world, r.Id) >= 0) world.GiveOrder(r.Id, TaskType.MoveCusOrdered, point: world.Characters.Next[s].Position);
                }
            }
            _runners[i] = null;
        }
    }

    void Leave(World world, string why)
    {
        if (_phase == FootPhase.Closed) return;
        // walking out: before the start the stake comes back, during the race it is lost with it
        if (_phase == FootPhase.Set) Void(world, "left before the start");
        else if (_phase == FootPhase.Run && _wonAt == 0) { _races++; Counters.Add("race.end.Left"); Log.Line($"race: left during the race: {FootOdds.Cats(_stake)} lost"); }
        Dismiss(world);
        Fresh();
        _phase = FootPhase.Closed;
        _serial++;
        Counters.Add("race.closed");
        Log.Line($"race: closed ({why})");
    }

    // ---- what the player sees

    void Trackside(World world)
    {
        if (!world.Player.Exists) return;
        var props = new List<(string, Matrix4x4)>();
        float side = Lanes / 2f * data.Rules.LaneWidth + 8, turn = MathF.Atan2(_v.X, _v.Y);
        void Put(string record, float along, float across, float scale, float yaw)
        {
            var p = At(2, along) + _v * across;
            props.Add((record, Matrix4x4.CreateScale(scale) * Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateTranslation(p.X, world.Walkability.GroundHeight(p.X, p.Y), p.Y)));
        }
        foreach (float along in new[] { 0f, _track.Length })
        {
            Put("43322-changes_otto.mod", along, -side - 6, 1, turn);   // BUILDING banner_holy
            Put("42309-Newwworld.mod", along, -side, 1, turn);          // Holy Street Torch
            Put("42309-Newwworld.mod", along, side, 1, turn);
        }
        for (float along = 250; along < _track.Length - 100; along += 250) Put("42309-Newwworld.mod", along, -side, 1, turn);
        FootHook.Props = [.. props];
        // the ground's height is only sure once someone has been there
        _propsDone = _phase != FootPhase.Closed;
    }

    void Publish(World world)
    {
        _dirty = false;
        _money = world.Player.Money;
        var tops = Tops();
        bool all = tops.All(t => t > 0) && _runners.All(r => r is not null && !r.Id.IsNone);
        if (_phase == FootPhase.Lobby && all && tops.Where((t, i) => MathF.Abs(t - _quotedFor[i]) > 0.05f).Any())
        {
            for (int i = 0; i < Lanes; i++) _quotes[i] = FootOdds.Quote(data.Rules, tops, i).Pays;
            tops.CopyTo(_quotedFor, 0);
        }
        float first = float.MinValue, last = float.MaxValue, up = 0;
        int n = 0;
        var rows = new FootRow[Lanes];
        for (int i = 0; i < Lanes; i++)
        {
            if (_runners[i] is not { } r) { rows[i] = new FootRow("", false, false, FootStyle.Steady, 0, 0, 0, 0, 0, false); continue; }
            bool fin = _book?.Finished(i) == true, gone = _book?.IsOut(i) == true;
            float share = 0;
            if (Fit(world, r.Id) is >= 0 and var s)
            {
                float along = Where(world, s, i).Along;
                share = Math.Clamp(along / _track.Length, 0, 1);
                if (!gone && (!fin || _phase == FootPhase.Over)) { first = MathF.Max(first, along); last = MathF.Min(last, along); up += world.Characters.Next[s].Position.Y; n++; }
            }
            if (fin) share = 1;
            rows[i] = new FootRow(r.Name, r.Own, !r.Id.IsNone, r.Plan.Style, r.Top, _quotes[i], share, _book?.Place(i) ?? 0, fin ? _book!.TimeOf(i) : 0, gone);
        }
        if (n == 0) (first, last) = (_book?.Winner >= 0 ? _track.Length : 0, _book?.Winner >= 0 ? _track.Length : 0);
        if (_phase is FootPhase.Lobby or FootPhase.Set) (first, last, n) = (0, 0, 0);
        var mid = At(2, (first + last) / 2);
        var focus = new Vector3(mid.X, n > 0 ? up / n : world.Walkability.GroundHeight(mid.X, mid.Y), mid.Y);
        // the ground under the camera's own target, which the game keeps on it: how far it is over the pack
        var aim = mid + _v * FootCamera.Near(FootCamera.Far(first - last));
        float rise = world.Walkability.GroundHeight(aim.X, aim.Y) - focus.Y;
        int count = _phase == FootPhase.Set && _goAt > 0 ? Math.Max(1, (int)MathF.Ceiling((_goAt - world.Tick) * world.TickSeconds)) : 0;
        FootHook.View = new FootView(_phase, _serial, rows, [.. _candidates], _runners[OwnLane] is { Own: true } own ? own.Id : CharacterId.None, _field.Id, all, _backed, _stake, _pays, _paid, _void,
            _money, _note, _wind?.Level ?? 0, _wind?.Left ?? 0, count, _book?.Seconds ?? 0, focus, rise, first - last, MathF.Atan2(_v.X, _v.Y), _races, _wins);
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
            if (world.Platoons.Find(p) is { Dead: false } && !(population?.DespawnPlatoon(world, p) ?? false)) { Log.Few("race.leaving", $"race: platoon {p} cannot leave yet; tried again", 3); continue; }
            Counters.Add("race.despawned");
            _leaving.RemoveAt(i);
        }
    }
}

/// <summary>At the start while the race is open (a servant far from the view is hardly simulated: it would not come to the line), then from the side, the runners going across the screen above the small window; wider as the pack spreads. The free camera, the
/// cinema and photo mode are left alone; `minigames tune race_cam_off 1` turns it off.</summary>
sealed class FootCamera : ICameraModifier
{
    Vector3 _at;
    float _far, _tilt;

    internal static float Far(float spread) => FootHook.T("cam_dist", 125f) + MathF.Max(0, spread - 80) * FootHook.T("cam_spread", 0.8f);
    internal static float Near(float far) => far * FootHook.T("cam_near", 0.85f);

    /// <summary>The pitch at which the pack, <paramref name="near"/> beyond the target and <paramref name="rise"/> below it, stands
    /// <paramref name="up"/> over the middle of the screen: p - atan((far sin p + rise) / (near + far cos p)) = up, which grows with p.</summary>
    static float Tilt(float far, float near, float rise, float up)
    {
        float low = 9 * MathF.PI / 180f, high = 62 * MathF.PI / 180f;
        for (int i = 0; i < 24; i++)
        {
            float p = (low + high) / 2;
            if (p - MathF.Atan2(far * MathF.Sin(p) + rise, near + far * MathF.Cos(p)) < up) low = p; else high = p;
        }
        return (low + high) / 2;
    }
    bool _on;

    public int Priority => -41;
    public void OnPhotoModeChanged(bool active) { }

    public void ModifyCamera(ref CameraModifierContext context)
    {
        var view = FootHook.View;
        if (view.Phase == FootPhase.Closed || !SceneLink.Running || FootHook.T("cam_off", 0f) > 0) { _on = false; return; }
        if (context.IsPhotoModeActive || context.IsCinemaActive || context.IsFreeCamera) return;
        float far = Far(view.Spread), near = Near(far);
        // the target lies on the ground between the pack and the camera, so the pack runs in the upper part of the screen, above the window
        var want = view.Focus + new Vector3(MathF.Sin(view.Yaw) * near, view.Rise, MathF.Cos(view.Yaw) * near);
        float tilt = Tilt(far, near, view.Rise, FootHook.T("cam_up", 8.7f) * MathF.PI / 180f);
        if (!float.IsFinite(want.X + want.Y + want.Z + far)) return;
        if (!_on) (_on, _at, _far, _tilt) = (true, want, far, tilt);
        float k = 1 - MathF.Exp(-(float)Math.Clamp(context.DeltaTime, 0.0, 0.25) * FootHook.T("cam_ease", 6f));
        _at = Vector3.Lerp(_at, want, k);
        _far += (far - _far) * k;
        _tilt += (tilt - _tilt) * k;
        var camera = context.Camera;
        camera.Target = _at;
        camera.Yaw = view.Yaw;
        camera.Pitch = _tilt;
        camera.Distance = _far;
        camera.Roll = 0;
        context.FieldOfViewOverride = FootHook.T("cam_fov", 34f) * MathF.PI / 180f;
        context.Exclusive = true;
    }
}

/// <summary>Banners and torches of the Holy Nation at the start and the finish, a torch every 250 along the far side (display only).</summary>
static class FootTrackside
{
    public static void Draw()
    {
        if (!SceneLink.Running || FootHook.T("props_off", 0f) > 0) return;
        var props = FootHook.Props;
        for (int i = 0; i < props.Length; i++) FootHook.Ctx.Meshes.DrawBuilding("pza.catcrawlers.race." + i, props[i].Record, props[i].At, null);
    }
}

/// <summary>The windows on Meitou's native UI. Every action is a button.</summary>
static class FootPanel
{
    public const float Width = 720, Height = 352, RunWidth = 600, RunHeight = 176;
    static int s_lane, s_serial = -1;
    static long s_stake;
    static bool s_help, s_wasOpen, s_running;
    static readonly Vector4 Gold = new(0.87f, 0.73f, 0.42f, 1), Dim = new(0.62f, 0.58f, 0.5f, 1), Red = new(0.85f, 0.35f, 0.28f, 1), Green = new(0.55f, 0.78f, 0.45f, 1), Plain = new(0.86f, 0.83f, 0.76f, 1);
    static string N(double v, string f) => v.ToString(f, CultureInfo.InvariantCulture);

    /// <summary>Once a frame: the right window for the phase is open. Closing the big one closes the race; closing the small one leaves it running.</summary>
    public static void Follow()
    {
        var view = FootHook.View;
        var ui = FootHook.Ctx.Interface;
        bool running = view.Phase is FootPhase.Set or FootPhase.Run;
        string want = running ? FootHook.RunWindow : FootHook.Window, other = running ? FootHook.Window : FootHook.RunWindow;
        if (view.Phase == FootPhase.Closed)
        {
            if (ui.IsWindowOpen(FootHook.Window)) ui.CloseWindow(FootHook.Window);
            if (ui.IsWindowOpen(FootHook.RunWindow)) ui.CloseWindow(FootHook.RunWindow);
            s_serial = -1;
            return;
        }
        if (ui.IsWindowOpen(other)) ui.CloseWindow(other);
        bool open = ui.IsWindowOpen(want);
        if (s_serial < 0 || running != s_running || view.Serial != s_serial && !s_wasOpen)
        {
            (s_serial, s_running, s_wasOpen) = (view.Serial, running, false);
            if (!open && !ui.OpenWindow(want)) Log.Few("race.nopanel", "race: the window did not open (Meitou's own interface is needed)", 2);
            return;
        }
        s_serial = view.Serial;
        if (open) s_wasOpen = true;
        else if (s_wasOpen && !running) { s_wasOpen = false; FootHook.Send(new FootLeave { Tick = FootHook.Ctx.Tick }); }
    }

    public static void Draw(MeitouHudContext ctx, IMeitouCanvas raw, UiRect px)
    {
        var ui = new PanelCanvas(raw);
        var body = ui.Body(px);
        var view = FootHook.View;
        if (FootHook.Data is not { } data || view.Phase is not (FootPhase.Lobby or FootPhase.Over)) return;
        long now = FootHook.Ctx.Tick;
        float x0 = body.X + 8, y = body.Y + 6, w = body.Width - 16;
        bool over = view.Phase == FootPhase.Over;
        if (Array.IndexOf(data.Stakes, s_stake) < 0) s_stake = data.Stakes[0];
        if (!view.Own.IsNone) s_lane = FootData.Lanes - 1;

        // the five: over, in the order they came in
        ui.Well(new UiRect(x0, y, w, 146));
        int[] order = [.. Enumerable.Range(0, view.Rows.Length)];
        if (over) order = [.. order.OrderBy(i => view.Rows[i].Place)];
        for (int k = 0; k < order.Length; k++)
        {
            int i = order[k];
            var r = view.Rows[i];
            float ry = y + 7 + k * 27;
            if (r.Name.Length == 0) continue;
            string name = (over ? $"{r.Place}.  " : $"{i + 1}   ") + r.Name + (r.Own ? "  " + Strings.T("race.yours") : "");
            if (over)
            {
                ui.Text(name, x0 + 14, ry + 5, 13, i == view.Backed ? Gold : Plain);
                ui.Text(r.Out ? Strings.T("race.out") : r.Time > 0 ? Strings.TF("race.time", N(r.Time, "0.00")) : Strings.T("race.running"), x0 + 300, ry + 5, 12, r.Out ? Red : Dim);
                if (i == view.Backed) ui.Text(Strings.TF("race.backed", FootOdds.Cats(view.Stake)), x0 + 440, ry + 5, 12, Gold);
                continue;
            }
            if (ui.Button("lane" + i, new UiRect(x0 + 8, ry, 210, 24), name, selected: i == s_lane, disabled: !view.Own.IsNone && i != FootData.Lanes - 1)) s_lane = i;
            if (!r.Here || r.Top <= 0) { ui.Text(Strings.T("race.coming"), x0 + 232, ry + 5, 12, Dim); continue; }
            ui.Text(Strings.TF("race.speed", N(r.Top, "0")), x0 + 232, ry + 5, 12, Plain);
            ui.Text(Strings.T("race.style." + r.Style.ToString().ToLowerInvariant()), x0 + 330, ry + 5, 12, Dim);
            if (view.Ready) ui.Text(Strings.TF("race.pays", FootOdds.Cats(FootOdds.Payout(s_stake, r.Pays))), x0 + 540, ry + 5, 12, i == s_lane ? Gold : Plain);
        }
        y += 154;

        void Row<TItem>(string label, IReadOnlyList<TItem> items, Func<TItem, string> text, Func<TItem, bool> selected, Action<TItem> pick, Func<TItem, bool>? off = null)
        {
            ui.Text(label, x0 + 4, y + 6, 12, Dim);
            float lx = x0 + 110, bw = (w - 110 - 5 * (items.Count - 1)) / items.Count;
            for (int i = 0; i < items.Count; i++)
                if (ui.Button(label + i, new UiRect(lx + i * (bw + 5), y, bw, 26), text(items[i]), selected: selected(items[i]), disabled: off?.Invoke(items[i]) ?? false)) pick(items[i]);
            y += 31;
        }
        Row(Strings.T("race.pick.field"), data.Fields, f => Strings.T("race.field." + f.Id), f => f.Id == view.Field, f => FootHook.Send(new FootPickField(f.Id) { Tick = now }));
        FootCandidate[] fifth = [new FootCandidate(CharacterId.None, Strings.T("race.servant")), .. view.Candidates];
        Row(Strings.T("race.pick.fifth"), fifth, c => c.Name, c => c.Id == view.Own, c => { if (c.Id != view.Own || over) FootHook.Send(new FootEnter(c.Id) { Tick = now }); });
        Row(Strings.T("race.pick.stake"), data.Stakes, FootOdds.Cats, v => v == s_stake, v => s_stake = v, v => v > view.Money);

        if (over)
        {
            if (ui.PaperButton("again", new UiRect(x0, y + 2, 260, 36), Strings.T("race.btn.again"))) FootHook.Send(new FootEnter(view.Own) { Tick = now });
        }
        else if (ui.PaperButton("start", new UiRect(x0, y + 2, 260, 36), Strings.T("race.btn.start"), disabled: !view.Ready || s_stake > view.Money))
            FootHook.Send(new FootStart(s_lane, s_stake) { Tick = now });
        if (ui.Button("help", new UiRect(x0 + 268, y + 2, 100, 36), "?  " + Strings.T("race.btn.rules"), selected: s_help)) s_help = !s_help;
        ui.Text(Strings.TF("race.purse", FootOdds.Cats(view.Money)), x0 + 384, y + 6, 12, Gold);
        ui.Text(Strings.TF("race.record", view.Wins, view.Races), x0 + 384, y + 22, 11, Dim);
        if (ui.Button("leave", new UiRect(x0 + w - 150, y + 2, 150, 36), Strings.T("race.btn.leave"))) FootHook.Send(new FootLeave { Tick = now });
        y += 44;
        bool won = over && !view.Void && view.Paid > 0;
        string note = s_help ? Strings.T("race.help") : view.Note.Length > 0 ? view.Note
            : !over ? Strings.T(view.Own.IsNone ? "race.hint" : "race.hint.own")
            : view.Void ? Strings.T("race.end.void") : won ? Strings.TF("race.end.won", view.Rows[view.Backed].Name, FootOdds.Cats(view.Paid))
            : Strings.TF("race.end.lost", view.Rows[order[0]].Name);
        PitPanel.WrapText(ui, note, x0, y, w, 11, s_help ? Dim : view.Note.Length > 0 ? Red : over ? won ? Green : view.Void ? Gold : Red : Dim);
    }

    /// <summary>During the race: a bar a runner, and the one thing to do.</summary>
    public static void DrawRun(MeitouHudContext ctx, IMeitouCanvas raw, UiRect px)
    {
        var ui = new PanelCanvas(raw);
        var body = ui.Body(px);
        var view = FootHook.View;
        if (view.Phase is not (FootPhase.Set or FootPhase.Run)) return;
        float x0 = body.X + 8, y = body.Y + 4, w = body.Width - 16;
        for (int i = 0; i < view.Rows.Length; i++)
        {
            var r = view.Rows[i];
            var colour = i == view.Backed ? Gold : Plain;
            ui.Text($"{i + 1}  {r.Name}", x0 + 2, y, 12, r.Out ? Dim : colour);
            ui.ProgressBar("run" + i, new UiRect(x0 + 130, y + 3, w - 190, 9), r.Share);
            ui.Text(r.Out ? Strings.T("race.out") : view.Phase == FootPhase.Set ? "" : r.Place.ToString(CultureInfo.InvariantCulture), x0 + w - 48, y, 12, colour);
            y += 17;
        }
        y += 5;
        string line = view.Phase == FootPhase.Set ? view.Count > 0 ? Strings.TF("race.count", view.Count) : Strings.T("race.lining") : Strings.TF("race.clock", N(view.Seconds, "0.0"));
        ui.Text(line, x0 + 2, y, 13, Gold);
        ui.Text(Strings.TF("race.on", FootOdds.Cats(view.Stake), FootOdds.Cats(FootOdds.Payout(view.Stake, view.Pays))), x0 + 2, y + 18, 11, Dim);
        bool can = view.Phase == FootPhase.Run && view.Urging <= 0 && view.Backed >= 0 && !view.Rows[view.Backed].Out && view.Rows[view.Backed].Share < 1;
        ui.Text(Strings.T("race.wind"), x0 + 218, y + 1, 11, Dim);
        ui.ProgressBar("wind", new UiRect(x0 + 218, y + 18, 150, 11), view.Phase == FootPhase.Run ? view.Wind : 0);
        if (ui.PaperButton("urge", new UiRect(x0 + w - 200, y - 1, 200, 34), Strings.T(view.Urging > 0 ? "race.urging" : "race.btn.urge"), disabled: !can)) FootHook.Send(new FootUrge { Tick = FootHook.Ctx.Tick });
    }
}

/// <summary>The console command `race` (host thread: only reads what was published and queues commands).</summary>
static class FootConsole
{
    public static string Run(ConsoleCommandContext c)
    {
        var a = c.Arguments.Select(x => x.Trim().ToLowerInvariant()).Where(x => x.Length > 0).ToList();
        string sub = a.Count == 0 ? "status" : a[0];
        var view = FootHook.View;
        switch (sub)
        {
            case "open": FootHook.Send(new FootOpen([.. c.Selected]) { Tick = c.Tick }); return "race open: asked";
            case "field" when a.Count > 1: FootHook.Send(new FootPickField(a[1]) { Tick = c.Tick }); return "race field: asked";
            case "enter" when a.Count > 1 && int.TryParse(a[1], out int n) && n >= 0 && n <= view.Candidates.Length:
                FootHook.Send(new FootEnter(n == 0 ? CharacterId.None : view.Candidates[n - 1].Id) { Tick = c.Tick }); return "race enter: asked";
            case "start" when a.Count > 2 && int.TryParse(a[1], out int lane) && long.TryParse(a[2], out long stake):
                FootHook.Send(new FootStart(lane - 1, stake) { Tick = c.Tick }); return "race start: asked";
            case "urge": FootHook.Send(new FootUrge { Tick = c.Tick }); return "race urge: asked";
            case "leave": FootHook.Send(new FootLeave { Tick = c.Tick }); return "race leave: asked";
            case "status":
                var ui = FootHook.Ctx.Interface;
                string rows = string.Join(";", view.Rows.Select(r => string.Create(CultureInfo.InvariantCulture, $"{r.Name}:{(r.Own ? "own" : "servant")}:{r.Style}:{r.Top:0.0}:{r.Pays:0.00}:{r.Share:0.000}:{r.Place}:{r.Time:0.00}:{(r.Out ? "out" : r.Here ? "here" : "coming")}")));
                return string.Create(CultureInfo.InvariantCulture, $"race: phase={view.Phase} ready={(view.Ready ? 1 : 0)} field={view.Field} backed={view.Backed + 1} stake={view.Stake} pays={view.Pays:0.00} paid={view.Paid} void={(view.Void ? 1 : 0)} money={view.Money} ")
                    + string.Create(CultureInfo.InvariantCulture, $"wind={view.Wind:0.00} urging={view.Urging:0.0} seconds={view.Seconds:0.00} record={view.Wins}/{view.Races} rows=[{rows}] candidates=[{string.Join(";", view.Candidates.Select(x => x.Name))}] note=[{view.Note}] ")
                    + $"window={(ui.IsWindowOpen(FootHook.Window) ? "lobby" : ui.IsWindowOpen(FootHook.RunWindow) ? "run" : "closed")}";
            default: return "race [status | open | field <class> | enter <n, 0: a servant> | start <lane 1-5> <stake> | urge | leave]";
        }
    }
}
