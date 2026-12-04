#nullable enable
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ID;
using Terraria.Localization;
using CraftFlow.Common.Systems;
using CraftFlow.Core.Indexing;
using CraftFlow.Core.Integration;
using CraftFlow.Core.Tracking;
using CraftFlow.UI.Primitives;
using CraftFlow.UI.Theme;

namespace CraftFlow.UI.Views;

public interface ICraftingTreeSubView
{
    Rectangle Bounds { get; set; }
    int TargetQuantity { get; }
    bool IsInteracting { get; }
    void CancelInteraction();
    void SetTargetItem(int itemId);
    void Update(float deltaTime);
    void Draw(SpriteBatch sb, float opacity);
}

public sealed class InspectorModalView
{
    private const int HeaderHeight = 36;

    private readonly struct HistoryEntry
    {
        public readonly int ItemId;
        public readonly int NpcNetId;
        public readonly InspectorTabKind Tab;
        public readonly NpcInspectorTabKind NpcTab;
        public readonly bool TreeMode;

        public HistoryEntry(int itemId, int npcNetId, InspectorTabKind tab, NpcInspectorTabKind npcTab, bool treeMode)
        {
            ItemId = itemId;
            NpcNetId = npcNetId;
            Tab = tab;
            NpcTab = npcTab;
            TreeMode = treeMode;
        }
    }

    private readonly GlassPanel _panel = new() { WithShadow = true, ExtraBackdropBoost = 0.24f };
    private readonly SearchTextBox _inlineFilterBox = new();
    private readonly SourceListView _sourceListView = new();

    private readonly FilterChip _backButton = new() { UseBoxShape = true, IsFramelessTab = true, Glyph = UIGlyphKind.ChevronLeft };
    private readonly FilterChip _forwardButton = new() { UseBoxShape = true, IsFramelessTab = true, Glyph = UIGlyphKind.ChevronRight };
    private readonly FilterChip _listModeButton = new() { UseBoxShape = true, IsFramelessTab = true, Glyph = UIGlyphKind.ListRows };
    private readonly FilterChip _treeModeButton = new() { UseBoxShape = true, IsFramelessTab = true, Glyph = UIGlyphKind.TreeHierarchy };
    private readonly FilterChip _magicStorageSyncBtn = new() { UseBoxShape = true, Glyph = UIGlyphKind.SearchMagnifier };
    private readonly FilterChip _pinSetButton = new() { UseBoxShape = true };
    private readonly FilterChip _bookmarkButton = new() { UseBoxShape = true, IsFramelessTab = true, IconItemId = ItemID.FallenStar };
    private readonly FilterChip _pinButton = new() { UseBoxShape = true, IsFramelessTab = true, Glyph = UIGlyphKind.PinTack };
    private readonly FilterChip _resetPosButton = new() { UseBoxShape = true, IsFramelessTab = true, Glyph = UIGlyphKind.ResetDock };
    private readonly FilterChip _closeButton = new() { UseBoxShape = true, IsFramelessTab = true, Glyph = UIGlyphKind.CloseCross };

    private readonly FilterChip[] _tabButtons = new FilterChip[6];
    private readonly FilterChip[] _npcTabButtons =
    [
        new FilterChip { UseBoxShape = true, IsFramelessTab = true },
        new FilterChip { UseBoxShape = true, IsFramelessTab = true }
    ];

    private readonly List<InspectorTabKind> _visibleTabs = new(6);
    private readonly List<NpcInspectorTabKind> _visibleNpcTabs = new(2);
    private readonly List<int> _usesCountScratch = new(128);
    private readonly List<int> _armorSetPieces = new(4);
    private Rectangle _armorSetSlotsArea;

    private readonly List<HistoryEntry> _history = new(64);
    private int _historyCursor = -1;

    private int _currentItemId;
    private int _currentNpcNetId;
    private InspectorTabKind _activeTab = InspectorTabKind.Recipes;
    private NpcInspectorTabKind _activeNpcTab = NpcInspectorTabKind.Loot;
    private bool _isTreeViewMode;
    private bool _isOpen;
    private bool _showInlineFilter;

    private float _animatedHeight;

    private bool _draggingWindow;
    private Vector2 _dragMouseStart;
    private Vector2 _dragWindowStart;
    private double _lastHeaderClickSeconds;

    private bool _resizingWindow;
    private Vector2 _resizeMouseStart;
    private Point _resizeStartSize;
    private bool _openedWhileInventoryOpen;
    private bool _wasInventoryOpen;

    public bool IsFocusedWindow { get; set; }
    public ICraftingTreeSubView? TreeSubView { get; set; }
    public Func<Rectangle>? SidebarBoundsProvider { get; set; }
    public Func<Rectangle>? HudBoundsProvider { get; set; }

    public Func<int, int>? OwnedCountProvider
    {
        get => _sourceListView.OwnedCountProvider;
        set => _sourceListView.OwnedCountProvider = value;
    }

    public InspectorModalView()
    {
        for (int i = 0; i < _tabButtons.Length; i++)
        {
            _tabButtons[i] = new FilterChip
            {
                UseBoxShape = true,
                IsFramelessTab = true
            };
        }

        _inlineFilterBox.OnTextChanged += text =>
        {
            if (_currentNpcNetId != 0)
                _sourceListView.BindNpcData(_currentNpcNetId, _activeNpcTab, text);
            else if (!_isTreeViewMode && _currentItemId > ItemID.None)
                _sourceListView.BindSourceData(_currentItemId, _activeTab, text);
        };

        _sourceListView.OnNavigateItem = (itemId, openUses) => OpenItem(itemId, openUses);
        _sourceListView.OnNavigateNpc = npcNetId => OpenNpc(npcNetId);
        _sourceListView.OnOpenTreeForRecipeResult = itemId =>
        {
            OpenItem(itemId, openUses: false);
            if (CanOpenTreeForItem(itemId) && TreeSubView != null)
            {
                _isTreeViewMode = true;
                TreeSubView.SetTargetItem(itemId);
            }
        };
    }

    public bool IsOpen => _isOpen;
    public bool IsInputFocused => _isOpen && _inlineFilterBox.IsFocused;
    public bool IsInteracting => _draggingWindow || _resizingWindow || (_isOpen && _isTreeViewMode && TreeSubView?.IsInteracting == true);

    public void CancelInteraction()
    {
        _draggingWindow = false;
        _resizingWindow = false;
        TreeSubView?.CancelInteraction();
    }

