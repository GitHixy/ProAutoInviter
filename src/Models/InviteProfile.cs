using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Text;

namespace ProAutoInviter.Models;

/// <summary>
/// A named set of rules: which channels to listen to, which words make a message a party
/// request, and which words rule it out no matter what.
/// </summary>
public sealed class InviteProfile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "New profile";

    /// <summary>Any of these (or all, with <see cref="MatchAll"/>) makes a message a request.</summary>
    public List<string> Keywords { get; set; } = [];

    /// <summary>A message containing any of these is never acted on, even when a keyword matched.</summary>
    public List<string> BlockedWords { get; set; } = [];

    public HashSet<XivChatType> Channels { get; set; } = [];

    /// <summary>"lfg" matches "LFG!" but not "lfgroup". Off: matches anywhere inside a word.</summary>
    public bool WholeWords { get; set; } = true;

    /// <summary>Every keyword has to appear, not just one.</summary>
    public bool MatchAll { get; set; }

    public bool CaseSensitive { get; set; }

    /// <summary>Ignore messages longer than this many characters (0 = no limit). Long ones are usually ads.</summary>
    public int MaxMessageLength { get; set; }

    /// <summary>Territories this profile belongs to, for zone profiles.</summary>
    public List<uint> Zones { get; set; } = [];

    /// <summary>Start auto-invite when entering one of <see cref="Zones"/>.</summary>
    public bool StartInZone { get; set; }

    /// <summary>Stop auto-invite when leaving them.</summary>
    public bool StopOnLeave { get; set; }

    public InviteProfile Clone(string? name = null) => new()
    {
        Id = Guid.NewGuid(),
        Name = name ?? Name,
        Keywords = [.. Keywords],
        BlockedWords = [.. BlockedWords],
        Channels = [.. Channels],
        WholeWords = WholeWords,
        MatchAll = MatchAll,
        CaseSensitive = CaseSensitive,
        MaxMessageLength = MaxMessageLength,
        // Two profiles can't own the same zone, so a copy starts without any.
        Zones = [],
        StartInZone = StartInZone,
        StopOnLeave = StopOnLeave,
    };

    public void Sanitize()
    {
        if (Id == Guid.Empty) Id = Guid.NewGuid();
        Name = string.IsNullOrWhiteSpace(Name) ? "Profile" : Name.Trim();
        Keywords = (Keywords ?? []).Where(k => !string.IsNullOrWhiteSpace(k)).Select(k => k.Trim()).Distinct().ToList();
        BlockedWords = (BlockedWords ?? []).Where(k => !string.IsNullOrWhiteSpace(k)).Select(k => k.Trim()).Distinct().ToList();
        Channels ??= [];
        Channels.RemoveWhere(c => !ChatChannels.IsKnown(c));
        MaxMessageLength = Math.Clamp(MaxMessageLength, 0, 500);
        Zones = (Zones ?? []).Where(z => z != 0).Distinct().ToList();
    }
}

/// <summary>Ready-made starting points, offered when creating a profile.</summary>
public static class ProfileTemplates
{
    public static InviteProfile GeneralLfg() => new()
    {
        Name = "General LFG",
        Keywords = ["lfg", "lfp", "lf party", "looking for group", "looking for party", "inv me", "inv pls", "invite me", "inv please", "need party"],
        BlockedWords = ["wts", "wtb", "selling", "carry", "gil", "discord.gg"],
        Channels = [XivChatType.Say, XivChatType.Shout, XivChatType.Yell],
    };

    public static InviteProfile OccultCrescent() => new()
    {
        Name = "Occult Crescent - CEs & FATEs",
        Keywords = ["lfg", "lfp", "lf ce", "lf fate", "ce party", "fate party", "inv", "inv pls", "inv me", "invite me"],
        BlockedWords = ["tower", "forked", "ft", "raid", "wts", "wtb"],
        Channels = [XivChatType.Say, XivChatType.Shout, XivChatType.Yell],
        MaxMessageLength = 120,
        // South Horn.
        Zones = [1252],
    };

    public static InviteProfile ForkedTower() => new()
    {
        Name = "Forked Tower",
        Keywords = ["tower", "forked", "ft"],
        MatchAll = false,
        BlockedWords = ["wts", "wtb", "carry"],
        Channels = [XivChatType.Say, XivChatType.Shout, XivChatType.Yell],
    };

    public static InviteProfile FreeCompany() => new()
    {
        Name = "Free Company",
        Keywords = ["inv", "invite", "party", "lfg", "anyone"],
        Channels = [XivChatType.FreeCompany],
        WholeWords = true,
    };

    public static InviteProfile Tells() => new()
    {
        Name = "Tells only",
        Keywords = ["inv", "invite", "party", "lfg", "pls", "please"],
        Channels = [XivChatType.TellIncoming],
    };

    public static readonly (string Label, string Blurb, Func<InviteProfile> Make)[] All =
    [
        ("General LFG", "Say, Shout and Yell: lfg, inv me, looking for party...", GeneralLfg),
        ("Occult Crescent", "CEs and FATEs, with tower runs blocked out", OccultCrescent),
        ("Forked Tower", "Only the people asking for the tower", ForkedTower),
        ("Free Company", "Your FC mates asking for an invite", FreeCompany),
        ("Tells only", "Whoever whispers you for an invite", Tells),
        ("Empty", "Start from scratch", () => new InviteProfile { Name = "New profile", Channels = [XivChatType.Say, XivChatType.Shout] }),
    ];
}
