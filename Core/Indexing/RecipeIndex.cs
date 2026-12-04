#nullable enable
using System;
using System.Collections.Generic;
using System.Text;
using Terraria;
using Terraria.ID;
using Terraria.Localization;
using Terraria.Map;
using Terraria.ModLoader;

namespace CraftFlow.Core.Indexing;

[Flags]
public enum ItemCategoryFlags : ushort
{
    None = 0,
    Weapon = 1 << 0,
    Melee = 1 << 1,
    Ranged = 1 << 2,
    Magic = 1 << 3,
    Summon = 1 << 4,
    Armor = 1 << 5,
    Accessory = 1 << 6,
    PotionOrFood = 1 << 7,
    Placeable = 1 << 8,
    Material = 1 << 9
}

public readonly struct DiscoveredWeaponClass
{
    public readonly int DamageClassType;
    public readonly DamageClass Instance;
    public readonly string DisplayName;
    public readonly int RepresentativeItemId;
    public readonly int WeaponCount;

    public DiscoveredWeaponClass(
        int damageClassType,
        DamageClass instance,
        string displayName,
        int representativeItemId,
        int weaponCount)
    {
        DamageClassType = damageClassType;
        Instance = instance;
        DisplayName = displayName;
        RepresentativeItemId = representativeItemId;
        WeaponCount = weaponCount;
    }
}

public sealed class IndexedItemEntry
{
    public int ItemId { get; }
    public Item SampleItem { get; }
    public string DisplayName { get; }
    public string DisplayNameLower { get; }
    public string InternalNameLower { get; }
    public string ModNameLower { get; }
    public string ModDisplayName { get; }
    public ItemCategoryFlags Categories { get; internal set; }
    public int Rarity { get; }
    public int Damage { get; }
    public int Defense { get; }
    public int ValueCopper { get; }
    public bool IsWallOrBasicDecor { get; }
    public string? TooltipLower { get; internal set; }
    public string StationTagsLower { get; internal set; } = string.Empty;

    public IndexedItemEntry(
        int itemId,
        Item sampleItem,
        string displayName,
        string displayNameLower,
        string internalNameLower,
        string modNameLower,
        string modDisplayName,
        ItemCategoryFlags categories,
        int rarity,
        int damage,
        int defense,
        int valueCopper,
        bool isWallOrBasicDecor)
    {
        ItemId = itemId;
        SampleItem = sampleItem;
        DisplayName = displayName;
        DisplayNameLower = displayNameLower;
        InternalNameLower = internalNameLower;
        ModNameLower = modNameLower;
        ModDisplayName = modDisplayName;
        Categories = categories;
        Rarity = rarity;
        Damage = damage;
        Defense = defense;
        ValueCopper = valueCopper;
        IsWallOrBasicDecor = isWallOrBasicDecor;
    }
}

public readonly struct ModSourceInfo
{
    public readonly string ModKeyLower;
    public readonly string DisplayName;
    public readonly int ItemCount;

    public ModSourceInfo(string modKeyLower, string displayName, int itemCount)
    {
        ModKeyLower = modKeyLower;
        DisplayName = displayName;
        ItemCount = itemCount;
    }
}

public static class RecipeIndex
{
    private static readonly List<IndexedItemEntry> _allItems = new(8192);
    private static readonly Dictionary<int, IndexedItemEntry> _itemById = new(8192);
    private static readonly Dictionary<int, List<int>> _byResultItem = new(4096);
    private static readonly Dictionary<int, List<int>> _byIngredientItem = new(4096);
    private static readonly Dictionary<int, List<int>> _byRecipeGroup = new(256);
    private static readonly Dictionary<int, List<int>> _itemToRecipeGroups = new(1024);
    private static readonly Dictionary<int, int> _tileToRepresentativeItem = new(1024);
    private static readonly Dictionary<int, string> _tileNamesLower = new(1024);
    private static readonly List<ModSourceInfo> _availableMods = new(64);
    private static readonly List<DiscoveredWeaponClass> _moddedWeaponClasses = new(8);

    private static readonly List<Item> _headArmors = new(256);
    private static readonly List<Item> _bodyArmors = new(256);
    private static readonly List<Item> _legArmors = new(256);

    private static readonly HashSet<int> _dedupScratch = new(256);

