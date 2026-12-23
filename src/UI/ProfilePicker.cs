using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace ProAutoInviter.UI;

/// <summary>
/// The profile rows of the dashboard's drop-down and the status bar's menu: the box adds or
/// takes out a profile and keeps the list open, the name switches to that one alone.
/// </summary>
public static class ProfilePicker
{
    public static void Draw(Plugin plugin)
    {
        var config = plugin.Configuration;
        foreach (var profile in config.Profiles)
        {
            using var id = ImRaii.PushId(profile.Id.ToString());

            var inUse = config.IsActive(profile.Id);
            var box = inUse;
            if (ImGui.Checkbox("##in_use", ref box))
                plugin.Inviter.SetInUse(profile, box);
            if (ImGui.IsItemHovered())
                Theme.Tooltip(inUse ? "Stop using it." : "Use it, together with any others ticked.");

            ImGui.SameLine();
            if (ImGui.Selectable(profile.Name, inUse))
                plugin.Inviter.UseProfile(profile);
            if (ImGui.IsItemHovered())
                Theme.Tooltip("Use only this one.");
        }
    }
}
