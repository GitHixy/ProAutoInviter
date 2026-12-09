using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using ProAutoInviter.Inviting;
using ProAutoInviter.Models;
using ProAutoInviter.UI;

namespace ProAutoInviter.Windows;

/// <summary>
/// The floating bar that says at a glance whether the auto-inviter is on: a power button,
/// the state, the profile and a pip for every party seat. Drag it anywhere; right-click for
/// a quick menu.
/// </summary>
public sealed class StatusBar
{
    private readonly Plugin plugin;
    private bool resetPosition;
    private int lastMembers = -1;
    private float memberChangeAt = -10f;
    private bool memberGrew;
    private readonly StatusMotion motion = new();

    /// <summary>A tour of every state, for /pai preview, so the transitions can be seen without waiting for them.</summary>
    private static readonly (InviterState State, float Seconds, string Sub)[] Tour =
    [
        (InviterState.Listening, 1.8f, "Occult Crescent"),
        (InviterState.Inviting, 1.6f, "Occult Crescent"),
        (InviterState.Loading, 2.6f, "Loading, still listening"),
        (InviterState.Listening, 1.6f, "Occult Crescent"),
        (InviterState.PartyFull, 2.2f, "The party is full"),
        (InviterState.Unavailable, 2.0f, "In a duty"),
        (InviterState.Listening, 1.8f, "Occult Crescent"),
    ];

    private double tourStart = double.NegativeInfinity;

    public void PlayTour() => tourStart = plugin.Now;

    private (InviterState State, string Sub)? TourStep()
    {
        var at = plugin.Now - tourStart;
        if (at < 0) return null;
        foreach (var step in Tour)
        {
            if (at < step.Seconds) return (step.State, step.Sub);
            at -= step.Seconds;
        }

        return null;
    }

    private InviterState ShownState => TourStep()?.State ?? plugin.Inviter.State;
    private bool ShownOn => TourStep() is not null || plugin.Inviter.Running;

    /// <summary>Where the bar was drawn this frame, so the pop-ups can sit under it.</summary>
    public (Vector2 Min, Vector2 Max)? LastRect { get; private set; }

    public StatusBar(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public void ResetPosition() => resetPosition = true;

    public static (string Label, Vector4 Color) Describe(Plugin plugin) => Describe(plugin.Inviter.State);

    public static (string Label, Vector4 Color) Describe(InviterState state)
    {
        return state switch
        {
            InviterState.Off => ("OFF", Theme.TextMuted),
            InviterState.Listening => ("LISTENING", Theme.Good),
            InviterState.Inviting => ("INVITING", Theme.CrystalBright),
            InviterState.PartyFull => ("PARTY FULL", Theme.Gold),
            InviterState.NotLeader => ("NOT LEADER", Theme.Warn),
            InviterState.Unavailable => ("PAUSED", Theme.Warn),
            InviterState.Loading => ("LOADING", Theme.Crystal),
            _ => ("-", Theme.TextMuted),
        };
    }

    public void Draw()
    {
        LastRect = null;
        var config = plugin.Configuration;
        if (config.StatusBar == StatusBarMode.Never) return;
        if (config.StatusBar == StatusBarMode.WhenActive && !ShownOn) return;
        if (Plugin.HiddenReason is not null) return;

        var scale = config.StatusBarScale;
        var compact = config.StatusBarCompact;
        var size = compact ? new Vector2(196f, 40f) * scale : new Vector2(340f, 56f) * scale;

        var viewport = ImGui.GetMainViewport();
        var defaultPos = new Vector2(viewport.Pos.X + viewport.Size.X * 0.5f - size.X * 0.5f, viewport.Pos.Y + viewport.Size.Y * 0.08f);
        ImGui.SetNextWindowPos(defaultPos, resetPosition ? ImGuiCond.Always : ImGuiCond.FirstUseEver);
        resetPosition = false;
        ImGui.SetNextWindowSize(size, ImGuiCond.Always);

        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoFocusOnAppearing
                    | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoBringToFrontOnFocus;
        if (config.StatusBarLocked) flags |= ImGuiWindowFlags.NoMove;

        using var pad = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, Vector2.Zero)
            .Push(ImGuiStyleVar.WindowBorderSize, 0f)
            .Push(ImGuiStyleVar.WindowMinSize, Vector2.One);

        if (ImGui.Begin("##ProAutoInviterStatusBar", flags))
        {
            try
            {
                var p = ImGui.GetWindowPos();
                LastRect = (p, p + size);
                if (compact) DrawCompact(p, size, scale);
                else DrawFull(p, size, scale);
                DrawContextMenu();
            }
            catch (Exception ex)
            {
                Plugin.Log.Error(ex, "Error drawing the status bar");
            }
        }
        ImGui.End();
    }

