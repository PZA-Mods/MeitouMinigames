// PZA's Cat Crawlers for Meitou: the live arm-wrestling scene. Author: PZA. Licence: GPLv3 or later.
// Shek Arm Wrestling with the REAL characters, seen from above (a player's comment on the painted side view: "the same guy with two
// different coloured arms wrestling himself"; the user: real in-game arms of the respective characters, top-down).
//   SceneSystem   (tick, serial) while a seat's arm-wrestling table is open: where the table stands is fixed (by the player's character,
//                 towards the Shek) and published for the display side; both get a standing idle clip. The simulation is not touched.
//   WrestlePose   (pose modifier, the renderer's workers) draws each one's REAL body at its side of the table (the root bone is placed
//                 there: display only, right shoulders in line), leaning in, lowered until the right elbow rests on the table; the two
//                 wrists are solved together to ONE exact point (two spheres about the elbows with the true forearm lengths, read back
//                 from the renderer's palette each frame: PZA's Active Ragdoll's reach idea) and lean with the bout (SceneLink.Local.Tilt). The arms are the characters' own meshes: race, skin, gear, prosthetics, and the game's own
//                 Strength bulk (Meitou's stat-driven body) all show, with nothing drawn by us.
//   WrestleCamera (camera modifier) holds the camera over the table, looking down, the player at the bottom of the screen
//   Frame         draws the table (the game's own BUILDING record "Small Table") between them
// Every number is a SceneLink.Tune key (`minigames tune <key> <value>`), so the stance can be adjusted in a running game.
// Model space: +Y up, +Z forward, SkeletonRig.SideAxis from the right thigh to the left (+X). Loaded only where ModContext has
// AddPoseModifier and AddCameraModifier (SceneLink in the main mod).
using System.Collections.Concurrent;
using System.Numerics;
using Meitou.Data.Characters;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Carriers;

namespace PZA.CatCrawlers.Scene;

/// <summary>One table's scene: who, where the table stands (its centre on the ground) and the way the player faces.</summary>
sealed record Layout(long Player, long Shek, CharacterId PlayerId, CharacterId ShekId, Vector3 Centre, Vector3 Facing);

public static class SceneHook
{
    internal static volatile Layout[] Layouts = [];
    static ModContext s_ctx = null!;

    public const string TableRecord = "3471-otto.mod";   // BUILDING "Small Table" (the game's own; its mesh is 15.4 x 11.06 x 7.4)

    public static string Register(ModContext ctx)
    {
        s_ctx = ctx;
        ctx.AddSystem("pza.catcrawlers.scene", _ => new SceneSystem(), SystemAnchor.End);
        ctx.AddPoseModifier(new WrestlePose());
        ctx.AddCameraModifier(new WrestleCamera());
        ctx.AddFrame(Frame);
        // pit fighting (PitScene.cs): its own systems; a fault there leaves arm wrestling as it is
        try { Log.Line("pit: " + PitHook.Register(ctx)); }
        catch (Exception e) when (e is not OutOfMemoryException) { Log.Line($"pit: off ({e.GetType().Name}: {e.Message})"); }
        try { Log.Line("race: " + FootHook.Register(ctx)); }
        catch (Exception e) when (e is not OutOfMemoryException) { Log.Line($"race: off ({e.GetType().Name}: {e.Message})"); }
        return "on (the real characters at a table, their arms posed by the bout, the camera overhead)";
    }

    internal static float T(string key, float fallback) => SceneLink.T(key, fallback);

    /// <summary>The bits of a character id as the renderer's draw key carries them (CharacterFeed.DrawKey less its world epoch).</summary>
    internal static long Bits(CharacterId id) => (long)id.Slot << 32 | (uint)id.Generation;
    internal static long BitsOfKey(long key) => (key & ((1L << 56) - 1)) - 1;

    internal static Quaternion YawOf(Vector3 facing) => Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(facing.X, facing.Z));

    /// <summary>Half the distance between the two (root to root, across the table's narrow side) and each one's step to their own left.</summary>
    internal static float Half => T("half", 5.3f);
    internal static float Side => T("side", 1.5f);
    internal static float TableTop => T("table_top", 12.2f);

    static void Frame(ModFrame frame)
    {
        if (!SceneLink.Active) return;
        var layouts = Layouts;
        for (int i = 0; i < layouts.Length; i++)
        {
            var l = layouts[i];
            float k = T("table_scale", 1f);
            var m = Matrix4x4.CreateScale(k) * Matrix4x4.CreateFromQuaternion(YawOf(l.Facing) * Quaternion.CreateFromAxisAngle(Vector3.UnitY, T("table_yaw", 0f)))
                * Matrix4x4.CreateTranslation(l.Centre + new Vector3(0, T("table_y", 0f), 0));
            s_ctx.Meshes.DrawBuilding("pza.catcrawlers.wrestle." + l.Shek, TableRecord, m, null);
        }
    }
}

