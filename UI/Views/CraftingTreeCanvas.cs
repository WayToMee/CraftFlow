#nullable enable
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.Localization;
using CraftFlow.Common.Systems;
using CraftFlow.Core.Graph;
using CraftFlow.Core.Indexing;
using CraftFlow.Core.Integration;
using CraftFlow.Core.Tracking;
using CraftFlow.UI.Primitives;
using CraftFlow.UI.Theme;

namespace CraftFlow.UI.Views;

public sealed class CraftingTreeCanvas : ICraftingTreeSubView
{
    private const int SummarySidebarWidth = 186;

    public Rectangle Bounds { get; set; }
    public int TargetQuantity => _targetQuantity;
    public bool IsInteracting => _isPanning;
    public Func<int, int>? OwnedCountProvider { get; set; }
    public Action<int, bool>? OnNavigateItem { get; set; }

    public void CancelInteraction() => _isPanning = false;

    private readonly FilterChip _fitViewBtn = new() { UseBoxShape = true };
    private readonly FilterChip _resetZoomBtn = new() { UseBoxShape = true };
    private readonly FilterChip _upgradeToggleBtn = new() { UseBoxShape = true };
    private readonly FilterChip _qtyMinusBtn = new() { UseBoxShape = true, Glyph = UIGlyphKind.MinimizeDash };
    private readonly FilterChip _qtyDisplayChip = new() { UseBoxShape = true };
    private readonly FilterChip _qtyPlusBtn = new() { UseBoxShape = true, Glyph = UIGlyphKind.Plus };
    private readonly FilterChip _restorePrunedBtn = new() { UseBoxShape = true };
    private readonly FilterChip _toggleDrawerBtn = new() { UseBoxShape = true, Glyph = UIGlyphKind.SidebarPanel };
    private readonly FilterChip _shareChatBtn = new() { UseBoxShape = true };
    private readonly SmoothScrollContainer _summaryScroll = new();

    private readonly CraftingSummaryResult _summary = new();
    private readonly List<CraftingTreeNode> _flatNodes = new(256);
    private readonly HashSet<int> _highlightedAncestorNodeIds = new(32);

    private CraftingTreeNode? _root;
    private Vector2 _graphSize;
    private int _targetItemId;
    private int _targetQuantity = 1;
    private bool _isUpgradeMode;
    private bool _showSummaryDrawer = true;
    private bool _canCraftDownward;
    private bool _canUpgradeUpward;
    private bool _treeDirty = true;
    private bool _pendingAutoFit;

    private Vector2 _targetPan;
    private Vector2 _currentPan;
    private float _targetZoom = 1f;
    private float _currentZoom = 1f;

    private bool _isPanning;
    private Vector2 _panMouseStart;
    private Vector2 _panOffsetStart;
    private bool _panMovedSignificantly;

    private int _hoveredNodeId = -1;
    private int _highlightedItemId = -1;
    private int _summaryHoveredItemId = -1;
    private int _lastClickedNodeId = -1;
    private double _lastClickTimeSeconds;

    private int _inventoryVersionSnapshot = -1;
    public Func<int>? InventoryVersionProvider { get; set; }

    public CraftingTreeCanvas()
    {
        PinManager.OnStateChanged += () => _treeDirty = true;
        DataIndexSystem.OnIndicesRebuilt += () =>
        {
            CraftingTreeBuilder.InvalidateCaches();
            _treeDirty = true;
        };
    }

    public void SetTargetItem(int itemId, bool preferUpgradeMode = false)
    {
        if (itemId <= ItemID.None)
            return;

        bool changedItem = _targetItemId != itemId;
        _targetItemId = itemId;

        _canCraftDownward = RecipeIndex.HasRecipesForResult(itemId) || ShimmerIndex.HasTransmuteSource(itemId);
        _canUpgradeUpward = RecipeIndex.IsUsedInAnyRecipe(itemId);

        if (changedItem)
        {
            _targetQuantity = 1;
            _pendingAutoFit = true;

            if (preferUpgradeMode && _canUpgradeUpward)
                _isUpgradeMode = true;
            else if (!_canCraftDownward && _canUpgradeUpward)
                _isUpgradeMode = true;
            else
                _isUpgradeMode = false;
        }
        else if (preferUpgradeMode && _canUpgradeUpward)
        {
            _isUpgradeMode = true;
            _pendingAutoFit = true;
        }

        _treeDirty = true;
    }

    void ICraftingTreeSubView.SetTargetItem(int itemId) => SetTargetItem(itemId, preferUpgradeMode: false);

