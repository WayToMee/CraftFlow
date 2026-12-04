#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;

namespace CraftFlow.Core.Integration;

public static class MagicStorageBridge
{
    private static bool _probed;
    private static bool _available;
    private static bool _disabledDueToError;

    private static Type? _teStorageHeartType;
    private static Type? _teStorageComponentType;
    private static Type? _teCraftingAccessType;
    private static Type? _storagePlayerType;
    private static Type? _magicUiType;

    private static MethodInfo? _getStoredItemsMethod;
    private static int _getStoredItemsParamCount;
    private static MethodInfo? _componentGetHeartMethod;

    private static MethodInfo? _playerGetStorageHeartMethod;
    private static MethodInfo? _playerGetCraftingAccessMethod;

    private static FieldInfo? _craftingStationsField;
    private static PropertyInfo? _craftingStationsProp;

    private static FieldInfo? _magicUiInterfaceField;
    private static PropertyInfo? _magicUiInterfaceProp;
    private static MethodInfo? _magicUiSetRefreshMethod;

    private static readonly HashSet<int> _visitedHeartEntityIds = new(8);

    public static bool IsModLoaded
    {
        get
        {
            EnsureProbed();
            return _available && !_disabledDueToError;
        }
    }

    public static void Reset()
    {
        _probed = false;
        _available = false;
        _disabledDueToError = false;
        _teStorageHeartType = null;
        _teStorageComponentType = null;
        _teCraftingAccessType = null;
        _storagePlayerType = null;
        _getStoredItemsMethod = null;
        _componentGetHeartMethod = null;
        _playerGetStorageHeartMethod = null;
        _playerGetCraftingAccessMethod = null;
        _craftingStationsField = null;
        _craftingStationsProp = null;
        _magicUiType = null;
        _magicUiInterfaceField = null;
        _magicUiInterfaceProp = null;
        _magicUiSetRefreshMethod = null;
        _visitedHeartEntityIds.Clear();
    }

