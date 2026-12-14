// PZA's Cat Crawlers for Meitou. Author: PZA. Licence: GPLv3 or later.
// The dealer's own conversation leads to the table (the user, 2026-11-20: the vanilla dialogue "was intuitively the first option I picked").
// When the player answers a Swamper Casino Dealer's offer with his own "Sure, why not." line (DIALOGUE_LINE 48364-Dialogue.mod, the reply
// that pays the vanilla text game's 100 cats), a prefix on Meitou's DialogueSystem.Choose ends the conversation instead, before the
// reply's effects run (so the vanilla 100 cats are not taken), and asks CrawlSystem to seat the player at that dealer's table: the stake is
// then chosen at the table, as with the right-click row. Every other line of every conversation runs as before.
// Runs in DialogueSystem's serial input step; CrawlSystem (registered after it, SystemAnchor.End) takes the seat in the same step.
// Multiplayer (0.27.1 nightlies): with the net shim (Seats.Net) the talk seats Conversation.Seat's player at that seat's own table, which
// the server publishes to them. Without it (a Meitou lacking the networked mod API) a remote seat, a server's world or a joined game runs
// the reply as vanilla: nobody there could see the table (Multiplayer.cs). Single player (seat 0) is unchanged.
// Members are found by name; any missing -> the hook stays off with one line, and the conversation stays vanilla.
using System.Reflection;
using HarmonyLib;
using Meitou.Data.Gameplay.Dialogue;
using Meitou.Simulation;

namespace PZA.CatCrawlers;

public static class DealerTalk
{
    /// <summary>The dealer's "yes" reply: its four texts are "Sure, why not." / "Sure, okay." / "Hell, what's the harm in it..." / "Okay, let's play."</summary>
    public const string YesReply = "48364-Dialogue.mod";

    static FieldInfo? s_npc, s_player, s_choices, s_ended;
    /// <summary>Conversation.Seat (0.27.1 nightlies: the seat whose window shows the talk; 0 in single player). Missing on older Meitou = seat 0.</summary>
    static PropertyInfo? s_seat;

    public static string Apply(Harmony h)
    {
        var system = AccessTools.TypeByName("Meitou.Simulation.Dialogue.DialogueSystem");
        var convo = system?.GetNestedType("Conversation", BindingFlags.NonPublic | BindingFlags.Public);
        var choose = system is null || convo is null ? null : AccessTools.Method(system, "Choose", [typeof(World), convo, typeof(int)]);
        s_npc = convo is null ? null : AccessTools.Field(convo, "Npc");
        s_player = convo is null ? null : AccessTools.Field(convo, "Player");
        s_choices = convo is null ? null : AccessTools.Field(convo, "Choices");
        s_ended = convo is null ? null : AccessTools.Field(convo, "Ended");
        s_seat = convo is null ? null : AccessTools.Property(convo, "Seat") is { PropertyType: var st } sp && st == typeof(int) ? sp : null;
        if (choose is null || s_npc is null || s_player is null || s_choices is null || s_ended is null)
            return "dealer talk: OFF (the game lacks DialogueSystem.Choose or its Conversation fields): the dealer's own \"Sure, why not.\" runs the vanilla text game";
        h.Patch(choose, prefix: new HarmonyMethod(AccessTools.Method(typeof(DealerTalk), nameof(ChoosePrefix))));
        return "dealer talk: patched DialogueSystem.Choose prefix (the dealer's \"Sure, why not.\" seats you at the table)";
    }

    /// <summary>Is <paramref name="reply"/> the dealer's "yes"? (Pure; the offline tests call it.)</summary>
    public static bool IsYes(string? replyRecord) => string.Equals(replyRecord, YesReply, StringComparison.Ordinal);

    /// <summary>The talk belongs to a remote seat (Conversation.Seat above 0). False when it cannot tell.</summary>
    static bool RemoteSeat(object convo)
    {
        try { return s_seat?.GetValue(convo) is int seat && seat > 0; }
        catch { return false; }
    }

