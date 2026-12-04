#nullable enable
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using ReLogic.Content;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.Localization;
using CraftFlow.Common.Systems;
using CraftFlow.Core.Indexing;
using CraftFlow.Core.Integration;
using CraftFlow.Core.Tracking;
using CraftFlow.UI.Primitives;
using CraftFlow.UI.Theme;

namespace CraftFlow.UI.Views;

public enum InspectorTabKind : byte
{
    Recipes = 0,
    Uses = 1,
    Shimmer = 2,
    NpcDrops = 3,
    BagLoot = 4,
    Shops = 5
}

public enum NpcInspectorTabKind : byte
{
    Loot = 0,
    Shop = 1
}

public sealed class SourceListView
{
    private sealed class PreparedIngredient
    {
        public int BaseItemId;
        public int RequiredStack;
        public int[]? GroupItemIds;
        public string? GroupName;
    }

    private sealed class PreparedStation
    {
        public int TileId;
        public int RepresentativeItemId;
        public string DisplayName = string.Empty;
    }

    private sealed class PreparedRecipeCard
    {
        public int RecipeIndex;
        public int ResultItemId;
        public int ResultStack;
        public readonly List<PreparedIngredient> Ingredients = new(8);
        public readonly List<PreparedStation> Stations = new(3);
        public readonly List<Condition> Conditions = new(3);
    }

    private sealed class PreparedShimmerCard
    {
        public string RelationHeader = string.Empty;
        public int InputItemId;
        public int InputStack;
        public readonly List<(int itemId, int stack)> Outputs = new(6);
        public string ConditionText = string.Empty;
    }

    private sealed class PreparedDropCard
    {
        public bool IsNpc;
        public int NpcNetId;
        public int NpcType;
        public int ContainerItemId;
        public int DroppedItemId;
        public string SourceTitle = string.Empty;
        public string BiomeText = string.Empty;
        public string StackLabel = string.Empty;
        public string ChanceLabel = string.Empty;
        public string ConditionText = string.Empty;
    }

    private sealed class PreparedShopCard
    {
        public int NpcType;
        public int SoldItemId;
        public string Title = string.Empty;
        public int PriceCopper;
        public int SpecialCurrencyId;
        public string ConditionText = string.Empty;
    }

    public const int BaseCardHeight = 54;
    public const int CardGap = 5;

    public Rectangle Bounds { get; set; }
    public Func<int, int>? OwnedCountProvider { get; set; }
    public Action<int, bool>? OnNavigateItem { get; set; }
    public Action<int>? OnNavigateNpc { get; set; }
    public Action<int>? OnOpenTreeForRecipeResult { get; set; }

    public int TotalUnfilteredCardCount { get; private set; }

    private readonly SmoothScrollContainer _scroll = new();
    private readonly List<int> _usesRecipeScratch = new(128);
    private readonly List<int> _cardTops = new(128);
    private readonly List<int> _cardHeights = new(128);

    private readonly List<PreparedRecipeCard> _recipeCards = new(32);
    private readonly List<PreparedShimmerCard> _shimmerCards = new(16);
    private readonly List<PreparedDropCard> _dropCards = new(32);
    private readonly List<PreparedShopCard> _shopCards = new(16);

    private bool _isNpcInspectionMode;
    private NpcInspectorTabKind _activeNpcTab;
    private InspectorTabKind _activeTab;
    private int _currentItemId;
    private bool _layoutDirty = true;
    private int _cachedViewportW = -1;
    private int _cachedViewportH = -1;
    private int _cachedCardWidth = 420;
    private int _cachedTotalContentHeight;

    public void BindSourceData(int itemId, InspectorTabKind tab, string inlineFilter = "")
    {
        _isNpcInspectionMode = false;
        _currentItemId = itemId;
        _activeTab = tab;
        _layoutDirty = true;
        _scroll.ResetScroll();

        _recipeCards.Clear();
        _shimmerCards.Clear();
        _dropCards.Clear();
        _shopCards.Clear();

        string filterLower = string.IsNullOrWhiteSpace(inlineFilter)
            ? string.Empty
            : inlineFilter.Trim().ToLowerInvariant();

        switch (tab)
        {
            case InspectorTabKind.Recipes:
            {
                IReadOnlyList<int> list = RecipeIndex.GetRecipesForResult(itemId);
                TotalUnfilteredCardCount = list.Count;
                BuildRecipeCards(list, filterLower);
                break;
            }

            case InspectorTabKind.Uses:
            {
                RecipeIndex.FillRecipesUsingIngredient(itemId, _usesRecipeScratch);
                TotalUnfilteredCardCount = _usesRecipeScratch.Count;
                BuildRecipeCards(_usesRecipeScratch, filterLower);
                break;
            }

            case InspectorTabKind.Shimmer:
            {
                IReadOnlyList<ShimmerEntry> list = ShimmerIndex.GetEntriesForItem(itemId);
                TotalUnfilteredCardCount = list.Count;
                BuildShimmerCards(list, filterLower);
                break;
            }

            case InspectorTabKind.NpcDrops:
            {
                IReadOnlyList<NpcDropRecord> list = DropIndex.GetNpcDropsForItem(itemId);
                TotalUnfilteredCardCount = list.Count;
                BuildNpcDropCards(list, filterLower, inspectingNpcOwnLoot: false);
                break;
            }

            case InspectorTabKind.BagLoot:
            {
                IReadOnlyList<ItemLootRecord> list = DropIndex.GetContainerLootForItem(itemId);
                TotalUnfilteredCardCount = list.Count;
                BuildBagLootCards(list, filterLower);
                break;
            }

            case InspectorTabKind.Shops:
            {
                IReadOnlyList<ShopListingRecord> list = ShopIndex.GetShopsForItem(itemId);
                TotalUnfilteredCardCount = list.Count;
                BuildShopCards(list, filterLower, inspectingNpcCatalog: false);
                break;
            }
        }
    }

    public void BindNpcData(int npcNetId, NpcInspectorTabKind npcTab, string inlineFilter = "")
    {
        _isNpcInspectionMode = true;
        _activeNpcTab = npcTab;
        _currentItemId = ItemID.None;
        _layoutDirty = true;
        _scroll.ResetScroll();

        _recipeCards.Clear();
        _shimmerCards.Clear();
        _dropCards.Clear();
        _shopCards.Clear();

        string filterLower = string.IsNullOrWhiteSpace(inlineFilter)
            ? string.Empty
            : inlineFilter.Trim().ToLowerInvariant();

        if (npcTab == NpcInspectorTabKind.Loot)
        {
            IReadOnlyList<NpcDropRecord> loot = DropIndex.GetDropsFromNpc(npcNetId);
            TotalUnfilteredCardCount = loot.Count;
            BuildNpcDropCards(loot, filterLower, inspectingNpcOwnLoot: true);
        }
        else
        {
            int npcType = ContentSamples.NpcsByNetId.TryGetValue(npcNetId, out NPC? s) && s != null ? s.type : npcNetId;
            IReadOnlyList<ShopListingRecord> catalog = ShopIndex.GetCatalogForNpc(npcType);
            TotalUnfilteredCardCount = catalog.Count;
            BuildShopCards(catalog, filterLower, inspectingNpcCatalog: true);
        }
    }