/// <summary>Stands the two at the table while a seat's arm-wrestling table is open (display only: a drawn pose on an idle clip).</summary>
sealed class SceneSystem : ITickSystem
{
    readonly Dictionary<(CharacterId, CharacterId), Layout> _open = [];
    bool _clipFault;

    public void Inputs(World world, IReadOnlyList<SimCommand> commands)
    {
        var tables = CrawlSystem.WrestleTables(world);
        if (tables.Count == 0 || !SceneLink.Active)
        {
            if (_open.Count > 0) { _open.Clear(); SceneHook.Layouts = []; }
            return;
        }
        var chars = world.Characters;
        bool changed = false;
        foreach (var key in _open.Keys.Where(k => !tables.Any(t => (t.Dealer, t.Player) == k)).ToList()) { _open.Remove(key); changed = true; }
        foreach (var (_, dealer, player) in tables)
        {
            if (!chars.TryResolveNext(dealer, out int ds) || !chars.TryResolveNext(player, out int ps)) continue;
            if (!_open.TryGetValue((dealer, player), out var layout))
            {
                // the table stands where the player's character is, towards the Shek: the player keeps their spot, he comes across
                var p = chars.Next[ps].Position;
                var q = chars.Next[ds].Position;
                var facing = new Vector3(q.X - p.X, 0, q.Z - p.Z);
                facing = facing.LengthSquared() > 1e-4f ? Vector3.Normalize(facing) : Vector3.UnitZ;
                layout = new Layout(SceneHook.Bits(player), SceneHook.Bits(dealer), player, dealer, p + facing * SceneHook.Half, facing);
                _open[(dealer, player)] = layout;
                changed = true;
                Log.Line($"arm wrestling scene: table at {layout.Centre.X:0}, {layout.Centre.Z:0} (player slot {player.Slot}, Shek slot {dealer.Slot})");
            }
            if (_clipFault) continue;
            try
            {
                // a standing idle while the table is open, whatever their task (the pose modifier stands them at the table)
                string clip = "idle_stand_normal";
                if (chars.Cold(ps) is { } pc) pc.ModClip = new ModClip(clip, world.Tick + 2);
                if (chars.Cold(ds) is { } dc) dc.ModClip = new ModClip(clip, world.Tick + 2);
            }
            catch (Exception e) when (e is MissingMemberException or TypeLoadException)
            {
                _clipFault = true;
                Log.Line($"arm wrestling scene: this Meitou has no mod clips ({e.GetType().Name}); they keep the animation of what they were doing");
            }
        }
        if (changed) SceneHook.Layouts = [.. _open.Values];
    }

    public void Schedule(World world) { }
    public void Think(World world, Partition partition) { }
    public void Move(World world, Partition partition) { }
    public void BeforeAct(World world, Partition partition) { }
    public void Act(World world, Partition partition, EffectBuffer effects) { }
    public void Apply(World world, ref Effect effect) { }
    public void SlowWorld(World world) { }
}

/// <summary>The bones a rig needs for the stance, and their binding pose in model space.</summary>
sealed class RigBones
{
    public readonly bool Ok;
    public readonly int Root, Pelvis, Spine, Head, Upper, Fore, Hand;
    public readonly int[] Torso = [];       // the bones that lean with the torso (spines, neck, clavicles)
    public readonly Quaternion[] Bind = []; // by handle: the binding rotation in model space
    public readonly float UpperLength, ForeLength;
    public readonly Vector3 Side;