    public void Update(float deltaTime)
    {
        if (_targetItemId <= ItemID.None)
            return;

        int invVer = InventoryVersionProvider?.Invoke() ?? 0;
        if (invVer != _inventoryVersionSnapshot)
        {
            _inventoryVersionSnapshot = invVer;
            _treeDirty = true;
        }

        Rectangle canvasRect = GetCanvasViewport();
        Rectangle summaryRect = GetSummaryViewport();

        if (_treeDirty)
        {
            RebuildGraph();
            _treeDirty = false;
        }

        if (_pendingAutoFit && canvasRect.Width > 40 && canvasRect.Height > 40)
        {
            FitToViewport(canvasRect, snap: true);
            _pendingAutoFit = false;
        }

        _fitViewBtn.Label = Language.GetTextValue("Mods.CraftFlow.UI.Tree.FitToView");
        _resetZoomBtn.Label = Language.GetTextValue("Mods.CraftFlow.UI.Tree.ResetZoom");
        _restorePrunedBtn.Label = Language.GetTextValue("Mods.CraftFlow.UI.Tree.ResetPruned");

        int bx = canvasRect.X + 6;
        int by = canvasRect.Y + 6;
        const int bh = 21;

        int fw = FilterChip.MeasurePreferredWidth(_fitViewBtn.Label, false, 0.62f) - 4;
        _fitViewBtn.Bounds = new Rectangle(bx, by, fw, bh);
        bx += fw + 3;

        int rw = FilterChip.MeasurePreferredWidth(_resetZoomBtn.Label, false, 0.62f) - 4;
        _resetZoomBtn.Bounds = new Rectangle(bx, by, rw, bh);
        bx += rw + 4;

        if (_canCraftDownward && _canUpgradeUpward)
        {
            _upgradeToggleBtn.Label = _isUpgradeMode
                ? Language.GetTextValue("Mods.CraftFlow.UI.Tree.ModeUpgrades")
                : Language.GetTextValue("Mods.CraftFlow.UI.Tree.ModeIngredients");
            _upgradeToggleBtn.IsActive = _isUpgradeMode;
            _upgradeToggleBtn.CustomActiveTint = UITheme.Current.GoldHighlight;
            int uw = FilterChip.MeasurePreferredWidth(_upgradeToggleBtn.Label, false, 0.62f) - 4;
            _upgradeToggleBtn.Bounds = new Rectangle(bx, by, uw, bh);
            bx += uw + 4;
        }
        else
        {
            _upgradeToggleBtn.Bounds = Rectangle.Empty;
        }

        if (!_isUpgradeMode)
        {
            _qtyMinusBtn.Bounds = new Rectangle(bx, by, 19, bh);
            bx += 21;

            _qtyDisplayChip.Label = ItemIconRenderer.FormatMultiplierCount(_targetQuantity);
            _qtyDisplayChip.Tooltip = Language.GetTextValue("Mods.CraftFlow.UI.Tree.QtyHint");
            int qw = Math.Max(30, FilterChip.MeasurePreferredWidth(_qtyDisplayChip.Label, false, 0.62f) - 6);
            _qtyDisplayChip.Bounds = new Rectangle(bx, by, qw, bh);
            bx += qw + 2;

            _qtyPlusBtn.Bounds = new Rectangle(bx, by, 19, bh);
            bx += 23;
        }
        else
        {
            _qtyMinusBtn.Bounds = Rectangle.Empty;
            _qtyDisplayChip.Bounds = Rectangle.Empty;
            _qtyPlusBtn.Bounds = Rectangle.Empty;
        }

        // Top-right toggle for Collapsible Materials Drawer!
        if (!_isUpgradeMode)
        {
            _toggleDrawerBtn.Label = string.Empty;
            _toggleDrawerBtn.IsActive = _showSummaryDrawer;
            _toggleDrawerBtn.Tooltip = Language.GetTextValue("Mods.CraftFlow.UI.Tree.ToggleMaterialsDrawer");
            _toggleDrawerBtn.Bounds = new Rectangle(canvasRect.Right - 28, by, 22, bh);
        }
        else
        {
            _toggleDrawerBtn.Bounds = Rectangle.Empty;
        }

        bool hasPruned = !_isUpgradeMode && PinManager.PrunedItemIds.Count > 0;
        int maxToolbarRight = _toggleDrawerBtn.Bounds.Width > 0 ? _toggleDrawerBtn.Bounds.X - 6 : canvasRect.Right - 6;
        if (hasPruned && bx + 64 < maxToolbarRight)
        {
            int pw = FilterChip.MeasurePreferredWidth(_restorePrunedBtn.Label, false, 0.62f) - 4;
            _restorePrunedBtn.Bounds = new Rectangle(bx, by, pw, bh);
        }
        else
        {
            _restorePrunedBtn.Bounds = Rectangle.Empty;
        }

        if (_fitViewBtn.UpdateAndCheckClick(deltaTime, out _))
        {
            UISoundHelper.PlayClick();
            FitToViewport(canvasRect, snap: false);
        }

        if (_resetZoomBtn.UpdateAndCheckClick(deltaTime, out _))
        {
            UISoundHelper.PlayClick();
            ResetZoomToRoot(canvasRect);
        }

        if (_upgradeToggleBtn.Bounds.Width > 0 && _upgradeToggleBtn.UpdateAndCheckClick(deltaTime, out _))
        {
            UISoundHelper.PlayTab();
            _isUpgradeMode = !_isUpgradeMode;
            _treeDirty = true;
            _pendingAutoFit = true;
        }

        if (_toggleDrawerBtn.Bounds.Width > 0 && _toggleDrawerBtn.UpdateAndCheckClick(deltaTime, out _))
        {
            UISoundHelper.PlayClick();
            _showSummaryDrawer = !_showSummaryDrawer;
            FitToViewport(GetCanvasViewport(), snap: false);
        }

        if (!_isUpgradeMode)
        {
            bool shift = Main.keyState.IsKeyDown(Keys.LeftShift) || Main.keyState.IsKeyDown(Keys.RightShift);
            bool ctrl = Main.keyState.IsKeyDown(Keys.LeftControl) || Main.keyState.IsKeyDown(Keys.RightControl);
            int step = ctrl ? 100 : (shift ? 10 : 1);

            if (_qtyMinusBtn.UpdateAndCheckClick(deltaTime, out _))
            {
                int next = Math.Clamp(_targetQuantity - step, 1, 9999);
                if (next != _targetQuantity)
                {
                    _targetQuantity = next;
                    _treeDirty = true;
                    UISoundHelper.PlayClick();
                }
            }

            if (_qtyDisplayChip.UpdateAndCheckClick(deltaTime, out bool rResetQty) || rResetQty)
            {
                if (_targetQuantity != 1)
                {
                    _targetQuantity = 1;
                    _treeDirty = true;
                    UISoundHelper.PlayClick();
                }
            }

            if (_qtyPlusBtn.UpdateAndCheckClick(deltaTime, out _))
            {
                int next = Math.Clamp(_targetQuantity + step, 1, 9999);
                if (next != _targetQuantity)
                {
                    _targetQuantity = next;
                    _treeDirty = true;
                    UISoundHelper.PlayClick();
                }
            }
        }

        if (hasPruned && _restorePrunedBtn.Bounds.Width > 0 && _restorePrunedBtn.UpdateAndCheckClick(deltaTime, out _))
        {
            UISoundHelper.PlayClick();
            PinManager.ClearPruned();
        }

        if (!_isUpgradeMode && summaryRect.Width > 0)
        {
            _shareChatBtn.Label = Language.GetTextValue("Mods.CraftFlow.UI.Tree.ShareChat");
            _shareChatBtn.Tooltip = Language.GetTextValue("Mods.CraftFlow.UI.Tree.ShareChatTooltip");
            int sw = FilterChip.MeasurePreferredWidth(_shareChatBtn.Label, false, 0.56f) - 4;
            _shareChatBtn.Bounds = new Rectangle(summaryRect.Right - sw - 5, summaryRect.Y + 4, sw, 18);
            if (_shareChatBtn.UpdateAndCheckClick(deltaTime, out _))
            {
                UISoundHelper.PlayClick();
                ChatShareHelper.ShareShoppingListToChat(_targetItemId, _targetQuantity, _summary.BaseMaterials);
            }
        }
        else
        {
            _shareChatBtn.Bounds = Rectangle.Empty;
        }

        UpdateCanvasInteraction(canvasRect, deltaTime);

        _currentZoom = AnimationHelper.Damp(_currentZoom, _targetZoom, 18f, deltaTime);
        _currentPan = AnimationHelper.Damp(_currentPan, _targetPan, 18f, deltaTime);

        if (!_isUpgradeMode && summaryRect.Width > 0)
        {
            int matRows = _summary.BaseMaterials.Count;
            int stRows = _summary.Stations.Count;
            float summaryContentH = 4f + matRows * 24f + (stRows > 0 ? 24f + stRows * 22f : 0f);
            _summaryScroll.ViewportBounds = new Rectangle(summaryRect.X + 4, summaryRect.Y + 25, summaryRect.Width - 8, Math.Max(20, summaryRect.Height - 29));
            _summaryScroll.ContentHeight = summaryContentH;
            _summaryScroll.ScrollStepPixels = 48f;
            _summaryScroll.Update(deltaTime);
        }
    }

