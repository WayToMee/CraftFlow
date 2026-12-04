#nullable enable
using System;
using Microsoft.Xna.Framework;
using CraftFlow.Common.Configs;

namespace CraftFlow.UI.Theme;

public readonly struct ThemePalette
{
    public readonly Color PanelBg;
    public readonly Color HeaderBg;
    public readonly Color ElevatedBg;
    public readonly Color RecessedBg;
    public readonly Color SlotBg;
    public readonly Color SlotHoverBg;
    public readonly Color SlotSelectedBg;
    public readonly Color OuterOutline;
    public readonly Color PanelBorder;
    public readonly Color SubtleBorder;
    public readonly Color SlotHoverBorder;
    public readonly Color AccentBlue;
    public readonly Color AccentGreen;
    public readonly Color WarningAmber;
    public readonly Color WarningCoral;
    public readonly Color ShimmerPurple;
    public readonly Color GoldHighlight;
    public readonly Color TextPrimary;
    public readonly Color TextSecondary;
    public readonly Color TextMuted;
    public readonly Color ShadowColor;

    public ThemePalette(
        Color panelBg,
        Color headerBg,
        Color elevatedBg,
        Color recessedBg,
        Color slotBg,
        Color slotHoverBg,
        Color slotSelectedBg,
        Color outerOutline,
        Color panelBorder,
        Color subtleBorder,
        Color slotHoverBorder,
        Color accentBlue,
        Color accentGreen,
        Color warningAmber,
        Color warningCoral,
        Color shimmerPurple,
        Color goldHighlight,
        Color textPrimary,
        Color textSecondary,
        Color textMuted,
        Color shadowColor)
    {
        PanelBg = panelBg;
        HeaderBg = headerBg;
        ElevatedBg = elevatedBg;
        RecessedBg = recessedBg;
        SlotBg = slotBg;
        SlotHoverBg = slotHoverBg;
        SlotSelectedBg = slotSelectedBg;
        OuterOutline = outerOutline;
        PanelBorder = panelBorder;
        SubtleBorder = subtleBorder;
        SlotHoverBorder = slotHoverBorder;
        AccentBlue = accentBlue;
        AccentGreen = accentGreen;
        WarningAmber = warningAmber;
        WarningCoral = warningCoral;
        ShimmerPurple = shimmerPurple;
        GoldHighlight = goldHighlight;
        TextPrimary = textPrimary;
        TextSecondary = textSecondary;
        TextMuted = textMuted;
        ShadowColor = shadowColor;
    }
}

public static class UITheme
{
    public const int PaddingSmall = 6;
    public const int PaddingMedium = 10;
    public const int PaddingLarge = 14;

    public static Color Premultiply(byte r, byte g, byte b, float alpha)
    {
        float clamped = MathHelper.Clamp(alpha, 0f, 1f);
        return new Color(r, g, b) * clamped;
    }

    public static ThemePalette Current
    {
        get
        {
            ClientConfig? cfg = null;
            try
            {
                cfg = ClientConfig.Instance;
            }
            catch
            {
                // Fallback if queried before config initialization
            }

            ThemePreset preset = _runtimeThemeOverride ?? cfg?.Theme ?? ThemePreset.ObsidianGlass;
            float opacity = cfg?.PanelOpacity ?? 0.88f;

            return preset switch
            {
                ThemePreset.SlateMinimal => BuildSlateMinimal(opacity),
                ThemePreset.ClassicTerraria => BuildClassicTerraria(opacity),
                ThemePreset.AetherShimmer => BuildAetherShimmer(opacity),
                _ => BuildObsidianGlass(opacity)
            };
        }
    }

    private static ThemePreset? _runtimeThemeOverride;

    public static void Reset() => _runtimeThemeOverride = null;

    public static ThemePreset ActivePreset
    {
        get
        {
            if (_runtimeThemeOverride.HasValue)
                return _runtimeThemeOverride.Value;
            try
            {
                return ClientConfig.Instance.Theme;
            }
            catch
            {
                return ThemePreset.ObsidianGlass;
            }
        }
    }

    public static void CycleThemePreset()
    {
        ThemePreset next = (ThemePreset)(((int)ActivePreset + 1) % 4);
        _runtimeThemeOverride = next;
        try
        {
            ClientConfig.Instance.Theme = next;
        }
        catch
        {
        }
    }

    private static ThemePalette BuildObsidianGlass(float opacity)
    {
        float headerAlpha = MathF.Min(1f, opacity + 0.08f);
        return new ThemePalette(
            panelBg: Premultiply(17, 20, 28, opacity),
            headerBg: Premultiply(25, 30, 42, headerAlpha),
            elevatedBg: Premultiply(30, 36, 50, MathF.Min(1f, opacity + 0.06f)),
            recessedBg: Premultiply(10, 12, 18, MathF.Min(1f, opacity + 0.04f)),
            slotBg: Premultiply(12, 15, 22, 0.82f),
            slotHoverBg: Premultiply(44, 56, 78, 0.92f),
            slotSelectedBg: Premultiply(38, 72, 122, 0.94f),
            outerOutline: Premultiply(4, 6, 10, 0.78f),
            panelBorder: Premultiply(148, 175, 215, 0.24f),
            subtleBorder: Premultiply(148, 175, 215, 0.13f),
            slotHoverBorder: Premultiply(125, 190, 255, 0.82f),
            accentBlue: Premultiply(96, 165, 250, 1.0f),
            accentGreen: Premultiply(52, 211, 153, 1.0f),
            warningAmber: Premultiply(251, 191, 36, 1.0f),
            warningCoral: Premultiply(248, 113, 113, 1.0f),
            shimmerPurple: Premultiply(192, 132, 252, 1.0f),
            goldHighlight: Premultiply(250, 204, 21, 1.0f),
            textPrimary: Premultiply(243, 246, 252, 0.99f),
            textSecondary: Premultiply(172, 186, 208, 0.95f),
            textMuted: Premultiply(120, 135, 160, 0.88f),
            shadowColor: Premultiply(0, 0, 0, 0.50f)
        );
    }

