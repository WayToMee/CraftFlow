#nullable enable
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace CraftFlow.Core.Graph;

public enum NodeStockStatus : byte
{
    None = 0,
    Partial = 1,
    Satisfied = 2,
    Pruned = 3
}

public sealed class CraftingTreeNode
{
    public int NodeId { get; internal set; }
    public int ItemId { get; internal set; }
    public int Depth { get; internal set; }
    public CraftingTreeNode? Parent { get; internal set; }

    public int? RecipeGroupId { get; internal set; }
    public int[]? GroupValidItemIds { get; internal set; }
    public string? GroupDisplayName { get; internal set; }

    public int RequiredQuantity { get; internal set; }
    public int EffectiveNeededAfterStock { get; internal set; }
    public int OwnedQuantityAllocated { get; internal set; }

    public int SelectedRecipeIndex { get; internal set; } = -1;
    public int SelectedVariantOrder { get; internal set; }
    public int TotalRecipeVariants { get; internal set; }
    public bool HasSuppressedReverseRecipes { get; internal set; }
    public bool IsShimmerTransmutation { get; internal set; }
    public bool HasShimmerAlternative { get; internal set; }
    public bool IsUpgradeTreeNode { get; internal set; }

    public int YieldPerCraft { get; internal set; } = 1;
    public int CraftOperations { get; internal set; }
    public int SurplusQuantity { get; internal set; }

    public int[] RequiredStationTiles { get; internal set; } = Array.Empty<int>();
    public string ConditionsSummary { get; internal set; } = string.Empty;

    public bool IsPrunedByUser { get; internal set; }
    public bool StoppedByCycleGuard { get; internal set; }
    public NodeStockStatus StockStatus { get; internal set; }

    // Preformatted UI labels (populated at tree build time for 0-alloc Draw)
    public string QtyLabel { get; internal set; } = string.Empty;
    public string SubStatusLabel { get; internal set; } = string.Empty;
    public string RecipeVariantBadgeLabel { get; internal set; } = string.Empty;

    public List<CraftingTreeNode> Children { get; } = new(4);

    // Populated by TreeLayoutEngine (in logical canvas coordinates)
    public Vector2 Position { get; internal set; }
    public Vector2 Size { get; internal set; }
    public float SubtreeWidth { get; internal set; }

    public bool IsLeaf => Children.Count == 0;
    public Vector2 Center => Position + Size * 0.5f;
    public Vector2 TopConnector => new(Position.X + Size.X * 0.5f, Position.Y);
    public Vector2 BottomConnector => new(Position.X + Size.X * 0.5f, Position.Y + Size.Y);
}
