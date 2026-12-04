#nullable enable
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.Localization;
using CraftFlow.Common.Systems;
using CraftFlow.Core.Integration;
using CraftFlow.Core.Tracking;
using CraftFlow.UI.Theme;

namespace CraftFlow.UI.Primitives;

public enum GridItemClickAction
{
    None,
    OpenRecipes,
    OpenUses,
    OpenTree,
    ToggleBookmark,
    TogglePinToHud
}

public sealed class VirtualItemGrid
{
    public Rectangle Bounds { get; set; }
    public int CellSize { get; set; } = 40;
    public int CellGap { get; set; } = 4;
    public bool ShowStorageHintsOnHover { get; set; }
    public bool ShowOwnedStackCounts { get; set; }

    public event Action<int, GridItemClickAction>? OnItemAction;

    private readonly SmoothScrollContainer _scroll = new();
    private IReadOnlyList<int> _items = Array.Empty<int>();
    private HashSet<int>? _craftableSet;
    private HashSet<int>? _bookmarkedSet;
    private HashSet<int>? _pinnedSet;

    private int _hoveredIndex = -1;
    private float _hoverHighlightAnim;

    public int Columns => Math.Max(1, (Bounds.Width - 10 + CellGap) / (CellSize + CellGap));

    public void BindItems(
        IReadOnlyList<int> items,
        HashSet<int>? craftableSet = null,
        HashSet<int>? bookmarkedSet = null,
        HashSet<int>? pinnedSet = null,
        bool resetScroll = false)
    {
        _items = items;
        _craftableSet = craftableSet;
        _bookmarkedSet = bookmarkedSet;
        _pinnedSet = pinnedSet;
        if (resetScroll)
            _scroll.ResetScroll();
    }

    public void Update(float deltaTime)
    {
        int cols = Columns;
        int totalRows = (_items.Count + cols - 1) / cols;
        int stride = CellSize + CellGap;
        float contentHeight = totalRows > 0 ? totalRows * stride - CellGap : 0f;

        _scroll.ViewportBounds = Bounds;
        _scroll.ContentHeight = contentHeight;
        _scroll.ScrollStepPixels = stride * 1.5f;
        _scroll.Update(deltaTime);

        Point mouse = new(Main.mouseX, Main.mouseY);
        int newHovered = -1;

        if (Bounds.Contains(mouse) && mouse.X < Bounds.Right - (_scroll.HasScrollbar ? 8 : 0))
        {
            float localX = mouse.X - Bounds.X;
            float localY = mouse.Y - Bounds.Y + _scroll.CurrentScroll;
            int col = (int)MathF.Floor(localX / stride);
            int row = (int)MathF.Floor(localY / stride);

            if (col >= 0 && col < cols && row >= 0)
            {
                float inCellX = localX - col * stride;
                float inCellY = localY - row * stride;
                if (inCellX <= CellSize && inCellY <= CellSize)
                {
                    int idx = row * cols + col;
                    if (idx >= 0 && idx < _items.Count)
                        newHovered = idx;
                }
            }
        }

        if (newHovered != _hoveredIndex)
        {
            _hoveredIndex = newHovered;
            _hoverHighlightAnim = 0.35f;
        }
        _hoverHighlightAnim = AnimationHelper.Damp(_hoverHighlightAnim, _hoveredIndex >= 0 ? 1f : 0f, 20f, deltaTime);

        if (_hoveredIndex >= 0 && _hoveredIndex < _items.Count)
        {
            int itemId = _items[_hoveredIndex];
            string? locHint = ShowStorageHintsOnHover && InventoryScanner.GetOwnedCount(itemId) > 0
                ? InventoryScanner.BuildCompactLocationSummary(itemId)
                : null;
            HoverCaptureSystem.SetCraftFlowHoveredItem(itemId, showItemTooltip: true, extraHint: locHint);

            bool altDown = Main.keyState.IsKeyDown(Keys.LeftAlt) || Main.keyState.IsKeyDown(Keys.RightAlt);
            bool shiftDown = Main.keyState.IsKeyDown(Keys.LeftShift) || Main.keyState.IsKeyDown(Keys.RightShift);
            bool ctrlDown = Main.keyState.IsKeyDown(Keys.LeftControl) || Main.keyState.IsKeyDown(Keys.RightControl);

            if (UIButtonHelper.JustLeftClicked)
            {
                UIButtonHelper.ConsumeLeftClick();
                if (ctrlDown && Main.drawingPlayerChat)
                {
                    UISoundHelper.PlayClick();
                    ChatShareHelper.AppendItemTagToChat(itemId);
                }
                else if (altDown)
                {
                    UISoundHelper.PlayPin();
                    OnItemAction?.Invoke(itemId, GridItemClickAction.ToggleBookmark);
                }
                else if (shiftDown)
                {
                    UISoundHelper.PlayPin();
                    OnItemAction?.Invoke(itemId, GridItemClickAction.TogglePinToHud);
                }
                else
                {
                    UISoundHelper.PlayOpen();
                    OnItemAction?.Invoke(itemId, GridItemClickAction.OpenRecipes);
                }
            }
            else if (UIButtonHelper.JustRightClicked)
            {
                UIButtonHelper.ConsumeRightClick();
                if (altDown && InventoryScanner.GetOwnedCount(itemId) > 0)
                {
                    WorldChestBeaconSystem.PingItemChests(itemId);
                }
                else
                {
                    UISoundHelper.PlayOpen();
                    OnItemAction?.Invoke(itemId, GridItemClickAction.OpenUses);
                }
            }
            else if (UIButtonHelper.JustMiddleClicked)
            {
                UIButtonHelper.ConsumeMiddleClick();
                UISoundHelper.PlayOpen();
                OnItemAction?.Invoke(itemId, GridItemClickAction.OpenTree);
            }
        }
    }

