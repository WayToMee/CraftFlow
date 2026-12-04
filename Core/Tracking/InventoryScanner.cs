#nullable enable
using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.Localization;
using CraftFlow.Common.Configs;
using CraftFlow.Common.Players;
using CraftFlow.Core.Indexing;
using CraftFlow.Core.Integration;

namespace CraftFlow.Core.Tracking;

public enum StorageSourceKind : byte
{
    Inventory,
    PersonalBank,
    WorldChest,
    MagicStorage
}

public readonly struct StorageLocationEntry
{
    public readonly StorageSourceKind Kind;
    public readonly string Label;
    public readonly int Count;
    public readonly Point16 ChestTilePos; // Non-zero when Kind == WorldChest

    public StorageLocationEntry(StorageSourceKind kind, string label, int count, Point16 chestTilePos = default)
    {
        Kind = kind;
        Label = label;
        Count = count;
        ChestTilePos = chestTilePos;
    }
}

public static class InventoryScanner
{
    private const float ScanIntervalSeconds = 0.36f;

    private static readonly Dictionary<int, int> _ownedCounts = new(512);
    private static readonly Dictionary<int, int> _previousCounts = new(512);
    private static readonly HashSet<int> _ownedItemIds = new(512);
    private static readonly HashSet<int> _craftableItemIds = new(512);
    private static readonly HashSet<int> _magicStorageStationTiles = new(64);
    private static readonly List<StorageLocationEntry> _tooltipLocationScratch = new(8);

    private static bool _msWater;
    private static bool _msLava;
    private static bool _msHoney;

    private static float _timer;
    private static int _lastStationHash;

    public static int ScanVersion { get; private set; } = 1;
    public static bool UsingCachedMultiplayerChests { get; private set; }
    public static bool MagicStorageLinked { get; private set; }

    public static HashSet<int> OwnedItemIds => _ownedItemIds;
    public static HashSet<int> CraftableItemIds => _craftableItemIds;

    public static int GetOwnedCount(int itemId)
        => _ownedCounts.TryGetValue(itemId, out int count) ? count : 0;

    public static bool IsStationTileAvailable(int tileId)
    {
        if (tileId < 0)
            return true;

        Player? p = Main.LocalPlayer;
        if (p?.adjTile != null && tileId < p.adjTile.Length && p.adjTile[tileId])
            return true;

        return _magicStorageStationTiles.Contains(tileId);
    }

    public static bool IsVanillaDirectlyCraftableNow(int resultItemId, out int availableRecipeSlot)
    {
        availableRecipeSlot = -1;
        int numAvail = Math.Min(Main.numAvailableRecipes, Main.availableRecipe.Length);
        for (int i = 0; i < numAvail; i++)
        {
            int rIdx = Main.availableRecipe[i];
            if (rIdx >= 0 && rIdx < Main.recipe.Length)
            {
                Recipe? r = Main.recipe[rIdx];
                if (r?.createItem != null && r.createItem.type == resultItemId)
                {
                    availableRecipeSlot = i;
                    return true;
                }
            }
        }
        return false;
    }

    public static bool TryFocusVanillaRecipe(int resultItemId)
    {
        if (!IsVanillaDirectlyCraftableNow(resultItemId, out int availSlot))
            return false;

        if (!Main.playerInventory)
            Main.playerInventory = true;

        Main.focusRecipe = availSlot;
        Main.recFastScroll = true;
        return true;
    }

    public static void Clear()
    {
        _ownedCounts.Clear();
        _previousCounts.Clear();
        _ownedItemIds.Clear();
        _craftableItemIds.Clear();
        _magicStorageStationTiles.Clear();
        _msWater = false;
        _msLava = false;
        _msHoney = false;
        _timer = 0f;
        _lastStationHash = 0;
        UsingCachedMultiplayerChests = false;
        MagicStorageLinked = false;
        MagicStorageBridge.Reset();
    }

    public static void ForceScanNow()
    {
        _timer = ScanIntervalSeconds + 1f;
    }

    public static void Update(float deltaTime)
    {
        _timer += deltaTime;
        if (_timer < ScanIntervalSeconds)
            return;

        _timer = 0f;
        PerformScan();
    }