    public bool IsPointOverUI(Point mouse)
        => (_isOpen || _panel.VisibilityProgress > 0.05f) && _panel.Bounds.Contains(mouse);

    public bool HandleEscapeKey()
    {
        if (!_isOpen)
            return false;

        UISoundHelper.PlayClose();
        Close();
        return true;
    }

    public void Close(bool snapImmediate = false)
    {
        _isOpen = false;
        _draggingWindow = false;
        _resizingWindow = false;
        TreeSubView?.CancelInteraction();
        _inlineFilterBox.Unfocus();
        if (snapImmediate)
            _panel.SnapVisible(false);
    }

    private static bool CanOpenTreeForItem(int itemId)
        => RecipeIndex.HasRecipesForResult(itemId) ||
           ShimmerIndex.HasTransmuteSource(itemId) ||
           RecipeIndex.IsUsedInAnyRecipe(itemId);

    public void OpenItem(int itemId, bool openUses)
    {
        if (itemId <= ItemID.None)
            return;

        bool wasOpen = _isOpen;
        _isOpen = true;
        if (!wasOpen)
            _openedWhileInventoryOpen = Main.playerInventory;
        _inlineFilterBox.SetText(string.Empty, notify: false);

        RebuildAvailableTabs(itemId);

        InspectorTabKind targetTab;
        bool useTree = false;

        if (openUses)
        {
            targetTab = _visibleTabs.Contains(InspectorTabKind.Uses)
                ? InspectorTabKind.Uses
                : (_visibleTabs.Count > 0 ? _visibleTabs[0] : InspectorTabKind.Uses);
            useTree = false;
        }
        else
        {
            bool hasDirectRecipeOrShimmer = RecipeIndex.HasRecipesForResult(itemId) || ShimmerIndex.HasTransmuteSource(itemId);
            if (_isTreeViewMode && hasDirectRecipeOrShimmer && TreeSubView != null)
            {
                targetTab = InspectorTabKind.Recipes;
                useTree = true;
            }
            else if (_visibleTabs.Contains(InspectorTabKind.Recipes))
            {
                targetTab = InspectorTabKind.Recipes;
            }
            else
            {
                targetTab = ChooseFirstAcquisitionTab();
            }
        }

        ApplySelection(itemId, npcNetId: 0, targetTab, NpcInspectorTabKind.Loot, useTree, pushHistory: true);
        if (!wasOpen)
            _animatedHeight = 0f;
    }

    public void OpenNpc(int npcNetId)
    {
        if (npcNetId == 0)
            return;

        if (!_isOpen)
            _openedWhileInventoryOpen = Main.playerInventory;
        _isOpen = true;
        _inlineFilterBox.SetText(string.Empty, notify: false);
        RebuildAvailableNpcTabs(npcNetId);

        NpcInspectorTabKind targetNpcTab = _visibleNpcTabs.Count > 0 ? _visibleNpcTabs[0] : NpcInspectorTabKind.Loot;
        ApplySelection(ItemID.None, npcNetId, InspectorTabKind.NpcDrops, targetNpcTab, treeMode: false, pushHistory: true);
    }

    public void NavigateBack()
    {
        if (!_isOpen || _historyCursor <= 0)
            return;

        UISoundHelper.PlayClick();
        _historyCursor--;
        HistoryEntry entry = _history[_historyCursor];
        if (entry.NpcNetId != 0)
            RebuildAvailableNpcTabs(entry.NpcNetId);
        else
            RebuildAvailableTabs(entry.ItemId);

        ApplySelection(entry.ItemId, entry.NpcNetId, entry.Tab, entry.NpcTab, entry.TreeMode, pushHistory: false);
    }

    public void NavigateForward()
    {
        if (!_isOpen || _historyCursor + 1 >= _history.Count)
            return;

        UISoundHelper.PlayClick();
        _historyCursor++;
        HistoryEntry entry = _history[_historyCursor];
        if (entry.NpcNetId != 0)
            RebuildAvailableNpcTabs(entry.NpcNetId);
        else
            RebuildAvailableTabs(entry.ItemId);

        ApplySelection(entry.ItemId, entry.NpcNetId, entry.Tab, entry.NpcTab, entry.TreeMode, pushHistory: false);
    }

