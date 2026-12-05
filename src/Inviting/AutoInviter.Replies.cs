using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Chat;
using Dalamud.Game.Text;

namespace ProAutoInviter.Inviting;

/// <summary>
/// Reads the game's own answers to our invites: "X declines the party invite" and the
/// "Unable to invite..." family. Matched by message id, so it works in every client language.
/// </summary>
public sealed partial class AutoInviter
{
    /// <summary>"&lt;player&gt; declines the party invite."</summary>
    private const uint DeclinedMessage = 62;

    /// <summary>Invites the game turned down right away, and how to say why.</summary>
    private static readonly Dictionary<uint, string> RefusedMessages = new()
    {
        [321] = "the game couldn't send the invite",
        [470] = "the game couldn't send the invite",
        [327] = "already invited to another party",
        [329] = "the party is full",
        [334] = "their status is set to Busy",
        [943] = "they're using the Party Finder",
        [944] = "they're using the Party Finder",
        [3027] = "the game couldn't find them",
    };

    /// <summary>A refusal this long after an invite is taken to be about that invite.</summary>
    private const double RefusalWindow = 6;

    private readonly Dictionary<string, int> declines = new(StringComparer.OrdinalIgnoreCase);
    private (string Key, string Name, string World, double At) lastSent = (string.Empty, string.Empty, string.Empty, double.NegativeInfinity);

    /// <summary>How many times each player said no since the plugin loaded.</summary>
    public IReadOnlyDictionary<string, int> Declines => declines;

    private void OnLogMessage(ILogMessage message)
    {
        if (!Config.ReadInviteReplies) return;

        try
        {
            if (message.LogMessageId == DeclinedMessage)
                OnDeclined(message);
            else if (RefusedMessages.TryGetValue(message.LogMessageId, out var why))
                OnRefused(why);
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Error reading log message {Id}", message.LogMessageId);
        }
    }

    private void OnDeclined(ILogMessage message)
    {
        if (!TryReadPlayer(message, out var name, out var world)) return;

        var key = PartyState.Key(name, world);
        if (world == 0)
        {
            // Only a name to go on: match it against the invites we sent.
            var prefix = name + "@";
            key = pending.Keys.Concat(lastInvited.Keys).FirstOrDefault(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) ?? key;
            if (uint.TryParse(key[(key.LastIndexOf('@') + 1)..], out var parsed)) world = parsed;
        }

        var worldName = PartyState.WorldName(world);

        // Only invites we sent count: someone declining another member's invite isn't our business.
        var ours = pending.Remove(key) || lastInvited.ContainsKey(key);
        if (!ours) return;

        declines[key] = declines.TryGetValue(key, out var n) ? n + 1 : 1;
        var count = declines[key];
        var benched = Config.SkipDecliners && count >= Config.DeclineLimit;

        Stats.Declined++;
        Record(ActivityKind.Declined, name, worldName, XivChatType.None, string.Empty,
            benched ? "declined, won't be invited again this session" : "declined, seat freed");
        Toasts.Push(ToastKind.Declined, name,
            benched ? "Declined again · won't be invited again" : $"Declined your invite · seat freed", worldName);
        Plugin.Log.Info("{Name}@{World} declined the invite ({Count}x)", name, worldName, count);
    }

    private void OnRefused(string why)
    {
        if (plugin.Now - lastSent.At > RefusalWindow || lastSent.Key.Length == 0) return;

        var (key, name, world, _) = lastSent;
        lastSent = (string.Empty, string.Empty, string.Empty, double.NegativeInfinity);
        if (!pending.Remove(key)) return;

        Stats.Invited = Math.Max(0, Stats.Invited - 1);
        Stats.Failed++;
        Record(ActivityKind.Failed, name, world, XivChatType.None, string.Empty, $"invite didn't go through: {why}");
        Toasts.Push(ToastKind.Failed, name, $"Invite didn't go through · {why}", world);
        Plugin.Log.Info("Invite to {Name}@{World} didn't go through: {Why}", name, world, why);
    }

    /// <summary>The player named in a log message: its entities first, then its text parameters.</summary>
    private static bool TryReadPlayer(ILogMessage message, out string name, out uint world)
    {
        var self = Plugin.PlayerState.CharacterName;
        foreach (var entity in new[] { message.SourceEntity, message.TargetEntity })
        {
            if (entity is null || !entity.IsPlayer) continue;
            var n = entity.Name.ExtractText();
            if (n.Length == 0 || string.Equals(n, self, StringComparison.OrdinalIgnoreCase)) continue;
            name = n;
            world = entity.HomeWorldId;
            return true;
        }

        for (var i = 0; i < message.ParameterCount; i++)
        {
            if (!message.TryGetStringParameter(i, out var text)) continue;
            var n = text.ExtractText().Trim();
            if (n.Length == 0 || !n.Contains(' ') || string.Equals(n, self, StringComparison.OrdinalIgnoreCase)) continue;
            name = n;
            world = 0;
            return true;
        }

        name = string.Empty;
        world = 0;
        return false;
    }
}
