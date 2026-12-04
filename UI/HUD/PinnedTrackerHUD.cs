#nullable enable
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.ID;
using Terraria.Localization;
using CraftFlow.Common.Configs;
using CraftFlow.Common.Systems;
using CraftFlow.Core.Graph;
using CraftFlow.Core.Integration;
using CraftFlow.Core.Tracking;
using CraftFlow.UI.Primitives;
using CraftFlow.UI.Theme;

namespace CraftFlow.UI.HUD;

public enum HudTrackerMode : byte
{
    BaseMaterials = 0,
    NextSteps = 1
}

public sealed class PinnedTrackerHUD
{
    private const int ControlBarHeight = 20;
    private const int MinimizedPillHeight = 24;

    private readonly FilterChip _modeChip = new() { UseBoxShape = true, IsFramelessTab = true };
    private readonly FilterChip _resetPosChip = new() { UseBoxShape = true, IsFramelessTab = true, Glyph = UIGlyphKind.ResetDock };
    private readonly FilterChip _collapseChip = new() { UseBoxShape = true, IsFramelessTab = true };
    private readonly FilterChip _clearChip = new() { UseBoxShape = true, IsFramelessTab = true, Glyph = UIGlyphKind.CloseCross };
    private readonly SmoothScrollContainer _scroll = new();

    private readonly List<CraftingTreeNode> _activeTargetTrees = new(8);
    private readonly CraftingSummaryResult _aggregatedSummary = new();
    private readonly List<int> _autoUnpinQueue = new(4);

    private Rectangle _bounds;
    private float _visibilityProgress;
    private float _hoverWakeAnim = 1f;
    private float _hoverControlsAnim;

    private HudTrackerMode _mode = HudTrackerMode.BaseMaterials;
    private bool _minimized;
    private bool _dirtyTrees = true;
    private int _observedScanVersion = -1;

    private bool _dragging;
    private Vector2 _dragMouseStart;
    private Vector2 _dragPosStart;
    private double _lastHeaderClickSeconds;

    public bool IsFocusedWindow { get; set; }
    public Action<int, bool>? OnInspectItem { get; set; }

    public PinnedTrackerHUD()
    {
        PinManager.OnStateChanged += () => _dirtyTrees = true;
        DataIndexSystem.OnIndicesRebuilt += () => _dirtyTrees = true;
    }

    public bool IsVisibleOnScreen => PinManager.PinnedTargets.Count > 0 && _visibilityProgress > 0.05f;

    public bool IsInteracting => _dragging;

    public void CancelInteraction() => _dragging = false;

    public Rectangle EffectiveBounds => IsVisibleOnScreen ? _bounds : Rectangle.Empty;

    public bool IsPointOverUI(Point mouse)
    {
        if (PinManager.PinnedTargets.Count == 0 && _visibilityProgress <= 0.05f)
            return false;
        return _bounds.Contains(mouse);
    }

