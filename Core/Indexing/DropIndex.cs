#nullable enable
using System;
using System.Collections.Generic;
using Terraria;
using Terraria.GameContent.Bestiary;
using Terraria.GameContent.ItemDropRules;
using Terraria.ID;
using Terraria.Localization;

namespace CraftFlow.Core.Indexing;

public readonly struct NpcDropRecord
{
    public readonly int NpcNetId;
    public readonly string NpcName;
    public readonly int ItemId;
    public readonly int StackMin;
    public readonly int StackMax;
    public readonly float DropRate;
    public readonly string ConditionsText;
    public readonly string BiomeText;

    public NpcDropRecord(
        int npcNetId,
        string npcName,
        int itemId,
        int stackMin,
        int stackMax,
        float dropRate,
        string conditionsText,
        string biomeText)
    {
        NpcNetId = npcNetId;
        NpcName = npcName;
        ItemId = itemId;
        StackMin = stackMin;
        StackMax = stackMax;
        DropRate = dropRate;
        ConditionsText = conditionsText;
        BiomeText = biomeText;
    }
}

public readonly struct ItemLootRecord
{
    public readonly int ContainerItemId;
    public readonly string ContainerName;
    public readonly int StackMin;
    public readonly int StackMax;
    public readonly float DropRate;
    public readonly string ConditionsText;
    public readonly bool IsExtractinator;

    public ItemLootRecord(
        int containerItemId,
        string containerName,
        int stackMin,
        int stackMax,
        float dropRate,
        string conditionsText,
        bool isExtractinator = false)
    {
        ContainerItemId = containerItemId;
        ContainerName = containerName;
        StackMin = stackMin;
        StackMax = stackMax;
        DropRate = dropRate;
        ConditionsText = conditionsText;
        IsExtractinator = isExtractinator;
    }
}

public static class DropIndex
{
    private static readonly Dictionary<int, List<NpcDropRecord>> _npcDropsByItem = new(4096);
    private static readonly Dictionary<int, List<NpcDropRecord>> _dropsByNpcNetId = new(1024);
    private static readonly Dictionary<int, List<ItemLootRecord>> _itemLootByItem = new(2048);
    private static readonly Dictionary<int, string> _npcBiomes = new(1024);

    public static void Clear()
    {
        _npcDropsByItem.Clear();
        _dropsByNpcNetId.Clear();
        _itemLootByItem.Clear();
        _npcBiomes.Clear();
    }

    public static IReadOnlyList<NpcDropRecord> GetNpcDropsForItem(int itemId)
        => _npcDropsByItem.TryGetValue(itemId, out List<NpcDropRecord>? list) ? list : Array.Empty<NpcDropRecord>();

    public static IReadOnlyList<NpcDropRecord> GetDropsFromNpc(int npcNetId)
        => _dropsByNpcNetId.TryGetValue(npcNetId, out List<NpcDropRecord>? list) ? list : Array.Empty<NpcDropRecord>();

    public static string GetNpcBiomeSummary(int npcNetId)
        => _npcBiomes.TryGetValue(npcNetId, out string? b) ? b : string.Empty;

    public static int GetNpcKillCount(int npcNetId)
    {
        try
        {
            int bannerIdx = Item.NPCtoBanner(npcNetId);
            if (bannerIdx > 0 && NPC.killCount != null && bannerIdx < NPC.killCount.Length)
                return NPC.killCount[bannerIdx];
        }
        catch
        {
        }
        return 0;
    }

    public static IReadOnlyList<ItemLootRecord> GetContainerLootForItem(int itemId)
        => _itemLootByItem.TryGetValue(itemId, out List<ItemLootRecord>? list) ? list : Array.Empty<ItemLootRecord>();

