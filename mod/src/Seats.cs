// PZA's Cat Crawlers for Meitou. Author: PZA. Licence: GPLv3 or later.
// Who a table belongs to. Single player and Meitou 0.27.0 have one player: seat 0, the world's own PlayerState (world.Player). From the
// 0.27.1 nightlies a server has many seats, each with its own faction and purse (World.Players). This assembly is built against 0.27.0 and
// cannot name those types, so the net shim (PZACatCrawlers.Net.dll, NetLink.cs) fills these hooks when the API is there. Until then every
// hook answers seat 0 and world.Player: today's single-player behaviour, unchanged.
using Meitou.Simulation;

namespace PZA.CatCrawlers;

public static class Seats
{
    /// <summary>The seats are real (the net shim registered): tables are kept per seat and published as a snapshot extra.</summary>
    public static volatile bool Net;

    /// <summary>The seat a command came from (SimCommand.Seat on the nightlies; 0 in single player).</summary>
    public static Func<SimCommand, int> Of = _ => 0;
    /// <summary>The faction index of a seat (-1: no such seat).</summary>
    public static Func<World, int, int> FactionOf = (w, seat) => seat == 0 ? w.Player.Faction : -1;
    /// <summary>A seat's money (its faction's purse).</summary>
    public static Func<World, int, long> MoneyOf = (w, seat) => seat == 0 ? w.Player.Money : 0;
    /// <summary>Sets a seat's money.</summary>
    public static Action<World, int, long> SetMoney = (w, seat, cats) => { if (seat == 0) w.Player.Money = cats; };
    /// <summary>A message line for a seat's player.</summary>
    public static Action<World, int, string> Post = (w, seat, text) => { if (seat == 0) w.Post(text); };
    /// <summary>The seat that plays a faction (-1: none).</summary>
    public static Func<World, int, int> OfFaction = (w, faction) => faction == w.Player.Faction ? 0 : -1;

    /// <summary>Every seat present (single player: seat 0).</summary>
    public static Func<World, IEnumerable<int>> All = _ => [0];

    /// <summary>A character belongs to the seat: alive in the table and of the seat's faction.</summary>
    public static bool Owns(World world, int seat, CharacterId id)
    {
        int faction = FactionOf(world, seat);
        return faction >= 0 && world.Characters.TryResolveNext(id, out int slot) && world.Characters.Cold(slot) is { } cold && cold.Faction == faction;
    }

    /// <summary>The seat whose window shows this character's talk with that NPC (seats can share a faction, so the window decides; the net
    /// shim asks the game). Without it: the seat that plays the character's faction, seat 0 when there is none.</summary>
    public static Func<World, CharacterId, CharacterId, int> OfTalk = (w, _, player) => Math.Max(0, OfCharacter(w, player));

    /// <summary>The seat a character plays for (its faction's seat; -1: nobody's).</summary>
    public static int OfCharacter(World world, CharacterId id) =>
        world.Characters.TryResolveNext(id, out int slot) && world.Characters.Cold(slot) is { } cold ? OfFaction(world, cold.Faction) : -1;
}