    public bool Update(float deltaTime)
    {
        bool hasPins = PinManager.PinnedTargets.Count > 0;
        _visibilityProgress = AnimationHelper.Damp(_visibilityProgress, hasPins ? 1f : 0f, 20f, deltaTime);
        if (!hasPins && _visibilityProgress <= 0.01f)
        {
            _dragging = false;
            return false;
        }

        if (InventoryScanner.ScanVersion != _observedScanVersion)
        {
            _observedScanVersion = InventoryScanner.ScanVersion;
            _dirtyTrees = true;
        }

        if (_dirtyTrees)
        {
            RebuildTrackedTrees();
            _dirtyTrees = false;
        }

        _autoUnpinQueue.Clear();
        bool autoUnpin = ClientConfig.Instance.AutoUnpinCompleted;
        IReadOnlyList<PinnedTargetEntry> targets = PinManager.PinnedTargets;
        for (int i = 0; i < targets.Count; i++)
        {
            PinnedTargetEntry t = targets[i];
            int owned = InventoryScanner.GetOwnedCount(t.ItemId);
            bool completedNow = owned >= t.TargetQuantity;

            if (completedNow && !t.WasCompleted)
            {
                t.WasCompleted = true;
                t.CompletionFlashTimer = 1.8f;
                UISoundHelper.PlayComplete();
            }
            else if (!completedNow)
            {
                t.WasCompleted = false;
                t.CompletionFlashTimer = 0f;
            }

            if (t.CompletionFlashTimer > 0f)
            {
                t.CompletionFlashTimer = MathF.Max(0f, t.CompletionFlashTimer - deltaTime);
                if (autoUnpin && t.CompletionFlashTimer <= 0.05f && completedNow)
                {
                    _autoUnpinQueue.Add(t.ItemId);
                }
            }
        }

        for (int i = 0; i < _autoUnpinQueue.Count; i++)
            PinManager.Unpin(_autoUnpinQueue[i]);

        if (PinManager.PinnedTargets.Count == 0)
            return false;

        ComputeHudLayout();

        Point mouse = new(Main.mouseX, Main.mouseY);
        bool overHud = _bounds.Contains(mouse) || _dragging;

        float targetWake = (Main.playerInventory || overHud) ? 1f : 0.88f;
        _hoverWakeAnim = AnimationHelper.Damp(_hoverWakeAnim, targetWake, 14f, deltaTime);

        float targetControls = (_minimized || overHud) ? 1f : 0f;
        _hoverControlsAnim = AnimationHelper.Damp(_hoverControlsAnim, targetControls, 18f, deltaTime);

        int dragBarH = _minimized ? MinimizedPillHeight : ControlBarHeight;
        Rectangle headerDrag = new(_bounds.X, _bounds.Y, _bounds.Width, dragBarH);

        string modeLabel = _mode == HudTrackerMode.BaseMaterials
            ? Language.GetTextValue("Mods.CraftFlow.UI.HUD.ModeMaterials")
            : Language.GetTextValue("Mods.CraftFlow.UI.HUD.ModeSteps");
        _modeChip.Label = modeLabel;
        _modeChip.IconItemId = _mode == HudTrackerMode.BaseMaterials ? ItemID.IronBar : ItemID.IronAnvil;
        _modeChip.Tooltip = modeLabel;
        _modeChip.IsActive = _mode == HudTrackerMode.NextSteps;

        _collapseChip.Label = string.Empty;
        _collapseChip.Glyph = _minimized ? UIGlyphKind.Plus : UIGlyphKind.MinimizeDash;
        _clearChip.Label = string.Empty;
        _clearChip.Tooltip = Language.GetTextValue("Mods.CraftFlow.UI.HUD.ClearAll");

        bool controlsInteractive = _minimized || overHud || _hoverControlsAnim > 0.25f;
        if (controlsInteractive)
        {
            if (!_minimized && _modeChip.UpdateAndCheckClick(deltaTime, out _))
            {
                UISoundHelper.PlayTab();
                _mode = _mode == HudTrackerMode.BaseMaterials
                    ? HudTrackerMode.NextSteps
                    : HudTrackerMode.BaseMaterials;
                _scroll.ResetScroll();
            }

            if (!_minimized && PinManager.HasCustomHudPos)
            {
                _resetPosChip.Tooltip = Language.GetTextValue("Mods.CraftFlow.UI.Sidebar.ResetPosition");
                if (_resetPosChip.UpdateAndCheckClick(deltaTime, out _))
                {
                    UISoundHelper.PlayClick();
                    PinManager.ResetCustomHudPosition();
                    ComputeHudLayout();
                }
            }

            if (_collapseChip.UpdateAndCheckClick(deltaTime, out _))
            {
                UISoundHelper.PlayClick();
                _minimized = !_minimized;
                ComputeHudLayout();
            }

            if (_clearChip.UpdateAndCheckClick(deltaTime, out _))
            {
                UISoundHelper.PlayClose();
                PinManager.ClearAllPins();
                return true;
            }
        }

        bool overHeaderControl = controlsInteractive && (
            (!_minimized && _modeChip.Bounds.Contains(mouse)) ||
            _collapseChip.Bounds.Contains(mouse) ||
            _clearChip.Bounds.Contains(mouse) ||
            (!_minimized && PinManager.HasCustomHudPos && _resetPosChip.Bounds.Contains(mouse)));

        if (!_dragging && headerDrag.Contains(mouse) && !overHeaderControl)
        {
            HoverCaptureSystem.RequestSimpleTooltip(Language.GetTextValue("Mods.CraftFlow.UI.HUD.DragHint"));

            if (UIButtonHelper.JustLeftClicked)
            {
                UIButtonHelper.ConsumeLeftClick();
                double now = Main.gameTimeCache.TotalGameTime.TotalSeconds;
                if (PinManager.HasCustomHudPos && (now - _lastHeaderClickSeconds) < 0.32)
                {
                    UISoundHelper.PlayClick();
                    PinManager.ResetCustomHudPosition();
                    ComputeHudLayout();
                    _lastHeaderClickSeconds = 0;
                }
                else
                {
                    _lastHeaderClickSeconds = now;
                    _dragging = true;
                    _dragMouseStart = new Vector2(mouse.X, mouse.Y);
                    _dragPosStart = new Vector2(_bounds.X, _bounds.Y);
                }
            }
            else if (UIButtonHelper.JustRightClicked && PinManager.HasCustomHudPos)
            {
                UIButtonHelper.ConsumeRightClick();
                UISoundHelper.PlayClick();
                PinManager.ResetCustomHudPosition();
                ComputeHudLayout();
            }
        }

        if (_dragging)
        {
            if (Main.mouseLeft)
            {
                Vector2 nextPos = _dragPosStart + (new Vector2(mouse.X, mouse.Y) - _dragMouseStart);
                PinManager.SetCustomHudPosition(nextPos);
                ComputeHudLayout();
            }
            else
            {
                _dragging = false;
            }
        }

        if (!_minimized)
        {
            _scroll.Update(deltaTime);
        }

        return overHud;
    }