    private static bool _tooltipsIndexed;
    public static bool IsBuilt { get; private set; }

    public static IReadOnlyList<IndexedItemEntry> AllItems => _allItems;
    public static IReadOnlyList<ModSourceInfo> AvailableMods => _availableMods;
    public static IReadOnlyList<DiscoveredWeaponClass> ModdedWeaponClasses => _moddedWeaponClasses;

    public static void Clear()
    {
        _allItems.Clear();
        _itemById.Clear();
        _byResultItem.Clear();
        _byIngredientItem.Clear();
        _byRecipeGroup.Clear();
        _itemToRecipeGroups.Clear();
        _tileToRepresentativeItem.Clear();
        _tileNamesLower.Clear();
        _availableMods.Clear();
        _moddedWeaponClasses.Clear();
        _headArmors.Clear();
        _bodyArmors.Clear();
        _legArmors.Clear();
        _dedupScratch.Clear();
        _tooltipsIndexed = false;
        IsBuilt = false;
    }

    public static void Build()
    {
        Clear();

        SeedCanonicalTileItems();
        Dictionary<string, (string display, int count)> modCounts = new(StringComparer.Ordinal);
        Dictionary<int, (DamageClass dc, int count, int bestItemId, int bestRare)> customClassCounts = new(16);

        // 1. Index all items from ContentSamples.ItemsByType
        foreach ((int itemId, Item sample) in ContentSamples.ItemsByType)
        {
            if (itemId <= ItemID.None || sample == null || sample.IsAir)
                continue;

            if (itemId < ItemID.Count && ItemID.Sets.Deprecated[itemId])
                continue;

            string displayName = Lang.GetItemNameValue(itemId);
            if (string.IsNullOrWhiteSpace(displayName))
                displayName = sample.Name ?? $"Item #{itemId}";

            string displayLower = displayName.ToLowerInvariant();
            string rawInternal = ItemID.Search.TryGetName(itemId, out string? searchName)
                ? searchName
                : (sample.ModItem?.Name ?? displayName);
            string internalLower = SplitCamelCaseLower(rawInternal);

            string modKeyLower;
            string modDisplay;
            if (sample.ModItem?.Mod is Mod mod)
            {
                modKeyLower = mod.Name.ToLowerInvariant();
                modDisplay = string.IsNullOrWhiteSpace(mod.DisplayNameClean) ? mod.Name : mod.DisplayNameClean;
            }
            else
            {
                modKeyLower = "vanilla";
                modDisplay = "Terraria";
            }

            ItemCategoryFlags flags = ClassifyItem(sample);
            bool isWallOrBasicDecor = ClassifyWallOrBasicDecor(sample, flags);

            IndexedItemEntry entry = new(
                itemId,
                sample,
                displayName,
                displayLower,
                internalLower,
                modKeyLower,
                modDisplay,
                flags,
                sample.rare,
                sample.damage,
                sample.defense,
                sample.value,
                isWallOrBasicDecor);

            _allItems.Add(entry);
            _itemById[itemId] = entry;

            if (sample.headSlot >= 0) _headArmors.Add(sample);
            else if (sample.bodySlot >= 0) _bodyArmors.Add(sample);
            else if (sample.legSlot >= 0) _legArmors.Add(sample);

            // Detect non-vanilla modded weapon DamageClasses (e.g. Rogue, Bard, Healer, Clicker)
            if ((flags & ItemCategoryFlags.Weapon) != 0 && sample.DamageType != null)
            {
                DamageClass dc = sample.DamageType;
                bool isStandardFour =
                    (flags & (ItemCategoryFlags.Melee | ItemCategoryFlags.Ranged | ItemCategoryFlags.Magic | ItemCategoryFlags.Summon)) != 0;

                if (!isStandardFour && dc.Mod != null)
                {
                    int dcType = dc.Type;
                    if (customClassCounts.TryGetValue(dcType, out var prevDc))
                    {
                        int repId = sample.rare > prevDc.bestRare ? itemId : prevDc.bestItemId;
                        int repRare = Math.Max(sample.rare, prevDc.bestRare);
                        customClassCounts[dcType] = (dc, prevDc.count + 1, repId, repRare);
                    }
                    else
                    {
                        customClassCounts[dcType] = (dc, 1, itemId, sample.rare);
                    }
                }
            }

            if (modCounts.TryGetValue(modKeyLower, out var cur))
                modCounts[modKeyLower] = (cur.display, cur.count + 1);
            else
                modCounts[modKeyLower] = (modDisplay, 1);

            if (sample.createTile >= TileID.Dirt && !_tileToRepresentativeItem.ContainsKey(sample.createTile))
            {
                _tileToRepresentativeItem[sample.createTile] = itemId;
            }
        }

        // Sort items naturally by ItemId for stable default browsing order
        _allItems.Sort(static (a, b) => a.ItemId.CompareTo(b.ItemId));

        // Build discovered modded weapon classes (threshold >= 4 weapons so joke 1-off classes don't clutter UI)
        foreach ((int dcType, (DamageClass dc, int count, int repId, _)) in customClassCounts)
        {
            if (count < 4)
                continue;

            string rawName = dc.DisplayName.Value?.Trim() ?? dc.Name;
            string cleanLabel = CleanDamageClassLabel(rawName, dc.Name);
            _moddedWeaponClasses.Add(new DiscoveredWeaponClass(dcType, dc, cleanLabel, repId, count));
        }
        _moddedWeaponClasses.Sort(static (a, b) => b.WeaponCount.CompareTo(a.WeaponCount));

        // Build available mods list (Terraria first, then descending by item count so major content mods sit right on top!)
        foreach ((string key, (string display, int count)) in modCounts)
        {
            _availableMods.Add(new ModSourceInfo(key, display, count));
        }
        _availableMods.Sort(static (a, b) =>
        {
            if (a.ModKeyLower == "vanilla") return -1;
            if (b.ModKeyLower == "vanilla") return 1;
            int countCmp = b.ItemCount.CompareTo(a.ItemCount);
            return countCmp != 0 ? countCmp : string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
        });

        // 2. Index RecipeGroups (item -> groupIds)
        foreach ((int groupId, RecipeGroup group) in RecipeGroup.recipeGroups)
        {
            if (group?.ValidItems == null)
                continue;

            foreach (int validItemId in group.ValidItems)
            {
                if (!_itemToRecipeGroups.TryGetValue(validItemId, out List<int>? list))
                {
                    list = new List<int>(2);
                    _itemToRecipeGroups[validItemId] = list;
                }
                if (!list.Contains(groupId))
                    list.Add(groupId);
            }
        }

        // 3. Index Recipes
        StringBuilder stationTagBuilder = new(64);
        int maxRecipes = Math.Min(Recipe.numRecipes, Main.recipe.Length);
        for (int i = 0; i < maxRecipes; i++)
        {
            Recipe? recipe = Main.recipe[i];
            if (recipe == null || recipe.Disabled || recipe.createItem == null || recipe.createItem.IsAir)
                continue;

            int resultId = recipe.createItem.type;
            AddToMultiMap(_byResultItem, resultId, i);

            List<Item> reqItems = recipe.requiredItem;
            for (int k = 0; k < reqItems.Count; k++)
            {
                Item ing = reqItems[k];
                if (ing == null || ing.IsAir)
                    continue;

                bool coveredByGroup = false;
                List<int> groups = recipe.acceptedGroups;
                for (int g = 0; g < groups.Count; g++)
                {
                    int groupId = groups[g];
                    if (RecipeGroup.recipeGroups.TryGetValue(groupId, out RecipeGroup? rg) && rg.ContainsItem(ing.type))
                    {
                        AddToMultiMap(_byRecipeGroup, groupId, i);
                        coveredByGroup = true;
                    }
                }

                if (!coveredByGroup)
                {
                    AddToMultiMap(_byIngredientItem, ing.type, i);
                }

                if (_itemById.TryGetValue(ing.type, out IndexedItemEntry? ingEntry))
                {
                    ingEntry.Categories |= ItemCategoryFlags.Material;
                }
            }

            for (int g = 0; g < recipe.acceptedGroups.Count; g++)
            {
                int groupId = recipe.acceptedGroups[g];
                AddToMultiMap(_byRecipeGroup, groupId, i);
                if (RecipeGroup.recipeGroups.TryGetValue(groupId, out RecipeGroup? rg) && rg.ValidItems != null)
                {
                    foreach (int groupItemId in rg.ValidItems)
                    {
                        if (_itemById.TryGetValue(groupItemId, out IndexedItemEntry? gEntry))
                            gEntry.Categories |= ItemCategoryFlags.Material;
                    }
                }
            }

            if (_itemById.TryGetValue(resultId, out IndexedItemEntry? resEntry) && recipe.requiredTile.Count > 0)
            {
                stationTagBuilder.Clear();
                if (!string.IsNullOrEmpty(resEntry.StationTagsLower))
                {
                    stationTagBuilder.Append(resEntry.StationTagsLower).Append(' ');
                }

                for (int t = 0; t < recipe.requiredTile.Count; t++)
                {
                    int tileId = recipe.requiredTile[t];
                    string tileSearchText = GetOrBuildTileSearchNameLower(tileId);
                    if (!string.IsNullOrEmpty(tileSearchText))
                        stationTagBuilder.Append(tileSearchText).Append(' ');
                }

                resEntry.StationTagsLower = stationTagBuilder.ToString();
            }
        }

        IsBuilt = true;
    }

