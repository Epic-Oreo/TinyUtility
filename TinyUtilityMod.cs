using MelonLoader;
using TinyLib;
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
  /// Hotkeys (rebindable in Settings → Controls, TinyLib.Controls):  [ / ]  time scale down / up
  ///           F7  plant the Dev Tools plant under the mouse   F8  grow the plant under the mouse
  /// ('-', '`' and '/' belong to TinyLib's menu.) None fire while typing in a menu text box.
  /// </summary>
  public class TinyUtilityMod : MelonMod
  {
    private static Control _slower, _faster, _plant, _grow;
    internal static Control PlantKey => _plant;
    internal static Control GrowKey => _grow;

    public override void OnInitializeMelon()
    {
      _slower = Controls.Register("TinyUtility", "TimeSlower", "Time scale down (÷2, Shift: −1)", KeyCode.LeftBracket);
      _faster = Controls.Register("TinyUtility", "TimeFaster", "Time scale up (×2, Shift: +1)", KeyCode.RightBracket);
      _plant = Controls.Register("TinyUtility", "PlantAtCursor", "Plant Dev Tools plant", KeyCode.F7);
      _grow = Controls.Register("TinyUtility", "GrowAtCursor", "Grow plant at mouse", KeyCode.F8);
      TinyUI.AddMenuSection("Cheats", DrawCheats);
      TinyUI.RegisterWindow(new AddItemWindow());
      TinyUI.RegisterWindow(new DevToolsWindow());
      UtilityCommands.RegisterAll();
      Guide.Register();
    }

    /// <summary>Says why the cheat buttons do nothing for a player who joined someone else's farm.</summary>
    internal static void DrawHostOnlyNote()
    {
      if (ModNet.IsJoiner) GUILayout.Label(GameActions.HostOnly);
    }

    private static void DrawCheats()
    {
      DrawHostOnlyNote();
      GUILayout.Label($"Time Scale: {GameActions.TimeScale}   ( {Controls.KeyName(_slower.Key)} / {Controls.KeyName(_faster.Key)} halve / double, with Shift -1 / +1 )");

      if (GUILayout.Button("Add 1000 Gold"))
        GameActions.AddGold(1000);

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

      if (GUILayout.Button("Unlock All Shop Items"))
        GameActions.UnlockAllShopItems();
    }

    public override void OnUpdate()
    {
      // Controls don't fire while typing in a text box or choosing a key in Settings.
      // Shift ([ ] become { }) steps by 1; plain keys halve / double.
      bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
      if (_faster.Pressed)
        GameActions.SetTimeScale(shift ? GameActions.TimeScale + 1 : GameActions.TimeScale * 2);
      else if (_slower.Pressed)
        GameActions.SetTimeScale(shift ? GameActions.TimeScale - 1 : GameActions.TimeScale / 2);
      else if (_plant.Pressed)
      {
        if (DevToolsWindow.SelectedPlant != null) GameActions.PlantAtCursor(DevToolsWindow.SelectedPlant, DevToolsWindow.PlantGrown);
        else MelonLogger.Msg("Pick a plant in Dev Tools (or with /plant) first.");
      }
      else if (_grow.Pressed)
        GameActions.GrowAtCursor();
    }
  }
}