    public void Draw(SpriteBatch sb)
    {
        float alpha = _visibilityProgress * _hoverWakeAnim;
        if (alpha <= 0.01f || _bounds.Width <= 0)
            return;

        ThemePalette theme = UITheme.Current;
        Rectangle b = _bounds;
        IReadOnlyList<PinnedTargetEntry> targets = PinManager.PinnedTargets;

        if (_minimized)
        {
            DrawMinimizedPill(sb, b, targets, theme, alpha);
            return;
        }

        Point mouse = new(Main.mouseX, Main.mouseY);

        // 1. Hover-only micro-toolbar (completely invisible during normal gameplay!)
        float ctrlAlpha = alpha * _hoverControlsAnim;
        if (ctrlAlpha > 0.02f)
        {
            Rectangle ctrlScrim = new(b.X - 2, b.Y, b.Width + 14, ControlBarHeight);
            ProceduralTextures.DrawSoftScrim(sb, ctrlScrim, theme.HeaderBg * (0.76f * ctrlAlpha));

            ProceduralTextures.DrawDragGrip(sb, b.X + 4, b.Y + ControlBarHeight / 2, theme.TextMuted * (0.65f * ctrlAlpha));

            string title = Language.GetTextValue("Mods.CraftFlow.UI.HUD.Title");
            int rightBtnStart = PinManager.HasCustomHudPos ? _resetPosChip.Bounds.X : _modeChip.Bounds.X;
            int maxTitleW = Math.Max(34, rightBtnStart - (b.X + 16));
            UITextRenderer.DrawVCentered(sb, title, b.X + 14, b.Y, ControlBarHeight, theme.AccentBlue * ctrlAlpha, 0.58f, maxTitleW);

            if (InventoryScanner.MagicStorageLinked && ProceduralTextures.CircleFill != null)
            {
                float tW = MathF.Min(maxTitleW, UITextRenderer.MeasureWidth(title, 0.58f));
                Rectangle msDot = new(b.X + 17 + (int)tW, b.Y + 7, 5, 5);
                if (msDot.Right < rightBtnStart - 2)
                {
                    sb.Draw(ProceduralTextures.CircleFill, msDot, theme.ShimmerPurple * ctrlAlpha);
                    if (msDot.Contains(mouse))
                        HoverCaptureSystem.RequestSimpleTooltip(Language.GetTextValue("Mods.CraftFlow.UI.HUD.FromMagicStorage"));
                }
            }

            _modeChip.Draw(sb, ctrlAlpha, 0.56f);
            if (PinManager.HasCustomHudPos)
                _resetPosChip.Draw(sb, ctrlAlpha, 0.60f);
            _collapseChip.Draw(sb, ctrlAlpha, 0.62f);
            _clearChip.Draw(sb, ctrlAlpha, 0.62f);
        }

        // 2. Frameless Quest-Header Target Rows
        int curY = b.Y + ControlBarHeight + 2;
        for (int i = 0; i < targets.Count; i++)
        {
            PinnedTargetEntry target = targets[i];
            Rectangle rowRect = new(b.X, curY, b.Width, 26);
            DrawPinnedTargetRow(sb, target, rowRect, mouse, theme, alpha);
            curY += 28;
        }

        // 3. Indented Sub-Objectives (Materials or Craftable Next Steps)
        Rectangle vp = _scroll.ViewportBounds;
        int featherRight = Math.Min(16, Math.Max(0, Main.screenWidth - vp.Right));
        Rectangle clipBounds = new(vp.X, vp.Y, vp.Width + featherRight, vp.Height);

        if (vp.Height > 8 && ScissorClipHelper.BeginClip(sb, clipBounds, out ScissorClipBackup clip))
        {
            if (_mode == HudTrackerMode.BaseMaterials)
                DrawMaterialsBody(sb, vp, mouse, theme, alpha);
            else
                DrawNextStepsBody(sb, vp, mouse, theme, alpha);

            ScissorClipHelper.EndClip(sb, in clip);
            if (_hoverControlsAnim > 0.04f)
                _scroll.DrawScrollbar(sb, alpha * _hoverControlsAnim);
        }
    }

    private void DrawMinimizedPill(
        SpriteBatch sb,
        Rectangle b,
        IReadOnlyList<PinnedTargetEntry> targets,
        in ThemePalette theme,
        float alpha)
    {
        float avgProg = 0f;
        for (int i = 0; i < targets.Count; i++)
            avgProg += PinnedDemandTracker.GetOverallMaterialProgress(targets[i].ItemId, targets[i].TargetQuantity);
        float normProg = targets.Count > 0 ? Math.Clamp(avgProg / targets.Count, 0f, 1f) : 0f;
        int avgPct = (int)MathF.Round(normProg * 100f);

        Color accent = normProg >= 0.999f ? theme.AccentGreen : theme.AccentBlue;

        ProceduralTextures.DrawPill(
            sb,
            b,
            theme.HeaderBg * (0.82f * alpha),
            Color.Lerp(theme.SubtleBorder, accent, 0.35f) * (0.55f * alpha));

        Rectangle glowRect = new(b.X + 4, b.Y, 24, 24);
        ProceduralTextures.DrawRadialGlow(sb, glowRect, accent * (0.36f * alpha));

        Rectangle pinGlyph = new(b.X + 8, b.Y + 4, 16, 16);
        ProceduralTextures.DrawGlyph(sb, UIGlyphKind.PinTack, pinGlyph, accent * alpha);

        string pillTxt = $"{targets.Count} • {avgPct}%";
        UITextRenderer.DrawVCentered(sb, pillTxt, pinGlyph.Right + 3, b.Y, MinimizedPillHeight, theme.TextPrimary * alpha, 0.61f);

        if (normProg > 0.01f)
        {
            int trackW = Math.Max(4, (int)((b.Width - 22) * normProg));
            ProceduralTextures.DrawRect(sb, new Rectangle(b.X + 11, b.Bottom - 2, trackW, 2), accent * (0.85f * alpha));
        }

        _collapseChip.Draw(sb, alpha, 0.62f);
        _clearChip.Draw(sb, alpha, 0.62f);
    }