    /// <summary>
    /// Lazily finds matching companion armor pieces (Head + Body + Legs) for "Pin Full Set" in Inspector.
    /// Uses safe read-only ModItem.IsArmorSet checks first, then prefix/material affinity fallback for vanilla sets.
    /// </summary>
    public static void FindMatchingArmorSetPieces(int armorItemId, List<int> setPieceIdsOut)
    {
        setPieceIdsOut.Clear();
        if (!ContentSamples.ItemsByType.TryGetValue(armorItemId, out Item? target) || target == null)
            return;

        bool isHead = target.headSlot >= 0;
        bool isBody = target.bodySlot >= 0;
        bool isLegs = target.legSlot >= 0;
        if (!isHead && !isBody && !isLegs)
            return;

        setPieceIdsOut.Add(armorItemId);

        // 1. Modded safe IsArmorSet check within same mod
        if (target.ModItem?.Mod is Mod targetMod)
        {
            try
            {
                if (isHead)
                {
                    for (int b = 0; b < _bodyArmors.Count; b++)
                    {
                        Item body = _bodyArmors[b];
                        if (body.ModItem?.Mod != targetMod) continue;
                        for (int l = 0; l < _legArmors.Count; l++)
                        {
                            Item legs = _legArmors[l];
                            if (legs.ModItem?.Mod != targetMod) continue;
                            if (CheckModArmorTriplet(target, body, legs))
                            {
                                AddUnique(setPieceIdsOut, body.type);
                                AddUnique(setPieceIdsOut, legs.type);
                                return;
                            }
                        }
                    }
                }
                else if (isBody)
                {
                    for (int h = 0; h < _headArmors.Count; h++)
                    {
                        Item head = _headArmors[h];
                        if (head.ModItem?.Mod != targetMod) continue;
                        for (int l = 0; l < _legArmors.Count; l++)
                        {
                            Item legs = _legArmors[l];
                            if (legs.ModItem?.Mod != targetMod) continue;
                            if (CheckModArmorTriplet(head, target, legs))
                            {
                                AddUnique(setPieceIdsOut, head.type);
                                AddUnique(setPieceIdsOut, legs.type);
                                return;
                            }
                        }
                    }
                }
                else if (isLegs)
                {
                    for (int h = 0; h < _headArmors.Count; h++)
                    {
                        Item head = _headArmors[h];
                        if (head.ModItem?.Mod != targetMod) continue;
                        for (int b = 0; b < _bodyArmors.Count; b++)
                        {
                            Item body = _bodyArmors[b];
                            if (body.ModItem?.Mod != targetMod) continue;
                            if (CheckModArmorTriplet(head, body, target))
                            {
                                AddUnique(setPieceIdsOut, head.type);
                                AddUnique(setPieceIdsOut, body.type);
                                return;
                            }
                        }
                    }
                }
            }
            catch
            {
                // Ignore misbehaving ModItem.IsArmorSet implementations
            }
        }

        // 2. Vanilla / Prefix + Primary Material fallback (e.g. Silver Helmet + Silver Chainmail + Silver Greaves)
        string prefix = ExtractArmorFamilyPrefix(target);
        if (prefix.Length < 3)
            return;

        string targetModKey = _itemById.TryGetValue(armorItemId, out IndexedItemEntry? tEntry) ? tEntry.ModNameLower : "vanilla";
        int primaryMat = GetPrimaryRecipeIngredient(armorItemId);

        if (!isHead)
        {
            int bestHead = FindBestSlotPartner(_headArmors, prefix, targetModKey, target.rare, primaryMat);
            if (bestHead > ItemID.None) AddUnique(setPieceIdsOut, bestHead);
        }
        if (!isBody)
        {
            int bestBody = FindBestSlotPartner(_bodyArmors, prefix, targetModKey, target.rare, primaryMat);
            if (bestBody > ItemID.None) AddUnique(setPieceIdsOut, bestBody);
        }
        if (!isLegs)
        {
            int bestLegs = FindBestSlotPartner(_legArmors, prefix, targetModKey, target.rare, primaryMat);
            if (bestLegs > ItemID.None) AddUnique(setPieceIdsOut, bestLegs);
        }
    }

