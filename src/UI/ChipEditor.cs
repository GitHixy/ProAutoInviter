using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace ProAutoInviter.UI;

/// <summary>
/// A list of words drawn as removable chips that wrap across the width, with an input under
/// them. Enter adds; commas add several at once.
/// </summary>
public static class ChipEditor
{
    private static readonly Dictionary<string, string> Inputs = new();

    /// <summary>Returns true when the list changed.</summary>
    public static bool Draw(string id, List<string> items, Vector4 accent, string hint,
        IReadOnlyDictionary<string, string>? errors = null, Func<string, string>? normalize = null)
    {
        var changed = false;
        var dl = ImGui.GetWindowDrawList();
        var left = ImGui.GetCursorScreenPos().X;
        var width = ImGui.GetContentRegionAvail().X;
        var lineH = ImGui.GetTextLineHeight() + 8f;
        var x = left;
        var y = ImGui.GetCursorScreenPos().Y;
        string? remove = null;

        if (items.Count == 0)
        {
            ImGui.TextColored(Theme.TextFaint, "Nothing yet.");
        }
        else
        {
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                var bad = errors is not null && errors.ContainsKey(item);
                var color = bad ? Theme.Bad : accent;
                var ts = ImGui.CalcTextSize(item);
                var w = ts.X + 30f;
                if (x + w > left + width && x > left)
                {
                    x = left;
                    y += lineH + 5f;
                }

                var min = new Vector2(x, y);
                var max = new Vector2(x + w, y + lineH);
                ImGui.SetCursorScreenPos(min);
                ImGui.InvisibleButton($"{id}_chip{i}", new Vector2(w, lineH));
                var hovered = ImGui.IsItemHovered();
                if (ImGui.IsItemClicked(ImGuiMouseButton.Left) && ImGui.GetMousePos().X > max.X - 20f)
                    remove = item;

                dl.AddRectFilled(min, max, Theme.U32(color, hovered ? 0.24f : 0.14f), lineH * 0.5f);
                dl.AddRect(min, max, Theme.U32(color, hovered ? 0.75f : 0.45f), lineH * 0.5f, ImDrawFlags.None, 1f);
                dl.AddText(new Vector2(min.X + 10f, min.Y + 4f), Theme.U32(Theme.Lighten(color, 0.35f)), item);

                // The little × on the right.
                var cx = max.X - 12f;
                var cy = min.Y + lineH * 0.5f;
                var xHover = hovered && ImGui.GetMousePos().X > max.X - 20f;
                var xr = 3.2f;
                var xc = Theme.U32(xHover ? Theme.Bad : Theme.Alpha(color, 0.8f));
                dl.AddLine(new Vector2(cx - xr, cy - xr), new Vector2(cx + xr, cy + xr), xc, 1.6f);
                dl.AddLine(new Vector2(cx - xr, cy + xr), new Vector2(cx + xr, cy - xr), xc, 1.6f);

                if (hovered)
                    Theme.Tooltip(bad ? $"This pattern doesn't work: {errors![item]}" : "Click the × to remove");

                x += w + 6f;
            }

            ImGui.SetCursorScreenPos(new Vector2(left, y + lineH));
            ImGui.Dummy(new Vector2(width, 4f));
        }

        if (remove is not null)
        {
            items.Remove(remove);
            changed = true;
        }

        // Input row.
        if (!Inputs.TryGetValue(id, out var text)) text = string.Empty;
        ImGui.SetNextItemWidth(Math.Max(width - 90f, 120f));
        var enter = ImGui.InputTextWithHint($"##{id}_input", hint, ref text, 200, ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.SameLine(0, 6);
        var add = Theme.GhostButton($"Add##{id}_add", new Vector2(80f, 0), accent);
        if ((enter || add) && text.Trim().Length > 0)
        {
            // Regexes may contain commas, so a /pattern/ is taken whole.
            var trimmed = text.Trim();
            var parts = trimmed.StartsWith('/') && trimmed.EndsWith('/') && trimmed.Length > 2
                ? [trimmed]
                : trimmed.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            foreach (var raw in parts)
            {
                var part = normalize is null ? raw : normalize(raw);
                if (part.Length == 0) continue;
                if (items.Any(existing => string.Equals(existing, part, StringComparison.OrdinalIgnoreCase))) continue;
                items.Add(part);
                changed = true;
            }

            text = string.Empty;
            if (enter) ImGui.SetKeyboardFocusHere(-1);
        }

        Inputs[id] = text;
        return changed;
    }
}
