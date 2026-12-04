#nullable enable
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.UI;
using CraftFlow.Core.Tracking;
using CraftFlow.UI.Primitives;
using CraftFlow.UI.Theme;

namespace CraftFlow.Common.Systems;

/// <summary>
/// Renders client-side glowing world beacons, floating item badges, and directional indicators
/// over world chests containing a pinged material ("Where is my item?!").
/// </summary>
public sealed class WorldChestBeaconSystem : ModSystem
{
    private struct ActiveChestBeacon
    {
        public Point16 TileTopLeft;
        public int ItemId;
        public int Count;
        public float RemainingSeconds;
        public float TotalSeconds;
    }

    private static readonly List<ActiveChestBeacon> _beacons = new(12);
    private static readonly List<StorageLocationEntry> _queryScratch = new(12);

    public static bool PingItemChests(int itemId, int[]? groupValidIds = null)
    {
        if (Main.dedServ || itemId <= ItemID.None)
            return false;

        InventoryScanner.QueryItemLocations(itemId, groupValidIds, _queryScratch);

        int added = 0;
        for (int i = 0; i < _queryScratch.Count; i++)
        {
            StorageLocationEntry loc = _queryScratch[i];
            if (loc.Kind != StorageSourceKind.WorldChest)
                continue;

            UpsertBeacon(loc.ChestTilePos, itemId, loc.Count, duration: 5.5f);
            added++;
        }

        if (added > 0)
        {
            UISoundHelper.PlayPing();
            return true;
        }

        return false;
    }

    private static void UpsertBeacon(Point16 pos, int itemId, int count, float duration)
    {
        for (int i = 0; i < _beacons.Count; i++)
        {
            if (_beacons[i].TileTopLeft == pos)
            {
                _beacons[i] = new ActiveChestBeacon
                {
                    TileTopLeft = pos,
                    ItemId = itemId,
                    Count = count,
                    RemainingSeconds = duration,
                    TotalSeconds = duration
                };
                return;
            }
        }

        if (_beacons.Count >= 16)
            _beacons.RemoveAt(0);

        _beacons.Add(new ActiveChestBeacon
        {
            TileTopLeft = pos,
            ItemId = itemId,
            Count = count,
            RemainingSeconds = duration,
            TotalSeconds = duration
        });
    }

    public override void UpdateUI(GameTime gameTime)
    {
        if (Main.dedServ || Main.gameMenu || _beacons.Count == 0)
            return;

        float dt = (float)gameTime.ElapsedGameTime.TotalSeconds;
        for (int i = _beacons.Count - 1; i >= 0; i--)
        {
            ActiveChestBeacon b = _beacons[i];
            b.RemainingSeconds -= dt;
            if (b.RemainingSeconds <= 0f)
                _beacons.RemoveAt(i);
            else
                _beacons[i] = b;
        }
    }

    public override void OnWorldUnload()
    {
        _beacons.Clear();
    }

    public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
    {
        if (Main.dedServ)
            return;

        int invIdx = layers.FindIndex(static l => l.Name.Equals("Vanilla: Entity Markers", StringComparison.Ordinal));
        if (invIdx < 0)
            invIdx = layers.FindIndex(static l => l.Name.Equals("Vanilla: Inventory", StringComparison.Ordinal));
        if (invIdx < 0)
            invIdx = 0;

        layers.Insert(invIdx, new LegacyGameInterfaceLayer(
            "CraftFlow: Chest Beacons",
            delegate
            {
                if (!Main.gameMenu && _beacons.Count > 0)
                {
                    DrawAllBeacons(Main.spriteBatch);
                }
                return true;
            },
            InterfaceScaleType.UI));
    }

