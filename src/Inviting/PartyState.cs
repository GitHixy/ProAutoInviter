using System;
using System.Collections.Generic;
using FFXIVClientStructs.FFXIV.Client.Game.Group;
using FFXIVClientStructs.FFXIV.Client.UI.Info;

namespace ProAutoInviter.Inviting;

/// <summary>A snapshot of your party, read once per frame from the game's own structures.</summary>
public readonly record struct PartySnapshot(int Members, bool InParty, bool IsLeader, bool CrossRealm)
{
    /// <summary>Solo players can always invite; in a party only the leader can.</summary>
    public bool CanInvite => !InParty || IsLeader;
}

/// <summary>One party member, as shown in the alerts.</summary>
public readonly record struct PartyMemberInfo(string Name, string World);

public static class PartyState
{
    public static unsafe PartySnapshot Read()
    {
        try
        {
            var crossRealm = InfoProxyCrossRealm.Instance();
            if (crossRealm != null && crossRealm->IsInCrossRealmParty)
            {
                var count = InfoProxyCrossRealm.GetPartyMemberCount();
                return new PartySnapshot(Math.Max((int)count, 1), count > 1, crossRealm->IsPartyLeader, true);
            }

            var manager = GroupManager.Instance();
            if (manager == null)
                return new PartySnapshot(1, false, true, false);

            var group = &manager->MainGroup;
            var members = (int)group->MemberCount;
            if (members <= 1)
                return new PartySnapshot(1, false, true, false);

            var leader = group->IsEntityIdPartyLeader(Plugin.PlayerState.EntityId);
            return new PartySnapshot(members, true, leader, false);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Couldn't read the party");
            return new PartySnapshot(1, false, true, false);
        }
    }

    /// <summary>Everyone currently in your party, keyed by name and home world.</summary>
    public static unsafe Dictionary<string, PartyMemberInfo> Members()
    {
        var keys = new Dictionary<string, PartyMemberInfo>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var member in Plugin.PartyList)
            {
                if (member is null) continue;
                var name = member.Name.TextValue;
                if (string.IsNullOrEmpty(name)) continue;
                keys[Key(name, member.World.RowId)] = new PartyMemberInfo(name, WorldName(member.World.RowId));
            }

            var crossRealm = InfoProxyCrossRealm.Instance();
            if (crossRealm != null && crossRealm->IsInCrossRealmParty)
            {
                var group = InfoProxyCrossRealm.GetGroupIndex(crossRealm->LocalPlayerGroupIndex);
                var count = InfoProxyCrossRealm.GetGroupMemberCount(group);
                for (var i = 0u; i < count; i++)
                {
                    var m = InfoProxyCrossRealm.GetGroupMember(i, group);
                    if (m == null) continue;
                    var name = m->NameString;
                    if (string.IsNullOrEmpty(name)) continue;
                    keys[Key(name, (uint)m->HomeWorld)] = new PartyMemberInfo(name, WorldName((uint)m->HomeWorld));
                }
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Couldn't list party members");
        }

        return keys;
    }

    public static string Key(string name, uint world) => $"{name}@{world}";

    private static readonly Dictionary<uint, string> WorldNames = new();

    public static string WorldName(uint id)
    {
        if (WorldNames.TryGetValue(id, out var cached)) return cached;
        var name = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.World>().GetRowOrDefault(id)?.Name.ExtractText() ?? string.Empty;
        WorldNames[id] = name;
        return name;
    }
}
