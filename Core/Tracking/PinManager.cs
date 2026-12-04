#nullable enable
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace CraftFlow.Core.Tracking;

public sealed class PinnedTargetEntry
{
    public int ItemId { get; }
    public int TargetQuantity { get; set; }
    public bool WasCompleted { get; set; }
    public float CompletionFlashTimer { get; set; }

    public PinnedTargetEntry(int itemId, int targetQuantity = 1)
    {
        ItemId = itemId;
        TargetQuantity = Math.Clamp(targetQuantity, 1, 9999);
    }
}

public static class PinManager
{
    private static readonly List<int> _bookmarkOrder = new(32);
    private static readonly HashSet<int> _bookmarkSet = new(32);

    private static readonly List<PinnedTargetEntry> _pinnedTargets = new(8);
    private static readonly HashSet<int> _pinnedSet = new(8);

    private static readonly Dictionary<int, int> _recipeChoiceOverrides = new(64);
    private static readonly Dictionary<int, int> _recipeGroupItemOverrides = new(32);
    private static readonly HashSet<int> _prunedItemIds = new(64);

    public static bool HasCustomSidebarPos { get; private set; }
    public static Vector2 CustomSidebarPos { get; private set; }
    public static bool HasCustomSidebarSize { get; private set; }
    public static Point CustomSidebarSize { get; private set; }

    public static bool HasCustomInspectorPos { get; private set; }
    public static Vector2 CustomInspectorPos { get; private set; }
    public static bool HasCustomInspectorSize { get; private set; }
    public static Point CustomInspectorSize { get; private set; }

    public static bool HasCustomHudPos { get; private set; }
    public static Vector2 CustomHudPos { get; private set; }

    public static event Action? OnStateChanged;

    public static IReadOnlyList<int> Bookmarks => _bookmarkOrder;
    public static HashSet<int> BookmarkSet => _bookmarkSet;

    public static IReadOnlyList<PinnedTargetEntry> PinnedTargets => _pinnedTargets;
    public static HashSet<int> PinnedSet => _pinnedSet;

    public static IReadOnlyDictionary<int, int> RecipeChoiceOverrides => _recipeChoiceOverrides;
    public static IReadOnlyDictionary<int, int> RecipeGroupItemOverrides => _recipeGroupItemOverrides;
    public static HashSet<int> PrunedItemIds => _prunedItemIds;

    public static void SetCustomSidebarPosition(Vector2 pos)
    {
        HasCustomSidebarPos = true;
        CustomSidebarPos = pos;
    }

    public static void SetCustomSidebarSize(Point size)
    {
        HasCustomSidebarSize = true;
        CustomSidebarSize = size;
    }

    public static void ResetCustomSidebarPosition()
    {
        HasCustomSidebarPos = false;
        CustomSidebarPos = Vector2.Zero;
        HasCustomSidebarSize = false;
        CustomSidebarSize = Point.Zero;
    }

    public static void SetCustomInspectorPosition(Vector2 pos)
    {
        HasCustomInspectorPos = true;
        CustomInspectorPos = pos;
    }

    public static void SetCustomInspectorSize(Point size)
    {
        HasCustomInspectorSize = true;
        CustomInspectorSize = size;
    }

    public static void ResetCustomInspectorPosition()
    {
        HasCustomInspectorPos = false;
        CustomInspectorPos = Vector2.Zero;
        HasCustomInspectorSize = false;
        CustomInspectorSize = Point.Zero;
    }

    public static void SetCustomHudPosition(Vector2 pos)
    {
        HasCustomHudPos = true;
        CustomHudPos = pos;
    }

    public static void ResetCustomHudPosition()
    {
        HasCustomHudPos = false;
        CustomHudPos = Vector2.Zero;
    }

    public static bool IsBookmarked(int itemId) => _bookmarkSet.Contains(itemId);
    public static bool IsPinned(int itemId) => _pinnedSet.Contains(itemId);
    public static bool IsPruned(int itemId) => _prunedItemIds.Contains(itemId);

    public static void ToggleBookmark(int itemId)
    {
        if (itemId <= ItemID.None)
            return;

        if (_bookmarkSet.Remove(itemId))
        {
            _bookmarkOrder.Remove(itemId);
        }
        else
        {
            _bookmarkSet.Add(itemId);
            _bookmarkOrder.Add(itemId);
        }
        OnStateChanged?.Invoke();
    }

    public static void TogglePin(int itemId, int defaultQuantity = 1)
    {
        if (itemId <= ItemID.None)
            return;

        if (_pinnedSet.Contains(itemId))
        {
            Unpin(itemId);
        }
        else
        {
            Pin(itemId, defaultQuantity);
        }
    }

    public static void Pin(int itemId, int quantity = 1)
    {
        if (itemId <= ItemID.None)
            return;

        for (int i = 0; i < _pinnedTargets.Count; i++)
        {
            if (_pinnedTargets[i].ItemId == itemId)
            {
                _pinnedTargets[i].TargetQuantity = Math.Clamp(quantity, 1, 9999);
                OnStateChanged?.Invoke();
                return;
            }
        }

        _pinnedTargets.Add(new PinnedTargetEntry(itemId, quantity));
        _pinnedSet.Add(itemId);
        OnStateChanged?.Invoke();
    }

