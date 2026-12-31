using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using MelonLoader;
using TinyLib;
using UnityEngine;

namespace TinyUtility
{
  /// <summary>
  /// Everything the mod can do to the game. The GUI and hotkeys call into here, so this file holds
  /// no UI code and the menu holds no game logic.
  /// </summary>
  public static class GameActions
  {
    private static readonly MelonLogger.Instance Log = new MelonLogger.Instance("TinyUtility");

    private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;

    public const string HostOnly = "Only the host can use cheats in multiplayer.";

    /// <summary>
    /// The game's Manager for an action that changes the farm, or null (with a log message) when no farm is loaded or
    /// the player joined someone else's: the host's game would undo the change there, or never hear of it.
    /// </summary>
    private static Manager RequireManager(string action)
    {
      if (ModNet.IsJoiner)
      {
        Log.Msg(HostOnly);
        return null;
      }
      if (Manager.instance == null)
        Log.Msg($"Can't {action}: no farm is loaded (Manager.instance is null).");
      return Manager.instance;
    }

    // ============================================================================================
    // Time
    // ============================================================================================

    /// <summary>The game speed, read from Unity: the game's own speed key changes it too.</summary>
    public static int TimeScale => Mathf.RoundToInt(Time.timeScale);

    public static void SetTimeScale(int scale)
    {
      if (ModNet.IsJoiner) { Log.Msg(HostOnly); return; } // the host sets the speed
      Time.timeScale = Math.Max(1, scale);
      Log.Msg($"Time scale is {TimeScale}");
    }

    // ============================================================================================
    // Money & inventory
    // ============================================================================================

    public static void SetGold(int amount)
    {
      var manager = RequireManager("set gold");
      if (manager == null) return;
      manager.GoldCurrency = amount; // the property updates the gold display (Manager.SetGoldText)
    }
    
    public static void AddGold(int amount)
    {
      var manager = RequireManager("add gold");
      if (manager == null) return;
      manager.GoldCurrency += amount;
    }

    public static void ClearInventory()
    {
      var manager = RequireManager("clear the inventory");
      if (manager == null) return;
      // Empty the stacks and let Manager.LateUpdate remove them: it also drops their UI slot and their
      // inventorySlotFinder entry, which inventory.Clear() left pointing at stacks the save no longer has.
      foreach (var slot in manager.inventory)
        if (slot != null) slot.amountInStack = 0;
    }

    /// <summary>Adds <paramref name="amount"/> of each item to the inventory.</summary>
    public static void GiveItems(IEnumerable<Item> items, int amount)
    {
      var manager = RequireManager("give items");
      if (manager == null) return;

      var held = items
        .Where(item => item != null)
        .Select(item => new LittleGuy.ItemHeld { item = item, itemRefComp = new ItemRef { itemRef = item } })
        .ToList();
      if (held.Count == 0) return;

      manager.AddItems(held, true, amount);
    }

    public static void GiveItem(Item item, int amount) => GiveItems(new[] { item }, amount);

    /// <summary>Every item the game knows about (including modded ones), or empty before the game has loaded.</summary>
    public static IReadOnlyList<Item> AllItems =>
      (IReadOnlyList<Item>)SaveManager.allLoadedItemsFromResources ?? Array.Empty<Item>();

    /// <summary>
    /// True for items added by mods. The game's own items all have GUID ids; mod items (e.g. TinyLib's
    /// "pack.id") don't. Works without referencing any content library.
    /// </summary>
    public static bool IsModdedItem(Item item) => item != null && !Guid.TryParse(item.Id, out _);

    // ============================================================================================
    // Farm
    // ============================================================================================

