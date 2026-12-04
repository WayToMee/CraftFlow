#nullable enable
using System;
using System.Collections.Generic;
using Terraria;
using Terraria.ID;
using CraftFlow.Core.Indexing;
using CraftFlow.Core.Tracking;

namespace CraftFlow.Core.Graph;

public static class CraftingTreeBuilder
{
    public const int MaxTreeDepth = 14;
    public const int MaxTotalNodes = 450;

    public const int MaxUpgradeDepth = 6;
    public const int MaxUpgradeChildrenPerNode = 8;
    public const int MaxUpgradeTotalNodes = 84;

    private static readonly List<int> _usesCountScratch = new(128);
    private static readonly Dictionary<int, int> _cachedUsesCount = new(4096);

    public static void InvalidateCaches()
    {
        _cachedUsesCount.Clear();
    }

    public static CraftingTreeNode BuildTree(
        int targetItemId,
        int targetQuantity = 1,
        Func<int, int>? ownedCountLookup = null,
        bool deductOwnedOnRoot = false)
    {
        HashSet<int> ancestorPath = new(32);
        Dictionary<int, int> remainingStock = new(128);
        int nextNodeId = 1;

        CraftingTreeNode result = BuildNodeRecursive(
            itemId: targetItemId,
            requiredQty: Math.Max(1, targetQuantity),
            depth: 0,
            parent: null,
            recipeGroup: null,
            recipeGroupId: null,
            ancestorPath: ancestorPath,
            remainingStock: remainingStock,
            ownedCountLookup: ownedCountLookup,
            allowStockDeduction: deductOwnedOnRoot,
            nextNodeId: ref nextNodeId);

        PopulateDisplayLabelsRecursive(result);
        return result;
    }

    /// <summary>
    /// Builds a bounded Forward Upgrade Evolution Tree ("What does this item upgrade into?"),
    /// e.g. Hermes Boots -> Spectre -> Lightning -> Frostspark -> Terraspark -> modded upgrades!
    /// </summary>
    public static CraftingTreeNode BuildUpgradeTree(
        int baseItemId,
        Func<int, int>? ownedCountLookup = null)
    {
        HashSet<int> visitedGlobal = new(64);
        int nextNodeId = 1;
        List<int> usesScratch = new(64);

        CraftingTreeNode root = BuildUpgradeNodeRecursive(
            itemId: baseItemId,
            reqFromParent: 1,
            depth: 0,
            parent: null,
            visitedGlobal: visitedGlobal,
            ownedLookup: ownedCountLookup,
            usesScratch: usesScratch,
            nextNodeId: ref nextNodeId);

        return root;
    }

