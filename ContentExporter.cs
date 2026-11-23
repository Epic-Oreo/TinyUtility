using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using MelonLoader;
using MelonLoader.Utils;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TinyUtility
{
  /// <summary>
  /// Dumps the game's content (items, plants, weeds, recipes) to CSV files for studying how the data
  /// is used. Every public field is written using reflection, so new game fields show up automatically.
  /// Modded content is included, because it goes through the same Resources.LoadAll the game uses.
  /// </summary>
  public static class ContentExporter
  {
    private static readonly MelonLogger.Instance Log = new MelonLogger.Instance("TinyUtility");

    /// <summary>Writes items.csv, plants.csv, weeds.csv and recipes.csv to a new timestamped folder. Returns the folder.</summary>
    public static string ExportAll()
    {
      string folder = Path.Combine(MelonEnvironment.GameRootDirectory, "TinyT Exports",
                                   DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture));
      Directory.CreateDirectory(folder);

      Item[] items = Resources.LoadAll<Item>("Items").Where(i => i != null).OrderBy(i => i.name).ToArray();
      PlantData[] plants = Resources.LoadAll<PlantData>("Plants").Where(p => p != null).OrderBy(p => p.name).ToArray();
      PlantData[] weeds = Resources.LoadAll<PlantData>("Weeds").Where(p => p != null).OrderBy(p => p.name).ToArray();

      // Seed item(s) that plant each PlantData (from Item.linkedPlant).
      var seedsByPlant = new Dictionary<PlantData, List<Item>>();
      foreach (var item in items)
      {
        if (item.linkedPlant == null) continue;
        foreach (var plant in item.linkedPlant.Where(p => p != null))
        {
          if (!seedsByPlant.TryGetValue(plant, out var list)) seedsByPlant[plant] = list = new List<Item>();
          list.Add(item);
        }
      }

      WriteObjects(Path.Combine(folder, "items.csv"), items,
        new (string, Func<Item, object>)[]
        {
          ("Id", i => i.Id),
          ("modded", i => !Guid.TryParse(i.Id, out _)),
          ("recipeCount", i => i.recipes?.Count ?? 0),
        });

      (string, Func<PlantData, object>)[] plantExtras =
      {
        ("modded", p => IsModdedPlant(p, seedsByPlant)),
        ("seedItems", p => seedsByPlant.TryGetValue(p, out var s) ? string.Join("|", s.Select(Describe)) : ""),
        ("growthSpritesCount", p => p.growthSprites?.Length ?? 0),
      };
      WriteObjects(Path.Combine(folder, "plants.csv"), plants, plantExtras);
      WriteObjects(Path.Combine(folder, "weeds.csv"), weeds, plantExtras);

      WriteRecipes(Path.Combine(folder, "recipes.csv"), items);

      Log.Msg($"Exported {items.Length} items, {plants.Length} plants, {weeds.Length} weeds to {folder}");
      return folder;
    }

    private static bool IsModdedPlant(PlantData plant, Dictionary<PlantData, List<Item>> seedsByPlant)
    {
      return seedsByPlant.TryGetValue(plant, out var seeds) && seeds.Any(s => !Guid.TryParse(s.Id, out _));
    }

    // ============================================================================================
    // Generic object -> CSV
    // ============================================================================================

    /// <summary>One row per object: "name", the extra columns, then every public instance field.</summary>
    private static void WriteObjects<T>(string path, IList<T> objects, (string Name, Func<T, object> Get)[] extras) where T : Object
    {
      FieldInfo[] fields = typeof(T).GetFields(BindingFlags.Public | BindingFlags.Instance);

      var sb = new StringBuilder();
      var header = new List<string> { "name" };
      header.AddRange(extras.Select(e => e.Name));
      header.AddRange(fields.Select(f => f.Name));
      AppendRow(sb, header);

      foreach (var obj in objects)
      {
        var row = new List<string> { obj.name };
        foreach (var extra in extras)
          row.Add(SafeFormat(() => extra.Get(obj)));
        foreach (var field in fields)
          row.Add(SafeFormat(() => field.GetValue(obj)));
        AppendRow(sb, row);
      }

      File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true)); // BOM so Excel reads UTF-8
    }

    /// <summary>One row per recipe, with the ingredients spelled out.</summary>
    private static void WriteRecipes(string path, IEnumerable<Item> items)
    {
      var sb = new StringBuilder();
      AppendRow(sb, new[] { "output", "outputId", "station", "stationType", "productionTime", "mainIngredient", "additionalIngredients", "ingredientCount" });

      foreach (var item in items)
      {
        if (item.recipes == null) continue;
        foreach (var r in item.recipes.Where(r => r != null))
        {
          var additional = r.requiredItems_Additional ?? new List<Item>();
          AppendRow(sb, new[]
          {
            item.itemName,
            item.Id,
            r.buildingUsedToCraft != null ? r.buildingUsedToCraft.name : "",
            r.buildingUsedToCraft != null ? r.buildingUsedToCraft.specialBuildingType.ToString() : "",
            r.productionTime.ToString(CultureInfo.InvariantCulture),
            r.requiredItem != null ? r.requiredItem.itemName : "",
            string.Join("|", additional.Select(a => a != null ? a.itemName : "null")),
            ((r.requiredItem != null ? 1 : 0) + additional.Count).ToString(),
          });
        }
      }

      File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
    }

    private static string SafeFormat(Func<object> get)
    {
      try { return Format(get()); }
      catch (Exception ex) { return "ERROR: " + ex.GetType().Name; }
    }

    /// <summary>Turns a field value into readable text.</summary>
    private static string Format(object value)
    {
      switch (value)
      {
        case null:
          return "";
        case string s:
          return s;
        case float f:
          return f.ToString("0.###", CultureInfo.InvariantCulture);
        case double d:
          return d.ToString("0.###", CultureInfo.InvariantCulture);
        case Color c:
          return "#" + ColorHex(c);
        case Item item:
          return item == null ? "" : Describe(item);
        case Sprite sprite:
          if (sprite == null) return "";
          // size and pivot in pixels: what you need to line up custom art
          return $"{sprite.name} ({sprite.rect.width}x{sprite.rect.height}, pivot {sprite.pivot.x},{sprite.pivot.y}, ppu {sprite.pixelsPerUnit})";
        case GameObject go:
          if (go == null) return "";
          // Plant drop outputs are templates with an ItemRef: show the item they spawn.
          var itemRef = go.GetComponent<ItemRef>();
          return itemRef != null && itemRef.itemRef != null ? Describe(itemRef.itemRef) : go.name;
        case Item.CraftingRecipe recipe:
          return FormatRecipe(recipe);
        case Object unityObject:
          return unityObject == null ? "" : unityObject.name;
        case IEnumerable list:
          var parts = list.Cast<object>().Select(Format).ToList();
          return parts.Count == 0 ? "" : $"[{parts.Count}] " + string.Join(" | ", parts);
        default:
          return Convert.ToString(value, CultureInfo.InvariantCulture);
      }
    }

    private static string FormatRecipe(Item.CraftingRecipe r)
    {
      if (r == null) return "null";
      var ingredients = new List<Item> { r.requiredItem };
      if (r.requiredItems_Additional != null) ingredients.AddRange(r.requiredItems_Additional);
      string station = r.buildingUsedToCraft != null ? r.buildingUsedToCraft.name : "?";
      return $"{station}: {string.Join(" + ", ingredients.Select(i => i != null ? i.itemName : "null"))} ({r.productionTime.ToString(CultureInfo.InvariantCulture)}s)";
    }

    private static string Describe(Item item) => $"{item.itemName} [{item.Id}]";

    private static string ColorHex(Color c)
    {
      Color32 c32 = c;
      return $"{c32.r:x2}{c32.g:x2}{c32.b:x2}{c32.a:x2}";
    }

    private static void AppendRow(StringBuilder sb, IEnumerable<string> cells)
    {
      sb.AppendLine(string.Join(",", cells.Select(Escape)));
    }

    /// <summary>Standard CSV quoting: wrap in quotes when needed and double any quotes inside.</summary>
    private static string Escape(string cell)
    {
      if (cell == null) return "";
      cell = cell.Replace("\r", " ").Replace("\n", " ");
      return cell.IndexOfAny(new[] { ',', '"' }) >= 0 ? "\"" + cell.Replace("\"", "\"\"") + "\"" : cell;
    }
  }
}