    /// <summary>
    /// Unlocks every locked tile on the farm, for free. Does for each tile what the game's private
    /// Manager.PurchaseLand does when you buy one (minus the cost and the achievement stat), then
    /// runs the game's refreshes once at the end instead of once per tile.
    /// The forest trees and bushes on the tiles are deleted outright, with no drops (see ClearForest):
    /// thousands of dropped logs would lag the game.
    /// </summary>
    public static void UnlockAllTiles()
    {
      var manager = RequireManager("unlock tiles");
      if (manager == null) return;

      var tileMap = manager.farmTilemap;
      BoundsInt bounds = tileMap.cellBounds;
      int unlocked = 0;
      var forest = new ForestClearer(manager);
      for (int x = bounds.xMin; x < bounds.xMax; x++)
      {
        for (int y = bounds.yMin; y < bounds.yMax; y++)
        {
          var tile = manager.GetFarmTileAt(x, y);
          if (tile == null || !tile.locked) continue;

          var pos = new Vector2Int(x, y);
          forest.Clear(tile);

          tile.locked = false;
          tile.purchasable = false;
          var pos3 = new Vector3Int(x, y, 0);
          tileMap.SetTile(pos3, manager.farm_Empty);
          manager.flooringTilemap.SetTile(pos3, null); // the game clears flooring (we used to set farm_Empty here)
          manager.CheckRiverObjectsInTile(pos);
          unlocked++;
        }
      }

      forest.Finish();
      if (unlocked == 0)
      {
        Log.Msg("No locked tiles left.");
        return;
      }

      manager.purchasedTileAmount += unlocked; // what land prices are based on, as if bought
      SetPrivateField(manager, "changedFarm", true);
      SetPrivateField(manager, "dirtyFarmBounds", true);
      CallPrivate(manager, "DeselectBuilding");
      manager.CalculateFarmArea();
      manager.CheckForOldForestEnoughCleared();
      CallPrivate(manager, "CheckTile");
      CallPrivate(manager, "CheckPurchasableLand");
      Log.Msg($"Unlocked {unlocked} tiles, deleted {forest.Removed} forest plants.");
    }

    /// <summary>
    /// Deletes the plants on tiles without harvesting them: no drops, no felling animation.
    ///
    /// HarvestPlant can't be used for this: on a locked tile it never destroys a tree that has
    /// a trunk and shadow (the felling animation is meant to), so forest trees stayed standing, and
    /// for others it spawns the drops. So this does HarvestPlant's clean-up by hand:
    ///  * trunk and shadow go back to the game's pool (findTrunkOb / ReturnTrunkOrShadow), unparented
    ///    first because they can be children of the tree, which is destroyed next;
    ///  * the PlantDataHolder leaves plantsInForest / allPlants (and their parallel tran_ and pos_
    ///    lists), in one pass at the end rather than one RemoveAt per tree;
    ///  * the tile's plant fields are reset as HarvestPlant's final-harvest branch does.
    /// Weeds on the tile go the same way.
    /// </summary>
    private sealed class ForestClearer
    {
      private readonly Manager _manager;
      private readonly System.Collections.IDictionary _trunkPool;
      private readonly MethodInfo _returnToPool;
      private readonly HashSet<PlantDataHolder> _removed = new HashSet<PlantDataHolder>();

      public int Removed => _removed.Count;

      public ForestClearer(Manager manager)
      {
        _manager = manager;
        _trunkPool = typeof(Manager).GetField("findTrunkOb", PrivateInstance)?.GetValue(manager) as System.Collections.IDictionary;
        _returnToPool = typeof(Manager).GetMethod("ReturnTrunkOrShadow", PrivateInstance);
        if (_trunkPool == null || _returnToPool == null)
          Log.Warning("Couldn't find the game's trunk/shadow pool; tree trunks and shadows will be destroyed instead.");
      }

      public void Clear(Manager.FarmTileData tile)
      {
        if (tile.objectRef != null)
        {
          Release(tile.treeTrunk);
          Release(tile.treeShadow);
          Delete(tile.objectRef);

          tile.objectRef = null;
          tile.objectTrans = null;
          tile.gameObRef = null;
          tile.cropData = null;
          tile.treeTrunk = null;
          tile.treeShadow = null;
          tile.trunkTrans = null;
          tile.shadowTrans = null;
          tile.hasTreeTrunk = false;
          tile.hasTreeShadow = false;
          tile.isPlanted = false;
          tile.isHarvestable = false;
          tile.isProducable = false;
          tile.isMarkedForHarvest = false;
          tile.growthAmount = 0f;
          tile.produceTime = 0f;
          tile.producedXTimes = 0;
          tile.regrowthsLeft = 0;
        }

        if (tile.weedObjectRef != null)
        {
          Delete(tile.weedObjectRef);
          tile.weedObjectRef = null;
          tile.weedData = null;
          tile.weedGrowth = 0f;
          tile.isWeed = false;
        }
      }