    private void DrawFull(Vector2 p, Vector2 size, float scale)
    {
        var dl = ImGui.GetWindowDrawList();
        var config = plugin.Configuration;
        var inviter = plugin.Inviter;
        var (label, _) = Describe(ShownState);
        var on = ShownOn;
        var max = p + size;
        var r = 10f * scale;
        var opacity = config.StatusBarOpacity;
        var reduced = plugin.ReducedMotion;

        var stateText = ShownState switch
        {
            InviterState.Inviting when inviter.Queue.Count > 0 => $"INVITING {inviter.Queue.Count}",
            InviterState.Loading => StatusMotion.Dots(label, reduced),
            _ => label,
        };
        var profile = config.ActiveProfile?.Name ?? "No profile";
        var sub = TourStep()?.Sub ?? (inviter.HoldReason is { } hold && on ? Capitalize(hold) : profile);
        UpdateMotion(sub, reduced);
        var color = motion.Color;

        DrawFrame(dl, p, max, r, color, on, opacity, scale, reduced);

        // Power button.
        var c = new Vector2(p.X + 29f * scale, p.Y + size.Y * 0.5f);
        PowerButton(dl, c, 17f * scale, color, on, scale, reduced);

        // Caption, state, profile.
        var font = ImGui.GetFont();
        var fs = ImGui.GetFontSize();
        var x = p.X + 56f * scale;
        dl.AddText(font, fs * 0.7f * scale, new Vector2(x, p.Y + 7f * scale), Theme.U32(Theme.TextMuted, opacity), "AUTO-INVITE");

        var stateSize = fs * 1.12f * scale;
        motion.DrawWord(dl, font, stateSize, new Vector2(x, p.Y + 17f * scale), 160f * scale, stateText, opacity, bold: true);
        motion.DrawSub(dl, new Vector2(x, p.Y + 37f * scale), 150f * scale, sub, Theme.TextFaint, opacity);

        // Party seats.
        DrawPips(dl, new Vector2(max.X - 14f * scale, p.Y + 19f * scale), scale, opacity, reduced);

        var stats = $"{inviter.Party.Members}/{config.TargetPartySize}";
        var invited = inviter.Stats.Invited;
        var right = max.X - 14f * scale;
        var statSize = fs * 0.82f * scale;
        var sw = Theme.Measure(font, statSize, stats).X;
        dl.AddText(font, statSize, new Vector2(right - sw, p.Y + 33f * scale), Theme.U32(Theme.Text, 0.85f * opacity), stats);

        if (on || invited > 0)
        {
            var inv = $"{invited} sent";
            var iw = Theme.Measure(font, statSize, inv).X;
            var ix = right - sw - 14f * scale - iw;
            dl.AddText(font, statSize, new Vector2(ix, p.Y + 33f * scale), Theme.U32(Theme.Crystal, 0.85f * opacity), inv);
            var iconSize = statSize * 0.9f;
            var glyph = FontAwesomeIcon.PaperPlane.ToIconString();
            var gw = Theme.Measure(UiBuilder.IconFont, iconSize, glyph).X;
            dl.AddText(UiBuilder.IconFont, iconSize, new Vector2(ix - gw - 5f * scale, p.Y + 34f * scale), Theme.U32(Theme.Crystal, 0.7f * opacity), glyph);
        }

        HoverTooltip(p, max);
    }

    private void DrawCompact(Vector2 p, Vector2 size, float scale)
    {
        var dl = ImGui.GetWindowDrawList();
        var config = plugin.Configuration;
        var inviter = plugin.Inviter;
        var (label, _) = Describe(ShownState);
        var max = p + size;
        var opacity = config.StatusBarOpacity;
        var reduced = plugin.ReducedMotion;
        if (ShownState == InviterState.Loading) label = StatusMotion.Dots(label, reduced);
        UpdateMotion(string.Empty, reduced);
        var color = motion.Color;

        DrawFrame(dl, p, max, size.Y * 0.5f, color, ShownOn, opacity, scale, reduced);
        PowerButton(dl, new Vector2(p.X + size.Y * 0.5f, p.Y + size.Y * 0.5f), 13f * scale, color, ShownOn, scale, reduced);

        var font = ImGui.GetFont();
        var fs = ImGui.GetFontSize() * scale;
        motion.DrawWord(dl, font, fs, new Vector2(p.X + 40f * scale, p.Y + (size.Y - fs) * 0.5f), 100f * scale, label, opacity, bold: false);

        var stats = $"{inviter.Party.Members}/{config.TargetPartySize}";
        var sw = Theme.Measure(font, fs * 0.9f, stats).X;
        dl.AddText(font, fs * 0.9f, new Vector2(max.X - sw - 16f * scale, p.Y + (size.Y - fs * 0.9f) * 0.5f), Theme.U32(Theme.Text, 0.85f * opacity), stats);

        HoverTooltip(p, max);
    }