    public bool Update(float deltaTime)
    {
        bool invClosedThisFrame = _wasInventoryOpen && !Main.playerInventory;
        _wasInventoryOpen = Main.playerInventory;

        if (_isOpen && invClosedThisFrame && _openedWhileInventoryOpen)
        {
            Close(snapImmediate: true);
            return false;
        }

        _panel.UpdateVisibility(_isOpen, deltaTime, 22f);
        if (!_isOpen)
            return false;

        ComputeLayout(deltaTime);

        Point mouse = new(Main.mouseX, Main.mouseY);
        bool isNpcMode = _currentNpcNetId != 0;
        bool hasCustomTransform = PinManager.HasCustomInspectorPos || PinManager.HasCustomInspectorSize;

        // Bottom-right corner resize handle
        Rectangle resizeGrip = new(_panel.Bounds.Right - 14, _panel.Bounds.Bottom - 14, 14, 14);
        if (!_resizingWindow && !_draggingWindow && resizeGrip.Contains(mouse))
        {
            HoverCaptureSystem.RequestSimpleTooltip(Language.GetTextValue("Mods.CraftFlow.UI.Sidebar.ResizeHint"));
            if (UIButtonHelper.JustLeftClicked)
            {
                UIButtonHelper.ConsumeLeftClick();
                _resizingWindow = true;
                _resizeMouseStart = new Vector2(mouse.X, mouse.Y);
                _resizeStartSize = new Point(_panel.Bounds.Width, _panel.Bounds.Height);
            }
        }

        if (_resizingWindow)
        {
            if (Main.mouseLeft)
            {
                int newW = Math.Clamp(_resizeStartSize.X + (mouse.X - (int)_resizeMouseStart.X), 400, Math.Max(420, Main.screenWidth - 20));
                int newH = Math.Clamp(_resizeStartSize.Y + (mouse.Y - (int)_resizeMouseStart.Y), 160, Math.Max(200, Main.screenHeight - 20));
                PinManager.SetCustomInspectorSize(new Point(newW, newH));
                _animatedHeight = newH;
                ComputeLayout(deltaTime);
                return true;
            }
            _resizingWindow = false;
        }

        // Top navigation & compact icon buttons
        _backButton.Tooltip = Language.GetTextValue("Mods.CraftFlow.UI.Inspector.Back");
        _backButton.IsActive = _historyCursor > 0;
        if (_backButton.UpdateAndCheckClick(deltaTime, out _))
            NavigateBack();

        _forwardButton.Tooltip = Language.GetTextValue("Mods.CraftFlow.UI.Inspector.Forward");
        _forwardButton.IsActive = _historyCursor + 1 < _history.Count;
        if (_forwardButton.UpdateAndCheckClick(deltaTime, out _))
            NavigateForward();

        if (!isNpcMode)
        {
            bool canShowTree = CanOpenTreeForItem(_currentItemId) && TreeSubView != null;
            _listModeButton.Label = string.Empty;
            _listModeButton.Tooltip = Language.GetTextValue("Mods.CraftFlow.UI.Inspector.ViewList");
            _listModeButton.IsActive = !_isTreeViewMode;
            if (_listModeButton.UpdateAndCheckClick(deltaTime, out _))
            {
                if (_isTreeViewMode)
                {
                    UISoundHelper.PlayTab();
                    _isTreeViewMode = false;
                    UpdateCurrentHistoryMode();
                    ComputeLayout(deltaTime);
                }
            }

            if (canShowTree)
            {
                _treeModeButton.Label = string.Empty;
                _treeModeButton.Tooltip = Language.GetTextValue("Mods.CraftFlow.UI.Inspector.ViewTree");
                _treeModeButton.IsActive = _isTreeViewMode;
                if (_treeModeButton.UpdateAndCheckClick(deltaTime, out _))
                {
                    if (!_isTreeViewMode)
                    {
                        UISoundHelper.PlayTab();
                        _isTreeViewMode = true;
                        bool preferUpgrade = _activeTab == InspectorTabKind.Uses &&
                                             !(RecipeIndex.HasRecipesForResult(_currentItemId) || ShimmerIndex.HasTransmuteSource(_currentItemId));
                        if (TreeSubView is CraftingTreeCanvas canvas)
                            canvas.SetTargetItem(_currentItemId, preferUpgradeMode: preferUpgrade || _activeTab == InspectorTabKind.Uses);
                        else
                            TreeSubView?.SetTargetItem(_currentItemId);

                        UpdateCurrentHistoryMode();
                        ComputeLayout(deltaTime);
                    }
                }
            }

            if (_magicStorageSyncBtn.Bounds.Width > 0)
            {
                _magicStorageSyncBtn.Label = "MS";
                _magicStorageSyncBtn.Tooltip = Language.GetTextValue("Mods.CraftFlow.UI.Inspector.SyncMagicStorage");
                _magicStorageSyncBtn.CustomActiveTint = UITheme.Current.ShimmerPurple;
                if (_magicStorageSyncBtn.UpdateAndCheckClick(deltaTime, out _))
                {
                    string itemName = Lang.GetItemNameValue(_currentItemId);
                    if (MagicStorageBridge.TrySyncSearchFilter(itemName))
                        UISoundHelper.PlayPin();
                    else
                        UISoundHelper.PlayClick();
                }
            }

            if (_armorSetPieces.Count >= 2 && _pinSetButton.Bounds.Width > 0)
            {
                bool allSetPinned = AreAllSetPiecesPinned();
                _pinSetButton.IsActive = allSetPinned;
                _pinSetButton.CustomActiveTint = UITheme.Current.AccentGreen;
                if (_pinSetButton.UpdateAndCheckClick(deltaTime, out _))
                {
                    UISoundHelper.PlayPin();
                    if (allSetPinned)
                    {
                        for (int i = 0; i < _armorSetPieces.Count; i++)
                            PinManager.Unpin(_armorSetPieces[i]);
                    }
                    else
                    {
                        for (int i = 0; i < _armorSetPieces.Count; i++)
                            PinManager.Pin(_armorSetPieces[i], 1);
                    }
                }
            }

            // Clickable sibling armor set piece mini-slots!
            if (_armorSetSlotsArea.Width > 0 && _armorSetSlotsArea.Contains(mouse))
            {
                int sx = _armorSetSlotsArea.X;
                for (int i = 0; i < _armorSetPieces.Count; i++)
                {
                    int pieceId = _armorSetPieces[i];
                    Rectangle pSlot = new(sx, _armorSetSlotsArea.Y, 22, 22);
                    if (pSlot.Contains(mouse))
                    {
                        HoverCaptureSystem.SetCraftFlowHoveredItem(pieceId, showItemTooltip: true);
                        if (UIButtonHelper.JustLeftClicked && pieceId != _currentItemId)
                        {
                            UIButtonHelper.ConsumeLeftClick();
                            UISoundHelper.PlayTab();
                            OpenItem(pieceId, openUses: false);
                            return true;
                        }
                        break;
                    }
                    sx += 24;
                }
            }

            _bookmarkButton.IsActive = PinManager.IsBookmarked(_currentItemId);
            _bookmarkButton.CustomActiveTint = UITheme.Current.GoldHighlight;
            _bookmarkButton.Tooltip = Language.GetTextValue("Mods.CraftFlow.UI.Inspector.Bookmark");
            if (_bookmarkButton.UpdateAndCheckClick(deltaTime, out _))
            {
                UISoundHelper.PlayPin();
                PinManager.ToggleBookmark(_currentItemId);
            }

            bool pinned = PinManager.IsPinned(_currentItemId);
            _pinButton.Label = string.Empty;
            _pinButton.Tooltip = pinned
                ? Language.GetTextValue("Mods.CraftFlow.UI.Inspector.UnpinFromHud")
                : Language.GetTextValue("Mods.CraftFlow.UI.Inspector.PinToHud");
            _pinButton.IsActive = pinned;
            _pinButton.CustomActiveTint = UITheme.Current.AccentGreen;
            if (_pinButton.UpdateAndCheckClick(deltaTime, out _))
            {
                UISoundHelper.PlayPin();
                int qtyToPin = (_isTreeViewMode && TreeSubView != null) ? Math.Max(1, TreeSubView.TargetQuantity) : 1;
                if (pinned && qtyToPin > 1 && PinManager.PinnedTargets.Count > 0)
                {
                    bool updatedQty = false;
                    for (int i = 0; i < PinManager.PinnedTargets.Count; i++)
                    {
                        if (PinManager.PinnedTargets[i].ItemId == _currentItemId && PinManager.PinnedTargets[i].TargetQuantity != qtyToPin)
                        {
                            PinManager.Pin(_currentItemId, qtyToPin);
                            updatedQty = true;
                            break;
                        }
                    }
                    if (!updatedQty)
                        PinManager.Unpin(_currentItemId);
                }
                else
                {
                    PinManager.TogglePin(_currentItemId, qtyToPin);
                }
            }
        }

        if (hasCustomTransform)
        {
            _resetPosButton.Tooltip = Language.GetTextValue("Mods.CraftFlow.UI.Sidebar.ResetPosition");
            if (_resetPosButton.UpdateAndCheckClick(deltaTime, out _))
            {
                UISoundHelper.PlayClick();
                PinManager.ResetCustomInspectorPosition();
                _animatedHeight = 0f;
                ComputeLayout(deltaTime);
            }
        }

        _closeButton.Tooltip = Language.GetTextValue("Mods.CraftFlow.UI.Inspector.Close");
        if (_closeButton.UpdateAndCheckClick(deltaTime, out _))
        {
            UISoundHelper.PlayClose();
            Close();
            return true;
        }

        // Header window dragging
        Rectangle headerDragArea = new(_panel.Bounds.X, _panel.Bounds.Y, _panel.Bounds.Width, HeaderHeight);
        bool overHeaderButtons = _backButton.Bounds.Contains(mouse) ||
                                 _forwardButton.Bounds.Contains(mouse) ||
                                 (!isNpcMode && (_listModeButton.Bounds.Contains(mouse) ||
                                                 _treeModeButton.Bounds.Contains(mouse) ||
                                                 _magicStorageSyncBtn.Bounds.Contains(mouse) ||
                                                 _pinSetButton.Bounds.Contains(mouse) ||
                                                 _armorSetSlotsArea.Contains(mouse) ||
                                                 _bookmarkButton.Bounds.Contains(mouse) ||
                                                 _pinButton.Bounds.Contains(mouse))) ||
                                 _closeButton.Bounds.Contains(mouse) ||
                                 (hasCustomTransform && _resetPosButton.Bounds.Contains(mouse));

        if (!_draggingWindow && headerDragArea.Contains(mouse) && !overHeaderButtons)
        {
            if (UIButtonHelper.JustLeftClicked)
            {
                UIButtonHelper.ConsumeLeftClick();
                double now = Main.gameTimeCache.TotalGameTime.TotalSeconds;
                if (hasCustomTransform && (now - _lastHeaderClickSeconds) < 0.32)
                {
                    UISoundHelper.PlayClick();
                    PinManager.ResetCustomInspectorPosition();
                    _animatedHeight = 0f;
                    ComputeLayout(deltaTime);
                    _lastHeaderClickSeconds = 0;
                }
                else
                {
                    _lastHeaderClickSeconds = now;
                    _draggingWindow = true;
                    _dragMouseStart = new Vector2(mouse.X, mouse.Y);
                    _dragWindowStart = new Vector2(_panel.Bounds.X, _panel.Bounds.Y);
                }
            }
            else if (UIButtonHelper.JustRightClicked && hasCustomTransform)
            {
                UIButtonHelper.ConsumeRightClick();
                UISoundHelper.PlayClick();
                PinManager.ResetCustomInspectorPosition();
                _animatedHeight = 0f;
                ComputeLayout(deltaTime);
            }
        }

        if (_draggingWindow)
        {
            if (Main.mouseLeft)
            {
                Vector2 nextPos = _dragWindowStart + (new Vector2(mouse.X, mouse.Y) - _dragMouseStart);
                PinManager.SetCustomInspectorPosition(nextPos);
                ComputeLayout(deltaTime);
            }
            else
            {
                _draggingWindow = false;
            }
        }

        if (isNpcMode)
        {
            UpdateFilterBox(deltaTime);

            for (int i = 0; i < _visibleNpcTabs.Count; i++)
            {
                NpcInspectorTabKind nKind = _visibleNpcTabs[i];
                FilterChip tabBtn = _npcTabButtons[(int)nKind];
                tabBtn.IsActive = _activeNpcTab == nKind;
                if (tabBtn.UpdateAndCheckClick(deltaTime, out _))
                {
                    if (_activeNpcTab != nKind)
                    {
                        UISoundHelper.PlayTab();
                        _activeNpcTab = nKind;
                        _inlineFilterBox.SetText(string.Empty, notify: false);
                        _sourceListView.BindNpcData(_currentNpcNetId, _activeNpcTab, string.Empty);
                        UpdateCurrentHistoryMode();
                    }
                }
            }

            _sourceListView.Update(deltaTime);
        }
        else if (!_isTreeViewMode)
        {
            UpdateFilterBox(deltaTime);

            for (int i = 0; i < _visibleTabs.Count; i++)
            {
                InspectorTabKind kind = _visibleTabs[i];
                FilterChip tabBtn = _tabButtons[(int)kind];
                tabBtn.IsActive = _activeTab == kind;
                if (tabBtn.UpdateAndCheckClick(deltaTime, out _))
                {
                    if (_activeTab != kind)
                    {
                        UISoundHelper.PlayTab();
                        _activeTab = kind;
                        _inlineFilterBox.SetText(string.Empty, notify: false);
                        _sourceListView.BindSourceData(_currentItemId, _activeTab, string.Empty);
                        UpdateCurrentHistoryMode();
                    }
                }
            }

            _sourceListView.Update(deltaTime);
        }
        else if (TreeSubView != null)
        {
            _inlineFilterBox.Unfocus();
            TreeSubView.Update(deltaTime);
        }

        return _panel.Bounds.Contains(mouse);
    }

