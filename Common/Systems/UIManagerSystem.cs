#nullable enable
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.UI;
using CraftFlow.Core.Tracking;
using CraftFlow.UI.HUD;
using CraftFlow.UI.Primitives;
using CraftFlow.UI.Theme;
using CraftFlow.UI.Views;

namespace CraftFlow.Common.Systems;

public sealed class UIManagerSystem : ModSystem
{
    private enum WindowId : byte
    {
        PinnedHud = 0,
        Sidebar = 1,
        Inspector = 2
    }

    private static SidebarView? _sidebar;
    private static InspectorModalView? _inspector;
    private static CraftingTreeCanvas? _treeCanvas;
    private static PinnedTrackerHUD? _pinnedHud;
    private static bool _wasAnyTextInputFocused;

    // Back-to-front draw order (last element is frontmost / focused)
    private static readonly WindowId[] _zOrder = [WindowId.PinnedHud, WindowId.Sidebar, WindowId.Inspector];

    public static InspectorModalView? Inspector => _inspector;

    public static bool IsAnyTextInputFocused
        => (_sidebar?.IsInputFocused == true) || (_inspector?.IsInputFocused == true);

    private static bool IsAnyWindowInteracting
        => (_sidebar?.IsInteracting == true) || (_inspector?.IsInteracting == true) || (_pinnedHud?.IsInteracting == true);

    public override void Load()
    {
        if (Main.dedServ)
            return;

        _sidebar = new SidebarView
        {
            OnInspectItemRequested = OpenInspector,
            CraftableItemsProvider = static () => InventoryScanner.CraftableItemIds
        };

        _pinnedHud = new PinnedTrackerHUD
        {
            OnInspectItem = OpenInspector
        };

        _inspector = new InspectorModalView
        {
            OwnedCountProvider = InventoryScanner.GetOwnedCount,
            SidebarBoundsProvider = static () => _sidebar?.EffectiveBounds ?? Rectangle.Empty,
            HudBoundsProvider = static () => _pinnedHud?.EffectiveBounds ?? Rectangle.Empty
        };

        _treeCanvas = new CraftingTreeCanvas
        {
            OnNavigateItem = _inspector.OpenItem,
            OwnedCountProvider = InventoryScanner.GetOwnedCount,
            InventoryVersionProvider = static () => InventoryScanner.ScanVersion
        };
        _inspector.TreeSubView = _treeCanvas;
    }

    public override void Unload()
    {
        if (_wasAnyTextInputFocused)
        {
            Main.blockInput = false;
            _wasAnyTextInputFocused = false;
        }

        _sidebar = null;
        _inspector = null;
        _treeCanvas = null;
        _pinnedHud = null;
        InventoryScanner.Clear();
        PinnedDemandTracker.Clear();
        PinManager.ClearAllRuntimeData();
    }

    public static void NotifyWorldEntered()
    {
        InventoryScanner.Clear();
        InventoryScanner.ForceScanNow();
        _sidebar?.MarkDirty();
    }

    public static void OpenInspector(int itemId, bool openUses)
    {
        if (itemId <= ItemID.None)
            return;

        bool wasOpen = _inspector?.IsOpen == true;
        InventoryScanner.ForceScanNow();
        _inspector?.OpenItem(itemId, openUses);
        BringToFront(WindowId.Inspector);
        if (!wasOpen)
            UISoundHelper.PlayOpen();
    }

    public static void ToggleSidebar()
    {
        _sidebar?.ToggleVisibilityOrCollapse();
        if (_sidebar?.IsExpandedAndVisible == true)
            BringToFront(WindowId.Sidebar);
    }

    public static void NavigateHistoryBack()
    {
        _inspector?.NavigateBack();
    }

    public static void NavigateHistoryForward()
    {
        _inspector?.NavigateForward();
    }

    private static void BringToFront(WindowId id)
    {
        if (id != WindowId.Inspector) _inspector?.CancelInteraction();
        if (id != WindowId.Sidebar) _sidebar?.CancelInteraction();
        if (id != WindowId.PinnedHud) _pinnedHud?.CancelInteraction();

        int idx = Array.IndexOf(_zOrder, id);
        if (idx < 0 || idx == _zOrder.Length - 1)
            return;

        for (int i = idx; i < _zOrder.Length - 1; i++)
            _zOrder[i] = _zOrder[i + 1];
        _zOrder[^1] = id;
    }