    private void DrawPinnedTargetRow(
        SpriteBatch sb,
        PinnedTargetEntry target,
        Rectangle rowRect,
        Point mouse,
        in ThemePalette theme,
        float alpha)
    {
        int owned = InventoryScanner.GetOwnedCount(target.ItemId);
        bool done = owned >= target.TargetQuantity;
        float matProgress = PinnedDemandTracker.GetOverallMaterialProgress(target.ItemId, target.TargetQuantity);
        bool hoverRow = rowRect.Contains(mouse);

        float flashFactor = target.CompletionFlashTimer > 0f
            ? 0.36f * MathF.Min(1f, target.CompletionFlashTimer)
            : 0f;

        // Soft feathered dark scrim (zero box borders — floats cleanly over Terraria world)
        Color baseScrim = Color.Lerp(theme.HeaderBg, theme.SlotHoverBg, hoverRow ? 0.72f : 0.08f);
        Color scrimFill = flashFactor > 0f ? Color.Lerp(baseScrim, theme.AccentGreen, flashFactor) : baseScrim;
        Rectangle scrimRect = new(rowRect.X - 2, rowRect.Y - 1, rowRect.Width + 16, rowRect.Height + 2);
        ProceduralTextures.DrawSoftScrim(sb, scrimRect, scrimFill * ((hoverRow ? 0.88f : 0.78f) * alpha));

        Color rarityColor = ItemIconRenderer.GetItemRarityColor(target.ItemId);
        Color auraColor = done ? theme.AccentGreen : rarityColor;

        // Rarity radial glow aura behind target icon
        Rectangle auraRect = new(rowRect.X, rowRect.Y - 2, 30, 30);
        ProceduralTextures.DrawRadialGlow(sb, auraRect, auraColor * ((hoverRow ? 0.50f : 0.36f) * alpha));

        Rectangle iconBox = new(rowRect.X + 5, rowRect.Y + 2, 20, 20);
        ItemIconRenderer.DrawItemInSlot(sb, target.ItemId, iconBox, 1, alpha, 1.30f);

        if (iconBox.Contains(mouse))
        {
            HoverCaptureSystem.SetCraftFlowHoveredItem(target.ItemId, showItemTooltip: true);
            bool ctrl = Main.keyState.IsKeyDown(Keys.LeftControl) || Main.keyState.IsKeyDown(Keys.RightControl);
            if (UIButtonHelper.JustLeftClicked)
            {
                UIButtonHelper.ConsumeLeftClick();
                if (ctrl)
                {
                    UISoundHelper.PlayClick();
                    ChatShareHelper.ShareShoppingListToChat(target.ItemId, target.TargetQuantity, _aggregatedSummary.BaseMaterials);
                }
                else
                {
                    UISoundHelper.PlayOpen();
                    OnInspectItem?.Invoke(target.ItemId, false);
                }
            }
        }

        // Signature 2px glowing progress underline
        int trackX = iconBox.X + 1;
        int trackW = rowRect.Width - (trackX - rowRect.X) - 4;
        ProceduralTextures.DrawRect(sb, new Rectangle(trackX, rowRect.Bottom - 2, trackW, 1), theme.SubtleBorder * (0.42f * alpha));

        if (matProgress > 0.005f)
        {
            int barW = Math.Max(3, (int)MathF.Round(trackW * matProgress));
            Color progTint = done ? theme.AccentGreen : Color.Lerp(theme.AccentBlue, theme.AccentGreen, matProgress * 0.72f);

            ProceduralTextures.DrawRadialGlow(
                sb,
                new Rectangle(trackX - 2, rowRect.Bottom - 5, barW + 6, 8),
                progTint * (0.30f * alpha));
            ProceduralTextures.DrawRect(
                sb,
                new Rectangle(trackX, rowRect.Bottom - 2, barW, 2),
                progTint * (0.95f * alpha));

            if (!done && matProgress > 0.02f)
            {
                ProceduralTextures.DrawRadialGlow(
                    sb,
                    new Rectangle(trackX + barW - 4, rowRect.Bottom - 5, 8, 8),
                    Color.White * (0.65f * alpha));
            }
        }

        string itemName = Lang.GetItemNameValue(target.ItemId);
        Color nameColor = done ? theme.AccentGreen : rarityColor;

        if (hoverRow)
        {
            Rectangle rmBtn = new(rowRect.Right - 17, rowRect.Y + 4, 15, 16);
            Rectangle plusBtn = new(rmBtn.X - 16, rowRect.Y + 4, 15, 16);
            Rectangle minusBtn = new(plusBtn.X - 16, rowRect.Y + 4, 15, 16);

            DrawFramelessMiniGlyph(sb, minusBtn, UIGlyphKind.MinimizeDash, mouse, theme, alpha);
            DrawFramelessMiniGlyph(sb, plusBtn, UIGlyphKind.Plus, mouse, theme, alpha);
            DrawFramelessMiniGlyph(sb, rmBtn, UIGlyphKind.CloseCross, mouse, theme, alpha, isClose: true);

            bool shift = Main.keyState.IsKeyDown(Keys.LeftShift) || Main.keyState.IsKeyDown(Keys.RightShift);
            int step = shift ? 10 : 1;

            if (UIButtonHelper.JustLeftClicked)
            {
                if (minusBtn.Contains(mouse))
                {
                    UIButtonHelper.ConsumeLeftClick();
                    UISoundHelper.PlayClick();
                    PinManager.AdjustPinQuantity(target.ItemId, -step);
                }
                else if (plusBtn.Contains(mouse))
                {
                    UIButtonHelper.ConsumeLeftClick();
                    UISoundHelper.PlayClick();
                    PinManager.AdjustPinQuantity(target.ItemId, step);
                }
                else if (rmBtn.Contains(mouse))
                {
                    UIButtonHelper.ConsumeLeftClick();
                    UISoundHelper.PlayClick();
                    PinManager.Unpin(target.ItemId);
                }
            }

            UITextRenderer.DrawVCentered(
                sb,
                $"{itemName} ×{target.TargetQuantity}",
                iconBox.Right + 5,
                rowRect.Y - 1,
                rowRect.Height - 2,
                nameColor * alpha,
                0.61f,
                Math.Max(32, minusBtn.X - iconBox.Right - 7));
        }
        else
        {
            int pct = (int)MathF.Round(matProgress * 100f);
            string statusRight = done
                ? "✓"
                : (owned == 0 && target.TargetQuantity == 1 && pct > 0
                    ? $"{pct}%"
                    : $"{ItemIconRenderer.FormatCompactCount(owned)}/{ItemIconRenderer.FormatCompactCount(target.TargetQuantity)}");
            float rightW = UITextRenderer.MeasureWidth(statusRight, 0.60f);
            Color rightCol = done ? theme.AccentGreen : (pct >= 50 ? theme.AccentBlue : theme.TextSecondary);

            if (done)
            {
                ProceduralTextures.DrawRadialGlow(
                    sb,
                    new Rectangle((int)(rowRect.Right - rightW - 11f), rowRect.Y + 3, 18, 18),
                    theme.AccentGreen * (0.34f * alpha));
            }

            UITextRenderer.DrawVCentered(
                sb,
                statusRight,
                rowRect.Right - rightW - 5f,
                rowRect.Y - 1,
                rowRect.Height - 2,
                rightCol * alpha,
                0.60f);

            UITextRenderer.DrawVCentered(
                sb,
                itemName,
                iconBox.Right + 5,
                rowRect.Y - 1,
                rowRect.Height - 2,
                nameColor * alpha,
                0.62f,
                Math.Max(34, rowRect.Width - 30 - (int)rightW - 8));
        }
    }