    private static ThemePalette BuildSlateMinimal(float opacity)
    {
        float headerAlpha = MathF.Min(1f, opacity + 0.08f);
        return new ThemePalette(
            panelBg: Premultiply(24, 27, 34, opacity),
            headerBg: Premultiply(33, 38, 48, headerAlpha),
            elevatedBg: Premultiply(39, 45, 56, MathF.Min(1f, opacity + 0.06f)),
            recessedBg: Premultiply(15, 17, 22, MathF.Min(1f, opacity + 0.04f)),
            slotBg: Premultiply(18, 21, 27, 0.82f),
            slotHoverBg: Premultiply(56, 66, 82, 0.92f),
            slotSelectedBg: Premultiply(50, 82, 120, 0.94f),
            outerOutline: Premultiply(6, 8, 12, 0.76f),
            panelBorder: Premultiply(203, 213, 225, 0.24f),
            subtleBorder: Premultiply(203, 213, 225, 0.13f),
            slotHoverBorder: Premultiply(147, 197, 253, 0.82f),
            accentBlue: Premultiply(125, 211, 252, 1.0f),
            accentGreen: Premultiply(74, 222, 128, 1.0f),
            warningAmber: Premultiply(252, 211, 77, 1.0f),
            warningCoral: Premultiply(252, 165, 165, 1.0f),
            shimmerPurple: Premultiply(216, 180, 254, 1.0f),
            goldHighlight: Premultiply(253, 224, 71, 1.0f),
            textPrimary: Premultiply(248, 250, 252, 0.99f),
            textSecondary: Premultiply(184, 196, 212, 0.95f),
            textMuted: Premultiply(134, 146, 166, 0.88f),
            shadowColor: Premultiply(0, 0, 0, 0.45f)
        );
    }

    private static ThemePalette BuildClassicTerraria(float opacity)
    {
        // Tuned directly to match Vanilla Terraria's deep royal-indigo UI panels and dark navy item slots
        float headerAlpha = MathF.Min(1f, opacity + 0.08f);
        return new ThemePalette(
            panelBg: Premultiply(29, 38, 76, opacity),
            headerBg: Premultiply(40, 53, 102, headerAlpha),
            elevatedBg: Premultiply(46, 60, 114, MathF.Min(1f, opacity + 0.08f)),
            recessedBg: Premultiply(18, 23, 52, MathF.Min(1f, opacity + 0.06f)),
            slotBg: Premultiply(20, 26, 58, 0.86f),
            slotHoverBg: Premultiply(64, 84, 152, 0.94f),
            slotSelectedBg: Premultiply(76, 106, 186, 0.96f),
            outerOutline: Premultiply(8, 11, 26, 0.88f),
            panelBorder: Premultiply(125, 152, 230, 0.42f),
            subtleBorder: Premultiply(115, 142, 220, 0.24f),
            slotHoverBorder: Premultiply(255, 232, 115, 0.92f),
            accentBlue: Premultiply(140, 198, 255, 1.0f),
            accentGreen: Premultiply(95, 232, 148, 1.0f),
            warningAmber: Premultiply(255, 214, 85, 1.0f),
            warningCoral: Premultiply(255, 120, 120, 1.0f),
            shimmerPurple: Premultiply(218, 156, 255, 1.0f),
            goldHighlight: Premultiply(255, 228, 92, 1.0f),
            textPrimary: Premultiply(255, 255, 255, 0.99f),
            textSecondary: Premultiply(210, 220, 248, 0.95f),
            textMuted: Premultiply(156, 174, 220, 0.88f),
            shadowColor: Premultiply(0, 0, 0, 0.52f)
        );
    }

    private static ThemePalette BuildAetherShimmer(float opacity)
    {
        float headerAlpha = MathF.Min(1f, opacity + 0.08f);
        return new ThemePalette(
            panelBg: Premultiply(22, 18, 38, opacity),
            headerBg: Premultiply(34, 27, 58, headerAlpha),
            elevatedBg: Premultiply(42, 34, 70, MathF.Min(1f, opacity + 0.08f)),
            recessedBg: Premultiply(13, 10, 24, MathF.Min(1f, opacity + 0.05f)),
            slotBg: Premultiply(15, 12, 28, 0.85f),
            slotHoverBg: Premultiply(68, 52, 112, 0.94f),
            slotSelectedBg: Premultiply(86, 58, 146, 0.96f),
            outerOutline: Premultiply(6, 4, 14, 0.86f),
            panelBorder: Premultiply(205, 164, 255, 0.34f),
            subtleBorder: Premultiply(192, 148, 252, 0.18f),
            slotHoverBorder: Premultiply(232, 186, 255, 0.92f),
            accentBlue: Premultiply(196, 148, 255, 1.0f),
            accentGreen: Premultiply(94, 234, 212, 1.0f),
            warningAmber: Premultiply(253, 210, 96, 1.0f),
            warningCoral: Premultiply(251, 130, 165, 1.0f),
            shimmerPurple: Premultiply(236, 180, 255, 1.0f),
            goldHighlight: Premultiply(250, 216, 110, 1.0f),
            textPrimary: Premultiply(248, 244, 255, 0.99f),
            textSecondary: Premultiply(204, 190, 236, 0.95f),
            textMuted: Premultiply(148, 132, 186, 0.88f),
            shadowColor: Premultiply(4, 2, 12, 0.54f)
        );
    }
}