    public RigBones(SkeletonRig rig)
    {
        int H(string n) => rig.Handle(n) ?? -1;
        Root = H("Bip01"); Pelvis = H("Bip01 Pelvis"); Spine = H("Bip01 Spine"); Head = H("Bip01 Head");
        Upper = H("Bip01 R UpperArm"); Fore = H("Bip01 R Forearm"); Hand = H("Bip01 R Hand");
        if (Root < 0 || Pelvis < 0 || Spine < 0 || Upper < 0 || Fore < 0 || Hand < 0) return;
        Torso = [.. new[] { "Bip01 Spine", "Bip01 Spine1", "Bip01 Spine2", "Bip01 Spine3", "Bip01 Neck", "Bip01 R Clavicle", "Bip01 L Clavicle" }.Select(H).Where(h => h >= 0)];
        Bind = new Quaternion[rig.BoneCount];
        for (int h = 0; h < rig.BoneCount; h++) Bind[h] = Quaternion.Inverse(rig.BindRotationInverse[h]);
        UpperLength = Vector3.Distance(rig.BindPosition[Upper], rig.BindPosition[Fore]);
        ForeLength = Vector3.Distance(rig.BindPosition[Fore], rig.BindPosition[Hand]);
        Side = rig.SideAxis.LengthSquared() > 1e-6f ? Vector3.Normalize(rig.SideAxis) : Vector3.UnitX;
        Ok = UpperLength > 1e-3f && ForeLength > 1e-3f;
    }
}

/// <summary>What the renderer really posed last frame for one character (read back from its skin palette, in the stance's own frame):
/// the true, body-shape-scaled arm (Meitou sizes bones by Strength, height and frame), so the reach is exact, not estimated.</summary>
sealed record Measured(Vector3 Shoulder, float Sink, float Lean, float UpperLength, float ForeLength, float Scale);

/// <summary>The stance. The reach is PZA's Active Ragdoll's arm IK idea (its wall-brace and wound-clutch reaches), rebuilt here on Meitou's
/// public pose modifier alone (no Harmony, no dependency on that mod): a two-bone reach from the true shoulder to an exact wrist point.</summary>
sealed class WrestlePose : IPoseModifier
{
    readonly ConcurrentDictionary<SkeletonRig, RigBones> _rigs = new();
    readonly ConcurrentDictionary<long, Measured> _measured = new();   // by the character id's bits
    readonly ConcurrentDictionary<long, float> _sink = new();          // the sink the last pose used
    int _logged;

    public int Priority => 50;   // after cloth, hair and ragdolls: the stance is the last word on these bones

    static Layout? Find(long key, out bool shek)
    {
        long bits = SceneHook.BitsOfKey(key);
        var layouts = SceneHook.Layouts;
        for (int i = 0; i < layouts.Length; i++)
        {
            if (layouts[i].Player == bits) { shek = false; return layouts[i]; }
            if (layouts[i].Shek == bits) { shek = true; return layouts[i]; }
        }
        shek = false;
        return null;
    }

    public bool NeedsRepose(long characterKey) => SceneLink.Active && Find(characterKey, out _) is not null;

