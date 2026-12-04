#nullable enable
using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using CraftFlow.UI.Theme;

namespace CraftFlow.UI.Primitives;

public sealed class GlassPanel
{
    public Rectangle Bounds { get; set; }
    public bool WithShadow { get; set; } = true;
    public float ExtraBackdropBoost { get; set; }
    public float VisibilityProgress { get; private set; }

    public void UpdateVisibility(bool targetVisible, float deltaTime, float speed = 16f)
    {
        if (targetVisible)
        {
            VisibilityProgress = AnimationHelper.Damp(VisibilityProgress, 1f, speed, deltaTime);
            if (VisibilityProgress > 0.995f)
                VisibilityProgress = 1f;
        }
        else
        {
            // Fast crisp close with linear floor so visibility reaches exact 0 without a 1-second asymptotic tail
            VisibilityProgress = MathF.Max(0f, AnimationHelper.Damp(VisibilityProgress, 0f, speed * 1.4f, deltaTime) - deltaTime * 3.2f);
            if (VisibilityProgress < 0.02f)
                VisibilityProgress = 0f;
        }
    }

    public void SnapVisible(bool visible)
    {
        VisibilityProgress = visible ? 1f : 0f;
    }

    public bool ContainsPoint(Point pt) => VisibilityProgress > 0.05f && Bounds.Contains(pt);

    public void Draw(SpriteBatch sb, bool isFocusedWindow = false)
    {
        if (VisibilityProgress <= 0.01f || Bounds.Width <= 0 || Bounds.Height <= 0)
            return;

        ThemePalette theme = UITheme.Current;
        Color panelFill = theme.PanelBg;
        if (ExtraBackdropBoost > 0.001f)
        {
            // Boost solidity for floating modal overlays so underlying panels do not bleed through
            panelFill = Color.Lerp(theme.PanelBg, theme.RecessedBg, ExtraBackdropBoost);
            float boostedAlpha = Math.Clamp((theme.PanelBg.A / 255f) + ExtraBackdropBoost * 0.65f, 0f, 0.97f);
            float curAlpha = MathF.Max(0.01f, panelFill.A / 255f);
            panelFill *= boostedAlpha / curAlpha;
        }

        Color border = isFocusedWindow
            ? Color.Lerp(theme.PanelBorder, theme.AccentBlue * 0.55f, 0.35f)
            : theme.PanelBorder;

        ProceduralTextures.DrawPanel(
            sb,
            Bounds,
            panelFill * VisibilityProgress,
            border * VisibilityProgress,
            WithShadow && VisibilityProgress > 0.35f);
    }

    public void DrawHeaderChrome(SpriteBatch sb, int headerHeight, bool showDragGrip = true)
    {
        if (VisibilityProgress <= 0.01f || Bounds.Width <= 4)
            return;

        ThemePalette theme = UITheme.Current;
        float alpha = VisibilityProgress;

        Rectangle headerRect = new(Bounds.X + 1, Bounds.Y + 1, Bounds.Width - 2, headerHeight);
        ProceduralTextures.DrawSlotBox(sb, headerRect, theme.HeaderBg * alpha, Color.Transparent);

        // Clean 1px bottom border separating header bar from window body
        Rectangle bottomLine = new(Bounds.X + 1, Bounds.Y + headerHeight, Bounds.Width - 2, 1);
        ProceduralTextures.DrawRect(sb, bottomLine, theme.SubtleBorder * alpha);

        if (showDragGrip)
        {
            ProceduralTextures.DrawDragGrip(sb, Bounds.X + 8, Bounds.Y + 1 + headerHeight / 2, theme.TextMuted * (0.65f * alpha));
        }
    }
}
