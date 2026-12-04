#nullable enable
using System;
using Microsoft.Xna.Framework;

namespace CraftFlow.Core.Graph;

public static class TreeLayoutEngine
{
    public const float NodeWidth = 102f;
    public const float NodeHeight = 44f;
    public const float HorizontalGap = 14f;
    public const float VerticalLayerGap = 36f;

    public static Vector2 ComputeLayout(CraftingTreeNode root)
    {
        if (root == null)
            return Vector2.Zero;

        MeasureSubtreeWidths(root);
        float maxRight = 0f;
        float maxBottom = 0f;
        AssignCoordinates(root, leftX: 0f, topY: 0f, ref maxRight, ref maxBottom);
        return new Vector2(maxRight, maxBottom);
    }

    private static float MeasureSubtreeWidths(CraftingTreeNode node)
    {
        node.Size = new Vector2(NodeWidth, NodeHeight);

        if (node.Children.Count == 0)
        {
            node.SubtreeWidth = NodeWidth;
            return NodeWidth;
        }

        float sumChildren = 0f;
        for (int i = 0; i < node.Children.Count; i++)
        {
            if (i > 0)
                sumChildren += HorizontalGap;
            sumChildren += MeasureSubtreeWidths(node.Children[i]);
        }

        node.SubtreeWidth = MathF.Max(NodeWidth, sumChildren);
        return node.SubtreeWidth;
    }

    private static void AssignCoordinates(
        CraftingTreeNode node,
        float leftX,
        float topY,
        ref float maxRight,
        ref float maxBottom)
    {
        if (node.Children.Count == 0)
        {
            float nx = leftX + (node.SubtreeWidth - NodeWidth) * 0.5f;
            node.Position = new Vector2(nx, topY);
        }
        else
        {
            float childrenTotalW = 0f;
            for (int i = 0; i < node.Children.Count; i++)
            {
                if (i > 0)
                    childrenTotalW += HorizontalGap;
                childrenTotalW += node.Children[i].SubtreeWidth;
            }

            float childStartX = leftX + (node.SubtreeWidth - childrenTotalW) * 0.5f;
            float childY = topY + NodeHeight + VerticalLayerGap;

            for (int i = 0; i < node.Children.Count; i++)
            {
                CraftingTreeNode child = node.Children[i];
                AssignCoordinates(child, childStartX, childY, ref maxRight, ref maxBottom);
                childStartX += child.SubtreeWidth + HorizontalGap;
            }

            float firstCenter = node.Children[0].Center.X;
            float lastCenter = node.Children[^1].Center.X;
            float parentX = (firstCenter + lastCenter) * 0.5f - NodeWidth * 0.5f;
            node.Position = new Vector2(parentX, topY);
        }

        if (node.Position.X + NodeWidth > maxRight)
            maxRight = node.Position.X + NodeWidth;
        if (node.Position.Y + NodeHeight > maxBottom)
            maxBottom = node.Position.Y + NodeHeight;
    }
}