      private void Delete(SpriteRenderer renderer)
      {
        var holder = renderer.GetComponent<PlantDataHolder>();
        if (holder != null) _removed.Add(holder);
        UnityEngine.Object.Destroy(renderer.gameObject);
      }

      private void Release(SpriteRenderer part)
      {
        if (part == null) return;
        GameObject go = part.gameObject;
        if (_trunkPool != null && _returnToPool != null && _trunkPool.Contains(go))
        {
          go.transform.SetParent(null);
          _returnToPool.Invoke(_manager, new[] { _trunkPool[go] });
        }
        else
        {
          UnityEngine.Object.Destroy(go);
        }
      }

      /// <summary>Takes the deleted plants out of the game's plant lists.</summary>
      public void Finish()
      {
        if (_removed.Count == 0) return;
        Filter(_manager.plantsInForest, _manager.tran_plantsInForest, _manager.pos_plantsInForest);
        Filter(_manager.allPlants, _manager.tran_allPlants, _manager.pos_allPlants);
      }

      private void Filter(List<PlantDataHolder> holders, List<Transform> transforms, List<Vector3> positions)
      {
        // The three lists are parallel (same index = same plant), so keep them in step.
        int write = 0;
        for (int read = 0; read < holders.Count; read++)
        {
          if (_removed.Contains(holders[read])) continue;
          holders[write] = holders[read];
          if (read < transforms.Count) transforms[write] = transforms[read];
          if (read < positions.Count) positions[write] = positions[read];
          write++;
        }
        int removed = holders.Count - write;
        holders.RemoveRange(write, removed);
        if (transforms.Count >= write + removed) transforms.RemoveRange(write, removed);
        if (positions.Count >= write + removed) positions.RemoveRange(write, removed);
      }
    }

    private static void CallPrivate(object target, string method)
    {
      MethodInfo m = target.GetType().GetMethod(method, PrivateInstance, null, Type.EmptyTypes, null);
      if (m == null)
      {
        Log.Msg($"Could not find '{method}' in {target.GetType().Name}.");
        return;
      }
      try
      {
        m.Invoke(target, null);
      }
      catch (TargetInvocationException ex)
      {
        Log.Error($"{target.GetType().Name}.{method} failed: {Commands.Describe(ex.InnerException ?? ex)}");
      }
    }

    private static bool SetPrivateField(object target, string fieldName, object value)
    {
      FieldInfo field = target.GetType().GetField(fieldName, PrivateInstance);
      if (field == null)
      {
        Log.Msg($"Could not find '{fieldName}' field in {target.GetType().Name}.");
        return false;
      }
      field.SetValue(target, value);
      return true;
    }

    // ============================================================================================
    // Plants (dev tools)
    // ============================================================================================

    private static PlantData[] _allPlants;

    /// <summary>Every plant the game knows about, including modded ones, by name. Empty before a farm loads.</summary>
    public static IReadOnlyList<PlantData> AllPlants
    {
      get
      {
        if (_allPlants == null || _allPlants.Length == 0 || _allPlants.Any(p => p == null))
        {
          _allPlants = Manager.instance == null
            ? new PlantData[0]
            : Resources.LoadAll<PlantData>("Plants").Where(p => p != null).OrderBy(p => p.name).ToArray();
        }
        return _allPlants;
      }
    }

    /// <summary>True for plants added by mods (TinyLib names them "Pack_Id"; game plants start "p_" or "mush_").</summary>
    public static bool IsModdedPlant(PlantData plant) =>
      plant != null && !plant.name.StartsWith("p_") && !plant.name.StartsWith("mush_");

    /// <summary>The farm tile under the mouse, or null.</summary>
    private static Manager.FarmTileData TileAtCursor(Manager manager) =>
      manager.GetFarmTileAt(manager.currentHover.x, manager.currentHover.y);