    private void UpdateMotion(string sub, bool reduced)
    {
        var state = ShownState;
        var (label, color) = Describe(state);
        motion.Update(state, state == InviterState.Loading ? StatusMotion.Dots(label, reduced) : label, sub, color, ShownOn, reduced);
    }

    private void DrawFrame(ImDrawListPtr dl, Vector2 p, Vector2 max, float r, Vector4 color, bool on, float opacity, float scale, bool reduced)
    {
        var inviter = plugin.Inviter;
        var t = Theme.Time;
        var size = max - p;

        // An invite going out flashes the whole bar crystal for a moment.
        var sinceInvite = (float)(plugin.Now - inviter.LastInviteAt);
        var inviteFlash = reduced ? 0f : MathF.Max(0f, 1f - sinceInvite / 0.7f);

        dl.AddRectFilled(p, max, Theme.U32(Theme.Ink, opacity), r);
        dl.AddRectFilledMultiColor(p, max,
            Theme.U32(color, (0.16f + inviteFlash * 0.25f) * opacity), Theme.U32(color, 0.03f * opacity),
            Theme.U32(color, 0.0f), Theme.U32(color, 0.07f * opacity));

        var glow = on && !reduced ? 0.5f + 0.5f * MathF.Sin(t * 2.2f) : 0f;
        dl.AddRect(p, max, Theme.U32(Theme.Mix(Theme.Line, color, on ? 0.55f + glow * 0.25f : 0.15f), opacity), r, ImDrawFlags.None, 1f + inviteFlash);

        // A change of state sends a ring of the new colour out from the frame.
        if (motion.Bloom > 0f)
        {
            var b = motion.Bloom;
            var grow = (1f - b) * 7f * scale;
            dl.AddRect(p - new Vector2(grow, grow), max + new Vector2(grow, grow), Theme.U32(color, b * 0.55f * opacity), r + grow, ImDrawFlags.None, 1.6f * scale);
            dl.AddRectFilled(p, max, Theme.U32(color, b * 0.08f * opacity), r);
        }

        // Loading: a light glides back and forth along the bottom edge.
        if (motion.Loading > 0.01f && !reduced)
        {
            var a = motion.Loading;
            var swing = 0.5f - 0.5f * MathF.Cos(t * 2.4f);
            var width = (size.X - r * 2) * 0.28f;
            var lx = p.X + r + (size.X - r * 2 - width) * swing;
            var ly = max.Y - 2.2f * scale;
            dl.AddRectFilled(new Vector2(p.X + r, ly), new Vector2(max.X - r, ly + 1.4f * scale), Theme.U32(color, 0.12f * a * opacity));
            dl.AddRectFilledMultiColor(new Vector2(lx, ly), new Vector2(lx + width * 0.5f, ly + 1.4f * scale),
                Theme.U32(color, 0f), Theme.U32(color, 0.9f * a * opacity), Theme.U32(color, 0.9f * a * opacity), Theme.U32(color, 0f));
            dl.AddRectFilledMultiColor(new Vector2(lx + width * 0.5f, ly), new Vector2(lx + width, ly + 1.4f * scale),
                Theme.U32(color, 0.9f * a * opacity), Theme.U32(color, 0f), Theme.U32(color, 0f), Theme.U32(color, 0.9f * a * opacity));
        }

        if (ShownState == InviterState.PartyFull)
        {
            // Full party: a slow brass halo round the frame.
            var halo = reduced ? 0.5f : 0.5f + 0.5f * MathF.Sin(t * 3f);
            dl.AddRect(p - new Vector2(2, 2), max + new Vector2(2, 2), Theme.U32(Theme.Gold, (0.15f + halo * 0.3f) * opacity), r + 2, ImDrawFlags.None, 1.5f);
        }

        // A light that sweeps along the top edge while listening, faster while inviting. It keeps its
        // momentum: on a pause it coasts to a stop and fades, and picks up speed again after.
        if (motion.SweepAlpha > 0.01f)
        {
            var phase = motion.SweepPhase;
            var sweep = motion.SweepAlpha * opacity;
            var sx = p.X + r + (size.X - r * 2) * phase;
            var half = 42f * scale;
            var y = p.Y + 0.5f;
            dl.AddRectFilledMultiColor(new Vector2(Math.Max(sx - half, p.X + r), y), new Vector2(sx, y + 1.6f),
                Theme.U32(color, 0f), Theme.U32(color, 0.95f * sweep), Theme.U32(color, 0.95f * sweep), Theme.U32(color, 0f));
            dl.AddRectFilledMultiColor(new Vector2(sx, y), new Vector2(Math.Min(sx + half, max.X - r), y + 1.6f),
                Theme.U32(color, 0.95f * sweep), Theme.U32(color, 0f), Theme.U32(color, 0f), Theme.U32(color, 0.95f * sweep));
        }
    }