    private static CraftingTreeNode BuildUpgradeNodeRecursive(
        int itemId,
        int reqFromParent,
        int depth,
        CraftingTreeNode? parent,
        HashSet<int> visitedGlobal,
        Func<int, int>? ownedLookup,
        List<int> usesScratch,
        ref int nextNodeId)
    {
        int owned = ownedLookup?.Invoke(itemId) ?? 0;
        CraftingTreeNode node = new()
        {
            NodeId = nextNodeId++,
            ItemId = itemId,
            Depth = depth,
            Parent = parent,
            IsUpgradeTreeNode = true,
            RequiredQuantity = Math.Max(1, reqFromParent),
            OwnedQuantityAllocated = Math.Min(Math.Max(1, reqFromParent), owned),
            StockStatus = owned >= Math.Max(1, reqFromParent)
                ? NodeStockStatus.Satisfied
                : (owned > 0 ? NodeStockStatus.Partial : NodeStockStatus.None),
            QtyLabel = depth == 0 ? "x1" : $"→ x{Math.Max(1, reqFromParent)}",
            SubStatusLabel = owned > 0 ? $"✓ {owned}" : string.Empty
        };

        if (depth >= MaxUpgradeDepth || nextNodeId >= MaxUpgradeTotalNodes || !visitedGlobal.Add(itemId))
            return node;

        RecipeIndex.FillRecipesUsingIngredient(itemId, usesScratch);
        if (usesScratch.Count == 0)
            return node;

        // Collect unique result items, prioritizing higher rarity & non-decor gear upgrades
        List<(int resultId, int yieldStack, int stationTile, int rarity, bool isDecor)> candidates = new(Math.Min(32, usesScratch.Count));
        HashSet<int> seenResults = new(16);

        for (int i = 0; i < usesScratch.Count; i++)
        {
            int rIdx = usesScratch[i];
            if (rIdx < 0 || rIdx >= Main.recipe.Length)
                continue;

            Recipe? r = Main.recipe[rIdx];
            if (r == null || r.Disabled || r.createItem == null || r.createItem.IsAir)
                continue;

            int resId = r.createItem.type;
            if (resId == itemId || visitedGlobal.Contains(resId))
                continue;

            // Skip reverse unpack loops (e.g. Bar -> Wall -> Bar, Platform -> Wood)
            if (IsReverseUnpackOrGraveyardBackRecipe(resId, r))
                continue;

            if (!seenResults.Add(resId))
                continue;

            IndexedItemEntry? entry = RecipeIndex.GetItemEntry(resId);
            bool isDecor = entry?.IsWallOrBasicDecor ?? (r.createItem.createWall > 0);
            int rare = entry?.Rarity ?? r.createItem.rare;
            int stTile = r.requiredTile.Count > 0 ? r.requiredTile[0] : -1;

            candidates.Add((resId, Math.Max(1, r.createItem.stack), stTile, rare, isDecor));
        }

        // Sort equipment/upgrades ahead of walls/decor
        candidates.Sort(static (a, b) =>
        {
            int decCmp = a.isDecor.CompareTo(b.isDecor);
            if (decCmp != 0) return decCmp;
            int rareCmp = b.rarity.CompareTo(a.rarity);
            return rareCmp != 0 ? rareCmp : a.resultId.CompareTo(b.resultId);
        });

        int limit = Math.Min(MaxUpgradeChildrenPerNode, candidates.Count);
        if (candidates.Count > limit)
        {
            node.RecipeVariantBadgeLabel = $"+{candidates.Count - limit}";
        }

        // Snapshot scratch list before recursing
        (int resultId, int yieldStack, int stationTile, int rarity, bool isDecor)[] chosen = candidates.GetRange(0, limit).ToArray();
        for (int i = 0; i < chosen.Length; i++)
        {
            if (nextNodeId >= MaxUpgradeTotalNodes)
                break;

            var c = chosen[i];
            CraftingTreeNode child = BuildUpgradeNodeRecursive(
                c.resultId,
                c.yieldStack,
                depth + 1,
                node,
                visitedGlobal,
                ownedLookup,
                usesScratch,
                ref nextNodeId);

            if (c.stationTile >= 0)
                child.RequiredStationTiles = [c.stationTile];

            node.Children.Add(child);
        }

        return node;
    }

    private static void PopulateDisplayLabelsRecursive(CraftingTreeNode n)
    {
        n.QtyLabel = n.IsShimmerTransmutation ? $"✦ x{n.RequiredQuantity}" : $"x{n.RequiredQuantity}";

        if (n.IsPrunedByUser)
            n.SubStatusLabel = "✓";
        else if (n.OwnedQuantityAllocated > 0)
            n.SubStatusLabel = $"{n.OwnedQuantityAllocated}/{n.RequiredQuantity}";
        else if (n.IsShimmerTransmutation)
            n.SubStatusLabel = "Shimmer";
        else if (n.CraftOperations > 1)
            n.SubStatusLabel = $"{n.CraftOperations}×";
        else
            n.SubStatusLabel = string.Empty;

        if (n.HasSuppressedReverseRecipes && PinManager.GetRecipeChoiceOffset(n.ItemId) < 0)
        {
            n.RecipeVariantBadgeLabel = n.HasShimmerAlternative ? "✦" : "+";
        }
        else if (n.TotalRecipeVariants > 1)
        {
            string prefix = n.IsShimmerTransmutation ? "✦ " : string.Empty;
            n.RecipeVariantBadgeLabel = $"{prefix}{n.SelectedVariantOrder + 1}/{n.TotalRecipeVariants}";
        }
        else if (n.IsShimmerTransmutation)
        {
            n.RecipeVariantBadgeLabel = "✦";
        }
        else
        {
            n.RecipeVariantBadgeLabel = string.Empty;
        }

        for (int i = 0; i < n.Children.Count; i++)
            PopulateDisplayLabelsRecursive(n.Children[i]);
    }

