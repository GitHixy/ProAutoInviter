using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using ProAutoInviter.Inviting;

namespace ProAutoInviter.UI;

/// <summary>
/// Pop-up cards for what the auto-inviter does: an invite flying out, someone joining or
/// leaving, the party filling up and a seat opening again. Drawn on the foreground layer, so
/// they never take focus or block a click.
/// </summary>
public sealed class ToastOverlay
{
    private const float Enter = 0.38f;
    private const float Exit = 0.45f;

    private readonly Plugin plugin;

    public ToastOverlay(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public static (FontAwesomeIcon Icon, Vector4 Color, string Tag) Style(ToastKind kind) => kind switch
    {
        ToastKind.Invited => (FontAwesomeIcon.PaperPlane, Theme.Crystal, "INVITE SENT"),
        ToastKind.Joined => (FontAwesomeIcon.UserPlus, Theme.Good, "JOINED"),
        ToastKind.Left => (FontAwesomeIcon.UserMinus, Theme.Bad, "LEFT"),
        ToastKind.PartyFull => (FontAwesomeIcon.Users, Theme.Gold, "PARTY FULL"),
        ToastKind.Resumed => (FontAwesomeIcon.DoorOpen, Theme.Good, "INVITING AGAIN"),
        ToastKind.Started => (FontAwesomeIcon.PowerOff, Theme.Good, "ON"),
        ToastKind.Stopped => (FontAwesomeIcon.PowerOff, Theme.TextMuted, "OFF"),
        ToastKind.Failed => (FontAwesomeIcon.ExclamationTriangle, Theme.Warn, "HEADS UP"),
        ToastKind.Declined => (FontAwesomeIcon.UserTimes, Theme.Warn, "DECLINED"),
        ToastKind.Profile => (FontAwesomeIcon.MapMarkerAlt, Theme.Gold, "PROFILE"),
        _ => (FontAwesomeIcon.InfoCircle, Theme.Crystal, "INFO"),
    };

    public void Draw()
    {
        var config = plugin.Configuration;
        var feed = plugin.Inviter.Toasts;
        feed.Expire(config.ToastSeconds);
        var watches = plugin.Inviter.OfflineWatches;
        if (!config.ShowToasts || (feed.Items.Count == 0 && watches.Count == 0)) return;

        var scale = config.StatusBarScale;
        var width = 300f * scale;
        var height = 54f * scale;
        var gap = 7f * scale;

        // Under the status bar when it's on screen, otherwise top right of the screen.
        var viewport = ImGui.GetMainViewport();
        Vector2 anchor;
        var bar = plugin.StatusBar.LastRect;
        if (bar is { } rect)
        {
            var below = rect.Max.Y + gap;
            var x = Math.Clamp(rect.Min.X, viewport.Pos.X + 8, viewport.Pos.X + viewport.Size.X - width - 8);
            var growUp = below + (height + gap) * (ToastFeed.MaxVisible + watches.Count) > viewport.Pos.Y + viewport.Size.Y;
            anchor = growUp ? new Vector2(x, rect.Min.Y - gap - height) : new Vector2(x, below);
            var direction = growUp ? -1 : 1;
            // The offline countdowns stay put nearest the bar; the pop-ups stack on after them.
            var used = DrawWatches(anchor, width, height, gap, direction, scale);
            DrawStack(anchor + new Vector2(0, direction * used), width, height, gap, direction, scale);
        }
        else
        {
            anchor = new Vector2(viewport.Pos.X + viewport.Size.X - width - 24f, viewport.Pos.Y + viewport.Size.Y * 0.16f);
            var used = DrawWatches(anchor, width, height, gap, 1, scale);
            DrawStack(anchor + new Vector2(0, used), width, height, gap, 1, scale);
        }
    }

    private void DrawStack(Vector2 anchor, float width, float height, float gap, int direction, float scale)
    {
        var dl = ImGui.GetForegroundDrawList();
        var items = plugin.Inviter.Toasts.Items;
        var lifetime = plugin.Configuration.ToastSeconds;
        var now = Theme.Time;
        var reduced = plugin.ReducedMotion;

        // Newest nearest the bar.
        var slot = 0f;
        for (var i = items.Count - 1; i >= 0; i--)
        {
            var toast = items[i];
            var age = now - toast.Born;
            var left = lifetime - age;

            var enter = Math.Clamp(age / Enter, 0f, 1f);
            var exit = Math.Clamp(left / Exit, 0f, 1f);
            var alpha = Ease(enter) * exit;
            var slide = reduced ? 0f : (1f - Ease(enter)) * 46f * scale;

            var y = anchor.Y + direction * slot * (height + gap);
            var pos = new Vector2(anchor.X + slide, y - (reduced ? 0 : (1f - exit) * 10f * scale * direction));
            DrawCard(dl, toast, pos, new Vector2(width, height), alpha, age, Math.Clamp(left / lifetime, 0f, 1f), scale, reduced);

            // A card on its way in pushes the others gently rather than all at once.
            slot += reduced ? 1f : Ease(enter) * (0.35f + 0.65f * exit);
        }
    }

    private static void DrawCard(ImDrawListPtr dl, Toast toast, Vector2 p, Vector2 size, float alpha, float age, float life, float scale, bool reduced)
    {
        if (alpha <= 0.01f) return;

        var (icon, color, tag) = Style(toast.Kind);
        var max = p + size;
        var r = 8f * scale;

        // Soft drop shadow, then the glass card.
        for (var s = 1; s <= 3; s++)
            dl.AddRectFilled(p + new Vector2(0, s * 1.5f), max + new Vector2(s, s * 2f), Theme.U32(new Vector4(0, 0, 0, 1), 0.10f * alpha), r + s);

        dl.AddRectFilled(p, max, Theme.U32(Theme.Ink, alpha), r);
        dl.AddRectFilledMultiColor(p, new Vector2(max.X, p.Y + size.Y),
            Theme.U32(color, 0.20f * alpha), Theme.U32(color, 0.02f * alpha),
            Theme.U32(color, 0.0f), Theme.U32(color, 0.08f * alpha));

        // Arrival flash: the border burns bright and settles.
        var flash = reduced ? 0f : MathF.Max(0f, 1f - age / 0.6f);
        dl.AddRect(p, max, Theme.U32(Theme.Mix(color, Theme.GoldBright, flash * 0.4f), (0.45f + flash * 0.5f) * alpha), r, ImDrawFlags.None, 1f + flash * 1.2f);
        dl.AddRectFilled(new Vector2(p.X, p.Y + 7 * scale), new Vector2(p.X + 3f * scale, max.Y - 7 * scale), Theme.U32(color, alpha), 1.5f);

        // Icon medallion.
        var c = new Vector2(p.X + 28f * scale, p.Y + size.Y * 0.5f);
        var mr = 15f * scale;
        if (!reduced)
        {
            // Joins and leaves send a ring out from the medallion; invites leave a trail.
            var burst = Math.Clamp(age / 0.8f, 0f, 1f);
            if (burst < 1f && toast.Kind is ToastKind.Joined or ToastKind.Left or ToastKind.Resumed or ToastKind.PartyFull or ToastKind.Declined or ToastKind.Profile)
                dl.AddCircle(c, mr + burst * 22f * scale, Theme.U32(color, (1f - burst) * 0.8f * alpha), 40, 2f * scale);

            if (toast.Kind == ToastKind.Invited && age < 0.9f)
            {
                var t = age / 0.9f;
                for (var k = 0; k < 4; k++)
                {
                    var tt = Math.Clamp(t - k * 0.08f, 0f, 1f);
                    var px = c.X + tt * (size.X - 60f * scale);
                    var py = c.Y - MathF.Sin(tt * MathF.PI) * 9f * scale;
                    dl.AddCircleFilled(new Vector2(px, py), (2.6f - k * 0.5f) * scale, Theme.U32(Theme.CrystalBright, (1f - tt) * 0.9f * alpha), 10);
                }
            }
        }

        dl.AddCircleFilled(c, mr + 3f * scale, Theme.U32(color, 0.12f * alpha), 32);
        dl.AddCircleFilled(c, mr, Theme.U32(Theme.Panel, alpha), 32);
        dl.AddCircle(c, mr, Theme.U32(color, 0.85f * alpha), 32, 1.4f * scale);

        var iconSize = 14f * scale;
        var glyph = icon.ToIconString();
        var font = UiBuilder.IconFont;
        var gs = Theme.Measure(font, iconSize, glyph);
        var bob = reduced || toast.Kind != ToastKind.Invited ? 0f : MathF.Sin(age * 6f) * 1.2f * scale * MathF.Max(0f, 1f - age / 2f);
        dl.AddText(font, iconSize, c - gs * 0.5f + new Vector2(0, bob), Theme.U32(Theme.Lighten(color, 0.3f), alpha), glyph);

        // Tag, title, subtitle.
        var textX = p.X + 52f * scale;
        var textW = max.X - textX - 10f * scale;
        var body = ImGui.GetFont();
        var baseSize = ImGui.GetFontSize();

        var tagSize = baseSize * 0.72f * scale;
        dl.AddText(body, tagSize, new Vector2(textX, p.Y + 6f * scale), Theme.U32(color, 0.95f * alpha), tag);

        var titleSize = baseSize * 1.0f * scale;
        var title = toast.Title;
        var titleW = Theme.Measure(body, titleSize, title).X;
        ClipText(dl, body, titleSize, new Vector2(textX, p.Y + 17f * scale), textW, title, Theme.U32(Theme.Text, alpha));
        if (!string.IsNullOrEmpty(toast.World) && titleW + 8 * scale < textW)
            ClipText(dl, body, baseSize * 0.8f * scale, new Vector2(textX + titleW + 6f * scale, p.Y + 19.5f * scale), textW - titleW - 6f * scale,
                toast.World, Theme.U32(Theme.TextFaint, alpha));

        ClipText(dl, body, baseSize * 0.82f * scale, new Vector2(textX, p.Y + 34f * scale), textW, toast.Subtitle, Theme.U32(Theme.TextMuted, alpha));

        // Remaining lifetime as a hairline along the bottom.
        var barY = max.Y - 2.5f * scale;
        dl.AddRectFilled(new Vector2(p.X + r, barY), new Vector2(p.X + r + (size.X - r * 2) * life, barY + 1.5f * scale), Theme.U32(color, 0.55f * alpha), 1f);
    }

    // ------------------------------------------------------------------
    // Offline countdowns
    // ------------------------------------------------------------------

    /// <summary>Draws the offline countdowns and returns how much room they took, in pixels.</summary>
    private float DrawWatches(Vector2 anchor, float width, float height, float gap, int direction, float scale)
    {
        var watches = plugin.Inviter.OfflineWatches;
        if (watches.Count == 0) return 0f;

        var dl = ImGui.GetForegroundDrawList();
        var now = plugin.Now;
        var reduced = plugin.ReducedMotion;
        var used = 0f;

        foreach (var w in watches)
        {
            var age = (float)(now - w.ShownAt);
            var enter = reduced ? 1f : Ease(Math.Clamp(age / Enter, 0f, 1f));
            var exit = w.End == OfflineEnd.None
                ? 1f
                : Math.Clamp((float)((AutoInviter.WatchLinger - (now - w.EndedAt)) / 0.6), 0f, 1f);
            var alpha = enter * exit;
            var slide = reduced ? 0f : (1f - enter) * 46f * scale;

            var pos = new Vector2(anchor.X + slide, anchor.Y + direction * used);
            DrawWatchCard(dl, w, pos, new Vector2(width, height), alpha, now, scale, reduced);

            // On the way out the card folds its space away, so the ones after it close the gap smoothly.
            used += (height + gap) * (reduced ? (exit > 0 ? 1f : 0f) : enter * Ease(exit));
        }

        return used;
    }

    private static void DrawWatchCard(ImDrawListPtr dl, OfflineWatch w, Vector2 p, Vector2 size, float alpha, double now, float scale, bool reduced)
    {
        if (alpha <= 0.01f) return;

        var t = (float)now;
        var remaining = Math.Max(0.0, w.RemovesAt - now);
        var frac = w.Limit <= 0 ? 0f : (float)Math.Clamp(remaining / w.Limit, 0.0, 1.0);
        var sinceEnd = (float)(now - w.EndedAt);
        var running = w.End == OfflineEnd.None;

        // Amber with plenty of time, turning red as it runs out; the last ten seconds throb.
        var urgent = running && remaining <= 10;
        var throb = urgent && !reduced ? 0.5f + 0.5f * MathF.Sin(t * 9f) : 0f;
        var (color, icon, tag, sub) = w.End switch
        {
            OfflineEnd.Removed => (Theme.Bad, FontAwesomeIcon.UserSlash, "REMOVED", $"Removed after {Clock(w.Limit)} offline"),
            OfflineEnd.BackOnline => (Theme.Good, FontAwesomeIcon.UserCheck, "BACK ONLINE", "Stays in the party"),
            OfflineEnd.Dropped => (Theme.TextMuted, FontAwesomeIcon.UserClock, "OFFLINE", "Countdown stopped"),
            _ => (Theme.Mix(Theme.Warn, Theme.Bad, Math.Clamp(1f - frac * 1.6f, 0f, 1f)), FontAwesomeIcon.UserClock, "OFFLINE",
                  remaining <= 0 ? "Removing..." : $"Offline for {Clock(now - w.Since)}"),
        };

        var max = p + size;
        var r = 8f * scale;

        for (var s = 1; s <= 3; s++)
            dl.AddRectFilled(p + new Vector2(0, s * 1.5f), max + new Vector2(s, s * 2f), Theme.U32(new Vector4(0, 0, 0, 1), 0.10f * alpha), r + s);

        dl.AddRectFilled(p, max, Theme.U32(Theme.Ink, alpha), r);
        dl.AddRectFilledMultiColor(p, max,
            Theme.U32(color, (0.20f + throb * 0.12f) * alpha), Theme.U32(color, 0.02f * alpha),
            Theme.U32(color, 0.0f), Theme.U32(color, 0.08f * alpha));

        // The moment it ends, the border flares in the closing colour.
        var flare = running || reduced ? 0f : MathF.Max(0f, 1f - sinceEnd / 0.7f);
        dl.AddRect(p, max, Theme.U32(color, (0.5f + throb * 0.35f + flare * 0.5f) * alpha), r, ImDrawFlags.None, 1f + throb * 0.8f + flare * 1.4f);
        dl.AddRectFilled(new Vector2(p.X, p.Y + 7 * scale), new Vector2(p.X + 3f * scale, max.Y - 7 * scale), Theme.U32(color, alpha), 1.5f);

        // Medallion, ringed by the time left.
        var c = new Vector2(p.X + 28f * scale, p.Y + size.Y * 0.5f);
        var mr = 15f * scale;
        if (flare > 0f)
            dl.AddCircle(c, mr + (1f - flare) * 24f * scale, Theme.U32(color, flare * 0.85f * alpha), 40, 2f * scale);

        dl.AddCircleFilled(c, mr + 3f * scale, Theme.U32(color, 0.12f * alpha), 32);
        dl.AddCircleFilled(c, mr, Theme.U32(Theme.Panel, alpha), 32);
        dl.AddCircle(c, mr, Theme.U32(color, 0.25f * alpha), 32, 1.2f * scale);
        var arc = running ? frac : w.End == OfflineEnd.BackOnline ? 1f : 0f;
        if (arc > 0.002f)
        {
            dl.PathClear();
            dl.PathArcTo(c, mr, -MathF.PI * 0.5f, -MathF.PI * 0.5f + MathF.PI * 2f * arc, 40);
            dl.PathStroke(Theme.U32(color, 0.95f * alpha), ImDrawFlags.None, 2.2f * scale);
        }

        var iconSize = 14f * scale;
        var glyph = icon.ToIconString();
        var gs = Theme.Measure(UiBuilder.IconFont, iconSize, glyph);
        dl.AddText(UiBuilder.IconFont, iconSize, c - gs * 0.5f, Theme.U32(Theme.Lighten(color, 0.3f), alpha), glyph);

        // The countdown itself, big on the right while it runs.
        var body = ImGui.GetFont();
        var baseSize = ImGui.GetFontSize();
        var right = max.X - 12f * scale;
        var countW = 0f;
        if (running)
        {
            // A small caption over the time, both right-aligned, on the same lines as the tag and the name.
            var caption = "REMOVED IN";
            var capSize = baseSize * 0.66f * scale;
            var capW = Theme.Measure(body, capSize, caption).X;
            dl.AddText(body, capSize, new Vector2(right - capW, p.Y + 6.5f * scale), Theme.U32(Theme.TextFaint, alpha), caption);

            var count = Clock(remaining);
            var countSize = baseSize * 1.05f * scale;
            var countW2 = Theme.Measure(body, countSize, count).X;
            var countColor = Theme.Mix(Theme.Text, Theme.Lighten(color, 0.2f), 0.55f + throb * 0.45f);
            dl.AddText(body, countSize, new Vector2(right - countW2, p.Y + 17f * scale), Theme.U32(countColor, alpha), count);
            countW = MathF.Max(capW, countW2) + 10f * scale;
        }

        var textX = p.X + 52f * scale;
        var textW = right - countW - textX;
        dl.AddText(body, baseSize * 0.72f * scale, new Vector2(textX, p.Y + 6f * scale), Theme.U32(color, 0.95f * alpha), tag);
        ClipText(dl, body, baseSize * scale, new Vector2(textX, p.Y + 17f * scale), textW, w.Name, Theme.U32(Theme.Text, alpha));
        ClipText(dl, body, baseSize * 0.82f * scale, new Vector2(textX, p.Y + 34f * scale), textW, sub, Theme.U32(Theme.TextMuted, alpha));

        // Time left as a line draining along the bottom.
        var barY = max.Y - 2.5f * scale;
        var line = running ? frac : w.End == OfflineEnd.BackOnline ? 1f : 0f;
        dl.AddRectFilled(new Vector2(p.X + r, barY), new Vector2(max.X - r, barY + 1.5f * scale), Theme.U32(color, 0.12f * alpha), 1f);
        if (line > 0f)
            dl.AddRectFilled(new Vector2(p.X + r, barY), new Vector2(p.X + r + (size.X - r * 2) * line, barY + 1.5f * scale), Theme.U32(color, 0.75f * alpha), 1f);
    }

    /// <summary>Seconds as m:ss.</summary>
    private static string Clock(double seconds)
    {
        var s = (int)Math.Ceiling(Math.Max(0, seconds));
        return $"{s / 60}:{s % 60:00}";
    }

    private static void ClipText(ImDrawListPtr dl, ImFontPtr font, float size, Vector2 pos, float maxWidth, string text, uint color)
    {
        if (maxWidth <= 8f || string.IsNullOrEmpty(text)) return;
        if (Theme.Measure(font, size, text).X <= maxWidth)
        {
            dl.AddText(font, size, pos, color, text);
            return;
        }

        var budget = maxWidth - Theme.Measure(font, size, "...").X;
        var length = text.Length;
        while (length > 1 && Theme.Measure(font, size, text[..length]).X > budget)
            length--;
        dl.AddText(font, size, pos, color, text[..length] + "...");
    }

    private static float Ease(float t) => 1f - MathF.Pow(1f - t, 3f);
}
