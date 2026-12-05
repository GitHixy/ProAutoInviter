using System.Collections.Generic;
using ProAutoInviter.UI;

namespace ProAutoInviter.Inviting;

public enum ToastKind
{
    Invited,
    Joined,
    Left,
    PartyFull,
    Resumed,
    Started,
    Stopped,
    Failed,
    Declined,
    Profile,
}

public sealed class Toast
{
    public required ToastKind Kind { get; init; }
    public required string Title { get; init; }
    public required string Subtitle { get; init; }
    public string World { get; init; } = string.Empty;
    public required float Born { get; init; }
    public int Id { get; init; }
}

/// <summary>The cards waiting to be drawn by the overlay. Oldest first, a handful at most.</summary>
public sealed class ToastFeed
{
    public const int MaxVisible = 5;

    private readonly List<Toast> toasts = [];
    private int nextId;

    public IReadOnlyList<Toast> Items => toasts;

    public void Push(ToastKind kind, string title, string subtitle, string world = "")
    {
        toasts.Add(new Toast { Kind = kind, Title = title, Subtitle = subtitle, World = world, Born = Theme.Time, Id = nextId++ });
        while (toasts.Count > MaxVisible)
            toasts.RemoveAt(0);
    }

    public void Expire(float lifetime)
    {
        var now = Theme.Time;
        toasts.RemoveAll(t => now - t.Born > lifetime);
    }

    public void Clear() => toasts.Clear();
}