    /// <summary>
    /// Lazily computes exact storage locations for a single item (or group of items) ONLY on hover/ping demand.
    /// Zero allocation/CPU overhead during normal gameplay frames.
    /// </summary>
    public static void QueryItemLocations(int itemId, int[]? groupValidIds, List<StorageLocationEntry> resultsOut)
    {
        resultsOut.Clear();
        Player? player = Main.LocalPlayer;
        if (player == null || !player.active || itemId <= ItemID.None)
            return;

        ClientConfig cfg = ClientConfig.Instance;

        bool Matches(int type)
        {
            if (groupValidIds is { Length: > 0 })
            {
                for (int i = 0; i < groupValidIds.Length; i++)
                {
                    if (groupValidIds[i] == type)
                        return true;
                }
                return false;
            }
            return type == itemId;
        }

        int CountArray(Item[]? arr, int limit = int.MaxValue)
        {
            if (arr == null) return 0;
            int sum = 0;
            int max = Math.Min(arr.Length, limit);
            for (int i = 0; i < max; i++)
            {
                Item it = arr[i];
                if (it != null && !it.IsAir && it.stack > 0 && Matches(it.type))
                    sum += it.stack;
            }
            return sum;
        }

        // 1. Player Inventory
        int invCount = CountArray(player.inventory, 58);
        if (Main.mouseItem != null && !Main.mouseItem.IsAir && Matches(Main.mouseItem.type))
            invCount += Main.mouseItem.stack;

        if (invCount > 0)
        {
            resultsOut.Add(new StorageLocationEntry(
                StorageSourceKind.Inventory,
                Language.GetTextValue("Mods.CraftFlow.UI.Locator.Inventory"),
                invCount));
        }

        // 2. Personal Banks
        if (cfg.ScanPersonalBanks)
        {
            int b1 = CountArray(player.bank?.item);
            if (b1 > 0)
                resultsOut.Add(new StorageLocationEntry(StorageSourceKind.PersonalBank, Lang.GetItemNameValue(ItemID.PiggyBank), b1));

            int b2 = CountArray(player.bank2?.item);
            if (b2 > 0)
                resultsOut.Add(new StorageLocationEntry(StorageSourceKind.PersonalBank, Lang.GetItemNameValue(ItemID.Safe), b2));

            int b3 = CountArray(player.bank3?.item);
            if (b3 > 0)
                resultsOut.Add(new StorageLocationEntry(StorageSourceKind.PersonalBank, Lang.GetItemNameValue(ItemID.DefendersForge), b3));

            bool scanVoid = cfg.AlwaysScanVoidVault || player.IsVoidVaultEnabled || HasVoidBagInInventory(player);
            if (scanVoid)
            {
                int b4 = CountArray(player.bank4?.item);
                if (b4 > 0)
                    resultsOut.Add(new StorageLocationEntry(StorageSourceKind.PersonalBank, Lang.GetItemNameValue(ItemID.VoidVault), b4));
            }
        }

        // 3. Nearby World Chests
        float radiusPixels = Math.Clamp(cfg.NearbyChestRadiusTiles, 10, 120) * 16f;
        float radiusSq = radiusPixels * radiusPixels;

        if (cfg.ScanNearbyChests)
        {
            if (Main.netMode == NetmodeID.SinglePlayer)
            {
                for (int c = 0; c < Main.maxChests; c++)
                {
                    Chest? chest = Main.chest[c];
                    if (chest?.item == null)
                        continue;

                    Vector2 chestWorld = new(chest.x * 16f + 16f, chest.y * 16f + 16f);
                    float distSq = Vector2.DistanceSquared(player.Center, chestWorld);
                    if (distSq > radiusSq)
                        continue;

                    int count = CountArray(chest.item);
                    if (count > 0)
                    {
                        string label = FormatChestLabel(chest.name, player.Center, chestWorld);
                        resultsOut.Add(new StorageLocationEntry(StorageSourceKind.WorldChest, label, count, new Point16(chest.x, chest.y)));
                    }
                }
            }
            else if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                if (player.chest >= 0 && player.chest < Main.maxChests && Main.chest[player.chest]?.item != null)
                {
                    Chest openChest = Main.chest[player.chest];
                    int count = CountArray(openChest.item);
                    if (count > 0)
                    {
                        Vector2 chestWorld = new(openChest.x * 16f + 16f, openChest.y * 16f + 16f);
                        string label = FormatChestLabel(openChest.name, player.Center, chestWorld);
                        resultsOut.Add(new StorageLocationEntry(StorageSourceKind.WorldChest, label, count, new Point16(openChest.x, openChest.y)));
                    }
                }

                CraftFlowPlayer modPlayer = player.GetModPlayer<CraftFlowPlayer>();
                foreach ((Point16 pos, Dictionary<int, int> cachedItems) in modPlayer.MultiplayerChestCache)
                {
                    if (player.chest >= 0 && player.chest < Main.maxChests &&
                        Main.chest[player.chest] != null &&
                        Main.chest[player.chest].x == pos.X &&
                        Main.chest[player.chest].y == pos.Y)
                    {
                        continue;
                    }

                    Vector2 chestWorld = new(pos.X * 16f + 16f, pos.Y * 16f + 16f);
                    if (Vector2.DistanceSquared(player.Center, chestWorld) > radiusSq)
                        continue;

                    int sum = 0;
                    if (groupValidIds is { Length: > 0 })
                    {
                        for (int i = 0; i < groupValidIds.Length; i++)
                        {
                            if (cachedItems.TryGetValue(groupValidIds[i], out int cVal))
                                sum += cVal;
                        }
                    }
                    else if (cachedItems.TryGetValue(itemId, out int cVal))
                    {
                        sum = cVal;
                    }

                    if (sum > 0)
                    {
                        string label = FormatChestLabel(null, player.Center, chestWorld);
                        resultsOut.Add(new StorageLocationEntry(StorageSourceKind.WorldChest, label, sum, pos));
                    }
                }
            }
        }

