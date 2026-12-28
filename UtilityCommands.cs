using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TinyLib;
using TinyUtility.Gui;

namespace TinyUtility
{
  /// <summary>
  /// The cheat and debug commands, added to TinyLib's console. Built-in TinyLib commands (help, clear,
  /// style, reload, report) are in TinyLib.Commands.
  /// </summary>
  public static class UtilityCommands
  {
    public static void RegisterAll()
    {
      // The command types live in TinyLib.
      void Register(Commands.Command c) => Commands.Register(c);
      // Commands that change the farm; /time and /guy check for themselves, as part of them only shows things.
      void RegisterCheat(Commands.Command c)
      {
        var run = c.Run;
        c.Run = ctx => { if (!RefusedForJoiner(ctx)) run(ctx); };
        Register(c);
      }

      // <item> is TinyLib's.
      Commands.RegisterType("plant", () => GameActions.AllPlants.Select(p => p.name));
      Commands.RegisterType("guytype", () => GameActions.SpawnableGuyTypes().Select(t => t.ToString()));
      Commands.RegisterType("guy", () => GameActions.LittleGuys.Where(g => g != null).Select(g => g.playerSetName));

      RegisterCheat(new Commands.Command
      {
        Name = "gold", Aliases = new[] { "money" }, Usage = "<amount|+amount>",
        Description = "Sets your gold, or adds to it with + (\"/gold +1000\").",
        Run = ctx =>
        {
          string a = ctx.Arg(0);
          if (a == null) { ctx.Error("Usage: /gold <amount|+amount>"); return; }
          bool add = a.StartsWith("+");
          if (!int.TryParse(a.TrimStart('+'), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n))
          {
            ctx.Error($"'{a}' isn't a number.");
            return;
          }
          if (Manager.instance == null) { ctx.Error("Load a farm first."); return; }
          if (add) GameActions.AddGold(n); else GameActions.SetGold(n);
          ctx.Reply($"Gold is now {Manager.instance.GoldCurrency}.");
        },
      });

      RegisterCheat(new Commands.Command
      {
        Name = "give", Aliases = new[] { "item" }, Usage = "<item> [<amount>]",
        Description = "Adds items to the inventory, by name or id, e.g. /give wheat flour 5.",
        Run = ctx =>
        {
          var args = ctx.Args.ToList();
          int amount = 1;
          if (args.Count > 1 && int.TryParse(args[args.Count - 1], out int n)) { amount = Math.Max(1, n); args.RemoveAt(args.Count - 1); }
          if (args.Count == 0) { ctx.Error("Usage: /give <item> [<amount>]"); return; }
          if (Manager.instance == null) { ctx.Error("Load a farm first."); return; }

          Item item = FindOne(string.Join(" ", args), GameActions.AllItems, i => i.itemName, i => new[] { i.Id, i.name }, ctx, "item");
          if (item == null) return;
          GameActions.GiveItem(item, amount);
          ctx.Reply($"Gave {amount} x {item.itemName}.");
        },
      });

      Register(new Commands.Command
      {
        Name = "find", Usage = "<text>", Description = "Searches item names and ids.",
        Run = ctx =>
        {
          if (ctx.Rest.Length == 0) { ctx.Error("Usage: /find <text>"); return; }
          var lines = new List<string>();
          foreach (Item i in GameActions.AllItems)
          {
            if (i == null) continue;
            if (Contains(i.itemName, ctx.Rest) || Contains(i.name, ctx.Rest) || Contains(i.Id, ctx.Rest))
              lines.Add(i.itemName + "  [" + i.Id + "]");
          }
          if (lines.Count == 0) { ctx.Reply("No items match."); return; }
          ctx.Reply(lines.Count + " item(s):" + Commands.ListLines(lines, 30));
        },
      });

      Register(new Commands.Command
      {
        Name = "time", Aliases = new[] { "speed" }, Usage = "[<scale>]", Description = "Shows or sets the game speed (1 = normal).",
        Run = ctx =>
        {
          if (ctx.Arg(0) == null) { ctx.Reply($"Time scale is {GameActions.TimeScale}."); return; }
          if (RefusedForJoiner(ctx)) return;
          if (!int.TryParse(ctx.Arg(0), out int scale) || scale < 1) { ctx.Error("Use a whole number of 1 or more."); return; }
          GameActions.SetTimeScale(scale);
          ctx.Reply($"Time scale is {GameActions.TimeScale}.");
        },
      });

      RegisterCheat(new Commands.Command
      {
        Name = "unlock", Usage = "tiles | milestone | milestones | recipes | shop",
        Description = "Unlocks all land (forest deleted), the next or every milestone, every recipe, or everything the shop sells.",
        Run = ctx =>
        {
          switch ((ctx.Arg(0) ?? "").ToLowerInvariant())
          {
            case "tiles": case "land": GameActions.UnlockAllTiles(); break;
            case "milestone": GameActions.UnlockNextMilestone(); break;
            case "milestones": GameActions.UnlockAllMilestones(); break;
            case "recipes": GameActions.UnlockAllRecipes(); break;
            case "shop": GameActions.UnlockAllShopItems(); break;
            default: ctx.Error("Usage: /unlock tiles | milestone | milestones | recipes | shop"); return;
          }
          ctx.Reply("Done. Details are in the log above.");
        },
      });

      Register(new Commands.Command
      {
        Name = "gamekeys", Aliases = new[] { "hotkeys" }, Usage = "",
        Description = "Lists the game's own rebindable hotkeys and any mod controls on the same key.",
        Run = ctx =>
        {
          var sm = SaveManager.instance;
          if (sm == null) { ctx.Error("The game's SaveManager isn't loaded yet."); return; }
          // Every public HotKey field on SaveManager (key_inventory, key_shop, ...), so new ones show up too.
          var lines = new List<string>();
          foreach (var f in typeof(SaveManager).GetFields().Where(f => f.FieldType == typeof(HotKey)))
          {
            if (!(f.GetValue(sm) is HotKey hk)) continue;
            string clash = string.Join(", ", Controls.List.Where(c => c.Key == hk.keycode || c.Alt == hk.keycode).Select(c => $"{c.Mod}/{c.Name}"));
            lines.Add($"{f.Name.Substring(4)}: {Controls.KeyName(hk.keycode)}" + (clash.Length > 0 ? $"  (also {clash})" : ""));
          }
          ctx.Reply(lines.Count + " game hotkey(s):" + Commands.ListLines(lines, 50));
        },
      });

      Register(new Commands.Command
      {
        Name = "goals", Aliases = new[] { "milestonelist" }, Usage = "[<text>]",
        Description = "Lists the milestones in order: done or not, what each needs and what it unlocks (animals, buildings, items, cosmetics). Text filters the lines, e.g. /goals animals.",
        Run = ctx =>
        {
          var lines = GameActions.DescribeMilestones();
          if (lines == null) { ctx.Error("No farm is loaded."); return; }
          var shown = lines.Where(l => ctx.Rest.Length == 0 || l.IndexOf(ctx.Rest, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
          ctx.Reply(shown.Count > 0 ? string.Join("\n", shown) : "No milestone matches.");
        },
      });

      RegisterCheat(new Commands.Command
      {
        Name = "grow", Usage = "", Description = "Fully grows every plant on the farm.",
        Run = ctx => GameActions.GrowAllPlants(),
      });

      Register(new Commands.Command
      {
        Name = "plant", Usage = "<plant>",
        Description = "Picks the plant the Plant Dev Tools plant key (F7) plants under the mouse (fully grown if Dev Tools says so).",
        Run = ctx =>
        {
          if (ctx.Rest.Length == 0) { ctx.Error("Usage: /plant <plant>, e.g. /plant carrot"); return; }
          PlantData plant = FindOne(ctx.Rest, GameActions.AllPlants, p => p.name, p => new string[0], ctx, "plant");
          if (plant == null) return;
          DevToolsWindow.SelectedPlant = plant;
          ctx.Reply($"Selected {plant.name}. Point at empty tilled soil and press {TinyUtilityMod.PlantKey.KeysText}.");
        },
      });

      Register(new Commands.Command
      {
        Name = "guy", Aliases = new[] { "guys" }, Usage = "spawn [<guytype>] [<count>] | level [<levels>] [all | <guy>] | list",
        Description = "Spawns little guys, levels them up (all, or one by name), or lists them.",
        Run = ctx =>
        {
          string sub = (ctx.Arg(0) ?? "").ToLowerInvariant();
          if (Manager.instance == null) { ctx.Error("Load a farm first."); return; }
          if (sub != "list" && RefusedForJoiner(ctx)) return;
          var types = GameActions.SpawnableGuyTypes();
          switch (sub)
          {
            case "spawn":
            {
              GuyType type = GuyType.Starter;
              int count = 1;
              foreach (string a in ctx.Args.Skip(1))
              {
                if (int.TryParse(a, out int n)) { count = Math.Max(1, Math.Min(n, 50)); continue; }
                GuyType? match = null;
                foreach (var t in types)
                  if (t.ToString().Equals(a, StringComparison.OrdinalIgnoreCase)) match = t;
                if (match == null) { ctx.Error($"No guy type '{a}'. Types: {string.Join(", ", types)}"); return; }
                type = match.Value;
              }
              GameActions.SpawnLittleGuys(type, count);
              break;
            }
            case "level":
            case "levelup":
            {
              int levels = 1;
              string name = null;
              foreach (string a in ctx.Args.Skip(1))
              {
                if (int.TryParse(a, out int n)) levels = Math.Max(1, Math.Min(n, 100));
                else name = name == null ? a : name + " " + a;
              }
              var guys = new List<LittleGuy>();
              foreach (var g in GameActions.LittleGuys)
                if (g != null && (name == null || name == "all" || string.Equals(g.playerSetName, name, StringComparison.OrdinalIgnoreCase)))
                  guys.Add(g);
              if (guys.Count == 0) { ctx.Error($"No little guy called '{name}'. /guy list shows them."); return; }
              GameActions.LevelUpLittleGuys(guys, levels);
              break;
            }
            case "list":
            {
              var lines = new List<string>();
              foreach (var g in GameActions.LittleGuys)
                if (g != null)
                  lines.Add($"{g.playerSetName} ({g.type}) level {g.LevelUpCurrentLevel}, {g.LevelUpCurrentLevel - g.LevelUpUsedLevels} unspent, speed +{g.LevelUpSpeedLevel}, carry +{g.LevelUpCarryLevel}");
              ctx.Reply(lines.Count + " little guy(s):" + Commands.ListLines(lines, 60));
              break;
            }
            default:
              ctx.Error("Usage: /guy spawn [<guytype>] [<count>] | level [<levels>] [all | <guy>] | list. Types: " + string.Join(", ", types));
              break;
          }
        },
      });

      RegisterCheat(new Commands.Command
      {
        Name = "hiveframes", Aliases = new[] { "beeframes", "frames" },
        Description = "Gives every beehive the most honey frames its level allows, for free.",
        Run = ctx =>
        {
          if (Manager.instance == null) { ctx.Error("Load a farm first."); return; }
          var (changed, total) = GameActions.MaxBeehiveFrames();
          if (total == 0) ctx.Reply("No beehives on the farm.");
          else ctx.Reply($"{changed} of {total} beehive(s) filled up; the rest already had their maximum.");
        },
      });

      RegisterCheat(new Commands.Command
      {
        Name = "clearinventory", Aliases = new[] { "clearinv" }, Description = "Empties the inventory.",
        Run = ctx => { GameActions.ClearInventory(); ctx.Reply("Inventory cleared."); },
      });

      Register(new Commands.Command
      {
        Name = "export", Description = "Writes items, plants and recipes to CSV files.",
        Run = ctx => GameActions.ExportContentCsv(),
      });

      Register(new Commands.Command
      {
        Name = "dumpui", Description = "Saves the game's UI sprites and fonts (for skinning).",
        Run = ctx => GameActions.DumpUi(),
      });

    }


    private static bool RefusedForJoiner(Commands.CommandContext ctx)
    {
      if (ModNet.IsJoiner) ctx.Error(GameActions.HostOnly);
      return ModNet.IsJoiner;
    }

    /// <summary>
    /// Finds exactly one thing by name: an exact match (name or id) first, then a unique "contains".
    /// Several matches are listed so the player can be more specific.
    /// </summary>
    private static T FindOne<T>(string text, IEnumerable<T> all, Func<T, string> name, Func<T, string[]> ids,
                                Commands.CommandContext ctx, string what) where T : UnityEngine.Object
    {
      var list = all.Where(x => x != null).ToList();
      var exact = list.Where(x => string.Equals(name(x), text, StringComparison.OrdinalIgnoreCase)
                                  || ids(x).Any(id => string.Equals(id, text, StringComparison.OrdinalIgnoreCase))).ToList();
      if (exact.Count == 1) return exact[0];
      var hits = exact.Count > 1 ? exact : list.Where(x => Contains(name(x), text)).ToList();
      if (hits.Count == 1) return hits[0];
      if (hits.Count == 0)
      {
        ctx.Error($"No {what} matches '{text}'." + (what == "item" ? " Try /find." : ""));
        return null;
      }
      var lines = new List<string>();
      foreach (T x in hits)
        lines.Add(name(x) + (x is Item i ? "  [" + i.Id + "]" : ""));
      ctx.Error($"{hits.Count} {what}s match '{text}', be more specific:" + Commands.ListLines(lines, 10));
      return null;
    }

    private static bool Contains(string s, string part) =>
      s != null && s.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;
  }
}
