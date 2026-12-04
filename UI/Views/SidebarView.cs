#nullable enable
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ID;
using Terraria.Localization;
using CraftFlow.Common.Configs;
using CraftFlow.Common.Systems;
using CraftFlow.Core.Indexing;
using CraftFlow.Core.Tracking;
using CraftFlow.UI.Primitives;
using CraftFlow.UI.Theme;

namespace CraftFlow.UI.Views;

public sealed class SidebarView
{
    private const int DragHandleHeight = 11;

    private readonly GlassPanel _panel = new() { WithShadow = true };
    private readonly SearchTextBox _searchBox = new();
    private readonly VirtualItemGrid _mainGrid = new();
    private readonly VirtualItemGrid _bookmarksGrid = new();
    private readonly SmoothScrollContainer _modDropdownScroll = new();

    private readonly FilterChip _collapseButton = new() { UseBoxShape = true, IsFramelessTab = true };
    private readonly FilterChip _configButton = new() { UseBoxShape = true, IsFramelessTab = true, Glyph = UIGlyphKind.SettingsGear };
    private readonly FilterChip _themeButton = new() { UseBoxShape = true, IsFramelessTab = true, Glyph = UIGlyphKind.ThemePalette };
    private readonly FilterChip _resetDockButton = new() { UseBoxShape = true, IsFramelessTab = true, Glyph = UIGlyphKind.ResetDock };
    private readonly FilterChip _modSelectorChip = new() { UseBoxShape = true };
    private readonly FilterChip _sortChip = new() { UseBoxShape = true, Glyph = UIGlyphKind.SortArrows };
    private readonly FilterChip _ownedChip = new() { UseBoxShape = true, IconItemId = ItemID.Chest };
    private readonly FilterChip _craftableChip = new() { UseBoxShape = true, IconItemId = ItemID.IronAnvil };

    private readonly FilterChip[] _categoryChips;
    private readonly ItemCategoryFlags[] _categoryFlags =
    [
        ItemCategoryFlags.None,
        ItemCategoryFlags.Weapon,
        ItemCategoryFlags.Armor,
        ItemCategoryFlags.Accessory,
        ItemCategoryFlags.PotionOrFood,
        ItemCategoryFlags.Placeable,
        ItemCategoryFlags.Material
    ];

    private readonly List<FilterChip> _weaponSubChips = new(8);
    private readonly List<(ItemCategoryFlags vanillaFlag, int customDcType)> _weaponSubTargets = new(8);
    private int _builtModdedClassCount = -1;

    private readonly List<int> _filteredItems = new(8192);
    private SearchFilterState _lastAppliedFilter = new("__UNINIT__", ItemCategoryFlags.None, string.Empty, false);

    private ItemCategoryFlags _selectedPrimaryCategory = ItemCategoryFlags.None;
    private ItemCategoryFlags _selectedWeaponSubCategory = ItemCategoryFlags.None;
    private int _selectedCustomDamageClassType = -1;
    private int _selectedModIndex = -1; // -1 = All Mods
    private ItemSortMode _sortMode = ItemSortMode.DefaultId;
    private bool _onlyOwnedNow;
    private bool _onlyCraftableNow;
    private bool _hideDecorInCraftable = true;
    private bool _modDropdownOpen;
    private Rectangle _modDropdownRect;
    private bool _dirtyFilter = true;

    private bool _draggingWindow;
    private Vector2 _dragMouseStart;
    private Vector2 _dragWindowStart;
    private double _lastHeaderClickSeconds;

    private bool _resizingWindow;
    private Vector2 _resizeMouseStart;
    private Point _resizeStartSize;
    private bool _wasInventoryOpen;

    private string _cachedCountText = string.Empty;
    private int _cachedCountValue = -1;
    private int _cachedCultureLegacyId = -1;

    private static readonly HashSet<int> _highlightMatchIds = new(512);
    public static bool IsInventoryHighlightActive { get; private set; }
    public static HashSet<int> HighlightedItemIds => _highlightMatchIds;

    public static void ClearStaticCaches()
    {
        IsInventoryHighlightActive = false;
        _highlightMatchIds.Clear();
    }

    public bool IsCollapsed { get; set; }
    public bool ManualOverrideVisible { get; set; }
    public bool IsFocusedWindow { get; set; }

    public Action<int, bool>? OnInspectItemRequested; // (itemId, openUsesTab)
    public Action<int>? OnInspectItemTreeRequested; // (itemId)

    public SidebarView()
    {
        _categoryChips = new FilterChip[_categoryFlags.Length];
        for (int i = 0; i < _categoryChips.Length; i++)
        {
            _categoryChips[i] = new FilterChip
            {
                UseBoxShape = true,
                IsFramelessTab = true
            };
        }

        _searchBox.AllowHighlightToggle = true;
        _searchBox.OnTextChanged += _ => _dirtyFilter = true;
        _searchBox.OnHighlightToggled += _ => UpdateHighlightState();
        _searchBox.OnSubmitEnter += HandleSearchEnter;
        _mainGrid.OnItemAction += HandleGridItemAction;
        _bookmarksGrid.OnItemAction += HandleGridItemAction;

        DataIndexSystem.OnIndicesRebuilt += () =>
        {
            _builtModdedClassCount = -1;
            MarkDirty();
        };
        PinManager.OnStateChanged += MarkBookmarksUpdated;
    }

    public bool IsInputFocused => _searchBox.IsFocused;

    public bool IsInteracting => _draggingWindow || _resizingWindow;

    public bool IsExpandedAndVisible => ShouldBeActive() && !IsCollapsed && _panel.VisibilityProgress > 0.05f;

    public Rectangle EffectiveBounds => IsExpandedAndVisible ? _panel.Bounds : Rectangle.Empty;

    public void UnfocusSearch() => _searchBox.Unfocus();

    public void ExpandAndFocusSearch()
    {
        ManualOverrideVisible = true;
        IsCollapsed = false;
        _searchBox.Focus();
    }

