#nullable enable
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using CraftFlow.Common.Configs;

namespace CraftFlow.UI.Theme;

public static class UISoundHelper
{
    private static bool Enabled
    {
        get
        {
            if (Main.dedServ)
                return false;
            try
            {
                return ClientConfig.Instance.EnableUiSounds;
            }
            catch
            {
                return true;
            }
        }
    }

    public static void PlayClick()
    {
        if (Enabled)
            SoundEngine.PlaySound(SoundID.MenuTick with { Volume = 0.55f, Pitch = 0.06f });
    }

    public static void PlayTab()
    {
        if (Enabled)
            SoundEngine.PlaySound(SoundID.MenuTick with { Volume = 0.65f, Pitch = 0.14f });
    }

    public static void PlayOpen()
    {
        if (Enabled)
            SoundEngine.PlaySound(SoundID.MenuOpen with { Volume = 0.72f });
    }

    public static void PlayClose()
    {
        if (Enabled)
            SoundEngine.PlaySound(SoundID.MenuClose with { Volume = 0.72f });
    }

    public static void PlayPin()
    {
        if (Enabled)
            SoundEngine.PlaySound(SoundID.Grab with { Volume = 0.68f, Pitch = 0.15f });
    }

    public static void PlayPing()
    {
        if (Enabled)
            SoundEngine.PlaySound(SoundID.MaxMana with { Volume = 0.68f, Pitch = 0.25f });
    }

    public static void PlayComplete()
    {
        if (Enabled)
            SoundEngine.PlaySound(SoundID.ResearchComplete with { Volume = 0.72f });
    }
}