    public static void Unpin(int itemId)
    {
        if (!_pinnedSet.Remove(itemId))
            return;

        for (int i = _pinnedTargets.Count - 1; i >= 0; i--)
        {
            if (_pinnedTargets[i].ItemId == itemId)
                _pinnedTargets.RemoveAt(i);
        }
        OnStateChanged?.Invoke();
    }

    public static void ClearAllPins()
    {
        if (_pinnedTargets.Count == 0)
            return;

        _pinnedTargets.Clear();
        _pinnedSet.Clear();
        OnStateChanged?.Invoke();
    }

    public static void AdjustPinQuantity(int itemId, int delta)
    {
        for (int i = 0; i < _pinnedTargets.Count; i++)
        {
            if (_pinnedTargets[i].ItemId == itemId)
            {
                int next = Math.Clamp(_pinnedTargets[i].TargetQuantity + delta, 1, 9999);
                if (next != _pinnedTargets[i].TargetQuantity)
                {
                    _pinnedTargets[i].TargetQuantity = next;
                    _pinnedTargets[i].WasCompleted = false;
                    OnStateChanged?.Invoke();
                }
                return;
            }
        }
    }

    public static int GetRecipeChoiceOffset(int itemId)
        => _recipeChoiceOverrides.TryGetValue(itemId, out int idx) ? idx : -1;

    public static void SetRecipeChoiceOffset(int itemId, int choiceIndex)
    {
        if (itemId <= ItemID.None)
            return;

        _recipeChoiceOverrides[itemId] = Math.Max(0, choiceIndex);
        OnStateChanged?.Invoke();
    }

    public static int GetRecipeGroupOverride(int groupId)
        => _recipeGroupItemOverrides.TryGetValue(groupId, out int itemId) ? itemId : ItemID.None;

    public static void CycleRecipeGroupOverride(int groupId, RecipeGroup group)
    {
        if (group?.ValidItems == null || group.ValidItems.Count == 0)
            return;

        List<int> sorted = new(group.ValidItems);
        sorted.Sort();

        int current = GetRecipeGroupOverride(groupId);
        if (current <= ItemID.None)
        {
            _recipeGroupItemOverrides[groupId] = sorted[0];
        }
        else
        {
            int idx = sorted.IndexOf(current);
            if (idx < 0 || idx + 1 >= sorted.Count)
                _recipeGroupItemOverrides.Remove(groupId); // Back to "Any"
            else
                _recipeGroupItemOverrides[groupId] = sorted[idx + 1];
        }

        OnStateChanged?.Invoke();
    }

    public static void TogglePruned(int itemId)
    {
        if (itemId <= ItemID.None)
            return;

        if (!_prunedItemIds.Remove(itemId))
            _prunedItemIds.Add(itemId);

        OnStateChanged?.Invoke();
    }

    public static void ClearPruned()
    {
        if (_prunedItemIds.Count == 0)
            return;

        _prunedItemIds.Clear();
        OnStateChanged?.Invoke();
    }

    public static void ClearAllRuntimeData()
    {
        _bookmarkOrder.Clear();
        _bookmarkSet.Clear();
        _pinnedTargets.Clear();
        _pinnedSet.Clear();
        _recipeChoiceOverrides.Clear();
        _recipeGroupItemOverrides.Clear();
        _prunedItemIds.Clear();
        HasCustomSidebarPos = false;
        HasCustomSidebarSize = false;
        HasCustomInspectorPos = false;
        HasCustomInspectorSize = false;
        HasCustomHudPos = false;
    }

    public static void UnloadAllStaticEvents()
    {
        ClearAllRuntimeData();
        OnStateChanged = null;
    }

    public static void SaveData(TagCompound tag)
    {
        List<string> bookmarkKeys = new(_bookmarkOrder.Count);
        for (int i = 0; i < _bookmarkOrder.Count; i++)
        {
            string? key = SerializeItemKey(_bookmarkOrder[i]);
            if (key != null)
                bookmarkKeys.Add(key);
        }
        tag["Bookmarks"] = bookmarkKeys;

        List<TagCompound> pinTags = new(_pinnedTargets.Count);
        for (int i = 0; i < _pinnedTargets.Count; i++)
        {
            PinnedTargetEntry p = _pinnedTargets[i];
            string? key = SerializeItemKey(p.ItemId);
            if (key != null)
            {
                pinTags.Add(new TagCompound
                {
                    ["Key"] = key,
                    ["Qty"] = p.TargetQuantity
                });
            }
        }
        tag["PinnedTargets"] = pinTags;

        List<string> prunedKeys = new(_prunedItemIds.Count);
        foreach (int id in _prunedItemIds)
        {
            string? key = SerializeItemKey(id);
            if (key != null)
                prunedKeys.Add(key);
        }
        tag["PrunedItems"] = prunedKeys;

        if (HasCustomSidebarPos)
        {
            tag["SidebarPosX"] = CustomSidebarPos.X;
            tag["SidebarPosY"] = CustomSidebarPos.Y;
        }

        if (HasCustomSidebarSize)
        {
            tag["SidebarSizeW"] = CustomSidebarSize.X;
            tag["SidebarSizeH"] = CustomSidebarSize.Y;
        }

        if (HasCustomInspectorPos)
        {
            tag["InspectorPosX"] = CustomInspectorPos.X;
            tag["InspectorPosY"] = CustomInspectorPos.Y;
        }

        if (HasCustomInspectorSize)
        {
            tag["InspectorSizeW"] = CustomInspectorSize.X;
            tag["InspectorSizeH"] = CustomInspectorSize.Y;
        }

        if (HasCustomHudPos)
        {
            tag["HudPosX"] = CustomHudPos.X;
            tag["HudPosY"] = CustomHudPos.Y;
        }
    }

