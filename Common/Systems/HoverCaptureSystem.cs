#nullable enable
using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using CraftFlow.Common.Configs;
using CraftFlow.Core.Tracking;
using CraftFlow.UI.Primitives;
using CraftFlow.UI.Theme;
using CraftFlow.UI.Views;

namespace CraftFlow.Common.Systems;

public sealed class HoverCaptureGlobalItem : GlobalItem
{
    public override void ModifyTooltips(Item item, List<TooltipLine> tooltips)
    {
        if (item == null || item.IsAir)
            return;

        HoverCaptureSystem.NotifyVanillaTooltipHover(item.type);

        ClientConfig cfg = ClientConfig.Instance;

        // 1. "Needed for Pinned Recipe" smart tooltip line (only shown when actively needed!)
        if (cfg.ShowNeededForPinnedTooltip &&
            PinnedDemandTracker.TryGetMissingDemand(item.type, out NeededIngredientDemand demand))
        {
            string targetName = Lang.GetItemNameValue(demand.PrimaryTargetItemId);
            string suffix = demand.AdditionalTargetCount > 0 ? $" (+{demand.AdditionalTargetCount})" : string.Empty;
            string lineText = Language.GetTextValue(
                "Mods.CraftFlow.UI.Tooltips.NeededForPinned",
                targetName + suffix,
                demand.Owned,
                demand.Required);

            TooltipLine neededLine = new(Mod, "CraftFlowNeeded", lineText)
            {
                OverrideColor = new Color(115, 215, 255)
            };
            tooltips.Add(neededLine);
        }

        // 2. Instant Stat Comparison against currently equipped armor / held tool or weapon while holding Ctrl
        bool ctrlDown = Main.keyState.IsKeyDown(Keys.LeftControl) || Main.keyState.IsKeyDown(Keys.RightControl);
        if (ctrlDown && !Main.drawingPlayerChat)
        {
            string? cmpText = BuildEquippedComparisonLine(item, Main.LocalPlayer);
            if (!string.IsNullOrEmpty(cmpText))
            {
                TooltipLine cmpLine = new(Mod, "CraftFlowCompare", cmpText)
                {
                    OverrideColor = new Color(215, 228, 248)
                };
                tooltips.Add(cmpLine);
            }
        }
    }

    public override void PostDrawInInventory(
        Item item,
        SpriteBatch spriteBatch,
        Vector2 position,
        Rectangle frame,
        Color drawColor,
        Color itemColor,
        Vector2 origin,
        float scale)
    {
        // Only decorate open inventory/storage/shop slots (never our own UI, gameplay hotbar, or cursor-held mouseItem!)
        if (HoverCaptureSystem.IsDrawingCraftFlowUI ||
            !Main.playerInventory ||
            item == null ||
            item.IsAir ||
            ReferenceEquals(item, Main.mouseItem))
        {
            return;
        }

        if (!ProceduralTextures.EnsureInitialized())
            return;

        ThemePalette theme = UITheme.Current;

        // 1. EMI / NEI Double-Click Search Bar Inventory & Chest Highlight Mode!
        if (SidebarView.IsInventoryHighlightActive)
        {
            bool matched = SidebarView.HighlightedItemIds.Contains(item.type);
            int slotDim = Math.Max(22, (int)MathF.Round(40f * Main.inventoryScale));
            Rectangle slotBox = new((int)MathF.Round(position.X - slotDim * 0.5f), (int)MathF.Round(position.Y - slotDim * 0.5f), slotDim, slotDim);

            if (matched)
            {
                if (ProceduralTextures.SmallBorder != null)
                    ProceduralTextures.DrawNineSlice(spriteBatch, ProceduralTextures.SmallBorder, slotBox, ProceduralTextures.SmallCornerSlice, theme.GoldHighlight * 0.92f);
            }
            else if (ProceduralTextures.SmallFill != null)
            {
                ProceduralTextures.DrawNineSlice(spriteBatch, ProceduralTextures.SmallFill, slotBox, ProceduralTextures.SmallCornerSlice, Color.Black * 0.62f);
            }
        }

        if (!ClientConfig.Instance.HighlightNeededItemsInSlots || !PinnedDemandTracker.IsMissingIngredient(item.type))
            return;

        if (ProceduralTextures.CircleFill == null)
            return;

        float pulse = 0.55f + 0.45f * MathF.Sin(Main.GlobalTimeWrappedHourly * 5.8f);
        Color badgeCol = Color.Lerp(theme.AccentBlue, theme.GoldHighlight, pulse);

        // position is the center of the inventory slot in Vanilla ItemSlot.DrawItemIcon
        float offset = 16f * Main.inventoryScale;
        Vector2 badgeCenter = position + new Vector2(-offset, -offset);

        Rectangle outerRing = new((int)badgeCenter.X - 5, (int)badgeCenter.Y - 5, 10, 10);
        Rectangle innerDot = new((int)badgeCenter.X - 3, (int)badgeCenter.Y - 3, 6, 6);

        spriteBatch.Draw(ProceduralTextures.CircleFill, outerRing, Color.Black * 0.75f);
        spriteBatch.Draw(ProceduralTextures.CircleFill, innerDot, badgeCol);
    }

