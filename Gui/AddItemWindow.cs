using System;
using System.Linq;
using TinyLib.UI;
using UnityEngine;

namespace TinyUtility.Gui
{
  /// <summary>Search every item (game and modded) and add it to the inventory.</summary>
  public sealed class AddItemWindow : TinyWindow
  {
    private string _search = "";
    private string _amountText = "1";
    private bool _moddedOnly;
    private readonly ScrollList _list = new ScrollList();

    public AddItemWindow() : base("Add Item", new Rect(320, 10, 300, 520))
    {
      MenuOrder = 0;
    }

    protected override void DrawContent()
    {
      TinyUtilityMod.DrawHostOnlyNote();
      GUILayout.BeginHorizontal();
      _search = GUILayout.TextField(_search);
      _amountText = GUILayout.TextField(_amountText, GUILayout.Width(40));
      GUILayout.EndHorizontal();

      _moddedOnly = GUILayout.Toggle(_moddedOnly, " Modded items only");

      int amount = ParseAmount(_amountText);
      var shown = GameActions.AllItems.Where(item => item != null && Matches(item)).ToList();

      if (GUILayout.Button($"Add All Shown Items (x{amount})"))
        GameActions.GiveItems(shown, amount);

      _list.Begin();
      foreach (var item in shown)
      {
        if (GUILayout.Button(item.name))
          GameActions.GiveItem(item, amount);
      }
      _list.End();
    }

    private bool Matches(Item item)
    {
      if (_moddedOnly && !GameActions.IsModdedItem(item)) return false;
      return string.IsNullOrEmpty(_search) || item.name.IndexOf(_search, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    /// <summary>The amount box as a number; empty or invalid text counts as 1 instead of throwing.</summary>
    internal static int ParseAmount(string text) => int.TryParse(text, out int value) && value > 0 ? value : 1;
  }
}
