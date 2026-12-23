using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Newtonsoft.Json;

namespace ProAutoInviter.Models;

/// <summary>How invites are sent. Auto picks per zone; the others are there for troubleshooting.</summary>
public enum InviteMethod
{
    Auto,
    Standard,
    InInstance,
}

/// <summary>When the floating status bar is shown.</summary>
public enum StatusBarMode
{
    Always,
    WhenActive,
    Never,
}

public sealed class Configuration
{
    public int Version { get; set; } = 1;
    public string LastSeenVersion { get; set; } = string.Empty;

    // ---------------------------------------------------------------- profiles
    public List<InviteProfile> Profiles { get; set; } = [];

    /// <summary>The profiles in use, possibly none. Change them with <see cref="SetActive"/>.</summary>
    public List<Guid> ActiveProfileIds { get; set; } = [];

    /// <summary>The only profile in use before 0.4.0. Read to carry it over, and kept as the first one in use (empty with none).</summary>
    public Guid ActiveProfileId { get; set; }

    // ---------------------------------------------------------------- who
    /// <summary>Players never invited. "Name" blocks every world, "Name@World" just that one.</summary>
    public List<string> PlayerBlacklist { get; set; } = [];

    /// <summary>Only invite players from your own home world.</summary>
    public bool SameWorldOnly { get; set; }

    // ---------------------------------------------------------------- timing
    /// <summary>A random wait in this range before each invite, so it doesn't fire the same frame.</summary>
    public float DelayMin { get; set; } = 1.2f;
    public float DelayMax { get; set; } = 2.8f;

    /// <summary>Minimum gap between two invites.</summary>
    public float InviteSpacing { get; set; } = 1.5f;

    /// <summary>Seconds before the same player can be invited again.</summary>
    public int PlayerCooldown { get; set; } = 300;

    /// <summary>How long a sent invite holds a party slot while we wait for an answer.</summary>
    public int PendingSeconds { get; set; } = 60;

    // ---------------------------------------------------------------- party
    /// <summary>Stop sending invites once the party (plus pending invites) reaches this size.</summary>
    public int TargetPartySize { get; set; } = 8;

    /// <summary>Turn the auto-inviter off once the party is full, instead of just pausing.</summary>
    public bool StopWhenFull { get; set; }

    /// <summary>Remove party members who stay offline this long. Off unless you turn it on.</summary>
    public bool KickOffline { get; set; }
    public int KickOfflineMinutes { get; set; } = 5;

    /// <summary>Remove offline members even while auto-invite is off.</summary>
    public bool KickOfflineAlways { get; set; }

    /// <summary>Turn off after this many invites in a run (0 = no limit).</summary>
    public int MaxInvitesPerRun { get; set; }

    /// <summary>Turn off when you change zone.</summary>
    public bool StopOnZoneChange { get; set; }

    /// <summary>Remember whether it was running and pick up again after a restart.</summary>
    public bool RememberRunning { get; set; }
    public bool WasRunning { get; set; }

    // ---------------------------------------------------------------- answers
    /// <summary>Read the game's "declines the party invite" and "unable to invite" messages to free seats at once.</summary>
    public bool ReadInviteReplies { get; set; } = true;

    /// <summary>Stop inviting players who keep saying no, until the plugin reloads.</summary>
    public bool SkipDecliners { get; set; } = true;
    public int DeclineLimit { get; set; } = 2;

    // ---------------------------------------------------------------- zones
    /// <summary>Master switch for everything zone profiles do on their own.</summary>
    public bool ZoneProfiles { get; set; }

    // ---------------------------------------------------------------- feedback
    public bool EchoInvites { get; set; } = true;
    public bool EchoSkips { get; set; }
    public bool ChimeOnInvite { get; set; }

    /// <summary>Pop-up cards for invites, joins, leaves and a full party.</summary>
    public bool ShowToasts { get; set; } = true;
    public float ToastSeconds { get; set; } = 4.5f;

    /// <summary>Announce joins and leaves even while the auto-inviter is off.</summary>
    public bool PartyAlertsAlways { get; set; }

    /// <summary>A chime when someone accepts.</summary>
    public bool ChimeOnJoin { get; set; } = true;
    public int JoinChimeSound { get; set; } = 3;
    public int ChimeSound { get; set; } = 6;