    private void UpdateFilterBox(float deltaTime)
    {
        if (_showInlineFilter)
        {
            _inlineFilterBox.Placeholder = Language.GetTextValue("Mods.CraftFlow.UI.Inspector.FilterPlaceholder");
            _inlineFilterBox.Update(deltaTime);
        }
        else if (_inlineFilterBox.IsFocused)
        {
            _inlineFilterBox.Unfocus();
        }
    }

    public void Draw(SpriteBatch sb)
    {
        float alpha = _panel.VisibilityProgress;
        if (alpha <= 0.01f)
            return;

        ThemePalette theme = UITheme.Current;
        Rectangle b = _panel.Bounds;
        bool isNpcMode = _currentNpcNetId != 0;

        _panel.Draw(sb, IsFocusedWindow);

        // Single-surface modern header (delicate hairline separator instead of heavy boxy title bar!)
        Rectangle hdrSep = new(b.X + 10, b.Y + HeaderHeight, b.Width - 20, 1);
        ProceduralTextures.DrawRect(sb, hdrSep, theme.SubtleBorder * (0.75f * alpha));

        _backButton.Draw(sb, alpha, 0.68f);
        _forwardButton.Draw(sb, alpha, 0.68f);

        Rectangle heroSlot = new(_forwardButton.Bounds.Right + 5, b.Y + 4, 28, 28);
        bool hasCustomTransform = PinManager.HasCustomInspectorPos || PinManager.HasCustomInspectorSize;

        if (isNpcMode)
        {
            int npcType = ContentSamples.NpcsByNetId.TryGetValue(_currentNpcNetId, out NPC? s) && s != null ? s.type : _currentNpcNetId;
            Rectangle npcAura = new(heroSlot.X - 6, heroSlot.Y - 6, heroSlot.Width + 12, heroSlot.Height + 12);
            ProceduralTextures.DrawRadialGlow(sb, npcAura, theme.AccentGreen * (0.28f * alpha));
            ProceduralTextures.DrawSlotBox(sb, heroSlot, theme.RecessedBg * (0.75f * alpha), (theme.AccentGreen * 0.55f) * alpha);
            SourceListView.DrawNpcPortrait(sb, npcType, heroSlot, alpha);

            string npcName = Lang.GetNPCNameValue(_currentNpcNetId);
            string biome = DropIndex.GetNpcBiomeSummary(_currentNpcNetId);
            int kills = DropIndex.GetNpcKillCount(_currentNpcNetId);
            string sub = kills > 0
                ? (!string.IsNullOrEmpty(biome)
                    ? $"{biome} • {Language.GetTextValue("Mods.CraftFlow.UI.Inspector.KillsCount", kills)}"
                    : Language.GetTextValue("Mods.CraftFlow.UI.Inspector.KillsCount", kills))
                : biome;

            int rightLim = (hasCustomTransform ? _resetPosButton.Bounds.X : _closeButton.Bounds.X) - 8;
            int maxW = Math.Max(70, rightLim - (heroSlot.Right + 8));

            if (!string.IsNullOrEmpty(sub))
            {
                UITextRenderer.DrawVCentered(sb, npcName, heroSlot.Right + 7, b.Y + 2, 18, theme.TextPrimary * alpha, 0.74f, maxW);
                UITextRenderer.DrawVCentered(sb, sub, heroSlot.Right + 7, b.Y + 19, 15, theme.AccentGreen * (0.88f * alpha), 0.58f, maxW);
            }
            else
            {
                UITextRenderer.DrawVCentered(sb, npcName, heroSlot.Right + 7, b.Y + 1, HeaderHeight, theme.TextPrimary * alpha, 0.76f, maxW);
            }

            if (hasCustomTransform)
                _resetPosButton.Draw(sb, alpha, 0.65f);
            _closeButton.Draw(sb, alpha, 0.70f);

            for (int i = 0; i < _visibleNpcTabs.Count; i++)
            {
                NpcInspectorTabKind nk = _visibleNpcTabs[i];
                _npcTabButtons[(int)nk].Draw(sb, alpha, 0.65f);
            }

            if (_showInlineFilter)
                _inlineFilterBox.Draw(sb, alpha);

            Rectangle div = new(b.X + 10, _sourceListView.Bounds.Y - 4, b.Width - 20, 1);
            ProceduralTextures.DrawRect(sb, div, theme.SubtleBorder * alpha);
            _sourceListView.Draw(sb, alpha);
        }
        else
        {
            Color rarityCol = ItemIconRenderer.GetItemRarityColor(_currentItemId);
            Color heroRim = Color.Lerp(theme.AccentBlue, rarityCol, 0.65f) * 0.65f;

            // Soft radial rarity aura behind hero item icon!
            Rectangle auraRect = new(heroSlot.X - 8, heroSlot.Y - 8, heroSlot.Width + 16, heroSlot.Height + 16);
            ProceduralTextures.DrawRadialGlow(sb, auraRect, rarityCol * (0.34f * alpha));

            ProceduralTextures.DrawSlotBox(sb, heroSlot, theme.RecessedBg * (0.72f * alpha), heroRim * alpha);
            ItemIconRenderer.DrawItemInSlot(sb, _currentItemId, heroSlot, 1, alpha, 1.15f);
            if (heroSlot.Contains(new Point(Main.mouseX, Main.mouseY)))
            {
                HoverCaptureSystem.SetCraftFlowHoveredItem(_currentItemId, showItemTooltip: true);
            }

            IndexedItemEntry? entry = RecipeIndex.GetItemEntry(_currentItemId);
            string itemName = entry?.DisplayName ?? Lang.GetItemNameValue(_currentItemId);
            string modBadge = entry != null ? $"@{entry.ModDisplayName}" : string.Empty;

            int leftmostRightBtn = _listModeButton.Bounds.X;
            if (_magicStorageSyncBtn.Bounds.Width > 0 && _magicStorageSyncBtn.Bounds.X < leftmostRightBtn)
                leftmostRightBtn = _magicStorageSyncBtn.Bounds.X;
            if (_pinSetButton.Bounds.Width > 0 && _pinSetButton.Bounds.X < leftmostRightBtn)
                leftmostRightBtn = _pinSetButton.Bounds.X;
            if (_armorSetSlotsArea.Width > 0 && _armorSetSlotsArea.X < leftmostRightBtn)
                leftmostRightBtn = _armorSetSlotsArea.X;

            int maxTitleW = Math.Max(54, leftmostRightBtn - (heroSlot.Right + 10));
            if (!string.IsNullOrEmpty(modBadge))
            {
                UITextRenderer.DrawVCentered(sb, itemName, heroSlot.Right + 7, b.Y + 2, 18, rarityCol * alpha, 0.74f, maxTitleW);
                UITextRenderer.DrawVCentered(sb, modBadge, heroSlot.Right + 7, b.Y + 19, 15, theme.AccentBlue * (0.85f * alpha), 0.57f, maxTitleW);
            }
            else
            {
                UITextRenderer.DrawVCentered(sb, itemName, heroSlot.Right + 7, b.Y + 1, HeaderHeight, rarityCol * alpha, 0.76f, maxTitleW);
            }

            // Draw inline clickable armor set mini-slots!
            if (_armorSetSlotsArea.Width > 0)
            {
                Point mouse = new(Main.mouseX, Main.mouseY);
                int sx = _armorSetSlotsArea.X;
                for (int i = 0; i < _armorSetPieces.Count; i++)
                {
                    int pieceId = _armorSetPieces[i];
                    Rectangle pSlot = new(sx, _armorSetSlotsArea.Y, 22, 22);
                    bool isCurrent = pieceId == _currentItemId;
                    bool hoverPiece = pSlot.Contains(mouse);
                    Color pFill = isCurrent ? theme.SlotSelectedBg : (hoverPiece ? theme.SlotHoverBg : theme.RecessedBg);
                    Color pRim = isCurrent ? theme.GoldHighlight * 0.85f : (hoverPiece ? theme.SlotHoverBorder : theme.SubtleBorder);
                    ProceduralTextures.DrawSlotBox(sb, pSlot, pFill * alpha, pRim * alpha);
                    ItemIconRenderer.DrawItemInSlot(sb, pieceId, pSlot, 1, alpha, 1.25f);
                    sx += 24;
                }
            }

            if (_pinSetButton.Bounds.Width > 0)
                _pinSetButton.Draw(sb, alpha, 0.60f);

            if (_magicStorageSyncBtn.Bounds.Width > 0)
                _magicStorageSyncBtn.Draw(sb, alpha, 0.58f);

            _listModeButton.Draw(sb, alpha, 0.66f);
            if (CanOpenTreeForItem(_currentItemId) && TreeSubView != null)
                _treeModeButton.Draw(sb, alpha, 0.66f);

            _bookmarkButton.Draw(sb, alpha, 0.68f);
            _pinButton.Draw(sb, alpha, 0.66f);
            if (hasCustomTransform)
                _resetPosButton.Draw(sb, alpha, 0.65f);
            _closeButton.Draw(sb, alpha, 0.70f);

            if (!_isTreeViewMode)
            {
                for (int i = 0; i < _visibleTabs.Count; i++)
                {
                    InspectorTabKind kind = _visibleTabs[i];
                    _tabButtons[(int)kind].Draw(sb, alpha, 0.65f);
                }

                if (_showInlineFilter)
                {
                    _inlineFilterBox.Draw(sb, alpha);
                }

                Rectangle divider = new(b.X + 10, _sourceListView.Bounds.Y - 4, b.Width - 20, 1);
                ProceduralTextures.DrawRect(sb, divider, theme.SubtleBorder * alpha);

                _sourceListView.Draw(sb, alpha);
            }
            else if (TreeSubView != null)
            {
                TreeSubView.Draw(sb, alpha);
            }
        }

        ProceduralTextures.DrawResizeGrip(sb, b, theme.TextMuted * (0.55f * alpha));
    }

