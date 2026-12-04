#nullable enable
using System;
using System.Collections.Generic;
using Terraria;
using Terraria.ID;
using CraftFlow.Core.Graph;

namespace CraftFlow.Core.Tracking;

public readonly struct NeededIngredientDemand
{
    public readonly int Owned;
    public readonly int Required;
    public readonly int PrimaryTargetItemId;
    public readonly int AdditionalTargetCount;

    public NeededIngredientDemand(int owned, int required, int primaryTargetItemId, int additionalTargetCount)
    {
        Owned = owned;
        Required = required;
        PrimaryTargetItemId = primaryTargetItemId;
        AdditionalTargetCount = additionalTargetCount;
    }
}

/// <summary>
/// Caches O(1) demand lookups for currently pinned HUD recipes (for inventory/chest/shop slot glow and tooltips)
/// and calculates per-target overall material completion percentages.
/// </summary>
public static class PinnedDemandTracker
{
    private static readonly Dictionary<int, NeededIngredientDemand> _missingByItem = new(128);
    private static readonly Dictionary<int, float> _targetMaterialProgress = new(16);
    private static readonly CraftingSummaryResult _singleScratch = new();

    private static bool _dirty = true;
    private static int _observedScanVersion = -1;

    static PinnedDemandTracker()
    {
        PinManager.OnStateChanged += static () => _dirty = true;
    }

    public static void MarkDirty() => _dirty = true;

    public static void Clear()
    {
        _missingByItem.Clear();
        _targetMaterialProgress.Clear();
        _singleScratch.Clear();
        _dirty = true;
        _observedScanVersion = -1;
    }

    public static bool IsMissingIngredient(int itemId)
    {
        if (PinManager.PinnedTargets.Count == 0 || itemId <= ItemID.None)
            return false;

        EnsureUpToDate();
        return _missingByItem.ContainsKey(itemId);
    }

    public static bool TryGetMissingDemand(int itemId, out NeededIngredientDemand demand)
    {
        if (PinManager.PinnedTargets.Count == 0 || itemId <= ItemID.None)
        {
            demand = default;
            return false;
        }

        EnsureUpToDate();
        return _missingByItem.TryGetValue(itemId, out demand);
    }

    public static float GetOverallMaterialProgress(int targetItemId, int targetQuantity)
    {
        if (targetItemId <= ItemID.None)
            return 0f;

        int directOwned = InventoryScanner.GetOwnedCount(targetItemId);
        if (directOwned >= targetQuantity)
            return 1f;

        EnsureUpToDate();
        return _targetMaterialProgress.TryGetValue(targetItemId, out float ratio) ? ratio : 0f;
    }

    private static void EnsureUpToDate()
    {
        if (!_dirty && _observedScanVersion == InventoryScanner.ScanVersion)
            return;

        _dirty = false;
        _observedScanVersion = InventoryScanner.ScanVersion;
        Rebuild();
    }