    public void Draw(SpriteBatch sb, float opacity)
    {
        if (Bounds.Width <= 0 || Bounds.Height <= 0 || opacity <= 0.01f)
            return;

        ThemePalette theme = UITheme.Current;
        Rectangle canvasRect = GetCanvasViewport();
        Rectangle summaryRect = GetSummaryViewport();

        int prevSummaryHover = _summaryHoveredItemId;
        _summaryHoveredItemId = -1;

        ProceduralTextures.DrawSlotBox(sb, canvasRect, theme.RecessedBg * opacity, theme.SubtleBorder * opacity);

        if (ScissorClipHelper.BeginClip(sb, canvasRect, out ScissorClipBackup clip))
        {
            DrawDotGridBackdrop(sb, canvasRect, theme, opacity);

            if (_root != null)
            {
                BuildHighlightSets(prevSummaryHover);
                DrawSubtreeEdges(sb, _root, canvasRect, theme, opacity);
                DrawVisibleNodes(sb, canvasRect, theme, opacity);
            }

            ScissorClipHelper.EndClip(sb, in clip);
        }

        _fitViewBtn.Draw(sb, opacity, 0.62f);
        _resetZoomBtn.Draw(sb, opacity, 0.62f);
        if (_upgradeToggleBtn.Bounds.Width > 0)
            _upgradeToggleBtn.Draw(sb, opacity, 0.62f);

        if (!_isUpgradeMode)
        {
            _qtyMinusBtn.Draw(sb, opacity, 0.62f);
            _qtyDisplayChip.Draw(sb, opacity, 0.62f);
            _qtyPlusBtn.Draw(sb, opacity, 0.62f);
        }

        if (_restorePrunedBtn.Bounds.Width > 0)
            _restorePrunedBtn.Draw(sb, opacity, 0.62f);
        if (_toggleDrawerBtn.Bounds.Width > 0)
            _toggleDrawerBtn.Draw(sb, opacity, 0.62f);

        if (!_isUpgradeMode && summaryRect.Width > 0)
        {
            DrawSummarySidebar(sb, summaryRect, theme, opacity);
        }
    }

    private void DrawDotGridBackdrop(SpriteBatch sb, Rectangle canvasRect, in ThemePalette theme, float opacity)
    {
        if (ProceduralTextures.Pixel == null)
            return;

        float baseStep = 32f * _currentZoom;
        while (baseStep < 20f)
            baseStep *= 2f;
        while (baseStep > 60f)
            baseStep *= 0.5f;

        float offsetX = (_currentPan.X % baseStep + baseStep) % baseStep;
        float offsetY = (_currentPan.Y % baseStep + baseStep) % baseStep;

        Color dotCol = theme.SubtleBorder * (0.42f * opacity);
        for (float y = canvasRect.Y + offsetY; y < canvasRect.Bottom; y += baseStep)
        {
            int iy = (int)y;
            for (float x = canvasRect.X + offsetX; x < canvasRect.Right; x += baseStep)
            {
                sb.Draw(ProceduralTextures.Pixel, new Rectangle((int)x, iy, 2, 2), dotCol);
            }
        }
    }

    private void BuildHighlightSets(int summaryHoverItemId)
    {
        _highlightedAncestorNodeIds.Clear();
        _highlightedItemId = summaryHoverItemId;

        if (_hoveredNodeId >= 0)
        {
            for (int i = 0; i < _flatNodes.Count; i++)
            {
                CraftingTreeNode n = _flatNodes[i];
                if (n.NodeId == _hoveredNodeId)
                {
                    _highlightedItemId = n.ItemId;
                    CraftingTreeNode? cur = n;
                    while (cur != null)
                    {
                        _highlightedAncestorNodeIds.Add(cur.NodeId);
                        cur = cur.Parent;
                    }
                    break;
                }
            }
        }
        else if (summaryHoverItemId > ItemID.None)
        {
            for (int i = 0; i < _flatNodes.Count; i++)
            {
                CraftingTreeNode n = _flatNodes[i];
                if (n.ItemId == summaryHoverItemId)
                {
                    CraftingTreeNode? cur = n;
                    while (cur != null)
                    {
                        _highlightedAncestorNodeIds.Add(cur.NodeId);
                        cur = cur.Parent;
                    }
                }
            }
        }
    }