    static Quaternion FromTo(Vector3 a, Vector3 b, Vector3 fallbackAxis)
    {
        float d = Math.Clamp(Vector3.Dot(a, b), -1f, 1f);
        var axis = Vector3.Cross(a, b);
        if (axis.LengthSquared() < 1e-10f) return d > 0 ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(fallbackAxis, MathF.PI);
        return Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.Acos(d));
    }

    static Quaternion Twist(Vector3 axis, float degrees) =>
        degrees == 0 ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(axis, degrees * MathF.PI / 180f);

    /// <summary>The rotation whose frame has <paramref name="along"/> as its first axis and <paramref name="facing"/> (made square to it) as its second.</summary>
    static Quaternion Frame(Vector3 along, Vector3 facing)
    {
        var x = Vector3.Normalize(along);
        var y = facing - x * Vector3.Dot(facing, x);
        y = y.LengthSquared() > 1e-8f ? Vector3.Normalize(y) : Vector3.Normalize(Vector3.Cross(x, MathF.Abs(x.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
        var z = Vector3.Cross(x, y);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1)));
    }

    /// <summary>Is this character's stance shown now, and how far do the arms lean (the bout's balance; a forced lean for tests)?</summary>
    static bool Gripped(Layout layout, out float tilt)
    {
        var local = SceneLink.Local;
        bool mine = local is not null && SceneHook.Bits(local.Player) == layout.Player && SceneHook.Bits(local.Dealer) == layout.Shek;
        float force = SceneHook.T("tilt_force", float.NaN);
        tilt = float.IsFinite(force) ? Math.Clamp(force, -1f, 1f) : mine ? local!.Tilt : 0f;
        return mine && local!.Gripped || float.IsFinite(force);
    }

    /// <summary>Where this one stands at the table: the stance's own frame (the model's axes there) as a world matrix, and its turn.</summary>
    static Matrix4x4 Ideal(Layout layout, bool shek, float scale, out Quaternion yaw)
    {
        var left = Vector3.Cross(Vector3.UnitY, layout.Facing);
        yaw = SceneHook.YawOf(layout.Facing);
        if (shek) yaw *= Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI);
        var at = shek ? layout.Centre + layout.Facing * SceneHook.Half - left * SceneHook.Side : layout.Centre - layout.Facing * SceneHook.Half + left * SceneHook.Side;
        return Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(yaw) * Matrix4x4.CreateTranslation(at);
    }

    /// <summary>From the stance's frame to the model space the character is really drawn in (wherever the simulation has it): a turn and a shift.</summary>
    static bool Carry(Matrix4x4 ideal, Matrix4x4 world, out Quaternion turn, out Vector3 shift)
    {
        turn = Quaternion.Identity;
        shift = default;
        if (!Matrix4x4.Invert(world, out var inverse)) return false;
        var m = ideal * inverse;
        shift = m.Translation;
        var x = Vector3.Normalize(new Vector3(m.M11, m.M12, m.M13));
        var y = Vector3.Normalize(new Vector3(m.M21, m.M22, m.M23));
        var z = Vector3.Normalize(Vector3.Cross(x, y));
        turn = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1)));
        return float.IsFinite(shift.X) && float.IsFinite(turn.W);
    }

    /// <summary>The two wrists in the world: the one point both forearms reach exactly (two spheres about the elbows, radii the TRUE forearm
    /// lengths), turned about the elbows' line by the bout's lean; the palms meet across it.</summary>
    static (Vector3 Player, Vector3 Shek, Vector3 ElbowPlayer, Vector3 ElbowShek) Wrists(Layout layout, float tilt, float forePlayer, float foreShek)
    {
        var up = Vector3.UnitY;
        var f = layout.Facing;
        var l = Vector3.Cross(up, f);
        var mid = layout.Centre + up * SceneHook.TableTop;
        float ez = SceneHook.T("elbow_z", 0.9f), ex = SceneHook.T("elbow_x", 0f), gap = SceneHook.T("palm_gap", 0.28f);
        var elbowP = mid - f * ez + l * ex;
        var elbowS = mid + f * ez - l * ex;
        var c1 = elbowP + l * gap;   // the player's wrist is the clasp less the gap, so its sphere is moved by it
        var c2 = elbowS - l * gap;
        var n = c2 - c1;
        float d = MathF.Max(n.Length(), 1e-3f);
        n /= d;
        float a = forePlayer, b = foreShek;
        float x = Math.Clamp((a * a - b * b + d * d) / (2 * d), -a, a);
        float r = MathF.Sqrt(MathF.Max(a * a - x * x, 0.01f));
        var centre = c1 + n * x;
        var u = up - n * Vector3.Dot(up, n);
        u = u.LengthSquared() > 1e-6f ? Vector3.Normalize(u) : up;
        var v = Vector3.Cross(n, u);
        if (Vector3.Dot(v, l) < 0) v = -v;
        float phi = tilt * SceneHook.T("pin_angle", 78f) * MathF.PI / 180f;
        float floor = mid.Y + SceneHook.T("pin_height", 0.55f);
        var clasp = centre + (u * MathF.Cos(phi) + v * MathF.Sin(phi)) * r;
        for (int i = 0; i < 40 && clasp.Y < floor; i++)   // never through the table: ease the lean back until the hands clear it
        {
            phi *= 0.97f;
            clasp = centre + (u * MathF.Cos(phi) + v * MathF.Sin(phi)) * r;
        }
        return (clasp - l * gap, clasp + l * gap, elbowP, elbowS);
    }

    public BonePose? ResolveBonePose(in PoseModifierContext context, BonePose? current)
    {
        if (context.IsPortrait || !SceneLink.Active) return current;
        if (Find(context.CharacterKey, out bool shek) is not { } layout) return current;
        if (!Gripped(layout, out float tilt)) return current;   // before the grip (and at another player's table): as the game has them

        var rig = context.Rig;
        var b = _rigs.GetOrAdd(rig, static r => new RigBones(r));
        if (!b.Ok) return current;
        float scale = context.Scale > 1e-3f ? context.Scale : 1f;
        var ideal = Ideal(layout, shek, scale, out _);
        if (!Matrix4x4.Invert(ideal, out var toIdeal) || !Carry(ideal, context.World, out var turn, out var shift)) return current;

        long me = shek ? layout.Shek : layout.Player, other = shek ? layout.Player : layout.Shek;
        _measured.TryGetValue(me, out var mine);
        _measured.TryGetValue(other, out var theirs);
        float lean = SceneHook.T("lean", 28f);
        if (mine is not null && (MathF.Abs(mine.Lean - lean) > 0.01f || MathF.Abs(mine.Scale - scale) > 1e-3f)) mine = null;
        float upperLength = mine?.UpperLength ?? b.UpperLength, foreLength = mine?.ForeLength ?? b.ForeLength;
        float foreWorld = foreLength * scale;
        float otherFore = theirs is not null ? theirs.ForeLength * theirs.Scale : foreWorld;

        // the wrists and this one's elbow, exact in the world, then in the stance's frame
        var w = Wrists(layout, tilt, shek ? otherFore : foreWorld, shek ? foreWorld : otherFore);
        var wrist = Vector3.Transform(shek ? w.Shek : w.Player, toIdeal);
        var elbow = Vector3.Transform(shek ? w.ElbowShek : w.ElbowPlayer, toIdeal);

        var side = b.Side;
        var up = Vector3.UnitY;
        // the torso leans in a fixed, moderate angle about the lowest spine bone (the heads stay clear of the hands, seen from above), and the
        // whole body is lowered (knees bent under the table, out of the overhead camera's sight) until the shoulder is exactly an upper
        // arm's length from the elbow on the table: a tall Shek and a short Hiver both rest their elbows on the same table
        var leanQ = Quaternion.CreateFromAxisAngle(side, lean * MathF.PI / 180f);
        var shoulder0 = mine is not null
            ? mine.Shoulder + up * mine.Sink
            : rig.BindPosition[b.Spine] + Vector3.Transform(rig.BindPosition[b.Upper] - rig.BindPosition[b.Spine], leanQ);
        var v = shoulder0 - elbow;
        float flat = MathF.Sqrt(v.X * v.X + v.Z * v.Z);
        float sinkBy = v.Y - (flat < upperLength ? MathF.Sqrt(upperLength * upperLength - flat * flat) : 0f);
        sinkBy = Math.Clamp(sinkBy, -2f / scale, SceneHook.T("drop_max", 7f) / scale) + SceneHook.T("root_y", 0f) / scale;
        _sink[me] = sinkBy;
        var shoulder = shoulder0 - up * sinkBy;

        var pose = new BonePose(rig.BoneCount);
        if (current is not null)
        {
            int n = Math.Min(rig.BoneCount, current.Set.Length);
            Array.Copy(current.Set, pose.Set, n);
            Array.Copy(current.Rotation, pose.Rotation, n);
            Array.Copy(current.Position, pose.Position, n);
        }
        // every rotation is worked out in the stance's frame and carried to where the character really is (turn); the root's position too
        void Set(int h, Quaternion q) { pose.Set[h] = true; pose.Rotation[h] = Quaternion.Normalize(turn * q); }

        Set(b.Root, b.Bind[b.Root]);
        pose.Position[b.Root] = Vector3.Transform(rig.BindPosition[b.Root] - up * sinkBy, turn) + shift;
        Set(b.Pelvis, b.Bind[b.Pelvis]);
        foreach (int h in b.Torso) Set(h, leanQ * b.Bind[h]);
        if (b.Head >= 0) Set(b.Head, Quaternion.CreateFromAxisAngle(side, lean * SceneHook.T("head_lean", 0.35f) * MathF.PI / 180f) * b.Bind[b.Head]);

        // the upper arm from the shoulder to the elbow on the table
        var bindUpper = Vector3.Normalize(rig.BindPosition[b.Fore] - rig.BindPosition[b.Upper]);
        var dirU = elbow - shoulder;
        dirU = dirU.LengthSquared() > 1e-8f ? Vector3.Normalize(dirU) : bindUpper;
        var elbowAt = shoulder + dirU * upperLength;

        // the forearm and hand: along the line to the wrist, the palm facing this one's own left (the way it pushes), tipping over with the
        // lean as a real wrist does; the binding pose hangs the arm down with the palm to the thigh
        var bindFore = Vector3.Normalize(rig.BindPosition[b.Hand] - rig.BindPosition[b.Fore]);
        var dirF = wrist - elbowAt;
        dirF = dirF.LengthSquared() > 1e-8f ? Vector3.Normalize(dirF) : up;
        // An arm wrestler's wrist is bent over the other's hand, so both thumbs stand side by side along the line that halves the angle
        // between the two forearms (flat palms, each hand straight along its own forearm, leave each thumb pointing back at its owner:
        // the user's picture, 2026-12-20). wrist_bend 1 = the fingers square to that line, the thumbs parallel; 0 = straight; 0.6 = the user's choice. The hands
        // turn about the PALMS (hand_reach along the fingers from the wrist), not the wrists: the wrist is drawn back by what the bend
        // moved the palm, or the two bent hands swing past each other.
        var foreP = Vector3.TransformNormal(w.Player - w.ElbowPlayer, toIdeal);
        var foreS = Vector3.TransformNormal(w.Shek - w.ElbowShek, toIdeal);
        var palm = Vector3.Transform(side, FromTo(up, dirF, side));
        var dirH = dirF;
        float bendK = Math.Clamp(SceneHook.T("wrist_bend", 0.6f), 0f, 1f);
        if (bendK > 0 && foreP.LengthSquared() > 1e-8f && foreS.LengthSquared() > 1e-8f)
        {
            var bis = Vector3.Normalize(foreP) + Vector3.Normalize(foreS);
            var across = bis.LengthSquared() > 1e-6f ? dirF - Vector3.Normalize(bis) * Vector3.Dot(dirF, Vector3.Normalize(bis)) : Vector3.Zero;
            if (across.LengthSquared() > 1e-6f)
            {
                var bent = Vector3.Lerp(dirF, Vector3.Normalize(across), bendK);
                bent -= palm * Vector3.Dot(bent, palm);          // the bend is about the palm's own normal
                if (bent.LengthSquared() > 1e-6f)
                {
                    bent = Vector3.Normalize(bent);
                    float reach = SceneHook.T("hand_reach", 0.5f) / scale;
                    var wrist2 = wrist + (dirF - bent) * reach;   // towards where the straight hand had the palm (the forearm keeps its length: both palms come in alike)
                    var dirF2 = wrist2 - elbowAt;
                    if (dirF2.LengthSquared() > 1e-8f)
                    {
                        dirF = Vector3.Normalize(dirF2);
                        palm = Vector3.Transform(side, FromTo(up, dirF, side));
                        bent -= palm * Vector3.Dot(bent, palm);
                        dirH = bent.LengthSquared() > 1e-6f ? Vector3.Normalize(bent) : dirF;
                    }
                }
            }
        }
        // The elbow is a hinge: the upper arm rolls about its own length until the hinge stands square to the plane the arm folds in, or all
        // of the forearm's turn lands on the elbow's skin (a player's comment on the pictures, 2026-12-21: "you need to roll the bicep /
        // upper arm with the bend"; the skeleton has no twist bones). In the binding pose the hinge is the body's side axis. upper_roll 1 =
        // the hinge exactly, 0 = no roll. What the palm still needs after that is the forearm's own turn, shared between the elbow and the
        // wrist (fore_share: the part the wrist takes).
        var aimU = FromTo(bindUpper, dirU, side);
        var hinge = Vector3.Cross(dirF, dirU);
        var foreAxis = palm;
        if (hinge.LengthSquared() > 1e-3f)   // a straight arm has no folding plane
        {
            hinge = Vector3.Normalize(hinge);
            var rolled = Frame(dirU, hinge) * Quaternion.Inverse(Frame(bindUpper, side));
            aimU = Quaternion.Slerp(aimU, rolled, Math.Clamp(SceneHook.T("upper_roll", 1f), 0f, 1f));
            var mixed = Vector3.Lerp(palm, hinge, Math.Clamp(SceneHook.T("fore_share", 0f), 0f, 1f));
            if (mixed.LengthSquared() > 1e-3f) foreAxis = Vector3.Normalize(mixed);
        }
        Set(b.Upper, Twist(dirU, SceneHook.T("tw_upper", 0f)) * aimU * b.Bind[b.Upper]);
        var aim = Frame(dirF, foreAxis) * Quaternion.Inverse(Frame(bindFore, side));
        Set(b.Fore, Twist(dirF, SceneHook.T("tw_fore", 0f)) * aim * b.Bind[b.Fore]);
        var aimH = Frame(dirH, palm) * Quaternion.Inverse(Frame(bindFore, side));
        Set(b.Hand, Twist(dirH, SceneHook.T("tw_hand", 0f)) * aimH * b.Bind[b.Hand]);
        pose.Weight = 1;
        return pose;
    }

    /// <summary>After the skinning: reads this character's true shoulder and arm lengths back from the palette (a bone's matrix carries its
    /// binding position to where it was posed), for the next frame's exact reach. Changes nothing.</summary>
    public void ModifyPalette(in PoseModifierContext context, Span<Matrix4x4> palette)
    {
        if (context.IsPortrait || !SceneLink.Active) return;
        if (Find(context.CharacterKey, out bool shek) is not { } layout || !Gripped(layout, out _)) return;
        var rig = context.Rig;
        if (!_rigs.TryGetValue(rig, out var b) || !b.Ok || palette.Length < rig.BoneCount) return;
        long me = shek ? layout.Shek : layout.Player;
        if (!_sink.TryGetValue(me, out float sinkBy)) return;
        float scale = context.Scale > 1e-3f ? context.Scale : 1f;
        if (!Carry(Ideal(layout, shek, scale, out _), context.World, out var turn, out var shift)) return;
        var shoulder = Vector3.Transform(rig.BindPosition[b.Upper], palette[b.Upper]);
        var elbow = Vector3.Transform(rig.BindPosition[b.Fore], palette[b.Fore]);
        var hand = Vector3.Transform(rig.BindPosition[b.Hand], palette[b.Hand]);
        float upper = Vector3.Distance(shoulder, elbow), fore = Vector3.Distance(elbow, hand);
        // a palette in another space than the model's (or one a later modifier rewrote) gives lengths far from the skeleton's: not used
        if (!(upper > b.UpperLength * 0.6f && upper < b.UpperLength * 1.8f && fore > b.ForeLength * 0.6f && fore < b.ForeLength * 1.8f))
        {
            if (Interlocked.Increment(ref _logged) <= 2) Log.Line($"arm wrestling scene: the palette's arm ({upper:0.00} / {fore:0.00}) is not the skeleton's ({b.UpperLength:0.00} / {b.ForeLength:0.00}): the reach is estimated");
            return;
        }
        var inStance = Vector3.Transform(shoulder - shift, Quaternion.Inverse(turn));
        var next = new Measured(inStance, sinkBy, SceneHook.T("lean", 28f), upper, fore, scale);
        if (!_measured.TryGetValue(me, out var last) || MathF.Abs(last.UpperLength - upper) > 0.01f || MathF.Abs(last.ForeLength - fore) > 0.01f)
            if (Interlocked.Increment(ref _logged) <= 6)
                Log.Line($"arm wrestling scene: {(shek ? "the Shek" : "the player")}'s real arm measured: upper {upper:0.00}, forearm {fore:0.00} (skeleton {b.UpperLength:0.00} / {b.ForeLength:0.00}), scale {scale:0.00}");
        _measured[me] = next;
    }
}

