using System;
using System.Diagnostics;
using System.Linq;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Command;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using ProAutoInviter.Inviting;
using ProAutoInviter.Models;
using ProAutoInviter.Services;
using ProAutoInviter.UI;
using ProAutoInviter.Windows;

namespace ProAutoInviter;

/// <summary>
/// Main plugin class for ProAutoInviter
/// </summary>
public sealed class Plugin : IDalamudPlugin
{
    public string Name => "ProAutoInviter";

    private const string CommandName = "/pai";
    private const string LongCommandName = "/proautoinviter";

    public const string RepoUrl = "https://github.com/GitHixy/ProAutoInviter";
    public const string PatreonUrl = "https://www.patreon.com/GitHixy";
    public const string DiscordUrl = "https://discord.gg/9kjUjWDBkJ";
    public const string WebsiteUrl = "https://githixypluginffxiv.vercel.app";

    // Dalamud Services
    [PluginService] public static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] public static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] public static IClientState ClientState { get; private set; } = null!;
    [PluginService] public static IPlayerState PlayerState { get; private set; } = null!;
    [PluginService] public static IObjectTable ObjectTable { get; private set; } = null!;
    [PluginService] public static IGameGui GameGui { get; private set; } = null!;
    [PluginService] public static IDataManager DataManager { get; private set; } = null!;
    [PluginService] public static IPluginLog DalamudLog { get; private set; } = null!;
    [PluginService] public static ICondition Condition { get; private set; } = null!;
    [PluginService] public static IFramework Framework { get; private set; } = null!;
    [PluginService] public static IPartyList PartyList { get; private set; } = null!;
    [PluginService] public static ITargetManager TargetManager { get; private set; } = null!;
    [PluginService] public static IChatGui ChatGui { get; private set; } = null!;
    [PluginService] public static IDtrBar DtrBar { get; private set; } = null!;
    [PluginService] public static IAddonLifecycle AddonLifecycle { get; private set; } = null!;

    /// <summary>Plugin-wide logger: writes to Dalamud's log and keeps a copy for the Diagnostics page.</summary>
    public static DiagnosticsLog Log { get; } = new(() => DalamudLog);

    // Plugin Services
    public ConfigurationService ConfigService { get; }
    public AutoInviter Inviter { get; }
    public ServerBarEntry ServerBar { get; }
    public ToastOverlay Toasts { get; }

    // Windows
    public ConfigWindow ConfigWindow { get; }
    public ChangelogWindow ChangelogWindow { get; }
    public StatusBar StatusBar { get; }

    public Configuration Configuration => ConfigService.Configuration;

    private readonly Stopwatch clock = Stopwatch.StartNew();
    private bool resumeAfterLogin;
    private bool zoneApplied;

    public Plugin()
    {
        try
        {
            Log.Info("ProAutoInviter plugin initializing...");

            ConfigService = new ConfigurationService();
            Inviter = new AutoInviter(this);
            ServerBar = new ServerBarEntry(this);
            StatusBar = new StatusBar(this);
            Toasts = new ToastOverlay(this);

            ConfigWindow = new ConfigWindow(this);
            ChangelogWindow = new ChangelogWindow(this);

            var help = new CommandInfo(OnCommand)
            {
                HelpMessage = "Open ProAutoInviter settings\n"
                              + "→ /pai on | off | toggle - Start or stop auto-invite\n"
                              + "→ /pai profile <name> - Switch profile (+name adds one, -name takes it out)\n"
                              + "→ /pai bar - Show or hide the status bar\n"
                              + "→ /pai preview - Play sample pop-ups",
            };
            CommandManager.AddHandler(CommandName, help);
            CommandManager.AddHandler(LongCommandName, new CommandInfo(OnCommand) { ShowInHelp = false });

            Framework.Update += OnFrameworkUpdate;
            ClientState.TerritoryChanged += OnTerritoryChanged;
            ClientState.Login += OnLogin;
            ClientState.Logout += OnLogout;

            PluginInterface.UiBuilder.Draw += Draw;
            PluginInterface.UiBuilder.OpenConfigUi += OpenConfigUi;
            PluginInterface.UiBuilder.OpenMainUi += OpenConfigUi;

            ShowChangelogIfUpdated();

            if (Configuration.RememberRunning && Configuration.WasRunning)
                resumeAfterLogin = true;

            Log.Info("ProAutoInviter plugin initialized successfully!");
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to initialize ProAutoInviter plugin");
            throw;
        }
    }

    public void Dispose()
    {
        try
        {
            Log.Info("ProAutoInviter plugin disposing...");

            PluginInterface.UiBuilder.Draw -= Draw;
            PluginInterface.UiBuilder.OpenConfigUi -= OpenConfigUi;
            PluginInterface.UiBuilder.OpenMainUi -= OpenConfigUi;

            Framework.Update -= OnFrameworkUpdate;
            ClientState.TerritoryChanged -= OnTerritoryChanged;
            ClientState.Login -= OnLogin;
            ClientState.Logout -= OnLogout;

            Inviter?.Dispose();
            ServerBar?.Dispose();
            ConfigWindow?.Dispose();
            ChangelogWindow?.Dispose();
            ConfigService?.Dispose();

            CommandManager.RemoveHandler(CommandName);
            CommandManager.RemoveHandler(LongCommandName);

            Log.Info("ProAutoInviter plugin disposed successfully!");
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error disposing ProAutoInviter plugin");
        }
    }

    private void OnCommand(string command, string args)
    {
        var trimmed = args.Trim();
        var space = trimmed.IndexOf(' ');
        var verb = (space < 0 ? trimmed : trimmed[..space]).ToLowerInvariant();
        var rest = space < 0 ? string.Empty : trimmed[(space + 1)..].Trim();

        switch (verb)
        {
            case "on":
            case "start":
                Inviter.Start();
                break;
            case "off":
            case "stop":
                Inviter.Stop();
                break;
            case "toggle":
                Inviter.Toggle();
                break;
            case "profile":
                SwitchProfile(rest);
                break;
            case "bar":
                Configuration.StatusBar = Configuration.StatusBar == StatusBarMode.Never ? StatusBarMode.Always : StatusBarMode.Never;
                ConfigService.Save();
                break;
            case "preview":
                PlayPreview();
                break;
            default:
                ConfigWindow.IsOpen = !ConfigWindow.IsOpen;
                break;
        }
    }

    private void SwitchProfile(string name)
    {
        if (name.Length == 0)
        {
            ChatGui.Print($"Profiles: {string.Join(", ", Configuration.Profiles.Select(p => Configuration.IsActive(p.Id) ? $"{p.Name} (in use)" : p.Name))}", "ProAutoInviter");
            return;
        }

        // "+name" adds a profile to the ones in use and "-name" takes it out, unless that's literally its name.
        var sign = ' ';
        if (name[0] is '+' or '-' && Configuration.Profiles.All(p => !string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            sign = name[0];
            name = name[1..].Trim();
            if (name.Length == 0)
            {
                ChatGui.PrintError($"Which profile? /pai profile {sign}name", "ProAutoInviter");
                return;
            }
        }

        var profile = Configuration.Profiles.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
                      ?? Configuration.Profiles.FirstOrDefault(p => p.Name.Contains(name, StringComparison.OrdinalIgnoreCase));
        if (profile is null)
        {
            ChatGui.PrintError($"No profile called \"{name}\".", "ProAutoInviter");
            return;
        }

        if (sign == ' ') Inviter.UseProfile(profile);
        else Inviter.SetInUse(profile, sign == '+');
        ChatGui.Print(Configuration.ActiveProfileIds.Count == 0 ? "No profile in use." : $"Now using {Configuration.ActiveNames}.", "ProAutoInviter");
    }

    /// <summary>One of every pop-up and a tour of the bar's states, so the look can be judged without waiting for a party.</summary>
    public void PlayPreview()
    {
        var t = Inviter.Toasts;
        var seats = Configuration.TargetPartySize;
        t.Push(ToastKind.Invited, "Lyra Moonwhisper", "Invite sent · \"lfg\" in Shout", "Phoenix");
        t.Push(ToastKind.Joined, "Lyra Moonwhisper", $"Accepted your invite · 4/{seats}", "Phoenix");
        t.Push(ToastKind.Left, "Kaito Ironveil", $"Left the party · 3/{seats}", "Odin");
        t.Push(ToastKind.PartyFull, "Party full", "Invites paused until someone leaves");
        t.Push(ToastKind.Resumed, "A seat opened up", $"Inviting again · 7/{seats}");
        StatusBar.PlayTour();
        Inviter.PreviewOfflineWatches();
    }

    private void OpenConfigUi() => ConfigWindow.IsOpen = true;

    private void ShowChangelogIfUpdated()
    {
        var current = Changelog.CurrentVersion;
        if (ConfigService.IsNewConfiguration)
        {
            Configuration.LastSeenVersion = current;
            ConfigService.Save();
            ConfigWindow.IsOpen = true;
            return;
        }

        if (Configuration.LastSeenVersion != current)
            ChangelogWindow.ShowSince(Configuration.LastSeenVersion);
    }

    private void OnTerritoryChanged(uint territory)
    {
        Inviter.OnTerritoryChanged(territory);
        Inviter.ApplyZone(territory);
    }

    private void OnLogin()
    {
        if (Configuration.RememberRunning && Configuration.WasRunning)
            resumeAfterLogin = true;
    }

    private void OnLogout(int type, int code)
    {
        zoneApplied = false;
        Inviter.ResetZone();
        if (!Inviter.Running) return;
        var remember = Configuration.WasRunning;
        Inviter.Stop("you logged out", quiet: true);
        // Logging out isn't the player choosing to stop: keep it on for next time.
        if (Configuration.RememberRunning)
        {
            Configuration.WasRunning = remember;
            ConfigService.Save();
        }
    }

    public static unsafe void PlayChime(int sound)
    {
        try
        {
            UIGlobals.PlayChatSoundEffect((uint)Math.Clamp(sound, 1, 16));
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Couldn't play sound {Sound}", sound);
        }
    }

    // ------------------------------------------------------------------
    // Frame
    // ------------------------------------------------------------------

    public double Now => clock.Elapsed.TotalSeconds;

    public bool ReducedMotion => PluginInterface.UiBuilder.ShouldUseReducedMotion;

    /// <summary>Why the overlays are currently not drawn, or null when they are.</summary>
    public static string? HiddenReason
    {
        get
        {
            if (!ClientState.IsLoggedIn) return "not logged in";
            if (GameGui.GameUiHidden) return "game UI hidden";
            if (ClientState.IsGPosing) return "GPose";
            if (Condition[ConditionFlag.OccupiedInCutSceneEvent]) return "cutscene event";
            if (Condition[ConditionFlag.WatchingCutscene]) return "watching cutscene";
            if (Condition[ConditionFlag.WatchingCutscene78]) return "watching cutscene (78)";
            return null;
        }
    }

    /// <summary>Frames whose drawing threw, for the Diagnostics report.</summary>
    public int FrameErrors { get; private set; }
    private int loggedFrameErrors;

    private void OnFrameworkUpdate(IFramework framework)
    {
        try
        {
            // The zone you log in to gets the same treatment as one you travel to.
            if (!zoneApplied && ClientState.IsLoggedIn && PlayerState.IsLoaded)
            {
                zoneApplied = true;
                Inviter.ApplyZone(ClientState.TerritoryType);
            }

            if (resumeAfterLogin && ClientState.IsLoggedIn && PlayerState.IsLoaded)
            {
                resumeAfterLogin = false;
                Inviter.Start(quiet: false);
            }

            Inviter.Update(Now);
            ServerBar.Update();
        }
        catch (Exception ex)
        {
            FrameErrors++;
            if (loggedFrameErrors++ < 5)
                Log.Error(ex, "Error during ProAutoInviter update");
        }
    }

    private void Draw()
    {
        try
        {
            StatusBar.Draw();
            if (HiddenReason is null)
                Toasts.Draw();

            ConfigWindow.Draw();
            ChangelogWindow.Draw();
            ConfigWindow.SaveIfSettled(Now);
        }
        catch (Exception ex)
        {
            // A per-frame error would flood the log; the first few are enough to diagnose it.
            FrameErrors++;
            if (loggedFrameErrors++ < 5)
                Log.Error(ex, "Error during ProAutoInviter frame");
        }
    }
}
