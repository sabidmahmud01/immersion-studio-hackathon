using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

public partial class DesktopDesigner
{
    string furnitureType = "";
    GUIStyle headingStyle, labelStyle, mutedStyle, buttonStyle, activeStyle, cardStyle, searchStyle, smallStyle;
    readonly List<Texture2D> uiTextures = new List<Texture2D>();
    readonly Color ink = new Color(.91f, .94f, .98f), muted = new Color(.56f, .63f, .73f), accent = new Color(.32f, .88f, .74f);
    const float RowHeight = 43;
    static string FriendlyName(string value)
    {
        value = value.Replace("(Clone)", "").Replace("SM_LPI_", "");
        value = Regex.Replace(value, @"^\d+_", "").Replace('_', ' ');
        value = Regex.Replace(value, @"^(Seat|Bed|Table|Storage|Ware|Appl|Tech|Util|Light|Kids|Kitchen|Decor) ", "");
        return Regex.Replace(value, @"(?<=[a-z])(?=[A-Z])", " ").Trim();
    }

    static string CategoryName(string value) => Regex.Replace(value, @"^\d+_", "").Replace('_', ' ');
    static string ItemType(DesignerCatalog.Item item)
    {
        var parts = item.prefab.name.Replace("SM_LPI_", "").Split('_');
        string value = parts.Length > 1 && !int.TryParse(parts[1], out _) ? parts[1] : parts[0];
        if (item.category.Contains("Bedroom"))
        {
            switch (value)
            {
                case "Base":
                    return "Bed frames";
                case "Double":
                    return "Double beds";
                case "Bunk":
                    return "Bunk beds";
                case "Canopy":
                    return "Canopy beds";
                case "Nightstand":
                    return "Bedside tables";
            }
        }

        return Regex.Replace(value, @"(?<=[a-z])(?=[A-Z])", " ");
    }

    Texture2D Rounded(Color color)
    {
        const int size = 24;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        texture.hideFlags = HideFlags.HideAndDontSave;
        texture.wrapMode = TextureWrapMode.Clamp;
        var pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = Mathf.Max(0, 7 - Mathf.Min(x, size - 1 - x));
                float dy = Mathf.Max(0, 7 - Mathf.Min(y, size - 1 - y));
                var pixel = color;
                pixel.a *= Mathf.Clamp01(7.5f - Mathf.Sqrt(dx * dx + dy * dy));
                pixels[y * size + x] = pixel;
            }

