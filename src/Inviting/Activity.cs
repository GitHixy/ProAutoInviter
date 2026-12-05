using System;
using System.Collections.Generic;
using Dalamud.Game.Text;

namespace ProAutoInviter.Inviting;

public enum ActivityKind
{
    /// <summary>An invite went out.</summary>
    Invited,
    /// <summary>Matched and waiting for its delay.</summary>
    Queued,
    /// <summary>Someone we invited is now in the party.</summary>
    Joined,
    /// <summary>Someone said no to an invite.</summary>
    Declined,
    /// <summary>Someone left the party.</summary>
    Left,
    /// <summary>A keyword matched but a blocked word ruled it out.</summary>
    Blocked,
    /// <summary>Matched, but something else held it back (cooldown, party full, blacklist...).</summary>
    Skipped,
    /// <summary>The game refused the invite.</summary>
    Failed,
    /// <summary>Started, stopped, profile switched...</summary>
    Info,
}

public sealed record ActivityEntry(
    DateTime Time,
    ActivityKind Kind,
    string Player,
    string World,
    XivChatType Channel,
    string Message,
    string Detail);

/// <summary>The most recent things the auto-inviter did, newest last, for the feed and the dashboard.</summary>
public sealed class ActivityFeed
{
    public const int Capacity = 300;

    private readonly LinkedList<ActivityEntry> entries = new();

    public int Revision { get; private set; }
    public int Count => entries.Count;

    public IEnumerable<ActivityEntry> Entries => entries;

    public void Add(ActivityEntry entry)
    {
        entries.AddLast(entry);
        while (entries.Count > Capacity)
            entries.RemoveFirst();
        Revision++;
    }

    public void Clear()
    {
        entries.Clear();
        Revision++;
    }

    /// <summary>Newest first, up to <paramref name="max"/> entries.</summary>
    public IEnumerable<ActivityEntry> Latest(int max)
    {
        var node = entries.Last;
        for (var i = 0; i < max && node is not null; i++, node = node.Previous)
            yield return node.Value;
    }
}

/// <summary>Counters for the current run (reset each time it's started).</summary>
public sealed class RunStats
{
    public int Seen;
    public int Matched;
    public int Invited;
    public int Joined;
    public int Blocked;
    public int Skipped;
    public int Failed;
    public int Declined;
    public DateTime? StartedAt;

    public void Reset()
    {
        Seen = Matched = Invited = Joined = Blocked = Skipped = Failed = Declined = 0;
        StartedAt = null;
    }
}