    private void PowerButton(ImDrawListPtr dl, Vector2 c, float radius, Vector4 color, bool on, float scale, bool reduced)
    {
        var t = Theme.Time;
        ImGui.SetCursorScreenPos(c - new Vector2(radius, radius));
        if (ImGui.InvisibleButton("##pai_power", new Vector2(radius * 2, radius * 2)))
            plugin.Inviter.Toggle();
        var hovered = ImGui.IsItemHovered();
        if (hovered)
            Theme.Tooltip(on ? "Stop auto-invite" : "Start auto-invite");

        if (on && !reduced)
        {
            // Breathing rings while it listens; they ebb away on a pause or a loading screen.
            var breathe = (1f - motion.Loading) * (1f - motion.Paused * 0.75f);
            for (var k = 0; k < 2 && breathe > 0.01f; k++)
            {
                var ph = (t * 0.7f + k * 0.5f) % 1f;
                dl.AddCircle(c, radius + ph * 9f * scale, Theme.U32(color, (1f - ph) * 0.45f * breathe), 32, 1.4f * scale);
            }

            // Loading: two arcs chase each other round the button.
            if (motion.Loading > 0.01f)
            {
                var a = motion.Loading;
                var ring = radius + 4.5f * scale;
                for (var k = 0; k < 2; k++)
                {
                    var start = t * 4.2f + k * MathF.PI;
                    var span = 0.9f + 0.5f * MathF.Sin(t * 2.1f);
                    dl.PathClear();
                    dl.PathArcTo(c, ring, start, start + span, 18);
                    dl.PathStroke(Theme.U32(color, 0.85f * a), ImDrawFlags.None, 1.8f * scale);
                }
            }
        }

        dl.AddCircleFilled(c, radius, Theme.U32(on ? Theme.Alpha(color, 0.9f) : Theme.Panel), 32);
        dl.AddCircle(c, radius, Theme.U32(on ? Theme.Lighten(color, 0.3f) : hovered ? Theme.Gold : Theme.Line), 32, 1.4f * scale);

        // The power glyph, drawn so it scales cleanly: an open arc and a stem.
        var gr = radius * 0.46f;
        var ink = on ? new Vector4(0.06f, 0.08f, 0.1f, 1f) : hovered ? Theme.GoldBright : Theme.TextMuted;
        dl.PathClear();
        dl.PathArcTo(c + new Vector2(0, 1f * scale), gr, -MathF.PI * 0.5f + 0.75f, MathF.PI * 1.5f - 0.75f, 24);
        dl.PathStroke(Theme.U32(ink), ImDrawFlags.None, 2.2f * scale);
        dl.AddLine(c - new Vector2(0, gr + 2.5f * scale), c - new Vector2(0, 1.5f * scale), Theme.U32(ink), 2.2f * scale);
    }