    private static void DrawAllBeacons(SpriteBatch sb)
    {
        if (!ProceduralTextures.EnsureInitialized())
            return;

        ThemePalette theme = UITheme.Current;
        float time = Main.GlobalTimeWrappedHourly;

        for (int i = 0; i < _beacons.Count; i++)
        {
            ActiveChestBeacon b = _beacons[i];
            float fadeIn = Math.Clamp((b.TotalSeconds - b.RemainingSeconds) / 0.18f, 0f, 1f);
            float fadeOut = Math.Clamp(b.RemainingSeconds / 0.75f, 0f, 1f);
            float alpha = fadeIn * fadeOut;
            if (alpha <= 0.02f)
                continue;

            // Convert 2x2 chest world coordinates to UI screen coordinates accurately across GameZoomTarget and UIScale
            Vector2 worldTopLeft = new(b.TileTopLeft.X * 16f, b.TileTopLeft.Y * 16f);
            Vector2 worldBottomRight = worldTopLeft + new Vector2(32f, 32f);

            Vector2 screenTL = Vector2.Transform(worldTopLeft - Main.screenPosition, Main.GameViewMatrix.ZoomMatrix);
            Vector2 screenBR = Vector2.Transform(worldBottomRight - Main.screenPosition, Main.GameViewMatrix.ZoomMatrix);

            Vector2 uiTL = screenTL / Main.UIScale;
            Vector2 uiBR = screenBR / Main.UIScale;

            float pulse = 0.5f + 0.5f * MathF.Sin(time * 7.5f + i);
            int pad = (int)MathF.Round(3f + pulse * 3f);

            Rectangle chestRect = new(
                (int)MathF.Round(uiTL.X) - pad,
                (int)MathF.Round(uiTL.Y) - pad,
                Math.Max(20, (int)MathF.Round(uiBR.X - uiTL.X) + pad * 2),
                Math.Max(20, (int)MathF.Round(uiBR.Y - uiTL.Y) + pad * 2));

            Rectangle screenBounds = new(16, 16, Main.screenWidth - 32, Main.screenHeight - 32);

            if (chestRect.Intersects(screenBounds))
            {
                Color glowFill = theme.GoldHighlight * (0.14f * alpha * (0.7f + 0.3f * pulse));
                Color glowBorder = Color.Lerp(theme.AccentBlue, theme.GoldHighlight, pulse) * (0.95f * alpha);

                ProceduralTextures.DrawSlotBox(sb, chestRect, glowFill, glowBorder);

                // Floating item callout pill bobbing gently above the chest
                float bob = MathF.Sin(time * 4.2f + i) * 4f;
                string countTxt = ItemIconRenderer.FormatMultiplierCount(b.Count);
                int textW = (int)MathF.Ceiling(UITextRenderer.MeasureWidth(countTxt, 0.72f));
                int pillW = 30 + textW + 10;
                int pillH = 28;
                int pillX = chestRect.X + (chestRect.Width - pillW) / 2;
                int pillY = (int)MathF.Round(chestRect.Y - pillH - 8f + bob);

                Rectangle badgeRect = new(pillX, pillY, pillW, pillH);
                ProceduralTextures.DrawPanel(sb, badgeRect, theme.HeaderBg * alpha, glowBorder, withShadow: true);

                Rectangle iconBox = new(badgeRect.X + 4, badgeRect.Y + 2, 24, 24);
                ItemIconRenderer.DrawItemInSlot(sb, b.ItemId, iconBox, 1, alpha, 1.15f);
                UITextRenderer.DrawVCentered(sb, countTxt, iconBox.Right + 3, badgeRect.Y, badgeRect.Height, theme.GoldHighlight * alpha, 0.72f);

                // Subtle rising sparkle particles
                if (ProceduralTextures.CircleFill != null)
                {
                    for (int p = 0; p < 3; p++)
                    {
                        float phase = (time * 1.1f + p * 0.33f + i * 0.17f) % 1f;
                        float sx = chestRect.X + chestRect.Width * (0.2f + 0.3f * p) + MathF.Sin(phase * 6f + p) * 4f;
                        float sy = chestRect.Bottom - phase * (chestRect.Height + 18f);
                        float sAlpha = MathF.Sin(phase * MathF.PI) * alpha;
                        sb.Draw(ProceduralTextures.CircleFill, new Rectangle((int)sx, (int)sy, 5, 5), theme.GoldHighlight * sAlpha);
                    }
                }
            }
            else
            {
                // Off-screen edge pointer pill so player sees which direction to walk!
                Vector2 screenCenter = new(Main.screenWidth * 0.5f, Main.screenHeight * 0.5f);
                Vector2 targetCenter = (uiTL + uiBR) * 0.5f;
                Vector2 dir = targetCenter - screenCenter;
                if (dir.LengthSquared() > 1f)
                {
                    dir.Normalize();
                    float halfW = Main.screenWidth * 0.5f - 48f;
                    float halfH = Main.screenHeight * 0.5f - 48f;
                    float tx = dir.X != 0f ? MathF.Abs(halfW / dir.X) : float.MaxValue;
                    float ty = dir.Y != 0f ? MathF.Abs(halfH / dir.Y) : float.MaxValue;
                    float t = MathF.Min(tx, ty);
                    Vector2 edgePos = screenCenter + dir * t;

                    Rectangle edgePill = new((int)edgePos.X - 18, (int)edgePos.Y - 18, 36, 36);
                    Color rim = Color.Lerp(theme.AccentBlue, theme.GoldHighlight, pulse) * alpha;
                    ProceduralTextures.DrawPanel(sb, edgePill, theme.HeaderBg * alpha, rim, withShadow: true);
                    ItemIconRenderer.DrawItemInSlot(sb, b.ItemId, edgePill, b.Count, alpha);
                }
            }
        }
    }
}