    private static string? BuildEquippedComparisonLine(Item candidate, Player? player)
    {
        if (player == null || !player.active)
            return null;

        Item? reference = FindEquippedCounterpart(candidate, player);
        if (reference == null || reference.IsAir || reference.type == candidate.type)
            return null;

        StringBuilder sb = new(96);
        string vsLabel = Language.GetTextValue("Mods.CraftFlow.UI.Tooltips.CompareVs", Lang.GetItemNameValue(reference.type));
        sb.Append(vsLabel).Append(": ");

        int added = 0;
        void AppendDelta(string label, int candVal, int refVal, string unit = "", bool invertBetter = false)
        {
            if (candVal <= 0 && refVal <= 0)
                return;

            int diff = candVal - refVal;
            if (added > 0)
                sb.Append(" • ");
            added++;

            if (diff == 0)
            {
                sb.Append($"{label} {candVal}{unit} (=)");
                return;
            }

            bool better = invertBetter ? diff < 0 : diff > 0;
            string hex = better ? "52D399" : "F87171";
            string sign = diff > 0 ? "+" : "";
            string arrow = better ? "▲" : "▼";
            sb.Append($"{label} [c/{hex}:{sign}{diff}{unit} {arrow}]");
        }

        if (candidate.damage > 0 || reference.damage > 0)
        {
            AppendDelta(Language.GetTextValue("Mods.CraftFlow.UI.Tooltips.StatDmg"), candidate.damage, reference.damage);
            AppendDelta(Language.GetTextValue("Mods.CraftFlow.UI.Tooltips.StatCrit"), candidate.crit, reference.crit, "%");
            if (candidate.useTime > 0 && reference.useTime > 0)
                AppendDelta(Language.GetTextValue("Mods.CraftFlow.UI.Tooltips.StatUseTime"), candidate.useTime, reference.useTime, "", invertBetter: true);
        }

        if (candidate.defense > 0 || reference.defense > 0)
        {
            AppendDelta(Language.GetTextValue("Mods.CraftFlow.UI.Tooltips.StatDef"), candidate.defense, reference.defense);
        }

        if (candidate.pick > 0 || reference.pick > 0)
            AppendDelta(Language.GetTextValue("Mods.CraftFlow.UI.Tooltips.StatPick"), candidate.pick, reference.pick, "%");
        if (candidate.axe > 0 || reference.axe > 0)
            AppendDelta(Language.GetTextValue("Mods.CraftFlow.UI.Tooltips.StatAxe"), candidate.axe * 5, reference.axe * 5, "%");
        if (candidate.hammer > 0 || reference.hammer > 0)
            AppendDelta(Language.GetTextValue("Mods.CraftFlow.UI.Tooltips.StatHammer"), candidate.hammer, reference.hammer, "%");

        if (candidate.wingSlot > 0 && reference.wingSlot > 0 &&
            candidate.wingSlot < ArmorIDs.Wing.Sets.Stats.Length &&
            reference.wingSlot < ArmorIDs.Wing.Sets.Stats.Length)
        {
            WingStats cw = ArmorIDs.Wing.Sets.Stats[candidate.wingSlot];
            WingStats rw = ArmorIDs.Wing.Sets.Stats[reference.wingSlot];
            if (cw.FlyTime > 0 || rw.FlyTime > 0)
            {
                float diffSec = (cw.FlyTime - rw.FlyTime) / 60f;
                if (added > 0)
                    sb.Append(" • ");
                added++;
                string flyLabel = Language.GetTextValue("Mods.CraftFlow.UI.Tooltips.StatWingTime");
                if (MathF.Abs(diffSec) < 0.01f)
                {
                    sb.Append($"{flyLabel} {cw.FlyTime / 60f:0.0}s (=)");
                }
                else
                {
                    bool better = diffSec > 0f;
                    string hex = better ? "52D399" : "F87171";
                    string sign = diffSec > 0f ? "+" : "";
                    string arrow = better ? "▲" : "▼";
                    sb.Append($"{flyLabel} [c/{hex}:{sign}{diffSec:0.0}s {arrow}]");
                }
            }
        }

        return added > 0 ? sb.ToString() : null;
    }

