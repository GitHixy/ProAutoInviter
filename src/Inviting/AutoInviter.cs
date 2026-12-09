using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Chat;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Info;
using ProAutoInviter.Models;

namespace ProAutoInviter.Inviting;

/// <summary>What the auto-inviter is doing right now, for the status bar and the dashboard.</summary>
public enum InviterState
{
    Off,
    Listening,
    Inviting,
    PartyFull,
    NotLeader,
    Unavailable,
    /// <summary>A loading screen: still listening, invites go out once it's over.</summary>
    Loading,
}

/// <summary>A player whose message matched, waiting for their invite to go out.</summary>
public sealed class Candidate
{
    public required string Name { get; init; }
    public required uint WorldId { get; init; }
    public required string WorldName { get; init; }
    public required XivChatType Channel { get; init; }
    public required string Message { get; init; }
    public required string Keyword { get; init; }
    public required double SeenAt { get; init; }
    public required double DueAt { get; init; }
    public required int LogIndex { get; init; }
    public ulong ContentId { get; set; }
    public uint EntityId { get; set; }

    public string Key => PartyState.Key(Name, WorldId);
}

/// <summary>
/// The heart of the plugin: reads chat, decides who to invite and sends the invites, one at
/// a time and never faster than the configured pace.
/// </summary>
public sealed partial class AutoInviter : IDisposable
{
    /// <summary>A queued player whose invite couldn't go out for this long is dropped.</summary>
    private const double StaleAfter = 45;

    private readonly Plugin plugin;
    private readonly Random random = new();
    private readonly List<Candidate> queue = [];
    private readonly Dictionary<string, double> lastInvited = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (double Expires, string Name, string World)> pending = new(StringComparer.OrdinalIgnoreCase);

    private KeywordMatcher? matcher;
    private double nextInviteAt;
    private Dictionary<string, PartyMemberInfo> members = new(StringComparer.OrdinalIgnoreCase);
    private double nextMemberRefresh;
    private double membersSettleAt;

    /// <summary>The last frame a loading screen was up.</summary>
    private double lastLoadingAt = double.NegativeInfinity;
    /// <summary>
    /// The last hold the user was told about (party full, not leader) or the running state after it.
    /// Short pauses like loading a zone don't overwrite it, so coming back from one doesn't repeat the pop-up.
    /// </summary>
    private InviterState lastState = InviterState.Off;

    public bool Running { get; private set; }
    public InviterState State { get; private set; } = InviterState.Off;

    /// <summary>Why invites are on hold, in words, or null when they aren't.</summary>
    public string? HoldReason { get; private set; }

    public PartySnapshot Party { get; private set; } = new(1, false, true, false);
    public RunStats Stats { get; } = new();
    public ActivityFeed Feed { get; } = new();

    public IReadOnlyList<Candidate> Queue => queue;

    /// <summary>Pop-up cards for the overlay: invites, joins, leaves, party full.</summary>
    public ToastFeed Toasts { get; } = new();

    /// <summary>When the party last grew or shrank, and which way, for the status bar's pips.</summary>
    public double LastJoinAt { get; private set; } = double.NegativeInfinity;
    public double LastLeaveAt { get; private set; } = double.NegativeInfinity;
    public int PendingCount => pending.Count;

    /// <summary>The last invite that went out, for the status bar's flash.</summary>
    public double LastInviteAt { get; private set; } = double.NegativeInfinity;

    /// <summary>How the most recent invite was sent, for Diagnostics.</summary>
    public string LastMethod { get; private set; } = "-";

    private Configuration Config => plugin.Configuration;

    public AutoInviter(Plugin plugin)
    {
        this.plugin = plugin;
        Plugin.ChatGui.ChatMessage += OnChatMessage;
        Plugin.ChatGui.LogMessage += OnLogMessage;
        HookConfirmations();
    }

    public void Dispose()
    {
        Plugin.ChatGui.ChatMessage -= OnChatMessage;
        Plugin.ChatGui.LogMessage -= OnLogMessage;
        UnhookConfirmations();
    }

    // ------------------------------------------------------------------
    // Start / stop
    // ------------------------------------------------------------------

    /// <summary>The compiled rules of the active profile, rebuilt when it changes.</summary>
    public KeywordMatcher? Matcher
    {
        get
        {
            var profile = Config.ActiveProfile;
            if (profile is null) return null;
            if (matcher is null || matcher.Signature != KeywordMatcher.SignatureOf(profile))
                matcher = new KeywordMatcher(profile);
            return matcher;
        }
    }

