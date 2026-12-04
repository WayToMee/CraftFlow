#nullable enable
using System;
using System.Collections.Generic;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace CraftFlow.Core.Indexing;

public readonly struct ShopListingRecord
{
    public readonly int NpcType;
    public readonly string NpcName;
    public readonly int ItemId;
    public readonly int PriceCopper;
    public readonly int SpecialCurrencyId;
    public readonly string ConditionsText;

    public ShopListingRecord(
        int npcType,
        string npcName,
        int itemId,
        int priceCopper,
        int specialCurrencyId,
        string conditionsText)
    {
        NpcType = npcType;
        NpcName = npcName;
        ItemId = itemId;
        PriceCopper = priceCopper;
        SpecialCurrencyId = specialCurrencyId;
        ConditionsText = conditionsText;
    }
}

public static class ShopIndex
{
    private static readonly Dictionary<int, List<ShopListingRecord>> _shopsByItem = new(1024);
    private static readonly Dictionary<int, List<ShopListingRecord>> _catalogByNpc = new(128);

    public static void Clear()
    {
        _shopsByItem.Clear();
        _catalogByNpc.Clear();
    }

    public static IReadOnlyList<ShopListingRecord> GetShopsForItem(int itemId)
        => _shopsByItem.TryGetValue(itemId, out List<ShopListingRecord>? list) ? list : Array.Empty<ShopListingRecord>();

    public static IReadOnlyList<ShopListingRecord> GetCatalogForNpc(int npcType)
        => _catalogByNpc.TryGetValue(npcType, out List<ShopListingRecord>? list) ? list : Array.Empty<ShopListingRecord>();

    public static void Build()
    {
        Clear();

        IEnumerable<AbstractNPCShop>? allShops;
        try
        {
            allShops = NPCShopDatabase.AllShops;
        }
        catch
        {
            return;
        }

        if (allShops == null)
            return;

        foreach (AbstractNPCShop shop in allShops)
        {
            if (shop == null)
                continue;

            int npcType = shop.NpcType;
            string npcName = Lang.GetNPCNameValue(npcType);
            if (string.IsNullOrWhiteSpace(npcName))
                npcName = shop.FullName ?? $"NPC #{npcType}";

            IEnumerable<AbstractNPCShop.Entry>? entries;
            try
            {
                entries = shop.ActiveEntries;
            }
            catch
            {
                continue;
            }

            if (entries == null)
                continue;

            foreach (AbstractNPCShop.Entry entry in entries)
            {
                Item? item = entry?.Item;
                if (item == null || item.IsAir || item.type <= ItemID.None)
                    continue;

                int price = item.shopCustomPrice ?? item.GetStoreValue();
                int specialCurrency = item.shopSpecialCurrency;
                string condText = FormatShopConditions(entry!.Conditions);

                ShopListingRecord rec = new(
                    npcType,
                    npcName,
                    item.type,
                    Math.Max(0, price),
                    specialCurrency,
                    condText);

                AddListing(item.type, in rec);
                AddNpcCatalogItem(npcType, in rec);
            }
        }
    }

    private static string FormatShopConditions(IEnumerable<Condition>? conditions)
    {
        if (conditions == null)
            return string.Empty;

        List<string> parts = new(4);
        foreach (Condition cond in conditions)
        {
            string? desc = cond?.Description?.Value;
            if (!string.IsNullOrWhiteSpace(desc) && !parts.Contains(desc))
                parts.Add(desc);
        }
        return parts.Count > 0 ? string.Join(", ", parts) : string.Empty;
    }

    private static void AddListing(int itemId, in ShopListingRecord record)
    {
        if (!_shopsByItem.TryGetValue(itemId, out List<ShopListingRecord>? list))
        {
            list = new List<ShopListingRecord>(2);
            _shopsByItem[itemId] = list;
        }

        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].NpcType == record.NpcType &&
                string.Equals(list[i].ConditionsText, record.ConditionsText, StringComparison.Ordinal))
            {
                return;
            }
        }

        list.Add(record);
    }

    private static void AddNpcCatalogItem(int npcType, in ShopListingRecord record)
    {
        if (!_catalogByNpc.TryGetValue(npcType, out List<ShopListingRecord>? list))
        {
            list = new List<ShopListingRecord>(24);
            _catalogByNpc[npcType] = list;
        }

        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].ItemId == record.ItemId &&
                string.Equals(list[i].ConditionsText, record.ConditionsText, StringComparison.Ordinal))
            {
                return;
            }
        }

        list.Add(record);
    }
}
