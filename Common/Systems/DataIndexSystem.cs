#nullable enable
using System;
using Terraria;
using Terraria.ModLoader;
using CraftFlow.Core.Graph;
using CraftFlow.Core.Indexing;
using CraftFlow.Core.Integration;
using CraftFlow.Core.Tracking;
using CraftFlow.UI.Primitives;
using CraftFlow.UI.Theme;
using CraftFlow.UI.Views;

namespace CraftFlow.Common.Systems;

public sealed class DataIndexSystem : ModSystem
{
    public static event Action? OnIndicesRebuilt;

    public override void PostSetupRecipes()
    {
        if (Main.dedServ)
            return;

        RebuildAllIndices();
    }

    public static void RebuildAllIndices()
    {
        RecipeIndex.Build();
        ShimmerIndex.Build();
        DropIndex.Build();
        ShopIndex.Build();
        OnIndicesRebuilt?.Invoke();
    }

    public override void OnModUnload()
    {
        OnIndicesRebuilt = null;
        ShopIndex.Clear();
        DropIndex.Clear();
        ShimmerIndex.Clear();
        RecipeIndex.Clear();
        SearchEngine.Clear();
        CraftingTreeBuilder.InvalidateCaches();
        PinnedDemandTracker.Clear();
        PinManager.UnloadAllStaticEvents();
        UITextRenderer.ClearCache();
        ScissorClipHelper.Unload();
        SidebarView.ClearStaticCaches();
        UITheme.Reset();
        MagicStorageBridge.Reset();
    }
}