    private bool AreAllSetPiecesPinned()
    {
        if (_armorSetPieces.Count == 0)
            return false;
        for (int i = 0; i < _armorSetPieces.Count; i++)
        {
            if (!PinManager.IsPinned(_armorSetPieces[i]))
                return false;
        }
        return true;
    }

    private void ApplySelection(
        int itemId,
        int npcNetId,
        InspectorTabKind tab,
        NpcInspectorTabKind npcTab,
        bool treeMode,
        bool pushHistory)
    {
        _currentItemId = itemId;
        _currentNpcNetId = npcNetId;
        _activeTab = tab;
        _activeNpcTab = npcTab;

        if (npcNetId != 0)
        {
            _isTreeViewMode = false;
            _armorSetPieces.Clear();
            _sourceListView.BindNpcData(npcNetId, _activeNpcTab, _inlineFilterBox.Text);
        }
        else
        {
            _isTreeViewMode = treeMode && CanOpenTreeForItem(itemId) && TreeSubView != null;
            RecipeIndex.FindMatchingArmorSetPieces(itemId, _armorSetPieces);

            if (_isTreeViewMode)
                TreeSubView?.SetTargetItem(itemId);
            else
                _sourceListView.BindSourceData(itemId, _activeTab, _inlineFilterBox.Text);
        }

        if (pushHistory)
        {
            HistoryEntry next = new(itemId, npcNetId, _activeTab, _activeNpcTab, _isTreeViewMode);
            if (_historyCursor >= 0 && _historyCursor < _history.Count)
            {
                HistoryEntry cur = _history[_historyCursor];
                if (cur.ItemId == next.ItemId &&
                    cur.NpcNetId == next.NpcNetId &&
                    cur.Tab == next.Tab &&
                    cur.NpcTab == next.NpcTab &&
                    cur.TreeMode == next.TreeMode)
                {
                    return;
                }

                if (_historyCursor + 1 < _history.Count)
                    _history.RemoveRange(_historyCursor + 1, _history.Count - (_historyCursor + 1));
            }

            if (_history.Count >= 64)
                _history.RemoveAt(0);

            _history.Add(next);
            _historyCursor = _history.Count - 1;
        }
    }