    public static void Build()
    {
        Clear();
        if (Main.ItemDropsDB == null)
            return;

        List<DropRateInfo> ratesScratch = new(32);

        // 1. Index NPC Drops + Bestiary Spawn Biomes
        foreach ((int npcNetId, NPC npcSample) in ContentSamples.NpcsByNetId)
        {
            if (npcNetId == NPCID.None || npcSample == null)
                continue;

            string biomeText = ExtractBestiaryBiomes(npcNetId);
            if (!string.IsNullOrEmpty(biomeText))
                _npcBiomes[npcNetId] = biomeText;

            List<IItemDropRule> rules;
            try
            {
                rules = Main.ItemDropsDB.GetRulesForNPCID(npcNetId, includeGlobalDrops: false);
            }
            catch
            {
                continue;
            }

            if (rules == null || rules.Count == 0)
                continue;

            string npcName = Lang.GetNPCNameValue(npcNetId);
            if (string.IsNullOrWhiteSpace(npcName))
                npcName = npcSample.FullName ?? $"NPC #{npcNetId}";

            for (int r = 0; r < rules.Count; r++)
            {
                ratesScratch.Clear();
                try
                {
                    rules[r].ReportDroprates(ratesScratch, new DropRateInfoChainFeed(1f));
                }
                catch
                {
                    continue;
                }

                for (int d = 0; d < ratesScratch.Count; d++)
                {
                    DropRateInfo info = ratesScratch[d];
                    if (info.itemId <= ItemID.None || info.dropRate <= 0f)
                        continue;

                    string condText = FormatDropConditions(info.conditions);
                    NpcDropRecord rec = new(
                        npcNetId,
                        npcName,
                        info.itemId,
                        Math.Max(1, info.stackMin),
                        Math.Max(info.stackMin, info.stackMax),
                        Math.Clamp(info.dropRate, 0f, 1f),
                        condText,
                        biomeText);

                    AddOrMergeNpcDrop(info.itemId, in rec);
                    AddOrMergeNpcOwnLoot(npcNetId, in rec);
                }
            }
        }

        foreach (List<NpcDropRecord> list in _npcDropsByItem.Values)
            list.Sort(static (a, b) => b.DropRate.CompareTo(a.DropRate));

        foreach (List<NpcDropRecord> list in _dropsByNpcNetId.Values)
            list.Sort(static (a, b) => b.DropRate.CompareTo(a.DropRate));

        // 2. Index Grab Bags / Treasure Bags / Crates
        IReadOnlyList<IndexedItemEntry> allItems = RecipeIndex.AllItems;
        for (int i = 0; i < allItems.Count; i++)
        {
            IndexedItemEntry container = allItems[i];
            List<IItemDropRule> rules;
            try
            {
                rules = Main.ItemDropsDB.GetRulesForItemID(container.ItemId);
            }
            catch
            {
                continue;
            }

            if (rules == null || rules.Count == 0)
                continue;

            for (int r = 0; r < rules.Count; r++)
            {
                ratesScratch.Clear();
                try
                {
                    rules[r].ReportDroprates(ratesScratch, new DropRateInfoChainFeed(1f));
                }
                catch
                {
                    continue;
                }

                for (int d = 0; d < ratesScratch.Count; d++)
                {
                    DropRateInfo info = ratesScratch[d];
                    if (info.itemId <= ItemID.None || info.dropRate <= 0f)
                        continue;

                    string condText = FormatDropConditions(info.conditions);
                    AddOrMergeItemLoot(info.itemId, new ItemLootRecord(
                        container.ItemId,
                        container.DisplayName,
                        Math.Max(1, info.stackMin),
                        Math.Max(info.stackMin, info.stackMax),
                        Math.Clamp(info.dropRate, 0f, 1f),
                        condText,
                        isExtractinator: false));
                }
            }
        }

        // 3. Index Vanilla Extractinator common pools
        SeedVanillaExtractinatorSources();

        foreach (List<ItemLootRecord> list in _itemLootByItem.Values)
        {
            list.Sort(static (a, b) => b.DropRate.CompareTo(a.DropRate));
        }
    }