    private static CraftingTreeNode BuildNodeRecursive(
        int itemId,
        int requiredQty,
        int depth,
        CraftingTreeNode? parent,
        RecipeGroup? recipeGroup,
        int? recipeGroupId,
        HashSet<int> ancestorPath,
        Dictionary<int, int> remainingStock,
        Func<int, int>? ownedCountLookup,
        bool allowStockDeduction,
        ref int nextNodeId)
    {
        int[]? groupValidIds = null;
        string? groupName = null;
        int effectiveItemId = itemId;

        if (recipeGroup != null && recipeGroupId.HasValue && recipeGroup.ValidItems is { Count: > 0 })
        {
            groupValidIds = new int[recipeGroup.ValidItems.Count];
            int ptr = 0;
            foreach (int vid in recipeGroup.ValidItems)
                groupValidIds[ptr++] = vid;
            Array.Sort(groupValidIds);
            groupName = recipeGroup.GetText();

            int userGroupChoice = PinManager.GetRecipeGroupOverride(recipeGroupId.Value);
            if (userGroupChoice > ItemID.None && recipeGroup.ContainsItem(userGroupChoice))
            {
                effectiveItemId = userGroupChoice;
            }
            else if (recipeGroup.IconicItemId > ItemID.None && recipeGroup.ContainsItem(recipeGroup.IconicItemId))
            {
                effectiveItemId = recipeGroup.IconicItemId;
            }
        }

        CraftingTreeNode node = new()
        {
            NodeId = nextNodeId++,
            ItemId = effectiveItemId,
            Depth = depth,
            Parent = parent,
            RecipeGroupId = recipeGroupId,
            GroupValidItemIds = groupValidIds,
            GroupDisplayName = groupName,
            RequiredQuantity = requiredQty,
            EffectiveNeededAfterStock = requiredQty
        };

        // Allocate existing player stock top-down
        if (allowStockDeduction && ownedCountLookup != null)
        {
            int allocated = ConsumeAvailableStock(node, requiredQty, remainingStock, ownedCountLookup);
            node.OwnedQuantityAllocated = allocated;
            node.EffectiveNeededAfterStock = Math.Max(0, requiredQty - allocated);
        }
        else if (ownedCountLookup != null)
        {
            int rawOwned = PeekAvailableStock(node, remainingStock, ownedCountLookup);
            node.OwnedQuantityAllocated = Math.Min(requiredQty, rawOwned);
        }

        // Check user manual branch pruning ("Already Have / Base")
        if (depth > 0 && PinManager.IsPruned(effectiveItemId))
        {
            node.IsPrunedByUser = true;
            node.StockStatus = NodeStockStatus.Pruned;
            return node;
        }

        node.StockStatus = node.OwnedQuantityAllocated >= requiredQty
            ? NodeStockStatus.Satisfied
            : (node.OwnedQuantityAllocated > 0 ? NodeStockStatus.Partial : NodeStockStatus.None);

        // If recipe group is left on generic "Any ..." without a concrete item override, treat as base group leaf
        if (recipeGroupId.HasValue && PinManager.GetRecipeGroupOverride(recipeGroupId.Value) <= ItemID.None)
        {
            return node;
        }

        IReadOnlyList<int> candidateRecipes = RecipeIndex.GetRecipesForResult(effectiveItemId);
        List<int> shimmerSourceIds = CollectShimmerTransmuteSources(effectiveItemId, ancestorPath);

        int normalCount = candidateRecipes.Count;
        int shimmerCount = shimmerSourceIds.Count;
        int totalVariants = normalCount + shimmerCount;

        node.TotalRecipeVariants = totalVariants;
        node.HasShimmerAlternative = shimmerCount > 0;

        if (totalVariants == 0)
        {
            return node;
        }

        if (depth >= MaxTreeDepth || nextNodeId >= MaxTotalNodes || ancestorPath.Contains(effectiveItemId))
        {
            node.StoppedByCycleGuard = ancestorPath.Contains(effectiveItemId) || depth >= MaxTreeDepth;
            return node;
        }

        int userChoiceOffset = PinManager.GetRecipeChoiceOffset(effectiveItemId);

        // Case A: Only Shimmer transmutations exist (e.g. Vitamins <-> Armor Polish, Rod of Harmony <- Rod of Discord)
        if (normalCount == 0 && shimmerCount > 0)
        {
            // On intermediate nodes (depth > 0), keep as compact leaf with clickable purple "✦" badge unless user clicked it!
            if (depth > 0 && userChoiceOffset < 0)
            {
                node.HasSuppressedReverseRecipes = true;
                return node;
            }

            int shIdx = userChoiceOffset >= 0 ? (userChoiceOffset % shimmerCount) : 0;
            return ExpandShimmerNode(
                node,
                effectiveItemId,
                shimmerSourceIds[shIdx],
                selectedOrder: shIdx,
                requiredQty: requiredQty,
                depth: depth,
                ancestorPath: ancestorPath,
                remainingStock: remainingStock,
                ownedCountLookup: ownedCountLookup,
                allowStockDeduction: allowStockDeduction,
                ref nextNodeId);
        }

        // Case B: User explicitly cycled to one of the Shimmer variants after normal recipes
        if (userChoiceOffset >= 0)
        {
            int wrapped = userChoiceOffset % totalVariants;
            if (wrapped >= normalCount)
            {
                int shIdx = wrapped - normalCount;
                return ExpandShimmerNode(
                    node,
                    effectiveItemId,
                    shimmerSourceIds[shIdx],
                    selectedOrder: wrapped,
                    requiredQty: requiredQty,
                    depth: depth,
                    ancestorPath: ancestorPath,
                    remainingStock: remainingStock,
                    ownedCountLookup: ownedCountLookup,
                    allowStockDeduction: allowStockDeduction,
                    ref nextNodeId);
            }
        }

        // Case C: Standard crafting recipe selection
        int chosenVariantIdx = SelectRecipeVariant(
            effectiveItemId,
            candidateRecipes,
            ancestorPath,
            userChoiceOffset >= 0 ? (userChoiceOffset % normalCount) : -1,
            ownedCountLookup,
            out bool suppressedAsReverseLeaf);

        if (suppressedAsReverseLeaf && userChoiceOffset < 0)
        {
            node.HasSuppressedReverseRecipes = true;
            return node;
        }

        if (chosenVariantIdx < 0 || chosenVariantIdx >= candidateRecipes.Count)
            return node;

        int globalRecipeIdx = candidateRecipes[chosenVariantIdx];
        Recipe? recipe = (globalRecipeIdx >= 0 && globalRecipeIdx < Main.recipe.Length) ? Main.recipe[globalRecipeIdx] : null;
        if (recipe == null || recipe.createItem == null || recipe.createItem.IsAir)
            return node;

        if (userChoiceOffset < 0 && RecipeCausesImmediateAncestorCycle(recipe, ancestorPath))
        {
            node.StoppedByCycleGuard = true;
            return node;
        }

        int yield = Math.Max(1, recipe.createItem.stack);
        int neededToCraft = allowStockDeduction ? node.EffectiveNeededAfterStock : requiredQty;
        int displayNeededForMath = neededToCraft > 0 ? neededToCraft : requiredQty;
        int crafts = (displayNeededForMath + yield - 1) / yield;

        node.SelectedRecipeIndex = globalRecipeIdx;
        node.SelectedVariantOrder = chosenVariantIdx;
        node.YieldPerCraft = yield;
        node.CraftOperations = crafts;
        node.SurplusQuantity = crafts * yield - displayNeededForMath;
        node.RequiredStationTiles = recipe.requiredTile.Count > 0 ? recipe.requiredTile.ToArray() : Array.Empty<int>();
        node.ConditionsSummary = FormatRecipeConditions(recipe.Conditions);

        ancestorPath.Add(effectiveItemId);
        try
        {
            for (int i = 0; i < recipe.requiredItem.Count; i++)
            {
                if (nextNodeId >= MaxTotalNodes)
                    break;

                Item ing = recipe.requiredItem[i];
                if (ing == null || ing.IsAir || ing.type <= ItemID.None)
                    continue;

                int? matchedGroupId = FindMatchingRecipeGroupId(recipe, ing.type, out RecipeGroup? matchedGroup);
                int childTotalReq = Math.Max(1, ing.stack) * Math.Max(1, crafts);

                CraftingTreeNode child = BuildNodeRecursive(
                    itemId: ing.type,
                    requiredQty: childTotalReq,
                    depth: depth + 1,
                    parent: node,
                    recipeGroup: matchedGroup,
                    recipeGroupId: matchedGroupId,
                    ancestorPath: ancestorPath,
                    remainingStock: remainingStock,
                    ownedCountLookup: ownedCountLookup,
                    allowStockDeduction: true,
                    nextNodeId: ref nextNodeId);

                if (allowStockDeduction && node.EffectiveNeededAfterStock == 0)
                {
                    MarkSubtreeCoveredByParent(child);
                }

                node.Children.Add(child);
            }
        }
        finally
        {
            ancestorPath.Remove(effectiveItemId);
        }

        return node;
    }

