// PZA's Minigames for Meitou: a bitten pit dog shows it. Author: PZA. Licence: GPLv3 or later.
// The game's animals never flinch: a dog that is bitten plays nothing. In the pit it plays one of three reactions captured from video
// (mod\anim\pza_pit_dogs.skeleton): caught by the neck, torn back, knocked back low. Animation only (Meitou's "combat moves"): no damage, no
// stun, and the dog's own attack always comes first, so the fight's result is the game's as before (a knock-back does move the dog).
//   Bitten   (IHealthChangeObserver, serial) notes the worst part hit this tick
//   Tick     (serial) starts the reaction as soon as the game plays nothing of the dog's own, or lets it go after WaitSeconds
//   Move     (the animation's parallel step) reads the immutable Play set by Tick
using Meitou.Data.Gameplay.Combat;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Combat;

namespace PZA.CatCrawlers.Scene;

sealed class PitHurt
{
    /// <summary>The reactions' clips, their length as captured and how much faster they play (a fight's pace; the game's own bites take 0.8 s).</summary>
    static readonly (string Clip, float Seconds, float Speed)[] s_clips =
        [("pza_dog_hit_torn", 1.50f, 1.7f), ("pza_dog_hit_caught", 1.50f, 1.6f), ("pza_dog_hit_recoil", 1.79f, 1.7f)];
    /// <summary>A bite waits this long for the dog's own swing to end; after a reaction the dog is left alone for Rest.</summary>
    const float WaitSeconds = 0.35f, Rest = 0.8f;

    sealed record Play(CharacterId Id, CombatTechnique Technique, long Start, int Ticks);

    sealed class Side { public CharacterId Id = CharacterId.None; public float Hit; public long HitAt = long.MinValue, FreeAt; public int Last = -1; public volatile Play? Now; }

    readonly CombatSystem? _combat;
    readonly CombatTechnique?[] _moves;
    readonly Side[] _sides = [new(), new()];
    /// <summary>What was played in this fight, by clip: the dogs' attacks (each counted once) and the reactions.</summary>
    readonly SortedDictionary<string, int> _played = new(StringComparer.Ordinal);
    /// <summary>How far apart the two stood (centre to centre, units) as each attack began, by clip.</summary>
    readonly SortedDictionary<string, float> _apart = new(StringComparer.Ordinal);
    readonly string?[] _attack = new string?[2];
    readonly float[] _attackAt = new float[2];

    public PitHurt(CombatSystem? combat)
    {
        _combat = combat;
        _moves = [.. s_clips.Select(c => combat?.Techniques.FirstOrDefault(t => t.AnimName == c.Clip))];
        Log.Line($"pit: {_moves.Count(m => m is not null)} of {_moves.Length} hit reactions found");
    }

    public void Begin(CharacterId mine, CharacterId other)
    {
        Clear();
        _sides[0].Id = mine;
        _sides[1].Id = other;
    }

    public void Clear()
    {
        foreach (var s in _sides) { s.Id = CharacterId.None; s.Hit = 0; s.HitAt = long.MinValue; s.FreeAt = 0; s.Last = -1; s.Now = null; }
        _played.Clear();
        _apart.Clear();
        Array.Clear(_attack);
    }

    public string Summary => _played.Count == 0 ? "nothing" : string.Join(", ", _played.Select(p => $"{p.Key} x{p.Value}" + (_apart.TryGetValue(p.Key, out float d) ? $" (from {d / p.Value:0})" : "")));

    public void Bitten(CharacterId id, float amount, long tick)
    {
        foreach (var s in _sides)
            if (!s.Id.IsNone && s.Id == id)
            {
                if (s.HitAt != tick) s.Hit = 0;
                s.Hit = MathF.Max(s.Hit, amount);
                s.HitAt = tick;
            }
    }

    void Count(string what) => _played[what] = _played.GetValueOrDefault(what) + 1;

    float Apart(World world)
    {
        var table = world.Characters;
        return table.TryResolveNext(_sides[0].Id, out int a) && table.TryResolveNext(_sides[1].Id, out int b) ? System.Numerics.Vector3.Distance(table.Next[a].Position, table.Next[b].Position) : 0;
    }

    public void Tick(World world)
    {
        if (_combat is null) return;
        float dt = Math.Max(1e-3f, world.TickSeconds);
        for (int i = 0; i < 2; i++)
        {
            var s = _sides[i];
            if (s.Id.IsNone) continue;
            var playing = _combat.Playing(s.Id, world.Tick);
            if (PitHook.T("hurt_trace", 0f) > 0 && world.Characters.TryResolveNext(s.Id, out int slot))   // for the headless film: what each dog plays, and where
            {
                var at = world.Characters.Next[slot].Position;
                Log.Line(FormattableString.Invariant($"pit trace {world.Tick} {i} {(playing is { } q ? q.Technique.AnimName : "-")} {playing?.Progress ?? 0:0.00} hurt={s.Now?.Technique.AnimName ?? "-"} at {at.X:0.0} {at.Z:0.0}"));
            }
            if (playing is { IsAttack: true } a) { if (_attack[i] != a.Technique.AnimName || a.Progress < _attackAt[i]) { Count(a.Technique.AnimName); _apart[a.Technique.AnimName] = _apart.GetValueOrDefault(a.Technique.AnimName) + Apart(world); } (_attack[i], _attackAt[i]) = (a.Technique.AnimName, a.Progress); }
            else _attack[i] = null;
            if (s.Now is { } now && world.Tick >= now.Start + now.Ticks) s.Now = null;
            if (s.HitAt == long.MinValue) continue;
            if ((world.Tick - s.HitAt) * dt > WaitSeconds) { s.HitAt = long.MinValue; Counters.Add("pit.hurt.busy"); continue; }
            if (world.Tick < s.FreeAt) { s.HitAt = long.MinValue; Counters.Add("pit.hurt.resting"); continue; }
            if (_combat.ModMoveBlockOf(world, s.Id) != ModMoveBlock.None) continue;
            int pick = Pick(s, i, world.Tick);
            s.HitAt = long.MinValue;
            if (pick < 0) continue;
            int ticks = Math.Max(2, (int)MathF.Round(s_clips[pick].Seconds / (s_clips[pick].Speed * PitHook.T("hurt_speed", 1f)) / dt));
            s.Now = new Play(s.Id, _moves[pick]!, world.Tick, ticks);
            s.FreeAt = world.Tick + ticks + (long)(PitHook.T("hurt_rest", Rest) / dt);
            s.Last = pick;
            Count(s_clips[pick].Clip);
            Counters.Add("pit.hurt." + s_clips[pick].Clip);
        }
    }

    /// <summary>A different one each time; which of the other two comes from the bite itself, so every machine picks the same.</summary>
    int Pick(Side s, int side, long tick)
    {
        uint h = (uint)(tick * 2654435761L) ^ (uint)(s.Hit * 97) ^ (uint)side * 40503u;
        for (int k = 0; k < _moves.Length; k++)
        {
            int p = (int)((h / 7 + (uint)k) % (uint)_moves.Length);
            if (p != s.Last && _moves[p] is not null) return p;
        }
        return -1;
    }

    public CombatMove? Move(CharacterId id, long tick)
    {
        foreach (var s in _sides)
            if (s.Now is { } p && p.Id == id && tick >= p.Start && tick < p.Start + p.Ticks) return new CombatMove(p.Technique, (tick - p.Start) / (float)p.Ticks);
        return null;
    }
}