    public int ActiveCardCount
    {
        get
        {
            if (_isNpcInspectionMode)
                return _activeNpcTab == NpcInspectorTabKind.Loot ? _dropCards.Count : _shopCards.Count;

            return _activeTab switch
            {
                InspectorTabKind.Recipes or InspectorTabKind.Uses => _recipeCards.Count,
                InspectorTabKind.Shimmer => _shimmerCards.Count,
                InspectorTabKind.NpcDrops or InspectorTabKind.BagLoot => _dropCards.Count,
                InspectorTabKind.Shops => _shopCards.Count,
                _ => 0
            };
        }
    }

    public int MeasureEstimatedTotalHeight(int estCardWidth)
    {
        int count = ActiveCardCount;
        if (count == 0)
        {
            int fallback = Math.Max(1, TotalUnfilteredCardCount);
            return fallback * (BaseCardHeight + CardGap) - CardGap;
        }

        int safeW = Math.Max(220, estCardWidth);
        int sum = 0;
        for (int i = 0; i < count; i++)
        {
            if (i > 0)
                sum += CardGap;
            sum += MeasureSingleCardHeight(i, safeW);
        }
        return sum;
    }

    private void EnsureLayoutMetrics()
    {
        int vpW = Bounds.Width;
        int vpH = Bounds.Height;
        if (vpW <= 0 || vpH <= 0)
            return;

        if (!_layoutDirty && vpW == _cachedViewportW && vpH == _cachedViewportH)
            return;

        _cachedViewportW = vpW;
        _cachedViewportH = vpH;
        _layoutDirty = false;

        int count = ActiveCardCount;
        _cardTops.Clear();
        _cardHeights.Clear();
        if (count == 0)
        {
            _cachedCardWidth = Math.Max(180, vpW - 2);
            _cachedTotalContentHeight = 0;
            return;
        }

        int noScrollW = Math.Max(180, vpW - 2);
        int totalNoScroll = BuildOffsetsForWidth(count, noScrollW);
        if (totalNoScroll > vpH + 1)
        {
            int withScrollW = Math.Max(180, vpW - 10);
            _cachedCardWidth = withScrollW;
            _cachedTotalContentHeight = BuildOffsetsForWidth(count, withScrollW);
        }
        else
        {
            _cachedCardWidth = noScrollW;
            _cachedTotalContentHeight = totalNoScroll;
        }
    }

    private int BuildOffsetsForWidth(int count, int cardW)
    {
        _cardTops.Clear();
        _cardHeights.Clear();
        int curTop = 0;
        for (int i = 0; i < count; i++)
        {
            int h = MeasureSingleCardHeight(i, cardW);
            _cardTops.Add(curTop);
            _cardHeights.Add(h);
            curTop += h + CardGap;
        }
        return Math.Max(0, curTop - CardGap);
    }

    private int MeasureSingleCardHeight(int index, int cardW)
    {
        if (_isNpcInspectionMode)
            return BaseCardHeight;

        return _activeTab switch
        {
            InspectorTabKind.Recipes => ComputeRecipeCardHeight(_recipeCards[index], cardW, showResultLabel: false),
            InspectorTabKind.Uses => ComputeRecipeCardHeight(_recipeCards[index], cardW, showResultLabel: true),
            InspectorTabKind.Shimmer => ComputeShimmerCardHeight(_shimmerCards[index], cardW),
            _ => BaseCardHeight
        };
    }

    private static void GetRecipeGridGeometry(
        PreparedRecipeCard card,
        int cardWidth,
        bool showResultLabel,
        out int stationColOffset,
        out int ingStartOffset,
        out int ingDim,
        out int ingCols,
        out int ingRows)
    {
        int resultDim = showResultLabel ? 32 : 34;
        ingDim = showResultLabel ? 30 : 34;
        const int ingGap = 4;

        int stationColWidth = Math.Clamp(cardWidth / 3 - 12, 114, 146);
        stationColOffset = cardWidth - stationColWidth;

        int arrowStartOffset = 8 + resultDim + 6;
        ingStartOffset = arrowStartOffset + 19;

        int maxIngRightOffset = stationColOffset - 8;
        int availIngW = Math.Max(ingDim, maxIngRightOffset - ingStartOffset);
        ingCols = Math.Max(1, (availIngW + ingGap) / (ingDim + ingGap));
        ingRows = Math.Max(1, (card.Ingredients.Count + ingCols - 1) / ingCols);
    }

    private static int ComputeRecipeCardHeight(PreparedRecipeCard card, int cardWidth, bool showResultLabel)
    {
        GetRecipeGridGeometry(card, cardWidth, showResultLabel, out _, out _, out int ingDim, out _, out int ingRows);
        const int ingGap = 4;

        int topPad = showResultLabel ? 5 : 10;
        int bottomPad = showResultLabel ? 20 : 10;
        int ingAreaH = topPad + ingRows * ingDim + (ingRows - 1) * ingGap + bottomPad;

        int nonEmptyConds = 0;
        for (int c = 0; c < card.Conditions.Count; c++)
        {
            if (!string.IsNullOrEmpty(card.Conditions[c].Description?.Value))
                nonEmptyConds++;
        }

        int rightStackH = card.Stations.Count * 19 + nonEmptyConds * 17;
        int rightAreaH = rightStackH > 0 ? (10 + rightStackH) : BaseCardHeight;

        return Math.Max(BaseCardHeight, Math.Max(ingAreaH, rightAreaH));
    }

    private static void GetShimmerGridGeometry(
        PreparedShimmerCard card,
        int cardWidth,
        out int outStartOffset,
        out int outCols,
        out int outRows)
    {
        const int outDim = 32;
        const int outGap = 4;
        outStartOffset = 9 + 32 + 29;
        int condReserve = string.IsNullOrEmpty(card.ConditionText) ? 8 : 132;
        int availOutW = Math.Max(outDim, cardWidth - outStartOffset - condReserve);
        outCols = Math.Max(1, (availOutW + outGap) / (outDim + outGap));
        outRows = Math.Max(1, (card.Outputs.Count + outCols - 1) / outCols);
    }