    private bool IsOverAnyToolbarButton(Point mouse)
        => _fitViewBtn.Bounds.Contains(mouse) ||
           _resetZoomBtn.Bounds.Contains(mouse) ||
           _upgradeToggleBtn.Bounds.Contains(mouse) ||
           _qtyMinusBtn.Bounds.Contains(mouse) ||
           _qtyDisplayChip.Bounds.Contains(mouse) ||
           _qtyPlusBtn.Bounds.Contains(mouse) ||
           _restorePrunedBtn.Bounds.Contains(mouse) ||
           _toggleDrawerBtn.Bounds.Contains(mouse);

    private void UpdateCanvasInteraction(Rectangle canvasRect, float deltaTime)
    {
        Point mouse = new(Main.mouseX, Main.mouseY);
        bool inCanvas = canvasRect.Contains(mouse);
        MouseState ms = Mouse.GetState();
        bool middleDown = ms.MiddleButton == ButtonState.Pressed;

        if (inCanvas)
        {
            PlayerInput.LockVanillaMouseScroll("CraftFlow");

            int wheel = PlayerInput.ScrollWheelDeltaForUI;
            if (wheel != 0)
            {
                float notches = wheel / 120f;
                float prevZoom = _targetZoom;
                float factor = MathF.Pow(1.14f, notches);
                float nextZoom = Math.Clamp(prevZoom * factor, 0.30f, 1.80f);

                if (MathF.Abs(nextZoom - prevZoom) > 0.0001f)
                {
                    Vector2 localMouse = new(mouse.X - canvasRect.X, mouse.Y - canvasRect.Y);
                    Vector2 worldUnderCursor = (localMouse - _targetPan) / prevZoom;
                    _targetZoom = nextZoom;
                    _targetPan = localMouse - worldUnderCursor * nextZoom;
                }
            }
        }

        _hoveredNodeId = -1;
        CraftingTreeNode? hoveredNode = null;
        if (inCanvas && !IsOverAnyToolbarButton(mouse))
        {
            for (int i = _flatNodes.Count - 1; i >= 0; i--)
            {
                CraftingTreeNode n = _flatNodes[i];
                Rectangle screenBox = GetNodeScreenRect(n, canvasRect);
                if (screenBox.Contains(mouse))
                {
                    _hoveredNodeId = n.NodeId;
                    hoveredNode = n;
                    break;
                }
            }
        }

        if (!_isPanning && inCanvas && (UIButtonHelper.JustLeftClicked || middleDown))
        {
            bool handledBadgeClick = false;
            if (hoveredNode != null && UIButtonHelper.JustLeftClicked)
            {
                handledBadgeClick = TryHandleNodeBadgeOrClick(hoveredNode, canvasRect, mouse);
            }

            if (!handledBadgeClick)
            {
                if (UIButtonHelper.JustLeftClicked)
                    UIButtonHelper.ConsumeLeftClick();

                _isPanning = true;
                _panMovedSignificantly = false;
                _panMouseStart = new Vector2(mouse.X, mouse.Y);
                _panOffsetStart = _targetPan;
            }
        }
        else if (_isPanning)
        {
            if (Main.mouseLeft || middleDown)
            {
                Vector2 delta = new Vector2(mouse.X, mouse.Y) - _panMouseStart;
                if (delta.LengthSquared() > 25f)
                    _panMovedSignificantly = true;

                _targetPan = _panOffsetStart + delta;
            }
            else
            {
                if (!_panMovedSignificantly && hoveredNode != null)
                {
                    double now = Main.gameTimeCache.TotalGameTime.TotalSeconds;
                    if (_lastClickedNodeId == hoveredNode.NodeId && (now - _lastClickTimeSeconds) < 0.36)
                    {
                        if (hoveredNode.Depth > 0 || _isUpgradeMode)
                        {
                            UISoundHelper.PlayOpen();
                            OnNavigateItem?.Invoke(hoveredNode.ItemId, false);
                        }
                        _lastClickedNodeId = -1;
                    }
                    else
                    {
                        _lastClickedNodeId = hoveredNode.NodeId;
                        _lastClickTimeSeconds = now;
                    }
                }
                _isPanning = false;
            }
        }

        if (hoveredNode != null)
        {
            int displayItem = ResolveAnimatedNodeItem(hoveredNode);
            string hint = !_isUpgradeMode && hoveredNode.Depth > 0
                ? Language.GetTextValue("Mods.CraftFlow.UI.Tree.NodePruneHint")
                : Language.GetTextValue("Mods.CraftFlow.UI.Tree.NodeInspectHint");
            HoverCaptureSystem.SetCraftFlowHoveredItem(displayItem, showItemTooltip: true, extraHint: hint);

            bool alt = Main.keyState.IsKeyDown(Keys.LeftAlt) || Main.keyState.IsKeyDown(Keys.RightAlt);
            if (UIButtonHelper.JustRightClicked)
            {
                UIButtonHelper.ConsumeRightClick();
                if (alt)
                {
                    WorldChestBeaconSystem.PingItemChests(displayItem, hoveredNode.GroupValidItemIds);
                }
                else if (!_isUpgradeMode && hoveredNode.Depth > 0)
                {
                    UISoundHelper.PlayClick();
                    PinManager.TogglePruned(hoveredNode.ItemId);
                }
                else if (_isUpgradeMode && hoveredNode.Depth > 0)
                {
                    UISoundHelper.PlayOpen();
                    OnNavigateItem?.Invoke(hoveredNode.ItemId, false);
                }
            }
        }
    }

