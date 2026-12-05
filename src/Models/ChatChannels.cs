using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Text;

namespace ProAutoInviter.Models;

/// <summary>One chat channel ProAutoInviter can listen to.</summary>
public readonly record struct ChatChannel(XivChatType Type, string Label, string Group, string Short);

/// <summary>
/// The channels worth listening to for party requests. Party and alliance chat are left out on
/// purpose: whoever writes there is already grouped with you.
/// </summary>
public static class ChatChannels
{
    public const string Public = "Public";
    public const string Direct = "Direct & groups";
    public const string Linkshells = "Linkshells";
    public const string CrossWorld = "Cross-world Linkshells";

    public static readonly ChatChannel[] All =
    [
        new(XivChatType.Say, "Say", Public, "S"),
        new(XivChatType.Shout, "Shout", Public, "SH"),
        new(XivChatType.Yell, "Yell", Public, "Y"),
        new(XivChatType.NoviceNetwork, "Novice Network", Public, "NN"),

        new(XivChatType.TellIncoming, "Tells", Direct, "T"),
        new(XivChatType.FreeCompany, "Free Company", Direct, "FC"),
        new(XivChatType.PvPTeam, "PvP Team", Direct, "PVP"),

        new(XivChatType.Ls1, "Linkshell 1", Linkshells, "LS1"),
        new(XivChatType.Ls2, "Linkshell 2", Linkshells, "LS2"),
        new(XivChatType.Ls3, "Linkshell 3", Linkshells, "LS3"),
        new(XivChatType.Ls4, "Linkshell 4", Linkshells, "LS4"),
        new(XivChatType.Ls5, "Linkshell 5", Linkshells, "LS5"),
        new(XivChatType.Ls6, "Linkshell 6", Linkshells, "LS6"),
        new(XivChatType.Ls7, "Linkshell 7", Linkshells, "LS7"),
        new(XivChatType.Ls8, "Linkshell 8", Linkshells, "LS8"),

        new(XivChatType.CrossLinkShell1, "CWLS 1", CrossWorld, "CW1"),
        new(XivChatType.CrossLinkShell2, "CWLS 2", CrossWorld, "CW2"),
        new(XivChatType.CrossLinkShell3, "CWLS 3", CrossWorld, "CW3"),
        new(XivChatType.CrossLinkShell4, "CWLS 4", CrossWorld, "CW4"),
        new(XivChatType.CrossLinkShell5, "CWLS 5", CrossWorld, "CW5"),
        new(XivChatType.CrossLinkShell6, "CWLS 6", CrossWorld, "CW6"),
        new(XivChatType.CrossLinkShell7, "CWLS 7", CrossWorld, "CW7"),
        new(XivChatType.CrossLinkShell8, "CWLS 8", CrossWorld, "CW8"),
    ];

    public static readonly string[] Groups = [Public, Direct, Linkshells, CrossWorld];

    private static readonly Dictionary<XivChatType, ChatChannel> ByType = All.ToDictionary(c => c.Type);

    public static bool IsKnown(XivChatType type) => ByType.ContainsKey(type);

    public static string Label(XivChatType type) => ByType.TryGetValue(type, out var c) ? c.Label : type.ToString();

    public static string Short(XivChatType type) => ByType.TryGetValue(type, out var c) ? c.Short : "?";
}