    /// <summary>
    /// Plants <paramref name="plant"/> on the empty tilled tile under the mouse, the way the game
    /// spawns grown plants (Manager.CreateGrownPlant). With <paramref name="grown"/> it is ready to
    /// harvest at once; otherwise it starts as a freshly planted seed.
    /// </summary>
    public static void PlantAtCursor(PlantData plant, bool grown)
    {
      var manager = RequireManager("plant");
      if (manager == null || plant == null) return;

      var tile = TileAtCursor(manager);
      if (tile == null)
      {
        Log.Msg("Can't plant: the mouse isn't over a farm tile.");
        return;
      }
      // Same rules as the game's private Manager.IsPlantable.
      if (tile.locked || tile.objectRef != null || tile.isOccupied || tile.isDetailed || !(tile.isDirt || tile.isWaterTile))
      {
        Log.Msg($"Can't plant at {tile.tilePos}: it needs an empty, tilled (or water) tile.");
        return;
      }
      if (plant.isWaterPlant != tile.isWaterTile)
      {
        Log.Msg(plant.isWaterPlant ? $"{plant.name} is a water plant: point at a water tile." : $"{plant.name} needs soil, not water.");
        return;
      }

      // forceGrowthAmount 0 means "random 70-99%" to the game, so a seedling uses a tiny value instead.
      var position = new Vector3(tile.tilePos.x + 0.5f, tile.tilePos.y + 0.5f, 0f);
      manager.CreateGrownPlant(tile, plant, position, isPlant: true, Time.deltaTime, forceGrowthAmount: grown ? 1f : 0.0001f);
      if (grown) GrowTile(manager, tile);
      Log.Msg($"Planted {plant.name} at {tile.tilePos}{(grown ? " (grown)" : "")}.");
    }

    /// <summary>Fully grows the plant under the mouse.</summary>
    public static void GrowAtCursor()
    {
      var manager = RequireManager("grow plants");
      if (manager == null) return;
      var tile = TileAtCursor(manager);
      if (!GrowTile(manager, tile))
        Log.Msg("Nothing to grow under the mouse.");
    }

    /// <summary>Fully grows every plant on the farm (not weeds).</summary>
    public static void GrowAllPlants()
    {
      var manager = RequireManager("grow plants");
      if (manager == null) return;
      int grown = manager.allPlants
        .Where(h => h != null && !h.isWeed)
        .Select(h => h.dataRef)
        .Distinct()
        .Count(tile => GrowTile(manager, tile));
      Log.Msg($"Grew {grown} plant(s).");
    }

    /// <summary>
    /// Sets the tile to the moment growth finishes, then lets the game's SetGrowthSprite do the rest:
    /// last stage sprite, trunk and shadow, sway, and queuing the harvest job. Producers become
    /// ready to pluck.
    /// </summary>
    private static bool GrowTile(Manager manager, Manager.FarmTileData tile)
    {
      PlantData crop = tile?.cropData;
      if (crop == null || tile.objectRef == null || !tile.isPlanted) return false;

      tile.growthAmount = crop.growthTimeInSeconds;
      tile.waterAmount = crop.waterAmount + 1; // no more watering requests for this growth
      if (crop.producer)
      {
        tile.produceTime = crop.produceTimeInSeconds;
        tile.isProducable = true;
      }
      tile.isHarvestable = true;
      tile.objectRef.sprite = manager.SetGrowthSprite(tile, weed: false, producer: crop.producer, out _);
      return true;
    }

    // ============================================================================================
    // Beehives
    // ============================================================================================

    /// <summary>
    /// Gives every beehive on the farm the most honey frames its current level allows (its
    /// honeyFrames[lvl].frames slots), for free. Does what Beehive.AddFrame does after paying:
    /// raise honeyFramesActive, then the private CheckHoneyFrameUpgrade (hides the "add frame"
    /// button) and CheckLevelDetails (shows the frames). honeyFramesActive is saved.
    /// Returns (hives changed, hives found).
    /// </summary>
    public static (int changed, int total) MaxBeehiveFrames()
    {
      if (RequireManager("add beehive frames") == null) return (0, 0);

      FieldInfo levelField = typeof(Beehive).GetField("lvl", PrivateInstance);
      MethodInfo checkUpgrade = typeof(Beehive).GetMethod("CheckHoneyFrameUpgrade", PrivateInstance, null, Type.EmptyTypes, null);
      MethodInfo checkDetails = typeof(Beehive).GetMethod("CheckLevelDetails", PrivateInstance);
      if (levelField == null)
      {
        Log.Warning("Couldn't find Beehive.lvl; can't tell how many frames a hive can have.");
        return (0, 0);
      }

      var hives = UnityEngine.Object.FindObjectsByType<Beehive>(FindObjectsSortMode.None);
      int changed = 0;
      foreach (var hive in hives)
      {
        if (hive == null || hive.honeyFrames == null) continue;
        int level = (int)levelField.GetValue(hive);
        if (level < 0 || level >= hive.honeyFrames.Count || hive.honeyFrames[level]?.frames == null) continue;

        int max = hive.honeyFrames[level].frames.Count;
        if (hive.honeyFramesActive >= max) continue;

        hive.honeyFramesActive = max;
        try
        {
          checkUpgrade?.Invoke(hive, null);
          checkDetails?.Invoke(hive, new object[] { false });
        }
        catch (TargetInvocationException ex)
        {
          Log.Warning($"Beehive refresh failed: {Commands.Describe(ex.InnerException ?? ex)}");
        }
        changed++;
      }
      Log.Msg($"Beehives: {changed} of {hives.Length} now have their maximum frames.");
      return (changed, hives.Length);
    }

