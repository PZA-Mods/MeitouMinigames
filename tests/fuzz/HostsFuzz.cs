// PZA's Cat Crawlers for Meitou. Author: PZA. Licence: GPLv3 or later.
// The hosts other mods bring (BarGamesApi.RegisterHost) against a plain model: one record, one game, first come first served; this mod's own
// hosts never change; nothing but the three bar games is taken.
using PZA.CatCrawlers;
using PZA.MeitouUi.Fuzz;

static class HostsFuzz
{
    public static PzaFuzz.TargetDef[] Targets =>
    [
        new("hosts.register", 1000, Register, fz =>
        {
            foreach (var rule in new[] { "added", "again", "other_game", "own_kept", "bad_game", "bad_record" })
                fz.Expect(fz.Counted(rule) > 0, $"rule '{rule}' never fired (a rule that never fires is a failed test)");
        }),
    ];

    static int s_bar;

    /// <summary>An evening of mods asking for hosts. Each run has records of its own (hosts are never taken off), so a failing case replays alone.</summary>
    static void Register(PzaFuzz fz)
    {
        var games = new[] { "CatCrawlers", "LootersRights", "ArmWrestling" };
        var own = Hosts.All.ToDictionary(h => h.Key, h => ShadyDealer.GameOf(h.Character));
        var model = new Dictionary<string, TableGame>(StringComparer.Ordinal);
        int bar = Interlocked.Increment(ref s_bar), steps = fz.Int(1, 20);
        for (int i = 0; i < steps; i++)
        {
            string record = $"{fz.Int(1, 5)}-Bar{bar}.mod", game = fz.Pick(games);
            var wanted = Enum.Parse<TableGame>(game);
            if (fz.Chance(0.2))
            {
                var bad = fz.Pick(new string?[] { "Overcharge", "Sanjin", "None", "catcrawlers", "1", "", null });
                fz.Count("bad_game");
                fz.Expect(!BarGamesApi.RegisterHost(record, bad!), $"game '{bad}' was taken");
            }
            else if (fz.Chance(0.1))
            {
                fz.Count("bad_record");
                fz.Expect(!BarGamesApi.RegisterHost(fz.Pick(new string?[] { "", " ", null })!, game), "no record was taken");
            }
            else if (fz.Chance(0.2))
            {
                var h = fz.Pick(Hosts.All);
                fz.Count("own_kept");
                fz.Expect(BarGamesApi.RegisterHost(h.Character, game) == (own[h.Key] == wanted), $"{h.Key} as {game}: the wrong answer");
            }
            else if (model.TryGetValue(record, out var has))
            {
                fz.Count(has == wanted ? "again" : "other_game");
                fz.Expect(BarGamesApi.RegisterHost(record, game) == (has == wanted), $"{record} hosts {has}, asked for {game}: the wrong answer");
            }
            else
            {
                fz.Count("added");
                fz.Expect(BarGamesApi.RegisterHost(record, game), $"{record} -> {game} was refused");
                model[record] = wanted;
            }
            foreach (var (r, g) in model) fz.Expect(ShadyDealer.GameOf(r) == g, $"{r} hosts {ShadyDealer.GameOf(r)}, not {g}");
            foreach (var h in Hosts.All) fz.Expect(ShadyDealer.GameOf(h.Character) == own[h.Key], $"{h.Key} changed its game");
        }
    }
}
