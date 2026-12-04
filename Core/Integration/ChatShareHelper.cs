#nullable enable
using System;
using System.Collections.Generic;
using System.Text;
using Terraria;
using Terraria.ID;
using Terraria.Localization;
using CraftFlow.Core.Graph;

namespace CraftFlow.Core.Integration;

/// <summary>
/// Client-side helper for linking native Terraria [i:ItemID] tags and missing shopping lists into player chat.
/// </summary>
public static class ChatShareHelper
{
    public static void AppendItemTagToChat(int itemId, int stack = 1)
    {
        if (itemId <= ItemID.None)
            return;

        string tag = stack > 1 ? $"[i/s{stack}:{itemId}]" : $"[i:{itemId}]";
        OpenAndAppendToChat(tag);
    }

    public static void ShareShoppingListToChat(int targetItemId, int targetQty, IReadOnlyList<AggregatedMaterialEntry> materials)
    {
        if (targetItemId <= ItemID.None)
            return;

        string targetTag = targetQty > 1 ? $"[i/s{targetQty}:{targetItemId}]" : $"[i:{targetItemId}]";
        StringBuilder sb = new(128);
        sb.Append(Language.GetTextValue("Mods.CraftFlow.UI.Chat.ShoppingListPrefix", targetTag));

        int added = 0;
        for (int i = 0; i < materials.Count; i++)
        {
            AggregatedMaterialEntry mat = materials[i];
            int missing = mat.TotalRequired - mat.TotalOwned;
            if (missing <= 0)
                continue;

            if (added > 0)
                sb.Append(' ');

            if (added >= 8)
            {
                sb.Append("...");
                break;
            }

            sb.Append($"[i/s{Math.Min(9999, missing)}:{mat.ItemId}]");
            added++;
        }

        if (added == 0)
        {
            sb.Clear();
            sb.Append(Language.GetTextValue("Mods.CraftFlow.UI.Chat.ReadyPrefix", targetTag));
        }

        OpenAndAppendToChat(sb.ToString());
    }

    private static void OpenAndAppendToChat(string text)
    {
        if (Main.dedServ || string.IsNullOrEmpty(text))
            return;

        if (!Main.drawingPlayerChat)
        {
            Main.OpenPlayerChat();
        }

        string current = Main.chatText ?? string.Empty;
        if (current.Length > 0 && !current.EndsWith(' '))
            current += " ";

        Main.chatText = current + text;
    }
}