    private void UpdateCurrentHistoryMode()
    {
        if (_historyCursor >= 0 && _historyCursor < _history.Count)
        {
            _history[_historyCursor] = new HistoryEntry(_currentItemId, _currentNpcNetId, _activeTab, _activeNpcTab, _isTreeViewMode);
        }
    }

    private InspectorTabKind ChooseFirstAcquisitionTab()
    {
        InspectorTabKind[] priority =
        [
            InspectorTabKind.Recipes,
            InspectorTabKind.Shimmer,
            InspectorTabKind.NpcDrops,
            InspectorTabKind.BagLoot,
            InspectorTabKind.Shops,
            InspectorTabKind.Uses
        ];

        for (int i = 0; i < priority.Length; i++)
        {
            if (_visibleTabs.Contains(priority[i]))
                return priority[i];
        }
        return InspectorTabKind.Recipes;
    }

    private void RebuildAvailableNpcTabs(int npcNetId)
    {
        _visibleNpcTabs.Clear();

        int dropsCount = DropIndex.GetDropsFromNpc(npcNetId).Count;
        if (dropsCount > 0)
        {
            _visibleNpcTabs.Add(NpcInspectorTabKind.Loot);
            _npcTabButtons[(int)NpcInspectorTabKind.Loot].Label = Language.GetTextValue("Mods.CraftFlow.UI.Inspector.TabDrops", dropsCount);
        }

        int npcType = ContentSamples.NpcsByNetId.TryGetValue(npcNetId, out NPC? s) && s != null ? s.type : npcNetId;
        int shopCount = ShopIndex.GetCatalogForNpc(npcType).Count;
        if (shopCount > 0)
        {
            _visibleNpcTabs.Add(NpcInspectorTabKind.Shop);
            _npcTabButtons[(int)NpcInspectorTabKind.Shop].Label = Language.GetTextValue("Mods.CraftFlow.UI.Inspector.TabShops", shopCount);
        }
    }

