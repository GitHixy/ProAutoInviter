using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.Text;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using ProAutoInviter.Inviting;
using ProAutoInviter.Models;
using ProAutoInviter.Services;
using ProAutoInviter.UI;

namespace ProAutoInviter.Windows;

public class ConfigWindow : Window
{
    private readonly Plugin plugin;

    private int section;

    private const int ReportLineLimit = 200;
    private const float LabelWidth = 190f;
    private const float ControlWidth = 230f;

    private bool changed;
    private double saveAt = double.MaxValue;

    // Profiles view state
    private Guid editingId;
    private Guid? confirmDeleteId;
    private string tryMessage = "LFG CE, inv pls!";
    private string tryMessage2 = "LFG tower run, need 2 more";

    // Activity view state
    private int activityFilter;
    private string activitySearch = string.Empty;

    // Diagnostics view state. The filtered list is rebuilt only when the log or the filter changes.
    private int logLevelFilter;
    private string logSearch = string.Empty;
    private bool logAutoScroll = true;
    private readonly HashSet<LogEntry> selectedLogLines = [];
    private List<LogEntry> visibleLogLines = [];
    private (int Revision, int Level, string Search) logViewKey = (-1, -1, string.Empty);
    private int scrolledRevision = -1;

    private static readonly (FontAwesomeIcon Icon, string Label, string Blurb)[] Sections =
    [
        (FontAwesomeIcon.Home, "Dashboard", "Start, stop and see what's happening"),
        (FontAwesomeIcon.LayerGroup, "Profiles", "Keywords, blocked words and channels"),
        (FontAwesomeIcon.SlidersH, "Rules", "Party size, timing and who never gets invited"),
        (FontAwesomeIcon.Bell, "Alerts & bar", "Status bar, pop-ups, chat and sounds"),
        (FontAwesomeIcon.Stream, "Activity", "Every invite, join and skip, with the reason"),
        (FontAwesomeIcon.Bug, "Diagnostics", "What ProAutoInviter sees, log and bug reports"),
        (FontAwesomeIcon.InfoCircle, "About", "Version, links and support"),
    ];

    public ConfigWindow(Plugin plugin)
        : base("ProAutoInviter###ProAutoInviterConfig")
    {
        this.plugin = plugin;

        Size = new Vector2(900, 700);
        SizeConstraintMin = new Vector2(760, 540);
        SizeConstraintMax = new Vector2(1500, 1400);
        WindowFlags = ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
    }

    private ConfigurationService ConfigService => plugin.ConfigService;
    private Configuration Config => plugin.Configuration;
    private AutoInviter Inviter => plugin.Inviter;

    public void MarkChanged() => saveAt = plugin.Now + 1.0;

    /// <summary>Sliders fire every frame while dragged; save once things settle.</summary>
    public void SaveIfSettled(double now)
    {
        if (now < saveAt) return;
        saveAt = double.MaxValue;
        ConfigService.Save();
    }

    protected override void DrawContents()
    {
        try
        {
            BgAlpha = 0.95f;
            changed = false;

            Theme.WindowHeader(FontAwesomeIcon.UserPlus, "ProAutoInviter", Sections[section].Blurb, DrawHeaderActions);

            var avail = ImGui.GetContentRegionAvail();
            const float railWidth = 168f;

            DrawNavRail(new Vector2(railWidth, avail.Y));

            ImGui.SameLine(0, 12);

            using (var pane = Theme.Region("##ConfigPane", new Vector2(0, avail.Y)))
            {
                if (pane)
                {
                    switch (section)
                    {
                        case 0: DrawDashboard(); break;
                        case 1: DrawProfiles(); break;
                        case 2: DrawRules(); break;
                        case 3: DrawAlerts(); break;
                        case 4: DrawActivity(); break;
                        case 5: DrawDiagnostics(); break;
                        case 6: DrawAbout(); break;
                    }

                    ImGui.Dummy(new Vector2(0, 8));
                }
            }

            if (changed)
                MarkChanged();
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Error drawing config window");
            ImGui.TextColored(Theme.Bad, "Error drawing settings.");
        }
    }

    protected override void OnClosed()
    {
        if (saveAt != double.MaxValue)
        {
            saveAt = double.MaxValue;
            ConfigService.Save();
        }
    }

    private void DrawHeaderActions()
    {
        var width = ImGui.GetContentRegionAvail().X;
        const float buttonWidth = 150f;
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + width - buttonWidth);