    private static void EnsureProbed()
    {
        if (_probed)
            return;

        _probed = true;
        try
        {
            if (!ModLoader.TryGetMod("MagicStorage", out Mod? msMod) || msMod?.Code == null)
                return;

            Assembly asm = msMod.Code;
            _teStorageHeartType = FindTypeByName(asm, "MagicStorage.Components.TEStorageHeart", "TEStorageHeart");
            _teStorageComponentType = FindTypeByName(asm, "MagicStorage.Components.TEStorageComponent", "TEStorageComponent");
            _teCraftingAccessType = FindTypeByName(asm, "MagicStorage.Components.TECraftingAccess", "TECraftingAccess");
            _storagePlayerType = FindTypeByName(asm, "MagicStorage.StoragePlayer", "StoragePlayer");

            if (_teStorageHeartType == null)
                return;

            // 1. TEStorageHeart.GetStoredItems
            MethodInfo[] heartMethods = _teStorageHeartType.GetMethods(BindingFlags.Public | BindingFlags.Instance);
            for (int i = 0; i < heartMethods.Length; i++)
            {
                MethodInfo m = heartMethods[i];
                if (m.Name != "GetStoredItems" || !typeof(IEnumerable).IsAssignableFrom(m.ReturnType))
                    continue;

                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length == 0)
                {
                    _getStoredItemsMethod = m;
                    _getStoredItemsParamCount = 0;
                    break;
                }
                if (ps.Length == 1 && ps[0].ParameterType == typeof(bool))
                {
                    _getStoredItemsMethod = m;
                    _getStoredItemsParamCount = 1;
                }
            }

            // 2. TEStorageComponent.GetHeart() (resolves distant hearts from nearby Access / Crafting units)
            if (_teStorageComponentType != null)
            {
                _componentGetHeartMethod = _teStorageComponentType.GetMethod(
                    "GetHeart",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                    null,
                    Type.EmptyTypes,
                    null);
            }

            // 3. StoragePlayer.GetStorageHeart() / GetCraftingAccess() (supports Portable Remote Storage Access!)
            if (_storagePlayerType != null && typeof(ModPlayer).IsAssignableFrom(_storagePlayerType))
            {
                _playerGetStorageHeartMethod = _storagePlayerType.GetMethod(
                    "GetStorageHeart",
                    BindingFlags.Public | BindingFlags.Instance,
                    null,
                    Type.EmptyTypes,
                    null);
                _playerGetCraftingAccessMethod = _storagePlayerType.GetMethod(
                    "GetCraftingAccess",
                    BindingFlags.Public | BindingFlags.Instance,
                    null,
                    Type.EmptyTypes,
                    null);
            }

            // 4. TECraftingAccess.stations (stored crafting stations inside Magic Storage Crafting Interface)
            if (_teCraftingAccessType != null)
            {
                _craftingStationsField = _teCraftingAccessType.GetField("stations", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                _craftingStationsProp = _teCraftingAccessType.GetProperty("stations", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                                        ?? _teCraftingAccessType.GetProperty("Stations", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            }

            // 5. MagicUI (for 1-click search bar synchronization when Magic Storage UI is open)
            _magicUiType = FindTypeByName(asm, "MagicStorage.Common.Systems.MagicUI", "MagicUI");
            if (_magicUiType != null)
            {
                _magicUiInterfaceField = _magicUiType.GetField("uiInterface", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                _magicUiInterfaceProp = _magicUiType.GetProperty("uiInterface", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                _magicUiSetRefreshMethod = _magicUiType.GetMethod("SetRefresh", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                                           ?? _magicUiType.GetMethod("RefreshItems", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            }

            _available = _getStoredItemsMethod != null;
        }
        catch
        {
            _available = false;
        }
    }

    private static Type? FindTypeByName(Assembly asm, string fullName, string simpleName)
    {
        Type? exact = asm.GetType(fullName, throwOnError: false);
        if (exact != null)
            return exact;

        foreach (Type t in asm.GetTypes())
        {
            if (t.Name == simpleName)
                return t;
        }
        return null;
    }

    public static bool AccumulateStorageAndStations(
        Player player,
        float maxRadiusPixels,
        Dictionary<int, int>? countsOut,
        HashSet<int>? stationTilesOut,
        out bool waterStation,
        out bool lavaStation,
        out bool honeyStation,
        int filterSingleItemId = -1,
        Action<int>? onSingleItemCount = null)
    {
        waterStation = false;
        lavaStation = false;
        honeyStation = false;

        if (_disabledDueToError)
            return false;

        EnsureProbed();
        if (!_available || _teStorageHeartType == null || _getStoredItemsMethod == null)
            return false;

        _visitedHeartEntityIds.Clear();
        bool linkedAny = false;
        float maxDistSq = maxRadiusPixels * maxRadiusPixels;

        try
        {
            object?[]? invokeArgs = _getStoredItemsParamCount == 1 ? [true] : null;

            // A. Check active/portable StoragePlayer link (works across the entire world!)
            ModPlayer? msPlayer = FindMagicStorageModPlayer(player);
            if (msPlayer != null)
            {
                if (_playerGetStorageHeartMethod?.Invoke(msPlayer, null) is TileEntity activeHeart &&
                    _teStorageHeartType.IsInstanceOfType(activeHeart))
                {
                    if (ProcessHeart(activeHeart, invokeArgs, countsOut, filterSingleItemId, onSingleItemCount))
                        linkedAny = true;
                }

                if (stationTilesOut != null &&
                    _playerGetCraftingAccessMethod?.Invoke(msPlayer, null) is TileEntity activeCraft &&
                    _teCraftingAccessType != null &&
                    _teCraftingAccessType.IsInstanceOfType(activeCraft))
                {
                    ExtractCraftingAccessStations(activeCraft, stationTilesOut, ref waterStation, ref lavaStation, ref honeyStation);
                }
            }

            // B. Check nearby TileEntities (TEStorageHeart directly, or TEStorageComponent -> GetHeart(), plus TECraftingAccess stations)
            foreach (TileEntity te in TileEntity.ByID.Values)
            {
                if (te == null)
                    continue;

                Vector2 teWorldPos = new(te.Position.X * 16f + 16f, te.Position.Y * 16f + 16f);
                if (Vector2.DistanceSquared(player.Center, teWorldPos) > maxDistSq)
                    continue;

                if (_teStorageHeartType.IsInstanceOfType(te))
                {
                    if (ProcessHeart(te, invokeArgs, countsOut, filterSingleItemId, onSingleItemCount))
                        linkedAny = true;
                }
                else if (_teStorageComponentType != null &&
                         _componentGetHeartMethod != null &&
                         _teStorageComponentType.IsInstanceOfType(te))
                {
                    if (_componentGetHeartMethod.Invoke(te, null) is TileEntity connectedHeart &&
                        _teStorageHeartType.IsInstanceOfType(connectedHeart))
                    {
                        if (ProcessHeart(connectedHeart, invokeArgs, countsOut, filterSingleItemId, onSingleItemCount))
                            linkedAny = true;
                    }
                }

                if (stationTilesOut != null &&
                    _teCraftingAccessType != null &&
                    _teCraftingAccessType.IsInstanceOfType(te))
                {
                    ExtractCraftingAccessStations(te, stationTilesOut, ref waterStation, ref lavaStation, ref honeyStation);
                }
            }
        }
        catch
        {
            _disabledDueToError = true;
            return false;
        }

        return linkedAny;
    }

    public static int CountSingleItemInMagicStorage(Player player, float maxRadiusPixels, int targetItemId)
    {
        if (targetItemId <= ItemID.None)
            return 0;

        int total = 0;
        AccumulateStorageAndStations(
            player,
            maxRadiusPixels,
            countsOut: null,
            stationTilesOut: null,
            out _,
            out _,
            out _,
            filterSingleItemId: targetItemId,
            onSingleItemCount: stack => total += stack);
        return total;
    }

    private static bool ProcessHeart(
        TileEntity heart,
        object?[]? invokeArgs,
        Dictionary<int, int>? countsOut,
        int filterSingleItemId,
        Action<int>? onSingleItemCount)
    {
        if (!_visitedHeartEntityIds.Add(heart.ID))
            return true;

        if (_getStoredItemsMethod?.Invoke(heart, invokeArgs) is not IEnumerable itemsEnum)
            return false;

        foreach (object? obj in itemsEnum)
        {
            if (obj is Item item && !item.IsAir && item.stack > 0)
            {
                if (countsOut != null)
                {
                    countsOut[item.type] = countsOut.TryGetValue(item.type, out int prev)
                        ? prev + item.stack
                        : item.stack;
                }

                if (filterSingleItemId > ItemID.None && item.type == filterSingleItemId)
                {
                    onSingleItemCount?.Invoke(item.stack);
                }
            }
        }

        return true;
    }

    private static void ExtractCraftingAccessStations(
        TileEntity craftAccess,
        HashSet<int> stationTilesOut,
        ref bool water,
        ref bool lava,
        ref bool honey)
    {
        object? rawStations = _craftingStationsField?.GetValue(craftAccess)
                              ?? _craftingStationsProp?.GetValue(craftAccess);
        if (rawStations is not IEnumerable stationEnum)
            return;

        foreach (object? obj in stationEnum)
        {
            if (obj is not Item stItem || stItem.IsAir)
                continue;

            if (stItem.type is ItemID.WaterBucket or ItemID.BottomlessBucket)
                water = true;
            else if (stItem.type is ItemID.LavaBucket or ItemID.BottomlessLavaBucket)
                lava = true;
            else if (stItem.type is ItemID.HoneyBucket or ItemID.BottomlessHoneyBucket)
                honey = true;

            int createTile = stItem.createTile;
            if (createTile >= TileID.Dirt)
            {
                AddTileAndInheritedAdjTiles(createTile, stationTilesOut, ref water, ref lava, ref honey);
            }
        }
    }

    private static void AddTileAndInheritedAdjTiles(
        int tileId,
        HashSet<int> stationTilesOut,
        ref bool water,
        ref bool lava,
        ref bool honey)
    {
        if (!stationTilesOut.Add(tileId))
            return;

        // Vanilla crafting station inheritance rules
        switch (tileId)
        {
            case TileID.AdamantiteForge:
                stationTilesOut.Add(TileID.Hellforge);
                stationTilesOut.Add(TileID.Furnaces);
                break;
            case TileID.Hellforge:
            case TileID.GlassKiln:
            case TileID.LihzahrdFurnace:
                stationTilesOut.Add(TileID.Furnaces);
                break;
            case TileID.MythrilAnvil:
                stationTilesOut.Add(TileID.Anvils);
                break;
            case TileID.AlchemyTable:
                stationTilesOut.Add(TileID.Bottles);
                break;
            case TileID.BewitchingTable:
            case TileID.Tables2:
            case TileID.AlchemyTable + 100000: // guard dummy
                stationTilesOut.Add(TileID.Tables);
                break;
            case TileID.Sinks:
                water = true;
                break;
        }

        // ModTile.AdjTiles support (covers Calamity Cosmic Anvil, Draedon's Forge, Fargo Crucible of the Cosmos, etc.!)
        ModTile? modTile = TileLoader.GetTile(tileId);
        if (modTile?.AdjTiles is { Length: > 0 } adjArr)
        {
            for (int i = 0; i < adjArr.Length; i++)
            {
                int adj = adjArr[i];
                if (adj >= 0)
                    AddTileAndInheritedAdjTiles(adj, stationTilesOut, ref water, ref lava, ref honey);
            }
        }
    }

    private static ModPlayer? FindMagicStorageModPlayer(Player player)
    {
        if (_storagePlayerType == null)
            return null;

        ReadOnlySpan<ModPlayer> modPlayers = player.ModPlayers;
        for (int i = 0; i < modPlayers.Length; i++)
        {
            if (_storagePlayerType.IsInstanceOfType(modPlayers[i]))
                return modPlayers[i];
        }
        return null;
    }

    public static bool IsMagicStorageUIOpen
    {
        get
        {
            if (!IsModLoaded || _magicUiType == null)
                return false;

            try
            {
                object? uiObj = _magicUiInterfaceField?.GetValue(null) ?? _magicUiInterfaceProp?.GetValue(null);
                if (uiObj is Terraria.UI.UserInterface ui && ui.CurrentState != null)
                    return true;
            }
            catch
            {
            }
            return false;
        }
    }

    public static bool TrySyncSearchFilter(string query)
    {
        if (!IsModLoaded || _magicUiType == null || string.IsNullOrWhiteSpace(query))
            return false;

        try
        {
            object? uiObj = _magicUiInterfaceField?.GetValue(null) ?? _magicUiInterfaceProp?.GetValue(null);
            if (uiObj is not Terraria.UI.UserInterface ui || ui.CurrentState == null)
                return false;

            object state = ui.CurrentState;
            Type stateType = state.GetType();
            object? page = stateType.GetField("currentPage", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(state)
                           ?? stateType.GetProperty("DefaultPage", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(state)
                           ?? state;

            if (page == null)
                return false;

            Type pageType = page.GetType();
            object? searchBar = pageType.GetField("searchBar", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(page)
                                ?? pageType.GetProperty("SearchBar", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(page);

            if (searchBar == null)
                return false;

            bool applied = TryApplyTextToSearchBarObject(searchBar, query);
            if (!applied)
            {
                object? barState = searchBar.GetType().GetProperty("State", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(searchBar)
                                   ?? searchBar.GetType().GetField("State", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(searchBar);
                if (barState != null)
                    applied = TryApplyTextToSearchBarObject(barState, query);
            }

            if (applied && _magicUiSetRefreshMethod != null)
            {
                ParameterInfo[] ps = _magicUiSetRefreshMethod.GetParameters();
                if (ps.Length == 0)
                    _magicUiSetRefreshMethod.Invoke(null, null);
                else if (ps.Length == 1 && ps[0].ParameterType == typeof(bool))
                    _magicUiSetRefreshMethod.Invoke(null, [true]);
            }

            return applied;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryApplyTextToSearchBarObject(object target, string query)
    {
        Type t = target.GetType();
        string[] methodNames = ["Set", "SetValue", "SetContents", "SetSearchTerm"];
        for (int i = 0; i < methodNames.Length; i++)
        {
            MethodInfo? m = t.GetMethod(methodNames[i], BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, [typeof(string)], null);
            if (m != null)
            {
                m.Invoke(target, [query]);
                return true;
            }
        }

        string[] propNames = ["InputText", "Text", "SearchText"];
        for (int i = 0; i < propNames.Length; i++)
        {
            PropertyInfo? p = t.GetProperty(propNames[i], BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (p != null && p.CanWrite && p.PropertyType == typeof(string))
            {
                p.SetValue(target, query);
                return true;
            }
        }

        return false;
    }
}