        texture.SetPixels(pixels);
        texture.Apply();
        uiTextures.Add(texture);
        return texture;
    }

    void EnsureStyles()
    {
        if (buttonStyle != null)
            return;
        headingStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 24,
            fontStyle = FontStyle.Bold
        };
        headingStyle.normal.textColor = ink;
        labelStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 13,
            wordWrap = true
        };
        labelStyle.normal.textColor = ink;
        mutedStyle = new GUIStyle(labelStyle)
        {
            fontSize = 11
        };
        mutedStyle.normal.textColor = muted;
        smallStyle = new GUIStyle(mutedStyle)
        {
            alignment = TextAnchor.MiddleCenter
        };
        buttonStyle = new GUIStyle(GUI.skin.button)
        {
            fontSize = 12,
            border = new RectOffset(8, 8, 8, 8),
            padding = new RectOffset(12, 12, 6, 6),
            alignment = TextAnchor.MiddleCenter
        };
        buttonStyle.normal.background = Rounded(new Color(.14f, .19f, .25f));
        buttonStyle.normal.textColor = ink;
        buttonStyle.hover.background = Rounded(new Color(.20f, .28f, .35f));
        buttonStyle.hover.textColor = Color.white;
        buttonStyle.active.background = Rounded(new Color(.18f, .38f, .37f));
        buttonStyle.active.textColor = accent;
        buttonStyle.focused.background = buttonStyle.normal.background;
        buttonStyle.focused.textColor = ink;
        activeStyle = new GUIStyle(buttonStyle);
        activeStyle.normal.background = Rounded(new Color(.13f, .30f, .29f));
        activeStyle.normal.textColor = accent;
        cardStyle = new GUIStyle(buttonStyle)
        {
            alignment = TextAnchor.MiddleLeft
        };
        searchStyle = new GUIStyle(GUI.skin.textField)
        {
            fontSize = 13,
            border = new RectOffset(8, 8, 8, 8),
            padding = new RectOffset(12, 12, 10, 8)
        };
        searchStyle.normal.background = Rounded(new Color(.065f, .09f, .13f));
        searchStyle.normal.textColor = ink;
        searchStyle.focused.background = Rounded(new Color(.12f, .19f, .24f));
        searchStyle.focused.textColor = ink;
    }

    static void Fill(Rect rect, Color color)
    {
        var previous = GUI.color;
        GUI.color = color;
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
        GUI.color = previous;
    }

    bool Button(Rect rect, string text, bool active = false) => GUI.Button(rect, text, active ? activeStyle : buttonStyle);
    void Navigate(string nextCategory, string nextType = "")
    {
        category = nextCategory;
        furnitureType = nextType;
        search = "";
        scroll = Vector2.zero;
        GUIUtility.keyboardControl = 0;
    }

    void OnGUI()
    {
        if (!view)
            return;
        EnsureStyles();
        float width = SidebarWidth;
        GUI.DrawTexture(new Rect(width, 0, Screen.width - width, Screen.height), screen, ScaleMode.StretchToFill, false);
        Fill(new Rect(0, 0, width, Screen.height), new Color(.075f, .10f, .14f));
        Fill(new Rect(width - 1, 0, 1, Screen.height), new Color(.2f, .27f, .33f));
        GUI.Label(new Rect(22, 18, width - 44, 32), "ROOM STUDIO", headingStyle);
        GUI.Label(new Rect(23, 54, width - 46, 20), "YOUR SPACE. BUILT TOGETHER.", mutedStyle);
        GUI.Label(new Rect(22, 88, width - 44, 24), "Furniture library", labelStyle);
        GUI.SetNextControlName("CatalogueSearch");
        var query = GUI.TextField(new Rect(20, 117, width - 40, 38), search, searchStyle);
        if (query != search)
        {
            search = query;
            scroll = Vector2.zero;
        }

        if (string.IsNullOrEmpty(search) && GUI.GetNameOfFocusedControl() != "CatalogueSearch")
            GUI.Label(new Rect(32, 127, width - 64, 20), "Search all furniture…", mutedStyle);
        // Breadcrumbs keep the entire category list one click away at any depth.
        float breadcrumbY = 166;
        if (Button(new Rect(20, breadcrumbY, 90, 30), "Categories", string.IsNullOrEmpty(category)))
            Navigate("");
        if (!string.IsNullOrEmpty(category))
        {
            if (Button(new Rect(116, breadcrumbY, width - 136, 30), CategoryName(category) + "  /", string.IsNullOrEmpty(furnitureType)))
                Navigate(category);
        }

        float controlWidth = (width - 52) / 3;
        if (Button(new Rect(20, 204, controlWidth, 30), "Snap " + (snap ? "on" : "off"), snap))
            snap = !snap;
        if (Button(new Rect(26 + controlWidth, 204, controlWidth, 30), "Grid", grid))
            grid = !grid;
        if (Button(new Rect(32 + controlWidth * 2, 204, controlWidth, 30), spacing.ToString("0.##") + " m"))
            CycleSpacing();
        float listTop = 246;
        if (!string.IsNullOrEmpty(furnitureType) && string.IsNullOrWhiteSpace(search))
        {
            GUI.Label(new Rect(23, listTop, width - 46, 24), furnitureType, labelStyle);
            listTop += 30;
        }

        float inspectorHeight = Screen.height >= 650 ? 158 : 92;
        var listRect = new Rect(18, listTop, width - 36, Mathf.Max(30, Screen.height - listTop - inspectorHeight - 12));
        if (catalog && catalog.items != null)
            DrawCatalogue(listRect);
        else
            GUI.Label(listRect, "The furniture library is loading.", mutedStyle);
        DrawSelection(new Rect(0, Screen.height - inspectorHeight, width, inspectorHeight));
        DrawToolbar(width);
        Fill(new Rect(width, Screen.height - 42, Screen.width - width, 42), new Color(.075f, .10f, .14f, .96f));
        string hint = looking ? "WASD  move     Q / E  down / up     Shift  faster     Wheel  speed" : placing ? "R / Shift+R  rotate     Wheel  rotate     Esc  cancel" : "Drag  move furniture     RMB + WASD  fly     Q / E  height     F  focus";
        GUI.Label(new Rect(width + 18, Screen.height - 40, Screen.width - width - 36, 19), message, labelStyle);
        GUI.Label(new Rect(width + 18, Screen.height - 20, Screen.width - width - 36, 18), hint, mutedStyle);
        if (placing)
        {
            var badge = new Rect(width + 18, 74, Mathf.Min(320, Screen.width - width - 36), 36);
            Fill(badge, valid ? new Color(.1f, .32f, .26f, .95f) : new Color(.37f, .12f, .17f, .95f));
            GUI.Label(new Rect(badge.x + 12, badge.y + 8, badge.width - 24, 24), valid ? (dragging ? "Release to place" : "Click to place") : "Choose clear floor space", labelStyle);
        }
    }

    void DrawCatalogue(Rect area)
    {
        var all = catalog.items.Where(i => i.prefab).ToArray();
        bool searching = !string.IsNullOrWhiteSpace(search);
        if (!searching && (string.IsNullOrEmpty(category) || string.IsNullOrEmpty(furnitureType)))
        {
            bool categories = string.IsNullOrEmpty(category);
            var entries = categories ? all.GroupBy(i => i.category).OrderBy(g => g.Key).Select(g => (key: g.Key, count: g.Count())).ToArray() : all.Where(i => i.category == category).GroupBy(ItemType).OrderBy(g => g.Key).Select(g => (key: g.Key, count: g.Count())).ToArray();
            scroll = GUI.BeginScrollView(area, scroll, new Rect(0, 0, area.width - 16, entries.Length * RowHeight));
            for (int i = 0; i < entries.Length; i++)
            {
                var row = new Rect(0, i * RowHeight, area.width - 18, RowHeight - 5);
                if (row.yMax < scroll.y || row.y > scroll.y + area.height)
                    continue;
                if (GUI.Button(row, "", cardStyle))
                {
                    if (categories)
                        Navigate(entries[i].key);
                    else
                        Navigate(category, entries[i].key);
                }

                GUI.Label(new Rect(row.x + 12, row.y + 10, row.width - 60, 24), categories ? CategoryName(entries[i].key) : entries[i].key, labelStyle);
                GUI.Label(new Rect(row.xMax - 48, row.y + 11, 40, 22), entries[i].count + "  ›", mutedStyle);
            }

            GUI.EndScrollView();
            return;
        }

        var items = all.Where(i => searching ? (FriendlyName(i.label) + " " + CategoryName(i.category) + " " + ItemType(i)).IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0 : i.category == category && ItemType(i) == furnitureType).ToArray();
        if (items.Length == 0)
        {
            GUI.Label(area, "No matching furniture. Try another name.", mutedStyle);
            return;
        }

        float cardWidth = (area.width - 26) * .5f, cardHeight = 148;
        scroll = GUI.BeginScrollView(area, scroll, new Rect(0, 0, area.width - 16, Mathf.Ceil(items.Length / 2f) * (cardHeight + 10)));
        for (int i = 0; i < items.Length; i++)
        {
            var card = new Rect(i % 2 * (cardWidth + 10), i / 2 * (cardHeight + 10), cardWidth, cardHeight);
            if (card.yMax < scroll.y || card.y > scroll.y + area.height)
                continue;
            if (GUI.Button(card, "", cardStyle))
            {
                Spawn(items[i].prefab);
                GUIUtility.keyboardControl = 0;
            }

            var thumbnail = Thumbnail(items[i]);
            if (thumbnail)
                GUI.DrawTexture(new Rect(card.x + 10, card.y + 8, card.width - 20, 96), thumbnail, ScaleMode.ScaleToFit);
            GUI.Label(new Rect(card.x + 10, card.y + 108, card.width - 20, 36), FriendlyName(items[i].prefab.name), labelStyle);
        }

        GUI.EndScrollView();
    }

    void DrawSelection(Rect rect)
    {
        Fill(rect, selected ? new Color(.10f, .23f, .23f) : new Color(.095f, .13f, .18f));
        if(selected)Fill(new Rect(rect.x,rect.y,4,rect.height),accent);
        GUI.Label(new Rect(22, rect.y + 12, rect.width - 44, 20), selected ? "SELECTED ITEM" : "DIRECT MANIPULATION", mutedStyle);
        GUI.Label(new Rect(22, rect.y + 35, rect.width - 44, 36), selected ? FriendlyName(selected.name) : "Click and drag any furniture.", labelStyle);
        if (rect.height > 100)
        {
            GUI.Label(new Rect(22, rect.y + 72, rect.width - 44, 34), selected ? "R  rotate  ·  Shift+R  reverse\nCtrl+D  duplicate  ·  Delete  remove" : "Choose a category, then a furniture type.\nClick a thumbnail to place it in the room.", mutedStyle);
            bool previous = GUI.enabled;
            GUI.enabled = selected && !placing && !Busy();
            if (Button(new Rect(20, rect.y + 115, (rect.width - 48) / 2, 30), "Duplicate  Ctrl+D"))
                Duplicate();
            if (Button(new Rect(28 + (rect.width - 48) / 2, rect.y + 115, (rect.width - 48) / 2, 30), "Delete"))
                Delete();
            GUI.enabled = previous;
        }
    }

    void DrawToolbar(float left)
    {
        Fill(new Rect(left, 0, Screen.width - left, 58), new Color(.075f, .10f, .14f, .97f));
        float x = left + 14;
        if (Button(new Rect(x, 12, 82, 34), "Isometric", view.orthographic))
        {
            EndLook();
            ResetCamera();
        }

        x += 88;
        if (Button(new Rect(x, 12, 78, 34), "Free fly", !view.orthographic))
            SetPerspective(true);
        x += 84;
        if (Screen.width - left > 440)
        {
            if (Button(new Rect(x, 12, 64, 34), "Focus F"))
                FrameSelection();
            x += 70;
        }

        bool previous = GUI.enabled;
        GUI.enabled = !placing && undo.Count > 0;
        if (Button(new Rect(x, 12, 54, 34), "Undo"))
            History(true);
        x += 60;
        GUI.enabled = !placing && redo.Count > 0;
        if (Button(new Rect(x, 12, 54, 34), "Redo"))
            History(false);
        x += 64;
        GUI.enabled = previous;
        if (Screen.width - x > 210)
            GUI.Label(new Rect(x + 10, 21, Screen.width - x - 20, 24), looking ? "FREE CAMERA  ·  " + flySpeed.ToString("0.0") + " m/s" : "LIVE SHARED ROOM", mutedStyle);
    }

    void CycleSpacing() => spacing = spacing < .2f ? .25f : spacing < .4f ? .5f : spacing < .8f ? 1f : .1f;
    void DisposeStyles()
    {
        foreach (var texture in uiTextures)
            if (texture)
                Destroy(texture);
        uiTextures.Clear();
    }
}

