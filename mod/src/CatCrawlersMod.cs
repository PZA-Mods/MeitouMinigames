// PZA's Cat Crawlers for Meitou. Author: PZA. Licence: GPLv3 or later.
// The code mod's entry (meitou.json "entry"). It patches nothing of the game's rules: the table is a window (PZA's Meitou UI), a tick
// system for the money and the save (CrawlSystem), and one row on the right-click menu of a Swamper Casino Dealer (Meitou 0.21+).
using System.Reflection;
using Meitou.Game.Ui;
using Meitou.Localisation;
using Meitou.Modding;
using Meitou.Simulation;
using PZA.MeitouUi;

namespace PZA.CatCrawlers;

public sealed class CatCrawlersMod : IMod
{
    /// <summary>The Shady Dealer's "Deal me in." effect code (PZACatCrawlers.mod).</summary>
    public const int DealMeIn = 1001;
    /// <summary>The Shek challenger's "Lock arms." effect code (PZACatCrawlers.mod).</summary>
    public const int LockArms = 1002;

    public void Initialize(ModContext context)
    {
        Log.Sink = context.Log;
        string version = typeof(CatCrawlersMod).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";
        int plus = version.IndexOf('+');
        if (plus >= 0) version = version[..plus];
        Log.Line($"{version} for Meitou, by PZA: talk to a Swamper Casino Dealer (Shark, Mud Town) and say yes, or hold right-click on him > Play Cat Crawlers");
        foreach (var line in Strings.Init(context.Folder, Loc.Language?.Code ?? "en")) Log.Line(line);

        int art = Directory.Exists(Path.Combine(context.Folder, "art")) ? Directory.GetFiles(Path.Combine(context.Folder, "art"), "*.png").Length : 0;
        Log.Line(art >= 73 ? $"art: {art} pictures" : $"art: only {art} pictures in the mod's art folder (73 expected): cards will show blank");

        context.AddSettings(Sfx.Settings);   // Settings > Mods: Table sounds on/off and volume (saved values applied before this returns)
        ShaderLink.Start(context);   // the shader-drawn Overcharge machine on Meitou 0.27.1+ (PZACatCrawlers.Shader.dll); the old drawing otherwise
        SanjinWeatherLink.Start(context);   // Sanjin's weather on its battle lines (same assembly); plain red wells otherwise
        Log.Line($"bars: {Hosts.FindBarmen(context.Data)} bar keeper records (a host sits by the nearest)");
        context.AddSystem("pza.catcrawlers.table", b => new CrawlSystem(b.Data, b.Find<Meitou.Simulation.Population.PopulationSystem>(), b.Find<Meitou.Simulation.Production.ProductionSystem>(),
            b.Find<Meitou.Simulation.Aggro.AggroSystem>()?.Relations), SystemAnchor.End);
        SceneLink.Start(context);   // the live arm-wrestling scene on Meitou 0.39+ (PZACatCrawlers.Scene.dll); the painted arms otherwise
        NetLink.Start(context);   // multiplayer on a Meitou with the networked mod API (PZACatCrawlers.Net.dll); single player only otherwise
        Admin.Register(context, version);   // the `minigames` console command (Meitou 0.25+): status for anyone, admin subcommands
        // the Shady Dealer's own "Deal me in." (his DIALOG_ACTION in PZACatCrawlers.mod, code 1001): seat the player at his table
        context.AddDialogueEffect(DealMeIn, act =>
        {
            var table = act.World.Characters;
            bool speakerIsPlayer = table.TryResolveNext(act.Speaker, out int s) && table.Cold(s) is { IsPlayer: true };
            var (dealer, player) = speakerIsPlayer ? (act.Target, act.Speaker) : (act.Speaker, act.Target);
            if (Multiplayer.NoTable(act.World)) { NoTableHere("Deal me in."); return; }   // multiplayer: no table can be shown; the talk just ends
            Counters.Add("talk.deal_me_in");
            CrawlSystem.SeatFromTalk(dealer, player, Math.Max(0, Seats.OfCharacter(act.World, player)));
        });
        // the Shek challenger's own "Lock arms." (code 1002): the same seat, at his table
        context.AddDialogueEffect(LockArms, act =>
        {
            var table = act.World.Characters;
            bool speakerIsPlayer = table.TryResolveNext(act.Speaker, out int s) && table.Cold(s) is { IsPlayer: true };
            var (host, player) = speakerIsPlayer ? (act.Target, act.Speaker) : (act.Speaker, act.Target);
            if (Multiplayer.NoTable(act.World)) { NoTableHere("Lock arms."); return; }   // multiplayer: no table can be shown; the talk just ends
            Counters.Add("talk.lock_arms");
            CrawlSystem.SeatFromTalk(host, player, Math.Max(0, Seats.OfCharacter(act.World, player)));
        });
        HookLink.Start(context);   // Meitou's official dialogue and key hooks (0.23.0+); DealerTalk patches only what they don't cover
        try { Log.Line(DealerTalk.Apply(context.Harmony)); }
        catch (Exception e) { Log.Line($"dealer talk: OFF (patching failed: {e.GetType().Name}: {e.Message})"); }
        try { Log.Line(DealerTalk.ApplyQuiet(context.Harmony)); }
        catch (Exception e) { Log.Line($"quiet table: OFF (patching failed: {e.GetType().Name}: {e.Message})"); }
        try { Log.Line(DealerTalk.ApplyKeys(context.Harmony)); }
        catch (Exception e) { Log.Line($"table keys: OFF (patching failed: {e.GetType().Name}: {e.Message})"); }
        try { Log.Line(CasinoNotForSale.Apply(context.Harmony)); }
        catch (Exception e) { Log.Line($"casino sale: OFF (patching failed: {e.GetType().Name}: {e.Message})"); }
        PzaUi.Log = s => Log.Line(s);
        PzaUi.EachFrame = () => { CrawlWindow.EachFrame(); SanjinWindow.EachFrame(); };
        CrawlWindow.Setup(context);
        SanjinWindow.Setup(context);
        PzaUi.Install(context);
        context.AddUi(new DealerMenu());
        context.AddDebugCommand("Cat Crawlers: sit at the nearest dealer's table", c => { CrawlWindow.Ask(CharacterId.None, c.Selected); return "asked"; });
#if SANJIN   // not released yet (build.ps1 -Sanjin)
        context.AddDebugCommand("Sanjin: weather on every line / clear it (test)", _ => SanjinWindow.DebugWeather());
        context.AddDebugCommand("Sanjin: play at the nearest dealer's table", c => { CrawlWindow.Ask(CharacterId.None, c.Selected, TableGame.Sanjin); return "asked"; });
#endif
        context.AddDebugCommand("Cat Crawlers: counters to the log", _ => { Log.Line("counters: " + Counters.Dump()); return "logged"; });
    }

