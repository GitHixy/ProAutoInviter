using System;
using Dalamud.Game.ClientState.Objects.SubKinds;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Lumina.Text.ReadOnly;

namespace ProAutoInviter.Inviting;

/// <summary>
/// Finds the character id behind a chat sender. Invites inside instanced areas (the Occult
/// Crescent, Bozja, Eureka) need it, and the chat event only gives a name and a world.
///
/// Two sources, tried in order: the player's character when they're near enough to be loaded,
/// then the game's own chat log, which keeps the sender id of every line (it's how right-click
/// → Invite works from the chat window).
/// </summary>
public static class SenderResolver
{
    /// <summary>Nearby player with this name and home world, if loaded.</summary>
    public static unsafe (ulong ContentId, uint EntityId) FromObjectTable(string name, uint world)
    {
        try
        {
            foreach (var obj in Plugin.ObjectTable.PlayerObjects)
            {
                if (obj is not IPlayerCharacter pc) continue;
                if (pc.HomeWorld.RowId != world) continue;
                if (!string.Equals(pc.Name.TextValue, name, StringComparison.OrdinalIgnoreCase)) continue;

                var character = (Character*)pc.Address;
                return (character == null ? 0 : character->ContentId, pc.EntityId);
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Object table lookup failed for {Name}", name);
        }

        return (0, 0);
    }

    /// <summary>The number of lines the chat log holds right now: the next line gets this index.</summary>
    public static unsafe int CurrentLogCount()
    {
        try
        {
            var log = RaptureLogModule.Instance();
            return log == null ? -1 : log->LogMessageCount;
        }
        catch
        {
            return -1;
        }
    }

    /// <summary>
    /// Looks through the chat log's sender records for a line written by <paramref name="name"/>
    /// at or after <paramref name="fromIndex"/>, and returns its content id. Every candidate is
    /// confirmed against the line's sender name, so a wrong index can never pick the wrong player.
    /// </summary>
    public static unsafe ulong FromChatLog(string name, int fromIndex)
    {
        if (fromIndex < 0) return 0;

        try
        {
            var log = RaptureLogModule.Instance();
            if (log == null || log->MsgSourceArray == null) return 0;

            var overflow = log->GetLogMessageOverflow();
            for (var i = log->MsgSourceArrayLength - 1; i >= 0; i--)
            {
                var source = log->MsgSourceArray[i];
                if (source.ContentId == 0) continue;
                if (source.LogMessageIndex < fromIndex - 2) continue;

                if (SenderIs(log, source.LogMessageIndex, name) || (overflow > 0 && SenderIs(log, source.LogMessageIndex - overflow, name)))
                    return source.ContentId;
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Chat log lookup failed for {Name}", name);
        }

        return 0;
    }

    private static unsafe bool SenderIs(RaptureLogModule* log, int index, string name)
    {
        if (index < 0) return false;
        if (!log->GetLogMessageDetail(index, out var sender, out _, out _, out _, out _, out _)) return false;
        var text = new ReadOnlySeString(sender).ExtractText();
        return text.Contains(name, StringComparison.OrdinalIgnoreCase);
    }
}
