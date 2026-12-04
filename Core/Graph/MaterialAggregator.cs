#nullable enable
using System;
using System.Collections.Generic;
using Terraria;
using Terraria.ID;
using CraftFlow.Core.Indexing;
using CraftFlow.Core.Tracking;

namespace CraftFlow.Core.Graph;

public readonly struct AggregatedMaterialEntry
{
    public readonly int ItemId;
    public readonly int? RecipeGroupId;
    public readonly int[]? GroupValidItemIds;
    public readonly string DisplayName;
    public readonly int TotalRequired;
    public readonly int TotalOwned;
    public readonly string RatioLabel;

    public bool IsComplete => TotalOwned >= TotalRequired;

    public AggregatedMaterialEntry(
        int itemId,
        int? recipeGroupId,
        int[]? groupValidItemIds,
        string displayName,
        int totalRequired,
        int totalOwned,
        string ratioLabel)
    {
        ItemId = itemId;
        RecipeGroupId = recipeGroupId;
        GroupValidItemIds = groupValidItemIds;
        DisplayName = displayName;
        TotalRequired = totalRequired;
        TotalOwned = totalOwned;
        RatioLabel = ratioLabel;
    }
}

public readonly struct AggregatedStationEntry
{
    public readonly int TileId;
    public readonly int RepresentativeItemId;
    public readonly string DisplayName;
    public readonly bool IsNearby;

    public AggregatedStationEntry(int tileId, int representativeItemId, string displayName, bool isNearby)
    {
        TileId = tileId;
        RepresentativeItemId = representativeItemId;
        DisplayName = displayName;
        IsNearby = isNearby;
    }
}

public readonly struct ReadyCraftStepEntry
{
    public readonly int ItemId;
    public readonly int CraftQuantity;
    public readonly int PrimaryStationTileId;
    public readonly int StationRepItemId;
    public readonly string StationName;
    public readonly bool StationNearby;

    public ReadyCraftStepEntry(
        int itemId,
        int craftQuantity,
        int primaryStationTileId,
        int stationRepItemId,
        string stationName,
        bool stationNearby)
    {
        ItemId = itemId;
        CraftQuantity = craftQuantity;
        PrimaryStationTileId = primaryStationTileId;
        StationRepItemId = stationRepItemId;
        StationName = stationName;
        StationNearby = stationNearby;
    }
}

public sealed class CraftingSummaryResult
{
    public List<AggregatedMaterialEntry> BaseMaterials { get; } = new(32);
    public List<AggregatedStationEntry> Stations { get; } = new(12);
    public List<ReadyCraftStepEntry> ReadySteps { get; } = new(12);

    public void Clear()
    {
        BaseMaterials.Clear();
        Stations.Clear();
        ReadySteps.Clear();
    }
}

public static class MaterialAggregator
{
    private sealed class MatAccum
    {
        public int ItemId;
        public int? GroupId;
        public int[]? GroupItems;
        public string Name = string.Empty;
        public int Required;
    }

    public static void AggregateSingleTree(
        CraftingTreeNode root,
        Func<int, int>? ownedLookup,
        CraftingSummaryResult resultOut)
    {
        resultOut.Clear();
        if (root == null)
            return;

        Dictionary<long, MatAccum> matMap = new(32);
        HashSet<int> stationIds = new(16);
        HashSet<int> readyStepIds = new(16);

        TraverseNode(root, isRoot: true, matMap, stationIds, readyStepIds, resultOut.ReadySteps, ownedLookup);
        FinalizeAggregation(matMap, stationIds, ownedLookup, resultOut);
    }

    public static void AggregateMultipleTrees(
        IReadOnlyList<CraftingTreeNode> roots,
        Func<int, int>? ownedLookup,
        CraftingSummaryResult resultOut)
    {
        resultOut.Clear();
        if (roots == null || roots.Count == 0)
            return;

        Dictionary<long, MatAccum> matMap = new(48);
        HashSet<int> stationIds = new(16);
        HashSet<int> readyStepIds = new(16);

        for (int i = 0; i < roots.Count; i++)
        {
            TraverseNode(roots[i], isRoot: true, matMap, stationIds, readyStepIds, resultOut.ReadySteps, ownedLookup);
        }

        FinalizeAggregation(matMap, stationIds, ownedLookup, resultOut);
    }