    private static CraftingTreeNode ExpandShimmerNode(
        CraftingTreeNode node,
        int effectiveItemId,
        int shimmerSourceItemId,
        int selectedOrder,
        int requiredQty,
        int depth,
        HashSet<int> ancestorPath,
        Dictionary<int, int> remainingStock,
        Func<int, int>? ownedCountLookup,
        bool allowStockDeduction,
        ref int nextNodeId)
    {
        int needed = allowStockDeduction ? node.EffectiveNeededAfterStock : requiredQty;
        int displayQty = needed > 0 ? needed : requiredQty;

        node.IsShimmerTransmutation = true;
        node.SelectedVariantOrder = selectedOrder;
        node.YieldPerCraft = 1;
        node.CraftOperations = displayQty;

        ancestorPath.Add(effectiveItemId);
        try
        {
            CraftingTreeNode child = BuildNodeRecursive(
                itemId: shimmerSourceItemId,
                requiredQty: displayQty,
                depth: depth + 1,
                parent: node,
                recipeGroup: null,
                recipeGroupId: null,
                ancestorPath: ancestorPath,
                remainingStock: remainingStock,
                ownedCountLookup: ownedCountLookup,
                allowStockDeduction: true,
                nextNodeId: ref nextNodeId);

            if (allowStockDeduction && node.EffectiveNeededAfterStock == 0)
                MarkSubtreeCoveredByParent(child);

            node.Children.Add(child);
        }
        finally
        {
            ancestorPath.Remove(effectiveItemId);
        }

        return node;
    }

