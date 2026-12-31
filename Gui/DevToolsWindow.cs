using System;
using System.Collections.Generic;
using TinyLib.UI;
using UnityEngine;

namespace TinyUtility.Gui
{
  /// <summary>Debug tools: the UI dump, spawning and levelling little guys, planting and growing.</summary>
  public sealed class DevToolsWindow : TinyWindow
  {
    /// <summary>The plant F7 plants under the mouse (picked here or with /plant).</summary>
    public static PlantData SelectedPlant { get; set; }

    /// <summary>Whether F7 plants it fully grown.</summary>
    public static bool PlantGrown { get; private set; } = true;

    private int _guyTypeIndex;
    private string _guyCountText = "1";
    private string _plantSearch = "";
    private bool _moddedPlantsOnly;
    private readonly ScrollList _plantList = new ScrollList();

    public DevToolsWindow() : base("Dev Tools", new Rect(630, 10, 320, 640))
    {
      MenuOrder = 10;
    }

    protected override void DrawContent()
    {
      TinyUtilityMod.DrawHostOnlyNote();
      if (GUILayout.Button("Dump UI Sprites & Fonts"))
        GameActions.DumpUi();
      if (GUILayout.Button("Export Items & Plants (CSV)"))
        GameActions.ExportContentCsv();
      if (GUILayout.Button("Clear Inventory"))
        GameActions.ClearInventory();

      // ---- Little guys ----
      GUILayout.Space(6);
      GUILayout.Label($"Little Guys ({GameActions.LittleGuys.Count})", TinyUI.HeaderLabel);
      List<GuyType> types = GameActions.SpawnableGuyTypes();
      _guyTypeIndex = types.Count == 0 ? 0 : ((_guyTypeIndex % types.Count) + types.Count) % types.Count;
      GUILayout.BeginHorizontal();
      if (GUILayout.Button("<", GUILayout.ExpandWidth(false))) _guyTypeIndex--;
      GUILayout.Label(types.Count > 0 ? types[_guyTypeIndex].ToString() : "-", TinyUI.CenteredLabel);
      if (GUILayout.Button(">", GUILayout.ExpandWidth(false))) _guyTypeIndex++;
      _guyCountText = GUILayout.TextField(_guyCountText, GUILayout.Width(40));
      if (GUILayout.Button("Spawn", GUILayout.ExpandWidth(false)) && types.Count > 0)
        GameActions.SpawnLittleGuys(types[_guyTypeIndex], Math.Min(AddItemWindow.ParseAmount(_guyCountText), 50));
      GUILayout.EndHorizontal();
      GUILayout.BeginHorizontal();
      if (GUILayout.Button("Level Up All +1"))
        GameActions.LevelUpLittleGuys(GameActions.LittleGuys, 1);
      if (GUILayout.Button("+5", GUILayout.ExpandWidth(false)))
        GameActions.LevelUpLittleGuys(GameActions.LittleGuys, 5);
      GUILayout.EndHorizontal();

      // ---- Plants ----
      GUILayout.Space(6);
      GUILayout.Label("Plants", TinyUI.HeaderLabel);
      GUILayout.Label($"{TinyUtilityMod.PlantKey.KeysText} plants the selected plant under the mouse. {TinyUtilityMod.GrowKey.KeysText} grows the plant under the mouse.", TinyUI.SmallLabel);
      if (GUILayout.Button("Grow All Plants"))
        GameActions.GrowAllPlants();

      GUILayout.BeginHorizontal();
      _plantSearch = GUILayout.TextField(_plantSearch);
      _moddedPlantsOnly = GUILayout.Toggle(_moddedPlantsOnly, " Modded", GUILayout.ExpandWidth(false));
      GUILayout.EndHorizontal();
      PlantGrown = GUILayout.Toggle(PlantGrown, " Plant fully grown");
      GUILayout.Label("Selected: " + (SelectedPlant != null ? SelectedPlant.name : "(none)"));

      _plantList.Begin();
      foreach (var plant in GameActions.AllPlants)
      {
        if (_moddedPlantsOnly && !GameActions.IsModdedPlant(plant)) continue;
        if (!string.IsNullOrEmpty(_plantSearch) && plant.name.IndexOf(_plantSearch, StringComparison.OrdinalIgnoreCase) < 0) continue;
        string label = plant == SelectedPlant ? "> " + plant.name + " <" : plant.name;
        if (GUILayout.Button(label))
          SelectedPlant = plant;
      }
      if (GameActions.AllPlants.Count == 0)
        GUILayout.Label("(load a farm)");
      _plantList.End();
    }
  }
}
