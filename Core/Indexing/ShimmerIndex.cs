#nullable enable
using System;
using System.Collections.Generic;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.Localization;
using CraftFlow.Common.Systems;

namespace CraftFlow.Core.Indexing;

public enum ShimmerRelationKind : byte
{
    TransmuteInto,
    TransmuteFrom,
    DecraftIntoIngredients,
    ObtainedByDecraftingItem
}

public sealed class ShimmerEntry
{
    public ShimmerRelationKind Kind { get; }
    public int SourceItemId { get; }
    public int SourceStack { get; }
    public IReadOnlyList<(int itemId, int stack)> Outputs { get; }
    public string ConditionText { get; }

    public ShimmerEntry(
        ShimmerRelationKind kind,
        int sourceItemId,
        int sourceStack,
        IReadOnlyList<(int itemId, int stack)> outputs,
        string conditionText)
    {
        Kind = kind;
        SourceItemId = sourceItemId;
        SourceStack = sourceStack;
        Outputs = outputs;
        ConditionText = conditionText;
    }
}

public static class ShimmerIndex
{
    private static readonly Dictionary<int, List<ShimmerEntry>> _byItem = new(2048);

    public static void Clear()
    {
        _byItem.Clear();
    }

    public static IReadOnlyList<ShimmerEntry> GetEntriesForItem(int itemId)
        => _byItem.TryGetValue(itemId, out List<ShimmerEntry>? list) ? list : Array.Empty<ShimmerEntry>();

    public static bool HasTransmuteSource(int targetItemId)
    {
        if (!_byItem.TryGetValue(targetItemId, out List<ShimmerEntry>? list))
            return false;

        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].Kind == ShimmerRelationKind.TransmuteFrom)
                return true;
        }
        return false;
    }

    public static void Build()
    {
        Clear();

        int maxItemId = ItemID.Sets.ShimmerTransformToItem.Length;

        // 1. Direct Shimmer transmutations (forward & reverse)
        for (int srcId = 1; srcId < maxItemId; srcId++)
        {
            int dstId = ItemID.Sets.ShimmerTransformToItem[srcId];
            if (dstId <= ItemID.None)
                continue;

            var singleOut = new (int, int)[] { (dstId, 1) };
            AddEntry(srcId, new ShimmerEntry(
                ShimmerRelationKind.TransmuteInto,
                srcId,
                1,
                singleOut,
                string.Empty));

            AddEntry(dstId, new ShimmerEntry(
                ShimmerRelationKind.TransmuteFrom,
                srcId,
                1,
                singleOut,
                string.Empty));
        }

        // 2. Shimmer Decrafting via ShimmerTransforms.GetDecraftingRecipeIndex
        IReadOnlyList<IndexedItemEntry> allItems = RecipeIndex.AllItems;
        for (int i = 0; i < allItems.Count; i++)
        {
            IndexedItemEntry itemEntry = allItems[i];
            int itemId = itemEntry.ItemId;

            // Items with direct ShimmerTransformToItem do not decraft unless special
            if (itemId < maxItemId && ItemID.Sets.ShimmerTransformToItem[itemId] > 0)
                continue;

            int shimmerEquivalentType = (itemId < ItemID.Sets.ShimmerCountsAsItem.Length && ItemID.Sets.ShimmerCountsAsItem[itemId] > 0)
                ? ItemID.Sets.ShimmerCountsAsItem[itemId]
                : itemId;

            if (shimmerEquivalentType <= 0 ||
                ItemID.Sets.CraftingRecipeIndices == null ||
                shimmerEquivalentType >= ItemID.Sets.CraftingRecipeIndices.Length)
            {
                continue;
            }

            int decraftRecipeIdx;
            try
            {
                decraftRecipeIdx = ShimmerTransforms.GetDecraftingRecipeIndex(shimmerEquivalentType);
            }
            catch
            {
                continue;
            }

            if (decraftRecipeIdx < 0 || decraftRecipeIdx >= Recipe.numRecipes)
                continue;

            Recipe? recipe = Main.recipe[decraftRecipeIdx];
            if (recipe == null || recipe.Disabled || recipe.createItem == null || recipe.createItem.IsAir)
                continue;

            List<(int itemId, int stack)> outputs = new(recipe.requiredItem.Count);
            if (recipe.customShimmerResults != null && recipe.customShimmerResults.Count > 0)
            {
                for (int k = 0; k < recipe.customShimmerResults.Count; k++)
                {
                    Item cItem = recipe.customShimmerResults[k];
                    if (cItem != null && !cItem.IsAir)
                        outputs.Add((cItem.type, Math.Max(1, cItem.stack)));
                }
            }
            else
            {
                for (int k = 0; k < recipe.requiredItem.Count; k++)
                {
                    Item req = recipe.requiredItem[k];
                    if (req != null && !req.IsAir)
                        outputs.Add((req.type, Math.Max(1, req.stack)));
                }
            }

            if (outputs.Count == 0)
                continue;

            string condText = FormatConditions(recipe.DecraftConditions);
            int inputStack = Math.Max(1, recipe.createItem.stack);

            ShimmerEntry forwardDecraft = new(
                ShimmerRelationKind.DecraftIntoIngredients,
                itemId,
                inputStack,
                outputs,
                condText);
            AddEntry(itemId, forwardDecraft);

            // Reverse: each yielded ingredient can be obtained by decrafting itemId
            for (int k = 0; k < outputs.Count; k++)
            {
                int outId = outputs[k].itemId;
                AddEntry(outId, new ShimmerEntry(
                    ShimmerRelationKind.ObtainedByDecraftingItem,
                    itemId,
                    inputStack,
                    outputs,
                    condText));
            }
        }
    }

    private static string FormatConditions(IReadOnlyList<Condition>? conditions)
    {
        if (conditions == null || conditions.Count == 0)
            return string.Empty;

        List<string> parts = new(conditions.Count);
        for (int i = 0; i < conditions.Count; i++)
        {
            string desc = conditions[i].Description?.Value ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(desc))
                parts.Add(desc);
        }
        return parts.Count > 0 ? string.Join(", ", parts) : string.Empty;
    }

    private static void AddEntry(int keyItemId, ShimmerEntry entry)
    {
        if (!_byItem.TryGetValue(keyItemId, out List<ShimmerEntry>? list))
        {
            list = new List<ShimmerEntry>(4);
            _byItem[keyItemId] = list;
        }
        list.Add(entry);
    }
}