    private bool TryHandleNodeBadgeOrClick(CraftingTreeNode node, Rectangle canvasRect, Point mouse)
    {
        bool shift = Main.keyState.IsKeyDown(Keys.LeftShift) || Main.keyState.IsKeyDown(Keys.RightShift);
        bool alt = Main.keyState.IsKeyDown(Keys.LeftAlt) || Main.keyState.IsKeyDown(Keys.RightAlt);
        bool ctrl = Main.keyState.IsKeyDown(Keys.LeftControl) || Main.keyState.IsKeyDown(Keys.RightControl);

        if (ctrl && Main.drawingPlayerChat)
        {
            UIButtonHelper.ConsumeLeftClick();
            ChatShareHelper.AppendItemTagToChat(node.ItemId, node.RequiredQuantity);
            return true;
        }

        if (!_isUpgradeMode && shift && node.Depth > 0)
        {
            UIButtonHelper.ConsumeLeftClick();
            UISoundHelper.PlayClick();
            PinManager.TogglePruned(node.ItemId);
            return true;
        }

        if (alt)
        {
            UIButtonHelper.ConsumeLeftClick();
            UISoundHelper.PlayPin();
            PinManager.ToggleBookmark(node.ItemId);
            return true;
        }

        if (_isUpgradeMode)
            return false;

        Rectangle screenBox = GetNodeScreenRect(node, canvasRect);

        if (HasClickableRecipeBadge(node))
        {
            Rectangle badgeRect = GetRecipeBadgeRect(screenBox);
            if (badgeRect.Contains(mouse))
            {
                UIButtonHelper.ConsumeLeftClick();
                UISoundHelper.PlayClick();
                int nextIdx = node.HasSuppressedReverseRecipes && PinManager.GetRecipeChoiceOffset(node.ItemId) < 0
                    ? 0
                    : (node.SelectedVariantOrder + 1) % Math.Max(1, node.TotalRecipeVariants);
                PinManager.SetRecipeChoiceOffset(node.ItemId, nextIdx);
                return true;
            }
        }

        if (node.RecipeGroupId.HasValue && node.GroupValidItemIds is { Length: > 1 })
        {
            Rectangle groupBadge = new(screenBox.X + 2, screenBox.Y + 2, Math.Max(20, screenBox.Width / 3), Math.Max(13, screenBox.Height / 3));
            if (groupBadge.Contains(mouse) && RecipeGroup.recipeGroups.TryGetValue(node.RecipeGroupId.Value, out RecipeGroup? rg))
            {
                UIButtonHelper.ConsumeLeftClick();
                UISoundHelper.PlayClick();
                PinManager.CycleRecipeGroupOverride(node.RecipeGroupId.Value, rg);
                return true;
            }
        }

        return false;
    }

    private void DrawSubtreeEdges(SpriteBatch sb, CraftingTreeNode parent, Rectangle canvasRect, in ThemePalette theme, float opacity)
    {
        if (parent.Children.Count == 0)
            return;

        Vector2 pStart = WorldToScreen(parent.BottomConnector, canvasRect);
        bool hasActiveHighlight = _highlightedAncestorNodeIds.Count > 0;

        for (int i = 0; i < parent.Children.Count; i++)
        {
            CraftingTreeNode child = parent.Children[i];
            Vector2 pEnd = WorldToScreen(child.TopConnector, canvasRect);

            float minX = MathF.Min(pStart.X, pEnd.X) - 10f;
            float maxX = MathF.Max(pStart.X, pEnd.X) + 10f;
            float minY = MathF.Min(pStart.Y, pEnd.Y) - 10f;
            float maxY = MathF.Max(pStart.Y, pEnd.Y) + 10f;

            if (maxX >= canvasRect.Left && minX <= canvasRect.Right &&
                maxY >= canvasRect.Top && minY <= canvasRect.Bottom)
            {
                float midY = (pStart.Y + pEnd.Y) * 0.5f;
                Vector2 c1 = new(pStart.X, midY);
                Vector2 c2 = new(pEnd.X, midY);

                bool onHighlightChain = hasActiveHighlight &&
                                        _highlightedAncestorNodeIds.Contains(parent.NodeId) &&
                                        _highlightedAncestorNodeIds.Contains(child.NodeId);

                float dimFactor = hasActiveHighlight && !onHighlightChain ? 0.35f : 1f;
                float thickness = Math.Clamp((onHighlightChain ? 2.6f : 1.85f) * _currentZoom, 1.2f, 3.5f);

                Color edgeCol;
                if (onHighlightChain)
                {
                    edgeCol = (parent.IsShimmerTransmutation ? theme.ShimmerPurple : theme.AccentBlue) * opacity;
                }
                else if (parent.IsShimmerTransmutation)
                {
                    edgeCol = theme.ShimmerPurple * (0.78f * dimFactor * opacity);
                }
                else
                {
                    edgeCol = child.StockStatus switch
                    {
                        NodeStockStatus.Satisfied => theme.AccentGreen * (0.78f * dimFactor * opacity),
                        NodeStockStatus.Partial => theme.WarningAmber * (0.68f * dimFactor * opacity),
                        NodeStockStatus.Pruned => theme.GoldHighlight * (0.45f * dimFactor * opacity),
                        _ => UITheme.Premultiply(148, 163, 184, 0.48f) * (dimFactor * opacity)
                    };
                }

                ProceduralTextures.DrawCubicBezier(sb, pStart, c1, c2, pEnd, edgeCol, thickness, segments: 14);
            }

            DrawSubtreeEdges(sb, child, canvasRect, theme, opacity);
        }
    }

