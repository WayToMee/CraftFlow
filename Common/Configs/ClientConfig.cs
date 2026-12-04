#nullable enable
using System.ComponentModel;
using Terraria.ModLoader.Config;

namespace CraftFlow.Common.Configs;

public enum ThemePreset
{
    ObsidianGlass,
    SlateMinimal,
    ClassicTerraria,
    AetherShimmer
}

public enum SidebarAnchor
{
    Right,
    Left
}

public sealed class ClientConfig : ModConfig
{
    public override ConfigScope Mode => ConfigScope.ClientSide;

    public static ClientConfig Instance => Terraria.ModLoader.ModContent.GetInstance<ClientConfig>();

    [Header("Appearance")]
    [DefaultValue(ThemePreset.ObsidianGlass)]
    public ThemePreset Theme { get; set; } = ThemePreset.ObsidianGlass;

    [Range(0.45f, 1.0f)]
    [Increment(0.01f)]
    [Slider]
    [DefaultValue(0.88f)]
    public float PanelOpacity { get; set; } = 0.88f;

    [Range(32, 52)]
    [Increment(2)]
    [Slider]
    [DefaultValue(36)]
    public int SidebarSlotSize { get; set; } = 36;

    [Range(4, 14)]
    [Increment(1)]
    [Slider]
    [DefaultValue(6)]
    public int SidebarMaxColumns { get; set; } = 6;

    [DefaultValue(true)]
    public bool EnableUiSounds { get; set; } = true;

    [Header("SidebarAndSearch")]
    [DefaultValue(SidebarAnchor.Right)]
    public SidebarAnchor SidebarPosition { get; set; } = SidebarAnchor.Right;

    [DefaultValue(true)]
    public bool AutoOpenWithInventory { get; set; } = true;

    [DefaultValue(true)]
    public bool ShowBookmarksBar { get; set; } = true;

    [DefaultValue(true)]
    public bool EnableFuzzySearch { get; set; } = true;

    [DefaultValue(true)]
    public bool EnableKeyboardLayoutFallback { get; set; } = true;

    [Header("TrackerAndStorage")]
    [DefaultValue(true)]
    public bool ScanPersonalBanks { get; set; } = true;

    [DefaultValue(false)]
    public bool AlwaysScanVoidVault { get; set; } = false;

    [DefaultValue(true)]
    public bool ScanNearbyChests { get; set; } = true;

    [Range(10, 120)]
    [Increment(5)]
    [Slider]
    [DefaultValue(45)]
    public int NearbyChestRadiusTiles { get; set; } = 45;

    [DefaultValue(true)]
    public bool EnableMagicStorageIntegration { get; set; } = true;

    [DefaultValue(true)]
    public bool HighlightNeededItemsInSlots { get; set; } = true;

    [DefaultValue(true)]
    public bool ShowNeededForPinnedTooltip { get; set; } = true;

    [DefaultValue(false)]
    public bool AutoUnpinCompleted { get; set; } = false;

    [DefaultValue(false)]
    public bool HideCompletedMaterialsInHud { get; set; } = false;

    [Range(0.75f, 1.5f)]
    [Increment(0.05f)]
    [Slider]
    [DefaultValue(1.0f)]
    public float HudScale { get; set; } = 1.0f;
}
