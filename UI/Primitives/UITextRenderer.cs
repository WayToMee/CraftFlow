#nullable enable
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Graphics;
using Terraria.GameContent;
using Terraria.UI.Chat;

namespace CraftFlow.UI.Primitives;

/// <summary>
/// Zero-allocation text measurement and vertically-accurate single-line rendering helper for Terraria's MouseText font.
/// Prevents vanilla ChatManager from word-wrapping long localized labels onto multiple vertical lines,
/// gently auto-fitting minor overflows and cleanly ellipsizing ("…") long strings.
/// </summary>
public static class UITextRenderer
{
    public const float VisualGlyphHeightAt1x = 16.0f;

    private readonly record struct FitCacheKey(string Text, int MaxWidthPx, int ScaleMilli);
    private readonly record struct FitCacheValue(string Text, float EffectiveScale);

    private static readonly Dictionary<FitCacheKey, FitCacheValue> _fitCache = new(256);

    public static void ClearCache()
    {
        _fitCache.Clear();
    }

    public static float MeasureWidth(string? text, float scale = 1f)
    {
        if (string.IsNullOrEmpty(text))
            return 0f;

        DynamicSpriteFont font = FontAssets.MouseText.Value;
        if (text.IndexOf('[') < 0)
        {
            return font.MeasureString(text).X * scale;
        }

        return ChatManager.GetStringSize(font, text, new Vector2(scale)).X;
    }

    public static float GetVisualHeight(float scale)
        => VisualGlyphHeightAt1x * scale;

    public static float CenterY(float containerY, float containerHeight, float scale)
        => MathF.Round(containerY + (containerHeight - VisualGlyphHeightAt1x * scale) * 0.5f);

    public static float CenterY(Rectangle container, float scale)
        => MathF.Round(container.Y + (container.Height - VisualGlyphHeightAt1x * scale) * 0.5f);

    public static float BottomAlignY(float containerBottom, float bottomPadding, float scale)
        => MathF.Round(containerBottom - bottomPadding - 15.0f * scale);

    public static void Draw(
        SpriteBatch sb,
        string? text,
        Vector2 position,
        Color color,
        float scale = 0.75f,
        float maxWidth = -1f,
        float spread = 1.25f)
    {
        if (string.IsNullOrEmpty(text))
            return;

        DynamicSpriteFont font = FontAssets.MouseText.Value;
        bool hasTags = text.IndexOf('[') >= 0;

        if (!hasTags)
        {
            (string fitted, float effScale) = ResolvePlainSingleLineFit(font, text, scale, maxWidth);
            Vector2 snappedPos = new(MathF.Round(position.X), MathF.Round(position.Y + (scale - effScale) * VisualGlyphHeightAt1x * 0.5f));
            DrawPlainStringWithShadow(sb, font, fitted, snappedPos, color, effScale, spread);
            return;
        }

        float tagEffScale = scale;
        if (maxWidth > 8f)
        {
            float tagW = ChatManager.GetStringSize(font, text, new Vector2(scale)).X;
            if (tagW > maxWidth)
            {
                tagEffScale = Math.Max(scale * 0.72f, scale * (maxWidth / tagW));
            }
        }

        Vector2 tagPos = new(MathF.Round(position.X), MathF.Round(position.Y + (scale - tagEffScale) * VisualGlyphHeightAt1x * 0.5f));
        // Always pass -1f to ChatManager so it NEVER word-wraps single-line UI labels onto multiple vertical lines!
        ChatManager.DrawColorCodedStringWithShadow(
            sb,
            font,
            text,
            tagPos,
            color,
            0f,
            Vector2.Zero,
            new Vector2(tagEffScale),
            -1f,
            spread);
    }

    public static void DrawVCentered(
        SpriteBatch sb,
        string? text,
        float x,
        float containerY,
        float containerHeight,
        Color color,
        float scale = 0.75f,
        float maxWidth = -1f,
        float spread = 1.25f)
    {
        if (string.IsNullOrEmpty(text))
            return;

        DynamicSpriteFont font = FontAssets.MouseText.Value;
        if (text.IndexOf('[') < 0)
        {
            (string fitted, float effScale) = ResolvePlainSingleLineFit(font, text, scale, maxWidth);
            float y = CenterY(containerY, containerHeight, effScale);
            DrawPlainStringWithShadow(sb, font, fitted, new Vector2(MathF.Round(x), y), color, effScale, spread);
            return;
        }

        float yTag = CenterY(containerY, containerHeight, scale);
        Draw(sb, text, new Vector2(x, yTag), color, scale, maxWidth, spread);
    }

