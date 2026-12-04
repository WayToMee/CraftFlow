#nullable enable
using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Terraria;
using CraftFlow.Common.Systems;
using CraftFlow.UI.Theme;

namespace CraftFlow.UI.Primitives;

public static class UIButtonHelper
{
    private static bool _prevMouseLeft;
    private static bool _prevMouseRight;
    private static bool _prevMouseMiddle;
    private static bool _justLeftClicked;
    private static bool _justRightClicked;
    private static bool _justMiddleClicked;

    public static void UpdateMouseInputState()
    {
        bool middleDown = Mouse.GetState().MiddleButton == ButtonState.Pressed;
        _justLeftClicked = Main.mouseLeft && !_prevMouseLeft;
        _justRightClicked = Main.mouseRight && !_prevMouseRight;
        _justMiddleClicked = middleDown && !_prevMouseMiddle;
        _prevMouseLeft = Main.mouseLeft;
        _prevMouseRight = Main.mouseRight;
        _prevMouseMiddle = middleDown;
    }

    public static bool JustLeftClicked => _justLeftClicked;
    public static bool JustRightClicked => _justRightClicked;
    public static bool JustMiddleClicked => _justMiddleClicked;

    public static void ConsumeLeftClick()
    {
        _justLeftClicked = false;
        Main.mouseLeftRelease = false;
    }

    public static void ConsumeRightClick()
    {
        _justRightClicked = false;
        Main.mouseRightRelease = false;
    }

    public static void ConsumeMiddleClick()
    {
        _justMiddleClicked = false;
    }
}

public sealed class FilterChip
{
    public Rectangle Bounds { get; set; }
    public string Label { get; set; } = string.Empty;
    public string? Tooltip { get; set; }
    public int IconItemId { get; set; }
    public UIGlyphKind Glyph { get; set; }
    public bool IsActive { get; set; }
    public bool UseBoxShape { get; set; }
    public bool IsFramelessTab { get; set; }
    public bool ShowActiveUnderline { get; set; }
    public Color? CustomActiveTint { get; set; }
    public Color? CornerBadgeDotColor { get; set; }

    private float _hoverAnim;
    private float _activeAnim;

    public bool UpdateAndCheckClick(float deltaTime, out bool rightClicked)
    {
        rightClicked = false;
        if (Bounds.Width <= 0 || Bounds.Height <= 0)
            return false;

        Point mouse = new(Main.mouseX, Main.mouseY);
        bool hovered = Bounds.Contains(mouse);

        _hoverAnim = AnimationHelper.Damp(_hoverAnim, hovered ? 1f : 0f, 18f, deltaTime);
        _activeAnim = AnimationHelper.Damp(_activeAnim, IsActive ? 1f : 0f, 18f, deltaTime);

        if (!hovered)
            return false;

        if (!string.IsNullOrEmpty(Tooltip))
            HoverCaptureSystem.RequestSimpleTooltip(Tooltip);

        if (UIButtonHelper.JustLeftClicked)
        {
            UIButtonHelper.ConsumeLeftClick();
            return true;
        }

        if (UIButtonHelper.JustRightClicked)
        {
            UIButtonHelper.ConsumeRightClick();
            rightClicked = true;
        }

        return false;
    }

    public static int MeasurePreferredWidth(string label, bool hasIcon = false, float textScale = 0.72f)
    {
        float textW = string.IsNullOrEmpty(label) ? 0f : UITextRenderer.MeasureWidth(label, textScale);
        int iconPad = hasIcon ? 21 : 0;
        int sidePad = string.IsNullOrEmpty(label) ? 8 : 18;
        return Math.Max(26, (int)MathF.Ceiling(textW) + iconPad + sidePad);
    }