    private static bool CheckModArmorTriplet(Item head, Item body, Item legs)
        => (head.ModItem != null && head.ModItem.IsArmorSet(head, body, legs)) ||
           (body.ModItem != null && body.ModItem.IsArmorSet(head, body, legs)) ||
           (legs.ModItem != null && legs.ModItem.IsArmorSet(head, body, legs));

    private static int FindBestSlotPartner(List<Item> candidates, string familyPrefix, string modKeyLower, int rare, int primaryMat)
    {
        int bestId = ItemID.None;
        int bestScore = 0;

        for (int i = 0; i < candidates.Count; i++)
        {
            Item c = candidates[i];
            if (!_itemById.TryGetValue(c.type, out IndexedItemEntry? entry) || entry.ModNameLower != modKeyLower)
                continue;

            string cPrefix = ExtractArmorFamilyPrefix(c);
            if (!string.Equals(cPrefix, familyPrefix, StringComparison.OrdinalIgnoreCase))
                continue;

            int score = 100 - Math.Abs(c.rare - rare) * 15;
            if (primaryMat > 0 && GetPrimaryRecipeIngredient(c.type) == primaryMat)
                score += 60;

            if (score > bestScore)
            {
                bestScore = score;
                bestId = c.type;
            }
        }

        return bestScore >= 70 ? bestId : ItemID.None;
    }

