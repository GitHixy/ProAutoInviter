using System;
using System.Collections.Generic;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.Text;
using FFXIVClientStructs.FFXIV.Client.Game.Group;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace ProAutoInviter.Inviting;

/// <summary>One party member as the game's own party list has them, for the offline check and Diagnostics.</summary>
public readonly record struct MemberStatus(string Name, ulong ContentId, uint EntityId, ushort Territory, byte Flags, bool Offline);

/// <summary>How an offline countdown ended.</summary>
public enum OfflineEnd
{
    None,
    Removed,
    BackOnline,
    /// <summary>They left by themselves, or the watch stopped (auto-invite off, no longer leader...).</summary>
    Dropped,
}

/// <summary>One offline party member being counted down, for the banner under the status bar.</summary>
public sealed class OfflineWatch
{
    public required ulong ContentId { get; init; }
    public required string Name { get; init; }
    /// <summary>When they went offline, on the plugin clock.</summary>
    public required double Since { get; init; }
    /// <summary>When the banner appeared.</summary>
    public required double ShownAt { get; init; }
    /// <summary>Seconds offline before removal; follows the setting if it's changed meanwhile.</summary>
    public double Limit { get; set; }
    public OfflineEnd End { get; set; }
    public double EndedAt { get; set; }

    /// <summary>A made-up one for /pai preview, coming back online at this time (or removed when its time runs out).</summary>
    public double? PreviewBackAt { get; init; }
    public bool Preview { get; init; }

    public double RemovesAt => Since + Limit;
}

/// <summary>
/// Removing party members who stay offline. Only in ordinary parties (cross-world parties drop
/// players who log out by themselves) and only when you lead.
/// </summary>
public sealed partial class AutoInviter
{
    /// <summary>The game's "no object" entity id.</summary>
    private const uint InvalidEntity = 0xE0000000;

    /// <summary>How long after asking the game to kick someone its confirmation box is still ours to answer.</summary>
    private const double ConfirmWindow = 3;

    private readonly Dictionary<ulong, double> offlineSince = [];
    private readonly HashSet<ulong> offlineAnnounced = [];
    private (string Name, double At)? kickAwaitingConfirm;
    private readonly List<OfflineWatch> watches = [];

    /// <summary>The offline countdowns, running and just ended, oldest first.</summary>
    public IReadOnlyList<OfflineWatch> OfflineWatches => watches;

    /// <summary>How long an ended countdown stays up, showing how it ended.</summary>
    public const double WatchLinger = 3.5;

    private readonly HashSet<string> kicked = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The party as the game holds it, refreshed with the member list.</summary>
    public IReadOnlyList<MemberStatus> MemberStatuses { get; private set; } = [];