    /// <summary>Why it can't start, or null when it can.</summary>
    public string? CannotStartReason()
    {
        var profile = Config.ActiveProfile;
        if (profile is null) return "There's no profile to use.";
        if (profile.Keywords.Count == 0) return $"\"{profile.Name}\" has no keywords yet.";
        if (profile.Channels.Count == 0) return $"\"{profile.Name}\" doesn't listen to any channel yet.";
        return null;
    }

    public bool Start(bool quiet = false)
    {
        if (Running) return true;

        var problem = CannotStartReason();
        if (problem is not null)
        {
            Plugin.ChatGui.PrintError($"Can't start: {problem} Open /pai to fix it.", "ProAutoInviter");
            return false;
        }

        Running = true;
        Stats.Reset();
        Stats.StartedAt = DateTime.Now;
        queue.Clear();
        nextInviteAt = 0;

        var profile = Config.ActiveProfile!;
        AddInfo($"Started with \"{profile.Name}\"");
        Toasts.Push(ToastKind.Started, "Auto-invite on", profile.Name);
        lastState = InviterState.Listening;
        Plugin.Log.Info("Auto-invite started with profile {Profile}", profile.Name);
        if (!quiet)
            Plugin.ChatGui.Print($"Auto-invite on, using \"{profile.Name}\".", "ProAutoInviter");

        RememberRunning();
        return true;
    }

    public void Stop(string? reason = null, bool quiet = false)
    {
        if (!Running) return;

        Running = false;
        State = InviterState.Off;
        HoldReason = null;
        queue.Clear();

        AddInfo(reason is null ? "Stopped" : $"Stopped: {reason}");
        Toasts.Push(ToastKind.Stopped, "Auto-invite off", reason is null ? "Stopped by you" : Capitalize(reason));
        lastState = InviterState.Off;
        Plugin.Log.Info("Auto-invite stopped{Reason}", reason is null ? string.Empty : $" ({reason})");
        if (!quiet)
            Plugin.ChatGui.Print(reason is null ? "Auto-invite off." : $"Auto-invite off: {reason}.", "ProAutoInviter");

        RememberRunning();
    }

    public void Toggle()
    {
        if (Running) Stop();
        else Start();
    }

    private void RememberRunning()
    {
        if (!Config.RememberRunning) return;
        Config.WasRunning = Running;
        plugin.ConfigService.Save();
    }

    /// <summary>Switching profile keeps it running, but people queued under the old rules are dropped.</summary>
    public void UseProfile(InviteProfile profile)
    {
        if (Config.ActiveProfileId == profile.Id) return;
        Config.ActiveProfileId = profile.Id;
        plugin.ConfigService.Save();
        queue.Clear();
        AddInfo($"Profile: \"{profile.Name}\"");

        if (Running && CannotStartReason() is { } problem)
            Stop(problem.TrimEnd('.'));
    }

    public void OnTerritoryChanged(uint territory)
    {
        // A teleport inside the same zone (an aetheryte in the Occult Crescent, say) isn't a zone change:
        // keep the queue and the invites waiting for an answer, and don't stop.
        if (territory != 0 && territory == lastZone)
        {
            membersSettleAt = Math.Max(membersSettleAt, plugin.Now + 3);
            return;
        }

        queue.Clear();
        pending.Clear();
        // Party lists flicker while the new zone loads; don't read that as people leaving.
        membersSettleAt = plugin.Now + 4;
        if (Running && Config.StopOnZoneChange)
            Stop("you changed zone");
    }

    public void ClearHistory()
    {
        lastInvited.Clear();
        pending.Clear();
        declines.Clear();
        AddInfo("Invite cooldowns and declines cleared");
    }

    // ------------------------------------------------------------------
    // Chat
    // ------------------------------------------------------------------

    private void OnChatMessage(IHandleableChatMessage message)
    {
        try
        {
            if (!Running) return;
            HandleMessage(message.LogKind, message.SourceKind, message.Sender, message.Message);
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Error reading a chat message");
        }
    }