    private void DrawPips(ImDrawListPtr dl, Vector2 topRight, float scale, float opacity, bool reduced)
    {
        var inviter = plugin.Inviter;
        var config = plugin.Configuration;
        var seats = config.TargetPartySize;
        var members = Math.Min(inviter.Party.Members, seats);
        var pendingSeats = Math.Min(inviter.PendingCount, Math.Max(seats - members, 0));
        var t = Theme.Time;

        if (lastMembers >= 0 && members != lastMembers)
        {
            memberChangeAt = t;
            memberGrew = members > lastMembers;
        }
        lastMembers = members;
        var since = t - memberChangeAt;

        var step = 13f * scale;
        var pr = 4.6f * scale;
        var x0 = topRight.X - (seats - 1) * step - pr;

        for (var i = 0; i < seats; i++)
        {
            var c = new Vector2(x0 + i * step, topRight.Y);
            var filled = i < members;
            var waiting = !filled && i < members + pendingSeats;

            var rr = pr;
            var col = filled ? Theme.Gold : waiting ? Theme.Crystal : Theme.Line;

            // The seat that just changed pops: green and bigger for a join, a red echo for a leave.
            if (!reduced && since < 0.9f)
            {
                var k = 1f - since / 0.9f;
                if (memberGrew && i == members - 1)
                {
                    rr *= 1f + 0.8f * k;
                    col = Theme.Mix(Theme.Gold, Theme.Good, k);
                    dl.AddCircle(c, pr + (1f - k) * 12f * scale, Theme.U32(Theme.Good, k * opacity), 20, 1.4f * scale);
                }
                else if (!memberGrew && i == members)
                {
                    col = Theme.Mix(Theme.Line, Theme.Bad, k);
                    dl.AddCircle(c, pr + (1f - k) * 10f * scale, Theme.U32(Theme.Bad, k * opacity), 20, 1.4f * scale);
                }
            }

            if (filled)
            {
                Theme.DrawDiamond(dl, c, rr, Theme.U32(col, opacity), Theme.U32(Theme.Lighten(col, 0.3f), opacity), 1f);
            }
            else if (waiting)
            {
                var pulse = reduced ? 0.7f : 0.45f + 0.55f * (0.5f + 0.5f * MathF.Sin(t * 5f + i));
                Theme.DrawDiamond(dl, c, rr, Theme.U32(col, 0.25f * pulse * opacity), Theme.U32(col, pulse * opacity), 1.2f);
            }
            else
            {
                Theme.DrawDiamond(dl, c, rr, Theme.U32(Theme.Panel, opacity), Theme.U32(col, opacity), 1f);
            }
        }
    }

    private void HoverTooltip(Vector2 min, Vector2 max)
    {
        if (!ImGui.IsMouseHoveringRect(min, max) || ImGui.IsAnyItemHovered() || !ImGui.IsWindowHovered()) return;

        var inviter = plugin.Inviter;
        var text = inviter.Running
            ? inviter.HoldReason is { } hold
                ? $"On hold: {hold}."
                : $"Listening with \"{plugin.Configuration.ActiveProfile?.Name}\"."
            : "Auto-invite is off.";
        text += $"\nThis run: {inviter.Stats.Invited} invited, {inviter.Stats.Joined} joined, {inviter.Stats.Blocked} blocked.";
        text += "\nClick the button to start or stop. Right-click for more.";
        Theme.Tooltip(text);
    }

    private void DrawContextMenu()
    {
        if (ImGui.IsWindowHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
            ImGui.OpenPopup("##pai_bar_menu");

        using var theme = Theme.Push();
        using var popup = ImRaii.Popup("##pai_bar_menu");
        if (!popup) return;

        var config = plugin.Configuration;
        var inviter = plugin.Inviter;

        if (ImGui.MenuItem(inviter.Running ? "Stop auto-invite" : "Start auto-invite"))
            inviter.Toggle();

        ImGui.Separator();
        ImGui.TextColored(Theme.TextMuted, "Profile");
        foreach (var profile in config.Profiles)
        {
            if (ImGui.MenuItem($"{profile.Name}##p{profile.Id}", string.Empty, profile.Id == config.ActiveProfileId))
                inviter.UseProfile(profile);
        }

        ImGui.Separator();
        if (ImGui.MenuItem("Settings"))
            plugin.ConfigWindow.IsOpen = true;
        var locked = config.StatusBarLocked;
        if (ImGui.MenuItem("Lock position", string.Empty, locked))
        {
            config.StatusBarLocked = !locked;
            plugin.ConfigService.Save();
        }
        var compact = config.StatusBarCompact;
        if (ImGui.MenuItem("Compact", string.Empty, compact))
        {
            config.StatusBarCompact = !compact;
            plugin.ConfigService.Save();
        }
        if (ImGui.MenuItem("Hide the bar"))
        {
            config.StatusBar = StatusBarMode.Never;
            plugin.ConfigService.Save();
            Plugin.ChatGui.Print("Status bar hidden. Bring it back in /pai → Alerts & bar, or with /pai bar.", "ProAutoInviter");
        }
    }

    private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
