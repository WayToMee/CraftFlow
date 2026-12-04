#nullable enable
using System.Collections.Generic;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using CraftFlow.Common.Systems;
using CraftFlow.Core.Tracking;
using CraftFlow.UI.Theme;

namespace CraftFlow.Common.Players;

public sealed class CraftFlowPlayer : ModPlayer
{
    private readonly Dictionary<Point16, Dictionary<int, int>> _multiplayerChestCache = new(16);
    private int _lastObservedChestIndex = -1;
    private int _chestSnapshotTimer;

    private bool _prevXButton1;
    private bool _prevXButton2;

    public IReadOnlyDictionary<Point16, Dictionary<int, int>> MultiplayerChestCache => _multiplayerChestCache;

    public override void OnEnterWorld()
    {
        _multiplayerChestCache.Clear();
        _lastObservedChestIndex = -1;
        UIManagerSystem.NotifyWorldEntered();
    }

    public override void SaveData(TagCompound tag)
    {
        if (Player.whoAmI == Main.myPlayer)
        {
            PinManager.SaveData(tag);
        }
    }

    public override void LoadData(TagCompound tag)
    {
        PinManager.LoadData(tag);
    }

    public override void PostUpdate()
    {
        if (Player.whoAmI != Main.myPlayer || Main.dedServ)
            return;

        // Snapshot opened world chest in Multiplayer so nearby material counts stay accurate
        int currentChest = Player.chest;
        if (currentChest >= 0 && currentChest < Main.maxChests)
        {
            _chestSnapshotTimer++;
            if (currentChest != _lastObservedChestIndex || _chestSnapshotTimer >= 20)
            {
                _chestSnapshotTimer = 0;
                SnapshotWorldChest(currentChest);
            }
        }
        else if (_lastObservedChestIndex >= 0 && _lastObservedChestIndex < Main.maxChests)
        {
            SnapshotWorldChest(_lastObservedChestIndex);
        }

        _lastObservedChestIndex = currentChest;
    }

    private void SnapshotWorldChest(int chestIndex)
    {
        Chest? chest = Main.chest[chestIndex];
        if (chest?.item == null)
            return;

        Point16 key = new(chest.x, chest.y);
        if (!_multiplayerChestCache.TryGetValue(key, out Dictionary<int, int>? counts))
        {
            counts = new Dictionary<int, int>(40);
            _multiplayerChestCache[key] = counts;
        }
        else
        {
            counts.Clear();
        }

        for (int i = 0; i < chest.item.Length; i++)
        {
            Item it = chest.item[i];
            if (it != null && !it.IsAir && it.stack > 0)
            {
                counts[it.type] = counts.TryGetValue(it.type, out int prev) ? prev + it.stack : it.stack;
            }
        }
    }

    public override void ProcessTriggers(TriggersSet triggersSet)
    {
        if (Player.whoAmI != Main.myPlayer || Main.dedServ)
            return;

        // Do not trigger hotkeys while typing in chat or in our own search input
        if (Main.drawingPlayerChat || Main.editSign || Main.editChest || UIManagerSystem.IsAnyTextInputFocused)
            return;

        int hoveredItem = HoverCaptureSystem.ActiveHoveredItemId;

        if (CraftFlowMod.ShowRecipesKeybind?.JustPressed == true && hoveredItem > ItemID.None)
        {
            UIManagerSystem.OpenInspector(hoveredItem, openUses: false);
        }
        else if (CraftFlowMod.ShowUsesKeybind?.JustPressed == true && hoveredItem > ItemID.None)
        {
            UIManagerSystem.OpenInspector(hoveredItem, openUses: true);
        }
        else if (CraftFlowMod.PinItemKeybind?.JustPressed == true && hoveredItem > ItemID.None)
        {
            UISoundHelper.PlayPin();
            bool shift = Main.keyState.IsKeyDown(Keys.LeftShift) || Main.keyState.IsKeyDown(Keys.RightShift);
            if (shift)
                PinManager.ToggleBookmark(hoveredItem);
            else
                PinManager.TogglePin(hoveredItem, 1);
        }
        else if (CraftFlowMod.ToggleSidebarKeybind?.JustPressed == true)
        {
            UIManagerSystem.ToggleSidebar();
        }
        else if (CraftFlowMod.NavigateBackKeybind?.JustPressed == true)
        {
            UIManagerSystem.NavigateHistoryBack();
        }
        else if (CraftFlowMod.NavigateForwardKeybind?.JustPressed == true)
        {
            UIManagerSystem.NavigateHistoryForward();
        }

        // Mouse4 / Mouse5 browser-style history navigation when Inspector is open
        MouseState ms = Mouse.GetState();
        bool x1 = ms.XButton1 == ButtonState.Pressed;
        bool x2 = ms.XButton2 == ButtonState.Pressed;

        if (x1 && !_prevXButton1)
            UIManagerSystem.NavigateHistoryBack();
        if (x2 && !_prevXButton2)
            UIManagerSystem.NavigateHistoryForward();

        _prevXButton1 = x1;
        _prevXButton2 = x2;
    }
}