    private static Item? FindEquippedCounterpart(Item candidate, Player player)
    {
        if (candidate.headSlot >= 0 && player.armor is { Length: > 0 })
            return player.armor[0];
        if (candidate.bodySlot >= 0 && player.armor is { Length: > 1 })
            return player.armor[1];
        if (candidate.legSlot >= 0 && player.armor is { Length: > 2 })
            return player.armor[2];

        if (candidate.wingSlot > 0 && player.armor != null)
        {
            int maxAccSlot = Math.Min(10, player.armor.Length);
            for (int i = 3; i < maxAccSlot; i++)
            {
                if (player.armor[i] is { IsAir: false, wingSlot: > 0 })
                    return player.armor[i];
            }
        }

        if (candidate.pick > 0)
        {
            for (int i = 0; i < 50; i++)
                if (player.inventory[i] is { IsAir: false, pick: > 0 })
                    return player.inventory[i];
        }

        if (candidate.axe > 0 && candidate.pick == 0)
        {
            for (int i = 0; i < 50; i++)
                if (player.inventory[i] is { IsAir: false, axe: > 0 })
                    return player.inventory[i];
        }

        if (candidate.damage > 0 && !candidate.accessory && candidate.ammo == AmmoID.None)
        {
            if (player.HeldItem is { IsAir: false, damage: > 0 })
                return player.HeldItem;

            for (int i = 0; i < 10; i++)
                if (player.inventory[i] is { IsAir: false, damage: > 0 })
                    return player.inventory[i];
        }

        return null;
    }
}

public sealed class HoverCaptureSystem : ModSystem
{
    private static int _vanillaTooltipHoveredType;
    private static int _craftFlowHoveredType;
    private static int _lastResolvedHoveredType;

    private static int _requestedItemTooltipId;
    private static string? _requestedExtraHint;
    private static string? _requestedSimpleTooltip;

    private static Item? _tooltipScratchItem;
    private static int _tooltipScratchItemType;

    public static bool IsDrawingCraftFlowUI { get; set; }

    public static int ActiveHoveredItemId
    {
        get
        {
            if (_craftFlowHoveredType > ItemID.None)
                return _craftFlowHoveredType;

            if (Main.HoverItem != null && !Main.HoverItem.IsAir)
                return Main.HoverItem.type;

            if (_vanillaTooltipHoveredType > ItemID.None)
                return _vanillaTooltipHoveredType;

            return _lastResolvedHoveredType;
        }
    }

    public static void BeginDrawPass()
    {
        int vanillaNow = (Main.HoverItem != null && !Main.HoverItem.IsAir) ? Main.HoverItem.type : ItemID.None;
        _craftFlowHoveredType = ItemID.None;
        _requestedItemTooltipId = ItemID.None;
        _requestedExtraHint = null;
        _requestedSimpleTooltip = null;
        if (vanillaNow > ItemID.None)
            _vanillaTooltipHoveredType = vanillaNow;
    }