    static bool ChoosePrefix(World __0, object __1, int __2)
    {
        try
        {
            // Meitou 0.21-0.22.1 used List<(DialogueNode?, string)>; 0.23.0 widened it to a 3-tuple (DialogueNode?, string, string?):
            // read via IList + ITuple so one build intercepts the dealer's "yes" on every Meitou version.
            if (s_choices!.GetValue(__1) is not System.Collections.IList choices || (uint)__2 >= (uint)choices.Count) return true;
            if (choices[__2] is not System.Runtime.CompilerServices.ITuple item || item.Length < 2) return true;
            var reply = item[0] as DialogueNode;
            if (!IsYes(reply?.StringId)) return true;
            string text = item[1] as string ?? "";
            // multiplayer: no table can be shown for a remote seat or on a server's world: the dealer's own text game runs (vanilla)
            if (!CrawlSystem.WorldOn) { Counters.Add("talk.tables_off"); return true; }   // `minigames off`: the dealer's own text game
            if ((!Seats.Net && RemoteSeat(__1)) || Multiplayer.NoTable(__0))
            {
                Counters.Add("talk.mp_vanilla");
                Log.Few("talk.mp", $"dealer talk: \"{text}\" in a multiplayer game -> the vanilla game (card tables need the game's own world)", 3);
                return true;
            }
            var dealer = (CharacterId)s_npc!.GetValue(__1)!;
            var player = (CharacterId)s_player!.GetValue(__1)!;
            s_ended!.SetValue(__1, true);   // the conversation ends here; the reply's effects (the vanilla 100 cats) never run
            int seat = s_seat?.GetValue(__1) is int cs ? cs : 0;
            CrawlSystem.SeatFromTalk(dealer, player, seat);
            Counters.Add("talk.yes_to_table");
            Log.Few("talk.yes", $"dealer talk: \"{text}\" -> the table (dealer slot {dealer.Slot}, player slot {player.Slot})", 5);
            return false;
        }
        catch (Exception e)
        {
            Log.Few("talk.throw", $"dealer talk: {e.GetType().Name}: {e.Message} (the conversation goes on as vanilla)");
            return true;
        }
    }

    /// <summary>Patches DialogueWindow.DialogueKey (1-9 shortcuts) and MyGuiScreenHost.ListKey / ActivateFocused (arrow &amp; D-pad highlight + A/Enter confirm).</summary>
    public static string ApplyKeys(Harmony h)
    {
        var parts = new List<string>();
        var dw = AccessTools.TypeByName("Meitou.Game.Ui.DialogueWindow");
        var method = dw is null ? null : AccessTools.Method(dw, "DialogueKey", [typeof(Meitou.Game.Host.Input.Key)]);
        if (method is not null)
        {
            h.Patch(method, postfix: new HarmonyMethod(AccessTools.Method(typeof(DealerTalk), nameof(DialogueKeyPostfix))));
            parts.Add("1-9 keys");
        }
        var host = AccessTools.TypeByName("Meitou.Game.Ui.MyGuiScreenHost");
        var listKeyEnum = AccessTools.TypeByName("Meitou.Game.Ui.UiListKey");
        var listKey = host is null || listKeyEnum is null ? null : AccessTools.Method(host, "ListKey", [listKeyEnum]);
        if (listKey is not null)
        {
            h.Patch(listKey,
                prefix: new HarmonyMethod(AccessTools.Method(typeof(DealerTalk), nameof(ListKeyPrefix))),
                finalizer: new HarmonyMethod(AccessTools.Method(typeof(DealerTalk), nameof(ListKeyFinalizer))));
            parts.Add("D-pad/arrow highlight");
        }
        var activate = host is null ? null : AccessTools.Method(host, "ActivateFocused", []);
        if (activate is not null)
        {
            h.Patch(activate, postfix: new HarmonyMethod(AccessTools.Method(typeof(DealerTalk), nameof(ActivateFocusedPostfix))));
            parts.Add("A confirm");
        }
        return parts.Count > 0
            ? "table keys: patched (" + string.Join(", ", parts) + ")"
            : "table keys: OFF (DialogueWindow.DialogueKey / MyGuiScreenHost.ListKey not found): pick answers with the mouse";
    }

    static void ListKeyPrefix() => CrawlWindow.InListKey = true;
    static void ListKeyFinalizer() => CrawlWindow.InListKey = false;

    static void ActivateFocusedPostfix(ref bool __result)
    {
        if (__result) return;
        try
        {
            if (CrawlWindow.AcceptHighlighted()) __result = true;
        }
        catch (Exception e)
        {
            Log.Few("keys.pad_throw", $"table keys (pad A): {e.GetType().Name}: {e.Message}");
        }
    }

    static void DialogueKeyPostfix(Meitou.Game.Host.Input.Key __0, ref bool __result)
    {
        if (__result) return;
        try
        {
            if (CrawlWindow.HandleKey(__0)) __result = true;
        }
        catch (Exception e)
        {
            Log.Few("keys.throw", $"table keys: {e.GetType().Name}: {e.Message}");
        }
    }
}
