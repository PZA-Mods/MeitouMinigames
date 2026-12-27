// PZA's Cat Crawlers for Meitou. Author: PZA. Licence: GPLv3 or later.
// The dealer's own conversation leads to the table (the user, 2026-11-20: the vanilla dialogue "was intuitively the first option I picked").
// When the player answers a Swamper Casino Dealer's offer with his own "Sure, why not." line (DIALOGUE_LINE 48364-Dialogue.mod, the reply
// that pays the vanilla text game's 100 cats), Meitou's IDialogueChoiceFilter (0.23.0+: HookLink, hooks/TableHooks.cs) or, before it, a
// prefix on DialogueSystem.Choose ends the conversation instead, before the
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
        if (HookLink.Choices) return "dealer talk: Meitou's dialogue choice hook (the dealer's \"Sure, why not.\" seats you at the table)";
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

    /// <summary>A quiet table (2026-12-20: a Shek Warrior's "An outsider..." greeting opened over the arm-wrestling table at Squin, covered it
    /// and took the stake click): while a character plays at an open table, nobody starts a conversation with them. A talk the player starts
    /// (PlayerTalkToMe) still opens. Prefix on DialogueSystem.Start(World, npc, player, ev, ...), whose first four parameters are the same
    /// on every Meitou from 0.21; skipping it is the game's own "not opened" outcome.</summary>
    public static string ApplyQuiet(Harmony h)
    {
        var system = AccessTools.TypeByName("Meitou.Simulation.Dialogue.DialogueSystem");
        var start = system?.GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).FirstOrDefault(m => m.Name == "Start"
            && m.GetParameters() is { Length: >= 4 } ps && ps[0].ParameterType == typeof(World) && ps[1].ParameterType == typeof(CharacterId)
            && ps[2].ParameterType == typeof(CharacterId) && ps[3].ParameterType == typeof(int));
        if (start is null) return "quiet table: OFF (the game lacks DialogueSystem.Start(World, npc, player, event)): a passer-by's talk can open over a table";
        h.Patch(start, prefix: new HarmonyMethod(AccessTools.Method(typeof(DealerTalk), nameof(StartPrefix))));
        return "quiet table: patched DialogueSystem.Start prefix (nobody starts a conversation with a character playing at a table)";
    }

    static bool StartPrefix(World __0, CharacterId __1, CharacterId __2, int __3)
    {
        try
        {
            if (__3 == DialogueEvents.PlayerTalkToMe || !CrawlSystem.AtOpenTable(__2)) return true;
            Counters.Add("talk.quiet_table");
            Log.Few("talk.quiet", $"quiet table: a conversation (event {__3}, npc slot {__1.Slot}) not opened: its player (slot {__2.Slot}) is at a table", 5);
            return false;
        }
        catch { return true; }
    }

    /// <summary>The rule both ways in share (Meitou's choice filter on 0.23.0+, the Choose patch before it): true = the reply is the dealer's
    /// "yes" and the player gets a seat, so the talk must end without the reply's effects. <paramref name="talkSeat"/>: the seat whose window
    /// shows the talk, null when the caller cannot tell (Meitou's hook does not say; Seats.OfTalk finds it).</summary>
    public static bool Claim(World world, string? replyRecord, string text, CharacterId dealer, CharacterId player, int? talkSeat)
    {
        if (!IsYes(replyRecord)) return false;
        if (!CrawlSystem.WorldOn) { Counters.Add("talk.tables_off"); return false; }   // `minigames off`: the dealer's own text game
        int seat = talkSeat ?? Seats.OfTalk(world, dealer, player);
        // multiplayer: no table can be shown for a remote seat or on a server's world: the dealer's own text game runs (vanilla)
        if ((!Seats.Net && seat > 0) || Multiplayer.NoTable(world))
        {
            Counters.Add("talk.mp_vanilla");
            Log.Few("talk.mp", $"dealer talk: \"{text}\" in a multiplayer game -> the vanilla game (card tables need the game's own world)", 3);
            return false;
        }
        CrawlSystem.SeatFromTalk(dealer, player, seat);
        Counters.Add("talk.yes_to_table");
        Log.Few("talk.yes", $"dealer talk: \"{text}\" -> the table (dealer slot {dealer.Slot}, player slot {player.Slot})", 5);
        return true;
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
            var dealer = (CharacterId)s_npc!.GetValue(__1)!;
            var player = (CharacterId)s_player!.GetValue(__1)!;
            if (!Claim(__0, reply?.StringId, item[1] as string ?? "", dealer, player, s_seat?.GetValue(__1) is int cs ? cs : 0)) return true;
            s_ended!.SetValue(__1, true);   // the conversation ends here; the reply's effects (the vanilla 100 cats) never run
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
        // 0.23.0+: the number keys come through Meitou's own interface keys (HookLink); the pad and the arrows have no official hook
        var dw = HookLink.Keys ? null : AccessTools.TypeByName("Meitou.Game.Ui.DialogueWindow");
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
            : "table keys: OFF (DialogueWindow.DialogueKey / MyGuiScreenHost.ListKey not found): pick answers with the mouse" + (HookLink.Keys ? " or 1-9" : "");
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
        if (!__result && TableKey(__0)) __result = true;
    }

    /// <summary>A key at an open table (1-9 pick an answer): true when the table took it. Never throws: Meitou drops a key handler that does.</summary>
    public static bool TableKey(Meitou.Game.Host.Input.Key key)
    {
        try { return CrawlWindow.HandleKey(key); }
        catch (Exception e)
        {
            Log.Few("keys.throw", $"table keys: {e.GetType().Name}: {e.Message}");
            return false;
        }
    }
}