    // ============================================================================================
    // Little guys
    // ============================================================================================

    /// <summary>The guy types the person creator can make (SaveManager.allLittleGuyTypes), plus the starter.</summary>
    public static List<GuyType> SpawnableGuyTypes()
    {
      var types = new List<GuyType> { GuyType.Starter };
      var save = SaveManager.instance;
      if (save != null && save.allLittleGuyTypes != null)
        types.AddRange(save.allLittleGuyTypes.Where(t => t != null).Select(t => t.littleGuyType).Where(t => t != GuyType.Undefined && t != GuyType.Starter).Distinct());
      return types;
    }

    /// <summary>
    /// Spawns little guys next to an existing one (so they start on ground they can walk), set up the
    /// way the person creator does it: its littleGuyPrefab, the default job toggles, a random name,
    /// the type's stats and colour, and a row in the little guys menu (+ the type's tab).
    /// </summary>
    public static void SpawnLittleGuys(GuyType type, int count)
    {
      var manager = RequireManager("spawn little guys");
      if (manager == null || count < 1) return;

      GameObject prefab = Resources.FindObjectsOfTypeAll<PersonCreator>()
        .Select(p => p != null ? p.littleGuyPrefab : null)
        .FirstOrDefault(p => p != null);
      if (prefab == null)
      {
        Log.Msg("Can't spawn: couldn't find the person creator's little guy prefab.");
        return;
      }

      LittleGuyRequirements stats = SaveManager.instance?.allLittleGuyTypes?.FirstOrDefault(t => t != null && t.littleGuyType == type);
      LittleGuy anchor = manager.littleGuys.FirstOrDefault(g => g != null);
      Vector3 origin = anchor != null ? anchor.transform.position
                     : Camera.main != null ? new Vector3(Camera.main.transform.position.x, Camera.main.transform.position.y, 0f)
                     : Vector3.zero;
      MethodInfo setupTab = typeof(Manager).GetMethod("LGH_SetupTab", PrivateInstance);

      for (int i = 0; i < count; i++)
      {
        Vector3 pos = origin + new Vector3(UnityEngine.Random.Range(-0.6f, 0.6f), UnityEngine.Random.Range(-0.6f, 0.6f), 0f);
        GameObject go = UnityEngine.Object.Instantiate(prefab, pos, Quaternion.identity);
        go.SetActive(true);
        var guy = go.GetComponent<LittleGuy>();

        bool[] focus = manager.LGH_CheckButtonStuff(GuyType.Undefined); // what the creator uses
        guy.focus_Carry = focus[0];
        guy.focus_Harvest = focus[1];
        guy.focus_Plant = focus[2];
        guy.focus_Water = focus[3];
        guy.enable_Fishing = focus[4];

        manager.littleGuys.Add(guy);
        guy.playerSetName = guy.GetRandomName();
        guy.SetLittleGuyType(type, stats);
        manager.AddLittleGuySlot(guy, manager.littleGuys.Count - 1);
        if (type != GuyType.Undefined && type != GuyType.Starter && setupTab != null)
        {
          try { setupTab.Invoke(manager, new object[] { type, guy }); }
          catch (TargetInvocationException ex) { Log.Warning("LGH_SetupTab: " + Commands.Describe(ex.InnerException ?? ex)); }
        }
        guy.WalkSpeedBaseCheck();
        guy.RecalcFishingExpTarget();
        guy.RecalcLevelupTargetExp();
      }
      Log.Msg($"Spawned {count} {type} little guy(s). You now have {manager.littleGuys.Count}.");
    }