    private static List<int> CollectShimmerTransmuteSources(int targetItemId, HashSet<int> ancestorPath)
    {
        IReadOnlyList<ShimmerEntry> entries = ShimmerIndex.GetEntriesForItem(targetItemId);
        if (entries.Count == 0)
            return [];

        List<int> sources = new(2);
        for (int i = 0; i < entries.Count; i++)
        {
            ShimmerEntry e = entries[i];
            if (e.Kind == ShimmerRelationKind.TransmuteFrom &&
                e.SourceItemId > ItemID.None &&
                !ancestorPath.Contains(e.SourceItemId) &&
                !sources.Contains(e.SourceItemId))
            {
                sources.Add(e.SourceItemId);
            }
        }
        return sources;
    }

    private static void MarkSubtreeCoveredByParent(CraftingTreeNode sub)
    {
        sub.EffectiveNeededAfterStock = 0;
        if (sub.StockStatus != NodeStockStatus.Pruned)
            sub.StockStatus = NodeStockStatus.Satisfied;

        for (int i = 0; i < sub.Children.Count; i++)
            MarkSubtreeCoveredByParent(sub.Children[i]);
    }

    private static int SelectRecipeVariant(
        int resultItemId,
        IReadOnlyList<int> candidateRecipes,
        HashSet<int> ancestorPath,
        int userChoiceOffset,
        Func<int, int>? ownedLookup,
        out bool allAreReverseUnpackRecipes)
    {
        allAreReverseUnpackRecipes = false;
        if (candidateRecipes.Count == 0)
            return -1;

        if (userChoiceOffset >= 0)
        {
            return userChoiceOffset % candidateRecipes.Count;
        }

        int bestIdx = -1;
        int bestScore = int.MinValue;
        int nonReverseCount = 0;

        for (int i = 0; i < candidateRecipes.Count; i++)
        {
            int rIdx = candidateRecipes[i];
            if (rIdx < 0 || rIdx >= Main.recipe.Length)
                continue;

            Recipe? r = Main.recipe[rIdx];
            if (r == null || r.Disabled)
                continue;

            bool isReverse = IsReverseUnpackOrGraveyardBackRecipe(resultItemId, r);
            if (!isReverse)
                nonReverseCount++;

            int score = ScoreCandidateRecipe(resultItemId, r, ancestorPath, isReverse, ownedLookup);
            if (score > bestScore)
            {
                bestScore = score;
                bestIdx = i;
            }
        }

        if (nonReverseCount == 0)
            allAreReverseUnpackRecipes = true;

        return bestIdx;
    }

