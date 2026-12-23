using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Text;
using ProAutoInviter.Models;

namespace ProAutoInviter.Inviting;

/// <summary>
/// The profiles in use. Several can listen at once, each with its own keywords, blocked words
/// and channels: a message is invited when at least one of them says so.
/// </summary>
public sealed partial class AutoInviter
{
    private readonly Dictionary<Guid, KeywordMatcher> matchers = [];

    /// <summary>The compiled rules of a profile, rebuilt when it changes.</summary>
    public KeywordMatcher MatcherFor(InviteProfile profile)
    {
        if (!matchers.TryGetValue(profile.Id, out var matcher) || matcher.Signature != KeywordMatcher.SignatureOf(profile))
            matchers[profile.Id] = matcher = new KeywordMatcher(profile);
        return matcher;
    }

    /// <summary>Why a profile can't invite anyone as it is, or null when it can.</summary>
    public static string? ProblemWith(InviteProfile profile)
    {
        if (profile.Keywords.Count == 0) return $"\"{profile.Name}\" has no keywords yet.";
        if (profile.Channels.Count == 0) return $"\"{profile.Name}\" doesn't listen to any channel yet.";
        return null;
    }

    /// <summary>Why it can't start, or null when it can. One working profile is enough.</summary>
    public string? CannotStartReason()
    {
        string? first = null;
        foreach (var profile in Config.ActiveProfiles)
        {
            var problem = ProblemWith(profile);
            if (problem is null) return null;
            first ??= problem;
        }

        return first ?? "No profile is in use.";
    }

    /// <summary>Use this profile and no other.</summary>
    public void UseProfile(InviteProfile profile) => SetProfiles([profile.Id]);

    /// <summary>Add a profile to the ones in use, or take it out. With none left it stops.</summary>
    public void SetInUse(InviteProfile profile, bool inUse)
        => SetProfiles(inUse
            ? [.. Config.ActiveProfileIds, profile.Id]
            : Config.ActiveProfileIds.Where(id => id != profile.Id));

    /// <summary>Deletes a profile, taking it out of use first.</summary>
    public void DeleteProfile(InviteProfile profile)
    {
        if (Config.Profiles.Count <= 1 || !Config.Profiles.Contains(profile)) return;
        SetInUse(profile, false);
        Config.Profiles.Remove(profile);
        matchers.Remove(profile.Id);
        plugin.ConfigService.Save();
    }

    /// <summary>Changing profiles keeps it running, but people queued by one no longer in use are dropped.</summary>
    private void SetProfiles(IEnumerable<Guid> ids)
    {
        var wanted = ids.ToHashSet();
        wanted.IntersectWith(Config.Profiles.Select(p => p.Id));
        if (wanted.SetEquals(Config.ActiveProfileIds)) return;

        Config.SetActive(wanted);
        plugin.ConfigService.Save();
        queue.RemoveAll(c => !wanted.Contains(c.ProfileId));
        AddInfo(wanted.Count == 0 ? "No profile in use" : $"{(wanted.Count == 1 ? "Profile" : "Profiles")}: {Config.ActiveNames}");

        if (Running && CannotStartReason() is { } problem)
            Stop(problem.TrimEnd('.'));
    }

    /// <summary>
    /// Runs a message past every profile in use that listens to its channel. The first that would
    /// invite wins; failing that, the first that matched but held it back explains why. Null when
    /// none of them listens there.
    /// </summary>
    private (InviteProfile Profile, MatchResult Result)? Judge(XivChatType channel, string text)
    {
        (InviteProfile Profile, MatchResult Result)? best = null;
        foreach (var profile in Config.ActiveProfiles)
        {
            if (!profile.Channels.Contains(channel)) continue;

            var result = MatcherFor(profile).Evaluate(text);
            if (result.Invites) return (profile, result);
            if (best is null || (result.Matched && !best.Value.Result.Matched))
                best = (profile, result);
        }

        return best;
    }

    /// <summary>Names the profile behind a decision, only when there's more than one it could be.</summary>
    private string By(string profileName)
        => Config.ActiveProfileIds.Count > 1 ? $" · {profileName}" : string.Empty;
}