    public void CancelInteraction()
    {
        _draggingWindow = false;
        _resizingWindow = false;
    }

    public void MarkDirty() => _dirtyFilter = true;

    private void MarkBookmarksUpdated()
    {
        _bookmarksGrid.BindItems(PinManager.Bookmarks, CraftableItemsProvider?.Invoke(), PinManager.BookmarkSet, PinManager.PinnedSet);
    }

    public Func<HashSet<int>?>? CraftableItemsProvider { get; set; }

    private void HandleSearchEnter(bool shiftHeld)
    {
        if (_filteredItems.Count == 0)
            return;

        int topItem = _filteredItems[0];
        if (shiftHeld)
        {
            UISoundHelper.PlayPin();
            PinManager.TogglePin(topItem, 1);
        }
        else
        {
            UISoundHelper.PlayOpen();
            OnInspectItemRequested?.Invoke(topItem, false);
        }
    }

    public bool ShouldBeActive()
    {
        bool autoOpen = ClientConfig.Instance.AutoOpenWithInventory;
        if (ManualOverrideVisible)
            return true;
        return autoOpen && Main.playerInventory;
    }

    public bool IsPointOverUI(Point mouse)
    {
        if (_collapseButton.Bounds.Contains(mouse) && ShouldBeActive())
            return true;
        if (!IsCollapsed && _panel.ContainsPoint(mouse))
            return true;
        if (!IsCollapsed && _modDropdownOpen && _modDropdownRect.Contains(mouse))
            return true;
        return false;
    }

    public void ToggleVisibilityOrCollapse()
    {
        UISoundHelper.PlayClick();
        if (!Main.playerInventory)
        {
            ManualOverrideVisible = !ManualOverrideVisible;
            if (ManualOverrideVisible)
                IsCollapsed = false;
        }
        else
        {
            IsCollapsed = !IsCollapsed;
        }
    }

