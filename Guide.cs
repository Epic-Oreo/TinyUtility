using TinyLib.UI;

namespace TinyUtility
{
  /// <summary>TinyUtility's pages in TinyLib's Guide Book.</summary>
  internal static class Guide
  {
    private const string Mod = "TinyUtility";

    public static void Register()
    {
      TinyUI.AddGuidePage(Mod, "Cheats",
        "Cheats change your farm for good, and there's no undo. Copy your save first if you care about it. In multiplayer, only the host can use them.\n\n" +
        "THE TINYT MENU\n" +
        "The Cheats section adds gold, unlocks all land (this removes the forest), finishes milestones, and unlocks every recipe or shop item.\n\n" +
        "ADD ITEM\n" +
        "Search for an item, set how many you want, and click it. Tick Modded items only to see just what mods add.\n\n" +
        "GAME SPEED (by default)\n" +
        "- ] doubles the speed and [ halves it\n" +
        "- with Shift, they change it by 1\n" +
        "- /time 1 goes back to normal", "Crown");

      TinyUI.AddGuidePage(Mod, "Dev Tools",
        "Tools for testing a farm or a mod.\n\n" +
        "LITTLE GUYS\n" +
        "Pick a type and a number, then press Spawn. Level Up All raises every little guy.\n\n" +
        "PLANTS\n" +
        "Pick a plant in the list, point at the farm and press F7 to plant it. F8 grows the plant under the mouse. Grow All Plants does the whole farm. " +
        "You can change both keys in Settings, under Controls.\n\n" +
        "Clear Inventory empties your storage straight away, without asking.\n\n" +
        "The two export buttons save the game's UI pictures, and lists of items and plants, for people making mods.", "Gears");

      TinyUI.AddGuidePage(Mod, "Commands",
        "Open the console with ` (by default) and type:\n\n" +
        "- /gold 5000 sets your gold, /gold +1000 adds to it\n" +
        "- /give wheat flour 5 adds items\n" +
        "- /find <text> searches for items\n" +
        "- /time <speed> sets the game speed\n" +
        "- /goals lists the milestones and what they unlock\n" +
        "- /unlock tiles, milestone, milestones, recipes or shop\n" +
        "- /grow grows every plant\n" +
        "- /plant <name> picks the plant for F7\n" +
        "- /guy spawn, /guy level and /guy list\n" +
        "- /hiveframes fills every beehive with frames\n" +
        "- /gamekeys lists the game's own keys\n" +
        "- /clearinv empties your storage\n\n" +
        "/help lists everything, from every mod.", "Tree Tap");
    }
  }
}