    public static void EndDrawPass()
    {
        if (_craftFlowHoveredType > ItemID.None)
            _lastResolvedHoveredType = _craftFlowHoveredType;
        else if (Main.HoverItem != null && !Main.HoverItem.IsAir)
            _lastResolvedHoveredType = Main.HoverItem.type;
        else if (_vanillaTooltipHoveredType > ItemID.None)
            _lastResolvedHoveredType = _vanillaTooltipHoveredType;
        else
            _lastResolvedHoveredType = ItemID.None;

        _vanillaTooltipHoveredType = ItemID.None;
    }

    public static void NotifyVanillaTooltipHover(int itemType)
    {
        if (itemType > ItemID.None)
            _vanillaTooltipHoveredType = itemType;
    }

    public static void SetCraftFlowHoveredItem(int itemType, bool showItemTooltip = true, string? extraHint = null)
    {
        if (itemType <= ItemID.None)
            return;

        _craftFlowHoveredType = itemType;
        if (showItemTooltip)
        {
            _requestedItemTooltipId = itemType;
            _requestedExtraHint = extraHint;
        }
    }

    public static void RequestSimpleTooltip(string text)
    {
        if (!string.IsNullOrEmpty(text))
            _requestedSimpleTooltip = text;
    }

    public static void ApplyDeferredTooltips(SpriteBatch spriteBatch)
    {
        if (_requestedItemTooltipId > ItemID.None)
        {
            _tooltipScratchItem ??= new Item();
            if (_tooltipScratchItemType != _requestedItemTooltipId || _tooltipScratchItem.type != _requestedItemTooltipId)
            {
                _tooltipScratchItem.SetDefaults(_requestedItemTooltipId);
                _tooltipScratchItemType = _requestedItemTooltipId;
            }

            Main.HoverItem = _tooltipScratchItem;
            Main.hoverItemName = _tooltipScratchItem.Name;

            if (!string.IsNullOrEmpty(_requestedExtraHint))
            {
                DrawAuxiliaryHintPill(spriteBatch, _requestedExtraHint);
            }
            return;
        }

        if (!string.IsNullOrEmpty(_requestedSimpleTooltip))
        {
            DrawSimpleGlassTooltip(spriteBatch, _requestedSimpleTooltip);
        }
    }

    private static void DrawAuxiliaryHintPill(SpriteBatch sb, string hint)
    {
        const float scale = 0.72f;
        int w = (int)MathF.Ceiling(UITextRenderer.MeasureWidth(hint, scale)) + 18;
        int h = (int)MathF.Ceiling(UITextRenderer.GetVisualHeight(scale)) + 12;

        int x = Main.mouseX + 16;
        int y = Main.mouseY - h - 8;
        if (x + w > Main.screenWidth - 8)
            x = Main.screenWidth - w - 8;
        if (y < 8)
            y = Main.mouseY + 26;

        ThemePalette theme = UITheme.Current;
        Rectangle box = new(x, y, w, h);
        ProceduralTextures.DrawPanel(sb, box, theme.HeaderBg, theme.SlotHoverBorder, withShadow: true);
        UITextRenderer.DrawCentered(sb, hint, box, theme.TextSecondary, scale);
    }

    private static void DrawSimpleGlassTooltip(SpriteBatch sb, string text)
    {
        const float scale = 0.76f;
        int w = (int)MathF.Ceiling(UITextRenderer.MeasureWidth(text, scale)) + 20;
        int h = (int)MathF.Ceiling(UITextRenderer.GetVisualHeight(scale)) + 14;

        int x = Main.mouseX + 16;
        int y = Main.mouseY + 18;
        if (x + w > Main.screenWidth - 8)
            x = Main.screenWidth - w - 8;
        if (y + h > Main.screenHeight - 8)
            y = Main.mouseY - h - 8;

        ThemePalette theme = UITheme.Current;
        Rectangle box = new(x, y, w, h);
        ProceduralTextures.DrawPanel(sb, box, theme.HeaderBg, theme.SlotHoverBorder, withShadow: true);
        UITextRenderer.DrawCentered(sb, text, box, theme.TextPrimary, scale);
    }

    public override void OnModUnload()
    {
        _tooltipScratchItem = null;
        _tooltipScratchItemType = 0;
        _lastResolvedHoveredType = 0;
        _vanillaTooltipHoveredType = 0;
        _craftFlowHoveredType = 0;
        IsDrawingCraftFlowUI = false;
    }
}