    private void RebuildAvailableTabs(int itemId)
    {
        _visibleTabs.Clear();

        int recCount = RecipeIndex.GetRecipesForResult(itemId).Count;
        if (recCount > 0)
        {
            _visibleTabs.Add(InspectorTabKind.Recipes);
            _tabButtons[(int)InspectorTabKind.Recipes].Label = Language.GetTextValue("Mods.CraftFlow.UI.Inspector.TabRecipes", recCount);
        }

        RecipeIndex.FillRecipesUsingIngredient(itemId, _usesCountScratch);
        int usesCount = _usesCountScratch.Count;
        if (usesCount > 0)
        {
            _visibleTabs.Add(InspectorTabKind.Uses);
            _tabButtons[(int)InspectorTabKind.Uses].Label = Language.GetTextValue("Mods.CraftFlow.UI.Inspector.TabUses", usesCount);
        }

        int shimmerCount = ShimmerIndex.GetEntriesForItem(itemId).Count;
        if (shimmerCount > 0)
        {
            _visibleTabs.Add(InspectorTabKind.Shimmer);
            _tabButtons[(int)InspectorTabKind.Shimmer].Label = Language.GetTextValue("Mods.CraftFlow.UI.Inspector.TabShimmer", shimmerCount);
        }

        int dropsCount = DropIndex.GetNpcDropsForItem(itemId).Count;
        if (dropsCount > 0)
        {
            _visibleTabs.Add(InspectorTabKind.NpcDrops);
            _tabButtons[(int)InspectorTabKind.NpcDrops].Label = Language.GetTextValue("Mods.CraftFlow.UI.Inspector.TabDrops", dropsCount);
        }

        int lootCount = DropIndex.GetContainerLootForItem(itemId).Count;
        if (lootCount > 0)
        {
            _visibleTabs.Add(InspectorTabKind.BagLoot);
            _tabButtons[(int)InspectorTabKind.BagLoot].Label = Language.GetTextValue("Mods.CraftFlow.UI.Inspector.TabLoot", lootCount);
        }

        int shopsCount = ShopIndex.GetShopsForItem(itemId).Count;
        if (shopsCount > 0)
        {
            _visibleTabs.Add(InspectorTabKind.Shops);
            _tabButtons[(int)InspectorTabKind.Shops].Label = Language.GetTextValue("Mods.CraftFlow.UI.Inspector.TabShops", shopsCount);
        }
    }