    public void Draw(SpriteBatch sb, float opacity = 1f)
    {
        if (Bounds.Width <= 0 || Bounds.Height <= 0 || opacity <= 0.01f)
            return;

        ThemePalette theme = UITheme.Current;

        if (_items.Count == 0)
        {
            string emptyMsg = Language.GetTextValue("Mods.CraftFlow.UI.Inspector.NoSourcesFound");
            float w = UITextRenderer.MeasureWidth(emptyMsg, 0.74f);
            float tx = Bounds.X + MathF.Max(8f, (Bounds.Width - w) * 0.5f);
            float ty = Bounds.Y + Bounds.Height * 0.38f;
            UITextRenderer.Draw(sb, emptyMsg, new Vector2(tx, ty), theme.TextMuted * opacity, 0.74f, Bounds.Width - 16f);
            return;
        }

        if (!ScissorClipHelper.BeginClip(sb, Bounds, out ScissorClipBackup clip))
            return;

        int cols = Columns;
        int stride = CellSize + CellGap;
        float scrollY = _scroll.CurrentScroll;

        int firstRow = Math.Max(0, (int)MathF.Floor(scrollY / stride));
        int lastRow = Math.Max(firstRow, (int)MathF.Ceiling((scrollY + Bounds.Height) / stride));
        int totalRows = (_items.Count + cols - 1) / cols;
        if (lastRow >= totalRows)
            lastRow = totalRows - 1;

        for (int row = firstRow; row <= lastRow; row++)
        {
            int cellY = (int)MathF.Round(Bounds.Y + row * stride - scrollY);
            for (int col = 0; col < cols; col++)
            {
                int idx = row * cols + col;
                if (idx >= _items.Count)
                    break;

                int itemId = _items[idx];
                int cellX = Bounds.X + col * stride;
                Rectangle cellRect = new(cellX, cellY, CellSize, CellSize);

                bool isHovered = idx == _hoveredIndex;
                bool isCraftable = _craftableSet != null && _craftableSet.Contains(itemId);
                bool isBookmarked = _bookmarkedSet != null && _bookmarkedSet.Contains(itemId);
                bool isPinned = _pinnedSet != null && _pinnedSet.Contains(itemId);

                Color fill = isHovered
                    ? Color.Lerp(theme.SlotBg * 0.72f, theme.SlotHoverBg, _hoverHighlightAnim)
                    : theme.SlotBg * 0.65f;

                Color border = isHovered
                    ? Color.Lerp(theme.SubtleBorder * 0.65f, theme.SlotHoverBorder, _hoverHighlightAnim)
                    : (isPinned ? theme.AccentGreen * 0.65f : theme.SubtleBorder * 0.52f);

                ProceduralTextures.DrawSlotBox(sb, cellRect, fill * opacity, border * opacity);

                if (isHovered && _hoverHighlightAnim > 0.05f)
                {
                    Color rCol = ItemIconRenderer.GetItemRarityColor(itemId);
                    ProceduralTextures.DrawRadialGlow(sb, cellRect, rCol * (0.26f * _hoverHighlightAnim * opacity));
                }

                float iconPop = isHovered ? (1f + 0.11f * _hoverHighlightAnim) : 1f;
                int shownCount = ShowOwnedStackCounts ? Math.Max(1, InventoryScanner.GetOwnedCount(itemId)) : 1;
                ItemIconRenderer.DrawItemInSlot(sb, itemId, cellRect, shownCount, opacity, iconPop);

                if (isCraftable && ProceduralTextures.CircleFill != null)
                {
                    Rectangle dot = new(cellRect.Right - 8, cellRect.Y + 3, 5, 5);
                    sb.Draw(ProceduralTextures.CircleFill, dot, theme.AccentGreen * opacity);
                }

                if (isBookmarked && ProceduralTextures.CircleFill != null)
                {
                    Rectangle starDot = new(cellRect.X + 3, cellRect.Y + 3, 5, 5);
                    sb.Draw(ProceduralTextures.CircleFill, starDot, theme.GoldHighlight * opacity);
                }
            }
        }

        ScissorClipHelper.EndClip(sb, in clip);
        _scroll.DrawScrollbar(sb, opacity);
    }
}