/// <summary>Over the table, looking down, the player at the bottom of the screen: only for this game's own bout.</summary>
sealed class WrestleCamera : ICameraModifier
{
    public int Priority => -50;   // before shakes; a kill-cam of another mod at a lower priority still wins

    public void OnPhotoModeChanged(bool active) { }

    public void ModifyCamera(ref CameraModifierContext context)
    {
        if (!SceneLink.Active || SceneLink.Local is not { } local) return;
        if (context.IsPhotoModeActive || context.IsCinemaActive || context.IsFreeCamera) return;
        long player = SceneHook.Bits(local.Player), shek = SceneHook.Bits(local.Dealer);
        Layout? layout = null;
        foreach (var l in SceneHook.Layouts) if (l.Player == player && l.Shek == shek) { layout = l; break; }
        if (layout is null) return;
        var camera = context.Camera;
        camera.Target = layout.Centre + new Vector3(0, SceneHook.TableTop + SceneHook.T("cam_up", 1.5f), 0);
        camera.Yaw = MathF.Atan2(-layout.Facing.X, -layout.Facing.Z) + SceneHook.T("cam_yaw", 0f) * MathF.PI / 180f;
        camera.Pitch = SceneHook.T("cam_pitch", 75f) * MathF.PI / 180f;
        camera.Distance = SceneHook.T("cam_dist", 19f);
        camera.Roll = 0;
        context.Exclusive = true;
    }
}