    private void DrawVisibleNodes(SpriteBatch sb, Rectangle canvasRect, in ThemePalette theme, float opacity)
    {
        bool showDetails = _currentZoom >= 0.56f;
        bool hasActiveHighlight = _highlightedItemId > ItemID.None;

        for (int i = 0; i < _flatNodes.Count; i++)
        {
            CraftingTreeNode n = _flatNodes[i];
            Rectangle rect = GetNodeScreenRect(n, canvasRect);
            if (!rect.Intersects(canvasRect))
                continue;

            bool isHovered = n.NodeId == _hoveredNodeId;
            bool isSameItemHighlight = hasActiveHighlight && n.ItemId == _highlightedItemId;
            bool isOnAncestorPath = _highlightedAncestorNodeIds.Contains(n.NodeId);

            float dimFactor = hasActiveHighlight && !isSameItemHighlight && !isOnAncestorPath ? 0.62f : 1f;
            float nodeAlpha = (n.IsPrunedByUser ? opacity * 0.68f : opacity) * dimFactor;

            Color borderCol = n.IsShimmerTransmutation
                ? theme.ShimmerPurple * 0.88f
                : n.StockStatus switch
                {
                    NodeStockStatus.Satisfied => theme.AccentGreen * 0.85f,
                    NodeStockStatus.Partial => theme.WarningAmber * 0.82f,
                    NodeStockStatus.Pruned => theme.GoldHighlight * 0.72f,
                    _ => n.Depth == 0 ? theme.AccentBlue * 0.88f : theme.SubtleBorder
                };

            if (isHovered)
                borderCol = theme.SlotHoverBorder;
            else if (isSameItemHighlight)
                borderCol = theme.GoldHighlight;
            else if (isOnAncestorPath)
                borderCol = Color.Lerp(borderCol, theme.AccentBlue, 0.6f);

            Color fillCol = isHovered
                ? theme.SlotHoverBg
                : (isSameItemHighlight ? Color.Lerp(theme.ElevatedBg, theme.SlotSelectedBg, 0.55f) : theme.ElevatedBg);

            ProceduralTextures.DrawSlotBox(sb, rect, fillCol * nodeAlpha, borderCol * nodeAlpha);

            int displayItem = ResolveAnimatedNodeItem(n);

            if (!showDetails)
            {
                ItemIconRenderer.DrawItemInSlot(sb, displayItem, rect, n.RequiredQuantity, nodeAlpha, 1.08f);
                continue;
            }

            int iconDim = Math.Clamp((int)(28f * _currentZoom), 16, rect.Height - 6);
            Rectangle iconRect = new(rect.X + 4, rect.Y + (rect.Height - iconDim) / 2, iconDim, iconDim);
            ItemIconRenderer.DrawItemInSlot(sb, displayItem, iconRect, 1, nodeAlpha, isHovered ? 1.26f : 1.18f);

            float textScale = Math.Clamp(0.62f * _currentZoom, 0.45f, 0.72f);
            float subScale = Math.Clamp(0.52f * _currentZoom, 0.40f, 0.62f);
            float tx = iconRect.Right + 4f;

            if (!string.IsNullOrEmpty(n.SubStatusLabel))
            {
                Color qtyColor = n.IsShimmerTransmutation ? theme.ShimmerPurple : theme.TextPrimary;
                UITextRenderer.DrawVCentered(sb, n.QtyLabel, tx, rect.Y + 1, rect.Height * 0.52f, qtyColor * nodeAlpha, textScale);

                Color subColor = n.IsPrunedByUser
                    ? theme.GoldHighlight
                    : (n.IsShimmerTransmutation && n.OwnedQuantityAllocated == 0
                        ? theme.ShimmerPurple
                        : (n.OwnedQuantityAllocated > 0
                            ? (n.StockStatus == NodeStockStatus.Satisfied ? theme.AccentGreen : theme.WarningAmber)
                            : theme.TextMuted));

                UITextRenderer.DrawVCentered(sb, n.SubStatusLabel, tx, rect.Y + rect.Height * 0.48f, rect.Height * 0.48f, subColor * nodeAlpha, subScale);
            }
            else
            {
                UITextRenderer.DrawVCentered(sb, n.QtyLabel, tx, rect.Y, rect.Height, theme.TextPrimary * nodeAlpha, textScale);
            }

            if (n.RequiredStationTiles.Length > 0)
            {
                int repStation = RecipeIndex.GetRepresentativeItemForTile(n.RequiredStationTiles[0]);
                if (repStation > ItemID.None)
                {
                    int stDim = Math.Clamp((int)(14f * _currentZoom), 10, 18);
                    Rectangle stRect = new(rect.Right - stDim - 2, rect.Bottom - stDim - 2, stDim, stDim);
                    ItemIconRenderer.DrawItemInSlot(sb, repStation, stRect, 1, nodeAlpha * 0.9f, 1.38f);
                }
            }

            if (!string.IsNullOrEmpty(n.RecipeVariantBadgeLabel) && (HasClickableRecipeBadge(n) || n.IsUpgradeTreeNode))
            {
                Rectangle badge = GetRecipeBadgeRect(rect);
                Color badgeAccent = (n.IsShimmerTransmutation || n.HasShimmerAlternative) ? theme.ShimmerPurple : theme.AccentBlue;
                ProceduralTextures.DrawSlotBox(sb, badge, theme.RecessedBg * nodeAlpha, (badgeAccent * 0.75f) * nodeAlpha);
                float badgeScale = Math.Clamp(0.49f * _currentZoom, 0.40f, 0.56f);
                UITextRenderer.DrawCentered(sb, n.RecipeVariantBadgeLabel, badge, badgeAccent * nodeAlpha, badgeScale, 1.0f);
            }

            if (n.RecipeGroupId.HasValue && n.GroupValidItemIds is { Length: > 1 })
            {
                bool isPinnedConcrete = PinManager.GetRecipeGroupOverride(n.RecipeGroupId.Value) > ItemID.None;
                ItemIconRenderer.DrawTopLeftBadge(
                    sb,
                    rect,
                    isPinnedConcrete ? "!" : "*",
                    theme.GoldHighlight * nodeAlpha,
                    theme.RecessedBg * nodeAlpha,
                    Math.Clamp(0.45f * _currentZoom, 0.36f, 0.52f));
            }
        }
    }