    private static string ExtractArmorFamilyPrefix(Item item)
    {
        string raw = item.type < ItemID.Count && ItemID.Search.TryGetName(item.type, out string? vName)
            ? SplitCamelCaseDisplay(vName)
            : (item.ModItem?.Name != null ? SplitCamelCaseDisplay(item.ModItem.Name) : Lang.GetItemNameValue(item.type));

        int lastSpace = raw.LastIndexOf(' ');
        return lastSpace > 2 ? raw[..lastSpace].Trim() : string.Empty;
    }

    private static int GetPrimaryRecipeIngredient(int itemId)
    {
        IReadOnlyList<int> recs = GetRecipesForResult(itemId);
        if (recs.Count == 0)
            return 0;
        Recipe? r = Main.recipe[recs[0]];
        if (r?.requiredItem == null || r.requiredItem.Count == 0)
            return 0;
        return r.requiredItem[0]?.type ?? 0;
    }

    private static void AddUnique(List<int> list, int id)
    {
        if (id > ItemID.None && !list.Contains(id))
            list.Add(id);
    }

    private static string CleanDamageClassLabel(string localizedDisplay, string fallbackName)
    {
        // Strip words like "damage" / "урон" from DamageClass.DisplayName ("rogue damage" -> "Rogue")
        string s = localizedDisplay.Trim();
        string[] suffixes = [" damage", " урон", " урона"];
        for (int i = 0; i < suffixes.Length; i++)
        {
            if (s.EndsWith(suffixes[i], StringComparison.OrdinalIgnoreCase))
                s = s[..^suffixes[i].Length].Trim();
        }

        if (s.Length == 0)
        {
            s = fallbackName.EndsWith("DamageClass", StringComparison.Ordinal)
                ? fallbackName[..^"DamageClass".Length]
                : (fallbackName.EndsWith("Damage", StringComparison.Ordinal) ? fallbackName[..^"Damage".Length] : fallbackName);
            s = SplitCamelCaseDisplay(s);
        }

        if (s.Length > 0 && char.IsLower(s[0]))
            s = char.ToUpper(s[0]) + s[1..];

        return s;
    }