    private static int ComputeShimmerCardHeight(PreparedShimmerCard card, int cardWidth)
    {
        GetShimmerGridGeometry(card, cardWidth, out _, out _, out int outRows);
        const int outDim = 32;
        const int outGap = 4;
        return Math.Max(BaseCardHeight, 18 + outRows * outDim + (outRows - 1) * outGap + 6);
    }

    public void Update(float deltaTime)
    {
        EnsureLayoutMetrics();
        _scroll.ViewportBounds = Bounds;
        _scroll.ContentHeight = _cachedTotalContentHeight;
        _scroll.ScrollStepPixels = (BaseCardHeight + CardGap) * 1.3f;
        _scroll.Update(deltaTime);
    }

    public void Draw(SpriteBatch sb, float opacity = 1f)
    {
        if (Bounds.Width <= 0 || Bounds.Height <= 0 || opacity <= 0.01f)
            return;

        ThemePalette theme = UITheme.Current;
        int count = ActiveCardCount;

        if (count == 0)
        {
            string msg = Language.GetTextValue("Mods.CraftFlow.UI.Inspector.NoSourcesFound");
            UITextRenderer.DrawCentered(sb, msg, Bounds, theme.TextMuted * opacity, 0.72f);
            return;
        }

        EnsureLayoutMetrics();
        if (_cardTops.Count != count)
            return;

        if (!ScissorClipHelper.BeginClip(sb, Bounds, out ScissorClipBackup clip))
            return;

        float scrollY = _scroll.CurrentScroll;
        float viewBottom = scrollY + Bounds.Height;

        // Binary search first visible card (O(log N) for variable-height virtualized cards)
        int lo = 0;
        int hi = count - 1;
        int first = 0;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            if (_cardTops[mid] + _cardHeights[mid] < scrollY)
            {
                lo = mid + 1;
            }
            else
            {
                first = mid;
                hi = mid - 1;
            }
        }

        int cardW = _cachedCardWidth;
        Point mouse = new(Main.mouseX, Main.mouseY);
        bool mouseInsideViewport = Bounds.Contains(mouse);

        for (int i = first; i < count; i++)
        {
            int relTop = _cardTops[i];
            if (relTop > viewBottom)
                break;

            int y = (int)MathF.Round(Bounds.Y + relTop - scrollY);
            Rectangle cardRect = new(Bounds.X, y, cardW, _cardHeights[i]);

            if (_isNpcInspectionMode)
            {
                if (_activeNpcTab == NpcInspectorTabKind.Loot)
                    DrawDropCard(sb, _dropCards[i], cardRect, mouse, mouseInsideViewport, theme, opacity);
                else
                    DrawShopCard(sb, _shopCards[i], cardRect, mouse, mouseInsideViewport, theme, opacity);
                continue;
            }

            switch (_activeTab)
            {
                case InspectorTabKind.Recipes:
                case InspectorTabKind.Uses:
                    DrawRecipeCard(sb, _recipeCards[i], cardRect, mouse, mouseInsideViewport, theme, opacity);
                    break;

                case InspectorTabKind.Shimmer:
                    DrawShimmerCard(sb, _shimmerCards[i], cardRect, mouse, mouseInsideViewport, theme, opacity);
                    break;

                case InspectorTabKind.NpcDrops:
                case InspectorTabKind.BagLoot:
                    DrawDropCard(sb, _dropCards[i], cardRect, mouse, mouseInsideViewport, theme, opacity);
                    break;

                case InspectorTabKind.Shops:
                    DrawShopCard(sb, _shopCards[i], cardRect, mouse, mouseInsideViewport, theme, opacity);
                    break;
            }
        }