    private static string ExtractBestiaryBiomes(int npcNetId)
    {
        if (Main.BestiaryDB == null)
            return string.Empty;

        try
        {
            BestiaryEntry entry = Main.BestiaryDB.FindEntryByNPCID(npcNetId);
            if (entry?.Info == null || entry.Info.Count == 0)
                return string.Empty;

            List<string> biomes = new(3);
            for (int i = 0; i < entry.Info.Count && biomes.Count < 3; i++)
            {
                if (entry.Info[i] is FilterProviderInfoElement filterElem)
                {
                    string key = filterElem.GetDisplayNameKey();
                    if (!string.IsNullOrWhiteSpace(key))
                    {
                        string val = Language.GetTextValue(key);
                        if (!string.IsNullOrWhiteSpace(val) && val != key && !biomes.Contains(val))
                            biomes.Add(val);
                    }
                }
            }

            return biomes.Count > 0 ? string.Join(", ", biomes) : string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static void SeedVanillaExtractinatorSources()
    {
        int[] siltSlushInputs = [ItemID.SiltBlock, ItemID.SlushBlock];
        int[] standardOresAndGems =
        [
            ItemID.CopperOre, ItemID.TinOre, ItemID.IronOre, ItemID.LeadOre,
            ItemID.SilverOre, ItemID.TungstenOre, ItemID.GoldOre, ItemID.PlatinumOre,
            ItemID.Amethyst, ItemID.Topaz, ItemID.Sapphire, ItemID.Emerald,
            ItemID.Ruby, ItemID.Diamond, ItemID.Amber, ItemID.AmberMosquito
        ];

        string extractLabel = Language.GetTextValue("MapObject.Extractinator");
        if (string.IsNullOrWhiteSpace(extractLabel))
            extractLabel = "Extractinator";

        foreach (int inputId in siltSlushInputs)
        {
            string inName = Lang.GetItemNameValue(inputId);
            foreach (int outId in standardOresAndGems)
            {
                float approxChance = outId == ItemID.AmberMosquito ? 0.0002f : (outId == ItemID.Amber ? 0.013f : 0.035f);
                AddOrMergeItemLoot(outId, new ItemLootRecord(
                    inputId,
                    $"{inName} → {extractLabel}",
                    1,
                    outId == ItemID.AmberMosquito ? 1 : 16,
                    approxChance,
                    string.Empty,
                    isExtractinator: true));
            }
        }

        string desertFossilName = Lang.GetItemNameValue(ItemID.DesertFossil);
        AddOrMergeItemLoot(ItemID.FossilOre, new ItemLootRecord(
            ItemID.DesertFossil,
            $"{desertFossilName} → {extractLabel}",
            1,
            3,
            0.10f,
            string.Empty,
            isExtractinator: true));

        AddOrMergeItemLoot(ItemID.AmberMosquito, new ItemLootRecord(
            ItemID.DesertFossil,
            $"{desertFossilName} → {extractLabel}",
            1,
            1,
            0.0006f,
            string.Empty,
            isExtractinator: true));
    }

    private static string FormatDropConditions(List<IItemDropRuleCondition>? conditions)
    {
        if (conditions == null || conditions.Count == 0)
            return string.Empty;

        List<string> parts = new(conditions.Count);
        for (int i = 0; i < conditions.Count; i++)
        {
            IItemDropRuleCondition? cond = conditions[i];
            if (cond == null)
                continue;

            string? desc = null;
            try
            {
                desc = cond.GetConditionDescription();
            }
            catch
            {
            }

            if (!string.IsNullOrWhiteSpace(desc) && !parts.Contains(desc))
                parts.Add(desc);
        }

        return parts.Count > 0 ? string.Join(", ", parts) : string.Empty;
    }

    private static void AddOrMergeNpcDrop(int itemId, in NpcDropRecord record)
    {
        if (!_npcDropsByItem.TryGetValue(itemId, out List<NpcDropRecord>? list))
        {
            list = new List<NpcDropRecord>(4);
            _npcDropsByItem[itemId] = list;
        }

        for (int i = 0; i < list.Count; i++)
        {
            NpcDropRecord existing = list[i];
            if (existing.NpcNetId == record.NpcNetId &&
                string.Equals(existing.ConditionsText, record.ConditionsText, StringComparison.Ordinal))
            {
                if (record.DropRate > existing.DropRate)
                    list[i] = record;
                return;
            }
        }

        list.Add(record);
    }

    private static void AddOrMergeNpcOwnLoot(int npcNetId, in NpcDropRecord record)
    {
        if (!_dropsByNpcNetId.TryGetValue(npcNetId, out List<NpcDropRecord>? list))
        {
            list = new List<NpcDropRecord>(8);
            _dropsByNpcNetId[npcNetId] = list;
        }

        for (int i = 0; i < list.Count; i++)
        {
            NpcDropRecord existing = list[i];
            if (existing.ItemId == record.ItemId &&
                string.Equals(existing.ConditionsText, record.ConditionsText, StringComparison.Ordinal))
            {
                if (record.DropRate > existing.DropRate)
                    list[i] = record;
                return;
            }
        }

        list.Add(record);
    }

    private static void AddOrMergeItemLoot(int itemId, in ItemLootRecord record)
    {
        if (!_itemLootByItem.TryGetValue(itemId, out List<ItemLootRecord>? list))
        {
            list = new List<ItemLootRecord>(4);
            _itemLootByItem[itemId] = list;
        }

        for (int i = 0; i < list.Count; i++)
        {
            ItemLootRecord existing = list[i];
            if (existing.ContainerItemId == record.ContainerItemId &&
                existing.IsExtractinator == record.IsExtractinator &&
                string.Equals(existing.ConditionsText, record.ConditionsText, StringComparison.Ordinal))
            {
                if (record.DropRate > existing.DropRate)
                    list[i] = record;
                return;
            }
        }

        list.Add(record);
    }
}