    private static void TraverseNode(
        CraftingTreeNode node,
        bool isRoot,
        Dictionary<long, MatAccum> matMap,
        HashSet<int> stationIds,
        HashSet<int> readyStepIds,
        List<ReadyCraftStepEntry> readySteps,
        Func<int, int>? ownedLookup)
    {
        if (node.IsPrunedByUser)
            return;

        // If an intermediate node is already completely satisfied from existing inventory stock, no need to gather its sub-ingredients!
        if (!isRoot && node.EffectiveNeededAfterStock <= 0)
            return;

        if (node.Children.Count == 0)
        {
            int req = isRoot ? node.RequiredQuantity : Math.Max(node.EffectiveNeededAfterStock + node.OwnedQuantityAllocated, node.RequiredQuantity);
            // Wait: if parent already deducted stock, node.RequiredQuantity is the exact amount needed for the remaining parent crafts!
            req = node.RequiredQuantity;

            bool isGenericGroup = node.RecipeGroupId.HasValue &&
                                  PinManager.GetRecipeGroupOverride(node.RecipeGroupId.Value) <= ItemID.None &&
                                  node.GroupValidItemIds is { Length: > 0 };

            long key = isGenericGroup
                ? (1L << 32) | (uint)node.RecipeGroupId!.Value
                : node.ItemId;

            if (!matMap.TryGetValue(key, out MatAccum? acc))
            {
                string name = isGenericGroup && !string.IsNullOrEmpty(node.GroupDisplayName)
                    ? node.GroupDisplayName!
                    : Lang.GetItemNameValue(node.ItemId);

                acc = new MatAccum
                {
                    ItemId = node.ItemId,
                    GroupId = isGenericGroup ? node.RecipeGroupId : null,
                    GroupItems = isGenericGroup ? node.GroupValidItemIds : null,
                    Name = name,
                    Required = 0
                };
                matMap[key] = acc;
            }

            acc.Required += req;
            return;
        }

        // Record required stations for active craft step
        for (int s = 0; s < node.RequiredStationTiles.Length; s++)
        {
            stationIds.Add(node.RequiredStationTiles[s]);
        }

        for (int i = 0; i < node.Children.Count; i++)
        {
            TraverseNode(node.Children[i], isRoot: false, matMap, stationIds, readyStepIds, readySteps, ownedLookup);
        }

        // Check if THIS craftable node can be crafted RIGHT NOW from currently owned direct ingredients!
        int neededNow = isRoot ? Math.Max(0, node.RequiredQuantity - (ownedLookup?.Invoke(node.ItemId) ?? 0)) : node.EffectiveNeededAfterStock;
        if (neededNow > 0 && AllDirectChildrenOwnedRightNow(node, ownedLookup) && readyStepIds.Add(node.ItemId))
        {
            int primaryTile = node.RequiredStationTiles.Length > 0 ? node.RequiredStationTiles[0] : -1;
            int repItem = primaryTile >= 0 ? RecipeIndex.GetRepresentativeItemForTile(primaryTile) : ItemID.None;
            string stName = primaryTile >= 0 ? RecipeIndex.GetTileDisplayName(primaryTile) : string.Empty;
            bool nearby = primaryTile < 0 || IsTileNearby(primaryTile);

            readySteps.Add(new ReadyCraftStepEntry(
                node.ItemId,
                neededNow,
                primaryTile,
                repItem,
                stName,
                nearby));
        }
    }

    private static bool AllDirectChildrenOwnedRightNow(CraftingTreeNode node, Func<int, int>? ownedLookup)
    {
        if (ownedLookup == null || node.Children.Count == 0)
            return false;

        // Check if at least 1 craft operation's worth of direct ingredients is currently owned
        int crafts = Math.Max(1, node.CraftOperations);
        for (int i = 0; i < node.Children.Count; i++)
        {
            CraftingTreeNode child = node.Children[i];
            int perCraftNeed = Math.Max(1, child.RequiredQuantity / crafts);
            int owned = CountRawOwnedForChild(child, ownedLookup);
            if (owned < perCraftNeed)
                return false;
        }
        return true;
    }

    private static int CountRawOwnedForChild(CraftingTreeNode child, Func<int, int> ownedLookup)
    {
        if (child.GroupValidItemIds is { Length: > 0 } &&
            (!child.RecipeGroupId.HasValue || PinManager.GetRecipeGroupOverride(child.RecipeGroupId.Value) <= ItemID.None))
        {
            int sum = 0;
            for (int i = 0; i < child.GroupValidItemIds.Length; i++)
                sum += ownedLookup(child.GroupValidItemIds[i]);
            return sum;
        }
        return ownedLookup(child.ItemId);
    }

    private static void FinalizeAggregation(
        Dictionary<long, MatAccum> matMap,
        HashSet<int> stationIds,
        Func<int, int>? ownedLookup,
        CraftingSummaryResult resultOut)
    {
        foreach (MatAccum acc in matMap.Values)
        {
            int owned = 0;
            if (ownedLookup != null)
            {
                if (acc.GroupItems is { Length: > 0 })
                {
                    for (int i = 0; i < acc.GroupItems.Length; i++)
                        owned += ownedLookup(acc.GroupItems[i]);
                }
                else
                {
                    owned = ownedLookup(acc.ItemId);
                }
            }

            string ratioLbl = $"{Math.Min(owned, acc.Required)}/{acc.Required}";
            resultOut.BaseMaterials.Add(new AggregatedMaterialEntry(
                acc.ItemId,
                acc.GroupId,
                acc.GroupItems,
                acc.Name,
                acc.Required,
                owned,
                ratioLbl));
        }

        // Sort incomplete materials first (highest need first), then completed materials
        resultOut.BaseMaterials.Sort(static (a, b) =>
        {
            int completeCmp = a.IsComplete.CompareTo(b.IsComplete);
            if (completeCmp != 0)
                return completeCmp;
            return b.TotalRequired.CompareTo(a.TotalRequired);
        });

        foreach (int tileId in stationIds)
        {
            resultOut.Stations.Add(new AggregatedStationEntry(
                tileId,
                RecipeIndex.GetRepresentativeItemForTile(tileId),
                RecipeIndex.GetTileDisplayName(tileId),
                IsTileNearby(tileId)));
        }

        resultOut.Stations.Sort(static (a, b) => a.IsNearby.CompareTo(b.IsNearby));
    }

    private static bool IsTileNearby(int tileId)
        => InventoryScanner.IsStationTileAvailable(tileId);
}