    private void ComputeLayout(float deltaTime)
    {
        Rectangle sidebarRect = SidebarBoundsProvider?.Invoke() ?? Rectangle.Empty;

        int corridorLeft = Main.playerInventory ? 578 : 20;
        int corridorRight = Main.playerInventory ? Main.screenWidth - 226 : Main.screenWidth - 20;

        bool sidebarDockedRight = false;
        bool sidebarDockedLeft = false;

        if (sidebarRect.Width > 0 && !PinManager.HasCustomSidebarPos)
        {
            if (sidebarRect.X >= Main.screenWidth / 2)
            {
                sidebarDockedRight = true;
                corridorRight = Math.Min(corridorRight, sidebarRect.Left - 8);
            }
            else
            {
                sidebarDockedLeft = true;
                corridorLeft = Math.Max(corridorLeft, sidebarRect.Right + 8);
            }
        }

        int corridorW = corridorRight - corridorLeft;
        if (corridorW < 390)
        {
            corridorLeft = Main.playerInventory ? 160 : 16;
            if (sidebarRect.Width > 0 && sidebarRect.X >= Main.screenWidth / 2)
                corridorRight = Math.Max(corridorLeft + 390, sidebarRect.Left - 8);
            else
                corridorRight = Main.screenWidth - 16;
            corridorW = Math.Max(390, corridorRight - corridorLeft);
        }

        int maxScreenW = Math.Max(380, Main.screenWidth - 20);
        int desiredW = PinManager.HasCustomInspectorSize
            ? PinManager.CustomInspectorSize.X
            : (_isTreeViewMode
                ? Math.Clamp(corridorW, 560, 740)
                : Math.Clamp(corridorW, 396, 492));
        int w = Math.Clamp(desiredW, 380, maxScreenW);

        int maxScreenH = Math.Max(200, Main.screenHeight - 32);
        int targetH;
        if (PinManager.HasCustomInspectorSize)
        {
            targetH = PinManager.CustomInspectorSize.Y;
        }
        else if (_isTreeViewMode && _currentNpcNetId == 0)
        {
            targetH = Math.Clamp((int)(Main.screenHeight * 0.60f), 330, 530);
        }
        else
        {
            int cardsContentH = Math.Max(SourceListView.BaseCardHeight, _sourceListView.MeasureEstimatedTotalHeight(w - 18));
            int chromeH = HeaderHeight + 32 + 12;
            targetH = Math.Clamp(chromeH + cardsContentH, 144, Math.Min(440, Main.screenHeight - 130));
        }

        targetH = Math.Min(maxScreenH, targetH);

        // Dock directly beside the Sidebar so mouse travel is tiny and Inventory/Chests stay 100% uncovered!
        int defaultX;
        int defaultY;
        if (sidebarDockedRight)
        {
            defaultX = Math.Max(Main.playerInventory ? 576 : 16, sidebarRect.Left - 8 - w);
            defaultY = sidebarRect.Top;
        }
        else if (sidebarDockedLeft)
        {
            defaultX = Math.Min(Main.screenWidth - w - 16, sidebarRect.Right + 8);
            defaultY = sidebarRect.Top;
        }
        else if (Main.playerInventory)
        {
            defaultX = Math.Max(578, corridorRight - w);
            defaultY = 96;
        }
        else
        {
            defaultX = (Main.screenWidth - w) / 2;
            defaultY = Math.Max(88, (Main.screenHeight - targetH) / 2);
        }

        if (_animatedHeight <= 1f || PinManager.HasCustomInspectorSize)
            _animatedHeight = targetH;
        else
            _animatedHeight = AnimationHelper.Damp(_animatedHeight, targetH, 22f, deltaTime);

        int h = Math.Clamp((int)MathF.Round(_animatedHeight), 140, maxScreenH);

        Vector2 targetPos = PinManager.HasCustomInspectorPos
            ? PinManager.CustomInspectorPos
            : new Vector2(defaultX, defaultY);

        int x = Math.Clamp((int)targetPos.X, 8, Math.Max(8, Main.screenWidth - w - 8));
        int y = Math.Clamp((int)targetPos.Y, 8, Math.Max(8, Main.screenHeight - h - 8));

        _panel.Bounds = new Rectangle(x, y, w, h);

        int btnY = y + 7;
        _backButton.Bounds = new Rectangle(x + 8, btnY, 20, 22);
        _forwardButton.Bounds = new Rectangle(x + 29, btnY, 20, 22);

        bool hasCustomTransform = PinManager.HasCustomInspectorPos || PinManager.HasCustomInspectorSize;
        int rx = x + w - 7;
        _closeButton.Bounds = new Rectangle(rx - 22, btnY, 22, 22);
        rx -= 25;

        if (hasCustomTransform)
        {
            _resetPosButton.Bounds = new Rectangle(rx - 22, btnY, 22, 22);
            rx -= 25;
        }
        else
        {
            _resetPosButton.Bounds = Rectangle.Empty;
        }

        if (_currentNpcNetId != 0)
        {
            _pinButton.Bounds = Rectangle.Empty;
            _bookmarkButton.Bounds = Rectangle.Empty;
            _treeModeButton.Bounds = Rectangle.Empty;
            _listModeButton.Bounds = Rectangle.Empty;
            _magicStorageSyncBtn.Bounds = Rectangle.Empty;
            _pinSetButton.Bounds = Rectangle.Empty;
            _armorSetSlotsArea = Rectangle.Empty;

            LayoutTabsAndFilter(x, y, w, h, isNpcMode: true);
            return;
        }

        // Sleek compact icon cluster: [≡] [⑂]  [MS?]  [★] [📌]
        _pinButton.Bounds = new Rectangle(rx - 24, btnY, 24, 22);
        rx -= 27;

        _bookmarkButton.Bounds = new Rectangle(rx - 24, btnY, 24, 22);
        rx -= 29;

        bool canShowTree = CanOpenTreeForItem(_currentItemId) && TreeSubView != null;
        if (canShowTree)
        {
            _treeModeButton.Bounds = new Rectangle(rx - 24, btnY, 24, 22);
            rx -= 26;
        }
        else
        {
            _treeModeButton.Bounds = Rectangle.Empty;
        }

        _listModeButton.Bounds = new Rectangle(rx - 24, btnY, 24, 22);
        rx -= 28;

        if (MagicStorageBridge.IsMagicStorageUIOpen)
        {
            _magicStorageSyncBtn.Bounds = new Rectangle(rx - 40, btnY, 40, 22);
            rx -= 44;
        }
        else
        {
            _magicStorageSyncBtn.Bounds = Rectangle.Empty;
        }

        // Inline Armor Set Mini-Slots + compact [+Set] button!
        if (_armorSetPieces.Count >= 2)
        {
            string setLbl = Language.GetTextValue("Mods.CraftFlow.UI.Inspector.PinArmorSetShort");
            int setBtnW = FilterChip.MeasurePreferredWidth(setLbl, false, 0.58f);
            int slotsW = _armorSetPieces.Count * 24 - 2;
            int totalSetCluster = slotsW + 4 + setBtnW;

            if (rx - totalSetCluster > x + 175)
            {
                _pinSetButton.Label = setLbl;
                _pinSetButton.Tooltip = Language.GetTextValue("Mods.CraftFlow.UI.Inspector.PinArmorSetTooltip");
                _pinSetButton.Bounds = new Rectangle(rx - setBtnW, btnY, setBtnW, 22);
                rx -= setBtnW + 4;

                _armorSetSlotsArea = new Rectangle(rx - slotsW, btnY, slotsW, 22);
            }
            else
            {
                _pinSetButton.Bounds = Rectangle.Empty;
                _armorSetSlotsArea = Rectangle.Empty;
            }
        }
        else
        {
            _pinSetButton.Bounds = Rectangle.Empty;
            _armorSetSlotsArea = Rectangle.Empty;
        }

        if (!_isTreeViewMode)
        {
            LayoutTabsAndFilter(x, y, w, h, isNpcMode: false);
        }
        else if (TreeSubView != null)
        {
            TreeSubView.Bounds = new Rectangle(x + 8, y + HeaderHeight + 6, w - 16, Math.Max(72, h - HeaderHeight - 14));
        }
    }

    private void LayoutTabsAndFilter(int x, int y, int w, int h, bool isNpcMode)
    {
        _showInlineFilter = _sourceListView.TotalUnfilteredCardCount >= 4 || _inlineFilterBox.Text.Length > 0;

        int tabY = y + HeaderHeight + 5;
        int maxTabRight = x + w - 10;

        if (_showInlineFilter)
        {
            int filterW = Math.Clamp(w / 4, 112, 156);
            _inlineFilterBox.Bounds = new Rectangle(x + w - 10 - filterW, tabY, filterW, 22);
            _inlineFilterBox.ShowSearchIcon = false;
            maxTabRight = _inlineFilterBox.Bounds.X - 6;
        }
        else
        {
            _inlineFilterBox.Bounds = Rectangle.Empty;
        }

        int tabX = x + 10;
        if (isNpcMode)
        {
            for (int i = 0; i < _visibleNpcTabs.Count; i++)
            {
                NpcInspectorTabKind nk = _visibleNpcTabs[i];
                FilterChip chip = _npcTabButtons[(int)nk];
                int cw = FilterChip.MeasurePreferredWidth(chip.Label, false, 0.65f) - 4;
                chip.Bounds = new Rectangle(tabX, tabY, cw, 22);
                tabX += cw + 4;
            }
        }
        else
        {
            for (int i = 0; i < _visibleTabs.Count; i++)
            {
                InspectorTabKind kind = _visibleTabs[i];
                FilterChip chip = _tabButtons[(int)kind];
                int cw = FilterChip.MeasurePreferredWidth(chip.Label, false, 0.65f) - 4;
                if (tabX + cw > maxTabRight && tabX > x + 10)
                {
                    tabX = x + 10;
                    tabY += 25;
                }
                chip.Bounds = new Rectangle(tabX, tabY, cw, 22);
                tabX += cw + 4;
            }
        }

        int listTop = tabY + 28;
        if (_showInlineFilter)
            listTop = Math.Max(listTop, _inlineFilterBox.Bounds.Bottom + 6);

        _sourceListView.Bounds = new Rectangle(x + 10, listTop, w - 20, Math.Max(44, (y + h - 8) - listTop));
    }
}