    private static int ScoreCandidateRecipe(
        int resultItemId,
        Recipe r,
        HashSet<int> ancestorPath,
        bool isReverseUnpack,
        Func<int, int>? ownedLookup)
    {
        int score = 1000;

        if (RecipeCausesImmediateAncestorCycle(r, ancestorPath))
            score -= 20_000;

        if (isReverseUnpack)
            score -= 8_000;

        for (int c = 0; c < r.Conditions.Count; c++)
        {
            if (r.Conditions[c] == Condition.InGraveyard)
                score -= 350;
        }

        int validIngs = 0;
        int ownedMatches = 0;
        for (int i = 0; i < r.requiredItem.Count; i++)
        {
            Item ing = r.requiredItem[i];
            if (ing == null || ing.IsAir)
                continue;

            validIngs++;
            if (ownedLookup != null && ownedLookup(ing.type) > 0)
                ownedMatches++;
        }

        score += validIngs * 30;
        score += ownedMatches * 25;

        if (r.requiredTile.Count > 0)
        {
            bool allNearby = true;
            for (int t = 0; t < r.requiredTile.Count; t++)
            {
                if (!InventoryScanner.IsStationTileAvailable(r.requiredTile[t]))
                {
                    allNearby = false;
                    break;
                }
            }
            if (allNearby)
                score += 35;
        }

        return score;
    }

    private static bool IsReverseUnpackOrGraveyardBackRecipe(int resultItemId, Recipe r)
    {
        int nonAirCount = 0;
        Item? soleIng = null;
        for (int i = 0; i < r.requiredItem.Count; i++)
        {
            Item it = r.requiredItem[i];
            if (it != null && !it.IsAir)
            {
                nonAirCount++;
                soleIng = it;
            }
        }

        if (nonAirCount == 1 && soleIng != null)
        {
            int ingType = soleIng.type;
            if (CanCraftDirectlyFrom(targetResult: ingType, ingredientNeeded: resultItemId))
            {
                int usesOfResult = GetCachedUsesCount(resultItemId);
                int usesOfIng = GetCachedUsesCount(ingType);
                if (usesOfResult >= usesOfIng)
                    return true;
            }

            for (int c = 0; c < r.Conditions.Count; c++)
            {
                if (r.Conditions[c] == Condition.InGraveyard && soleIng.createWall > 0)
                    return true;
            }
        }

        return false;
    }

    private static bool CanCraftDirectlyFrom(int targetResult, int ingredientNeeded)
    {
        IReadOnlyList<int> recipes = RecipeIndex.GetRecipesForResult(targetResult);
        for (int i = 0; i < recipes.Count; i++)
        {
            Recipe? r = Main.recipe[recipes[i]];
            if (r == null || r.Disabled)
                continue;

            for (int k = 0; k < r.requiredItem.Count; k++)
            {
                Item req = r.requiredItem[k];
                if (req != null && !req.IsAir && req.type == ingredientNeeded)
                    return true;
            }
        }
        return false;
    }