        // 4. Magic Storage
        if (cfg.EnableMagicStorageIntegration && MagicStorageLinked)
        {
            int msSum = 0;
            float msRadius = MathF.Max(radiusPixels, 45f * 16f);
            if (groupValidIds is { Length: > 0 })
            {
                for (int i = 0; i < groupValidIds.Length; i++)
                    msSum += MagicStorageBridge.CountSingleItemInMagicStorage(player, msRadius, groupValidIds[i]);
            }
            else
            {
                msSum = MagicStorageBridge.CountSingleItemInMagicStorage(player, msRadius, itemId);
            }

            if (msSum > 0)
            {
                resultsOut.Add(new StorageLocationEntry(StorageSourceKind.MagicStorage, "Magic Storage", msSum));
            }
        }
    }

    public static string BuildCompactLocationSummary(int itemId, int[]? groupValidIds = null)
    {
        QueryItemLocations(itemId, groupValidIds, _tooltipLocationScratch);
        if (_tooltipLocationScratch.Count == 0)
            return string.Empty;

        StringBuilder sb = new(96);
        int shown = Math.Min(3, _tooltipLocationScratch.Count);
        for (int i = 0; i < shown; i++)
        {
            if (i > 0)
                sb.Append(" • ");
            StorageLocationEntry loc = _tooltipLocationScratch[i];
            sb.Append(loc.Label).Append(": ").Append(loc.Count);
        }

        if (_tooltipLocationScratch.Count > shown)
        {
            sb.Append($" (+{_tooltipLocationScratch.Count - shown})");
        }

        bool hasChest = false;
        for (int i = 0; i < _tooltipLocationScratch.Count; i++)
        {
            if (_tooltipLocationScratch[i].Kind == StorageSourceKind.WorldChest)
            {
                hasChest = true;
                break;
            }
        }

        if (hasChest)
        {
            sb.Append("  ").Append(Language.GetTextValue("Mods.CraftFlow.UI.Locator.PingHintShort"));
        }

        return sb.ToString();
    }

    private static string FormatChestLabel(string? customName, Vector2 playerCenter, Vector2 chestCenter)
    {
        Vector2 delta = chestCenter - playerCenter;
        int tilesDist = (int)MathF.Round(delta.Length() / 16f);
        string dirArrow = GetDirectionArrow(delta);
        string baseTitle = !string.IsNullOrWhiteSpace(customName)
            ? $"«{customName.Trim()}»"
            : Language.GetTextValue("Mods.CraftFlow.UI.Locator.Chest");

        return tilesDist <= 2
            ? baseTitle
            : $"{baseTitle} ({tilesDist}m {dirArrow})";
    }

    private static string GetDirectionArrow(Vector2 delta)
    {
        if (delta.LengthSquared() < 64f)
            return "•";

        float angle = MathF.Atan2(delta.Y, delta.X); // -pi..pi (0 = East, pi/2 = South)
        int octant = (int)MathF.Round(8f * angle / (2f * MathF.PI) + 8f) % 8;
        return octant switch
        {
            0 => "→",
            1 => "↘",
            2 => "↓",
            3 => "↙",
            4 => "←",
            5 => "↖",
            6 => "↑",
            _ => "↗"
        };
    }

    private static void PerformScan()
    {
        Player? player = Main.LocalPlayer;
        if (player == null || !player.active)
            return;

        _previousCounts.Clear();
        foreach ((int k, int v) in _ownedCounts)
            _previousCounts[k] = v;

        _ownedCounts.Clear();
        _magicStorageStationTiles.Clear();
        _msWater = false;
        _msLava = false;
        _msHoney = false;
        UsingCachedMultiplayerChests = false;
        MagicStorageLinked = false;

        ClientConfig cfg = ClientConfig.Instance;

        // 1. Player main inventory + coins + ammo (slots 0..57)
        AccumulateItemArray(player.inventory, 58);

        if (Main.mouseItem != null && !Main.mouseItem.IsAir && Main.mouseItem.stack > 0)
        {
            AddCount(Main.mouseItem.type, Main.mouseItem.stack);
        }

        // 2. Personal Banks
        if (cfg.ScanPersonalBanks)
        {
            AccumulateItemArray(player.bank?.item);
            AccumulateItemArray(player.bank2?.item);
            AccumulateItemArray(player.bank3?.item);

            bool scanVoid = cfg.AlwaysScanVoidVault || player.IsVoidVaultEnabled || HasVoidBagInInventory(player);
            if (scanVoid)
            {
                AccumulateItemArray(player.bank4?.item);
            }
        }

        // 3. Nearby World Chests
        float radiusPixels = Math.Clamp(cfg.NearbyChestRadiusTiles, 10, 120) * 16f;
        float radiusSq = radiusPixels * radiusPixels;

        if (cfg.ScanNearbyChests)
        {
            if (Main.netMode == NetmodeID.SinglePlayer)
            {
                for (int c = 0; c < Main.maxChests; c++)
                {
                    Chest? chest = Main.chest[c];
                    if (chest?.item == null)
                        continue;

                    Vector2 chestWorld = new(chest.x * 16f + 16f, chest.y * 16f + 16f);
                    if (Vector2.DistanceSquared(player.Center, chestWorld) <= radiusSq)
                    {
                        AccumulateItemArray(chest.item);
                    }
                }
            }
            else if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                if (player.chest >= 0 && player.chest < Main.maxChests && Main.chest[player.chest]?.item != null)
                {
                    AccumulateItemArray(Main.chest[player.chest].item);
                }

                CraftFlowPlayer modPlayer = player.GetModPlayer<CraftFlowPlayer>();
                foreach ((Point16 pos, Dictionary<int, int> cachedItems) in modPlayer.MultiplayerChestCache)
                {
                    if (player.chest >= 0 && player.chest < Main.maxChests &&
                        Main.chest[player.chest] != null &&
                        Main.chest[player.chest].x == pos.X &&
                        Main.chest[player.chest].y == pos.Y)
                    {
                        continue;
                    }

                    Vector2 chestWorld = new(pos.X * 16f + 16f, pos.Y * 16f + 16f);
                    if (Vector2.DistanceSquared(player.Center, chestWorld) <= radiusSq)
                    {
                        UsingCachedMultiplayerChests = true;
                        foreach ((int itemType, int count) in cachedItems)
                        {
                            AddCount(itemType, count);
                        }
                    }
                }
            }
        }

        // 4. Deep Magic Storage Heart + Remote Access + Crafting Interface Stations
        if (cfg.EnableMagicStorageIntegration)
        {
            MagicStorageLinked = MagicStorageBridge.AccumulateStorageAndStations(
                player,
                MathF.Max(radiusPixels, 45f * 16f),
                _ownedCounts,
                _magicStorageStationTiles,
                out _msWater,
                out _msLava,
                out _msHoney);
        }

        int stationHash = ComputeNearbyStationsHash(player);
        if (stationHash != _lastStationHash || !DictionariesEqual(_ownedCounts, _previousCounts))
        {
            _lastStationHash = stationHash;

            _ownedItemIds.Clear();
            foreach ((int itemId, int count) in _ownedCounts)
            {
                if (count > 0)
                    _ownedItemIds.Add(itemId);
            }

            RebuildCraftableSet(player);
            ScanVersion++;
        }
    }

    private static void RebuildCraftableSet(Player player)
    {
        _craftableItemIds.Clear();

        int numAvail = Math.Min(Main.numAvailableRecipes, Main.availableRecipe.Length);
        for (int i = 0; i < numAvail; i++)
        {
            int rIdx = Main.availableRecipe[i];
            if (rIdx >= 0 && rIdx < Main.recipe.Length)
            {
                Recipe? r = Main.recipe[rIdx];
                if (r?.createItem != null && !r.createItem.IsAir)
                    _craftableItemIds.Add(r.createItem.type);
            }
        }

        if (!RecipeIndex.IsBuilt)
            return;

        int maxRecipes = Math.Min(Recipe.numRecipes, Main.recipe.Length);
        for (int i = 0; i < maxRecipes; i++)
        {
            Recipe? r = Main.recipe[i];
            if (r == null || r.Disabled || r.createItem == null || r.createItem.IsAir)
                continue;

            if (_craftableItemIds.Contains(r.createItem.type))
                continue;

            if (CanCraftRecipeFromAggregatedStorage(r, player))
                _craftableItemIds.Add(r.createItem.type);
        }
    }

    private static bool CanCraftRecipeFromAggregatedStorage(Recipe r, Player player)
    {
        for (int t = 0; t < r.requiredTile.Count; t++)
        {
            int tileId = r.requiredTile[t];
            if (tileId >= 0 && !IsStationTileAvailable(tileId))
                return false;
        }

        for (int c = 0; c < r.Conditions.Count; c++)
        {
            Condition cond = r.Conditions[c];
            if (cond == Condition.NearWater && _msWater)
                continue;
            if (cond == Condition.NearLava && _msLava)
                continue;
            if (cond == Condition.NearHoney && _msHoney)
                continue;

            try
            {
                if (!cond.IsMet())
                    return false;
            }
            catch
            {
                return false;
            }
        }

        for (int k = 0; k < r.requiredItem.Count; k++)
        {
            Item req = r.requiredItem[k];
            if (req == null || req.IsAir)
                continue;

            RecipeGroup? rg = RecipeIndex.FindMatchingRecipeGroup(r, req.type);
            int avail = 0;
            if (rg?.ValidItems != null)
            {
                foreach (int vid in rg.ValidItems)
                    avail += GetOwnedCount(vid);
            }
            else
            {
                avail = GetOwnedCount(req.type);
            }

            if (avail < req.stack)
                return false;
        }

        return true;
    }

    private static bool HasVoidBagInInventory(Player player)
    {
        if (player.inventory == null)
            return false;

        int len = Math.Min(58, player.inventory.Length);
        for (int i = 0; i < len; i++)
        {
            Item it = player.inventory[i];
            if (it != null && !it.IsAir && (it.type == ItemID.VoidLens || it.type == ItemID.ClosedVoidBag))
                return true;
        }
        return false;
    }

    private static void AccumulateItemArray(Item[]? arr, int maxSlots = int.MaxValue)
    {
        if (arr == null)
            return;

        int limit = Math.Min(arr.Length, maxSlots);
        for (int i = 0; i < limit; i++)
        {
            Item it = arr[i];
            if (it != null && !it.IsAir && it.stack > 0)
            {
                AddCount(it.type, it.stack);
            }
        }
    }

    private static void AddCount(int itemId, int stack)
    {
        if (itemId <= ItemID.None || stack <= 0)
            return;

        _ownedCounts[itemId] = _ownedCounts.TryGetValue(itemId, out int prev) ? prev + stack : stack;
    }

    private static int ComputeNearbyStationsHash(Player player)
    {
        int hash = 17;
        if (player.adjTile != null)
        {
            for (int i = 0; i < player.adjTile.Length; i++)
            {
                if (player.adjTile[i])
                    hash = hash * 31 + i;
            }
        }

        foreach (int msTile in _magicStorageStationTiles)
            hash = hash * 31 + (msTile + 10000);

        hash = hash * 31 + ((player.adjWater || _msWater) ? 1 : 0);
        hash = hash * 31 + ((player.adjHoney || _msHoney) ? 2 : 0);
        hash = hash * 31 + ((player.adjLava || _msLava) ? 4 : 0);
        hash = hash * 31 + (player.ZoneGraveyard ? 8 : 0);
        return hash;
    }

    private static bool DictionariesEqual(Dictionary<int, int> a, Dictionary<int, int> b)
    {
        if (a.Count != b.Count)
            return false;

        foreach ((int key, int valA) in a)
        {
            if (!b.TryGetValue(key, out int valB) || valA != valB)
                return false;
        }
        return true;
    }
}