    private void DrawSummarySidebar(SpriteBatch sb, Rectangle rect, in ThemePalette theme, float opacity)
    {
        ProceduralTextures.DrawSlotBox(sb, rect, theme.RecessedBg * opacity, theme.SubtleBorder * opacity);

        string matHeader = Language.GetTextValue("Mods.CraftFlow.UI.Tree.ShoppingListTitle");
        int maxHdrW = _shareChatBtn.Bounds.Width > 0 ? (_shareChatBtn.Bounds.X - rect.X - 8) : (rect.Width - 12);
        UITextRenderer.DrawVCentered(sb, matHeader, rect.X + 6, rect.Y + 3, 20, theme.AccentBlue * opacity, 0.63f, maxHdrW);
        if (_shareChatBtn.Bounds.Width > 0)
            _shareChatBtn.Draw(sb, opacity, 0.55f);

        Rectangle clipArea = _summaryScroll.ViewportBounds;
        if (!ScissorClipHelper.BeginClip(sb, clipArea, out ScissorClipBackup clip))
            return;

        float curY = clipArea.Y - _summaryScroll.CurrentScroll;
        int rowW = clipArea.Width - (_summaryScroll.HasScrollbar ? 8 : 2);
        Point mouse = new(Main.mouseX, Main.mouseY);
        bool inSummary = clipArea.Contains(mouse);

        int cycleTick = (int)(Main.GlobalTimeWrappedHourly / 1.2f);
        for (int i = 0; i < _summary.BaseMaterials.Count; i++)
        {
            AggregatedMaterialEntry mat = _summary.BaseMaterials[i];
            Rectangle rowRect = new(clipArea.X, (int)MathF.Round(curY), rowW, 22);

            if (rowRect.Bottom >= clipArea.Top && rowRect.Top <= clipArea.Bottom)
            {
                bool hoverRow = inSummary && rowRect.Contains(mouse);
                float rowAlpha = mat.IsComplete ? opacity * 0.62f : opacity;

                if (hoverRow)
                {
                    _summaryHoveredItemId = mat.ItemId;
                    ProceduralTextures.DrawSlotBox(sb, rowRect, theme.SlotHoverBg * opacity, theme.SlotHoverBorder * opacity);
                }

                int iconId = mat.GroupValidItemIds is { Length: > 0 }
                    ? mat.GroupValidItemIds[Math.Abs(cycleTick) % mat.GroupValidItemIds.Length]
                    : mat.ItemId;

                Rectangle iconBox = new(rowRect.X + 2, rowRect.Y + 1, 20, 20);
                ItemIconRenderer.DrawItemInSlot(sb, iconId, iconBox, 1, rowAlpha, 1.25f);

                // On hover over owned item, show 1-click Ping Chest button!
                bool clickedPing = false;
                int rightPad = 4;
                if (hoverRow && mat.TotalOwned > 0)
                {
                    Rectangle pingBtn = new(rowRect.Right - 18, rowRect.Y + 2, 16, 18);
                    bool hoverPing = pingBtn.Contains(mouse);
                    ProceduralTextures.DrawGlyph(sb, UIGlyphKind.RadarPing, pingBtn, (hoverPing ? theme.GoldHighlight : theme.AccentBlue) * opacity);
                    rightPad = 20;
                    if (hoverPing && UIButtonHelper.JustLeftClicked)
                    {
                        UIButtonHelper.ConsumeLeftClick();
                        WorldChestBeaconSystem.PingItemChests(mat.ItemId, mat.GroupValidItemIds);
                        clickedPing = true;
                    }
                }

                string countText = mat.RatioLabel;
                float countW = UITextRenderer.MeasureWidth(countText, 0.59f);
                Color countColor = mat.IsComplete
                    ? theme.AccentGreen
                    : (mat.TotalOwned > 0 ? theme.WarningAmber : theme.WarningCoral);

                UITextRenderer.DrawVCentered(sb, countText, rowRect.Right - countW - rightPad, rowRect.Y, rowRect.Height, countColor * opacity, 0.59f);

                int maxNameW = Math.Max(32, (int)(rowRect.Width - 26 - countW - rightPad - 4));
                UITextRenderer.DrawVCentered(
                    sb,
                    mat.DisplayName,
                    iconBox.Right + 4,
                    rowRect.Y,
                    rowRect.Height,
                    (mat.IsComplete ? theme.TextSecondary : theme.TextPrimary) * rowAlpha,
                    0.59f,
                    maxNameW);

                if (hoverRow && !clickedPing)
                {
                    string? locHint = mat.TotalOwned > 0
                        ? InventoryScanner.BuildCompactLocationSummary(mat.ItemId, mat.GroupValidItemIds)
                        : null;
                    HoverCaptureSystem.SetCraftFlowHoveredItem(iconId, showItemTooltip: true, extraHint: locHint);

                    bool alt = Main.keyState.IsKeyDown(Keys.LeftAlt) || Main.keyState.IsKeyDown(Keys.RightAlt);
                    if (UIButtonHelper.JustLeftClicked)
                    {
                        UIButtonHelper.ConsumeLeftClick();
                        UISoundHelper.PlayOpen();
                        OnNavigateItem?.Invoke(iconId, false);
                    }
                    else if (UIButtonHelper.JustRightClicked)
                    {
                        UIButtonHelper.ConsumeRightClick();
                        if (alt && mat.TotalOwned > 0)
                        {
                            WorldChestBeaconSystem.PingItemChests(mat.ItemId, mat.GroupValidItemIds);
                        }
                        else
                        {
                            UISoundHelper.PlayOpen();
                            OnNavigateItem?.Invoke(iconId, true);
                        }
                    }
                }
            }

            curY += 24f;
        }

        if (_summary.Stations.Count > 0)
        {
            curY += 4f;
            string stHeader = Language.GetTextValue("Mods.CraftFlow.UI.Tree.StationsTitle");
            UITextRenderer.DrawVCentered(sb, stHeader, clipArea.X + 2, curY, 18, theme.AccentBlue * opacity, 0.62f);
            curY += 20f;

            for (int i = 0; i < _summary.Stations.Count; i++)
            {
                AggregatedStationEntry st = _summary.Stations[i];
                Rectangle stRow = new(clipArea.X, (int)MathF.Round(curY), rowW, 20);
                if (stRow.Bottom >= clipArea.Top && stRow.Top <= clipArea.Bottom)
                {
                    int textX = stRow.X + 3;
                    if (st.RepresentativeItemId > ItemID.None)
                    {
                        Rectangle stIcon = new(stRow.X + 2, stRow.Y + 1, 18, 18);
                        ItemIconRenderer.DrawItemInSlot(sb, st.RepresentativeItemId, stIcon, 1, opacity, 1.25f);
                        if (inSummary && stRow.Contains(mouse))
                        {
                            HoverCaptureSystem.SetCraftFlowHoveredItem(st.RepresentativeItemId, showItemTooltip: true);
                            if (UIButtonHelper.JustLeftClicked)
                            {
                                UIButtonHelper.ConsumeLeftClick();
                                UISoundHelper.PlayOpen();
                                OnNavigateItem?.Invoke(st.RepresentativeItemId, false);
                            }
                        }
                        textX = stIcon.Right + 4;
                    }

                    Color stCol = st.IsNearby ? theme.AccentGreen : theme.TextSecondary;
                    UITextRenderer.DrawVCentered(sb, st.DisplayName, textX, stRow.Y, stRow.Height, stCol * opacity, 0.58f, stRow.Right - textX - 4);
                }
                curY += 22f;
            }
        }

        ScissorClipHelper.EndClip(sb, in clip);
        _summaryScroll.DrawScrollbar(sb, opacity);
    }