    /// <summary>
    /// Gives little guys enough EXP for <paramref name="levels"/> more levels. The game's own
    /// LittleGuy.Update then levels them up (one level per frame) and runs auto-level, so the new
    /// points are spent if the guy has auto-level on and are left to spend in its menu otherwise.
    /// </summary>
    public static void LevelUpLittleGuys(IEnumerable<LittleGuy> guys, int levels)
    {
      if (RequireManager("level up little guys") == null || levels < 1) return;
      int n = 0;
      foreach (var guy in guys.Where(g => g != null))
      {
        int level = guy.LevelUpCurrentLevel;
        long need = 0;
        for (int k = 1; k <= levels; k++)
          need += ExpForLevel(level + k);
        need -= guy.LevelUpExp; // EXP it already has towards the next level
        guy.LevelUpExp = (int)Math.Min(int.MaxValue, guy.LevelUpExp + Math.Max(0, need));
        n++;
      }
      Log.Msg($"Gave {n} little guy(s) EXP for {levels} level(s).");
    }

    /// <summary>EXP to go from level-1 to <paramref name="level"/> (LittleGuy.RecalcLevelupTargetExp).</summary>
    private static int ExpForLevel(int level) =>
      (int)Math.Round((40 + level * 10) * Math.Exp(level * Math.Log(1.07)));

    public static IReadOnlyList<LittleGuy> LittleGuys =>
      (IReadOnlyList<LittleGuy>)Manager.instance?.littleGuys ?? Array.Empty<LittleGuy>();

    // ============================================================================================
    // Milestones (the game's "progress goals")
    // ============================================================================================

    /// <summary>Milestones in the game's order (Manager.allProgressDatasNew).</summary>
    private static List<ProgressLevelData> AllMilestones(Manager manager) =>
      manager.allProgressDatasNew?.Where(m => m != null).ToList() ?? new List<ProgressLevelData>();

    /// <summary>How many milestones are finished, out of how many. (0, 0) when no farm is loaded.</summary>
    public static (int finished, int total) MilestoneProgress()
    {
      var manager = Manager.instance;
      if (manager == null) return (0, 0);
      var all = AllMilestones(manager);
      return (all.Count(m => manager.progressDatasFinished.Contains(m.progressId)), all.Count);
    }

    /// <summary>One line per milestone, in order: done or not, what it needs and what it unlocks. Null when no farm is loaded.</summary>
    public static List<string> DescribeMilestones()
    {
      var manager = Manager.instance;
      if (manager == null) return null;
      string Names<T>(IEnumerable<T> list) where T : UnityEngine.Object =>
        string.Join(", ", (list ?? Enumerable.Empty<T>()).Where(x => x != null).Select(x => x.name));
      return AllMilestones(manager).Select((m, i) =>
      {
        var parts = new List<string>();
        string needs = string.Join(", ", (m.requiredItemsToUnlock ?? new List<ProgressLevelItem>())
          .Where(r => r?.item != null).Select(r => $"{r.quantityNeeded} {r.item.itemName}"));
        if (needs.Length > 0) parts.Add("needs " + needs);
        foreach (var (label, names) in new[] { ("animals", Names(m.animalsToUnlock)), ("buildings", Names(m.buildingsToUnlock)),
                   ("items", Names(m.itemsToUnlock)), ("cosmetics", Names(m.cosmeticsToUnlock)) })
          if (names.Length > 0) parts.Add(label + ": " + names);
        string done = manager.progressDatasFinished.Contains(m.progressId) ? "[done]" : "[    ]";
        return $"{i + 1}. {done} {m.progressId} | {string.Join(" | ", parts)}";
      }).ToList();
    }

    /// <summary>Completes the current milestone without needing its required items.</summary>
    public static void UnlockNextMilestone() => UnlockMilestones(1);

    /// <summary>Completes every remaining milestone without needing their required items.</summary>
    public static void UnlockAllMilestones() => UnlockMilestones(int.MaxValue);