    public static void DrawCentered(
        SpriteBatch sb,
        string? text,
        Rectangle container,
        Color color,
        float scale = 0.75f,
        float spread = 1.25f)
    {
        if (string.IsNullOrEmpty(text))
            return;

        float maxW = Math.Max(12f, container.Width - 6f);
        DynamicSpriteFont font = FontAssets.MouseText.Value;
        if (text.IndexOf('[') < 0)
        {
            (string fitted, float effScale) = ResolvePlainSingleLineFit(font, text, scale, maxW);
            float w = font.MeasureString(fitted).X * effScale;
            float x = MathF.Round(container.X + (container.Width - w) * 0.5f);
            float y = CenterY(container.Y, container.Height, effScale);
            DrawPlainStringWithShadow(sb, font, fitted, new Vector2(x, y), color, effScale, spread);
            return;
        }

        float tagW = MeasureWidth(text, scale);
        float xTag = container.X + (container.Width - MathF.Min(maxW, tagW)) * 0.5f;
        float yTag = CenterY(container.Y, container.Height, scale);
        Draw(sb, text, new Vector2(xTag, yTag), color, scale, maxW, spread);
    }

    private static (string text, float scale) ResolvePlainSingleLineFit(
        DynamicSpriteFont font,
        string text,
        float scale,
        float maxWidth)
    {
        if (maxWidth <= 0f)
            return (text, scale);

        float fullW = font.MeasureString(text).X * scale;
        if (fullW <= maxWidth)
            return (text, scale);

        // Gently shrink up to 16% first so slightly longer localized words (e.g. Russian button chips) stay intact!
        if (fullW <= maxWidth * 1.19f)
        {
            return (text, scale * (maxWidth / fullW));
        }

        int widthPx = Math.Max(8, (int)MathF.Floor(maxWidth));
        int scaleMilli = (int)MathF.Round(scale * 1000f);
        FitCacheKey key = new(text, widthPx, scaleMilli);
        if (_fitCache.TryGetValue(key, out FitCacheValue cached))
            return (cached.Text, cached.EffectiveScale);

        if (_fitCache.Count >= 512)
            _fitCache.Clear();

        float clampedScale = scale * 0.88f;
        if (font.MeasureString(text).X * clampedScale <= widthPx)
        {
            _fitCache[key] = new FitCacheValue(text, clampedScale);
            return (text, clampedScale);
        }

        const string ellipsis = "…";
        int lo = 1;
        int hi = text.Length - 1;
        string best = ellipsis;

        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            string candidate = string.Concat(text.AsSpan(0, mid).TrimEnd(), ellipsis);
            if (font.MeasureString(candidate).X * clampedScale <= widthPx)
            {
                best = candidate;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        _fitCache[key] = new FitCacheValue(best, clampedScale);
        return (best, clampedScale);
    }

    private static void DrawPlainStringWithShadow(
        SpriteBatch sb,
        DynamicSpriteFont font,
        string text,
        Vector2 pos,
        Color color,
        float scale,
        float spread)
    {
        float alpha = color.A / 255f;
        if (alpha <= 0.01f)
            return;

        Color shadow = Color.Black * (alpha * 0.82f);
        Vector2 vScale = new(scale);

        sb.DrawString(font, text, new Vector2(pos.X - spread, pos.Y), shadow, 0f, Vector2.Zero, vScale, SpriteEffects.None, 0f);
        sb.DrawString(font, text, new Vector2(pos.X + spread, pos.Y), shadow, 0f, Vector2.Zero, vScale, SpriteEffects.None, 0f);
        sb.DrawString(font, text, new Vector2(pos.X, pos.Y - spread), shadow, 0f, Vector2.Zero, vScale, SpriteEffects.None, 0f);
        sb.DrawString(font, text, new Vector2(pos.X, pos.Y + spread), shadow, 0f, Vector2.Zero, vScale, SpriteEffects.None, 0f);
        sb.DrawString(font, text, pos, color, 0f, Vector2.Zero, vScale, SpriteEffects.None, 0f);
    }
}