    private static bool ClassifyWallOrBasicDecor(Item item, ItemCategoryFlags flags)
    {
        if (item.createWall > 0)
            return true;

        // Platforms, ropes, basic torches, banners, statues, furniture non-crafting decor when filtering Craftable junk
        if ((flags & (ItemCategoryFlags.Weapon | ItemCategoryFlags.Armor | ItemCategoryFlags.Accessory | ItemCategoryFlags.PotionOrFood)) != 0)
            return false;

        if (item.pick > 0 || item.axe > 0 || item.hammer > 0 || item.ammo != AmmoID.None || item.fishingPole > 0 || item.bait > 0)
            return false;

        if (item.createTile >= TileID.Dirt)
        {
            int t = item.createTile;
            if (TileID.Sets.Platforms[t] || t == TileID.Torches || t == TileID.Banners || t == TileID.Rope || t == TileID.Chain)
                return true;
        }

        return false;
    }

    public static void EnsureTooltipsIndexed()
    {
        if (_tooltipsIndexed || !IsBuilt)
            return;

        StringBuilder sb = new(256);
        for (int i = 0; i < _allItems.Count; i++)
        {
            IndexedItemEntry entry = _allItems[i];
            sb.Clear();
            var tooltip = Lang.GetTooltip(entry.ItemId);
            int lines = tooltip.Lines;
            for (int l = 0; l < lines; l++)
            {
                string line = tooltip.GetLine(l);
                if (!string.IsNullOrWhiteSpace(line))
                {
                    sb.Append(line.ToLowerInvariant()).Append(' ');
                }
            }
            entry.TooltipLower = sb.ToString();
        }

        _tooltipsIndexed = true;
    }

    public static IndexedItemEntry? GetItemEntry(int itemId)
        => _itemById.TryGetValue(itemId, out IndexedItemEntry? entry) ? entry : null;

    public static IReadOnlyList<int> GetRecipesForResult(int itemId)
        => _byResultItem.TryGetValue(itemId, out List<int>? list) ? list : Array.Empty<int>();

    public static void FillRecipesUsingIngredient(int itemId, List<int> destination)
    {
        destination.Clear();
        _dedupScratch.Clear();

        if (_byIngredientItem.TryGetValue(itemId, out List<int>? direct))
        {
            for (int i = 0; i < direct.Count; i++)
            {
                int rIdx = direct[i];
                if (_dedupScratch.Add(rIdx))
                    destination.Add(rIdx);
            }
        }

        if (_itemToRecipeGroups.TryGetValue(itemId, out List<int>? groupIds))
        {
            for (int g = 0; g < groupIds.Count; g++)
            {
                if (_byRecipeGroup.TryGetValue(groupIds[g], out List<int>? groupRecipes))
                {
                    for (int r = 0; r < groupRecipes.Count; r++)
                    {
                        int rIdx = groupRecipes[r];
                        if (_dedupScratch.Add(rIdx))
                            destination.Add(rIdx);
                    }
                }
            }
        }
    }

    public static bool HasRecipesForResult(int itemId)
        => _byResultItem.TryGetValue(itemId, out List<int>? list) && list.Count > 0;

    public static bool IsUsedInAnyRecipe(int itemId)
    {
        if (_byIngredientItem.TryGetValue(itemId, out List<int>? direct) && direct.Count > 0)
            return true;

        if (_itemToRecipeGroups.TryGetValue(itemId, out List<int>? groups))
        {
            for (int i = 0; i < groups.Count; i++)
            {
                if (_byRecipeGroup.TryGetValue(groups[i], out List<int>? gr) && gr.Count > 0)
                    return true;
            }
        }
        return false;
    }

    public static int GetRepresentativeItemForTile(int tileId)
        => _tileToRepresentativeItem.TryGetValue(tileId, out int itemId) ? itemId : ItemID.None;