    /// <summary>
    /// Does what the game's private Manager.CompleteProgressReward does for each milestone, minus the
    /// required-items cost and the reward popup (that popup blocks completing more than one at a time):
    /// unlocks the shop items/buildings, cosmetics and animals, puts the rewards in the inventory and
    /// marks the milestone finished (saved in progressDatasFinished).
    /// </summary>
    private static void UnlockMilestones(int maxCount)
    {
      var manager = RequireManager("unlock milestones");
      if (manager == null) return;

      var remaining = AllMilestones(manager)
        .Where(m => !manager.progressDatasFinished.Contains(m.progressId))
        .Take(maxCount)
        .ToList();
      if (remaining.Count == 0)
      {
        Log.Msg("All milestones are already complete.");
        return;
      }

      MethodInfo addToShop = typeof(Manager).GetMethod("AddBuildingToShop", PrivateInstance);
      var unlockedAnimals = typeof(Manager).GetField("unlockedAnimals", PrivateInstance)?.GetValue(manager) as List<AnimalData>;
      if (addToShop == null)
        Log.Warning("Could not find Manager.AddBuildingToShop; shop unlocks will be skipped.");

      foreach (var milestone in remaining)
      {
        try
        {
          if (addToShop != null)
          {
            foreach (var item in milestone.itemsToUnlock ?? new List<Item>())
              if (item != null) addToShop.Invoke(manager, new object[] { null, item, manager.shopSlots.Count });

            foreach (var building in milestone.buildingsToUnlock ?? new List<BuildingData>())
              if (building != null) addToShop.Invoke(manager, new object[] { building, null, manager.shopSlots.Count });
          }

          foreach (var cosmetic in milestone.cosmeticsToUnlock ?? new List<CosmeticData>())
            if (cosmetic != null) manager.UnlockCosmetic(cosmetic.cosmeticType, cosmetic.idNum);

          if (unlockedAnimals != null)
          {
            foreach (var animal in milestone.animalsToUnlock ?? new List<AnimalData>())
              if (animal != null && !unlockedAnimals.Contains(animal)) unlockedAnimals.Add(animal);
          }

          foreach (var reward in milestone.rewards ?? new List<ProgressLevelItem>())
          {
            if (reward?.item == null || reward.quantityNeeded <= 0) continue;
            GiveItem(reward.item, reward.quantityNeeded);
            manager.CheckItemForUnlocked(reward.item);
          }

          manager.progressDatasFinished.Add(milestone.progressId);
          Log.Msg($"Unlocked milestone '{milestone.progressId}'");
        }
        catch (Exception ex)
        {
          Log.Error($"Failed to unlock milestone '{milestone.progressId}': {Commands.Describe(ex)}");
          break;
        }
      }

      // Refresh what the game normally refreshes after a milestone.
      typeof(Manager).GetMethod("SetupProgressData", PrivateInstance)?.Invoke(manager, null); // next goal / hide panel when done
      manager.CheckStuffInUnlockThing(); // beehives and animal purchase tiles
      if (manager.recipeGrid != null) manager.recipeGrid.CheckForNewRecipes();

      var animalButton = manager.animalButton != null ? manager.animalButton.gameObject : null;
      if (animalButton != null && !animalButton.activeSelf && unlockedAnimals != null && unlockedAnimals.Count > 0)
        animalButton.SetActive(true);
    }

    /// <summary>
    /// Puts everything the shop can ever sell in it now, without finishing milestones: every purchasable
    /// item, plus every item and building a milestone unlocks. Items stay after a reload
    /// (availableItemsForShop is saved). Buildings don't: the game rebuilds them from finished milestones on load.
    /// </summary>
    public static void UnlockAllShopItems()
    {
      var manager = RequireManager("unlock the shop");
      if (manager == null) return;
      MethodInfo addToShop = typeof(Manager).GetMethod("AddBuildingToShop", PrivateInstance);
      if (addToShop == null)
      {
        Log.Warning("Could not find Manager.AddBuildingToShop; nothing unlocked.");
        return;
      }

      var milestones = AllMilestones(manager);
      var items = AllItems.Where(i => i != null && i.purchasable)
        .Concat(milestones.SelectMany(m => m.itemsToUnlock ?? new List<Item>()))
        .Where(i => i != null && !manager.availableItemsForShop.Contains(i))
        .Distinct().ToList();
      var buildings = milestones.SelectMany(m => m.buildingsToUnlock ?? new List<BuildingData>())
        .Where(b => b != null && !b.notPurchasable && !manager.availableBuildingsForShop.Contains(b))
        .Distinct().ToList();

      int failed = 0;
      foreach (var item in items)
      {
        // AddBuildingToShop refuses items that aren't purchasable; milestone items normally are.
        try { addToShop.Invoke(manager, new object[] { null, item, manager.shopSlots.Count }); }
        catch (Exception ex) { failed++; Log.Warning($"Shop: '{item.itemName}' failed: {Commands.Describe(ex)}"); }
      }
      foreach (var building in buildings)
      {
        try { addToShop.Invoke(manager, new object[] { building, null, manager.shopSlots.Count }); }
        catch (Exception ex) { failed++; Log.Warning($"Shop: '{building.name}' failed: {Commands.Describe(ex)}"); }
      }
      Log.Msg($"Shop: added {items.Count + buildings.Count - failed} of {items.Count} item(s) and {buildings.Count} building(s)" +
              (buildings.Count > 0 ? $"; the {buildings.Count} building(s) leave the shop again on reload unless their milestone is done." : "."));
    }