    public void Draw(SpriteBatch sb, float opacity = 1f, float textScale = 0.72f)
    {
        if (Bounds.Width <= 0 || Bounds.Height <= 0 || opacity <= 0.01f)
            return;

        ThemePalette theme = UITheme.Current;
        Color accent = CustomActiveTint ?? theme.AccentBlue;

        if (IsFramelessTab)
        {
            float wash = MathF.Max(_hoverAnim * 0.55f, _activeAnim * 0.35f);
            if (wash > 0.02f)
            {
                Color tabWash = Color.Lerp(theme.SlotHoverBg, theme.SlotSelectedBg, _activeAnim) * (wash * opacity);
                ProceduralTextures.DrawSlotBox(sb, Bounds, tabWash, Color.Transparent);
            }

            if (_activeAnim > 0.04f)
            {
                int barW = Math.Max(10, (int)((Bounds.Width - 6) * _activeAnim));
                int barX = Bounds.X + (Bounds.Width - barW) / 2;
                Rectangle glow = new(barX - 4, Bounds.Bottom - 8, barW + 8, 9);
                ProceduralTextures.DrawRadialGlow(sb, glow, accent * (0.35f * _activeAnim * opacity));
                Rectangle underline = new(barX, Bounds.Bottom - 2, barW, 2);
                ProceduralTextures.DrawRect(sb, underline, accent * (_activeAnim * opacity));
            }
        }
        else
        {
            Color baseFill = Color.Lerp(theme.ElevatedBg * 0.85f, theme.SlotHoverBg, _hoverAnim);
            Color fill = Color.Lerp(baseFill, theme.SlotSelectedBg, _activeAnim) * opacity;

            Color baseBorder = Color.Lerp(theme.SubtleBorder * 0.85f, theme.SlotHoverBorder, _hoverAnim * 0.75f);
            Color border = Color.Lerp(baseBorder, accent, _activeAnim) * opacity;

            if (UseBoxShape)
                ProceduralTextures.DrawSlotBox(sb, Bounds, fill, border);
            else
                ProceduralTextures.DrawPill(sb, Bounds, fill, border);

            if (ShowActiveUnderline && _activeAnim > 0.05f)
            {
                int barW = Math.Max(8, (int)((Bounds.Width - 10) * _activeAnim));
                Rectangle underline = new(Bounds.X + (Bounds.Width - barW) / 2, Bounds.Bottom - 3, barW, 2);
                ProceduralTextures.DrawRect(sb, underline, accent * (_activeAnim * opacity));
            }
        }

        bool hasLabel = !string.IsNullOrEmpty(Label);
        bool hasItemIcon = IconItemId > 0;
        bool hasGlyph = Glyph != UIGlyphKind.None;

        Color fgColor = Color.Lerp(theme.TextSecondary, theme.TextPrimary, MathF.Max(_hoverAnim, _activeAnim)) * opacity;
        if (CustomActiveTint.HasValue && _activeAnim > 0.05f)
        {
            fgColor = Color.Lerp(fgColor, CustomActiveTint.Value * opacity, _activeAnim * 0.85f);
        }

        if (!hasLabel)
        {
            if (hasItemIcon)
            {
                int dim = Math.Min(20, Math.Min(Bounds.Width - 2, Bounds.Height - 2));
                Rectangle iconRect = new(Bounds.X + (Bounds.Width - dim) / 2, Bounds.Y + (Bounds.Height - dim) / 2, dim, dim);
                ItemIconRenderer.DrawItemInSlot(sb, IconItemId, iconRect, 1, opacity, 1.32f);
            }
            else if (hasGlyph)
            {
                ProceduralTextures.DrawGlyph(sb, Glyph, Bounds, fgColor);
            }

            if (CornerBadgeDotColor.HasValue && ProceduralTextures.CircleFill != null)
            {
                Rectangle dot = new(Bounds.Right - 6, Bounds.Y + 2, 4, 4);
                sb.Draw(ProceduralTextures.CircleFill, dot, CornerBadgeDotColor.Value * opacity);
            }
            return;
        }

        float textW = UITextRenderer.MeasureWidth(Label, textScale);
        int iconSlotW = (hasItemIcon || hasGlyph) ? 19 : 0;
        float totalContentW = iconSlotW + textW;
        float startX = MathF.Max(Bounds.X + 7f, Bounds.X + (Bounds.Width - totalContentW) * 0.5f);

        if (hasItemIcon)
        {
            Rectangle iconRect = new((int)MathF.Round(startX) - 2, Bounds.Y + (Bounds.Height - 20) / 2, 20, 20);
            ItemIconRenderer.DrawItemInSlot(sb, IconItemId, iconRect, 1, opacity, 1.18f);
            startX += 19f;
        }
        else if (hasGlyph)
        {
            Rectangle glyphRect = new((int)MathF.Round(startX) - 1, Bounds.Y + (Bounds.Height - 16) / 2, 16, 16);
            ProceduralTextures.DrawGlyph(sb, Glyph, glyphRect, fgColor);
            startX += 17f;
        }

        float maxTextW = MathF.Max(12f, Bounds.Right - startX - 5f);
        UITextRenderer.DrawVCentered(sb, Label, startX, Bounds.Y, Bounds.Height, fgColor, textScale, maxTextW);
    }
}