    private void HandleMessage(XivChatType channel, XivChatRelationKind sourceKind, SeString sender, SeString body)
    {
        var profile = Config.ActiveProfile;
        var rules = Matcher;
        if (profile is null || rules is null || !profile.Channels.Contains(channel)) return;
        if (sourceKind == XivChatRelationKind.LocalPlayer) return;

        if (!TryReadSender(sender, out var name, out var worldId, out var worldName)) return;
        if (IsSelf(name, worldId)) return;

        var text = body.TextValue;
        Stats.Seen++;

        var result = rules.Evaluate(text);
        if (Config.LogChat)
            Plugin.Log.Debug("[{Channel}] {Name}@{World}: {Text} -> {Result}", ChatChannels.Short(channel), name, worldName, text,
                result.Matched ? result.BlockedBy is not null ? $"blocked by '{result.BlockedBy}'" : $"matched '{result.Keyword}'" : "no match");

        if (!result.Matched) return;
        Stats.Matched++;

        var now = plugin.Now;
        if (result.BlockedBy is not null)
        {
            Stats.Blocked++;
            Record(ActivityKind.Blocked, name, worldName, channel, text, $"\"{result.BlockedBy}\" is blocked");
            return;
        }

        if (result.Reason is not null)
        {
            Skip(name, worldName, channel, text, result.Reason);
            return;
        }

        if (IsBlacklisted(name, worldName))
        {
            Skip(name, worldName, channel, text, "on your player blacklist");
            return;
        }

        if (Config.SameWorldOnly && worldId != Plugin.PlayerState.HomeWorld.RowId)
        {
            Skip(name, worldName, channel, text, "from another world");
            return;
        }

        var key = PartyState.Key(name, worldId);
        if (members.ContainsKey(key)) return;
        if (queue.Any(c => string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase))) return;

        if (Config.SkipDecliners && declines.TryGetValue(key, out var declined) && declined >= Config.DeclineLimit)
        {
            Skip(name, worldName, channel, text, declined == 1 ? "declined your invite" : $"declined {declined} invites");
            return;
        }

        if (pending.ContainsKey(key))
        {
            Skip(name, worldName, channel, text, "already has an invite waiting");
            return;
        }

        if (Config.PlayerCooldown > 0 && lastInvited.TryGetValue(key, out var at) && now - at < Config.PlayerCooldown)
        {
            Skip(name, worldName, channel, text, $"invited {FormatAgo(now - at)} ago");
            return;
        }

