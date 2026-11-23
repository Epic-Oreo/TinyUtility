using MelonLoader;
using TinyLib.UI;
using TinyUtility.Gui;
using UnityEngine;

namespace TinyUtility
{
  /// <summary>
  /// Cheats and debug tools for Tiny Terraces, built on TinyLib's menu: a "Cheats" section in the
  /// main menu, the Add Item and Dev Tools windows, and console commands (UtilityCommands). The
  /// actions themselves are in GameActions.
  ///
  /// Hotkeys:  [ / ]  time scale down / up
  ///           F7  plant the Dev Tools plant under the mouse   F8  grow the plant under the mouse
  /// ('-', '`' and '/' belong to TinyLib's menu.) None fire while typing in a menu text box.
  /// </summary>
  public class TinyUtilityMod : MelonMod
  {
    public override void OnInitializeMelon()
    {
      TinyUI.AddMenuSection("Cheats", DrawCheats);
      TinyUI.RegisterWindow(new AddItemWindow());
      TinyUI.RegisterWindow(new DevToolsWindow());
      UtilityCommands.RegisterAll();
    }

    private static void DrawCheats()
    {
      GUILayout.Label($"Time Scale: {GameActions.TimeScale}   ( [ / ] to change )");

      if (GUILayout.Button("Add 1000 Gold"))
        GameActions.AddGold(1000);

      if (GUILayout.Button("Clear Inventory"))
        GameActions.ClearInventory();

      if (GUILayout.Button("Unlock All Tiles"))
        GameActions.UnlockAllTiles();

      var (finished, total) = GameActions.MilestoneProgress();
      GUILayout.Label(total > 0 ? $"Milestones: {finished} / {total}" : "Milestones: (load a farm)");
      GUILayout.BeginHorizontal();
      if (GUILayout.Button("Unlock Next Milestone"))
        GameActions.UnlockNextMilestone();
      if (GUILayout.Button("Unlock All Milestones"))
        GameActions.UnlockAllMilestones();
      GUILayout.EndHorizontal();

      if (GUILayout.Button("Unlock All Recipes"))
        GameActions.UnlockAllRecipes();

      if (GUILayout.Button("Export Items & Plants (CSV)"))
        GameActions.ExportContentCsv();
    }

    public override void OnUpdate()
    {
      if (TinyUI.IsTyping) return; // the keys are going into a text box

      if (Input.GetKeyDown(KeyCode.RightBracket))
        GameActions.ChangeTimeScale(+1);
      else if (Input.GetKeyDown(KeyCode.LeftBracket))
        GameActions.ChangeTimeScale(-1);
      else if (Input.GetKeyDown(KeyCode.F7))
      {
        if (DevToolsWindow.SelectedPlant != null) GameActions.PlantAtCursor(DevToolsWindow.SelectedPlant, DevToolsWindow.PlantGrown);
        else MelonLogger.Msg("Pick a plant in Dev Tools (or with /plant) first.");
      }
      else if (Input.GetKeyDown(KeyCode.F8))
        GameActions.GrowAtCursor();
    }
  }
}