    private void HookConfirmations()
        => Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostSetup, "SelectYesno", OnYesNo);

    private void UnhookConfirmations()
        => Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PostSetup, "SelectYesno", OnYesNo);

    private static unsafe List<MemberStatus> ReadMemberStatuses()
    {
        var list = new List<MemberStatus>();
        var manager = GroupManager.Instance();
        if (manager == null) return list;

        var group = &manager->MainGroup;
        var count = Math.Min((int)group->MemberCount, group->PartyMembers.Length);
        for (var i = 0; i < count; i++)
        {
            var m = group->PartyMembers[i];
            var name = m.NameString;
            if (string.IsNullOrEmpty(name)) continue;
            // An offline member keeps their seat but is nowhere: no zone and no object.
            var offline = m.TerritoryType == 0 && (m.EntityId == 0 || m.EntityId == InvalidEntity);
            list.Add(new MemberStatus(name, m.ContentId, m.EntityId, m.TerritoryType, m.Flags, offline));
        }

        return list;
    }

    private void CheckOffline(double now)
    {
        MemberStatuses = ReadMemberStatuses();

        var watching = Config.KickOffline && (Running || Config.KickOfflineAlways)
                       && Party.InParty && Party.IsLeader && !Party.CrossRealm
                       && now >= membersSettleAt && !IsLoading() && Unavailable() is null;
        watches.RemoveAll(w => w.End != OfflineEnd.None && now - w.EndedAt > WatchLinger);
        foreach (var w in watches)
        {
            if (!w.Preview || w.End != OfflineEnd.None) continue;
            if (w.PreviewBackAt is { } back && now >= back) { w.End = OfflineEnd.BackOnline; w.EndedAt = now; }
            else if (now >= w.RemovesAt) { w.End = OfflineEnd.Removed; w.EndedAt = now; }
        }

        if (!watching)
        {
            offlineSince.Clear();
            offlineAnnounced.Clear();
            foreach (var w in watches)
                if (!w.Preview) EndWatch(w.ContentId, OfflineEnd.Dropped, now);
            return;
        }

        var self = Plugin.PlayerState.ContentId;
        var seen = new HashSet<ulong>();
        foreach (var m in MemberStatuses)
        {
            if (m.ContentId == 0 || m.ContentId == self) continue;
            seen.Add(m.ContentId);

            if (!m.Offline)
            {
                if (offlineSince.Remove(m.ContentId) && offlineAnnounced.Remove(m.ContentId))
                {
                    Record(ActivityKind.Joined, m.Name, string.Empty, XivChatType.Party, string.Empty, "back online");
                    EndWatch(m.ContentId, OfflineEnd.BackOnline, now);
                }
                continue;
            }

            if (!offlineSince.TryGetValue(m.ContentId, out var since))
            {
                offlineSince[m.ContentId] = now;
                continue;
            }

            var limit = Config.KickOfflineMinutes * 60.0;
            var offlineFor = now - since;

            // Show the countdown once they've been gone a little while, so a quick reconnect stays quiet.
            if (offlineFor >= Math.Min(15, limit / 4) && offlineAnnounced.Add(m.ContentId))
            {
                Record(ActivityKind.Info, m.Name, string.Empty, XivChatType.Party, string.Empty,
                    $"offline, removed from the party in {FormatAgo(limit - offlineFor)} unless they come back");
                watches.RemoveAll(w => w.ContentId == m.ContentId);
                watches.Add(new OfflineWatch { ContentId = m.ContentId, Name = m.Name, Since = since, ShownAt = now, Limit = limit });
            }

            foreach (var w in watches)
                if (w.ContentId == m.ContentId && w.End == OfflineEnd.None) w.Limit = limit;

            if (offlineFor < limit || kickAwaitingConfirm is not null) continue;

            offlineSince.Remove(m.ContentId);
            offlineAnnounced.Remove(m.ContentId);
            Kick(m, offlineFor, now);
            break; // one at a time; the next is looked at on the next pass
        }

        foreach (var id in new List<ulong>(offlineSince.Keys))
            if (!seen.Contains(id)) { offlineSince.Remove(id); offlineAnnounced.Remove(id); }

        // Gone from the party without us removing them: they left, or someone else did it.
        foreach (var w in watches)
            if (w.End == OfflineEnd.None && !w.Preview && !seen.Contains(w.ContentId))
                EndWatch(w.ContentId, OfflineEnd.Dropped, now);

        if (kickAwaitingConfirm is { } k && now - k.At > ConfirmWindow)
            kickAwaitingConfirm = null;
    }

    private unsafe void Kick(MemberStatus m, double offlineFor, double now)
    {
        var agent = AgentPartyMember.Instance();
        if (agent == null)
        {
            Plugin.Log.Warning("Couldn't remove {Name}: the party agent isn't ready", m.Name);
            return;
        }

        kickAwaitingConfirm = (m.Name, now);
        kicked.Add(m.Name);
        agent->Kick(m.Name, 0, m.ContentId);

        Record(ActivityKind.Left, m.Name, string.Empty, XivChatType.Party, string.Empty, $"removed after {FormatAgo(offlineFor)} offline");
        EndWatch(m.ContentId, OfflineEnd.Removed, now);
        // Without the banner, say it with a pop-up.
        if (!watches.Exists(w => w.ContentId == m.ContentId))
            Toasts.Push(ToastKind.Left, m.Name, $"Removed · offline {FormatAgo(offlineFor)}");
        Plugin.Log.Info("Removing {Name} from the party, offline for {Seconds:0}s", m.Name, offlineFor);
    }

    /// <summary>Two made-up countdowns: one comes back in time, one runs out and is removed.</summary>
    public void PreviewOfflineWatches()
    {
        var now = plugin.Now;
        watches.RemoveAll(w => w.Preview);
        watches.Add(new OfflineWatch { ContentId = 1, Name = "Lyra Moonwhisper", Since = now - 95, ShownAt = now, Limit = 300, Preview = true, PreviewBackAt = now + 6 });
        watches.Add(new OfflineWatch { ContentId = 2, Name = "Kaito Ironveil", Since = now - 286, ShownAt = now + 0.25, Limit = 300, Preview = true });
    }

    private void EndWatch(ulong contentId, OfflineEnd end, double now)
    {
        foreach (var w in watches)
        {
            if (w.ContentId != contentId || w.End != OfflineEnd.None || w.Preview) continue;
            w.End = end;
            w.EndedAt = now;
        }
    }

    /// <summary>Answers Yes to the game's "Kick X from the party?", but only for the kick we just asked for.</summary>
    private unsafe void OnYesNo(AddonEvent type, AddonArgs args)
    {
        try
        {
            if (kickAwaitingConfirm is not { } k || plugin.Now - k.At > ConfirmWindow) return;

            var addon = (AddonSelectYesno*)args.Addon.Address;
            if (addon == null || addon->PromptText == null) return;

            var prompt = addon->PromptText->NodeText.ToString();
            if (!prompt.Contains(k.Name, StringComparison.OrdinalIgnoreCase)) return;

            kickAwaitingConfirm = null;
            addon->FireCallbackInt(0);
            Plugin.Log.Debug("Confirmed removing {Name}", k.Name);
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Couldn't confirm removing a party member");
        }
    }
}