    private static bool IsPointOverWindow(WindowId id, Point mouse) => id switch
    {
        WindowId.Inspector => _inspector?.IsPointOverUI(mouse) == true,
        WindowId.Sidebar => _sidebar?.IsPointOverUI(mouse) == true,
        WindowId.PinnedHud => _pinnedHud?.IsPointOverUI(mouse) == true,
        _ => false
    };

    public override void UpdateUI(GameTime gameTime)
    {
        if (Main.dedServ || Main.gameMenu)
            return;

        float dt = (float)gameTime.ElapsedGameTime.TotalSeconds;
        UIButtonHelper.UpdateMouseInputState();

        int prevScanVer = InventoryScanner.ScanVersion;
        InventoryScanner.Update(dt);
        if (InventoryScanner.ScanVersion != prevScanVer)
        {
            _sidebar?.MarkDirty();
        }

        // Handle Escape closing modal inspector before closing vanilla inventory
        if (!IsAnyTextInputFocused && Main.keyState.IsKeyDown(Keys.Escape) && !Main.oldKeyState.IsKeyDown(Keys.Escape))
        {
            if (_inspector?.HandleEscapeKey() == true)
            {
                Main.LocalPlayer.releaseInventory = false;
            }
        }

        Point mouse = new(Main.mouseX, Main.mouseY);

        // Click-to-focus Z-order promotion
        if (UIButtonHelper.JustLeftClicked || UIButtonHelper.JustRightClicked)
        {
            for (int i = _zOrder.Length - 1; i >= 0; i--)
            {
                WindowId candidate = _zOrder[i];
                if (IsPointOverWindow(candidate, mouse))
                {
                    BringToFront(candidate);
                    if (candidate != WindowId.Sidebar)
                        _sidebar?.UnfocusSearch();
                    break;
                }
            }
        }

        WindowId frontmostVisible = _zOrder[^1];
        for (int i = _zOrder.Length - 1; i >= 0; i--)
        {
            WindowId w = _zOrder[i];
            bool visible = w switch
            {
                WindowId.Inspector => _inspector?.IsOpen == true,
                WindowId.Sidebar => _sidebar?.IsExpandedAndVisible == true,
                WindowId.PinnedHud => _pinnedHud?.IsVisibleOnScreen == true,
                _ => false
            };
            if (visible)
            {
                frontmostVisible = w;
                break;
            }
        }

        if (_inspector != null) _inspector.IsFocusedWindow = frontmostVisible == WindowId.Inspector && _inspector.IsOpen;
        if (_sidebar != null) _sidebar.IsFocusedWindow = frontmostVisible == WindowId.Sidebar && _sidebar.IsExpandedAndVisible;
        if (_pinnedHud != null) _pinnedHud.IsFocusedWindow = frontmostVisible == WindowId.PinnedHud && _pinnedHud.IsVisibleOnScreen;

        // Update windows front-to-back; if an upper window covers the cursor, mask mouse position for underlying windows
        bool cursorOccluded = false;
        int realMouseX = Main.mouseX;
        int realMouseY = Main.mouseY;

        for (int i = _zOrder.Length - 1; i >= 0; i--)
        {
            WindowId id = _zOrder[i];
            if (cursorOccluded)
            {
                Main.mouseX = -10000;
                Main.mouseY = -10000;
            }

            bool overThis = id switch
            {
                WindowId.Inspector => _inspector?.Update(dt) == true,
                WindowId.Sidebar => _sidebar?.Update(dt) == true,
                WindowId.PinnedHud => _pinnedHud?.Update(dt) == true,
                _ => false
            };

            if (overThis)
                cursorOccluded = true;
        }

        Main.mouseX = realMouseX;
        Main.mouseY = realMouseY;

        bool currentlyFocusedText = IsAnyTextInputFocused;
        if (_wasAnyTextInputFocused && !currentlyFocusedText)
        {
            Main.blockInput = false;
        }
        _wasAnyTextInputFocused = currentlyFocusedText;

        if (IsAnyWindowInteracting || IsMouseOverAnyCraftFlowPanel(mouse))
        {
            Main.LocalPlayer.mouseInterface = true;
        }
    }