        ScissorClipHelper.EndClip(sb, in clip);
        _scroll.DrawScrollbar(sb, opacity);
    }

    private void DrawRecipeCard(
        SpriteBatch sb,
        PreparedRecipeCard card,
        Rectangle rect,
        Point mouse,
        bool allowHover,
        in ThemePalette theme,
        float opacity)
    {
        bool vanillaReady = InventoryScanner.IsVanillaDirectlyCraftableNow(card.ResultItemId, out _);
        Color cardFill = vanillaReady
            ? Color.Lerp(theme.ElevatedBg * 0.72f, theme.AccentGreen * 0.14f, 0.35f)
            : theme.ElevatedBg * 0.68f;
        Color cardRim = vanillaReady ? theme.AccentGreen * 0.42f : theme.SubtleBorder * 0.70f;
        ProceduralTextures.DrawSlotBox(sb, rect, cardFill * opacity, cardRim * opacity);

        bool showResultLabel = _activeTab == InspectorTabKind.Uses;
        int slotTopOffset = showResultLabel ? 5 : 10;
        int resultDim = showResultLabel ? 32 : 34;
        const int ingGap = 4;

        GetRecipeGridGeometry(
            card,
            rect.Width,
            showResultLabel,
            out int stationColOffset,
            out int ingStartOffset,
            out int ingDim,
            out int ingCols,
            out _);

        Rectangle resultRect = new(rect.X + 8, rect.Y + slotTopOffset, resultDim, resultDim);
        bool hoverResult = allowHover && resultRect.Contains(mouse);
        if (hoverResult)
        {
            Color rGlow = ItemIconRenderer.GetItemRarityColor(card.ResultItemId);
            ProceduralTextures.DrawRadialGlow(sb, resultRect, rGlow * (0.28f * opacity));
        }
        ProceduralTextures.DrawSlotBox(
            sb,
            resultRect,
            (hoverResult ? theme.SlotHoverBg : theme.SlotBg * 0.75f) * opacity,
            (hoverResult ? theme.SlotHoverBorder : (vanillaReady ? theme.AccentGreen * 0.65f : theme.AccentBlue * 0.45f)) * opacity);
        ItemIconRenderer.DrawItemInSlot(sb, card.ResultItemId, resultRect, card.ResultStack, opacity, hoverResult ? 1.1f : 1.04f);

        if (hoverResult)
        {
            HandleItemSlotInteraction(card.ResultItemId);
        }

        int arrowStartX = resultRect.Right + 6;
        float arrowY = resultRect.Y + resultRect.Height * 0.5f;
        ProceduralTextures.DrawHorizontalArrow(
            sb,
            new Vector2(arrowStartX, arrowY),
            new Vector2(arrowStartX + 13f, arrowY),
            theme.TextMuted * opacity,
            pointLeft: true);

        int stationColLeft = rect.X + stationColOffset;
        Rectangle vSep = new(stationColLeft - 6, rect.Y + 7, 1, rect.Height - 14);
        ProceduralTextures.DrawRect(sb, vSep, theme.SubtleBorder * (0.85f * opacity));

        int ingBaseX = rect.X + ingStartOffset;
        int ingBaseY = rect.Y + slotTopOffset + (resultDim - ingDim) / 2;
        int cycleTick = (int)(Main.GlobalTimeWrappedHourly / 1.2f);

        // Multi-row wrapped ingredient grid — renders 100% of ingredients (Zenith, Fargo's, Calamity, etc.)!
        for (int i = 0; i < card.Ingredients.Count; i++)
        {
            int row = i / ingCols;
            int col = i % ingCols;
            int ingX = ingBaseX + col * (ingDim + ingGap);
            int ingY = ingBaseY + row * (ingDim + ingGap);

            PreparedIngredient ing = card.Ingredients[i];
            int displayItemId = ing.BaseItemId;
            if (ing.GroupItemIds is { Length: > 0 })
            {
                displayItemId = ing.GroupItemIds[Math.Abs(cycleTick) % ing.GroupItemIds.Length];
            }

            int owned = CountOwnedForIngredient(ing);
            Rectangle ingRect = new(ingX, ingY, ingDim, ingDim);
            bool hoverIng = allowHover && ingRect.Contains(mouse);
            Color borderColor = hoverIng ? theme.SlotHoverBorder : theme.SubtleBorder * 0.60f;

            ProceduralTextures.DrawSlotBox(
                sb,
                ingRect,
                (hoverIng ? theme.SlotHoverBg : theme.SlotBg * 0.70f) * opacity,
                borderColor * opacity);

            if (owned > 0)
            {
                Color stockCol = owned >= ing.RequiredStack ? theme.AccentGreen : theme.WarningAmber;
                float fillRatio = Math.Clamp((float)owned / Math.Max(1, ing.RequiredStack), 0.25f, 1f);
                int barW = Math.Max(6, (int)((ingRect.Width - 6) * fillRatio));
                ProceduralTextures.DrawRect(sb, new Rectangle(ingRect.X + 3, ingRect.Bottom - 3, barW, 2), stockCol * opacity);
            }

            ItemIconRenderer.DrawItemInSlot(sb, displayItemId, ingRect, ing.RequiredStack, opacity, hoverIng ? 1.1f : 1.04f);

            if (ing.GroupItemIds != null)
            {
                ItemIconRenderer.DrawTopLeftBadge(sb, ingRect, "*", theme.GoldHighlight * opacity, theme.HeaderBg * opacity, 0.48f);
            }

            if (hoverIng)
            {
                Rectangle pingCorner = new(ingRect.Right - 13, ingRect.Y + 1, 12, 12);
                if (owned > 0)
                {
                    bool overPing = pingCorner.Contains(mouse);
                    ProceduralTextures.DrawGlyph(sb, UIGlyphKind.RadarPing, pingCorner, (overPing ? theme.GoldHighlight : theme.AccentBlue) * opacity);
                    if (overPing && UIButtonHelper.JustLeftClicked)
                    {
                        UIButtonHelper.ConsumeLeftClick();
                        WorldChestBeaconSystem.PingItemChests(ing.BaseItemId, ing.GroupItemIds);
                    }
                }

                string? extra = ing.GroupName;
                if (owned > 0)
                {
                    string loc = InventoryScanner.BuildCompactLocationSummary(ing.BaseItemId, ing.GroupItemIds);
                    if (!string.IsNullOrEmpty(loc))
                        extra = string.IsNullOrEmpty(extra) ? loc : $"{extra}  •  {loc}";
                }
                HandleItemSlotInteraction(displayItemId, extra, ing.GroupItemIds);
            }
        }

        // Quick-Craft Focus badge placed cleanly on the right of the Station column so ingredient slots never lose horizontal width!
        int rightTextReserve = 6;
        if (vanillaReady)
        {
            Rectangle craftBtn = new(rect.Right - 23, rect.Y + (rect.Height - 18) / 2, 18, 18);
            bool hoverCraft = allowHover && craftBtn.Contains(mouse);
            ProceduralTextures.DrawSlotBox(
                sb,
                craftBtn,
                (hoverCraft ? theme.SlotHoverBg : theme.RecessedBg) * opacity,
                theme.AccentGreen * (hoverCraft ? 1f : 0.7f) * opacity);
            ItemIconRenderer.DrawItemInSlot(sb, ItemID.IronAnvil, craftBtn, 1, opacity, 1.35f);
            rightTextReserve = 26;

            if (hoverCraft)
            {
                HoverCaptureSystem.RequestSimpleTooltip(Language.GetTextValue("Mods.CraftFlow.UI.HUD.FocusVanillaCraftHint"));
                if (UIButtonHelper.JustLeftClicked)
                {
                    UIButtonHelper.ConsumeLeftClick();
                    if (InventoryScanner.TryFocusVanillaRecipe(card.ResultItemId))
                        UISoundHelper.PlayPin();
                }
            }
        }

        int nonEmptyCondCount = 0;
        for (int c = 0; c < card.Conditions.Count; c++)
        {
            if (!string.IsNullOrEmpty(card.Conditions[c].Description?.Value))
                nonEmptyCondCount++;
        }

        int totalRightRows = card.Stations.Count + nonEmptyCondCount;
        if (totalRightRows == 0)
        {
            string byHand = Language.GetTextValue("Mods.CraftFlow.UI.Inspector.ByHand");
            UITextRenderer.DrawVCentered(
                sb,
                byHand,
                stationColLeft,
                rect.Y,
                rect.Height,
                theme.TextMuted * opacity,
                0.61f,
                Math.Max(30, rect.Right - stationColLeft - rightTextReserve));
        }
        else
        {
            int totalStackH = card.Stations.Count * 19 + nonEmptyCondCount * 17;
            int stationY = rect.Y + Math.Max(4, (rect.Height - totalStackH) / 2);

            for (int s = 0; s < card.Stations.Count; s++)
            {
                PreparedStation st = card.Stations[s];
                bool nearby = InventoryScanner.IsStationTileAvailable(st.TileId);
                Color stColor = (nearby ? theme.AccentGreen : theme.TextSecondary) * opacity;

                int textX = stationColLeft;
                if (st.RepresentativeItemId > ItemID.None)
                {
                    Rectangle iconBox = new(stationColLeft, stationY, 18, 18);
                    ItemIconRenderer.DrawItemInSlot(sb, st.RepresentativeItemId, iconBox, 1, opacity, 1.25f);
                    if (allowHover && iconBox.Contains(mouse))
                        HandleItemSlotInteraction(st.RepresentativeItemId);
                    textX += 20;
                }

                UITextRenderer.DrawVCentered(
                    sb,
                    st.DisplayName,
                    textX,
                    stationY,
                    18,
                    stColor,
                    0.61f,
                    Math.Max(28, rect.Right - textX - rightTextReserve));

                stationY += 19;
            }

            for (int c = 0; c < card.Conditions.Count; c++)
            {
                Condition cond = card.Conditions[c];
                bool met = false;
                try { met = cond.IsMet(); } catch { }

                string desc = cond.Description?.Value ?? string.Empty;
                if (!string.IsNullOrEmpty(desc))
                {
                    Color cCol = (met ? theme.AccentGreen : theme.WarningAmber) * opacity;
                    UITextRenderer.DrawVCentered(
                        sb,
                        desc,
                        stationColLeft,
                        stationY,
                        16,
                        cCol,
                        0.59f,
                        Math.Max(28, rect.Right - stationColLeft - rightTextReserve));
                    stationY += 17;
                }
            }
        }

        if (showResultLabel)
        {
            string resultName = Lang.GetItemNameValue(card.ResultItemId);
            UITextRenderer.DrawVCentered(
                sb,
                resultName,
                rect.X + 8,
                rect.Bottom - 17,
                15,
                ItemIconRenderer.GetItemRarityColor(card.ResultItemId) * opacity,
                0.58f,
                Math.Max(70, stationColLeft - rect.X - 18));
        }
    }

    private void DrawShimmerCard(
        SpriteBatch sb,
        PreparedShimmerCard card,
        Rectangle rect,
        Point mouse,
        bool allowHover,
        in ThemePalette theme,
        float opacity)
    {
        ProceduralTextures.DrawSlotBox(sb, rect, theme.ElevatedBg * opacity, (theme.ShimmerPurple * 0.42f) * opacity);

        UITextRenderer.DrawVCentered(sb, card.RelationHeader, rect.X + 9, rect.Y + 2, 15, theme.ShimmerPurple * opacity, 0.59f);

        Rectangle inRect = new(rect.X + 9, rect.Y + 18, 32, 32);
        bool hoverIn = allowHover && inRect.Contains(mouse);
        ProceduralTextures.DrawSlotBox(sb, inRect, (hoverIn ? theme.SlotHoverBg : theme.SlotBg) * opacity, theme.SubtleBorder * opacity);
        ItemIconRenderer.DrawItemInSlot(sb, card.InputItemId, inRect, card.InputStack, opacity, hoverIn ? 1.1f : 1.04f);
        if (hoverIn)
            HandleItemSlotInteraction(card.InputItemId);

        float arrowY = inRect.Y + inRect.Height * 0.5f;
        ProceduralTextures.DrawHorizontalArrow(
            sb,
            new Vector2(inRect.Right + 7f, arrowY),
            new Vector2(inRect.Right + 22f, arrowY),
            theme.ShimmerPurple * opacity,
            pointLeft: false);

        GetShimmerGridGeometry(card, rect.Width, out int outStartOffset, out int outCols, out _);
        const int outDim = 32;
        const int outGap = 4;

        for (int i = 0; i < card.Outputs.Count; i++)
        {
            int row = i / outCols;
            int col = i % outCols;
            int outX = rect.X + outStartOffset + col * (outDim + outGap);
            int outY = rect.Y + 18 + row * (outDim + outGap);

            (int outId, int outStack) = card.Outputs[i];
            Rectangle outRect = new(outX, outY, outDim, outDim);
            bool hoverOut = allowHover && outRect.Contains(mouse);
            ProceduralTextures.DrawSlotBox(sb, outRect, (hoverOut ? theme.SlotHoverBg : theme.SlotBg) * opacity, theme.SubtleBorder * opacity);
            ItemIconRenderer.DrawItemInSlot(sb, outId, outRect, outStack, opacity, hoverOut ? 1.1f : 1.04f);
            if (hoverOut)
                HandleItemSlotInteraction(outId);
        }

        if (!string.IsNullOrEmpty(card.ConditionText))
        {
            int condX = rect.Right - 126;
            UITextRenderer.DrawVCentered(
                sb,
                card.ConditionText,
                condX,
                rect.Y + 18,
                rect.Height - 22,
                theme.WarningAmber * opacity,
                0.60f,
                rect.Right - condX - 8);
        }
    }

    private void DrawDropCard(
        SpriteBatch sb,
        PreparedDropCard card,
        Rectangle rect,
        Point mouse,
        bool allowHover,
        in ThemePalette theme,
        float opacity)
    {
        bool hoverCard = allowHover && rect.Contains(mouse);
        ProceduralTextures.DrawSlotBox(
            sb,
            rect,
            (hoverCard && card.IsNpc && !_isNpcInspectionMode ? Color.Lerp(theme.ElevatedBg, theme.SlotHoverBg, 0.45f) : theme.ElevatedBg) * opacity,
            (hoverCard && card.IsNpc && !_isNpcInspectionMode ? theme.SlotHoverBorder * 0.7f : theme.SubtleBorder) * opacity);

        Rectangle iconBox = new(rect.X + 9, rect.Y + 9, 36, 36);
        bool hoverIcon = allowHover && iconBox.Contains(mouse);
        ProceduralTextures.DrawSlotBox(
            sb,
            iconBox,
            (hoverIcon ? theme.SlotHoverBg : theme.SlotBg) * opacity,
            (hoverIcon ? theme.SlotHoverBorder : theme.SubtleBorder) * opacity);

        if (_isNpcInspectionMode && card.DroppedItemId > ItemID.None)
        {
            ItemIconRenderer.DrawItemInSlot(sb, card.DroppedItemId, iconBox, 1, opacity, hoverIcon ? 1.1f : 1.04f);
            if (hoverIcon || hoverCard)
                HandleItemSlotInteraction(card.DroppedItemId);
        }
        else if (card.IsNpc)
        {
            DrawNpcPortrait(sb, card.NpcType, iconBox, opacity);
            if (hoverCard)
            {
                HoverCaptureSystem.RequestSimpleTooltip(Language.GetTextValue("Mods.CraftFlow.UI.Inspector.ClickNpcHint", card.SourceTitle));
                if (UIButtonHelper.JustLeftClicked)
                {
                    UIButtonHelper.ConsumeLeftClick();
                    UISoundHelper.PlayOpen();
                    OnNavigateNpc?.Invoke(card.NpcNetId);
                }
            }
        }
        else if (card.ContainerItemId > ItemID.None)
        {
            ItemIconRenderer.DrawItemInSlot(sb, card.ContainerItemId, iconBox, 1, opacity, hoverIcon ? 1.1f : 1.04f);
            if (hoverIcon)
                HandleItemSlotInteraction(card.ContainerItemId);
        }

        string subtitle = BuildDropSubtitle(card);
        Color titleCol = (_isNpcInspectionMode && card.DroppedItemId > ItemID.None)
            ? ItemIconRenderer.GetItemRarityColor(card.DroppedItemId)
            : theme.TextPrimary;

        if (!string.IsNullOrEmpty(subtitle))
        {
            UITextRenderer.DrawVCentered(sb, card.SourceTitle, iconBox.Right + 9, rect.Y + 8, 19, titleCol * opacity, 0.72f, Math.Max(100, rect.Width - 155));
            UITextRenderer.DrawVCentered(
                sb,
                subtitle,
                iconBox.Right + 9,
                rect.Y + 28,
                17,
                theme.TextSecondary * opacity,
                0.59f,
                Math.Max(100, rect.Width - 160));
        }
        else
        {
            UITextRenderer.DrawVCentered(sb, card.SourceTitle, iconBox.Right + 9, rect.Y, rect.Height, titleCol * opacity, 0.74f, Math.Max(100, rect.Width - 155));
        }

        float chanceW = UITextRenderer.MeasureWidth(card.ChanceLabel, 0.74f);
        if (!string.IsNullOrEmpty(card.StackLabel))
        {
            UITextRenderer.DrawVCentered(sb, card.ChanceLabel, rect.Right - chanceW - 10, rect.Y + 8, 19, theme.AccentGreen * opacity, 0.74f);
            float stackW = UITextRenderer.MeasureWidth(card.StackLabel, 0.64f);
            UITextRenderer.DrawVCentered(sb, card.StackLabel, rect.Right - stackW - 10, rect.Y + 28, 17, theme.TextSecondary * opacity, 0.64f);
        }
        else
        {
            UITextRenderer.DrawVCentered(sb, card.ChanceLabel, rect.Right - chanceW - 10, rect.Y, rect.Height, theme.AccentGreen * opacity, 0.76f);
        }
    }

    private string BuildDropSubtitle(PreparedDropCard card)
    {
        if (_isNpcInspectionMode)
            return card.ConditionText;

        int kills = card.IsNpc ? DropIndex.GetNpcKillCount(card.NpcNetId) : 0;
        string killsPart = kills > 0 ? Language.GetTextValue("Mods.CraftFlow.UI.Inspector.KillsCount", kills) : string.Empty;

        if (!string.IsNullOrEmpty(card.BiomeText) && !string.IsNullOrEmpty(killsPart) && !string.IsNullOrEmpty(card.ConditionText))
            return $"{card.BiomeText} • {killsPart} • {card.ConditionText}";
        if (!string.IsNullOrEmpty(card.BiomeText) && !string.IsNullOrEmpty(killsPart))
            return $"{card.BiomeText} • {killsPart}";
        if (!string.IsNullOrEmpty(card.BiomeText) && !string.IsNullOrEmpty(card.ConditionText))
            return $"{card.BiomeText} • {card.ConditionText}";
        if (!string.IsNullOrEmpty(killsPart) && !string.IsNullOrEmpty(card.ConditionText))
            return $"{killsPart} • {card.ConditionText}";
        if (!string.IsNullOrEmpty(card.BiomeText))
            return card.BiomeText;
        if (!string.IsNullOrEmpty(killsPart))
            return killsPart;
        return card.ConditionText;
    }

    private void DrawShopCard(
        SpriteBatch sb,
        PreparedShopCard card,
        Rectangle rect,
        Point mouse,
        bool allowHover,
        in ThemePalette theme,
        float opacity)
    {
        bool hoverCard = allowHover && rect.Contains(mouse);
        ProceduralTextures.DrawSlotBox(
            sb,
            rect,
            (hoverCard && !_isNpcInspectionMode ? Color.Lerp(theme.ElevatedBg, theme.SlotHoverBg, 0.45f) : theme.ElevatedBg) * opacity,
            (hoverCard && !_isNpcInspectionMode ? theme.SlotHoverBorder * 0.7f : theme.SubtleBorder) * opacity);

        Rectangle iconBox = new(rect.X + 9, rect.Y + 9, 36, 36);
        bool hoverIcon = allowHover && iconBox.Contains(mouse);
        ProceduralTextures.DrawSlotBox(
            sb,
            iconBox,
            (hoverIcon ? theme.SlotHoverBg : theme.SlotBg) * opacity,
            (hoverIcon ? theme.SlotHoverBorder : theme.SubtleBorder) * opacity);

        if (_isNpcInspectionMode && card.SoldItemId > ItemID.None)
        {
            ItemIconRenderer.DrawItemInSlot(sb, card.SoldItemId, iconBox, 1, opacity, hoverIcon ? 1.1f : 1.04f);
            if (hoverIcon || hoverCard)
                HandleItemSlotInteraction(card.SoldItemId);
        }
        else
        {
            DrawNpcPortrait(sb, card.NpcType, iconBox, opacity);
            if (hoverCard)
            {
                HoverCaptureSystem.RequestSimpleTooltip(Language.GetTextValue("Mods.CraftFlow.UI.Inspector.ClickNpcHint", card.Title));
                if (UIButtonHelper.JustLeftClicked)
                {
                    UIButtonHelper.ConsumeLeftClick();
                    UISoundHelper.PlayOpen();
                    OnNavigateNpc?.Invoke(card.NpcType);
                }
            }
        }

        Color titleCol = (_isNpcInspectionMode && card.SoldItemId > ItemID.None)
            ? ItemIconRenderer.GetItemRarityColor(card.SoldItemId)
            : theme.TextPrimary;

        if (!string.IsNullOrEmpty(card.ConditionText))
        {
            UITextRenderer.DrawVCentered(sb, card.Title, iconBox.Right + 9, rect.Y + 8, 19, titleCol * opacity, 0.73f, Math.Max(100, rect.Width - 195));
            UITextRenderer.DrawVCentered(
                sb,
                card.ConditionText,
                iconBox.Right + 9,
                rect.Y + 28,
                17,
                theme.TextSecondary * opacity,
                0.60f,
                Math.Max(100, rect.Width - 195));
        }
        else
        {
            UITextRenderer.DrawVCentered(sb, card.Title, iconBox.Right + 9, rect.Y, rect.Height, titleCol * opacity, 0.75f, Math.Max(100, rect.Width - 195));
        }

        DrawVisualCoinPrice(sb, rect, card.PriceCopper, theme, opacity);
    }

    private static void DrawVisualCoinPrice(SpriteBatch sb, Rectangle cardRect, int copperTotal, in ThemePalette theme, float opacity)
    {
        if (copperTotal <= 0)
        {
            string free = Language.GetTextValue("Mods.CraftFlow.UI.Inspector.FreePrice");
            float fw = UITextRenderer.MeasureWidth(free, 0.72f);
            UITextRenderer.DrawVCentered(sb, free, cardRect.Right - fw - 10, cardRect.Y, cardRect.Height, theme.AccentGreen * opacity, 0.72f);
            return;
        }

        int plat = copperTotal / 1_000_000;
        int rem = copperTotal % 1_000_000;
        int gold = rem / 10_000;
        rem %= 10_000;
        int silver = rem / 100;
        int copper = rem % 100;

        Span<(int coinItemId, int amount, Color color)> denominations = stackalloc (int, int, Color)[4];
        int count = 0;
        if (plat > 0) denominations[count++] = (ItemID.PlatinumCoin, plat, UITheme.Premultiply(225, 238, 252, 1f));
        if (gold > 0) denominations[count++] = (ItemID.GoldCoin, gold, UITheme.Premultiply(252, 211, 77, 1f));
        if (silver > 0) denominations[count++] = (ItemID.SilverCoin, silver, UITheme.Premultiply(208, 218, 230, 1f));
        if (copper > 0) denominations[count++] = (ItemID.CopperCoin, copper, UITheme.Premultiply(236, 146, 98, 1f));

        float cursorRight = cardRect.Right - 9f;
        int centerY = cardRect.Y + cardRect.Height / 2;

        for (int i = count - 1; i >= 0; i--)
        {
            var (coinId, amt, col) = denominations[i];
            Rectangle coinBox = new((int)MathF.Round(cursorRight - 16f), centerY - 8, 16, 16);
            ItemIconRenderer.DrawItemInSlot(sb, coinId, coinBox, 1, opacity, 1.45f);
            cursorRight -= 17f;

            string numStr = ItemIconRenderer.FormatCompactCount(amt);
            float numW = UITextRenderer.MeasureWidth(numStr, 0.70f);
            UITextRenderer.DrawVCentered(sb, numStr, cursorRight - numW, cardRect.Y, cardRect.Height, col * opacity, 0.70f);
            cursorRight -= numW + 6f;
        }
    }

    public static void DrawNpcPortrait(SpriteBatch sb, int npcType, Rectangle box, float opacity)
    {
        if (npcType <= 0 || npcType >= TextureAssets.Npc.Length)
            return;

        if (TextureAssets.Npc[npcType].State == AssetState.NotLoaded)
        {
            Main.instance.LoadNPC(npcType);
        }

        Texture2D? tex = TextureAssets.Npc[npcType].Value;
        if (tex == null || tex.Width <= 0 || tex.Height <= 0)
            return;

        int frames = (npcType < Main.npcFrameCount.Length && Main.npcFrameCount[npcType] > 0)
            ? Main.npcFrameCount[npcType]
            : 1;
        int frameH = Math.Max(1, tex.Height / frames);
        Rectangle src = new(0, 0, tex.Width, frameH);

        float maxDim = Math.Min(box.Width - 6, box.Height - 6);
        float scale = MathF.Min(1.2f, maxDim / Math.Max(src.Width, src.Height));
        Vector2 center = new(box.X + box.Width * 0.5f, box.Y + box.Height * 0.5f);

        sb.Draw(
            tex,
            center,
            src,
            Color.White * opacity,
            0f,
            new Vector2(src.Width * 0.5f, src.Height * 0.5f),
            scale,
            SpriteEffects.None,
            0f);
    }

    private void HandleItemSlotInteraction(int itemId, string? extraHint = null, int[]? groupValidIds = null)
    {
        if (itemId <= ItemID.None)
            return;

        HoverCaptureSystem.SetCraftFlowHoveredItem(itemId, showItemTooltip: true, extraHint: extraHint);

        bool alt = Main.keyState.IsKeyDown(Keys.LeftAlt) || Main.keyState.IsKeyDown(Keys.RightAlt);
        bool shift = Main.keyState.IsKeyDown(Keys.LeftShift) || Main.keyState.IsKeyDown(Keys.RightShift);
        bool ctrl = Main.keyState.IsKeyDown(Keys.LeftControl) || Main.keyState.IsKeyDown(Keys.RightControl);

        if (UIButtonHelper.JustLeftClicked)
        {
            UIButtonHelper.ConsumeLeftClick();
            if (ctrl && Main.drawingPlayerChat)
            {
                UISoundHelper.PlayClick();
                ChatShareHelper.AppendItemTagToChat(itemId);
            }
            else if (alt)
            {
                UISoundHelper.PlayPin();
                PinManager.ToggleBookmark(itemId);
            }
            else if (shift)
            {
                UISoundHelper.PlayPin();
                PinManager.TogglePin(itemId, 1);
            }
            else if (_isNpcInspectionMode || itemId != _currentItemId || _activeTab != InspectorTabKind.Recipes)
            {
                UISoundHelper.PlayOpen();
                OnNavigateItem?.Invoke(itemId, false);
            }
        }
        else if (UIButtonHelper.JustRightClicked)
        {
            UIButtonHelper.ConsumeRightClick();
            if (alt && InventoryScanner.GetOwnedCount(itemId) > 0)
            {
                WorldChestBeaconSystem.PingItemChests(itemId, groupValidIds);
            }
            else
            {
                UISoundHelper.PlayOpen();
                OnNavigateItem?.Invoke(itemId, true);
            }
        }
    }

    private int CountOwnedForIngredient(PreparedIngredient ing)
    {
        if (OwnedCountProvider == null)
            return 0;

        if (ing.GroupItemIds is { Length: > 0 })
        {
            int sum = 0;
            for (int i = 0; i < ing.GroupItemIds.Length; i++)
                sum += OwnedCountProvider(ing.GroupItemIds[i]);
            return sum;
        }

        return OwnedCountProvider(ing.BaseItemId);
    }

    private void BuildRecipeCards(IReadOnlyList<int> recipeIndices, string filterLower)
    {
        for (int i = 0; i < recipeIndices.Count; i++)
        {
            int rIdx = recipeIndices[i];
            if (rIdx < 0 || rIdx >= Main.recipe.Length)
                continue;

            Recipe? r = Main.recipe[rIdx];
            if (r?.createItem == null || r.createItem.IsAir)
                continue;

            if (!string.IsNullOrEmpty(filterLower) && !RecipeMatchesFilter(r, filterLower))
                continue;

            PreparedRecipeCard card = new()
            {
                RecipeIndex = rIdx,
                ResultItemId = r.createItem.type,
                ResultStack = Math.Max(1, r.createItem.stack)
            };

            for (int k = 0; k < r.requiredItem.Count; k++)
            {
                Item req = r.requiredItem[k];
                if (req == null || req.IsAir)
                    continue;

                RecipeGroup? rg = RecipeIndex.FindMatchingRecipeGroup(r, req.type);
                int[]? groupArr = null;
                string? groupName = null;
                if (rg?.ValidItems is { Count: > 0 })
                {
                    groupArr = new int[rg.ValidItems.Count];
                    int ptr = 0;
                    foreach (int vid in rg.ValidItems)
                        groupArr[ptr++] = vid;
                    Array.Sort(groupArr);
                    groupName = rg.GetText();
                }

                card.Ingredients.Add(new PreparedIngredient
                {
                    BaseItemId = req.type,
                    RequiredStack = Math.Max(1, req.stack),
                    GroupItemIds = groupArr,
                    GroupName = groupName
                });
            }

            for (int t = 0; t < r.requiredTile.Count; t++)
            {
                int tileId = r.requiredTile[t];
                card.Stations.Add(new PreparedStation
                {
                    TileId = tileId,
                    RepresentativeItemId = RecipeIndex.GetRepresentativeItemForTile(tileId),
                    DisplayName = RecipeIndex.GetTileDisplayName(tileId)
                });
            }

            for (int c = 0; c < r.Conditions.Count; c++)
            {
                card.Conditions.Add(r.Conditions[c]);
            }

            _recipeCards.Add(card);
        }
    }

    private static bool RecipeMatchesFilter(Recipe r, string filterLower)
    {
        if (Lang.GetItemNameValue(r.createItem.type).Contains(filterLower, StringComparison.OrdinalIgnoreCase))
            return true;

        for (int i = 0; i < r.requiredItem.Count; i++)
        {
            Item req = r.requiredItem[i];
            if (req != null && !req.IsAir && Lang.GetItemNameValue(req.type).Contains(filterLower, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private void BuildShimmerCards(IReadOnlyList<ShimmerEntry> entries, string filterLower)
    {
        for (int i = 0; i < entries.Count; i++)
        {
            ShimmerEntry e = entries[i];
            if (!string.IsNullOrEmpty(filterLower))
            {
                bool match = Lang.GetItemNameValue(e.SourceItemId).Contains(filterLower, StringComparison.OrdinalIgnoreCase);
                for (int o = 0; !match && o < e.Outputs.Count; o++)
                    match = Lang.GetItemNameValue(e.Outputs[o].itemId).Contains(filterLower, StringComparison.OrdinalIgnoreCase);
                if (!match)
                    continue;
            }

            string header = e.Kind switch
            {
                ShimmerRelationKind.TransmuteInto => Language.GetTextValue("Mods.CraftFlow.UI.Inspector.ShimmerTransmuteTo"),
                ShimmerRelationKind.TransmuteFrom => Language.GetTextValue("Mods.CraftFlow.UI.Inspector.ShimmerTransmuteFrom"),
                _ => Language.GetTextValue("Mods.CraftFlow.UI.Inspector.ShimmerDecraft")
            };

            PreparedShimmerCard card = new()
            {
                RelationHeader = header,
                InputItemId = e.SourceItemId,
                InputStack = e.SourceStack,
                ConditionText = e.ConditionText
            };
            for (int o = 0; o < e.Outputs.Count; o++)
                card.Outputs.Add(e.Outputs[o]);

            _shimmerCards.Add(card);
        }
    }

    private void BuildNpcDropCards(IReadOnlyList<NpcDropRecord> drops, string filterLower, bool inspectingNpcOwnLoot)
    {
        for (int i = 0; i < drops.Count; i++)
        {
            NpcDropRecord d = drops[i];
            string title = inspectingNpcOwnLoot ? Lang.GetItemNameValue(d.ItemId) : d.NpcName;

            if (!string.IsNullOrEmpty(filterLower) &&
                !title.Contains(filterLower, StringComparison.OrdinalIgnoreCase) &&
                !d.BiomeText.Contains(filterLower, StringComparison.OrdinalIgnoreCase) &&
                !d.ConditionsText.Contains(filterLower, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            int npcType = ContentSamples.NpcsByNetId.TryGetValue(d.NpcNetId, out NPC? sample) && sample != null
                ? sample.type
                : d.NpcNetId;

            _dropCards.Add(new PreparedDropCard
            {
                IsNpc = !inspectingNpcOwnLoot,
                NpcNetId = d.NpcNetId,
                NpcType = npcType,
                DroppedItemId = inspectingNpcOwnLoot ? d.ItemId : ItemID.None,
                SourceTitle = title,
                BiomeText = d.BiomeText,
                ChanceLabel = FormatDropPercentage(d.DropRate),
                StackLabel = FormatStackRange(d.StackMin, d.StackMax),
                ConditionText = d.ConditionsText
            });
        }
    }

    private void BuildBagLootCards(IReadOnlyList<ItemLootRecord> loots, string filterLower)
    {
        for (int i = 0; i < loots.Count; i++)
        {
            ItemLootRecord l = loots[i];
            if (!string.IsNullOrEmpty(filterLower) &&
                !l.ContainerName.Contains(filterLower, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            _dropCards.Add(new PreparedDropCard
            {
                IsNpc = false,
                ContainerItemId = l.ContainerItemId,
                SourceTitle = l.ContainerName,
                ChanceLabel = FormatDropPercentage(l.DropRate),
                StackLabel = FormatStackRange(l.StackMin, l.StackMax),
                ConditionText = l.ConditionsText
            });
        }
    }

    private void BuildShopCards(IReadOnlyList<ShopListingRecord> shops, string filterLower, bool inspectingNpcCatalog)
    {
        for (int i = 0; i < shops.Count; i++)
        {
            ShopListingRecord s = shops[i];
            string title = inspectingNpcCatalog ? Lang.GetItemNameValue(s.ItemId) : s.NpcName;

            if (!string.IsNullOrEmpty(filterLower) &&
                !title.Contains(filterLower, StringComparison.OrdinalIgnoreCase) &&
                !s.ConditionsText.Contains(filterLower, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            _shopCards.Add(new PreparedShopCard
            {
                NpcType = s.NpcType,
                SoldItemId = inspectingNpcCatalog ? s.ItemId : ItemID.None,
                Title = title,
                PriceCopper = s.PriceCopper,
                SpecialCurrencyId = s.SpecialCurrencyId,
                ConditionText = s.ConditionsText
            });
        }
    }

    private static string FormatDropPercentage(float rate)
    {
        float pct = rate * 100f;
        if (pct >= 10f)
            return $"{pct:0.#}%";
        if (pct >= 0.1f)
            return $"{pct:0.##}%";
        return $"{pct:0.###}%";
    }

    private static string FormatStackRange(int min, int max)
    {
        if (max <= 1)
            return string.Empty;
        return min == max ? $"x{min}" : $"x{min}–{max}";
    }
}