        var delay = Config.DelayMin + random.NextDouble() * Math.Max(0, Config.DelayMax - Config.DelayMin);
        queue.Add(new Candidate
        {
            Name = name,
            WorldId = worldId,
            WorldName = worldName,
            Channel = channel,
            Message = text,
            Keyword = result.Keyword ?? string.Empty,
            SeenAt = now,
            DueAt = now + delay,
            LogIndex = SenderResolver.CurrentLogCount(),
        });
        Plugin.Log.Debug("Queued {Name}@{World} (matched '{Keyword}'), invite in {Delay:0.0}s", name, worldName, result.Keyword, delay);
    }

    private static bool TryReadSender(SeString sender, out string name, out uint worldId, out string worldName)
    {
        var player = sender.Payloads.OfType<PlayerPayload>().FirstOrDefault();
        if (player is not null && !string.IsNullOrWhiteSpace(player.PlayerName))
        {
            name = player.PlayerName;
            worldId = player.World.RowId;
            worldName = player.World.ValueNullable?.Name.ExtractText() ?? string.Empty;
            return true;
        }

        // Players on your own world sometimes come without a payload: plain name, your world.
        var text = KeywordMatcher.Normalize(sender.TextValue).Trim();
        var start = 0;
        while (start < text.Length && !char.IsLetter(text[start])) start++;
        text = text[start..].Trim();

        name = text;
        worldId = Plugin.PlayerState.CurrentWorld.RowId;
        worldName = Plugin.PlayerState.CurrentWorld.ValueNullable?.Name.ExtractText() ?? string.Empty;
        return text.Contains(' ') && text.Length <= 32;
    }

    private static bool IsSelf(string name, uint worldId)
        => string.Equals(name, Plugin.PlayerState.CharacterName, StringComparison.OrdinalIgnoreCase)
           && worldId == Plugin.PlayerState.HomeWorld.RowId;

    public bool IsBlacklisted(string name, string worldName)
    {
        foreach (var entry in Config.PlayerBlacklist)
        {
            var at = entry.IndexOf('@');
            if (at < 0)
            {
                if (string.Equals(entry, name, StringComparison.OrdinalIgnoreCase)) return true;
            }
            else if (string.Equals(entry[..at].Trim(), name, StringComparison.OrdinalIgnoreCase)
                     && string.Equals(entry[(at + 1)..].Trim(), worldName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private void Skip(string name, string world, XivChatType channel, string text, string why)
    {
        Stats.Skipped++;
        Record(ActivityKind.Skipped, name, world, channel, text, why);
    }

    // ------------------------------------------------------------------
    // Frame
    // ------------------------------------------------------------------

    public void Update(double now)
    {
        Party = PartyState.Read();

        if (now >= nextMemberRefresh)
        {
            nextMemberRefresh = now + 0.5;
            RefreshMembers(now);
            TrackPending(now);
            CheckOffline(now);
        }

        if (!Running)
        {
            State = InviterState.Off;
            HoldReason = null;
            return;
        }

        var loading = IsLoading();
        if (loading) lastLoadingAt = now;

        // Chat keeps coming in during a loading screen: keep finding out who wrote it.
        ResolveIds(now);

        var unavailable = Unavailable();
        if (unavailable is not null)
        {
            Hold(InviterState.Unavailable, unavailable);
            return;
        }

        // Still listening while it loads. The party list flickers for a few seconds after, so wait
        // for it before reading it as full or open; whoever asked meanwhile is invited right after.
        if (loading || now < membersSettleAt)
        {
            Hold(InviterState.Loading, queue.Count > 0
                ? $"loading, {queue.Count} to invite once it's done"
                : "loading, still listening");
            return;
        }

        if (Party.Members >= Config.TargetPartySize)
        {
            if (Config.StopWhenFull)
            {
                Stop("the party is full");
                return;
            }

            Hold(InviterState.PartyFull, "the party is full", dropQueue: true);
            return;
        }

        if (Party.Members + pending.Count >= Config.TargetPartySize)
        {
            Hold(InviterState.PartyFull, "waiting for answers to the invites already sent", dropQueue: true);
            return;
        }

        if (!Party.CanInvite)
        {
            Hold(InviterState.NotLeader, "you're not the party leader", dropQueue: true);
            return;
        }

        HoldReason = null;
        State = queue.Count > 0 ? InviterState.Inviting : InviterState.Listening;
        if (lastState == InviterState.PartyFull)
            Toasts.Push(ToastKind.Resumed, "A seat opened up", $"Inviting again · {Party.Members}/{Config.TargetPartySize}");
        lastState = State;

        SendDue(now);
    }

    public static bool IsLoading()
        => Plugin.Condition[ConditionFlag.BetweenAreas] || Plugin.Condition[ConditionFlag.BetweenAreas51];

    private static string? Unavailable()
    {
        if (!Plugin.ClientState.IsLoggedIn) return "not logged in";
        if (Plugin.ClientState.IsPvP) return "off in PvP";
        if (Plugin.Condition[ConditionFlag.BoundByDuty56] && !IsFieldOperation()) return "in a duty";
        return null;
    }

    /// <summary>Field operations (Eureka, Bozja, the Occult Crescent) count as duties but allow inviting.</summary>
    private static unsafe bool IsFieldOperation()
    {
        var main = GameMain.Instance();
        if (main == null) return false;
        var use = (uint)main->CurrentTerritoryIntendedUseId;
        // 41 Eureka, 48 Bozja (Southern Front, Zadnor), 61 Occult Crescent.
        return use is 41 or 48 or 61;
    }

    private void Hold(InviterState state, string reason, bool dropQueue = false)
    {
        if (state == InviterState.PartyFull && lastState != InviterState.PartyFull)
            Toasts.Push(ToastKind.PartyFull, "Party full", Party.Members >= Config.TargetPartySize
                ? "Invites paused until someone leaves"
                : "Waiting for answers before inviting more");
        else if (state == InviterState.NotLeader && lastState != InviterState.NotLeader)
            Toasts.Push(ToastKind.Failed, "Not the party leader", "Invites paused until you lead again");

        if (state is not (InviterState.Unavailable or InviterState.Loading))
            lastState = state;
        State = state;
        HoldReason = reason;
        if (!dropQueue || queue.Count == 0) return;

        foreach (var c in queue)
            Skip(c.Name, c.WorldName, c.Channel, c.Message, reason);
        queue.Clear();
    }

    private void TrackPending(double now)
    {
        if (pending.Count == 0) return;

        foreach (var (key, info) in pending.ToList())
        {
            if (members.ContainsKey(key))
            {
                pending.Remove(key);
                Stats.Joined++;
                Record(ActivityKind.Joined, info.Name, info.World, XivChatType.Party, string.Empty, "joined the party");
            }
            else if (now >= info.Expires)
            {
                pending.Remove(key);
            }
        }
    }

    /// <summary>Reads the party and announces who joined and who left since the last look.</summary>
    private void RefreshMembers(double now)
    {
        var current = PartyState.Members();
        var previous = members;
        members = current;

        var settling = now < membersSettleAt || !Plugin.ClientState.IsLoggedIn
                       || Plugin.Condition[ConditionFlag.BetweenAreas] || Plugin.Condition[ConditionFlag.BetweenAreas51];
        if (settling)
        {
            if (!Plugin.ClientState.IsLoggedIn || Plugin.Condition[ConditionFlag.BetweenAreas])
                membersSettleAt = Math.Max(membersSettleAt, now + 3);
            return;
        }

        if (previous.Count == 0 && current.Count == 0) return;

        var self = PartyState.Key(Plugin.PlayerState.CharacterName, Plugin.PlayerState.HomeWorld.RowId);

        // Going from a party to nobody means the party broke up (or you left), not N people leaving.
        if (previous.Count > 1 && current.Count <= 1)
        {
            if (Running) Toasts.Push(ToastKind.Left, "Party disbanded", "You're on your own now");
            LastLeaveAt = now;
            return;
        }

        // Likewise, going from solo straight into a full group means you joined someone's party.
        if (previous.Count <= 1 && current.Count > 2)
        {
            if (Running || Config.PartyAlertsAlways)
                Toasts.Push(ToastKind.Joined, "You joined a party", $"{current.Count}/{Config.TargetPartySize} members");
            LastJoinAt = now;
            return;
        }

        foreach (var (key, info) in current)
        {
            if (previous.ContainsKey(key) || string.Equals(key, self, StringComparison.OrdinalIgnoreCase)) continue;
            LastJoinAt = now;
            var invited = pending.ContainsKey(key) || lastInvited.ContainsKey(key);
            Record(ActivityKind.Joined, info.Name, info.World, XivChatType.Party, string.Empty,
                invited ? "accepted the invite" : "joined the party");
            if ((Running || Config.PartyAlertsAlways) && invited && Config.ChimeOnJoin)
                Plugin.PlayChime(Config.JoinChimeSound);
            if (Running || Config.PartyAlertsAlways)
                Toasts.Push(ToastKind.Joined, info.Name, $"{(invited ? "Accepted your invite" : "Joined the party")} · {current.Count}/{Config.TargetPartySize}", info.World);
        }

        foreach (var (key, info) in previous)
        {
            if (current.ContainsKey(key) || string.Equals(key, self, StringComparison.OrdinalIgnoreCase)) continue;
            LastLeaveAt = now;
            // Removed for being offline: that already has its own line and pop-up.
            if (kicked.Remove(info.Name)) continue;
            Record(ActivityKind.Left, info.Name, info.World, XivChatType.Party, string.Empty, "left the party");
            if (Running || Config.PartyAlertsAlways)
                Toasts.Push(ToastKind.Left, info.Name, $"Left the party · {Math.Max(current.Count, 1)}/{Config.TargetPartySize}", info.World);
        }
    }

    private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    private void ResolveIds(double now)
    {
        foreach (var c in queue)
        {
            if (c.ContentId != 0) continue;
            // The log only needs a frame or two; after a few seconds it isn't going to turn up.
            // A loading screen restarts the clock: nobody is in the object table until it's over.
            if (now - Math.Max(c.SeenAt, lastLoadingAt) > 4) continue;

            var (contentId, entityId) = SenderResolver.FromObjectTable(c.Name, c.WorldId);
            if (contentId == 0)
                contentId = SenderResolver.FromChatLog(c.Name, c.LogIndex);

            c.ContentId = contentId;
            if (entityId != 0) c.EntityId = entityId;
        }
    }

    private void SendDue(double now)
    {
        // Drop anyone who waited too long, e.g. while the party was full.
        for (var i = queue.Count - 1; i >= 0; i--)
        {
            if (now - queue[i].SeenAt <= StaleAfter) continue;
            var c = queue[i];
            queue.RemoveAt(i);
            Skip(c.Name, c.WorldName, c.Channel, c.Message, "waited too long");
        }

        if (now < nextInviteAt) return;

        var next = queue.Where(c => c.DueAt <= now).OrderBy(c => c.DueAt).FirstOrDefault();
        if (next is null) return;

        queue.Remove(next);

        if (members.ContainsKey(next.Key)) return;

        nextInviteAt = now + Config.InviteSpacing;

        bool sent;
        string how;
        try
        {
            sent = Send(next, out how);
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Invite to {Name} failed", next.Name);
            sent = false;
            how = "error";
        }

        LastMethod = how;
        if (!sent)
        {
            Stats.Failed++;
            Record(ActivityKind.Failed, next.Name, next.WorldName, next.Channel, next.Message, $"the game refused the invite ({how})");
            Toasts.Push(ToastKind.Failed, "Invite refused", $"{next.Name} · {how}");
            Plugin.Log.Warning("Invite to {Name}@{World} refused ({How}, content id {Id:X})", next.Name, next.WorldName, how, next.ContentId);
            return;
        }

        Stats.Invited++;
        lastInvited[next.Key] = now;
        pending[next.Key] = (now + Config.PendingSeconds, next.Name, next.WorldName);
        LastInviteAt = now;
        lastSent = (next.Key, next.Name, next.WorldName, now);

        Record(ActivityKind.Invited, next.Name, next.WorldName, next.Channel, next.Message, $"matched \"{next.Keyword}\"");
        Toasts.Push(ToastKind.Invited, next.Name, $"Invite sent · \"{next.Keyword}\" in {ChatChannels.Label(next.Channel)}", next.WorldName);
        Plugin.Log.Info("Invited {Name}@{World} ({How}), matched '{Keyword}' in {Channel}", next.Name, next.WorldName, how, next.Keyword, ChatChannels.Label(next.Channel));

        if (Config.EchoInvites)
            Echo(next);
        if (Config.ChimeOnInvite)
            Plugin.PlayChime(Config.ChimeSound);

        if (Config.MaxInvitesPerRun > 0 && Stats.Invited >= Config.MaxInvitesPerRun)
            Stop($"{Stats.Invited} invites sent");
    }

    private unsafe bool Send(Candidate c, out string how)
    {
        var proxy = InfoProxyPartyInvite.Instance();
        if (proxy == null)
        {
            how = "invite module not ready";
            return false;
        }

        var instanced = Config.Method switch
        {
            InviteMethod.InInstance => true,
            InviteMethod.Standard => false,
            _ => IsFieldOperation() || IsInstancedContent(),
        };

        if (instanced)
        {
            if (c.ContentId != 0)
            {
                how = "in instance, by character id";
                return proxy->InviteToPartyInInstanceByContentId(c.ContentId);
            }

            if (c.EntityId != 0)
            {
                how = "in instance, by entity";
                return proxy->InviteToPartyInInstanceByEntityId(c.EntityId);
            }
        }

        how = c.ContentId != 0 ? "by name, with character id" : "by name";
        return proxy->InviteToParty(c.ContentId, c.Name, (ushort)c.WorldId);
    }

    private static unsafe bool IsInstancedContent()
    {
        var main = GameMain.Instance();
        return main != null && main->CurrentContentFinderConditionId != 0;
    }

    private void Echo(Candidate c)
    {
        var builder = new SeStringBuilder()
            .AddText("Invited ")
            .Add(new PlayerPayload(c.Name, c.WorldId))
            .AddText(c.Name)
            .Add(RawPayload.LinkTerminator)
            .AddText(string.IsNullOrEmpty(c.WorldName) ? string.Empty : $" ({c.WorldName})")
            .AddText($" · \"{c.Keyword}\" in {ChatChannels.Label(c.Channel)}");
        Plugin.ChatGui.Print(builder.Build(), "ProAutoInviter");
    }

    private void Record(ActivityKind kind, string name, string world, XivChatType channel, string text, string detail)
    {
        Feed.Add(new ActivityEntry(DateTime.Now, kind, name, world, channel, text, detail));

        if (Config.EchoSkips && kind is ActivityKind.Blocked or ActivityKind.Skipped)
            Plugin.ChatGui.Print($"Skipped {name}: {detail}.", "ProAutoInviter");
    }

    private void AddInfo(string text)
        => Feed.Add(new ActivityEntry(DateTime.Now, ActivityKind.Info, string.Empty, string.Empty, XivChatType.None, string.Empty, text));

    public static string FormatAgo(double seconds)
    {
        if (seconds < 60) return $"{Math.Max(1, (int)seconds)}s";
        if (seconds < 3600) return $"{(int)(seconds / 60)}m";
        return $"{(int)(seconds / 3600)}h";
    }
}