    public static string GetTileDisplayName(int tileId)
    {
        if (tileId < 0)
            return string.Empty;

        if (tileId == TileID.DemonAltar)
            return Language.GetTextValue("MapObject.DemonAltar");

        int repItem = GetRepresentativeItemForTile(tileId);
        if (repItem > ItemID.None)
        {
            string itemName = Lang.GetItemNameValue(repItem);
            if (!string.IsNullOrWhiteSpace(itemName))
                return itemName;
        }

        try
        {
            int lookup = MapHelper.TileToLookup(tileId, 0);
            string mapName = Lang.GetMapObjectName(lookup);
            if (!string.IsNullOrWhiteSpace(mapName))
                return mapName;
        }
        catch
        {
        }

        if (TileID.Search.TryGetName(tileId, out string? internalName))
            return SplitCamelCaseDisplay(internalName);

        return $"Station #{tileId}";
    }

    public static RecipeGroup? FindMatchingRecipeGroup(Recipe recipe, int ingredientItemType)
    {
        for (int i = 0; i < recipe.acceptedGroups.Count; i++)
        {
            int groupId = recipe.acceptedGroups[i];
            if (RecipeGroup.recipeGroups.TryGetValue(groupId, out RecipeGroup? rg) && rg.ContainsItem(ingredientItemType))
                return rg;
        }
        return null;
    }

    private static string GetOrBuildTileSearchNameLower(int tileId)
    {
        if (_tileNamesLower.TryGetValue(tileId, out string? cached))
            return cached;

        StringBuilder sb = new(48);
        string display = GetTileDisplayName(tileId);
        if (!string.IsNullOrWhiteSpace(display))
            sb.Append(display.ToLowerInvariant()).Append(' ');

        if (_tileToRepresentativeItem.TryGetValue(tileId, out int repItem) &&
            _itemById.TryGetValue(repItem, out IndexedItemEntry? entry))
        {
            sb.Append(entry.InternalNameLower).Append(' ');
        }
        else if (TileID.Search.TryGetName(tileId, out string? rawName))
        {
            sb.Append(SplitCamelCaseLower(rawName));
        }

        string result = sb.ToString();
        _tileNamesLower[tileId] = result;
        return result;
    }

    private static void SeedCanonicalTileItems()
    {
        _tileToRepresentativeItem[TileID.WorkBenches] = ItemID.WorkBench;
        _tileToRepresentativeItem[TileID.Furnaces] = ItemID.Furnace;
        _tileToRepresentativeItem[TileID.Hellforge] = ItemID.Hellforge;
        _tileToRepresentativeItem[TileID.AdamantiteForge] = ItemID.AdamantiteForge;
        _tileToRepresentativeItem[TileID.Anvils] = ItemID.IronAnvil;
        _tileToRepresentativeItem[TileID.MythrilAnvil] = ItemID.MythrilAnvil;
        _tileToRepresentativeItem[TileID.Bottles] = ItemID.Bottle;
        _tileToRepresentativeItem[TileID.AlchemyTable] = ItemID.AlchemyTable;
        _tileToRepresentativeItem[TileID.Sinks] = ItemID.MetalSink;
        _tileToRepresentativeItem[TileID.Sawmill] = ItemID.Sawmill;
        _tileToRepresentativeItem[TileID.Loom] = ItemID.Loom;
        _tileToRepresentativeItem[TileID.Tables] = ItemID.WoodenTable;
        _tileToRepresentativeItem[TileID.Tables2] = ItemID.BanquetTable;
        _tileToRepresentativeItem[TileID.Chairs] = ItemID.WoodenChair;
        _tileToRepresentativeItem[TileID.CookingPots] = ItemID.CookingPot;
        _tileToRepresentativeItem[TileID.TinkerersWorkbench] = ItemID.TinkerersWorkshop;
        _tileToRepresentativeItem[TileID.ImbuingStation] = ItemID.ImbuingStation;
        _tileToRepresentativeItem[TileID.DyeVat] = ItemID.DyeVat;
        _tileToRepresentativeItem[TileID.HeavyWorkBench] = ItemID.HeavyWorkBench;
        _tileToRepresentativeItem[TileID.Bookcases] = ItemID.Bookcase;
        _tileToRepresentativeItem[TileID.CrystalBall] = ItemID.CrystalBall;
        _tileToRepresentativeItem[TileID.Autohammer] = ItemID.Autohammer;
        _tileToRepresentativeItem[TileID.LunarCraftingStation] = ItemID.LunarCraftingStation;
        _tileToRepresentativeItem[TileID.Kegs] = ItemID.Keg;
        _tileToRepresentativeItem[TileID.TeaKettle] = ItemID.TeaKettle;
        _tileToRepresentativeItem[TileID.Blendomatic] = ItemID.BlendOMatic;
        _tileToRepresentativeItem[TileID.MeatGrinder] = ItemID.MeatGrinder;
        _tileToRepresentativeItem[TileID.BoneWelder] = ItemID.BoneWelder;
        _tileToRepresentativeItem[TileID.GlassKiln] = ItemID.GlassKiln;
        _tileToRepresentativeItem[TileID.HoneyDispenser] = ItemID.HoneyDispenser;
        _tileToRepresentativeItem[TileID.IceMachine] = ItemID.IceMachine;
        _tileToRepresentativeItem[TileID.LivingLoom] = ItemID.LivingLoom;
        _tileToRepresentativeItem[TileID.SkyMill] = ItemID.SkyMill;
        _tileToRepresentativeItem[TileID.Solidifier] = ItemID.Solidifier;
        _tileToRepresentativeItem[TileID.LesionStation] = ItemID.LesionStation;
        _tileToRepresentativeItem[TileID.FleshCloningVat] = ItemID.FleshCloningVaat;
        _tileToRepresentativeItem[TileID.SteampunkBoiler] = ItemID.SteampunkBoiler;
        _tileToRepresentativeItem[TileID.LihzahrdFurnace] = ItemID.LihzahrdFurnace;
    }

