using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using ProAutoInviter.Inviting;
using ProAutoInviter.UI;

namespace ProAutoInviter.Windows;

/// <summary>
/// Smooths the status bar between states: the colour fades, the state word slides out as the new
/// one slides in, the sweeping light winds down to a stop when paused and the loading effects fade
/// in and out instead of popping.
/// </summary>
public sealed class StatusMotion
{
    /// <summary>How long the state word takes to swap.</summary>
    public const float SwapSeconds = 0.42f;

    private bool started;
    private InviterState state;
    private float changedAt = -10f;
    private string label = string.Empty;
    private string sub = string.Empty;

    /// <summary>The colour on screen, easing towards the state's own.</summary>
    public Vector4 Color { get; private set; }

    /// <summary>The colour of the state being left, for the outgoing word.</summary>
    public Vector4 FromColor { get; private set; }

    public string FromLabel { get; private set; } = string.Empty;
    public string FromSub { get; private set; } = string.Empty;

    /// <summary>0 → 1 over the swap, eased; 1 when nothing is changing.</summary>
    public float Swap { get; private set; } = 1f;

    /// <summary>A burst of light when the state changes, fading from 1 to 0.</summary>
    public float Bloom { get; private set; }

    /// <summary>How much of the loading look is showing, 0 to 1.</summary>
    public float Loading { get; private set; }

    /// <summary>How much of the paused look is showing, 0 to 1.</summary>
    public float Paused { get; private set; }

    /// <summary>The sweeping light: where it is along the edge, and how bright.</summary>
    public float SweepPhase { get; private set; }
    public float SweepAlpha { get; private set; }

    private float sweepSpeed;

    public void Update(InviterState newState, string newLabel, string newSub, Vector4 target, bool running, bool reduced)
    {
        var t = Theme.Time;
        var dt = Math.Clamp(ImGui.GetIO().DeltaTime, 0f, 0.1f);

        if (!started)
        {
            started = true;
            state = newState;
            Color = target;
            FromColor = target;
        }
        else if (newState != state)
        {
            // Whatever was on screen the frame before is what slides out.
            FromLabel = label;
            FromSub = sub;
            FromColor = Color;
            state = newState;
            changedAt = t;
        }

        label = newLabel;
        sub = newSub;

        var since = t - changedAt;
        Swap = reduced ? 1f : EaseOutCubic(Math.Clamp(since / SwapSeconds, 0f, 1f));
        Bloom = reduced ? 0f : MathF.Max(0f, 1f - since / 0.6f);

        Color = reduced ? target : Theme.Mix(Color, target, Approach(dt, 9f));

        var loadingTarget = running && newState == InviterState.Loading ? 1f : 0f;
        var pausedTarget = running && newState is InviterState.Unavailable or InviterState.NotLeader ? 1f : 0f;
        Loading = reduced ? loadingTarget : Lerp(Loading, loadingTarget, Approach(dt, 6f));
        Paused = reduced ? pausedTarget : Lerp(Paused, pausedTarget, Approach(dt, 6f));

        // The light keeps its momentum: it speeds up, slows down and coasts to a stop.
        var (speedTarget, alphaTarget) = !running ? (0f, 0f) : newState switch
        {
            InviterState.Inviting => (0.9f, 1f),
            InviterState.Listening => (0.33f, 1f),
            InviterState.Loading => (0.12f, 0.35f),
            _ => (0f, 0f),
        };
        sweepSpeed = Lerp(sweepSpeed, speedTarget, Approach(dt, 3f));
        SweepAlpha = reduced ? 0f : Lerp(SweepAlpha, alphaTarget, Approach(dt, alphaTarget > SweepAlpha ? 5f : 2.5f));
        SweepPhase = (SweepPhase + sweepSpeed * dt) % 1f;
    }

    /// <summary>
    /// The state word, swapping: the old one rises and fades as the new one rises into place.
    /// Clipped to its line so neither spills over the rest of the bar.
    /// </summary>
    public void DrawWord(ImDrawListPtr dl, ImFontPtr font, float size, Vector2 pos, float maxWidth, string text, float opacity, bool bold)
    {
        var clipMin = new Vector2(pos.X - 2f, pos.Y - 1f);
        var clipMax = new Vector2(pos.X + maxWidth, pos.Y + size + 2f);
        dl.PushClipRect(clipMin, clipMax, true);

        var rise = size * 0.75f;
        if (Swap < 1f && FromLabel.Length > 0)
        {
            var oldPos = pos - new Vector2(0, rise * Swap);
            Word(dl, font, size, oldPos, FromLabel, FromColor, (1f - Swap) * opacity, bold);
        }

        var newPos = pos + new Vector2(0, rise * (1f - Swap));
        Word(dl, font, size, newPos, text, Color, Swap * opacity, bold);

        dl.PopClipRect();
    }

    /// <summary>The line under the state word, crossfading when the state changes.</summary>
    public void DrawSub(ImDrawListPtr dl, Vector2 pos, float width, string text, Vector4 color, float opacity)
    {
        if (Swap < 1f && FromSub.Length > 0 && FromSub != text)
        {
            Theme.ClipText(dl, pos, width, FromSub, Theme.U32(color, (1f - Swap) * opacity));
            Theme.ClipText(dl, pos, width, text, Theme.U32(color, Swap * opacity));
            return;
        }

        Theme.ClipText(dl, pos, width, text, Theme.U32(color, opacity));
    }

    private static void Word(ImDrawListPtr dl, ImFontPtr font, float size, Vector2 pos, string text, Vector4 color, float alpha, bool bold)
    {
        if (alpha <= 0.01f) return;
        dl.AddText(font, size, pos, Theme.U32(color, alpha), text);
        // A little bold: the same text again, half a pixel over.
        if (bold) dl.AddText(font, size, pos + new Vector2(0.6f, 0), Theme.U32(color, 0.5f * alpha), text);
    }

    /// <summary>"LOADING" with dots that come and go, three times a second.</summary>
    public static string Dots(string word, bool reduced)
        => reduced ? word : word + new string('.', (int)(Theme.Time * 3f) % 4);

    private static float Approach(float dt, float rate) => 1f - MathF.Exp(-dt * rate);
    private static float Lerp(float a, float b, float k) => a + (b - a) * k;
    private static float EaseOutCubic(float x) => 1f - MathF.Pow(1f - x, 3f);
}