    /// <summary>A table line said in a multiplayer game (a server's world or a joined game): no seat, one log line.</summary>
    static void NoTableHere(string line)
    {
        Counters.Add("talk.mp_no_table");
        Log.Few("talk.mp_effect", $"\"{line}\" in a multiplayer game: no table (card tables need the game's own world)", 3);
    }
}

/// <summary>The right-click row on a dealer. Runs on the host's thread whenever the game builds a character's menu, also every frame a
/// character is under the cursor: it only compares a record id.</summary>
public sealed class DealerMenu : IUiExtension
{
    public string Id => "pza-catcrawlers";

    public void Register(UiRegistration r) => r.AddCharacterMenuVerbs(Rows);

    static IEnumerable<UiMenuVerb> Rows(UiMenuContext c)
    {
        Counters.Add("menu.asked");
        if (c.Target.IsPlayer || c.Selected.Count == 0) return [];
        var game = ShadyDealer.GameAt(c.Target.RecordId, c.Target.Position);
        if (game == TableGame.None) return [];
        Counters.Add("menu.row_offered");
        var dealer = c.Target.Id;
        var selected = c.Selected;
        var primary = new UiMenuVerb(Strings.T(game == TableGame.LootersRights ? "menu.raid" : game == TableGame.Overcharge ? "menu.overcharge" : game == TableGame.ArmWrestling ? "menu.wrestle" : "menu.play"), () => CrawlWindow.Ask(dealer, selected));
#if SANJIN   // not released yet (build.ps1 -Sanjin)
        if (game is TableGame.CatCrawlers or TableGame.LootersRights)
            return [primary, new UiMenuVerb(Strings.T("menu.sanjin"), () => CrawlWindow.Ask(dealer, selected, TableGame.Sanjin))];
#endif
        return [primary];
    }
}