    private void DrawMaterialsBody(SpriteBatch sb, Rectangle vp, Point mouse, in ThemePalette theme, float alpha)
    {
        bool hideDone = ClientConfig.Instance.HideCompletedMaterialsInHud;
        float curY = vp.Y - _scroll.CurrentScroll;
        int rowW = vp.Width - (_scroll.HasScrollbar && _hoverControlsAnim > 0.04f ? 7 : 1);
        int railX = vp.X + 14;
        int subX = vp.X + 20;
        int subW = Math.Max(80, rowW - 20);
        int cycleTick = (int)(Main.GlobalTimeWrappedHourly / 1.2f);

        int drawnRows = 0;
        int firstRowMidY = int.MaxValue;
        int lastRowMidY = int.MinValue;

        for (int i = 0; i < _aggregatedSummary.BaseMaterials.Count; i++)
        {
            AggregatedMaterialEntry mat = _aggregatedSummary.BaseMaterials[i];
            if (hideDone && mat.IsComplete)
                continue;

            drawnRows++;
            int rowY = (int)MathF.Round(curY);
            int midY = rowY + 10;
            if (drawnRows == 1)
                firstRowMidY = rowY;
            lastRowMidY = midY;

            Rectangle rowRect = new(subX, rowY, subW, 20);
            if (rowRect.Bottom >= vp.Top && rowRect.Top <= vp.Bottom)
            {
                bool hover = vp.Contains(mouse) && rowRect.Contains(mouse);
                float rowAlpha = mat.IsComplete ? alpha * 0.56f : alpha;
                float ratio = Math.Clamp((float)mat.TotalOwned / Math.Max(1, mat.TotalRequired), 0f, 1f);

                // Horizontal branch tick from vertical guide line
                Color tickCol = (mat.IsComplete ? theme.AccentGreen : theme.AccentBlue) * ((hover ? 0.65f : 0.32f) * alpha);
                ProceduralTextures.DrawRect(sb, new Rectangle(railX + 1, midY, 5, 1), tickCol);

                // Feathered sub-row backdrop
                Color scrimCol = (hover ? theme.SlotHoverBg * 0.80f : theme.PanelBg * 0.54f) * alpha;
                ProceduralTextures.DrawSoftScrim(sb, new Rectangle(rowRect.X - 2, rowRect.Y, rowRect.Width + 14, rowRect.Height), scrimCol);

                if (ratio > 0f && !mat.IsComplete)
                {
                    int fillW = Math.Max(2, (int)((rowRect.Width - 4) * ratio));
                    ProceduralTextures.DrawRect(sb, new Rectangle(rowRect.X + 2, rowRect.Bottom - 1, fillW, 1), theme.AccentBlue * (0.55f * alpha));
                }

                int iconId = mat.GroupValidItemIds is { Length: > 0 }
                    ? mat.GroupValidItemIds[Math.Abs(cycleTick) % mat.GroupValidItemIds.Length]
                    : mat.ItemId;

                Rectangle iconBox = new(rowRect.X + 2, rowRect.Y + 1, 18, 18);
                ItemIconRenderer.DrawItemInSlot(sb, iconId, iconBox, 1, rowAlpha, 1.30f);

                bool clickedPing = false;
                int rightPad = 4;
                if (hover && mat.TotalOwned > 0)
                {
                    Rectangle pingBtn = new(rowRect.Right - 16, rowRect.Y + 2, 15, 16);
                    bool overPing = pingBtn.Contains(mouse);
                    if (overPing)
                        ProceduralTextures.DrawRadialGlow(sb, new Rectangle(pingBtn.X - 3, pingBtn.Y - 3, 21, 22), theme.GoldHighlight * (0.35f * alpha));
                    ProceduralTextures.DrawGlyph(sb, UIGlyphKind.RadarPing, pingBtn, (overPing ? theme.GoldHighlight : theme.AccentBlue) * alpha);
                    rightPad = 19;
                    if (overPing && UIButtonHelper.JustLeftClicked)
                    {
                        UIButtonHelper.ConsumeLeftClick();
                        WorldChestBeaconSystem.PingItemChests(mat.ItemId, mat.GroupValidItemIds);
                        clickedPing = true;
                    }
                }

                string ratioText = mat.RatioLabel;
                float rW = UITextRenderer.MeasureWidth(ratioText, 0.58f);
                Color rCol = mat.IsComplete
                    ? theme.AccentGreen
                    : (mat.TotalOwned > 0 ? theme.WarningAmber : theme.WarningCoral);

                UITextRenderer.DrawVCentered(
                    sb,
                    ratioText,
                    rowRect.Right - rW - rightPad,
                    rowRect.Y,
                    rowRect.Height,
                    rCol * alpha,
                    0.58f);

                UITextRenderer.DrawVCentered(
                    sb,
                    mat.DisplayName,
                    iconBox.Right + 4,
                    rowRect.Y,
                    rowRect.Height,
                    (mat.IsComplete ? theme.TextMuted : theme.TextPrimary) * rowAlpha,
                    0.58f,
                    Math.Max(28, rowRect.Width - 24 - (int)rW - rightPad - 4));

                if (mat.IsComplete)
                {
                    int lineW = Math.Min(rowRect.Width - 30 - (int)rW, (int)UITextRenderer.MeasureWidth(mat.DisplayName, 0.58f));
                    if (lineW > 8)
                    {
                        ProceduralTextures.DrawRect(sb, new Rectangle(iconBox.Right + 4, rowRect.Y + rowRect.Height / 2, lineW, 1), theme.TextMuted * (0.65f * alpha));
                    }
                }

                if (hover && !clickedPing)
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
                        OnInspectItem?.Invoke(iconId, false);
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
                            OnInspectItem?.Invoke(iconId, true);
                        }
                    }
                }
            }

            curY += 21.5f;
        }

        // Delicate 1px vertical quest hierarchy guide line connecting target icon to sub-items
        if (drawnRows > 0 && lastRowMidY > firstRowMidY)
        {
            int topY = Math.Max(vp.Top, firstRowMidY);
            int botY = Math.Min(vp.Bottom, lastRowMidY + 1);
            if (botY > topY)
            {
                ProceduralTextures.DrawRect(sb, new Rectangle(railX, topY, 1, botY - topY), theme.AccentBlue * (0.30f * alpha));
            }
        }

        if (drawnRows == 0)
        {
            Rectangle doneScrim = new(subX - 4, vp.Y, subW + 14, 22);
            ProceduralTextures.DrawSoftScrim(sb, doneScrim, theme.PanelBg * (0.50f * alpha));
            string doneMsg = "✓ " + Language.GetTextValue("Mods.CraftFlow.UI.HUD.Completed");
            UITextRenderer.DrawVCentered(sb, doneMsg, subX + 2, vp.Y, 22, theme.AccentGreen * alpha, 0.62f);
        }
    }

    private void DrawNextStepsBody(SpriteBatch sb, Rectangle vp, Point mouse, in ThemePalette theme, float alpha)
    {
        int railX = vp.X + 14;
        int subX = vp.X + 20;
        int rowW = vp.Width - (_scroll.HasScrollbar && _hoverControlsAnim > 0.04f ? 7 : 1);
        int subW = Math.Max(80, rowW - 20);

        if (_aggregatedSummary.ReadySteps.Count == 0)
        {
            Rectangle waitScrim = new(subX - 4, vp.Y, subW + 14, 22);
            ProceduralTextures.DrawSoftScrim(sb, waitScrim, theme.PanelBg * (0.50f * alpha));
            string msg = _aggregatedSummary.BaseMaterials.Count == 0
                ? "✓ " + Language.GetTextValue("Mods.CraftFlow.UI.HUD.Completed")
                : Language.GetTextValue("Mods.CraftFlow.UI.HUD.AllStepsWaiting");
            Color msgCol = _aggregatedSummary.BaseMaterials.Count == 0 ? theme.AccentGreen : theme.TextMuted;
            UITextRenderer.DrawVCentered(sb, msg, subX + 2, vp.Y, 22, msgCol * alpha, 0.58f, subW - 6);
            return;
        }

        float curY = vp.Y - _scroll.CurrentScroll;
        int firstMidY = int.MaxValue;
        int lastMidY = int.MinValue;

        for (int i = 0; i < _aggregatedSummary.ReadySteps.Count; i++)
        {
            ReadyCraftStepEntry step = _aggregatedSummary.ReadySteps[i];
            int rowY = (int)MathF.Round(curY);
            int midY = rowY + 12;
            if (i == 0)
                firstMidY = rowY;
            lastMidY = midY;

            Rectangle rowRect = new(subX, rowY, subW, 24);
            if (rowRect.Bottom >= vp.Top && rowRect.Top <= vp.Bottom)
            {
                bool hover = vp.Contains(mouse) && rowRect.Contains(mouse);
                bool vanillaReady = InventoryScanner.IsVanillaDirectlyCraftableNow(step.ItemId, out _);
                Color stepAccent = step.StationNearby ? theme.AccentGreen : theme.WarningAmber;

                ProceduralTextures.DrawRect(sb, new Rectangle(railX + 1, midY, 5, 1), stepAccent * (0.48f * alpha));

                Color scrimCol = (hover ? theme.SlotHoverBg * 0.84f : theme.HeaderBg * 0.62f) * alpha;
                ProceduralTextures.DrawSoftScrim(sb, new Rectangle(rowRect.X - 2, rowRect.Y, rowRect.Width + 14, rowRect.Height), scrimCol);

                // Crisp 2px left readiness indicator
                ProceduralTextures.DrawRect(sb, new Rectangle(rowRect.X, rowRect.Y + 3, 2, rowRect.Height - 6), stepAccent * (0.85f * alpha));

                if (vanillaReady)
                {
                    ProceduralTextures.DrawRadialGlow(sb, new Rectangle(rowRect.X + 1, rowRect.Y - 1, 26, 26), theme.AccentGreen * (0.28f * alpha));
                }

                Rectangle iconBox = new(rowRect.X + 4, rowRect.Y + 2, 20, 20);
                ItemIconRenderer.DrawItemInSlot(sb, step.ItemId, iconBox, step.CraftQuantity, alpha, 1.25f);

                if (step.StationRepItemId > ItemID.None)
                {
                    Rectangle stIcon = new(rowRect.Right - 20, rowRect.Y + 3, 18, 18);
                    ItemIconRenderer.DrawItemInSlot(sb, step.StationRepItemId, stIcon, 1, alpha * (step.StationNearby ? 1f : 0.72f), 1.28f);
                }

                string itemName = Lang.GetItemNameValue(step.ItemId);
                UITextRenderer.DrawVCentered(
                    sb,
                    itemName,
                    iconBox.Right + 4,
                    rowRect.Y,
                    rowRect.Height,
                    (step.StationNearby ? theme.AccentGreen : theme.TextPrimary) * alpha,
                    0.59f,
                    Math.Max(28, rowRect.Width - 48));

                if (hover)
                {
                    string hint = vanillaReady
                        ? Language.GetTextValue("Mods.CraftFlow.UI.HUD.FocusVanillaCraftHint")
                        : step.StationName;
                    HoverCaptureSystem.SetCraftFlowHoveredItem(step.ItemId, showItemTooltip: true, extraHint: hint);

                    if (UIButtonHelper.JustLeftClicked)
                    {
                        UIButtonHelper.ConsumeLeftClick();
                        if (vanillaReady && InventoryScanner.TryFocusVanillaRecipe(step.ItemId))
                        {
                            UISoundHelper.PlayPin();
                        }
                        else
                        {
                            UISoundHelper.PlayOpen();
                            OnInspectItem?.Invoke(step.ItemId, false);
                        }
                    }
                    else if (UIButtonHelper.JustRightClicked)
                    {
                        UIButtonHelper.ConsumeRightClick();
                        UISoundHelper.PlayOpen();
                        OnInspectItem?.Invoke(step.ItemId, false);
                    }
                }
            }

            curY += 25f;
        }

        if (lastMidY > firstMidY)
        {
            int topY = Math.Max(vp.Top, firstMidY);
            int botY = Math.Min(vp.Bottom, lastMidY + 1);
            if (botY > topY)
            {
                ProceduralTextures.DrawRect(sb, new Rectangle(railX, topY, 1, botY - topY), theme.AccentBlue * (0.30f * alpha));
            }
        }
    }

    private static void DrawFramelessMiniGlyph(
        SpriteBatch sb,
        Rectangle rect,
        UIGlyphKind glyph,
        Point mouse,
        in ThemePalette theme,
        float alpha,
        bool isClose = false)
    {
        bool hovered = rect.Contains(mouse);
        if (hovered)
        {
            Color hoverTone = isClose ? theme.WarningCoral : theme.AccentBlue;
            ProceduralTextures.DrawSlotBox(sb, rect, theme.SlotHoverBg * (0.85f * alpha), Color.Transparent);
            ProceduralTextures.DrawRadialGlow(sb, new Rectangle(rect.X - 2, rect.Y - 2, rect.Width + 4, rect.Height + 4), hoverTone * (0.28f * alpha));
        }

        Color fg = (hovered
            ? (isClose ? theme.WarningCoral : theme.TextPrimary)
            : theme.TextSecondary) * alpha;
        ProceduralTextures.DrawGlyph(sb, glyph, rect, fg);
    }

    private void RebuildTrackedTrees()
    {
        _activeTargetTrees.Clear();
        _aggregatedSummary.Clear();
        PinnedDemandTracker.MarkDirty();

        IReadOnlyList<PinnedTargetEntry> targets = PinManager.PinnedTargets;
        for (int i = 0; i < targets.Count; i++)
        {
            PinnedTargetEntry t = targets[i];
            int ownedRoot = InventoryScanner.GetOwnedCount(t.ItemId);
            if (ownedRoot >= t.TargetQuantity)
                continue;

            int remainingTargetQty = t.TargetQuantity - ownedRoot;
            CraftingTreeNode tree = CraftingTreeBuilder.BuildTree(
                targetItemId: t.ItemId,
                targetQuantity: remainingTargetQty,
                ownedCountLookup: InventoryScanner.GetOwnedCount,
                deductOwnedOnRoot: false);

            _activeTargetTrees.Add(tree);
        }

        MaterialAggregator.AggregateMultipleTrees(_activeTargetTrees, InventoryScanner.GetOwnedCount, _aggregatedSummary);
    }

    private void ComputeHudLayout()
    {
        float scale = Math.Clamp(ClientConfig.Instance.HudScale, 0.75f, 1.5f);
        int fullWidth = Math.Clamp((int)(228f * scale), 196, 324);
        int width = _minimized ? Math.Clamp((int)(142f * scale), 130, 182) : fullWidth;

        int targetsH = PinManager.PinnedTargets.Count * 28;
        int visibleMatCount = 0;
        bool hideDone = ClientConfig.Instance.HideCompletedMaterialsInHud;

        if (_mode == HudTrackerMode.BaseMaterials)
        {
            for (int i = 0; i < _aggregatedSummary.BaseMaterials.Count; i++)
            {
                if (!hideDone || !_aggregatedSummary.BaseMaterials[i].IsComplete)
                    visibleMatCount++;
            }
        }
        else
        {
            visibleMatCount = Math.Max(1, _aggregatedSummary.ReadySteps.Count);
        }

        float rawBodyH = _mode == HudTrackerMode.BaseMaterials
            ? Math.Max(22f, visibleMatCount * 21.5f)
            : Math.Max(25f, visibleMatCount * 25f);

        int clampedBodyH = (int)Math.Min(rawBodyH, 164f * scale);
        int totalH = _minimized
            ? MinimizedPillHeight
            : (ControlBarHeight + 2 + targetsH + 3 + clampedBodyH);

        Vector2 defaultPos;
        if (Main.playerInventory)
        {
            if (ClientConfig.Instance.SidebarPosition == SidebarAnchor.Right)
            {
                defaultPos = new Vector2(580f, 16f);

                // On narrower resolutions / high UI scales, if the docked Inspector reaches left into X=580,
                // tuck the HUD cleanly below Inventory slots (when no chest/shop is open) so nothing overlaps.
                if (UIManagerSystem.Inspector is { IsOpen: true } insp)
                {
                    Rectangle candidate = new(580, 16, width, totalH);
                    if (insp.IsPointOverUI(new Point(candidate.Right - 4, Math.Min(candidate.Bottom - 4, 110))) &&
                        Main.LocalPlayer.chest == -1 && Main.npcShop == 0 && Main.screenHeight > 270 + totalH)
                    {
                        defaultPos = new Vector2(172f, 268f);
                    }
                }
            }
            else
            {
                defaultPos = new Vector2(Main.screenWidth - 226 - width, 96f);
            }
        }
        else
        {
            float safeTopRightY = (Main.mapEnabled && Main.mapStyle == 1) ? 348f : 94f;
            defaultPos = new Vector2(Main.screenWidth - width - 16, safeTopRightY);
        }

        Vector2 targetPos = PinManager.HasCustomHudPos ? PinManager.CustomHudPos : defaultPos;
        int x = Math.Clamp((int)targetPos.X, 8, Math.Max(8, Main.screenWidth - width - 8));
        int y = Math.Clamp((int)targetPos.Y, 6, Math.Max(6, Main.screenHeight - totalH - 8));

        _bounds = new Rectangle(x, y, width, totalH);

        int btnY = _minimized ? (y + 3) : (y + 1);
        int rx = x + width - 4;
        _clearChip.Bounds = new Rectangle(rx - 18, btnY, 18, 18);
        rx -= 19;
        _collapseChip.Bounds = new Rectangle(rx - 18, btnY, 18, 18);
        rx -= 19;

        if (!_minimized && PinManager.HasCustomHudPos)
        {
            _resetPosChip.Bounds = new Rectangle(rx - 18, btnY, 18, 18);
            rx -= 19;
        }
        else
        {
            _resetPosChip.Bounds = Rectangle.Empty;
        }

        if (!_minimized)
        {
            string modeTxt = _mode == HudTrackerMode.BaseMaterials
                ? Language.GetTextValue("Mods.CraftFlow.UI.HUD.ModeMaterials")
                : Language.GetTextValue("Mods.CraftFlow.UI.HUD.ModeSteps");
            int modeW = Math.Clamp(FilterChip.MeasurePreferredWidth(modeTxt, hasIcon: true, textScale: 0.56f) - 4, 58, 92);
            _modeChip.Bounds = new Rectangle(rx - modeW, btnY, modeW, 18);

            int bodyTop = y + ControlBarHeight + 2 + targetsH + 3;
            _scroll.ViewportBounds = new Rectangle(x, bodyTop, width, clampedBodyH);
            _scroll.ContentHeight = rawBodyH;
        }
    }
}