    private static void Rebuild()
    {
        _missingByItem.Clear();
        _targetMaterialProgress.Clear();

        IReadOnlyList<PinnedTargetEntry> targets = PinManager.PinnedTargets;
        if (targets.Count == 0)
            return;

        for (int i = 0; i < targets.Count; i++)
        {
            PinnedTargetEntry target = targets[i];
            int ownedRoot = InventoryScanner.GetOwnedCount(target.ItemId);
            if (ownedRoot >= target.TargetQuantity)
            {
                _targetMaterialProgress[target.ItemId] = 1f;
                continue;
            }

            // 1. Build full tree without deducting root to measure true material completion %
            CraftingTreeNode fullTree = CraftingTreeBuilder.BuildTree(
                targetItemId: target.ItemId,
                targetQuantity: target.TargetQuantity,
                ownedCountLookup: null,
                deductOwnedOnRoot: false);

            MaterialAggregator.AggregateSingleTree(fullTree, InventoryScanner.GetOwnedCount, _singleScratch);
            if (_singleScratch.BaseMaterials.Count > 0)
            {
                float sumRatios = 0f;
                for (int m = 0; m < _singleScratch.BaseMaterials.Count; m++)
                {
                    AggregatedMaterialEntry mat = _singleScratch.BaseMaterials[m];
                    sumRatios += Math.Clamp((float)mat.TotalOwned / Math.Max(1, mat.TotalRequired), 0f, 1f);
                }
                float matRatio = sumRatios / _singleScratch.BaseMaterials.Count;
                float rootBlend = target.TargetQuantity > 1
                    ? Math.Clamp((float)ownedRoot / target.TargetQuantity, 0f, 1f)
                    : 0f;
                _targetMaterialProgress[target.ItemId] = MathF.Max(rootBlend, matRatio * 0.96f);
            }
            else
            {
                _targetMaterialProgress[target.ItemId] = Math.Clamp((float)ownedRoot / Math.Max(1, target.TargetQuantity), 0f, 1f);
            }

            // 2. Build remaining-demand tree to collect missing leaf & intermediate items
            int remainingQty = target.TargetQuantity - ownedRoot;
            CraftingTreeNode remainingTree = CraftingTreeBuilder.BuildTree(
                targetItemId: target.ItemId,
                targetQuantity: remainingQty,
                ownedCountLookup: InventoryScanner.GetOwnedCount,
                deductOwnedOnRoot: false);

            RecordMissingNodesRecursive(remainingTree, target.ItemId, isRoot: true);
        }
    }

    private static void RecordMissingNodesRecursive(CraftingTreeNode node, int rootTargetId, bool isRoot)
    {
        if (node.IsPrunedByUser)
            return;

        if (!isRoot && node.EffectiveNeededAfterStock <= 0)
            return;

        if (!isRoot)
        {
            if (node.GroupValidItemIds is { Length: > 0 } &&
                (!node.RecipeGroupId.HasValue || PinManager.GetRecipeGroupOverride(node.RecipeGroupId.Value) <= ItemID.None))
            {
                int groupOwned = 0;
                for (int i = 0; i < node.GroupValidItemIds.Length; i++)
                    groupOwned += InventoryScanner.GetOwnedCount(node.GroupValidItemIds[i]);

                if (groupOwned < node.RequiredQuantity)
                {
                    for (int i = 0; i < node.GroupValidItemIds.Length; i++)
                        AddDemandEntry(node.GroupValidItemIds[i], groupOwned, node.RequiredQuantity, rootTargetId);
                }
            }
            else
            {
                int owned = InventoryScanner.GetOwnedCount(node.ItemId);
                if (owned < node.RequiredQuantity)
                {
                    AddDemandEntry(node.ItemId, owned, node.RequiredQuantity, rootTargetId);
                }
            }
        }
        else
        {
            // Also highlight the root target itself if sold in a shop or sitting in a chest!
            int owned = InventoryScanner.GetOwnedCount(node.ItemId);
            if (owned < node.RequiredQuantity)
                AddDemandEntry(node.ItemId, owned, node.RequiredQuantity, rootTargetId);
        }

        for (int i = 0; i < node.Children.Count; i++)
        {
            RecordMissingNodesRecursive(node.Children[i], rootTargetId, isRoot: false);
        }
    }

    private static void AddDemandEntry(int itemId, int owned, int required, int rootTargetId)
    {
        if (itemId <= ItemID.None)
            return;

        if (_missingByItem.TryGetValue(itemId, out NeededIngredientDemand prev))
        {
            if (prev.PrimaryTargetItemId == rootTargetId)
            {
                _missingByItem[itemId] = new NeededIngredientDemand(
                    owned,
                    Math.Max(prev.Required, required),
                    prev.PrimaryTargetItemId,
                    prev.AdditionalTargetCount);
            }
            else
            {
                _missingByItem[itemId] = new NeededIngredientDemand(
                    owned,
                    prev.Required + required,
                    prev.PrimaryTargetItemId,
                    prev.AdditionalTargetCount + 1);
            }
        }
        else
        {
            _missingByItem[itemId] = new NeededIngredientDemand(owned, required, rootTargetId, 0);
        }
    }
}