    private void RebuildGraph()
    {
        _flatNodes.Clear();
        _summary.Clear();

        if (_targetItemId <= ItemID.None)
        {
            _root = null;
            return;
        }

        if (_isUpgradeMode)
        {
            _root = CraftingTreeBuilder.BuildUpgradeTree(_targetItemId, OwnedCountProvider);
            _graphSize = TreeLayoutEngine.ComputeLayout(_root);
            FlattenTree(_root, _flatNodes);
        }
        else
        {
            _root = CraftingTreeBuilder.BuildTree(
                targetItemId: _targetItemId,
                targetQuantity: _targetQuantity,
                ownedCountLookup: OwnedCountProvider,
                deductOwnedOnRoot: false);

            _graphSize = TreeLayoutEngine.ComputeLayout(_root);
            FlattenTree(_root, _flatNodes);
            MaterialAggregator.AggregateSingleTree(_root, OwnedCountProvider, _summary);
        }
    }

    private static void FlattenTree(CraftingTreeNode node, List<CraftingTreeNode> list)
    {
        list.Add(node);
        for (int i = 0; i < node.Children.Count; i++)
            FlattenTree(node.Children[i], list);
    }

    private void FitToViewport(Rectangle canvasRect, bool snap)
    {
        if (_root == null || _graphSize.X <= 1f || _graphSize.Y <= 1f)
            return;

        float padX = 36f;
        float padTop = 38f;
        float padBottom = 22f;
        float availW = MathF.Max(80f, canvasRect.Width - padX * 2f);
        float availH = MathF.Max(80f, canvasRect.Height - padTop - padBottom);

        float scaleX = availW / _graphSize.X;
        float scaleY = availH / _graphSize.Y;
        float bestScale = Math.Clamp(MathF.Min(scaleX, scaleY), 0.32f, 1.15f);

        _targetZoom = bestScale;
        _targetPan = new Vector2(
            (canvasRect.Width - _graphSize.X * bestScale) * 0.5f,
            padTop + MathF.Max(0f, (availH - _graphSize.Y * bestScale) * 0.35f));

        if (snap)
        {
            _currentZoom = _targetZoom;
            _currentPan = _targetPan;
        }
    }

    private void ResetZoomToRoot(Rectangle canvasRect)
    {
        if (_root == null)
            return;

        _targetZoom = 1f;
        _targetPan = new Vector2(
            canvasRect.Width * 0.5f - _root.Center.X,
            42f - _root.Position.Y);
    }

    private int EffectiveSummaryWidth
    {
        get
        {
            if (_isUpgradeMode || !_showSummaryDrawer || Bounds.Width < 430)
                return 0;
            return Math.Clamp(Bounds.Width / 3, 152, SummarySidebarWidth);
        }
    }

    private Rectangle GetCanvasViewport()
    {
        int sw = EffectiveSummaryWidth;
        if (sw <= 0)
            return Bounds;

        int canvasW = Math.Max(150, Bounds.Width - sw - 6);
        return new Rectangle(Bounds.X, Bounds.Y, canvasW, Bounds.Height);
    }

    private Rectangle GetSummaryViewport()
    {
        int sw = EffectiveSummaryWidth;
        if (sw <= 0)
            return Rectangle.Empty;

        int canvasW = Math.Max(150, Bounds.Width - sw - 6);
        return new Rectangle(Bounds.X + canvasW + 6, Bounds.Y, sw, Bounds.Height);
    }

    private Vector2 WorldToScreen(Vector2 worldPos, Rectangle canvasRect)
        => new Vector2(canvasRect.X, canvasRect.Y) + _currentPan + worldPos * _currentZoom;

    private Rectangle GetNodeScreenRect(CraftingTreeNode node, Rectangle canvasRect)
    {
        Vector2 tl = WorldToScreen(node.Position, canvasRect);
        int w = Math.Max(16, (int)MathF.Round(node.Size.X * _currentZoom));
        int h = Math.Max(14, (int)MathF.Round(node.Size.Y * _currentZoom));
        return new Rectangle((int)MathF.Round(tl.X), (int)MathF.Round(tl.Y), w, h);
    }

    private static bool HasClickableRecipeBadge(CraftingTreeNode n)
    {
        if (n.IsPrunedByUser || n.IsUpgradeTreeNode)
            return false;
        if (n.HasSuppressedReverseRecipes && n.TotalRecipeVariants > 0)
            return true;
        return n.TotalRecipeVariants > 1;
    }

    private Rectangle GetRecipeBadgeRect(Rectangle nodeScreenRect)
    {
        int bw = Math.Clamp((int)(26f * _currentZoom), 18, 34);
        int bh = Math.Clamp((int)(14f * _currentZoom), 12, 17);
        return new Rectangle(nodeScreenRect.Right - bw - 2, nodeScreenRect.Y + 2, bw, bh);
    }

    private static int ResolveAnimatedNodeItem(CraftingTreeNode n)
    {
        if (n.GroupValidItemIds is { Length: > 1 } &&
            (!n.RecipeGroupId.HasValue || PinManager.GetRecipeGroupOverride(n.RecipeGroupId.Value) <= ItemID.None))
        {
            int tick = (int)(Main.GlobalTimeWrappedHourly / 1.2f);
            return n.GroupValidItemIds[Math.Abs(tick) % n.GroupValidItemIds.Length];
        }
        return n.ItemId;
    }
}