    private static int GetCachedUsesCount(int itemId)
    {
        if (_cachedUsesCount.TryGetValue(itemId, out int cached))
            return cached;

        RecipeIndex.FillRecipesUsingIngredient(itemId, _usesCountScratch);
        int count = _usesCountScratch.Count;
        _cachedUsesCount[itemId] = count;
        return count;
    }

    private static bool RecipeCausesImmediateAncestorCycle(Recipe r, HashSet<int> ancestorPath)
    {
        for (int i = 0; i < r.requiredItem.Count; i++)
        {
            Item ing = r.requiredItem[i];
            if (ing != null && !ing.IsAir && ancestorPath.Contains(ing.type))
                return true;
        }
        return false;
    }

    private static int? FindMatchingRecipeGroupId(Recipe recipe, int ingredientType, out RecipeGroup? group)
    {
        for (int i = 0; i < recipe.acceptedGroups.Count; i++)
        {
            int gid = recipe.acceptedGroups[i];
            if (RecipeGroup.recipeGroups.TryGetValue(gid, out RecipeGroup? rg) && rg.ContainsItem(ingredientType))
            {
                group = rg;
                return gid;
            }
        }
        group = null;
        return null;
    }

    private static int PeekAvailableStock(
        CraftingTreeNode node,
        Dictionary<int, int> remainingStock,
        Func<int, int> ownedLookup)
    {
        if (node.GroupValidItemIds is { Length: > 0 } &&
            (!node.RecipeGroupId.HasValue || PinManager.GetRecipeGroupOverride(node.RecipeGroupId.Value) <= ItemID.None))
        {
            int total = 0;
            for (int i = 0; i < node.GroupValidItemIds.Length; i++)
            {
                int vid = node.GroupValidItemIds[i];
                total += GetOrInitRemaining(vid, remainingStock, ownedLookup);
            }
            return total;
        }

        return GetOrInitRemaining(node.ItemId, remainingStock, ownedLookup);
    }

    private static int ConsumeAvailableStock(
        CraftingTreeNode node,
        int needed,
        Dictionary<int, int> remainingStock,
        Func<int, int> ownedLookup)
    {
        if (needed <= 0)
            return 0;

        if (node.GroupValidItemIds is { Length: > 0 } &&
            (!node.RecipeGroupId.HasValue || PinManager.GetRecipeGroupOverride(node.RecipeGroupId.Value) <= ItemID.None))
        {
            int consumed = 0;
            for (int i = 0; i < node.GroupValidItemIds.Length && consumed < needed; i++)
            {
                int vid = node.GroupValidItemIds[i];
                int avail = GetOrInitRemaining(vid, remainingStock, ownedLookup);
                if (avail > 0)
                {
                    int take = Math.Min(avail, needed - consumed);
                    remainingStock[vid] = avail - take;
                    consumed += take;
                }
            }
            return consumed;
        }

        int cur = GetOrInitRemaining(node.ItemId, remainingStock, ownedLookup);
        int used = Math.Min(cur, needed);
        if (used > 0)
            remainingStock[node.ItemId] = cur - used;
        return used;
    }

    private static int GetOrInitRemaining(int itemId, Dictionary<int, int> remainingStock, Func<int, int> ownedLookup)
    {
        if (!remainingStock.TryGetValue(itemId, out int rem))
        {
            rem = Math.Max(0, ownedLookup(itemId));
            remainingStock[itemId] = rem;
        }
        return rem;
    }

    private static string FormatRecipeConditions(IReadOnlyList<Condition> conditions)
    {
        if (conditions == null || conditions.Count == 0)
            return string.Empty;

        List<string> parts = new(conditions.Count);
        for (int i = 0; i < conditions.Count; i++)
        {
            string? desc = conditions[i]?.Description?.Value;
            if (!string.IsNullOrWhiteSpace(desc))
                parts.Add(desc);
        }
        return parts.Count > 0 ? string.Join(", ", parts) : string.Empty;
    }
}
