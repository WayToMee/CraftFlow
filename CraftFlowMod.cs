#nullable enable
using System;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using CraftFlow.Common.Systems;
using CraftFlow.Core.Tracking;
using CraftFlow.UI.Theme;

namespace CraftFlow;

public sealed class CraftFlowMod : Mod
{
    public static CraftFlowMod? Instance { get; private set; }

    public static ModKeybind? ShowRecipesKeybind { get; private set; }
    public static ModKeybind? ShowUsesKeybind { get; private set; }
    public static ModKeybind? PinItemKeybind { get; private set; }
    public static ModKeybind? ToggleSidebarKeybind { get; private set; }
    public static ModKeybind? NavigateBackKeybind { get; private set; }
    public static ModKeybind? NavigateForwardKeybind { get; private set; }

    // Mod.Side is populated from `side = Client` in build.txt in tModLoader 1.4.4+

    public override void Load()
    {
        Instance = this;

        ShowRecipesKeybind = KeybindLoader.RegisterKeybind(this, "ShowRecipes", Keys.R);
        ShowUsesKeybind = KeybindLoader.RegisterKeybind(this, "ShowUses", Keys.U);
        PinItemKeybind = KeybindLoader.RegisterKeybind(this, "PinItem", Keys.A);
        ToggleSidebarKeybind = KeybindLoader.RegisterKeybind(this, "ToggleSidebar", Keys.O);
        NavigateBackKeybind = KeybindLoader.RegisterKeybind(this, "NavigateBack", Keys.Back);
        NavigateForwardKeybind = KeybindLoader.RegisterKeybind(this, "NavigateForward", Keys.OemCloseBrackets);
    }

    public override void Unload()
    {
        ProceduralTextures.Unload();

        ShowRecipesKeybind = null;
        ShowUsesKeybind = null;
        PinItemKeybind = null;
        ToggleSidebarKeybind = null;
        NavigateBackKeybind = null;
        NavigateForwardKeybind = null;
        Instance = null;
    }

    /// <summary>
    /// Public Cross-Mod API for other QoL mods, wikis, and modpacks:
    /// - Call("Version") -> Version
    /// - Call("OpenItem", int itemId) / Call("OpenRecipes", int itemId) -> bool
    /// - Call("OpenUses", int itemId) -> bool
    /// - Call("OpenNpc", int npcNetId) -> bool
    /// - Call("PinItem", int itemId, [int quantity = 1]) -> bool
    /// - Call("UnpinItem", int itemId) -> bool
    /// - Call("IsPinned", int itemId) -> bool
    /// - Call("IsBookmarked", int itemId) -> bool
    /// - Call("PingItemChests", int itemId) -> int (number of chests highlighted)
    /// </summary>
    public override object? Call(params object[] args)
    {
        if (Main.dedServ || args == null || args.Length == 0 || args[0] is not string command)
            return null;

        switch (command)
        {
            case "Version":
                return Version;

            case "OpenItem":
            case "OpenRecipes":
                if (args.Length >= 2 && args[1] is int openId && openId > ItemID.None && openId < ItemLoader.ItemCount)
                {
                    UIManagerSystem.OpenInspector(openId, openUses: false);
                    return true;
                }
                return false;

            case "OpenUses":
                if (args.Length >= 2 && args[1] is int usesId && usesId > ItemID.None && usesId < ItemLoader.ItemCount)
                {
                    UIManagerSystem.OpenInspector(usesId, openUses: true);
                    return true;
                }
                return false;

            case "OpenNpc":
                if (args.Length >= 2 && args[1] is int npcId && npcId != 0 && UIManagerSystem.Inspector != null)
                {
                    InventoryScanner.ForceScanNow();
                    UIManagerSystem.Inspector.OpenNpc(npcId);
                    return true;
                }
                return false;

            case "PinItem":
                if (args.Length >= 2 && args[1] is int pinId && pinId > ItemID.None && pinId < ItemLoader.ItemCount)
                {
                    int qty = (args.Length >= 3 && args[2] is int q) ? Math.Clamp(q, 1, 9999) : 1;
                    PinManager.Pin(pinId, qty);
                    return true;
                }
                return false;

            case "UnpinItem":
                if (args.Length >= 2 && args[1] is int unpinId && unpinId > ItemID.None)
                {
                    PinManager.Unpin(unpinId);
                    return true;
                }
                return false;

            case "IsPinned":
                return args.Length >= 2 && args[1] is int chkPin && PinManager.IsPinned(chkPin);

            case "IsBookmarked":
                return args.Length >= 2 && args[1] is int chkBm && PinManager.IsBookmarked(chkBm);

            case "PingItemChests":
                if (args.Length >= 2 && args[1] is int pingId && pingId > ItemID.None)
                {
                    return WorldChestBeaconSystem.PingItemChests(pingId);
                }
                return 0;

            default:
                return null;
        }
    }
}
