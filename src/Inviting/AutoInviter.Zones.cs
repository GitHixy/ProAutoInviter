using System;
using System.Collections.Generic;
using System.Linq;
using ProAutoInviter.Models;

namespace ProAutoInviter.Inviting;

/// <summary>
/// Zone profiles: a profile can claim zones, and entering one switches to it alone. Starting and
/// stopping on the way in and out are separate choices on each profile, and nothing here runs
/// unless the master switch (Rules → Zones) is on.
/// </summary>
public sealed partial class AutoInviter
{
    /// <summary>The profiles we switched away from, to go back to when leaving the zone.</summary>
    private List<Guid>? zoneReturnIds;

    /// <summary>The zone profile currently in charge, if any.</summary>
    private Guid? zoneProfileId;

    private uint lastZone;

    /// <summary>The profile that owns a zone. If two claim it, the first in the list wins.</summary>
    public InviteProfile? ProfileForZone(uint territory)
        => territory == 0 ? null : Config.Profiles.FirstOrDefault(p => p.Zones.Contains(territory));

    /// <summary>Called on every zone change, and once after login for the zone you start in.</summary>
    public void ApplyZone(uint territory)
    {
        if (territory == 0 || territory == lastZone) return;
        var previousZone = lastZone;
        lastZone = territory;

        if (!Config.ZoneProfiles) return;

        var zoneProfile = ProfileForZone(territory);
        var zoneName = GameNames.Zone(territory);

        // Leaving the zone a profile took over: stop if asked to, then hand back the old profile.
        if (zoneProfileId is { } ownerId && zoneProfile?.Id != ownerId)
        {
            var owner = Config.Profiles.FirstOrDefault(p => p.Id == ownerId);
            if (owner is not null && owner.StopOnLeave && Running)
                Stop($"you left {GameNames.Zone(previousZone)}");

            // Only hand back if the zone's profile is still the only one in use: profiles picked by hand stay.
            if (zoneProfile is null && Config.IsOnlyActive(ownerId) && zoneReturnIds is { } back && (back.Count == 0 || Config.Profiles.Any(p => back.Contains(p.Id))))
            {
                SetProfiles(back);
                Toasts.Push(ToastKind.Profile, Config.ActiveSummary, Config.ActiveProfileIds.Count switch
                {
                    0 => "Nothing in use, like before",
                    1 => "Back to your usual profile",
                    _ => "Back to your usual profiles",
                });
            }

            zoneProfileId = null;
            if (zoneProfile is null) zoneReturnIds = null;
        }

        if (zoneProfile is null) return;

        if (!Config.IsOnlyActive(zoneProfile.Id))
        {
            zoneReturnIds ??= [.. Config.ActiveProfileIds];
            UseProfile(zoneProfile);
            Toasts.Push(ToastKind.Profile, zoneProfile.Name, $"Switched for {zoneName}");
        }

        zoneProfileId = zoneProfile.Id;

        if (zoneProfile.StartInZone && !Running)
            Start();
    }

    /// <summary>After a logout the next zone is a fresh start.</summary>
    public void ResetZone()
    {
        lastZone = 0;
        zoneProfileId = null;
        zoneReturnIds = null;
    }
}

/// <summary>Display names for game ids, cached.</summary>
public static class GameNames
{
    private static readonly System.Collections.Generic.Dictionary<uint, string> Zones = new();

    public static string Zone(uint territory)
    {
        if (territory == 0) return "-";
        if (Zones.TryGetValue(territory, out var cached)) return cached;

        var row = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.TerritoryType>().GetRowOrDefault(territory);
        var name = row?.PlaceName.ValueNullable?.Name.ExtractText();
        if (string.IsNullOrEmpty(name)) name = $"Zone {territory}";
        Zones[territory] = name;
        return name;
    }
}