    private static ItemCategoryFlags ClassifyItem(Item item)
    {
        ItemCategoryFlags flags = ItemCategoryFlags.None;

        if (item.damage > 0 && item.ammo == AmmoID.None && !item.accessory)
        {
            flags |= ItemCategoryFlags.Weapon;
            if (item.CountsAsClass(DamageClass.Melee))
                flags |= ItemCategoryFlags.Melee;
            if (item.CountsAsClass(DamageClass.Ranged))
                flags |= ItemCategoryFlags.Ranged;
            if (item.CountsAsClass(DamageClass.Magic))
                flags |= ItemCategoryFlags.Magic;
            if (item.CountsAsClass(DamageClass.Summon))
                flags |= ItemCategoryFlags.Summon;
        }

        if (item.headSlot >= 0 || item.bodySlot >= 0 || item.legSlot >= 0)
            flags |= ItemCategoryFlags.Armor;

        if (item.accessory)
            flags |= ItemCategoryFlags.Accessory;

        if (item.consumable && (item.buffType > 0 || item.healLife > 0 || item.healMana > 0 || item.potion))
            flags |= ItemCategoryFlags.PotionOrFood;

        if (item.createTile >= TileID.Dirt || item.createWall > 0)
            flags |= ItemCategoryFlags.Placeable;

        if (item.material)
            flags |= ItemCategoryFlags.Material;

        return flags;
    }

    private static void AddToMultiMap(Dictionary<int, List<int>> map, int key, int value)
    {
        if (!map.TryGetValue(key, out List<int>? list))
        {
            list = new List<int>(4);
            map[key] = list;
        }
        if (!list.Contains(value))
            list.Add(value);
    }

    private static string SplitCamelCaseLower(string input)
    {
        if (string.IsNullOrEmpty(input))
            return string.Empty;

        StringBuilder sb = new(input.Length + 8);
        for (int i = 0; i < input.Length; i++)
        {
            char c = input[i];
            if (i > 0 && char.IsUpper(c) && !char.IsWhiteSpace(input[i - 1]) && !char.IsUpper(input[i - 1]))
            {
                sb.Append(' ');
            }
            sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }

    private static string SplitCamelCaseDisplay(string input)
    {
        if (string.IsNullOrEmpty(input))
            return string.Empty;

        int slash = input.LastIndexOf('/');
        if (slash >= 0 && slash + 1 < input.Length)
            input = input[(slash + 1)..];

        StringBuilder sb = new(input.Length + 8);
        for (int i = 0; i < input.Length; i++)
        {
            char c = input[i];
            if (i > 0 && char.IsUpper(c) && !char.IsWhiteSpace(input[i - 1]) && !char.IsUpper(input[i - 1]))
                sb.Append(' ');
            sb.Append(c);
        }
        return sb.ToString();
    }
}