    // ---------------------------------------------------------------- status bar
    public StatusBarMode StatusBar { get; set; } = StatusBarMode.Always;
    public bool StatusBarLocked { get; set; }
    public float StatusBarScale { get; set; } = 1f;
    public float StatusBarOpacity { get; set; } = 0.94f;
    public bool StatusBarCompact { get; set; }
    public bool ShowInServerBar { get; set; } = true;

    // ---------------------------------------------------------------- diagnostics
    public InviteMethod Method { get; set; } = InviteMethod.Auto;
    public bool LogChat { get; set; }

    /// <summary>The profiles in use, in list order.</summary>
    [JsonIgnore]
    public IEnumerable<InviteProfile> ActiveProfiles => Profiles.Where(p => ActiveProfileIds.Contains(p.Id));

    /// <summary>For tight spots: the profile's name, or how many are in use.</summary>
    [JsonIgnore]
    public string ActiveSummary => ActiveProfileIds.Count > 1
        ? $"{ActiveProfileIds.Count} profiles"
        : ActiveProfiles.FirstOrDefault()?.Name ?? "No profile";

    /// <summary>Every profile in use, quoted.</summary>
    [JsonIgnore]
    public string ActiveNames => string.Join(", ", ActiveProfiles.Select(p => $"\"{p.Name}\""));

    public bool IsActive(Guid id) => ActiveProfileIds.Contains(id);

    public bool IsOnlyActive(Guid id) => ActiveProfileIds.Count == 1 && ActiveProfileIds[0] == id;

    public void SetActive(ICollection<Guid> ids)
    {
        ActiveProfileIds = Profiles.Select(p => p.Id).Where(ids.Contains).ToList();
        ActiveProfileId = ActiveProfileIds.FirstOrDefault();
    }

    public void Sanitize()
    {
        Profiles ??= [];
        Profiles.RemoveAll(p => p is null);
        foreach (var p in Profiles) p.Sanitize();

        var fresh = Profiles.Count == 0;
        if (fresh)
        {
            Profiles.Add(ProfileTemplates.GeneralLfg());
            Profiles.Add(ProfileTemplates.OccultCrescent());
        }

        // Two profiles can't share an id, or picking one would pick both.
        var seen = new HashSet<Guid>();
        foreach (var p in Profiles)
            if (!seen.Add(p.Id)) { p.Id = Guid.NewGuid(); seen.Add(p.Id); }

        // Settings from before 0.4.0 only have the single id.
        // Both empty means every profile was taken out of use on purpose.
        var none = !fresh && ActiveProfileIds is not { Count: > 0 } && ActiveProfileId == Guid.Empty;
        SetActive(ActiveProfileIds is { Count: > 0 } ? ActiveProfileIds : [ActiveProfileId]);
        if (ActiveProfileIds.Count == 0 && !none)
            SetActive([Profiles[0].Id]);

        PlayerBlacklist = (PlayerBlacklist ?? []).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        DelayMin = Math.Clamp(DelayMin, 0f, 30f);
        DelayMax = Math.Clamp(DelayMax, DelayMin, 30f);
        InviteSpacing = Math.Clamp(InviteSpacing, 0.5f, 30f);
        PlayerCooldown = Math.Clamp(PlayerCooldown, 0, 3600);
        PendingSeconds = Math.Clamp(PendingSeconds, 10, 300);
        TargetPartySize = Math.Clamp(TargetPartySize, 2, 8);
        MaxInvitesPerRun = Math.Clamp(MaxInvitesPerRun, 0, 999);
        ChimeSound = Math.Clamp(ChimeSound, 1, 16);
        JoinChimeSound = Math.Clamp(JoinChimeSound, 1, 16);
        DeclineLimit = Math.Clamp(DeclineLimit, 1, 5);
        KickOfflineMinutes = Math.Clamp(KickOfflineMinutes, 1, 60);
        ToastSeconds = Math.Clamp(ToastSeconds, 2f, 15f);
        StatusBarScale = Math.Clamp(StatusBarScale, 0.6f, 2f);
        StatusBarOpacity = Math.Clamp(StatusBarOpacity, 0.2f, 1f);
    }
}