    // ============================================================================================
    // Recipes
    // ============================================================================================

    /// <summary>
    /// Unlocks every recipe. The game treats a recipe as known once its ingredients (and, in the recipe
    /// book, its output) are in Manager.allUnlockedItems, which is saved. So this marks every item that
    /// appears in any recipe as unlocked, then refreshes the recipe book and building recipe grid once.
    /// (Manager.CheckItemForUnlocked does the same per item but rebuilds the recipe book every call.)
    /// </summary>
    public static void UnlockAllRecipes()
    {
      var manager = RequireManager("unlock recipes");
      if (manager == null) return;

      var recipeItems = new HashSet<Item>();
      foreach (var item in AllItems)
      {
        if (item == null) continue;

        if (item.usableForVinegar) // the Useful Barrel's vinegar recipes are based on this flag
          recipeItems.Add(item);

        if (item.recipes == null || item.recipes.Count == 0) continue;
        foreach (var recipe in item.recipes)
        {
          if (recipe == null) continue;
          recipeItems.Add(item); // the output
          if (recipe.requiredItem != null) recipeItems.Add(recipe.requiredItem);
          if (recipe.requiredItems_Additional == null) continue;
          foreach (var extra in recipe.requiredItems_Additional)
            if (extra != null) recipeItems.Add(extra);
        }
      }

      int added = 0;
      foreach (var item in recipeItems)
      {
        if (manager.allUnlockedItemDict.ContainsKey(item)) continue;
        manager.allUnlockedItems.Add(item);
        manager.allUnlockedItemDict[item] = true;
        added++;
      }

      if (added == 0)
      {
        Log.Msg("All recipes are already unlocked.");
        return;
      }

      var recipeBook = RecipeBookHandler.instance != null ? RecipeBookHandler.instance : UnityEngine.Object.FindAnyObjectByType<RecipeBookHandler>();
      if (recipeBook != null) recipeBook.UpdateAllRecipesForNewUnlocks();

      var recipeGrid = manager.recipeGrid != null ? manager.recipeGrid : RecipeGridSelector.instance;
      if (recipeGrid != null) recipeGrid.CheckForNewRecipes();

      Log.Msg($"Unlocked {added} recipe items ({recipeItems.Count} items appear in recipes).");
    }

    // ============================================================================================
    // Debug
    // ============================================================================================

    /// <summary>
    /// Dumps the game's UI sprites, fonts and text styles to "TinyT Exports/UI_&lt;time&gt;" (see UiDumper),
    /// for skinning the menu like the game. Opens the folder afterwards.
    /// </summary>
    public static void DumpUi()
    {
      try
      {
        string folder = UiDumper.DumpAll();
        Application.OpenURL("file:///" + folder.Replace('\\', '/'));
      }
      catch (Exception ex)
      {
        Log.Error("UI dump failed: " + Commands.Describe(ex));
      }
    }

    /// <summary>
    /// Dumps all items, plants, weeds and recipes (see ContentExporter). Opens the folder afterwards.
    /// </summary>
    public static void ExportContentCsv()
    {
      try
      {
        string folder = ContentExporter.ExportAll();
        Application.OpenURL("file:///" + folder.Replace('\\', '/'));
      }
      catch (Exception ex)
      {
        Log.Error("Export failed: " + Commands.Describe(ex));
      }
    }
  }
}