        if (Inviter.Running
                ? Theme.DangerButton("Stop auto-invite", new Vector2(buttonWidth, 0))
                : Theme.PrimaryButton("Start auto-invite", new Vector2(buttonWidth, 0)))
            Inviter.Toggle();
        if (ImGui.IsItemHovered())
            Theme.Tooltip("Also /pai on, /pai off, the status bar's power button or the server bar entry.");
    }

    private void DrawNavRail(Vector2 size)
    {
        var dl = ImGui.GetWindowDrawList();
        var origin = ImGui.GetCursorScreenPos();

        dl.AddRectFilled(origin, origin + size, Theme.U32(Theme.Panel, 0.55f), Theme.Radius);
        dl.AddRect(origin, origin + size, Theme.U32(Theme.Line, 0.8f), Theme.Radius, ImDrawFlags.None, 1f);

        using var child = Theme.Region("##ConfigNav", size);
        if (!child) return;

        ImGui.Dummy(new Vector2(0, 4));

        for (var i = 0; i < Sections.Length; i++)
        {
            var (icon, label, _) = Sections[i];
            var selected = section == i;

            var p = ImGui.GetCursorScreenPos();
            var w = ImGui.GetContentRegionAvail().X - 8;
            const float h = 34f;

            ImGui.SetCursorScreenPos(new Vector2(p.X + 4, p.Y));
            if (ImGui.InvisibleButton($"##nav{i}", new Vector2(w, h)))
                section = i;

            var hovered = ImGui.IsItemHovered();
            var min = new Vector2(p.X + 4, p.Y);
            var max = new Vector2(p.X + 4 + w, p.Y + h);

            if (selected)
            {
                dl.AddRectFilled(min, max, Theme.U32(Theme.Gold, 0.13f), Theme.Radius);
                dl.AddRectFilled(min, new Vector2(min.X + 2.5f, max.Y), Theme.U32(Theme.Gold, 0.95f), 1.5f);
            }
            else if (hovered)
            {
                dl.AddRectFilled(min, max, Theme.U32(Theme.Crystal, 0.12f), Theme.Radius);
            }

            var tint = selected ? Theme.GoldBright : hovered ? Theme.Text : Theme.TextMuted;

            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                var glyph = icon.ToIconString();
                var gs = ImGui.CalcTextSize(glyph);
                dl.AddText(new Vector2(min.X + 15 - gs.X * 0.5f, min.Y + (h - gs.Y) * 0.5f), Theme.U32(tint), glyph);
            }

            var ts = ImGui.CalcTextSize(label);
            dl.AddText(new Vector2(min.X + 30, min.Y + (h - ts.Y) * 0.5f), Theme.U32(tint), label);

            // Live count on Activity, so new invites are noticed from any page.
            if (i == 4 && Inviter.Stats.Invited > 0)
            {
                var badge = Inviter.Stats.Invited.ToString();
                var bs = ImGui.CalcTextSize(badge);
                var bmax = new Vector2(max.X - 8, min.Y + (h + bs.Y) * 0.5f + 2);
                var bmin = new Vector2(bmax.X - bs.X - 12, bmax.Y - bs.Y - 4);
                dl.AddRectFilled(bmin, bmax, Theme.U32(Theme.Crystal, 0.25f), 8f);
                dl.AddText(new Vector2(bmin.X + 6, bmin.Y + 2), Theme.U32(Theme.CrystalBright), badge);
            }

            ImGui.Dummy(new Vector2(0, 2));
        }

        // Status pill at the bottom of the rail.
        var (statusText, statusColor) = StatusBar.Describe(plugin);
        var pillY = origin.Y + size.Y - 34f;
        var pillMin = new Vector2(origin.X + 8, pillY);
        var pillMax = new Vector2(origin.X + size.X - 8, pillY + 24f);
        var pulse = Inviter.Running && !plugin.ReducedMotion ? 0.5f + 0.5f * MathF.Sin(Theme.Time * 3f) : 1f;
        dl.AddRectFilled(pillMin, pillMax, Theme.U32(statusColor, 0.12f), 12f);
        dl.AddCircleFilled(new Vector2(pillMin.X + 12, pillMin.Y + 12), 4f, Theme.U32(statusColor, 0.5f + 0.5f * pulse), 12);
        dl.AddText(new Vector2(pillMin.X + 22, pillMin.Y + (24f - ImGui.GetTextLineHeight()) * 0.5f), Theme.U32(statusColor), statusText);
    }

    // ------------------------------------------------------------------
    // Dashboard
    // ------------------------------------------------------------------

    private void DrawDashboard()
    {
        DrawHero();

        ImGui.Dummy(new Vector2(0, 8));
        var stats = Inviter.Stats;
        var width = (ImGui.GetContentRegionAvail().X - 24f) / 4f;
        Theme.StatCard(FontAwesomeIcon.PaperPlane, "Invites sent", stats.Invited.ToString(), Theme.Crystal, width,
            $"{stats.Matched} messages matched this run, {stats.Failed} invites refused by the game.");
        ImGui.SameLine(0, 8);
        Theme.StatCard(FontAwesomeIcon.UserPlus, "Joined", stats.Joined.ToString(), Theme.Good, width,
            stats.Declined > 0 ? $"Players who accepted an invite this run. {stats.Declined} declined." : "Players who accepted an invite this run.");
        ImGui.SameLine(0, 8);
        Theme.StatCard(FontAwesomeIcon.Ban, "Blocked", stats.Blocked.ToString(), Theme.Bad, width,
            $"Messages that matched a keyword but also a blocked word. {stats.Skipped} more were skipped for other reasons.");
        ImGui.SameLine(0, 8);
        Theme.StatCard(FontAwesomeIcon.Users, "Party", $"{Inviter.Party.Members}/{Config.TargetPartySize}", Theme.Gold, width,
            Inviter.PendingCount > 0 ? $"{Inviter.PendingCount} invites waiting for an answer." : null);

        if (Inviter.Queue.Count > 0)
        {
            ImGui.Dummy(new Vector2(0, 8));
            Theme.SectionHeader("About to invite", FontAwesomeIcon.HourglassHalf);
            foreach (var c in Inviter.Queue.OrderBy(c => c.DueAt))
            {
                var wait = Math.Max(0, c.DueAt - plugin.Now);
                ImGui.AlignTextToFramePadding();
                Theme.Spinner(7f, 2f, Theme.Crystal);
                ImGui.SameLine(0, 8);
                ImGui.TextColored(Theme.Text, c.Name);
                ImGui.SameLine(0, 6);
                ImGui.TextColored(Theme.TextFaint, c.WorldName);
                ImGui.SameLine(0, 10);
                ImGui.TextColored(Theme.TextMuted, wait > 0 ? $"in {wait:0.0}s" : "next");
                ImGui.SameLine(0, 10);
                ImGui.TextColored(Theme.Gold, $"\"{c.Keyword}\"");
            }
        }

        ImGui.Dummy(new Vector2(0, 8));
        Theme.SectionHeader("Recent activity", FontAwesomeIcon.Stream);
        var recent = Inviter.Feed.Latest(12).ToList();
        if (recent.Count == 0)
        {
            Theme.EmptyState(FontAwesomeIcon.CommentDots, "Nothing yet",
                Inviter.Running ? "Listening. Matches will show up here." : "Press Start auto-invite to begin listening.");
            return;
        }

        foreach (var entry in recent)
            ActivityRow(entry);

        ImGui.Dummy(new Vector2(0, 4));
        if (Theme.GhostButton("See all activity", new Vector2(150, 0)))
            section = 4;
    }

    private void DrawHero()
    {
        var dl = ImGui.GetWindowDrawList();
        var p = ImGui.GetCursorScreenPos();
        var w = ImGui.GetContentRegionAvail().X;
        const float h = 118f;
        var max = new Vector2(p.X + w, p.Y + h);
        var (label, color) = StatusBar.Describe(plugin);
        var on = Inviter.Running;
        var t = Theme.Time;
        var reduced = plugin.ReducedMotion;

        dl.AddRectFilled(p, max, Theme.U32(Theme.Surface, 0.9f), Theme.RadiusLarge);
        dl.AddRectFilledMultiColor(p, max,
            Theme.U32(color, 0.22f), Theme.U32(color, 0.04f),
            Theme.U32(color, 0.0f), Theme.U32(color, 0.10f));
        dl.AddRect(p, max, Theme.U32(Theme.Mix(Theme.Line, color, on ? 0.6f : 0.2f)), Theme.RadiusLarge, ImDrawFlags.None, 1.2f);

        // The big power button.
        var c = new Vector2(p.X + 62f, p.Y + h * 0.5f);
        const float radius = 36f;
        ImGui.SetCursorScreenPos(c - new Vector2(radius, radius));
        if (ImGui.InvisibleButton("##hero_power", new Vector2(radius * 2, radius * 2)))
            Inviter.Toggle();
        var hovered = ImGui.IsItemHovered();

        if (on && !reduced)
        {
            for (var k = 0; k < 3; k++)
            {
                var ph = (t * 0.55f + k / 3f) % 1f;
                dl.AddCircle(c, radius + ph * 22f, Theme.U32(color, (1f - ph) * 0.4f), 48, 1.6f);
            }
        }

        dl.AddCircleFilled(c, radius + 5f, Theme.U32(color, hovered ? 0.22f : 0.12f), 48);
        dl.AddCircleFilled(c, radius, Theme.U32(on ? Theme.Alpha(color, 0.92f) : Theme.Panel), 48);
        dl.AddCircle(c, radius, Theme.U32(on ? Theme.Lighten(color, 0.3f) : hovered ? Theme.Gold : Theme.Line), 48, 2f);

        var gr = radius * 0.45f;
        var ink = on ? new Vector4(0.06f, 0.08f, 0.1f, 1f) : hovered ? Theme.GoldBright : Theme.TextMuted;
        dl.PathClear();
        dl.PathArcTo(c + new Vector2(0, 2f), gr, -MathF.PI * 0.5f + 0.75f, MathF.PI * 1.5f - 0.75f, 32);
        dl.PathStroke(Theme.U32(ink), ImDrawFlags.None, 3.4f);
        dl.AddLine(c - new Vector2(0, gr + 4f), c - new Vector2(0, 2f), Theme.U32(ink), 3.4f);

        if (hovered)
            Theme.Tooltip(on ? "Stop auto-invite" : "Start auto-invite");

        // State and profile.
        var x = p.X + 124f;
        ImGui.SetCursorScreenPos(new Vector2(x, p.Y + 14f));
        using (new Theme.FontScale(0.85f))
            ImGui.TextColored(Theme.TextMuted, "AUTO-INVITE");
        ImGui.SetCursorScreenPos(new Vector2(x, p.Y + 30f));
        using (new Theme.FontScale(1.55f))
            ImGui.TextColored(color, label);

        ImGui.SetCursorScreenPos(new Vector2(x, p.Y + 60f));
        var subtitle = on
            ? Inviter.HoldReason is { } hold ? $"On hold: {hold}." : Inviter.Stats.StartedAt is { } started ? $"Listening since {started:HH:mm}." : "Listening."
            : Inviter.CannotStartReason() ?? "Ready when you are.";
        ImGui.TextColored(Theme.TextMuted, subtitle);

        ImGui.SetCursorScreenPos(new Vector2(x, p.Y + 82f));
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.TextFaint, Config.ActiveProfileIds.Count == 1 ? "Profile" : "Profiles");
        ImGui.SameLine(0, 8);
        ProfileCombo("##hero_profile", 240f);

        ImGui.SameLine(0, 8);
        if (Theme.IconButton("##hero_edit", FontAwesomeIcon.Pen, Config.ActiveProfileIds.Count == 1 ? "Edit this profile" : "Edit your profiles", Theme.Gold, size: ImGui.GetFrameHeight()))
        {
            editingId = Config.ActiveProfileId;
            section = 1;
        }

        // Channels of the profiles in use, as small tags on the right.
        var inUse = Config.ActiveProfiles.ToList();
        if (inUse.Count > 0)
        {
            var tags = ChatChannels.All.Where(ch => inUse.Any(u => u.Channels.Contains(ch.Type))).Select(ch => ch.Short).ToList();
            var tx = max.X - 14f;
            var ty = p.Y + 14f;
            for (var i = tags.Count - 1; i >= 0; i--)
            {
                var ts = ImGui.CalcTextSize(tags[i]);
                var tmin = new Vector2(tx - ts.X - 12, ty);
                dl.AddRectFilled(tmin, new Vector2(tx, ty + ts.Y + 4), Theme.U32(Theme.Crystal, 0.14f), 4f);
                dl.AddText(new Vector2(tmin.X + 6, ty + 2), Theme.U32(Theme.CrystalBright, 0.9f), tags[i]);
                tx = tmin.X - 4;
            }

            var kw = $"{inUse.Sum(u => u.Keywords.Count)} keywords · {inUse.Sum(u => u.BlockedWords.Count)} blocked";
            var ks = ImGui.CalcTextSize(kw);
            dl.AddText(new Vector2(max.X - 14f - ks.X, p.Y + 40f), Theme.U32(Theme.TextFaint), kw);
        }

        ImGui.SetCursorScreenPos(new Vector2(p.X, max.Y));
        ImGui.Dummy(new Vector2(w, 0));
    }

    private void ProfileCombo(string id, float width)
    {
        ImGui.SetNextItemWidth(width);
        using var combo = ImRaii.Combo(id, Config.ActiveSummary);
        if (combo)
            ProfilePicker.Draw(plugin);
    }

    // ------------------------------------------------------------------
    // Activity rows
    // ------------------------------------------------------------------

    public static (string Tag, Vector4 Color, FontAwesomeIcon Icon) KindStyle(ActivityKind kind) => kind switch
    {
        ActivityKind.Invited => ("INVITED", Theme.Crystal, FontAwesomeIcon.PaperPlane),
        ActivityKind.Queued => ("QUEUED", Theme.TextMuted, FontAwesomeIcon.HourglassHalf),
        ActivityKind.Joined => ("JOINED", Theme.Good, FontAwesomeIcon.UserPlus),
        ActivityKind.Left => ("LEFT", Theme.Bad, FontAwesomeIcon.UserMinus),
        ActivityKind.Declined => ("DECLINED", Theme.Warn, FontAwesomeIcon.UserTimes),
        ActivityKind.Blocked => ("BLOCKED", Theme.Bad, FontAwesomeIcon.Ban),
        ActivityKind.Skipped => ("SKIPPED", Theme.Warn, FontAwesomeIcon.Forward),
        ActivityKind.Failed => ("FAILED", Theme.Bad, FontAwesomeIcon.ExclamationTriangle),
        _ => ("INFO", Theme.Gold, FontAwesomeIcon.InfoCircle),
    };

    private static void ActivityRow(ActivityEntry entry)
    {
        var dl = ImGui.GetWindowDrawList();
        var p = ImGui.GetCursorScreenPos();
        var w = ImGui.GetContentRegionAvail().X;
        var lineH = ImGui.GetTextLineHeight();
        var hasMessage = entry.Message.Length > 0;
        var h = hasMessage ? lineH * 2 + 12f : lineH + 10f;
        var (tag, color, icon) = KindStyle(entry.Kind);

        ImGui.Dummy(new Vector2(w, h));
        var hovered = ImGui.IsItemHovered();
        var max = new Vector2(p.X + w, p.Y + h);
        dl.AddRectFilled(p, max, Theme.U32(hovered ? Theme.SurfaceHover : Theme.Surface, hovered ? 0.7f : 0.45f), Theme.Radius);
        dl.AddRectFilled(new Vector2(p.X, p.Y + 4), new Vector2(p.X + 2.5f, max.Y - 4), Theme.U32(color, 0.9f), 1.5f);

        var y = p.Y + 5f;
        dl.AddText(new Vector2(p.X + 10, y), Theme.U32(Theme.TextFaint), entry.Time.ToString("HH:mm:ss"));

        var tagX = p.X + 78f;
        var ts = ImGui.CalcTextSize(tag);
        dl.AddRectFilled(new Vector2(tagX, y - 1), new Vector2(tagX + 76f, y + ts.Y + 1), Theme.U32(color, 0.15f), 3f);
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            var glyph = icon.ToIconString();
            dl.AddText(new Vector2(tagX + 5, y), Theme.U32(color), glyph);
        }
        dl.AddText(new Vector2(tagX + 22, y), Theme.U32(color), tag);

        var x = tagX + 86f;
        if (entry.Player.Length > 0)
        {
            dl.AddText(new Vector2(x, y), Theme.U32(Theme.Text), entry.Player);
            x += ImGui.CalcTextSize(entry.Player).X + 6;
            if (entry.World.Length > 0)
            {
                dl.AddText(new Vector2(x, y), Theme.U32(Theme.TextFaint), entry.World);
                x += ImGui.CalcTextSize(entry.World).X + 10;
            }
        }

        Theme.ClipText(dl, new Vector2(x, y), max.X - x - 50, entry.Detail, Theme.U32(Theme.TextMuted));

        if (entry.Channel != XivChatType.None && ChatChannels.IsKnown(entry.Channel))
        {
            var ch = ChatChannels.Short(entry.Channel);
            var cs = ImGui.CalcTextSize(ch);
            dl.AddText(new Vector2(max.X - cs.X - 10, y), Theme.U32(Theme.CrystalDim), ch);
        }

        if (hasMessage)
            Theme.ClipText(dl, new Vector2(tagX + 86f, y + lineH + 3), max.X - tagX - 100, $"“{entry.Message}”", Theme.U32(Theme.TextFaint));

        if (hovered && hasMessage)
            Theme.Tooltip($"{entry.Player} ({entry.World}) in {ChatChannels.Label(entry.Channel)}:\n{entry.Message}");

        ImGui.Dummy(new Vector2(0, 1));
    }

    // ------------------------------------------------------------------
    // Profiles
    // ------------------------------------------------------------------

    private void DrawProfiles()
    {
        if (Config.Profiles.All(p => p.Id != editingId))
            editingId = (Config.ActiveProfiles.FirstOrDefault() ?? Config.Profiles[0]).Id;

        var avail = ImGui.GetContentRegionAvail();
        const float listWidth = 210f;

        using (var list = Theme.Region("##ProfileList", new Vector2(listWidth, avail.Y)))
        {
            if (list) DrawProfileList();
        }

        ImGui.SameLine(0, 12);

        using var editor = Theme.Region("##ProfileEditor", new Vector2(0, avail.Y));
        if (!editor) return;

        var profile = Config.Profiles.FirstOrDefault(p => p.Id == editingId);
        if (profile is not null)
            DrawProfileEditor(profile);
    }

    private void DrawProfileList()
    {
        Theme.SectionHeader("Profiles", FontAwesomeIcon.LayerGroup);

        var dl = ImGui.GetWindowDrawList();
        foreach (var profile in Config.Profiles.ToList())
        {
            var p = ImGui.GetCursorScreenPos();
            var w = ImGui.GetContentRegionAvail().X;
            const float h = 48f;
            var selected = profile.Id == editingId;
            var active = Config.IsActive(profile.Id);

            // The box in the corner adds the profile to the ones in use; the rest of the row opens it.
            const float box = 16f;
            var boxMin = new Vector2(p.X + w - box - 9, p.Y + 7);
            var boxMax = boxMin + new Vector2(box, box);
            var clicked = ImGui.InvisibleButton($"##prof{profile.Id}", new Vector2(w, h));
            var hovered = ImGui.IsItemHovered();
            var overBox = hovered && ImGui.IsMouseHoveringRect(boxMin - new Vector2(4, 4), boxMax + new Vector2(4, 4));
            if (clicked && overBox)
                Inviter.SetInUse(profile, !active);
            else if (clicked)
                editingId = profile.Id;
            if (hovered && !overBox && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                Inviter.UseProfile(profile);

            var max = new Vector2(p.X + w, p.Y + h);
            dl.AddRectFilled(p, max, Theme.U32(selected ? Theme.SurfaceActive : hovered ? Theme.SurfaceHover : Theme.Surface, selected ? 0.9f : 0.6f), Theme.Radius);
            dl.AddRect(p, max, Theme.U32(selected ? Theme.Alpha(Theme.Gold, 0.6f) : Theme.Line), Theme.Radius, ImDrawFlags.None, 1f);
            if (active)
                dl.AddRectFilled(new Vector2(p.X, p.Y + 6), new Vector2(p.X + 2.5f, max.Y - 6), Theme.U32(Theme.Good), 1.5f);

            var boxColor = overBox ? Theme.Lighten(Theme.Good, 0.2f) : active ? Theme.Good : Theme.TextFaint;
            dl.AddRectFilled(boxMin, boxMax, Theme.U32(boxColor, active ? 0.25f : 0.08f), 4f);
            dl.AddRect(boxMin, boxMax, Theme.U32(boxColor, 0.9f), 4f, ImDrawFlags.None, 1f);
            if (active)
            {
                var tick = Theme.U32(boxColor);
                dl.AddLine(boxMin + new Vector2(4f, 8.2f), boxMin + new Vector2(7f, 11.2f), tick, 1.8f);
                dl.AddLine(boxMin + new Vector2(7f, 11.2f), boxMin + new Vector2(12f, 5f), tick, 1.8f);
            }

            // In use but unable to invite anyone: the others carry on, so say it here.
            var broken = active && AutoInviter.ProblemWith(profile) is not null;
            Theme.ClipText(dl, new Vector2(p.X + 10, p.Y + 6), w - 20 - box - 8, profile.Name, Theme.U32(selected ? Theme.GoldBright : Theme.Text));
            var sub = broken ? profile.Keywords.Count == 0 ? "No keywords" : "No channels" : active ? "In use" : $"{profile.Keywords.Count} keywords";
            if (profile.Zones.Count > 0)
                sub += Config.ZoneProfiles ? $" · {profile.Zones.Count} zone{(profile.Zones.Count == 1 ? "" : "s")}" : " · zones off";
            dl.AddText(new Vector2(p.X + 10, p.Y + 26), Theme.U32(broken ? Theme.Warn : active ? Theme.Good : Theme.TextFaint), sub);
            var channels = string.Join(" ", ChatChannels.All.Where(c => profile.Channels.Contains(c.Type)).Select(c => c.Short).Take(5));
            var cs = ImGui.CalcTextSize(channels);
            dl.AddText(new Vector2(max.X - cs.X - 10, p.Y + 26), Theme.U32(Theme.CrystalDim), channels);

            if (hovered)
                Theme.Tooltip(!overBox ? "Click to edit, double-click to use only this one."
                    : active ? "Stop using it."
                    : "Use it, together with any others ticked.");

            ImGui.Dummy(new Vector2(0, 2));
        }

        ImGui.Dummy(new Vector2(0, 6));
        if (Theme.GhostButton("+ New profile", new Vector2(-1, 30), Theme.Gold))
            ImGui.OpenPopup("##new_profile");

        using (var theme = Theme.Push())
        using (var popup = ImRaii.Popup("##new_profile"))
        {
            if (popup)
            {
                ImGui.TextColored(Theme.TextMuted, "Start from");
                ImGui.Separator();
                foreach (var (label, blurb, make) in ProfileTemplates.All)
                {
                    if (ImGui.Selectable($"{label}##tpl{label}", false, ImGuiSelectableFlags.None, new Vector2(320, 0)))
                    {
                        var created = make();
                        created.Name = UniqueName(created.Name);
                        Config.Profiles.Add(created);
                        editingId = created.Id;
                        ConfigService.Save();
                    }

                    ImGui.SameLine(130);
                    ImGui.TextColored(Theme.TextFaint, blurb);
                }
            }
        }
    }

    private string UniqueName(string name)
    {
        if (Config.Profiles.All(p => !string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))) return name;
        for (var i = 2; ; i++)
        {
            var candidate = $"{name} {i}";
            if (Config.Profiles.All(p => !string.Equals(p.Name, candidate, StringComparison.OrdinalIgnoreCase))) return candidate;
        }
    }

    private void DrawProfileEditor(InviteProfile profile)
    {
        var active = Config.IsActive(profile.Id);
        var matcher = Inviter.MatcherFor(profile);

        // Name and actions.
        var name = profile.Name;
        ImGui.SetNextItemWidth(Math.Min(ImGui.GetContentRegionAvail().X - 200, 320));
        if (ImGui.InputText("##profile_name", ref name, 60))
        {
            profile.Name = name;
            changed = true;
        }

        ImGui.SameLine(0, 8);
        if (Theme.IconButton("##dup", FontAwesomeIcon.Copy, "Duplicate", size: ImGui.GetFrameHeight()))
        {
            var copy = profile.Clone(UniqueName(profile.Name + " copy"));
            Config.Profiles.Add(copy);
            editingId = copy.Id;
            ConfigService.Save();
        }

        ImGui.SameLine(0, 6);
        if (Config.Profiles.Count > 1)
        {
            if (confirmDeleteId == profile.Id)
            {
                if (Theme.DangerButton("Delete it", new Vector2(90, 0)))
                {
                    Inviter.DeleteProfile(profile);
                    editingId = Config.ActiveProfileId;
                    confirmDeleteId = null;
                    return;
                }
                ImGui.SameLine(0, 4);
                if (Theme.GhostButton("Keep", new Vector2(60, 0)))
                    confirmDeleteId = null;
            }
            else if (Theme.IconButton("##del", FontAwesomeIcon.Trash, "Delete this profile", Theme.Bad, size: ImGui.GetFrameHeight()))
            {
                confirmDeleteId = profile.Id;
            }
        }

        DrawProfileUse(profile, active);

        // Keywords.
        ImGui.Dummy(new Vector2(0, 6));
        Theme.SectionHeader("Keywords", FontAwesomeIcon.Key);
        Wrapped(profile.MatchAll
            ? "A message has to contain every one of these to count as a party request."
            : "A message containing any of these counts as a party request.");
        ImGui.Dummy(new Vector2(0, 2));
        if (ChipEditor.Draw("kw", profile.Keywords, Theme.Gold, "Add keywords: lfg, inv pls, lf ce...", matcher.Errors))
            changed = true;

        // Blocked words.
        ImGui.Dummy(new Vector2(0, 8));
        Theme.SectionHeader("Blocked words", FontAwesomeIcon.Ban);
        Wrapped("This profile never acts on a message containing any of these, even when a keyword matched. "
                + "Add \"tower\" and \"LFG tower\" stays out while \"LFG CE\" gets in.");
        ImGui.Dummy(new Vector2(0, 2));
        if (ChipEditor.Draw("bw", profile.BlockedWords, Theme.Bad, "Add blocked words: tower, wts, carry...", matcher.Errors))
            changed = true;

        // Channels.
        ImGui.Dummy(new Vector2(0, 8));
        Theme.SectionHeader("Channels", FontAwesomeIcon.Comments);
        DrawChannelPicker(profile);

        // Zones.
        ImGui.Dummy(new Vector2(0, 8));
        Theme.SectionHeader("Zones", FontAwesomeIcon.MapMarkerAlt);
        DrawProfileZones(profile);

        // Matching options.
        ImGui.Dummy(new Vector2(0, 8));
        Theme.SectionHeader("Matching", FontAwesomeIcon.Filter);
        ToggleRow("Whole words only", profile.WholeWords, v => profile.WholeWords = v,
            "On: \"lfg\" finds \"LFG!\" and \"lfg?\" but not \"lfgroup\". Off: it's found inside other words too.");
        ToggleRow("Every keyword must appear", profile.MatchAll, v => profile.MatchAll = v,
            "Off: any keyword is enough. On: all of them have to be in the message, e.g. \"lf\" and \"ce\".");
        ToggleRow("Match case", profile.CaseSensitive, v => profile.CaseSensitive = v,
            "Off: LFG, lfg and Lfg are all the same.");
        Row("Ignore long messages");
        var maxLen = profile.MaxMessageLength;
        if (Theme.SliderInt("##maxlen", ref maxLen, 0, 300, ControlWidth))
        {
            profile.MaxMessageLength = maxLen;
            changed = true;
        }
        HelpAfter("Messages longer than this many characters are skipped: long ones are usually ads or event posts. 0 means no limit.");
        if (profile.MaxMessageLength == 0)
        {
            ImGui.SameLine(0, 8);
            ImGui.TextColored(Theme.TextFaint, "no limit");
        }

        ImGui.Dummy(new Vector2(0, 6));
        Theme.Callout(FontAwesomeIcon.Lightbulb, "Writing keywords",
            "Spaces match any run of spaces: \"lf party\" finds \"LF  party\".\n"
            + "* is a wildcard inside a word: \"inv*\" finds inv, invite and invites.\n"
            + "Wrap a pattern in slashes for a regular expression: /lf\\d?m/ finds lfm, lf1m, lf2m...\n"
            + "The game's auto-translate brackets are ignored, so {Looking for Party} counts.",
            Theme.Crystal);

        // Try a message.
        ImGui.Dummy(new Vector2(0, 8));
        Theme.SectionHeader("Try a message", FontAwesomeIcon.Vial);
        if (Config.ActiveProfileIds.Any(id => id != profile.Id))
        {
            Wrapped("This tests \"" + profile.Name + "\" only. The other profiles in use follow their own rules.");
            ImGui.Dummy(new Vector2(0, 2));
        }
        TryRow("##try1", ref tryMessage, matcher);
        TryRow("##try2", ref tryMessage2, matcher);
    }

    /// <summary>Whether the profile is in use, alone or with others, and the buttons to change that.</summary>
    private void DrawProfileUse(InviteProfile profile, bool active)
    {
        ImGui.Dummy(new Vector2(0, 2));
        var count = Config.ActiveProfileIds.Count;
        if (!active)
        {
            if (Theme.PrimaryButton(count == 0 ? "Use this profile" : "Use only this", new Vector2(140, 0)))
                Inviter.UseProfile(profile);
            if (count == 0) return;
            ImGui.SameLine(0, 8);
            if (Theme.GhostButton("Add to those in use", new Vector2(160, 0), Theme.Good))
                Inviter.SetInUse(profile, true);
            return;
        }

        Theme.Badge(count == 1 ? "IN USE" : $"IN USE WITH {count - 1} MORE", Theme.Good);
        if (count > 1)
        {
            ImGui.SameLine(0, 8);
            if (Theme.GhostButton("Use only this", new Vector2(110, 0), Theme.Gold))
                Inviter.UseProfile(profile);
        }

        ImGui.SameLine(0, 8);
        if (Theme.GhostButton("Stop using", new Vector2(90, 0), Theme.TextMuted))
            Inviter.SetInUse(profile, false);

        if (count > 1)
        {
            Wrapped("Each profile in use follows its own keywords, blocked words and channels. One of them matching is enough for an invite.");
        }
    }

    private void DrawChannelPicker(InviteProfile profile)
    {
        foreach (var group in ChatChannels.Groups)
        {
            var channels = ChatChannels.All.Where(c => c.Group == group).ToList();
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Theme.TextMuted, group);
            ImGui.SameLine(LabelWidth - 20);

            var all = channels.All(c => profile.Channels.Contains(c.Type));
            using (ImRaii.PushId(group))
            {
                if (Theme.GhostButton(all ? "None" : "All", new Vector2(50, 0), Theme.TextMuted))
                {
                    foreach (var c in channels)
                        if (all) profile.Channels.Remove(c.Type);
                        else profile.Channels.Add(c.Type);
                    changed = true;
                }
            }

            ImGui.SameLine(0, 8);
            var left = ImGui.GetCursorPosX();
            var right = ImGui.GetContentRegionMax().X;
            foreach (var c in channels)
            {
                var on = profile.Channels.Contains(c.Type);
                var w = ImGui.CalcTextSize(c.Label).X + 22f;
                if (ImGui.GetCursorPosX() + w > right && ImGui.GetCursorPosX() > left)
                {
                    ImGui.NewLine();
                    ImGui.SetCursorPosX(left);
                }

                if (ChannelChip(c, on, w))
                {
                    if (on) profile.Channels.Remove(c.Type);
                    else profile.Channels.Add(c.Type);
                    changed = true;
                }
                ImGui.SameLine(0, 5);
            }

            ImGui.NewLine();
            ImGui.Dummy(new Vector2(0, 2));
        }
    }

    private static bool ChannelChip(ChatChannel channel, bool on, float width)
    {
        var dl = ImGui.GetWindowDrawList();
        var p = ImGui.GetCursorScreenPos();
        var h = ImGui.GetFrameHeight();
        var clicked = ImGui.InvisibleButton($"##ch{(int)channel.Type}", new Vector2(width, h));
        var hovered = ImGui.IsItemHovered();
        var max = new Vector2(p.X + width, p.Y + h);
        var color = on ? Theme.Crystal : Theme.TextMuted;

        dl.AddRectFilled(p, max, Theme.U32(color, on ? hovered ? 0.32f : 0.22f : hovered ? 0.12f : 0.05f), h * 0.5f);
        dl.AddRect(p, max, Theme.U32(color, on ? 0.7f : 0.3f), h * 0.5f, ImDrawFlags.None, 1f);
        var ts = ImGui.CalcTextSize(channel.Label);
        dl.AddText(new Vector2(p.X + (width - ts.X) * 0.5f, p.Y + (h - ts.Y) * 0.5f), Theme.U32(on ? Theme.CrystalBright : Theme.TextMuted), channel.Label);
        return clicked;
    }

    private static void TryRow(string id, ref string message, KeywordMatcher matcher)
    {
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X);
        ImGui.InputTextWithHint(id, "Type a chat message to test it", ref message, 300);

        if (message.Length == 0) return;
        var result = matcher.Evaluate(message);
        var (icon, text, color) = result switch
        {
            { Matched: false, Reason: { } why } => (FontAwesomeIcon.Minus, $"Nothing would happen: {why}.", Theme.TextMuted),
            { Matched: false } => (FontAwesomeIcon.Minus, "No keyword in it: ignored.", Theme.TextMuted),
            { BlockedBy: { } word } => (FontAwesomeIcon.Ban, $"Blocked by \"{word}\", even though \"{result.Keyword}\" matched.", Theme.Bad),
            { Reason: { } reason } => (FontAwesomeIcon.Forward, $"Matched \"{result.Keyword}\" but skipped: {reason}.", Theme.Warn),
            _ => (FontAwesomeIcon.Check, $"Would invite: matched \"{result.Keyword}\".", Theme.Good),
        };

        // The message again, with what matched lit up.
        var spans = matcher.Spans(message);
        var normalized = KeywordMatcher.Normalize(message);
        ImGui.Dummy(new Vector2(0, 1));
        var dl = ImGui.GetWindowDrawList();
        var p = ImGui.GetCursorScreenPos();
        var w = ImGui.GetContentRegionAvail().X;
        var lineH = ImGui.GetTextLineHeight();
        var boxH = lineH * 2 + 18f;
        dl.AddRectFilled(p, p + new Vector2(w, boxH), Theme.U32(color, 0.07f), Theme.Radius);
        dl.AddRect(p, p + new Vector2(w, boxH), Theme.U32(color, 0.3f), Theme.Radius, ImDrawFlags.None, 1f);

        var x = p.X + 10f;
        var y = p.Y + 6f;
        var limit = p.X + w - 10f;
        for (var i = 0; i < normalized.Length && x < limit; i++)
        {
            var ch = normalized[i].ToString();
            var cw = ImGui.CalcTextSize(ch).X;
            var hit = spans.Where(s => i >= s.Start && i < s.Start + s.Length).Select(s => (bool?)s.Blocked).FirstOrDefault();
            if (hit is not null)
            {
                var hc = hit.Value ? Theme.Bad : Theme.Good;
                dl.AddRectFilled(new Vector2(x, y - 1), new Vector2(x + cw, y + lineH + 1), Theme.U32(hc, 0.28f));
                dl.AddText(new Vector2(x, y), Theme.U32(Theme.Lighten(hc, 0.4f)), ch);
            }
            else
            {
                dl.AddText(new Vector2(x, y), Theme.U32(Theme.Text, 0.85f), ch);
            }
            x += cw;
        }

        using (ImRaii.PushFont(UiBuilder.IconFont))
            dl.AddText(new Vector2(p.X + 10f, y + lineH + 4), Theme.U32(color), icon.ToIconString());
        dl.AddText(new Vector2(p.X + 30f, y + lineH + 4), Theme.U32(color), text);

        ImGui.Dummy(new Vector2(w, boxH + 6));
    }

    private void ZoneMasterToggle()
    {
        ToggleRow("Zone profiles", Config.ZoneProfiles, v =>
        {
            Config.ZoneProfiles = v;
            if (v)
            {
                // Act on the zone you're standing in right away, not just the next one.
                Inviter.ResetZone();
                Inviter.ApplyZone(Plugin.ClientState.TerritoryType);
            }
        }, "Master switch for everything zone profiles do on their own. Off: zones are remembered but nothing switches, starts or stops.");
    }

    private void DrawProfileZones(InviteProfile profile)
    {
        var here = Plugin.ClientState.TerritoryType;
        var dl = ImGui.GetWindowDrawList();

        if (profile.Zones.Count == 0)
        {
            ImGui.TextColored(Theme.TextFaint, "No zones. This profile is only used when you pick it.");
        }
        else
        {
            uint? remove = null;
            var left = ImGui.GetCursorScreenPos().X;
            var right = left + ImGui.GetContentRegionAvail().X;
            var x = left;
            var y = ImGui.GetCursorScreenPos().Y;
            var h = ImGui.GetTextLineHeight() + 8f;
            foreach (var zone in profile.Zones)
            {
                var label = zone == here ? $"{GameNames.Zone(zone)} · you're here" : GameNames.Zone(zone);
                var w = ImGui.CalcTextSize(label).X + 46f;
                if (x + w > right && x > left)
                {
                    x = left;
                    y += h + 5f;
                }

                var min = new Vector2(x, y);
                var max = new Vector2(x + w, y + h);
                ImGui.SetCursorScreenPos(min);
                ImGui.InvisibleButton($"##zone{zone}", new Vector2(w, h));
                var hovered = ImGui.IsItemHovered();
                var overX = hovered && ImGui.GetMousePos().X > max.X - 20f;
                if (ImGui.IsItemClicked() && overX) remove = zone;
                var color = zone == here ? Theme.Good : Theme.Gold;

                dl.AddRectFilled(min, max, Theme.U32(color, hovered ? 0.24f : 0.14f), h * 0.5f);
                dl.AddRect(min, max, Theme.U32(color, 0.5f), h * 0.5f, ImDrawFlags.None, 1f);
                using (ImRaii.PushFont(UiBuilder.IconFont))
                    dl.AddText(new Vector2(min.X + 9, min.Y + 4), Theme.U32(color), FontAwesomeIcon.MapMarkerAlt.ToIconString());
                dl.AddText(new Vector2(min.X + 24, min.Y + 4), Theme.U32(Theme.Lighten(color, 0.35f)), label);
                var cx = max.X - 12f;
                var cy = min.Y + h * 0.5f;
                var xc = Theme.U32(overX ? Theme.Bad : Theme.Alpha(color, 0.8f));
                dl.AddLine(new Vector2(cx - 3.2f, cy - 3.2f), new Vector2(cx + 3.2f, cy + 3.2f), xc, 1.6f);
                dl.AddLine(new Vector2(cx - 3.2f, cy + 3.2f), new Vector2(cx + 3.2f, cy - 3.2f), xc, 1.6f);
                if (hovered) Theme.Tooltip($"Territory {zone}. Click the × to remove.");
                x += w + 6f;
            }

            ImGui.SetCursorScreenPos(new Vector2(left, y + h));
            ImGui.Dummy(new Vector2(0, 4));

            if (remove is { } r)
            {
                profile.Zones.Remove(r);
                changed = true;
            }
        }

        if (here != 0 && !profile.Zones.Contains(here))
        {
            var owner = Inviter.ProfileForZone(here);
            if (Theme.GhostButton($"Add this zone: {GameNames.Zone(here)}", new Vector2(0, 0), Theme.Gold))
            {
                // A zone belongs to one profile: take it from whoever had it.
                foreach (var p in Config.Profiles) p.Zones.Remove(here);
                profile.Zones.Add(here);
                changed = true;
            }
            if (owner is not null && ImGui.IsItemHovered())
                Theme.Tooltip($"It belongs to \"{owner.Name}\" now. Adding it here moves it.");
        }

        ImGui.Dummy(new Vector2(0, 4));
        ToggleRow("Turn on when I arrive", profile.StartInZone, v => profile.StartInZone = v,
            "Starts auto-invite by itself when you enter one of these zones. Off: it only switches profile, you press Start.");
        ToggleRow("Turn off when I leave", profile.StopOnLeave, v => profile.StopOnLeave = v,
            "Stops auto-invite by itself when you leave these zones.");

        if (!Config.ZoneProfiles && profile.Zones.Count > 0)
        {
            ImGui.Dummy(new Vector2(0, 4));
            Theme.Callout(FontAwesomeIcon.InfoCircle, "Zone profiles are off",
                "These zones are saved, but nothing switches, starts or stops until zone profiles are turned on.", Theme.Crystal);
            ImGui.Dummy(new Vector2(0, 2));
            ZoneMasterToggle();
        }
    }

    // ------------------------------------------------------------------
    // Rules
    // ------------------------------------------------------------------

    private void DrawRules()
    {
        Theme.SectionHeader("Party", FontAwesomeIcon.Users);
        Row("Party size");
        var size = Config.TargetPartySize;
        if (Theme.SliderInt("##partysize", ref size, 2, 8, ControlWidth))
        {
            Config.TargetPartySize = size;
            changed = true;
        }
        HelpAfter("Invites stop once the party, plus the invites still waiting for an answer, reaches this size. "
                  + "They start again by themselves as soon as someone leaves.");

        ToggleRow("Turn off when full", Config.StopWhenFull, v => Config.StopWhenFull = v,
            "Off: it pauses while the party is full and carries on when a seat opens. On: it switches itself off instead.");

        Row("Turn off after");
        var maxInv = Config.MaxInvitesPerRun;
        if (Theme.SliderInt("##maxinv", ref maxInv, 0, 50, ControlWidth))
        {
            Config.MaxInvitesPerRun = maxInv;
            changed = true;
        }
        ImGui.SameLine(0, 8);
        ImGui.TextColored(Theme.TextFaint, maxInv == 0 ? "never" : maxInv == 1 ? "invite" : "invites");

        ToggleRow("Remove offline members", Config.KickOffline, v => Config.KickOffline = v,
            "When someone in your party stays offline this long, they're removed so the seat can be filled again. "
            + "Only when you lead an ordinary party: cross-world parties already drop players who log out. "
            + "A pop-up warns you first, and nothing happens if they come back in time.");
        if (Config.KickOffline)
        {
            Row("Offline for");
            var minutes = Config.KickOfflineMinutes;
            if (Theme.SliderInt("##kickmin", ref minutes, 1, 60, ControlWidth))
            {
                Config.KickOfflineMinutes = minutes;
                changed = true;
            }
            ImGui.SameLine(0, 8);
            ImGui.TextColored(Theme.TextFaint, minutes == 1 ? "minute" : "minutes");
            ToggleRow("Also while auto-invite is off", Config.KickOfflineAlways, v => Config.KickOfflineAlways = v,
                "Off: offline members are only removed while auto-invite is on.");
        }

        ToggleRow("Turn off when changing zone", Config.StopOnZoneChange, v => Config.StopOnZoneChange = v,
            "Handy when a profile only makes sense in one place, like the Occult Crescent.");
        ToggleRow("Remember if it was on", Config.RememberRunning, v =>
        {
            Config.RememberRunning = v;
            Config.WasRunning = v && Inviter.Running;
        }, "Starts again after a restart or a relog if it was on when you left. Off: it always starts off.");

        ImGui.Dummy(new Vector2(0, 8));
        Theme.SectionHeader("Timing", FontAwesomeIcon.Stopwatch);
        Row("Wait before inviting");
        var dmin = Config.DelayMin;
        var dmax = Config.DelayMax;
        ImGui.SetNextItemWidth(ControlWidth);
        if (ImGui.DragFloatRange2("##delay", ref dmin, ref dmax, 0.05f, 0f, 30f, "%.1fs", "%.1fs"))
        {
            Config.DelayMin = Math.Clamp(dmin, 0f, 30f);
            Config.DelayMax = Math.Clamp(Math.Max(dmax, Config.DelayMin), 0f, 30f);
            changed = true;
        }
        HelpAfter("A random wait in this range before each invite, so it doesn't fire the instant someone types. Drag either end.");

        FloatRow("Gap between invites", Config.InviteSpacing, v => Config.InviteSpacing = v, 0.5f, 10f, "%.1fs",
            "The shortest time between two invites when several people ask at once.");

        Row("Don't re-invite for");
        var cooldownMinutes = Config.PlayerCooldown / 60f;
        if (Theme.Slider("##cooldown", ref cooldownMinutes, 0f, 30f, cooldownMinutes < 0.05f ? "no wait" : "%.1f min", ControlWidth))
        {
            Config.PlayerCooldown = (int)MathF.Round(cooldownMinutes * 60f);
            changed = true;
        }
        HelpAfter("After inviting someone, ignore their messages for this long. Stops someone who declined from getting invite after invite.");

        Row("Keep a seat for");
        var pendingSeconds = (float)Config.PendingSeconds;
        if (Theme.Slider("##pending", ref pendingSeconds, 10f, 300f, "%.0fs", ControlWidth))
        {
            Config.PendingSeconds = (int)pendingSeconds;
            changed = true;
        }
        HelpAfter("A sent invite holds a seat for this long while waiting for an answer, so a 7/8 party doesn't invite five people at once.");

        ImGui.Dummy(new Vector2(0, 4));
        if (Theme.GhostButton("Forget who was invited", new Vector2(190, 0)))
            Inviter.ClearHistory();
        if (ImGui.IsItemHovered())
            Theme.Tooltip("Clears the re-invite timers and the seats held for pending invites.");

        ImGui.Dummy(new Vector2(0, 8));
        Theme.SectionHeader("Answers to invites", FontAwesomeIcon.Reply);
        ToggleRow("Read the game's replies", Config.ReadInviteReplies, v => Config.ReadInviteReplies = v,
            "Reads \"X declines the party invite\" and the \"Unable to invite...\" messages, so a seat is freed at once "
            + "instead of being held until it times out. Works in every client language.");
        if (Config.ReadInviteReplies)
        {
            ToggleRow("Skip players who say no", Config.SkipDecliners, v => Config.SkipDecliners = v,
                "Someone who declines this many times isn't invited again until the plugin reloads (or you press Forget who was invited).");
            if (Config.SkipDecliners)
            {
                Row("After");
                var limit = Config.DeclineLimit;
                if (Theme.SliderInt("##declinelimit", ref limit, 1, 5, ControlWidth))
                {
                    Config.DeclineLimit = limit;
                    changed = true;
                }
                ImGui.SameLine(0, 8);
                ImGui.TextColored(Theme.TextFaint, limit == 1 ? "no" : "noes");
            }

            var benched = Inviter.Declines.Count(d => d.Value >= Config.DeclineLimit);
            if (benched > 0)
                ImGui.TextColored(Theme.TextFaint, $"{benched} player{(benched == 1 ? " is" : "s are")} being skipped for declining.");
        }

        ImGui.Dummy(new Vector2(0, 8));
        Theme.SectionHeader("Zones", FontAwesomeIcon.MapMarkerAlt);
        ZoneMasterToggle();
        Wrapped("Each profile can claim zones (Profiles → Zones). With this on, entering one switches to that profile alone, and "
                + "leaving it goes back to what you were using. Starting and stopping on the way in and out are separate choices on "
                + "each profile, all off unless you turn them on.");
        var claimed = Config.Profiles.Where(p => p.Zones.Count > 0).ToList();
        if (claimed.Count > 0)
        {
            ImGui.Dummy(new Vector2(0, 2));
            foreach (var p in claimed)
            {
                ImGui.TextColored(Theme.Gold, p.Name);
                ImGui.SameLine(0, 8);
                ImGui.TextColored(Theme.TextMuted, string.Join(", ", p.Zones.Select(GameNames.Zone)));
                var autos = (p.StartInZone ? "starts on the way in" : "") + (p.StartInZone && p.StopOnLeave ? ", " : "") + (p.StopOnLeave ? "stops on the way out" : "");
                if (autos.Length > 0)
                {
                    ImGui.SameLine(0, 8);
                    ImGui.TextColored(Theme.TextFaint, $"({autos})");
                }
            }
        }

        ImGui.Dummy(new Vector2(0, 8));
        Theme.SectionHeader("Players", FontAwesomeIcon.UserSlash);
        ToggleRow("Only my home world", Config.SameWorldOnly, v => Config.SameWorldOnly = v,
            "Skip players from other worlds.");

        ImGui.Dummy(new Vector2(0, 4));
        Wrapped("Never invited, whatever they write. \"Name Surname\" blocks the name on every world, \"Name Surname@World\" only on that world.");
        ImGui.Dummy(new Vector2(0, 2));
        if (ChipEditor.Draw("blacklist", Config.PlayerBlacklist, Theme.Bad, "Name Surname or Name Surname@World", null, NormalizePlayer))
            changed = true;

        if (Plugin.TargetManager.Target is IPlayerCharacter target)
        {
            var entry = $"{target.Name.TextValue}@{target.HomeWorld.ValueNullable?.Name.ExtractText()}";
            if (Theme.GhostButton($"Add my target: {entry}", new Vector2(0, 0), Theme.Bad))
            {
                if (!Config.PlayerBlacklist.Contains(entry, StringComparer.OrdinalIgnoreCase))
                    Config.PlayerBlacklist.Add(entry);
                changed = true;
            }
        }
        else
        {
            ImGui.TextColored(Theme.TextFaint, "Tip: target a player to add them with one click.");
        }
    }

    private static string NormalizePlayer(string raw)
    {
        var at = raw.IndexOf('@');
        if (at < 0) return string.Join(' ', raw.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        var name = string.Join(' ', raw[..at].Split(' ', StringSplitOptions.RemoveEmptyEntries));
        var world = raw[(at + 1)..].Trim();
        return world.Length == 0 ? name : $"{name}@{world}";
    }

    // ------------------------------------------------------------------
    // Alerts & bar
    // ------------------------------------------------------------------

    private void DrawAlerts()
    {
        Theme.SectionHeader("Status bar", FontAwesomeIcon.GripLines);
        Row("Show it");
        var mode = (int)Config.StatusBar;
        if (Theme.SegmentedControl("##barmode", ref mode, "Always", "Only when on", "Never"))
        {
            Config.StatusBar = (StatusBarMode)mode;
            changed = true;
        }

        ToggleRow("Compact", Config.StatusBarCompact, v => Config.StatusBarCompact = v, "Just the button, the state and the party count.");
        ToggleRow("Lock in place", Config.StatusBarLocked, v => Config.StatusBarLocked = v, "Unlocked, drag it anywhere on screen.");
        FloatRow("Size", Config.StatusBarScale, v => Config.StatusBarScale = v, 0.6f, 2f, "%.2fx");
        FloatRow("Opacity", Config.StatusBarOpacity, v => Config.StatusBarOpacity = v, 0.2f, 1f, "%.2f");
        Row(string.Empty);
        if (Theme.GhostButton("Put it back in the middle", new Vector2(210, 0)))
            plugin.StatusBar.ResetPosition();

        ToggleRow("Server bar entry", Config.ShowInServerBar, v => Config.ShowInServerBar = v,
            "\"Invite: On 4/8\" in the game's server info bar, bottom right. Click it to start or stop, right-click for settings.");

        ImGui.Dummy(new Vector2(0, 8));
        Theme.SectionHeader("Pop-ups", FontAwesomeIcon.CommentAlt);
        ToggleRow("Show pop-ups", Config.ShowToasts, v => Config.ShowToasts = v,
            "Cards under the status bar when an invite goes out, someone joins or leaves, the party fills up and a seat opens again.");
        FloatRow("Stay on screen", Config.ToastSeconds, v => Config.ToastSeconds = v, 2f, 15f, "%.1fs");
        ToggleRow("Joins and leaves when off", Config.PartyAlertsAlways, v => Config.PartyAlertsAlways = v,
            "Also announce people joining and leaving while the auto-inviter is off.");
        Row(string.Empty);
        if (Theme.GhostButton("Preview pop-ups", new Vector2(160, 0), Theme.Gold))
            plugin.PlayPreview();
        if (ImGui.IsItemHovered())
            Theme.Tooltip("Plays one of each, also /pai preview.");

        ImGui.Dummy(new Vector2(0, 8));
        Theme.SectionHeader("Chat", FontAwesomeIcon.Comment);
        ToggleRow("Say who was invited", Config.EchoInvites, v => Config.EchoInvites = v,
            "A line in your chat log, only you can see it, with a clickable name.");
        ToggleRow("Say who was skipped", Config.EchoSkips, v => Config.EchoSkips = v,
            "Also a line for every message that matched but was blocked or skipped. Chatty: good for tuning a profile.");

        ImGui.Dummy(new Vector2(0, 8));
        Theme.SectionHeader("Sounds", FontAwesomeIcon.VolumeUp);
        ToggleRow("Chime on invite", Config.ChimeOnInvite, v => Config.ChimeOnInvite = v);
        SoundRow("Invite sound", Config.ChimeSound, v => Config.ChimeSound = v, "##snd_inv");
        ToggleRow("Chime when someone accepts", Config.ChimeOnJoin, v => Config.ChimeOnJoin = v);
        SoundRow("Join sound", Config.JoinChimeSound, v => Config.JoinChimeSound = v, "##snd_join");
    }

    private void SoundRow(string label, int value, Action<int> set, string id)
    {
        Row(label);
        var v = value;
        if (Theme.SliderInt(id, ref v, 1, 16, ControlWidth - 40))
        {
            set(v);
            changed = true;
        }
        ImGui.SameLine(0, 8);
        if (Theme.IconButton($"{id}_play", FontAwesomeIcon.Play, "Play it", Theme.Gold, size: ImGui.GetFrameHeight()))
            Plugin.PlayChime(v);
        ImGui.SameLine(0, 6);
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.TextFaint, $"<se.{v}>");
    }

    // ------------------------------------------------------------------
    // Activity
    // ------------------------------------------------------------------

    private void DrawActivity()
    {
        var stats = Inviter.Stats;
        ImGui.TextColored(Theme.TextMuted,
            $"This run: {stats.Seen} messages read, {stats.Matched} matched, {stats.Invited} invited, {stats.Joined} joined, "
            + $"{stats.Declined} declined, {stats.Blocked} blocked, {stats.Skipped} skipped, {stats.Failed} refused.");
        ImGui.Dummy(new Vector2(0, 4));

        Theme.SegmentedControl("##actfilter", ref activityFilter, "All", "Invites", "Party", "Blocked & skipped");
        ImGui.SameLine(0, 10);
        ImGui.SetNextItemWidth(Math.Max(ImGui.GetContentRegionAvail().X - 90, 120));
        ImGui.InputTextWithHint("##actsearch", "Search names and messages", ref activitySearch, 100);
        ImGui.SameLine(0, 8);
        if (Theme.DangerButton("Clear", new Vector2(70, 0)))
            Inviter.Feed.Clear();

        ImGui.Dummy(new Vector2(0, 6));

        var rows = Inviter.Feed.Latest(ActivityFeed.Capacity)
            .Where(e => activityFilter switch
            {
                1 => e.Kind is ActivityKind.Invited or ActivityKind.Failed or ActivityKind.Declined,
                2 => e.Kind is ActivityKind.Joined or ActivityKind.Left,
                3 => e.Kind is ActivityKind.Blocked or ActivityKind.Skipped,
                _ => true,
            })
            .Where(e => activitySearch.Length == 0
                        || e.Player.Contains(activitySearch, StringComparison.OrdinalIgnoreCase)
                        || e.Message.Contains(activitySearch, StringComparison.OrdinalIgnoreCase)
                        || e.Detail.Contains(activitySearch, StringComparison.OrdinalIgnoreCase))
            .ToList();

        using var list = Theme.Region("##activitylist", Vector2.Zero);
        if (!list) return;

        if (rows.Count == 0)
        {
            Theme.EmptyState(FontAwesomeIcon.Stream, "Nothing to show",
                Inviter.Feed.Count == 0 ? "Start auto-invite and matches will appear here." : "Nothing matches the filter.");
            return;
        }

        foreach (var entry in rows)
            ActivityRow(entry);
    }

    // ------------------------------------------------------------------
    // Diagnostics
    // ------------------------------------------------------------------

    private void DrawDiagnostics()
    {
        Theme.SectionHeader("Status", FontAwesomeIcon.Heartbeat);
        DrawStatus();

        ImGui.Dummy(new Vector2(0, 8));
        Row("Invite method");
        var method = (int)Config.Method;
        if (Theme.SegmentedControl("##method", ref method, "Auto", "Standard", "In instance"))
        {
            Config.Method = (InviteMethod)method;
            changed = true;
        }
        HelpAfter("How invites are sent. Auto uses the in-instance invite in the Occult Crescent, Bozja and Eureka and the "
                  + "standard one everywhere else. Only change it if invites are refused, and tell me in a bug report.");

        ToggleRow("Log chat", Config.LogChat, v => Config.LogChat = v,
            "Writes every message read in your profile's channels to the log below, and what the rules made of it. "
            + "Useful when someone wasn't invited and you can't see why. Leave it off otherwise.");

        DrawMemberStatuses();

        ImGui.Dummy(new Vector2(0, 8));
        Theme.SectionHeader("Feedback", FontAwesomeIcon.CommentDots);

        Theme.Callout(FontAwesomeIcon.Bug, "Something not working?",
            "1. Turn on Log chat, make the problem happen again, then come back to this page.\n" +
            "2. Press Copy report. It copies your ProAutoInviter version, your settings and the log below. " +
            "Click individual lines first if you only want to share those.\n" +
            "3. Press Report a bug, tell me what you did, what you expected and what happened instead, " +
            "then paste the report into the issue.",
            Theme.Warn);

        ImGui.Dummy(new Vector2(0, 6));
        Theme.Callout(FontAwesomeIcon.Lightbulb, "Have an idea?",
            "Issues are also the place for feature requests. Press Suggest a feature and describe what you'd " +
            "like ProAutoInviter to do and how it would help you. No log needed.\n" +
            "For quick questions, or to talk ideas through first, join the Discord.",
            Theme.Crystal);

        ImGui.Dummy(new Vector2(0, 8));
        if (Theme.PrimaryButton("Report a bug", new Vector2(140, 32)))
            OpenUrl(NewIssueUrl("bug", "[Bug] ",
                "**What happened?**\n\n\n**What did you expect?**\n\n\n**Steps to reproduce**\n1. \n\n" +
                "**Diagnostics report**\n<!-- Settings → Diagnostics → Copy report, then paste here -->\n"));

        ImGui.SameLine(0, 8);
        if (Theme.GhostButton("Suggest a feature", new Vector2(150, 32), Theme.Crystal))
            OpenUrl(NewIssueUrl("enhancement", "[Feature] ",
                "**What would you like ProAutoInviter to do?**\n\n\n**How would it help you?**\n\n"));

        ImGui.SameLine(0, 8);
        if (Theme.GhostButton("Open issues", new Vector2(120, 32)))
            OpenUrl($"{Plugin.RepoUrl}/issues");

        ImGui.SameLine(0, 8);
        if (Theme.GhostButton("Discord", new Vector2(100, 32), Theme.DiscordBlurple))
            OpenUrl(Plugin.DiscordUrl);

        ImGui.Dummy(new Vector2(0, 12));
        Theme.SectionHeader("Log", FontAwesomeIcon.Terminal);

        RefreshLogView();

        if (Theme.SegmentedControl("##LogLevel", ref logLevelFilter, "All", "Info", "Warnings", "Errors"))
            RefreshLogView();

        ImGui.SameLine(0, 10);
        ImGui.SetNextItemWidth(Math.Max(ImGui.GetContentRegionAvail().X, 120f));
        if (ImGui.InputTextWithHint("##LogSearch", "Filter log lines", ref logSearch, 100))
            RefreshLogView();

        ImGui.Dummy(new Vector2(0, 4));
        var copyLabel = selectedLogLines.Count > 0 ? $"Copy report ({selectedLogLines.Count})" : "Copy report";
        if (Theme.PrimaryButton(copyLabel, new Vector2(150, 30)))
            ImGui.SetClipboardText(BuildReport());
        if (ImGui.IsItemHovered())
            Theme.Tooltip(selectedLogLines.Count > 0
                ? "Copies your setup and the selected lines, ready to paste into an issue."
                : $"Copies your setup and the last {ReportLineLimit} lines shown, ready to paste into an issue.");

        ImGui.SameLine(0, 8);
        if (Theme.GhostButton("Copy lines only", new Vector2(130, 30)))
            ImGui.SetClipboardText(string.Join("\n", ReportLines().Select(e => e.Format())));

        if (selectedLogLines.Count > 0)
        {
            ImGui.SameLine(0, 8);
            if (Theme.GhostButton("Deselect", new Vector2(90, 30)))
                selectedLogLines.Clear();
        }

        ImGui.SameLine(0, 8);
        if (Theme.DangerButton("Clear", new Vector2(70, 30)))
        {
            Plugin.Log.Clear();
            selectedLogLines.Clear();
            RefreshLogView();
        }

        ImGui.SameLine(0, 12);
        ImGui.AlignTextToFramePadding();
        ImGui.Checkbox("Auto-scroll", ref logAutoScroll);

        ImGui.Dummy(new Vector2(0, 4));
        DrawLogLines();
    }

    /// <summary>The party as the game holds it, so the offline check can be seen at work.</summary>
    private void DrawMemberStatuses()
    {
        var members = Inviter.MemberStatuses;
        if (members.Count == 0) return;

        ImGui.Dummy(new Vector2(0, 8));
        Theme.SectionHeader("Party members", FontAwesomeIcon.Users);
        if (!ImGui.BeginTable("##members", 5, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp)) return;
        ImGui.TableSetupColumn("Name");
        ImGui.TableSetupColumn("Zone");
        ImGui.TableSetupColumn("Entity");
        ImGui.TableSetupColumn("Flags");
        ImGui.TableSetupColumn("Seen as");
        ImGui.TableHeadersRow();
        foreach (var m in members)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn(); ImGui.TextColored(Theme.Text, m.Name);
            ImGui.TableNextColumn(); ImGui.TextColored(Theme.TextMuted, m.Territory == 0 ? "-" : m.Territory.ToString());
            ImGui.TableNextColumn(); ImGui.TextColored(Theme.TextFaint, $"{m.EntityId:X8}");
            ImGui.TableNextColumn(); ImGui.TextColored(Theme.TextFaint, $"{m.Flags:X2}");
            ImGui.TableNextColumn(); ImGui.TextColored(m.Offline ? Theme.Bad : Theme.Good, m.Offline ? "offline" : "online");
        }

        ImGui.EndTable();
    }

    private void DrawStatus()
    {
        var width = (ImGui.GetContentRegionAvail().X - 24f) / 4f;
        var (label, color) = StatusBar.Describe(plugin);
        var party = Inviter.Party;

        Theme.StatCard(FontAwesomeIcon.PowerOff, "State", label, color, width, Inviter.HoldReason);
        ImGui.SameLine(0, 8);
        Theme.StatCard(FontAwesomeIcon.Users, "Party", $"{party.Members}/{Config.TargetPartySize}", Theme.Gold, width,
            $"{(party.InParty ? party.IsLeader ? "You lead" : "Someone else leads" : "Solo")}"
            + $"{(party.CrossRealm ? ", cross-world party" : string.Empty)}.");
        ImGui.SameLine(0, 8);
        Theme.StatCard(FontAwesomeIcon.HourglassHalf, "Queued / waiting", $"{Inviter.Queue.Count} / {Inviter.PendingCount}", Theme.Crystal, width,
            "Players about to be invited / invites sent that haven't been answered yet.");
        ImGui.SameLine(0, 8);
        Theme.StatCard(FontAwesomeIcon.PaperPlane, "Last invite", Inviter.Stats.Invited == 0 ? "-" : "Sent", Theme.Good, width,
            $"Sent {Inviter.LastMethod}.");
    }

    private void DrawLogLines()
    {
        var height = Math.Max(ImGui.GetContentRegionAvail().Y - 10f, 220f);
        using var card = Theme.Card("##LogCard", new Vector2(0, height));
        if (!card) return;

        using var rows = Theme.Region("##LogRows", Vector2.Zero, ImGuiWindowFlags.HorizontalScrollbar);
        if (!rows) return;

        if (visibleLogLines.Count == 0)
        {
            ImGui.TextColored(Theme.TextFaint, logViewKey.Level == 0 && logSearch.Length == 0
                ? "Nothing logged yet."
                : "No lines match the current filter.");
            return;
        }

        for (var i = 0; i < visibleLogLines.Count; i++)
        {
            var entry = visibleLogLines[i];
            var selected = selectedLogLines.Contains(entry);

            using (ImRaii.PushColor(ImGuiCol.Text, LevelColor(entry.Level)))
            {
                if (ImGui.Selectable($"{entry.Format()}##log{i}", selected))
                {
                    if (!selectedLogLines.Remove(entry))
                        selectedLogLines.Add(entry);
                }
            }

            using var popup = ImRaii.ContextPopupItem($"##logctx{i}");
            if (popup.Success && ImGui.Selectable("Copy this line"))
                ImGui.SetClipboardText(entry.Format());
        }

        if (logAutoScroll && scrolledRevision != Plugin.Log.Revision)
        {
            ImGui.SetScrollHereY(1f);
            scrolledRevision = Plugin.Log.Revision;
        }
    }

    private void RefreshLogView()
    {
        var key = (Plugin.Log.Revision, logLevelFilter, logSearch);
        if (key == logViewKey) return;
        logViewKey = key;

        var minLevel = (LogLevel)logLevelFilter;
        visibleLogLines = Plugin.Log.Snapshot()
            .Where(e => e.Level >= minLevel)
            .Where(e => logSearch.Length == 0
                        || e.Message.Contains(logSearch, StringComparison.OrdinalIgnoreCase)
                        || (e.Exception?.Contains(logSearch, StringComparison.OrdinalIgnoreCase) ?? false))
            .ToList();

        // Lines that scrolled out of the buffer can't be copied any more.
        var all = Plugin.Log.Snapshot().ToHashSet();
        selectedLogLines.RemoveWhere(e => !all.Contains(e));
    }

    private IEnumerable<LogEntry> ReportLines()
    {
        return selectedLogLines.Count > 0
            ? selectedLogLines.OrderBy(e => e.Time)
            : visibleLogLines.Skip(Math.Max(0, visibleLogLines.Count - ReportLineLimit));
    }

    private string BuildReport()
    {
        var sb = new StringBuilder();
        var stats = Inviter.Stats;
        var party = Inviter.Party;

        sb.AppendLine("### ProAutoInviter diagnostics");
        sb.AppendLine($"- ProAutoInviter: {Changelog.CurrentVersion}");
        sb.AppendLine($"- Dalamud: {typeof(Dalamud.Plugin.IDalamudPluginInterface).Assembly.GetName().Version}");
        sb.AppendLine($"- Game language: {Plugin.ClientState.ClientLanguage}, territory {Plugin.ClientState.TerritoryType}");
        foreach (var profile in Config.ActiveProfiles)
            sb.AppendLine($"- Profile in use: \"{profile.Name}\", {profile.Keywords.Count} keywords, {profile.BlockedWords.Count} blocked, "
                          + $"channels {string.Join(" ", profile.Channels.Select(ChatChannels.Short))}, whole words {OnOff(profile.WholeWords)}, "
                          + $"match all {OnOff(profile.MatchAll)}, max length {profile.MaxMessageLength}");
        sb.AppendLine($"- Settings: party size {Config.TargetPartySize}, stop when full {OnOff(Config.StopWhenFull)}, delay {Config.DelayMin:0.0}-{Config.DelayMax:0.0}s, "
                      + $"gap {Config.InviteSpacing:0.0}s, cooldown {Config.PlayerCooldown}s, pending {Config.PendingSeconds}s, method {Config.Method}, "
                      + $"blacklist {Config.PlayerBlacklist.Count}, same world {OnOff(Config.SameWorldOnly)}, replies {OnOff(Config.ReadInviteReplies)}, "
                      + $"skip decliners {OnOff(Config.SkipDecliners)} after {Config.DeclineLimit}, zone profiles {OnOff(Config.ZoneProfiles)}");
        sb.AppendLine($"- Zone: {GameNames.Zone(Plugin.ClientState.TerritoryType)} ({Plugin.ClientState.TerritoryType}), owned by "
                      + $"{Inviter.ProfileForZone(Plugin.ClientState.TerritoryType)?.Name ?? "no profile"}");
        sb.AppendLine($"- State: {Inviter.State} ({Inviter.HoldReason ?? "-"}), party {party.Members} leader {OnOff(party.IsLeader)} cross-world {OnOff(party.CrossRealm)}, "
                      + $"queue {Inviter.Queue.Count}, pending {Inviter.PendingCount}, offline kick {OnOff(Config.KickOffline)} {Config.KickOfflineMinutes}m, members [{string.Join("; ", Inviter.MemberStatuses.Select(m => $"zone {m.Territory} entity {m.EntityId:X} flags {m.Flags:X2}{(m.Offline ? " offline" : "")}"))}], last method {Inviter.LastMethod}, frame errors {plugin.FrameErrors}");
        sb.AppendLine($"- Run: {stats.Seen} read, {stats.Matched} matched, {stats.Invited} invited, {stats.Joined} joined, {stats.Declined} declined, {stats.Blocked} blocked, "
                      + $"{stats.Skipped} skipped, {stats.Failed} refused");
        sb.AppendLine($"- Generated: {DateTime.Now:yyyy-MM-dd HH:mm}");
        sb.AppendLine();
        sb.AppendLine("```text");
        foreach (var entry in ReportLines())
            sb.AppendLine(entry.Format());
        sb.AppendLine("```");

        return sb.ToString();
    }

    private static string OnOff(bool value) => value ? "on" : "off";

    private static Vector4 LevelColor(LogLevel level) => level switch
    {
        LogLevel.Error => Theme.Bad,
        LogLevel.Warning => Theme.Warn,
        LogLevel.Info => Theme.Text,
        _ => Theme.TextMuted,
    };

    private static string NewIssueUrl(string label, string title, string body)
        => $"{Plugin.RepoUrl}/issues/new?labels={label}&title={Uri.EscapeDataString(title)}&body={Uri.EscapeDataString(body)}";

    // ------------------------------------------------------------------
    // About
    // ------------------------------------------------------------------

    private void DrawAbout()
    {
        Theme.SectionHeader("ProAutoInviter", FontAwesomeIcon.UserPlus);

        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.TextMuted, $"Version {Changelog.CurrentVersion}  ·  by GitHixy");
        ImGui.SameLine(0, 12);
        if (Theme.GhostButton("What's new", new Vector2(120, 0), Theme.Gold))
            plugin.ChangelogWindow.ShowAll();

        ImGui.Dummy(new Vector2(0, 6));
        Wrapped("Invites the people who ask for a party, and only them: keywords bring them in, blocked words keep "
                + "the wrong requests out, and the party fills itself while you play.", Theme.Text);

        ImGui.Dummy(new Vector2(0, 8));
        Theme.Callout(FontAwesomeIcon.ExclamationTriangle, "Good to know",
            "ProAutoInviter sends party invites for you, so it isn't on the official Dalamud repository and never will be: "
            + "it's in my custom repository instead. It never writes in chat, it only invites, and it's off in PvP. "
            + "Use it with common sense.",
            Theme.Warn);

        ImGui.Dummy(new Vector2(0, 14));
        Theme.SectionHeader("Support", FontAwesomeIcon.Heart);

        using (ImRaii.PushColor(ImGuiCol.Button, Theme.Alpha(Theme.PatreonCoral, 0.85f))
                   .Push(ImGuiCol.ButtonHovered, Theme.Lighten(Theme.PatreonCoral, 0.12f))
                   .Push(ImGuiCol.ButtonActive, new Vector4(0.85f, 0.20f, 0.24f, 1.0f))
                   .Push(ImGuiCol.Text, Theme.Text))
        {
            if (ImGui.Button("Support me on Patreon", new Vector2(230, 34)))
                OpenUrl(Plugin.PatreonUrl);
        }

        ImGui.SameLine(0, 10);
        if (Theme.GhostButton("Join the Discord", new Vector2(150, 34), Theme.DiscordBlurple))
            OpenUrl(Plugin.DiscordUrl);

        ImGui.SameLine(0, 10);
        if (Theme.GhostButton("GitHub", new Vector2(110, 34)))
            OpenUrl(Plugin.RepoUrl);

        ImGui.SameLine(0, 10);
        if (Theme.GhostButton("Website", new Vector2(110, 34), Theme.Gold))
            OpenUrl(Plugin.WebsiteUrl);

        ImGui.Dummy(new Vector2(0, 2));
        if (Theme.GhostButton("Report a problem", new Vector2(150, 30)))
            section = Array.FindIndex(Sections, s => s.Label == "Diagnostics");

        ImGui.Dummy(new Vector2(0, 14));
        Theme.SectionHeader("Shortcuts", FontAwesomeIcon.Keyboard);

        ShortcutRow("/pai", "Open these settings");
        ShortcutRow("/pai on  ·  /pai off", "Start or stop auto-invite");
        ShortcutRow("/pai toggle", "Switch it on or off, handy in a macro");
        ShortcutRow("/pai profile <name>", "Switch profile");
        ShortcutRow("/pai bar", "Show or hide the status bar");
        ShortcutRow("/pai preview", "Play sample pop-ups");

        ImGui.Dummy(new Vector2(0, 14));
        Theme.SectionHeader("Also by GitHixy", FontAwesomeIcon.Cubes);
        ShortcutRow("Chant", "A castbar that tells you when you can move");
        ShortcutRow("MoogleMap", "A see-through map over your screen");
        ShortcutRow("Aethermeter", "A damage and healing meter inside the game");
        ShortcutRow("LootView", "Live loot tracker with history and statistics");
        ShortcutRow("HitSpark", "Animated, styleable combat text");
        ShortcutRow("FateLimit", "See the edge of every FATE");
    }

    private static void ShortcutRow(string command, string description)
    {
        var dl = ImGui.GetWindowDrawList();
        var p = ImGui.GetCursorScreenPos();
        var ts = ImGui.CalcTextSize(command);

        dl.AddRectFilled(p, new Vector2(p.X + ts.X + 14, p.Y + ts.Y + 5), Theme.U32(Theme.Panel, 0.95f), 4f);
        dl.AddRect(p, new Vector2(p.X + ts.X + 14, p.Y + ts.Y + 5), Theme.U32(Theme.Line), 4f, ImDrawFlags.None, 1f);
        dl.AddText(new Vector2(p.X + 7, p.Y + 2.5f), Theme.U32(Theme.GoldBright), command);

        ImGui.Dummy(new Vector2(Math.Max(ts.X + 14, 170f), ts.Y + 5));
        ImGui.SameLine(0, 12);
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.TextMuted, description);
        ImGui.Dummy(new Vector2(0, 2));
    }

    // ------------------------------------------------------------------
    // Setting rows
    // ------------------------------------------------------------------

    private static void Row(string label)
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.TextMuted, label);
        ImGui.SameLine(LabelWidth);
    }

    private static void Wrapped(string text, Vector4? color = null)
    {
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + Math.Min(ImGui.GetContentRegionAvail().X, 600f));
        ImGui.TextColored(color ?? Theme.TextMuted, text);
        ImGui.PopTextWrapPos();
    }

    private static void HelpAfter(string help)
    {
        ImGui.SameLine(0, 8);
        Theme.HelpMarker(help);
    }

    private void FloatRow(string label, float value, Action<float> set, float min, float max, string format, string? help = null)
    {
        Row(label);
        var v = value;
        if (Theme.Slider($"##{label}", ref v, min, max, format, ControlWidth))
        {
            set(Math.Clamp(v, min, max));
            changed = true;
        }

        if (help is not null)
            HelpAfter(help);
    }

    private void ToggleRow(string label, bool value, Action<bool> set, string? help = null)
    {
        Row(label);
        var v = value;
        if (Theme.Toggle($"##tgl_{label}", ref v))
        {
            set(v);
            changed = true;
        }

        if (help is not null)
            HelpAfter(help);
    }

    private static void OpenUrl(string url)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Failed to open {Url}", url);
        }
    }
}