    public bool Update(float deltaTime)
    {
        bool invClosedThisFrame = _wasInventoryOpen && !Main.playerInventory;
        _wasInventoryOpen = Main.playerInventory;

        bool active = ShouldBeActive();
        if (!active && _searchBox.IsFocused)
            _searchBox.Unfocus();

        if (!active)
        {
            _draggingWindow = false;
            _resizingWindow = false;
            _modDropdownOpen = false;

            if (invClosedThisFrame)
                _panel.SnapVisible(false);
        }

        _panel.UpdateVisibility(active && !IsCollapsed, deltaTime, 20f);
        if (!active)
            return false;

        ClientConfig cfg = ClientConfig.Instance;
        EnsureWeaponSubChipsBuilt();
        RefreshLocalizedLabels();
        ComputeLayout(cfg);

        Point mouse = new(Main.mouseX, Main.mouseY);

        if (IsCollapsed)
        {
            _collapseButton.IsFramelessTab = false;
            _collapseButton.Label = "CF";
            _collapseButton.Glyph = cfg.SidebarPosition == SidebarAnchor.Right ? UIGlyphKind.ChevronLeft : UIGlyphKind.ChevronRight;
        }
        else
        {
            _collapseButton.IsFramelessTab = true;
            _collapseButton.Label = string.Empty;
            _collapseButton.Glyph = cfg.SidebarPosition == SidebarAnchor.Right ? UIGlyphKind.ChevronRight : UIGlyphKind.ChevronLeft;
        }

        _collapseButton.Tooltip = Language.GetTextValue("Mods.CraftFlow.UI.Sidebar.CollapseTooltip");
        _collapseButton.IsActive = false;
        if (_collapseButton.UpdateAndCheckClick(deltaTime, out _))
        {
            UISoundHelper.PlayClick();
            IsCollapsed = !IsCollapsed;
            if (IsCollapsed)
            {
                _searchBox.Unfocus();
                _draggingWindow = false;
                _resizingWindow = false;
                _modDropdownOpen = false;
            }
            return true;
        }

        if (IsCollapsed || _panel.VisibilityProgress <= 0.05f)
            return _collapseButton.Bounds.Contains(mouse);

        _configButton.Tooltip = Language.GetTextValue("Mods.CraftFlow.UI.Sidebar.OpenSettingsTooltip");
        if (_configButton.UpdateAndCheckClick(deltaTime, out _))
        {
            _searchBox.Unfocus();
            try
            {
                ClientConfig.Instance.Open();
            }
            catch
            {
            }
            return true;
        }

        _themeButton.Tooltip = Language.GetTextValue("Mods.CraftFlow.UI.Sidebar.CycleThemeTooltip", UITheme.ActivePreset.ToString());
        if (_themeButton.UpdateAndCheckClick(deltaTime, out _))
        {
            UISoundHelper.PlayClick();
            UITheme.CycleThemePreset();
        }

        bool hasCustomTransform = PinManager.HasCustomSidebarPos || PinManager.HasCustomSidebarSize;
        if (hasCustomTransform)
        {
            _resetDockButton.Tooltip = Language.GetTextValue("Mods.CraftFlow.UI.Sidebar.ResetPosition");
            if (_resetDockButton.UpdateAndCheckClick(deltaTime, out _))
            {
                UISoundHelper.PlayClick();
                PinManager.ResetCustomSidebarPosition();
                ComputeLayout(cfg);
            }
        }

        // Bottom-right corner resize grip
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
                int newW = Math.Clamp(_resizeStartSize.X + (mouse.X - (int)_resizeMouseStart.X), 210, Math.Max(220, Main.screenWidth - 32));
                int newH = Math.Clamp(_resizeStartSize.Y + (mouse.Y - (int)_resizeMouseStart.Y), 260, Math.Max(280, Main.screenHeight - 24));
                PinManager.SetCustomSidebarSize(new Point(newW, newH));
                ComputeLayout(cfg);
                return true;
            }
            _resizingWindow = false;
        }

        // Sleek top drag zone (top edge + space around controls; double-click / RMB resets dock)
        Rectangle headerDragRect = new(_panel.Bounds.X, _panel.Bounds.Y, _panel.Bounds.Width, DragHandleHeight + 4);
        bool overHeaderButtons = _searchBox.Bounds.Contains(mouse) ||
                                 _collapseButton.Bounds.Contains(mouse) ||
                                 _themeButton.Bounds.Contains(mouse) ||
                                 _configButton.Bounds.Contains(mouse) ||
                                 (hasCustomTransform && _resetDockButton.Bounds.Contains(mouse));

        if (!_draggingWindow && headerDragRect.Contains(mouse) && !overHeaderButtons)
        {
            HoverCaptureSystem.RequestSimpleTooltip(Language.GetTextValue("Mods.CraftFlow.UI.HUD.DragHint"));

            if (UIButtonHelper.JustLeftClicked)
            {
                UIButtonHelper.ConsumeLeftClick();
                double now = Main.gameTimeCache.TotalGameTime.TotalSeconds;
                if (hasCustomTransform && (now - _lastHeaderClickSeconds) < 0.32)
                {
                    UISoundHelper.PlayClick();
                    PinManager.ResetCustomSidebarPosition();
                    ComputeLayout(cfg);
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
                PinManager.ResetCustomSidebarPosition();
                ComputeLayout(cfg);
            }
        }

        if (_draggingWindow)
        {
            if (Main.mouseLeft)
            {
                Vector2 nextPos = _dragWindowStart + (new Vector2(mouse.X, mouse.Y) - _dragMouseStart);
                PinManager.SetCustomSidebarPosition(nextPos);
                ComputeLayout(cfg);
            }
            else
            {
                _draggingWindow = false;
            }
        }

        // Mod Dropdown Popover handles clicks before underlying controls
        if (_modDropdownOpen)
        {
            if (UpdateModDropdown(deltaTime, mouse))
                return true;
        }

        _searchBox.Update(deltaTime);

        // Category icon strip
        for (int i = 0; i < _categoryChips.Length; i++)
        {
            FilterChip chip = _categoryChips[i];
            ItemCategoryFlags flag = _categoryFlags[i];
            chip.IsActive = _selectedPrimaryCategory == flag;
            if (chip.UpdateAndCheckClick(deltaTime, out bool rClick))
            {
                UISoundHelper.PlayTab();
                _selectedPrimaryCategory = (_selectedPrimaryCategory == flag && flag != ItemCategoryFlags.None)
                    ? ItemCategoryFlags.None
                    : flag;
                if (_selectedPrimaryCategory != ItemCategoryFlags.Weapon)
                {
                    _selectedWeaponSubCategory = ItemCategoryFlags.None;
                    _selectedCustomDamageClassType = -1;
                }
                _dirtyFilter = true;
            }
            else if (rClick)
            {
                UISoundHelper.PlayClick();
                _selectedPrimaryCategory = ItemCategoryFlags.None;
                _selectedWeaponSubCategory = ItemCategoryFlags.None;
                _selectedCustomDamageClassType = -1;
                _dirtyFilter = true;
            }
        }

        // Weapon subclass chips (only visible when Weapons category is selected)
        if (_selectedPrimaryCategory == ItemCategoryFlags.Weapon)
        {
            for (int i = 0; i < _weaponSubChips.Count; i++)
            {
                FilterChip sub = _weaponSubChips[i];
                (ItemCategoryFlags vFlag, int dcType) = _weaponSubTargets[i];
                bool isSelected = dcType >= 0
                    ? _selectedCustomDamageClassType == dcType
                    : (_selectedCustomDamageClassType < 0 && _selectedWeaponSubCategory == vFlag);

                sub.IsActive = isSelected;
                if (sub.UpdateAndCheckClick(deltaTime, out _))
                {
                    UISoundHelper.PlayClick();
                    if (isSelected)
                    {
                        _selectedWeaponSubCategory = ItemCategoryFlags.None;
                        _selectedCustomDamageClassType = -1;
                    }
                    else if (dcType >= 0)
                    {
                        _selectedWeaponSubCategory = ItemCategoryFlags.None;
                        _selectedCustomDamageClassType = dcType;
                    }
                    else
                    {
                        _selectedWeaponSubCategory = vFlag;
                        _selectedCustomDamageClassType = -1;
                    }
                    _dirtyFilter = true;
                }
            }
        }

        // Mod selector chip
        IReadOnlyList<ModSourceInfo> mods = RecipeIndex.AvailableMods;
        if (_selectedModIndex >= mods.Count)
            _selectedModIndex = -1;

        _modSelectorChip.IsActive = _selectedModIndex >= 0 || _modDropdownOpen;
        if (_modSelectorChip.UpdateAndCheckClick(deltaTime, out bool modRightClick))
        {
            UISoundHelper.PlayClick();
            if (mods.Count > 1)
            {
                _modDropdownOpen = !_modDropdownOpen;
                _modDropdownScroll.ResetScroll();
            }
            else if (mods.Count == 1)
            {
                _selectedModIndex = _selectedModIndex == 0 ? -1 : 0;
                _dirtyFilter = true;
            }
        }
        else if (modRightClick && (_selectedModIndex >= 0 || _modDropdownOpen))
        {
            UISoundHelper.PlayClick();
            _selectedModIndex = -1;
            _modDropdownOpen = false;
            _dirtyFilter = true;
        }

        // Compact icon toggle: Sort mode
        _sortChip.IsActive = _sortMode != ItemSortMode.DefaultId;
        if (_sortChip.UpdateAndCheckClick(deltaTime, out bool sortRmb))
        {
            UISoundHelper.PlayClick();
            _sortMode = (ItemSortMode)(((int)_sortMode + 1) % 5);
            _dirtyFilter = true;
        }
        else if (sortRmb && _sortMode != ItemSortMode.DefaultId)
        {
            UISoundHelper.PlayClick();
            _sortMode = ItemSortMode.DefaultId;
            _dirtyFilter = true;
        }

        // Compact icon toggle: Owned / In-Storage
        _ownedChip.IsActive = _onlyOwnedNow;
        _ownedChip.CustomActiveTint = UITheme.Current.GoldHighlight;
        if (_ownedChip.UpdateAndCheckClick(deltaTime, out _))
        {
            UISoundHelper.PlayClick();
            _onlyOwnedNow = !_onlyOwnedNow;
            _dirtyFilter = true;
        }

        // Compact icon toggle: Craftable-now (RMB toggles No-Junk wall/decor exclusion, shown via tiny gold corner dot)
        _craftableChip.IsActive = _onlyCraftableNow;
        _craftableChip.CustomActiveTint = UITheme.Current.AccentGreen;
        _craftableChip.CornerBadgeDotColor = (_onlyCraftableNow && _hideDecorInCraftable)
            ? UITheme.Current.GoldHighlight
            : null;
        if (_craftableChip.UpdateAndCheckClick(deltaTime, out bool craftRmb))
        {
            UISoundHelper.PlayClick();
            _onlyCraftableNow = !_onlyCraftableNow;
            _dirtyFilter = true;
        }
        else if (craftRmb)
        {
            UISoundHelper.PlayClick();
            _hideDecorInCraftable = !_hideDecorInCraftable;
            if (!_onlyCraftableNow)
                _onlyCraftableNow = true;
            _dirtyFilter = true;
        }

        // Rebuild filtered item list only when query/filter/sort changed
        ItemCategoryFlags effectiveCategory = _selectedPrimaryCategory | _selectedWeaponSubCategory;
        string modFilterKey = (_selectedModIndex >= 0 && _selectedModIndex < mods.Count)
            ? mods[_selectedModIndex].ModKeyLower
            : string.Empty;

        SearchFilterState currentState = new(
            _searchBox.Text,
            effectiveCategory,
            modFilterKey,
            _onlyCraftableNow,
            _onlyOwnedNow,
            _hideDecorInCraftable,
            _selectedCustomDamageClassType,
            _sortMode);

        _mainGrid.ShowStorageHintsOnHover = true;
        _mainGrid.ShowOwnedStackCounts = _onlyOwnedNow;
        _bookmarksGrid.ShowStorageHintsOnHover = true;

        if (_dirtyFilter || !currentState.Equals(_lastAppliedFilter))
        {
            HashSet<int>? craftableSet = CraftableItemsProvider?.Invoke();
            SearchEngine.ExecuteSearch(in currentState, craftableSet, _filteredItems, InventoryScanner.OwnedItemIds);
            _lastAppliedFilter = currentState;
            _dirtyFilter = false;

            _mainGrid.BindItems(_filteredItems, craftableSet, PinManager.BookmarkSet, PinManager.PinnedSet, resetScroll: true);
            _bookmarksGrid.BindItems(PinManager.Bookmarks, craftableSet, PinManager.BookmarkSet, PinManager.PinnedSet);
            UpdateHighlightState();
            RefreshLocalizedLabels();
        }
        else
        {
            HashSet<int>? craftableSet = CraftableItemsProvider?.Invoke();
            _mainGrid.BindItems(_filteredItems, craftableSet, PinManager.BookmarkSet, PinManager.PinnedSet);
        }

        if (cfg.ShowBookmarksBar && PinManager.Bookmarks.Count > 0)
        {
            _bookmarksGrid.Update(deltaTime);
        }

        _mainGrid.Update(deltaTime);
        return _panel.Bounds.Contains(mouse);
    }

    private bool UpdateModDropdown(float deltaTime, Point mouse)
    {
        IReadOnlyList<ModSourceInfo> mods = RecipeIndex.AvailableMods;
        int totalRows = 1 + mods.Count;
        int rowH = 23;
        float contentH = totalRows * rowH;

        _modDropdownScroll.ViewportBounds = new Rectangle(
            _modDropdownRect.X + 3,
            _modDropdownRect.Y + 3,
            _modDropdownRect.Width - 6,
            _modDropdownRect.Height - 6);
        _modDropdownScroll.ContentHeight = contentH;
        _modDropdownScroll.ScrollStepPixels = rowH * 2f;
        _modDropdownScroll.Update(deltaTime);

        if (_modDropdownRect.Contains(mouse))
        {
            Rectangle vp = _modDropdownScroll.ViewportBounds;
            int rowAreaRight = vp.Right - (_modDropdownScroll.HasScrollbar ? 10 : 0);
            if (vp.Contains(mouse) && mouse.X < rowAreaRight && UIButtonHelper.JustLeftClicked)
            {
                UIButtonHelper.ConsumeLeftClick();
                int clickedRow = (int)MathF.Floor((mouse.Y - vp.Y + _modDropdownScroll.CurrentScroll) / rowH);
                if (clickedRow == 0)
                {
                    _selectedModIndex = -1;
                    _dirtyFilter = true;
                }
                else if (clickedRow - 1 >= 0 && clickedRow - 1 < mods.Count)
                {
                    _selectedModIndex = clickedRow - 1;
                    _dirtyFilter = true;
                }
                UISoundHelper.PlayClick();
                _modDropdownOpen = false;
            }
            return true;
        }

        if ((UIButtonHelper.JustLeftClicked || UIButtonHelper.JustRightClicked) && !_modSelectorChip.Bounds.Contains(mouse))
        {
            _modDropdownOpen = false;
        }

        return false;
    }

    public void Draw(SpriteBatch sb)
    {
        bool active = ShouldBeActive();
        if (!active && _panel.VisibilityProgress <= 0.01f)
            return;

        if (IsCollapsed)
        {
            _collapseButton.Draw(sb, 1f, 0.70f);
            return;
        }

        float alpha = _panel.VisibilityProgress;
        if (alpha <= 0.01f)
            return;

        ThemePalette theme = UITheme.Current;
        Rectangle b = _panel.Bounds;

        _panel.Draw(sb, IsFocusedWindow);

        // Subtle centered top drag pill (lights up gently on hover or drag)
        Point curMouse = new(Main.mouseX, Main.mouseY);
        bool overDragBar = new Rectangle(b.X, b.Y, b.Width, DragHandleHeight + 2).Contains(curMouse);
        int pillW = _draggingWindow ? 36 : 28;
        Rectangle dragPill = new(b.X + (b.Width - pillW) / 2, b.Y + 4, pillW, 3);
        Color dragCol = (_draggingWindow || overDragBar ? theme.AccentBlue : theme.SubtleBorder * 1.6f) * alpha;
        ProceduralTextures.DrawPill(sb, dragPill, dragCol, Color.Transparent);

        bool hasCustomTransform = PinManager.HasCustomSidebarPos || PinManager.HasCustomSidebarSize;
        if (hasCustomTransform)
            _resetDockButton.Draw(sb, alpha, 0.65f);

        _configButton.Draw(sb, alpha, 0.65f);
        _themeButton.Draw(sb, alpha, 0.65f);
        _collapseButton.Draw(sb, alpha, 0.66f);
        _searchBox.Draw(sb, alpha);

        // Thin 1px baseline under frameless category strip
        if (_categoryChips.Length > 0)
        {
            Rectangle catLine = new(b.X + 8, _categoryChips[0].Bounds.Bottom, b.Width - 16, 1);
            ProceduralTextures.DrawRect(sb, catLine, theme.SubtleBorder * (0.75f * alpha));
        }

        for (int i = 0; i < _categoryChips.Length; i++)
            _categoryChips[i].Draw(sb, alpha, 0.65f);

        if (_selectedPrimaryCategory == ItemCategoryFlags.Weapon)
        {
            for (int i = 0; i < _weaponSubChips.Count; i++)
                _weaponSubChips[i].Draw(sb, alpha, 0.60f);
        }

        _modSelectorChip.Draw(sb, alpha, 0.64f);
        _sortChip.Draw(sb, alpha, 0.64f);
        _ownedChip.Draw(sb, alpha, 0.64f);
        _craftableChip.Draw(sb, alpha, 0.64f);

        // Sleek compact Bookmarks strip (zero wasted title row!)
        if (ClientConfig.Instance.ShowBookmarksBar && PinManager.Bookmarks.Count > 0)
        {
            Rectangle bmBounds = _bookmarksGrid.Bounds;
            Rectangle goldAccent = new(b.X + 5, bmBounds.Y + 2, 2, Math.Max(8, bmBounds.Height - 4));
            ProceduralTextures.DrawRect(sb, goldAccent, theme.GoldHighlight * (0.85f * alpha));

            _bookmarksGrid.Draw(sb, alpha);

            Rectangle sep = new(b.X + 8, bmBounds.Bottom + 3, b.Width - 16, 1);
            ProceduralTextures.DrawRect(sb, sep, theme.SubtleBorder * alpha);
        }

        _mainGrid.Draw(sb, alpha);
        ProceduralTextures.DrawResizeGrip(sb, b, theme.TextMuted * (0.55f * alpha));

        if (_modDropdownOpen)
        {
            DrawModDropdown(sb, theme, alpha);
        }
    }

    private void DrawModDropdown(SpriteBatch sb, in ThemePalette theme, float alpha)
    {
        Color popBg = Color.Lerp(theme.HeaderBg, theme.RecessedBg, 0.4f);
        float solidAlpha = Math.Clamp(alpha + 0.12f, 0f, 0.98f);
        ProceduralTextures.DrawPanel(sb, _modDropdownRect, popBg * solidAlpha, theme.AccentBlue * (0.75f * alpha), withShadow: true);

        Rectangle vp = _modDropdownScroll.ViewportBounds;
        if (!ScissorClipHelper.BeginClip(sb, vp, out ScissorClipBackup clip))
            return;

        IReadOnlyList<ModSourceInfo> mods = RecipeIndex.AvailableMods;
        int rowH = 23;
        int rowW = vp.Width - (_modDropdownScroll.HasScrollbar ? 10 : 0);
        Point mouse = new(Main.mouseX, Main.mouseY);
        float scrollY = _modDropdownScroll.CurrentScroll;

        int totalItems = RecipeIndex.AllItems.Count;
        DrawDropdownRow(sb, vp, 0, Language.GetTextValue("Mods.CraftFlow.UI.Sidebar.ModFilterAll"), totalItems, _selectedModIndex < 0, rowW, rowH, scrollY, mouse, theme, alpha);

        for (int i = 0; i < mods.Count; i++)
        {
            ModSourceInfo m = mods[i];
            DrawDropdownRow(sb, vp, i + 1, "@" + m.DisplayName, m.ItemCount, _selectedModIndex == i, rowW, rowH, scrollY, mouse, theme, alpha);
        }

        ScissorClipHelper.EndClip(sb, in clip);
        _modDropdownScroll.DrawScrollbar(sb, alpha);
    }

    private static void DrawDropdownRow(
        SpriteBatch sb,
        Rectangle vp,
        int rowIndex,
        string label,
        int itemCount,
        bool isSelected,
        int rowW,
        int rowH,
        float scrollY,
        Point mouse,
        in ThemePalette theme,
        float alpha)
    {
        int y = (int)MathF.Round(vp.Y + rowIndex * rowH - scrollY);
        if (y + rowH < vp.Top || y > vp.Bottom)
            return;

        Rectangle r = new(vp.X, y, rowW, rowH - 1);
        bool hover = vp.Contains(mouse) && r.Contains(mouse);
        if (isSelected || hover)
        {
            Color fill = isSelected ? theme.SlotSelectedBg : theme.SlotHoverBg;
            Color rim = isSelected ? theme.AccentBlue * 0.75f : Color.Transparent;
            ProceduralTextures.DrawSlotBox(sb, r, fill * alpha, rim * alpha);
        }

        string countStr = ItemIconRenderer.FormatCompactCount(itemCount);
        float countW = UITextRenderer.MeasureWidth(countStr, 0.58f);
        UITextRenderer.DrawVCentered(sb, countStr, r.Right - countW - 5, r.Y, r.Height, theme.TextMuted * alpha, 0.58f);
        UITextRenderer.DrawVCentered(
            sb,
            label,
            r.X + 6,
            r.Y,
            r.Height,
            (isSelected ? theme.AccentBlue : theme.TextPrimary) * alpha,
            0.63f,
            Math.Max(44, r.Width - (int)countW - 14));
    }

    private void EnsureWeaponSubChipsBuilt()
    {
        IReadOnlyList<DiscoveredWeaponClass> modded = RecipeIndex.ModdedWeaponClasses;
        if (_builtModdedClassCount == modded.Count && _weaponSubChips.Count >= 4)
            return;

        _builtModdedClassCount = modded.Count;
        _weaponSubChips.Clear();
        _weaponSubTargets.Clear();

        ItemCategoryFlags[] vFlags = [ItemCategoryFlags.Melee, ItemCategoryFlags.Ranged, ItemCategoryFlags.Magic, ItemCategoryFlags.Summon];
        for (int i = 0; i < vFlags.Length; i++)
        {
            _weaponSubChips.Add(new FilterChip { UseBoxShape = true });
            _weaponSubTargets.Add((vFlags[i], -1));
        }

        for (int i = 0; i < modded.Count && i < 6; i++)
        {
            DiscoveredWeaponClass dc = modded[i];
            _weaponSubChips.Add(new FilterChip
            {
                UseBoxShape = true,
                Label = dc.DisplayName,
                IconItemId = dc.RepresentativeItemId,
                Tooltip = $"{dc.DisplayName} ({dc.WeaponCount})"
            });
            _weaponSubTargets.Add((ItemCategoryFlags.None, dc.DamageClassType));
        }

        _cachedCultureLegacyId = -1;
    }

    private void UpdateHighlightState()
    {
        _highlightMatchIds.Clear();
        bool hasQuery = !string.IsNullOrWhiteSpace(_searchBox.Text);
        IsInventoryHighlightActive = _searchBox.IsHighlightActive && hasQuery;
        if (!IsInventoryHighlightActive)
            return;

        for (int i = 0; i < _filteredItems.Count; i++)
        {
            _highlightMatchIds.Add(_filteredItems[i]);
        }
    }

    private void HandleGridItemAction(int itemId, GridItemClickAction action)
    {
        switch (action)
        {
            case GridItemClickAction.OpenRecipes:
                OnInspectItemRequested?.Invoke(itemId, false);
                break;
            case GridItemClickAction.OpenUses:
                OnInspectItemRequested?.Invoke(itemId, true);
                break;
            case GridItemClickAction.OpenTree:
                OnInspectItemTreeRequested?.Invoke(itemId);
                break;
            case GridItemClickAction.ToggleBookmark:
                PinManager.ToggleBookmark(itemId);
                break;
            case GridItemClickAction.TogglePinToHud:
                PinManager.TogglePin(itemId, 1);
                break;
        }
    }

    private void ComputeLayout(ClientConfig cfg)
    {
        int slotSize = Math.Clamp(cfg.SidebarSlotSize, 32, 52);
        int cellGap = 3;
        int stride = slotSize + cellGap;

        int rightMargin = Main.playerInventory
            ? 226
            : ((Main.mapEnabled && Main.mapStyle == 1) ? 260 : 16);
        int leftSafeMin = Main.playerInventory ? 580 : 16;

        int maxAvailableWidth = cfg.SidebarPosition == SidebarAnchor.Right
            ? Math.Max(212, Main.screenWidth - rightMargin - leftSafeMin)
            : Math.Max(212, Main.screenWidth - 36);

        int desiredCols = Math.Clamp(cfg.SidebarMaxColumns, 4, 14);
        int maxFitCols = Math.Max(4, (maxAvailableWidth - 22) / stride);
        int cols = Math.Min(desiredCols, maxFitCols);

        int defaultPanelW = Math.Max(220, cols * stride - cellGap + 24);
        int defaultTopY = cfg.SidebarPosition == SidebarAnchor.Right ? 96 : 24;
        int bottomMargin = 64;
        int defaultPanelH = Math.Clamp(Main.screenHeight - defaultTopY - bottomMargin, 280, 650);

        int defaultPanelX;
        if (cfg.SidebarPosition == SidebarAnchor.Right)
        {
            defaultPanelX = Math.Max(14, Main.screenWidth - rightMargin - defaultPanelW);
        }
        else
        {
            if (Main.playerInventory)
            {
                defaultTopY = Math.Min(Main.screenHeight - 290, 312);
                defaultPanelH = Math.Clamp(Main.screenHeight - defaultTopY - 36, 250, 600);
            }
            defaultPanelX = 18;
        }

        int panelW = PinManager.HasCustomSidebarSize
            ? Math.Clamp(PinManager.CustomSidebarSize.X, 210, Math.Max(220, Main.screenWidth - 20))
            : defaultPanelW;
        int panelH = PinManager.HasCustomSidebarSize
            ? Math.Clamp(PinManager.CustomSidebarSize.Y, 260, Math.Max(270, Main.screenHeight - 20))
            : defaultPanelH;

        if (IsCollapsed)
        {
            int pillW = 46;
            int pillH = 24;
            int pillX = PinManager.HasCustomSidebarPos
                ? Math.Clamp((int)PinManager.CustomSidebarPos.X, 8, Math.Max(8, Main.screenWidth - pillW - 8))
                : (cfg.SidebarPosition == SidebarAnchor.Right
                    ? Main.screenWidth - rightMargin - pillW
                    : 18);
            int pillY = PinManager.HasCustomSidebarPos
                ? Math.Clamp((int)PinManager.CustomSidebarPos.Y, 8, Math.Max(8, Main.screenHeight - pillH - 8))
                : defaultTopY;

            _collapseButton.Bounds = new Rectangle(Math.Max(8, pillX), pillY, pillW, pillH);
            return;
        }

        int panelX = PinManager.HasCustomSidebarPos
            ? Math.Clamp((int)PinManager.CustomSidebarPos.X, 8, Math.Max(8, Main.screenWidth - panelW - 8))
            : (PinManager.HasCustomSidebarSize && cfg.SidebarPosition == SidebarAnchor.Right
                ? Math.Max(14, Main.screenWidth - rightMargin - panelW)
                : defaultPanelX);

        int topY = PinManager.HasCustomSidebarPos
            ? Math.Clamp((int)PinManager.CustomSidebarPos.Y, 8, Math.Max(8, Main.screenHeight - panelH - 8))
            : defaultTopY;

        _panel.Bounds = new Rectangle(panelX, topY, panelW, panelH);

        int innerX = panelX + 8;
        int innerW = panelW - 16;
        int curY = topY + DragHandleHeight;

        // 1. Unified Top Row: [ 🔍 Search Box ... ] + frameless [⟲?] [⚙] [🎨] [▸]
        const int iconBtnW = 20;
        const int topRowH = 25;
        int rx = innerX + innerW;

        _collapseButton.Bounds = new Rectangle(rx - iconBtnW, curY + 1, iconBtnW, topRowH - 2);
        rx -= iconBtnW + 1;
        _themeButton.Bounds = new Rectangle(rx - iconBtnW, curY + 1, iconBtnW, topRowH - 2);
        rx -= iconBtnW + 1;
        _configButton.Bounds = new Rectangle(rx - iconBtnW, curY + 1, iconBtnW, topRowH - 2);
        rx -= iconBtnW + 1;

        if (PinManager.HasCustomSidebarPos || PinManager.HasCustomSidebarSize)
        {
            _resetDockButton.Bounds = new Rectangle(rx - iconBtnW, curY + 1, iconBtnW, topRowH - 2);
            rx -= iconBtnW + 3;
        }
        else
        {
            _resetDockButton.Bounds = Rectangle.Empty;
            rx -= 2;
        }

        _searchBox.Bounds = new Rectangle(innerX, curY, Math.Max(90, rx - innerX), topRowH);
        curY += topRowH + 4;

        // 2. Frameless Underline Category Strip
        LayoutEvenChipRow(_categoryChips, innerX, curY, innerW, height: 24, gap: 2);
        curY += 28;

        // Optional Weapon Subclass strip
        if (_selectedPrimaryCategory == ItemCategoryFlags.Weapon && _weaponSubChips.Count > 0)
        {
            curY = LayoutChunkedChipRows(_weaponSubChips, innerX, curY, innerW, maxPerRow: 4, height: 21, gap: 3);
            curY += 1;
        }

        // 3. Single Unified Smart Filter Row: [@Mod ▾] + [⇅ Sort] + [📦 Storage] + [⚒ Craftable]
        const int toggleW = 26;
        const int toggleH = 24;
        int rightTogglesTotal = toggleW * 3 + 3 * 3;
        int modW = Math.Max(80, innerW - rightTogglesTotal);

        _modSelectorChip.Bounds = new Rectangle(innerX, curY, modW, toggleH);
        _sortChip.Bounds = new Rectangle(_modSelectorChip.Bounds.Right + 3, curY, toggleW, toggleH);
        _ownedChip.Bounds = new Rectangle(_sortChip.Bounds.Right + 3, curY, toggleW, toggleH);
        _craftableChip.Bounds = new Rectangle(_ownedChip.Bounds.Right + 3, curY, toggleW, toggleH);
        curY += 28;

        if (_modDropdownOpen)
        {
            int ddRows = Math.Clamp(1 + RecipeIndex.AvailableMods.Count, 2, 9);
            int ddH = ddRows * 23 + 6;
            _modDropdownRect = new Rectangle(innerX, _modSelectorChip.Bounds.Bottom + 2, innerW, ddH);
        }
        else
        {
            _modDropdownRect = Rectangle.Empty;
        }

        // Optional Compact Bookmarks Strip (single crisp row by default, max 2 rows, zero bloated header!)
        _bookmarksGrid.CellSize = Math.Min(slotSize, 32);
        _bookmarksGrid.CellGap = 3;
        if (cfg.ShowBookmarksBar && PinManager.Bookmarks.Count > 0)
        {
            int bmCols = Math.Max(1, (innerW - 10 + 3) / (_bookmarksGrid.CellSize + 3));
            int bmRows = Math.Clamp((PinManager.Bookmarks.Count + bmCols - 1) / bmCols, 1, 2);
            int bmHeight = bmRows * (_bookmarksGrid.CellSize + 3) - 3;
            _bookmarksGrid.Bounds = new Rectangle(innerX, curY, innerW, bmHeight);
            curY += bmHeight + 7;
        }

        int gridH = Math.Max(64, (topY + panelH - 8) - curY);
        _mainGrid.CellSize = slotSize;
        _mainGrid.CellGap = cellGap;
        _mainGrid.Bounds = new Rectangle(innerX, curY, innerW, gridH);
    }

    private static void LayoutEvenChipRow(IReadOnlyList<FilterChip> chips, int startX, int y, int totalWidth, int height, int gap)
    {
        int n = chips.Count;
        if (n == 0)
            return;

        int avail = Math.Max(n * 16, totalWidth - gap * (n - 1));
        int baseW = avail / n;
        int remainder = avail % n;
        int x = startX;

        for (int i = 0; i < n; i++)
        {
            int w = baseW + (i < remainder ? 1 : 0);
            chips[i].Bounds = new Rectangle(x, y, w, height);
            x += w + gap;
        }
    }

    private static int LayoutChunkedChipRows(IReadOnlyList<FilterChip> chips, int startX, int startY, int totalWidth, int maxPerRow, int height, int gap)
    {
        int y = startY;
        int idx = 0;
        while (idx < chips.Count)
        {
            int count = Math.Min(maxPerRow, chips.Count - idx);
            int avail = Math.Max(count * 16, totalWidth - gap * (count - 1));
            int baseW = avail / count;
            int rem = avail % count;
            int x = startX;

            for (int k = 0; k < count; k++)
            {
                int w = baseW + (k < rem ? 1 : 0);
                chips[idx + k].Bounds = new Rectangle(x, y, w, height);
                x += w + gap;
            }

            idx += count;
            y += height + gap;
        }
        return y;
    }

    private void RefreshLocalizedLabels()
    {
        int curCulture = Language.ActiveCulture?.LegacyId ?? 0;
        if (curCulture != _cachedCultureLegacyId)
        {
            _cachedCultureLegacyId = curCulture;
            _cachedCountValue = -1;

            _searchBox.Placeholder = Language.GetTextValue("Mods.CraftFlow.UI.Sidebar.SearchPlaceholder");
            _searchBox.SyntaxHelpTooltip = Language.GetTextValue("Mods.CraftFlow.UI.Sidebar.SearchSyntaxHelp");

            _categoryChips[0].Label = string.Empty;
            _categoryChips[0].Glyph = UIGlyphKind.GridAll;
            _categoryChips[0].Tooltip = Language.GetTextValue("Mods.CraftFlow.UI.Filters.All");

            _categoryChips[1].Label = string.Empty;
            _categoryChips[1].IconItemId = ItemID.IronBroadsword;
            _categoryChips[1].Tooltip = Language.GetTextValue("Mods.CraftFlow.UI.Filters.Weapons");

            _categoryChips[2].Label = string.Empty;
            _categoryChips[2].IconItemId = ItemID.IronChainmail;
            _categoryChips[2].Tooltip = Language.GetTextValue("Mods.CraftFlow.UI.Filters.Armor");

            _categoryChips[3].Label = string.Empty;
            _categoryChips[3].IconItemId = ItemID.HermesBoots;
            _categoryChips[3].Tooltip = Language.GetTextValue("Mods.CraftFlow.UI.Filters.Accessories");

            _categoryChips[4].Label = string.Empty;
            _categoryChips[4].IconItemId = ItemID.HealingPotion;
            _categoryChips[4].Tooltip = Language.GetTextValue("Mods.CraftFlow.UI.Filters.Potions");

            _categoryChips[5].Label = string.Empty;
            _categoryChips[5].IconItemId = ItemID.WorkBench;
            _categoryChips[5].Tooltip = Language.GetTextValue("Mods.CraftFlow.UI.Filters.Placeables");

            _categoryChips[6].Label = string.Empty;
            _categoryChips[6].IconItemId = ItemID.IronBar;
            _categoryChips[6].Tooltip = Language.GetTextValue("Mods.CraftFlow.UI.Filters.Materials");

            if (_weaponSubChips.Count >= 4)
            {
                _weaponSubChips[0].Label = Language.GetTextValue("Mods.CraftFlow.UI.Filters.Melee");
                _weaponSubChips[1].Label = Language.GetTextValue("Mods.CraftFlow.UI.Filters.Ranged");
                _weaponSubChips[2].Label = Language.GetTextValue("Mods.CraftFlow.UI.Filters.Magic");
                _weaponSubChips[3].Label = Language.GetTextValue("Mods.CraftFlow.UI.Filters.Summon");
            }

            _ownedChip.Label = string.Empty;
            _ownedChip.Tooltip = Language.GetTextValue("Mods.CraftFlow.UI.Filters.InStorageTooltip");
        }

        _craftableChip.Label = string.Empty;
        _craftableChip.Tooltip = Language.GetTextValue("Mods.CraftFlow.UI.Filters.CraftableTooltip");

        string activeSortName = _sortMode switch
        {
            ItemSortMode.RarityDesc => Language.GetTextValue("Mods.CraftFlow.UI.Sort.Rarity"),
            ItemSortMode.DamageDesc => Language.GetTextValue("Mods.CraftFlow.UI.Sort.Damage"),
            ItemSortMode.DefenseDesc => Language.GetTextValue("Mods.CraftFlow.UI.Sort.Defense"),
            ItemSortMode.NameAsc => Language.GetTextValue("Mods.CraftFlow.UI.Sort.Name"),
            _ => Language.GetTextValue("Mods.CraftFlow.UI.Sort.Default")
        };
        _sortChip.Label = string.Empty;
        _sortChip.Tooltip = $"{activeSortName}  •  {Language.GetTextValue("Mods.CraftFlow.UI.Sort.Tooltip")}";

        if (_cachedCountValue != _filteredItems.Count)
        {
            _cachedCountValue = _filteredItems.Count;
            _cachedCountText = ItemIconRenderer.FormatCompactCount(_cachedCountValue);
        }

        IReadOnlyList<ModSourceInfo> mods = RecipeIndex.AvailableMods;
        string arrow = _modDropdownOpen ? " ▴" : " ▾";
        if (_selectedModIndex >= 0 && _selectedModIndex < mods.Count)
        {
            _modSelectorChip.Label = $"@{mods[_selectedModIndex].DisplayName} ({_cachedCountText}){arrow}";
        }
        else
        {
            _modSelectorChip.Label = $"{Language.GetTextValue("Mods.CraftFlow.UI.Sidebar.ModFilterAll")} ({_cachedCountText}){arrow}";
        }
        _modSelectorChip.Tooltip = Language.GetTextValue("Mods.CraftFlow.UI.Sidebar.ModDropdownTooltip");
    }
}
