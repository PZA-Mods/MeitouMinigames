// PZA's Cat Crawlers for Meitou: Meitou's official hooks for the tables. Author: PZA. Licence: GPLv3 or later.
//   DealerChoice   an IDialogueChoiceFilter: asked before the game runs a player's reply. The dealer's own "yes" is claimed (the talk ends,
//                  the vanilla 100 cats are never taken) and the player gets a seat; every other reply stays the game's.
//   TableKeys      UiRegistration.AddKeyInput: 1-9 pick an answer at an open table. An open conversation keeps its own number keys.
// The rules themselves are DealerTalk.Claim and CrawlWindow.HandleKey in the main mod, the same ones the patches of an older Meitou call.
using Meitou.Game.Ui;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Dialogue;

namespace PZA.CatCrawlers.Hooks;

public static class TableHooks
{
    /// <summary>Registers one hook; HookLink asks for each by name, so one that fails leaves the other alone.</summary>
    public static void Choices(ModContext context) => context.AddSystem("pza.catcrawlers.talk", _ => new DealerChoice(), SystemAnchor.End);
    public static void Keys(ModContext context) => context.AddUi(new TableKeys());
}

/// <summary>Holds no state: nothing of it is saved or hashed.</summary>
sealed class DealerChoice : IDialogueChoiceFilter
{
    public bool HandleChoice(World world, in DialogueChoiceEvent choice) =>
        DealerTalk.Claim(world, choice.LineId, choice.Text, choice.Npc, choice.Player, null);

    public void Inputs(World world, IReadOnlyList<SimCommand> commands) { }
    public void Schedule(World world) { }
    public void Think(World world, Partition partition) { }
    public void Move(World world, Partition partition) { }
    public void BeforeAct(World world, Partition partition) { }
    public void Act(World world, Partition partition, EffectBuffer effects) { }
    public void Apply(World world, ref Effect effect) { }
    public void SlowWorld(World world) { }
}

sealed class TableKeys : IUiExtension
{
    public string Id => "pza-catcrawlers-keys";

    public void Register(UiRegistration r) => r.AddKeyInput(input => input.Kind == UiKeyInputKind.Down && Take(input.Key, input.OpenScreens));

    internal static bool Take(Meitou.Game.Host.Input.Key key, IReadOnlyList<string> openScreens) =>
        !openScreens.Contains("dialogue") && DealerTalk.TableKey(key);
}
