// PZA's Cat Crawlers for Meitou: the Tech Hunter Casino is never for sale (2026-11-28). Author: PZA. Licence: GPLv3 or later.
// The town's housing would sell it as a house (buying a town building empties it: its game tables and stools would go). Its level state's
// residents template is not read (the original's housing names a building's template itself), so the town sold it for the build cost; here a
// postfix on Meitou's FixtureRegistry.SalePrice answers "not for sale" for the casino's building, on every save. The cashier sells a stake
// instead (StakeCore).
using HarmonyLib;

namespace PZA.CatCrawlers;

static class CasinoNotForSale
{
    /// <summary>The casino's instance in its zone (kmod shady's zone.36.42.zone); a building key is "zone.x.zone.y:instance".</summary>
    const string InstanceSuffix = ":90001-PZACatCrawlers-CASINO";

    /// <summary>Hooks SalePrice; returns what the log says.</summary>
    public static string Apply(Harmony h)
    {
        var registry = AccessTools.TypeByName("Meitou.Simulation.Locks.FixtureRegistry");
        var price = registry is null ? null : AccessTools.Method(registry, "SalePrice", [typeof(string), typeof(int)]);
        if (price is null) return "casino sale: FixtureRegistry.SalePrice not found (the casino may show a price)";
        h.Patch(price, postfix: new HarmonyMethod(AccessTools.Method(typeof(CasinoNotForSale), nameof(SalePricePostfix))));
        return "casino sale: hooked (the casino is never for sale)";
    }

    static void SalePricePostfix(string building, ref long? __result)
    {
        if (__result is null || building is null || !building.EndsWith(InstanceSuffix, StringComparison.Ordinal)) return;
        __result = null;
        Counters.Add("casino.not_for_sale");
    }
}
