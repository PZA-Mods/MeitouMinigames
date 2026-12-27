// PZA's Cat Crawlers for Meitou: Sanjin's look on the Meitou UI's plates (user pick 2026-12-12, docs/mockups/sanjin-board-B-meitou-ourtype.png).
// Author: PZA. Licence: GPLv3 or later.
// The board draws Meitou UI materials as our own pictures (Tools/art/make_sanjin_meitou_ui.py: plates, wells, rings, paper) and our own
// Sanjin type: Alfa Slab One for headings and buttons, Gelasio for the rules text (both SIL Open Font License 1.1, mod/art-sanjin/fonts).
// The fonts are MyGUI font resources added to the interface's own resource list (PlayerInterface.UiResources.Resources) at the first frame:
// Meitou's painter looks a caption's FontName up there and finds the file by its full path (UiPainter.ResourceFont, AssetLocator.Find,
// MeitouClient origin/master 2026-12-12). A Meitou without that list, a language the fonts cannot write (they are Latin only), or a missing
// file: the names stay unknown and the captions fall back to Kenshi's own font, as before.
using System.Collections;
using System.Reflection;
using System.Xml.Linq;
using PZA.MeitouUi;

namespace PZA.CatCrawlers;

static class SanjinLook
{
    public const string Slab = "PZA_Sanjin_Slab";            // headings, names, buttons (16 px at 1080 lines)
    public const string SlabSmall = "PZA_Sanjin_SlabSmall";  // small caps labels (12 px)
    public const string SlabLarge = "PZA_Sanjin_SlabLarge";  // window titles, the card's name (24 px)
    public const string Serif = "PZA_Sanjin_Serif";          // rules text (15 px)

    // Colours: Meitou UI tokens + Sanjin's brass and faction inks
    public const string Brass = "#F4CE78", Cream = "#ECE0C4", Main = "#AFA68B", Muted = "#8A847A", Paper = "#140806";
    public const string Bad = "#BF4834", Good = "#A8B774", Lead = "#C4A062";

    public static string FactionInk(SanjinFaction f) => f switch
    {
        SanjinFaction.Shek => "#D67E66",
        SanjinFaction.Holy => "#E6D29A",
        SanjinFaction.Uc => "#78BAB8",
        SanjinFaction.Flot => "#9FB6D0",
        SanjinFaction.Beast => "#A8B774",
        _ => Main,
    };

    static bool s_tried;
    public static bool FontsOn { get; private set; }

    /// <summary>Once, when the player's interface is there: adds the four font resources. Returns a line for the log the first time.</summary>
    public static string? Ensure(string modFolder, string? language)
    {
        if (s_tried || PzaUi.Player is not { } player) return null;
        s_tried = true;
        if (language is { Length: > 0 } lang && !lang.StartsWith("en", StringComparison.OrdinalIgnoreCase))
            return $"sanjin look: game language '{lang}': Kenshi's font (ours write Latin only)";
        string slab = Path.Combine(modFolder, "fonts", "AlfaSlabOne-Regular.ttf"), serif = Path.Combine(modFolder, "fonts", "Gelasio[wght].ttf");
        if (!File.Exists(slab) || !File.Exists(serif)) return "sanjin look: fonts not staged: Kenshi's font";
        try
        {
            var field = player.GetType().GetField("UiResources", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            var resources = field?.GetValue(player);
            if (resources?.GetType().GetProperty("Resources")?.GetValue(resources) is not IDictionary list)
                return "sanjin look: no PlayerInterface.UiResources.Resources on this Meitou: Kenshi's font";
            Add(list, Slab, slab, 23);
            Add(list, SlabSmall, slab, 17);
            Add(list, SlabLarge, slab, 35);
            Add(list, Serif, serif, 22);
            FontsOn = true;
            return "sanjin look: Sanjin fonts on (Alfa Slab One, Gelasio)";
        }
        catch (Exception e)
        {
            return "sanjin look: fonts not added (" + e.GetType().Name + "): Kenshi's font";
        }
    }

    /// <summary>A ResourceTrueTypeFont as kenshi_fonts.xml writes them: points at 50 dpi (20 pt = 13.9 px), Latin and typographic punctuation.</summary>
    static void Add(IDictionary list, string name, string file, int points)
    {
        if (list.Contains(name)) return;
        list[name] = new XElement("Resource", new XAttribute("type", "ResourceTrueTypeFont"), new XAttribute("name", name),
            P("Source", file), P("Size", points.ToString(System.Globalization.CultureInfo.InvariantCulture)), P("Hinting", "use_native"),
            P("Resolution", "50"), P("Antialias", "false"), P("TabWidth", "4"), P("OffsetHeight", "0"), P("SubstituteCode", "0"), P("Distance", "2"),
            new XElement("Codes",
                new XElement("Code", new XAttribute("range", "32 126")),
                new XElement("Code", new XAttribute("range", "160 383")),
                new XElement("Code", new XAttribute("range", "8211 8230"))));
    }

    static XElement P(string key, string value) => new("Property", new XAttribute("key", key), new XAttribute("value", value));
}