    public static void LoadData(TagCompound tag)
    {
        ClearAllRuntimeData();

        if (tag.ContainsKey("Bookmarks"))
        {
            IList<string> keys = tag.GetList<string>("Bookmarks");
            for (int i = 0; i < keys.Count; i++)
            {
                int id = DeserializeItemKey(keys[i]);
                if (id > ItemID.None && _bookmarkSet.Add(id))
                    _bookmarkOrder.Add(id);
            }
        }

        if (tag.ContainsKey("PinnedTargets"))
        {
            IList<TagCompound> pinTags = tag.GetList<TagCompound>("PinnedTargets");
            for (int i = 0; i < pinTags.Count; i++)
            {
                TagCompound pt = pinTags[i];
                string key = pt.GetString("Key");
                int qty = pt.ContainsKey("Qty") ? pt.GetInt("Qty") : 1;
                int id = DeserializeItemKey(key);
                if (id > ItemID.None && _pinnedSet.Add(id))
                {
                    _pinnedTargets.Add(new PinnedTargetEntry(id, qty));
                }
            }
        }

        if (tag.ContainsKey("PrunedItems"))
        {
            IList<string> keys = tag.GetList<string>("PrunedItems");
            for (int i = 0; i < keys.Count; i++)
            {
                int id = DeserializeItemKey(keys[i]);
                if (id > ItemID.None)
                    _prunedItemIds.Add(id);
            }
        }

        if (tag.ContainsKey("SidebarPosX") && tag.ContainsKey("SidebarPosY"))
        {
            HasCustomSidebarPos = true;
            CustomSidebarPos = new Vector2(tag.GetFloat("SidebarPosX"), tag.GetFloat("SidebarPosY"));
        }

        if (tag.ContainsKey("SidebarSizeW") && tag.ContainsKey("SidebarSizeH"))
        {
            HasCustomSidebarSize = true;
            CustomSidebarSize = new Point(tag.GetInt("SidebarSizeW"), tag.GetInt("SidebarSizeH"));
        }

        if (tag.ContainsKey("InspectorPosX") && tag.ContainsKey("InspectorPosY"))
        {
            HasCustomInspectorPos = true;
            CustomInspectorPos = new Vector2(tag.GetFloat("InspectorPosX"), tag.GetFloat("InspectorPosY"));
        }

        if (tag.ContainsKey("InspectorSizeW") && tag.ContainsKey("InspectorSizeH"))
        {
            HasCustomInspectorSize = true;
            CustomInspectorSize = new Point(tag.GetInt("InspectorSizeW"), tag.GetInt("InspectorSizeH"));
        }

        if (tag.ContainsKey("HudPosX") && tag.ContainsKey("HudPosY"))
        {
            HasCustomHudPos = true;
            CustomHudPos = new Vector2(tag.GetFloat("HudPosX"), tag.GetFloat("HudPosY"));
        }

        OnStateChanged?.Invoke();
    }

    private static string? SerializeItemKey(int itemId)
    {
        if (itemId <= ItemID.None)
            return null;

        if (itemId < ItemID.Count)
        {
            return ItemID.Search.TryGetName(itemId, out string? vName)
                ? $"Terraria/{vName}"
                : $"VanillaId:{itemId}";
        }

        if (ContentSamples.ItemsByType.TryGetValue(itemId, out Item? sample) && sample?.ModItem != null)
            return sample.ModItem.FullName;

        return null;
    }

    private static int DeserializeItemKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return ItemID.None;

        if (key.StartsWith("VanillaId:", StringComparison.Ordinal))
        {
            if (int.TryParse(key.AsSpan("VanillaId:".Length), out int id) && id > 0 && id < ItemID.Count)
                return id;
            return ItemID.None;
        }

        if (key.StartsWith("Terraria/", StringComparison.Ordinal))
        {
            string name = key["Terraria/".Length..];
            if (ItemID.Search.TryGetId(name, out int vId))
                return vId;
            return ItemID.None;
        }

        if (ModContent.TryFind(key, out ModItem? modItem) && modItem != null)
            return modItem.Type;

        return ItemID.None;
    }
}
