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
        if (!watching)
        {
            offlineSince.Clear();
            offlineAnnounced.Clear();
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
                    Toasts.Push(ToastKind.Joined, m.Name, "Back online");
                continue;
            }

            if (!offlineSince.TryGetValue(m.ContentId, out var since))
            {
                offlineSince[m.ContentId] = now;
                continue;
            }

            var limit = Config.KickOfflineMinutes * 60.0;
            var offlineFor = now - since;

            // Say so once they've been gone a little while, so a quick reconnect stays quiet.
            if (offlineFor >= Math.Min(30, limit / 2) && offlineAnnounced.Add(m.ContentId))
            {
                Record(ActivityKind.Info, m.Name, string.Empty, XivChatType.Party, string.Empty,
                    $"offline, removed from the party in {FormatAgo(limit - offlineFor)} unless they come back");
                Toasts.Push(ToastKind.Left, m.Name, $"Offline · removed in {FormatAgo(limit - offlineFor)}");
            }

            if (offlineFor < limit || kickAwaitingConfirm is not null) continue;

            offlineSince.Remove(m.ContentId);
            offlineAnnounced.Remove(m.ContentId);
            Kick(m, offlineFor, now);
            break; // one at a time; the next is looked at on the next pass
        }

        foreach (var id in new List<ulong>(offlineSince.Keys))
            if (!seen.Contains(id)) { offlineSince.Remove(id); offlineAnnounced.Remove(id); }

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
        Toasts.Push(ToastKind.Left, m.Name, $"Removed · offline {FormatAgo(offlineFor)}");
        Plugin.Log.Info("Removing {Name} from the party, offline for {Seconds:0}s", m.Name, offlineFor);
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