    public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
    {
        if (Main.dedServ)
            return;

        // 1. During normal gameplay (inventory & overlays closed), draw Pinned HUD right before Inventory layer
        int invIndex = layers.FindIndex(static l => l.Name.Equals("Vanilla: Inventory", StringComparison.Ordinal));
        if (invIndex >= 0)
        {
            layers.Insert(invIndex, new LegacyGameInterfaceLayer(
                "CraftFlow: Gameplay HUD",
                delegate
                {
                    if (!Main.gameMenu)
                    {
                        HoverCaptureSystem.BeginDrawPass();
                        bool anyOverlayOpen = Main.playerInventory || (_sidebar?.ShouldBeActive() == true) || (_inspector?.IsOpen == true);
                        if (!anyOverlayOpen)
                        {
                            Point mouse = new(Main.mouseX, Main.mouseY);
                            if (_pinnedHud?.IsPointOverUI(mouse) == true)
                                Main.LocalPlayer.mouseInterface = true;

                            HoverCaptureSystem.IsDrawingCraftFlowUI = true;
                            try
                            {
                                _pinnedHud?.Draw(Main.spriteBatch);
                            }
                            finally
                            {
                                HoverCaptureSystem.IsDrawingCraftFlowUI = false;
                            }
                        }
                    }
                    return true;
                },
                InterfaceScaleType.UI));
        }

        // 2. Unified Z-ordered window stack (drawn after Inventory/Chests, right before Mouse Text so tooltips render on top)
        int mouseTextIndex = layers.FindIndex(static l => l.Name.Equals("Vanilla: Mouse Text", StringComparison.Ordinal));
        int insertIdx = mouseTextIndex >= 0 ? mouseTextIndex : layers.Count;

        layers.Insert(insertIdx, new LegacyGameInterfaceLayer(
            "CraftFlow: Windows",
            delegate
            {
                if (!Main.gameMenu)
                {
                    if (Main.HoverItem != null && !Main.HoverItem.IsAir)
                        HoverCaptureSystem.NotifyVanillaTooltipHover(Main.HoverItem.type);

                    bool anyOverlayOpen = Main.playerInventory || (_sidebar?.ShouldBeActive() == true) || (_inspector?.IsOpen == true);
                    int realMouseX = Main.mouseX;
                    int realMouseY = Main.mouseY;
                    Point realMouse = new(realMouseX, realMouseY);

                    if (IsAnyWindowInteracting || IsMouseOverAnyCraftFlowPanel(realMouse))
                    {
                        Main.LocalPlayer.mouseInterface = true;
                    }

                    // Determine highest Z-index window under cursor so lower windows don't show hover highlights through it
                    int topHoveredIdx = -1;
                    for (int i = _zOrder.Length - 1; i >= 0; i--)
                    {
                        if (_zOrder[i] == WindowId.PinnedHud && !anyOverlayOpen)
                            continue;
                        if (IsPointOverWindow(_zOrder[i], realMouse))
                        {
                            topHoveredIdx = i;
                            break;
                        }
                    }

                    HoverCaptureSystem.IsDrawingCraftFlowUI = true;
                    try
                    {
                        for (int i = 0; i < _zOrder.Length; i++)
                        {
                            bool occludedByUpper = topHoveredIdx > i;
                            Main.mouseX = occludedByUpper ? -10000 : realMouseX;
                            Main.mouseY = occludedByUpper ? -10000 : realMouseY;

                            switch (_zOrder[i])
                            {
                                case WindowId.PinnedHud:
                                    if (anyOverlayOpen)
                                        _pinnedHud?.Draw(Main.spriteBatch);
                                    break;

                                case WindowId.Sidebar:
                                    _sidebar?.Draw(Main.spriteBatch);
                                    break;

                                case WindowId.Inspector:
                                    _inspector?.Draw(Main.spriteBatch);
                                    break;
                            }
                        }
                    }
                    finally
                    {
                        HoverCaptureSystem.IsDrawingCraftFlowUI = false;
                        Main.mouseX = realMouseX;
                        Main.mouseY = realMouseY;
                    }

                    HoverCaptureSystem.ApplyDeferredTooltips(Main.spriteBatch);
                    HoverCaptureSystem.EndDrawPass();
                }
                return true;
            },
            InterfaceScaleType.UI));
    }

    private static bool IsMouseOverAnyCraftFlowPanel(Point mouse)
    {
        if (_inspector?.IsPointOverUI(mouse) == true)
            return true;
        if (_sidebar?.IsPointOverUI(mouse) == true)
            return true;
        if (_pinnedHud?.IsPointOverUI(mouse) == true)
            return true;
        return false;
    }
}
