using System;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Game.Text.SeStringHandling;
using ProAutoInviter.Inviting;

namespace ProAutoInviter.Services;

/// <summary>
/// ProAutoInviter's entry in the server info bar: on or off and the party count.
/// Click to start or stop, right-click for settings.
/// </summary>
public sealed class ServerBarEntry : IDisposable
{
    private const string Title = "ProAutoInviter";

    private readonly Plugin plugin;
    private IDtrBarEntry? entry;
    private string? shownText;

    public ServerBarEntry(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public void Update()
    {
        if (!plugin.Configuration.ShowInServerBar)
        {
            Remove();
            return;
        }

        if (entry is null)
        {
            entry = Plugin.DtrBar.Get(Title);
            entry.Tooltip = new SeStringBuilder()
                .AddText("ProAutoInviter")
                .AddText("\nClick: start or stop auto-invite")
                .AddText("\nRight-click: settings")
                .Build();
            entry.OnClick = OnClick;
            shownText = null;
        }

        var inviter = plugin.Inviter;
        var seats = $"{inviter.Party.Members}/{plugin.Configuration.TargetPartySize}";
        var text = inviter.State switch
        {
            InviterState.Off => "Invite: Off",
            InviterState.PartyFull => $"Invite: Full {seats}",
            InviterState.NotLeader => "Invite: Not leader",
            InviterState.Unavailable => "Invite: Paused",
            _ => $"Invite: On {seats}",
        };

        // Text changes rebuild the bar; only touch it when there's something new to say.
        if (text == shownText) return;
        shownText = text;

        var colour = inviter.State switch
        {
            InviterState.Off => (ushort)3,
            InviterState.PartyFull => (ushort)500,
            InviterState.NotLeader or InviterState.Unavailable => (ushort)14,
            _ => (ushort)45,
        };
        entry.Text = new SeStringBuilder().AddUiForeground(text, colour).Build();
        entry.Shown = true;
    }

    private void OnClick(DtrInteractionEvent click)
    {
        if (click.ClickType == MouseClickType.Right)
            plugin.ConfigWindow.IsOpen = !plugin.ConfigWindow.IsOpen;
        else
            plugin.Inviter.Toggle();
    }

    private void Remove()
    {
        if (entry is null) return;
        entry.Remove();
        entry = null;
        shownText = null;
    }

    public void Dispose() => Remove();
}
