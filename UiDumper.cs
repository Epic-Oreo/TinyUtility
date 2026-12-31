using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using MelonLoader;
using MelonLoader.Utils;
using TinyLib;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace TinyUtility
{
  /// <summary>
  /// Dumps the game's UI art so the mod menu can be skinned to match: every sprite used by uGUI
  /// (Images, button states, toggles) and the other sprites on the same atlases, as PNGs, plus the
  /// fonts and the text styles in use. Writes to "TinyT Exports/UI_&lt;time&gt;/" with an index.html
  /// preview. Run it with the menus you care about loaded (e.g. on a farm); inactive menus count.
  /// </summary>
  public static class UiDumper
  {
    private static readonly MelonLogger.Instance Log = new MelonLogger.Instance("TinyUtility");

    private sealed class SpriteUse
    {
      public int Count;
      public readonly SortedSet<string> Roles = new SortedSet<string>();
      public readonly SortedSet<string> ImageTypes = new SortedSet<string>();
      public readonly SortedSet<string> Tints = new SortedSet<string>();
      public readonly List<string> Paths = new List<string>();

      public void Add(string role, string path, string imageType = null, Color? tint = null)
      {
        Count++;
        Roles.Add(role);
        if (imageType != null) ImageTypes.Add(imageType);
        if (tint.HasValue) Tints.Add(Hex(tint.Value));
        if (Paths.Count < 4 && !Paths.Contains(path)) Paths.Add(path);
      }
    }

    public static string DumpAll()
    {
      string folder = Path.Combine(MelonEnvironment.GameRootDirectory, "TinyT Exports",
                                   "UI_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture));
      string spriteFolder = Path.Combine(folder, "sprites");
      Directory.CreateDirectory(spriteFolder);
      var clock = System.Diagnostics.Stopwatch.StartNew();
      Log.Msg("UI dump: collecting sprites...");

      var uses = CollectSpriteUses();

      // Atlas siblings: sprites on the same textures that aren't on screen right now (other button
      // states, icons for menus not opened yet...).
      var uiTextures = new HashSet<Texture2D>(uses.Keys.Select(s => s.texture).Where(t => t != null));
      foreach (var sprite in Resources.FindObjectsOfTypeAll<Sprite>())
      {
        if (sprite != null && !uses.ContainsKey(sprite) && uiTextures.Contains(sprite.texture))
          uses[sprite] = new SpriteUse();
      }

      // Every plant's and tree's sprites too, labelled by the PlantData that owns them.
      var labels = PlantLabels();
      foreach (var sprite in labels.Keys)
        if (!uses.ContainsKey(sprite)) uses[sprite] = new SpriteUse();

      var rows = WriteSprites(uses, labels, folder);
      Log.Msg($"UI dump: zipping groups ({clock.Elapsed.TotalSeconds:0.0}s)...");
      WriteGroupZips(folder, rows);
      Log.Msg($"UI dump: fonts, text styles and index ({clock.Elapsed.TotalSeconds:0.0}s)...");
      WriteSpritesCsv(Path.Combine(folder, "sprites.csv"), rows);
      string fontsHtml = WriteFonts(folder);
      WriteTextStyles(Path.Combine(folder, "text_styles.csv"));
      WriteIndex(Path.Combine(folder, "index.html"), rows, fontsHtml);

      Log.Msg($"UI dump: {rows.Count} sprites ({uses.Values.Count(u => u.Count > 0)} in use) in {clock.Elapsed.TotalSeconds:0.0}s to {folder}");
      return folder;
    }

    // ============================================================================================
    // Collecting
    // ============================================================================================

    private static Dictionary<Sprite, SpriteUse> CollectSpriteUses()
    {
      var uses = new Dictionary<Sprite, SpriteUse>();
      void Use(Sprite s, string role, Component where, string imageType = null, Color? tint = null)
      {
        if (s == null) return;
        if (!uses.TryGetValue(s, out var u)) uses[s] = u = new SpriteUse();
        u.Add(role, PathOf(where.transform), imageType, tint);
      }

      foreach (var image in Object.FindObjectsByType<Image>(FindObjectsInactive.Include, FindObjectsSortMode.None))
      {
        if (image == null) continue;
        string role = image.GetComponent<Selectable>() is Selectable sel ? sel.GetType().Name + " background" : "Image";
        Use(image.sprite, role, image, image.type.ToString(), image.color);
      }

      foreach (var sel in Object.FindObjectsByType<Selectable>(FindObjectsInactive.Include, FindObjectsSortMode.None))
      {
        if (sel == null) continue;
        string kind = sel.GetType().Name;
        if (sel.transition == Selectable.Transition.SpriteSwap)
        {
          SpriteState st = sel.spriteState;
          Use(st.highlightedSprite, kind + " highlighted", sel);
          Use(st.pressedSprite, kind + " pressed", sel);
          Use(st.selectedSprite, kind + " selected", sel);
          Use(st.disabledSprite, kind + " disabled", sel);
        }
        if (sel is Toggle toggle && toggle.graphic is Image check)
          Use(check.sprite, "Toggle checkmark", toggle);
        if (sel is Scrollbar bar && bar.handleRect != null && bar.handleRect.GetComponent<Image>() is Image handle)
          Use(handle.sprite, "Scrollbar handle", bar);
        if (sel is Slider slider && slider.handleRect != null && slider.handleRect.GetComponent<Image>() is Image knob)
          Use(knob.sprite, "Slider handle", slider);
      }
      return uses;
    }

    /// <summary>Sprite -> (group, tag) from the plant data: growth stages, display, trunk, shadow, particles.</summary>
    private static Dictionary<Sprite, (string Group, string Tag)> PlantLabels()
    {
      var labels = new Dictionary<Sprite, (string, string)>();
      void Add(Sprite s, string group, string tag)
      {
        if (s != null && !labels.ContainsKey(s)) labels[s] = (group, tag);
      }

      foreach (var p in Resources.LoadAll<PlantData>("Plants").Concat(Resources.LoadAll<PlantData>("Weeds")))
      {
        if (p == null) continue;
        string group = "Plant: " + p.name;
        if (p.growthSprites != null)
          for (int i = 0; i < p.growthSprites.Length; i++) Add(p.growthSprites[i], group, "stage " + i);
        Add(p.displaySprite, group, "display");
        Add(p.treeTrunkSprite, group, "trunk");
        Add(p.treeShadowSprite, group, "shadow");
        if (p.particleSpritesToUse != null)
          foreach (var s in p.particleSpritesToUse) Add(s, group, "particle");
      }
      return labels;
    }

    // Unlabelled sprites group by name without the frame number: "Animals_Ducks_Eat_12" -> "Animals_Ducks_Eat".
    private static readonly Regex FrameSuffix = new Regex(@"_\d+$");

    private static string PathOf(Transform t)
    {
      var parts = new List<string>();
      for (; t != null && parts.Count < 8; t = t.parent) parts.Add(t.name);
      parts.Reverse();
      return string.Join("/", parts);
    }

    // ============================================================================================
    // Sprites -> PNG
    // ============================================================================================

    private sealed class Row
    {
      public string File, Name, Texture, Roles, ImageTypes, Tints, Paths, Note, Group, Tag, Folder;
      public int X, Y, W, H, Uses;
      public Vector4 Border;
      public float Ppu;
      public Vector2 Pivot;
    }

    private static List<Row> WriteSprites(Dictionary<Sprite, SpriteUse> uses, Dictionary<Sprite, (string Group, string Tag)> labels,
                                          string folder)
    {
      var rows = new List<Row>();
      var pixelCache = new Dictionary<Texture2D, Color32[]>();
      var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

      Log.Msg($"UI dump: writing {uses.Count} sprites...");
      foreach (var pair in uses.OrderByDescending(p => p.Value.Count).ThenBy(p => p.Key.name))
      {
        if (rows.Count > 0 && rows.Count % 250 == 0) Log.Msg($"UI dump: {rows.Count}/{uses.Count} sprites");
        Sprite sprite = pair.Key;
        var row = new Row
        {
          Name = sprite.name, Texture = sprite.texture != null ? sprite.texture.name : "",
          Uses = pair.Value.Count, Border = sprite.border, Ppu = sprite.pixelsPerUnit, Pivot = sprite.pivot,
          Roles = string.Join(" | ", pair.Value.Roles), ImageTypes = string.Join(" | ", pair.Value.ImageTypes),
          Tints = string.Join(" | ", pair.Value.Tints), Paths = string.Join(" | ", pair.Value.Paths),
        };
        if (labels.TryGetValue(sprite, out var label)) (row.Group, row.Tag) = label;
        else row.Group = FrameSuffix.Replace(sprite.name, "");
        row.Folder = SafeName(row.Group);
        rows.Add(row);

        try
        {
          Rect r;
          try { r = sprite.textureRect; }
          catch { r = sprite.rect; row.Note = "tight-packed: rect used"; }
          row.X = Mathf.RoundToInt(r.x); row.Y = Mathf.RoundToInt(r.y);
          row.W = Mathf.RoundToInt(r.width); row.H = Mathf.RoundToInt(r.height);
          if (row.W <= 0 || row.H <= 0 || sprite.texture == null) { row.Note = "empty"; continue; }

          if (!pixelCache.TryGetValue(sprite.texture, out var all))
            pixelCache[sprite.texture] = all = ReadPixels(sprite.texture);

          int tw = sprite.texture.width;
          var crop = new Color32[row.W * row.H];
          for (int y = 0; y < row.H; y++)
            Array.Copy(all, (row.Y + y) * tw + row.X, crop, y * row.W, row.W);

          string file = SafeName(sprite.name);
          for (int n = 2; !usedNames.Add(row.Folder + "/" + file); n++) file = SafeName(sprite.name) + "_" + n;
          row.File = "sprites/" + row.Folder + "/" + file + ".png";
          Directory.CreateDirectory(Path.Combine(folder, "sprites", row.Folder));
          File.WriteAllBytes(Path.Combine(folder, row.File), PngEncoder.Encode(crop, row.W, row.H));
        }
        catch (Exception ex)
        {
          row.Note = "not exported: " + ex.GetType().Name + " " + ex.Message;
        }
      }
      return rows;
    }

    private static Color32[] ReadPixels(Texture2D tex) => TextureSources.ReadPixels(tex);

    // zips/<group>.zip: one download per group (each group's PNGs are already in their own sprites/<group>/ folder).
    private static void WriteGroupZips(string folder, List<Row> rows)
    {
      string zipFolder = Path.Combine(folder, "zips");
      Directory.CreateDirectory(zipFolder);
      foreach (string group in rows.Where(r => r.File != null).Select(r => r.Folder).Distinct(StringComparer.OrdinalIgnoreCase))
      {
        try { ZipFile.CreateFromDirectory(Path.Combine(folder, "sprites", group), Path.Combine(zipFolder, group + ".zip")); }
        catch (Exception ex) { Log.Warning($"UI dump: zip for {group} failed: {ex.GetType().Name} {ex.Message}"); }
      }
    }

    private static void WriteSpritesCsv(string path, List<Row> rows)
    {
      var sb = new StringBuilder();
      Csv(sb, "file", "group", "tag", "sprite", "texture", "x", "y", "width", "height", "borderLeft", "borderBottom", "borderRight", "borderTop",
          "ppu", "pivotX", "pivotY", "uses", "roles", "imageTypes", "tints", "examplePaths", "note");
      foreach (var r in rows)
        Csv(sb, r.File, r.Group, r.Tag, r.Name, r.Texture, N(r.X), N(r.Y), N(r.W), N(r.H), N(r.Border.x), N(r.Border.y), N(r.Border.z), N(r.Border.w),
            N(r.Ppu), N(r.Pivot.x), N(r.Pivot.y), N(r.Uses), r.Roles, r.ImageTypes, r.Tints, r.Paths, r.Note);
      File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
    }

    // ============================================================================================
    // Fonts and text (by reflection: TextMeshPro and UnityEngine.Font aren't referenced)
    // ============================================================================================

    /// <summary>
    /// fonts.csv: every loaded TMP font asset and Unity Font. The key column is TMP's
    /// sourceFontFile: if it's set, the game's font can be used by the IMGUI menu directly.
    /// TMP atlases are saved as PNGs too. Returns an HTML snippet for the index.
    /// </summary>
    private static string WriteFonts(string folder)
    {
      var sb = new StringBuilder();
      var html = new StringBuilder();
      Csv(sb, "kind", "name", "sourceFontFile (usable by IMGUI)", "pointSize", "atlas", "atlasSize", "populationMode", "fontNames/notes");

      Type tmpFont = FindType("TMPro.TMP_FontAsset");
      if (tmpFont != null)
      {
        foreach (var font in Resources.FindObjectsOfTypeAll(tmpFont))
        {
          object source = Get(font, "sourceFontFile");
          object face = Get(font, "faceInfo");
          var atlas = Get(font, "atlasTexture") as Texture2D;
          string atlasFile = "";
          // The CJK fallback atlases are 8192x8192 and took ~40s to encode; nothing to skin from there.
          if (atlas != null && (long)atlas.width * atlas.height > 2048 * 2048)
            atlasFile = $"skipped: {atlas.width}x{atlas.height} too big";
          else if (atlas != null)
          {
            try
            {
              atlasFile = "fonts/" + SafeName(font.name) + "_atlas.png";
              Directory.CreateDirectory(Path.Combine(folder, "fonts"));
              File.WriteAllBytes(Path.Combine(folder, atlasFile), PngEncoder.Encode(ReadPixels(atlas), atlas.width, atlas.height));
            }
            catch (Exception ex) { atlasFile = "not exported: " + ex.Message; }
          }
          string sourceName = source is Object so && so != null ? so.name : "(none)";
          Csv(sb, "TMP_FontAsset", font.name, sourceName, Str(Get(face, "pointSize")), atlasFile,
              atlas != null ? $"{atlas.width}x{atlas.height}" : "", Str(Get(font, "atlasPopulationMode")), "");
          html.Append($"<li><b>{Esc(font.name)}</b> (TMP) source font: <b>{Esc(sourceName)}</b>, point size {Esc(Str(Get(face, "pointSize")))}" +
                      (atlasFile.EndsWith(".png") ? $" - <a href=\"{atlasFile}\">atlas</a>" : "") + "</li>");
        }
      }

      Type unityFont = FindType("UnityEngine.Font");
      if (unityFont != null)
      {
        foreach (var font in Resources.FindObjectsOfTypeAll(unityFont))
        {
          var names = Get(font, "fontNames") as string[];
          Csv(sb, "Font", font.name, "(is one)", Str(Get(font, "fontSize")), "", "", Str(Get(font, "dynamic")),
              names != null ? string.Join(" | ", names) : "");
          html.Append($"<li><b>{Esc(font.name)}</b> (Unity Font, size {Esc(Str(Get(font, "fontSize")))})</li>");
        }
      }

      File.WriteAllText(Path.Combine(folder, "fonts.csv"), sb.ToString(), new UTF8Encoding(true));
      return html.ToString();
    }

    /// <summary>text_styles.csv: each font/size/colour combination used by the game's text, most used first.</summary>
    private static void WriteTextStyles(string path)
    {
      var styles = new Dictionary<string, (int Count, string Example, string Path)>();
      void Add(Component c, string kind)
      {
        if (c == null) return;
        object font = Get(c, "font");
        string fontName = font is Object fo && fo != null ? fo.name : "(none)";
        object color = Get(c, "color");
        string key = string.Join("\u0001", kind, fontName, Str(Get(c, "fontSize")), color is Color col ? Hex(col) : "",
                                 Str(Get(c, "fontStyle")), Str(Get(c, "alignment")));
        string text = (Get(c, "text") as string ?? "").Replace("\n", " ");
        if (text.Length > 40) text = text.Substring(0, 40) + "...";
        styles[key] = styles.TryGetValue(key, out var s)
          ? (s.Count + 1, string.IsNullOrEmpty(s.Example) ? text : s.Example, s.Path)
          : (1, text, PathOf(c.transform));
      }

      Type tmpText = FindType("TMPro.TMP_Text");
      if (tmpText != null)
        foreach (var o in Object.FindObjectsByType(tmpText, FindObjectsInactive.Include, FindObjectsSortMode.None))
          Add(o as Component, "TMP");
      foreach (var o in Object.FindObjectsByType<Text>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        Add(o, "uGUI Text");

      var sb = new StringBuilder();
      Csv(sb, "count", "kind", "font", "fontSize", "color", "fontStyle", "alignment", "exampleText", "examplePath");
      foreach (var pair in styles.OrderByDescending(p => p.Value.Count))
      {
        string[] k = pair.Key.Split('\u0001');
        Csv(sb, N(pair.Value.Count), k[0], k[1], k[2], k[3], k[4], k[5], pair.Value.Example, pair.Value.Path);
      }
      File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
    }

    // ============================================================================================
    // index.html: everything at 4x on a checkerboard, to pick from
    // ============================================================================================

    private static void WriteIndex(string path, List<Row> rows, string fontsHtml)
    {
      var sb = new StringBuilder();
      sb.Append("<!DOCTYPE html><meta charset=\"utf-8\"><title>Tiny Terraces UI sprites</title><style>" +
                "body{font:13px sans-serif;background:#222;color:#ddd;margin:16px}" +
                ".grid{display:flex;flex-wrap:wrap;gap:10px}" +
                ".c{background:#333;padding:8px;border-radius:4px;width:220px}" +
                ".c img{image-rendering:pixelated;max-width:204px;max-height:160px;" +
                "background:repeating-conic-gradient(#555 0 25%,#444 0 50%) 0 0/16px 16px}" +
                "summary{cursor:pointer;padding:4px 0}details .grid{margin:6px 0 14px}a{color:#8bf}" +
                ".s{color:#fc6}.u{color:#8c8}small{color:#999;word-break:break-all}</style>");
      sb.Append("<h1>Tiny Terraces UI sprites</h1><p>Grouped by owner: <b>Plant:</b> groups come from the game's plant data " +
                "(growth stages, trunk, shadow); the rest are grouped by name without the frame number. Groups with on-screen UI " +
                "sprites come first. <span class=\"s\">Sliced</span> sprites with a border are the 9-slice panels and buttons a " +
                "GUIStyle can stretch. Each group's PNGs are in sprites/&lt;group&gt;/ and zips/&lt;group&gt;.zip. " +
                "Full data: sprites.csv, fonts.csv, text_styles.csv.</p>");
      sb.Append("<h2>Fonts</h2><ul>" + fontsHtml + "</ul><h2>Sprites</h2>" +
                "<input id=\"q\" placeholder=\"Filter groups and sprites (e.g. duck, apple)\" autofocus " +
                "style=\"width:360px;padding:6px;margin-bottom:10px\" oninput=\"filter(this.value)\">");
      var groups = rows.GroupBy(r => r.Group)
                       .OrderByDescending(g => g.Sum(r => r.Uses)).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase);
      foreach (var g in groups)
      {
        // Natural frame order: _2 before _10.
        var members = g.OrderBy(r => FrameSuffix.Replace(r.Name, ""))
                       .ThenBy(r => int.TryParse(FrameSuffix.Match(r.Name).Value.TrimStart('_'), out int n) ? n : -1).ToList();
        string keys = (g.Key + " " + string.Join(" ", members.Select(r => r.Name))).ToLowerInvariant();
        sb.Append($"<details data-k=\"{Esc(keys)}\"><summary><b>{Esc(g.Key)}</b> ({members.Count})");
        if (members.Any(r => r.File != null))
          sb.Append($" · <a href=\"zips/{Esc(members[0].Folder)}.zip\" download>zip</a>" +
                    $" · <a href=\"sprites/{Esc(members[0].Folder)}/\">folder</a>");
        sb.Append("</summary><div class=\"grid\">");
        foreach (var r in members) AppendCard(sb, r);
        sb.Append("</div></details>");
      }
      sb.Append("<script>function filter(q){q=q.trim().toLowerCase();for(const d of document.querySelectorAll('details')){" +
                "const hit=!q||d.dataset.k.includes(q);d.style.display=hit?'':'none';d.open=!!q&&hit;}}</script>");
      File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
    }

    private static void AppendCard(StringBuilder sb, Row r)
    {
      bool sliced = r.Border != Vector4.zero;
      sb.Append("<div class=\"c\">");
      if (r.File != null)
        sb.Append($"<img loading=\"lazy\" src=\"{r.File}\" width=\"{Math.Min(r.W * 4, 204)}\"><br>");
      sb.Append($"<b>{Esc(r.Name)}</b> {r.W}x{r.H}<br>");
      if (!string.IsNullOrEmpty(r.Tag)) sb.Append($"<span class=\"u\">{Esc(r.Tag)}</span><br>");
      if (sliced) sb.Append($"<span class=\"s\">border L{N(r.Border.x)} B{N(r.Border.y)} R{N(r.Border.z)} T{N(r.Border.w)}</span><br>");
      sb.Append(r.Uses > 0 ? $"<span class=\"u\">used {r.Uses}x: {Esc(r.Roles)}</span><br>" : "<small>not on screen</small><br>");
      if (!string.IsNullOrEmpty(r.Tints)) sb.Append($"<small>tints {Esc(r.Tints)}</small><br>");
      if (!string.IsNullOrEmpty(r.Paths)) sb.Append($"<small>{Esc(r.Paths)}</small>");
      if (!string.IsNullOrEmpty(r.Note)) sb.Append($"<br><small>{Esc(r.Note)}</small>");
      sb.Append("</div>");
    }

    // ============================================================================================
    // Helpers
    // ============================================================================================

    private static Type FindType(string fullName) =>
      AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(fullName, false)).FirstOrDefault(t => t != null);

    private static object Get(object obj, string member)
    {
      if (obj == null) return null;
      try
      {
        Type t = obj.GetType();
        var p = t.GetProperty(member, BindingFlags.Public | BindingFlags.Instance);
        if (p != null) return p.GetValue(obj, null);
        return t.GetField(member, BindingFlags.Public | BindingFlags.Instance)?.GetValue(obj);
      }
      catch
      {
        return null;
      }
    }

    private static string Str(object o) =>
      o == null ? "" : o is float f ? f.ToString("0.##", CultureInfo.InvariantCulture) : Convert.ToString(o, CultureInfo.InvariantCulture);

    private static string N(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    private static string Hex(Color c)
    {
      Color32 c32 = c;
      return $"#{c32.r:x2}{c32.g:x2}{c32.b:x2}" + (c32.a < 255 ? $"{c32.a:x2}" : "");
    }

    private static string SafeName(string name)
    {
      var chars = name.Select(ch => char.IsLetterOrDigit(ch) || ch == '_' || ch == '-' ? ch : '_').ToArray();
      string s = new string(chars);
      return s.Length == 0 ? "sprite" : s;
    }

    private static string Esc(string s) => WebUtility.HtmlEncode(s ?? "");

    private static void Csv(StringBuilder sb, params string[] cells)
    {
      sb.AppendLine(string.Join(",", cells.Select(c =>
      {
        c = (c ?? "").Replace("\r", " ").Replace("\n", " ");
        return c.IndexOfAny(new[] { ',', '"' }) >= 0 ? "\"" + c.Replace("\"", "\"\"") + "\"" : c;
      })));
    }
  }
}
