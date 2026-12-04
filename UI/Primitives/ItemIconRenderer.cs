#nullable enable
using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.GameContent;
using Terraria.GameContent.UI;
using Terraria.ID;
using Terraria.UI;
using CraftFlow.UI.Theme;

namespace CraftFlow.UI.Primitives;

public static class ItemIconRenderer
{
    private static readonly string[] _cachedSmallCounts = BuildSmallCountCache();
    private static readonly string[] _cachedMultiplierCounts = BuildMultiplierCache();

    private static string[] BuildSmallCountCache()
    {
        string[] arr = new string[1000];
        arr[0] = "0";
        for (int i = 1; i < arr.Length; i++)
            arr[i] = i.ToString();
        return arr;
    }

    private static string[] BuildMultiplierCache()
    {
        string[] arr = new string[1000];
        arr[0] = "x0";
        for (int i = 1; i < arr.Length; i++)
            arr[i] = "x" + i.ToString();
        return arr;
    }

    public static string FormatCompactCount(int count)
    {
        if (count >= 0 && count < _cachedSmallCounts.Length)
            return _cachedSmallCounts[count];
        if (count >= 1_000_000)
            return $"{count / 1_000_000f:0.#}M";
        if (count >= 10_000)
            return $"{count / 1_000}k";
        if (count >= 1_000)
            return $"{count / 1_000f:0.#}k";
        return count.ToString();
    }

    public static string FormatMultiplierCount(int count)
    {
        if (count >= 0 && count < _cachedMultiplierCounts.Length)
            return _cachedMultiplierCounts[count];
        return "x" + FormatCompactCount(count);
    }

    public static Color GetItemRarityColor(int itemId)
    {
        if (itemId <= ItemID.None || !ContentSamples.ItemsByType.TryGetValue(itemId, out Item? sample) || sample == null)
            return UITheme.Current.TextPrimary;

        if (sample.expert)
            return new Color(Main.DiscoR, Main.DiscoG, Main.DiscoB);

        if (sample.master)
            return new Color(255, (byte)(Main.masterColor * 200f), 0);

        if (sample.rare == ItemRarityID.White)
            return UITheme.Current.TextPrimary;

        try
        {
            Color c = ItemRarity.GetColor(sample.rare);
            // Slightly brighten dark rarities (like Gray -1) so titles stay crisp on dark glass
            return Color.Lerp(c, Color.White, 0.18f);
        }
        catch
        {
            return UITheme.Current.TextPrimary;
        }
    }

    public static void DrawItemInSlot(
        SpriteBatch sb,
        int itemId,
        Rectangle slotRect,
        int stack = 1,
        float opacity = 1f,
        float iconScaleMultiplier = 1f)
    {
        if (itemId <= ItemID.None || !ContentSamples.ItemsByType.TryGetValue(itemId, out Item? sample) || sample == null)
            return;

        if (itemId < TextureAssets.Item.Length && TextureAssets.Item[itemId] is { State: AssetState.NotLoaded })
        {
            Main.instance.LoadItem(itemId);
        }

        Vector2 center = new(slotRect.X + slotRect.Width * 0.5f, slotRect.Y + slotRect.Height * 0.5f);
        float maxIconDim = MathF.Max(12f, MathF.Min(slotRect.Width, slotRect.Height) - 10f) * iconScaleMultiplier;
        float clampedOpacity = MathHelper.Clamp(opacity, 0f, 1f);
        if (clampedOpacity <= 0.01f)
            return;

        try
        {
            if (clampedOpacity >= 0.99f)
            {
                ItemSlot.DrawItemIcon(sample, ItemSlot.Context.InventoryItem, sb, center, 1f, maxIconDim, Color.White);
            }
            else
            {
                // Vanilla Item.GetAlpha(tint) ignores 'tint' for fullbright/fiery items (Flamarang, Fiery Greatsword,
                // Molten gear, Hellstone, Fallen Star, Souls, Torches), returning 100% opaque white even when fading out!
                // Multiply the post-GetAlpha color by clampedOpacity so every item fades smoothly without ghosting.
                Main.GetItemDrawFrame(itemId, out Texture2D itemTex, out Rectangle itemFrame);
                if (itemTex != null && itemFrame.Width > 0 && itemFrame.Height > 0)
                {
                    int largestSide = Math.Max(itemFrame.Width, itemFrame.Height);
                    float drawScale = largestSide > maxIconDim ? (maxIconDim / largestSide) : 1f;
                    Vector2 origin = itemFrame.Size() * 0.5f;

                    Color baseCol = sample.GetAlpha(Color.White) * clampedOpacity;
                    sb.Draw(itemTex, center, itemFrame, baseCol, 0f, origin, drawScale, SpriteEffects.None, 0f);

                    if (sample.color != Color.Transparent)
                    {
                        Color overlayCol = sample.GetColor(Color.White) * clampedOpacity;
                        sb.Draw(itemTex, center, itemFrame, overlayCol, 0f, origin, drawScale, SpriteEffects.None, 0f);
                    }
                }
            }
        }
        catch
        {
            // Safeguard against broken third-party item PreDraw/PostDraw hooks
        }

        if (stack > 1)
        {
            DrawStackBadge(sb, slotRect, FormatCompactCount(stack), UITheme.Current.TextPrimary * clampedOpacity);
        }
    }

    public static void DrawStackBadge(SpriteBatch sb, Rectangle slotRect, string text, Color color, float scale = 0.68f)
    {
        if (string.IsNullOrEmpty(text))
            return;

        float width = UITextRenderer.MeasureWidth(text, scale);
        Vector2 pos = new(
            slotRect.Right - width - 3.5f,
            UITextRenderer.BottomAlignY(slotRect.Bottom, 2.5f, scale));

        UITextRenderer.Draw(sb, text, pos, color, scale, -1f, 1.25f);
    }

    public static void DrawTopLeftBadge(SpriteBatch sb, Rectangle slotRect, string text, Color textColor, Color bgColor, float scale = 0.58f)
    {
        if (string.IsNullOrEmpty(text))
            return;

        float textW = UITextRenderer.MeasureWidth(text, scale);
        int w = Math.Max(14, (int)MathF.Ceiling(textW) + 8);
        int h = Math.Max(13, (int)MathF.Ceiling(UITextRenderer.GetVisualHeight(scale)) + 5);
        Rectangle pill = new(slotRect.X + 2, slotRect.Y + 2, w, h);
        ProceduralTextures.DrawSlotBox(sb, pill, bgColor, Color.Transparent);
        UITextRenderer.DrawCentered(sb, text, pill, textColor, scale, 1.1f);
    }
}
