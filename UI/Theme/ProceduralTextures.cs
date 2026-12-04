#nullable enable
using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;

namespace CraftFlow.UI.Theme;

public enum UIGlyphKind : byte
{
    None = 0,
    ChevronLeft,
    ChevronRight,
    CloseCross,
    MinimizeDash,
    Plus,
    GridAll,
    ResetDock,
    SearchMagnifier,
    ThemePalette,
    SettingsGear,
    PinTack,
    SortArrows,
    ListRows,
    TreeHierarchy,
    RadarPing,
    SidebarPanel
}

public static class ProceduralTextures
{
    public const int PanelCornerSlice = 12;
    public const int SmallCornerSlice = 8;
    public const int PillCornerSlice = 11;
    public const int ShadowCornerSlice = 20;

    private static bool _initialized;

    public static Texture2D? Pixel { get; private set; }
    public static Texture2D? PanelFill { get; private set; }
    public static Texture2D? PanelBorder { get; private set; }
    public static Texture2D? SmallFill { get; private set; }
    public static Texture2D? SmallBorder { get; private set; }
    public static Texture2D? PillFill { get; private set; }
    public static Texture2D? PillBorder { get; private set; }
    public static Texture2D? SoftShadow { get; private set; }
    public static Texture2D? CircleFill { get; private set; }
    public static Texture2D? CircleRing { get; private set; }
    public static Texture2D? RadialGlow { get; private set; }
    public static Texture2D? SoftHudScrim { get; private set; }

    public static bool EnsureInitialized()
    {
        if (_initialized && Pixel is { IsDisposed: false })
            return true;

        if (Main.dedServ || Main.graphics?.GraphicsDevice == null)
            return false;

        GraphicsDevice gd = Main.graphics.GraphicsDevice;

        Pixel = CreateSolidPixel(gd);
        PanelFill = CreateRoundedRectFill(gd, size: 64, radius: 9f);
        PanelBorder = CreateRoundedRectBorder(gd, size: 64, radius: 9f, thickness: 1.25f);
        SmallFill = CreateRoundedRectFill(gd, size: 32, radius: 5.5f);
        SmallBorder = CreateRoundedRectBorder(gd, size: 32, radius: 5.5f, thickness: 1.15f);
        PillFill = CreateRoundedRectFill(gd, size: 32, radius: 9f);
        PillBorder = CreateRoundedRectBorder(gd, size: 32, radius: 9f, thickness: 1.15f);
        SoftShadow = CreateSoftShadow(gd, size: 64, radius: 12f, blur: 12f);
        CircleFill = CreateCircle(gd, size: 24);
        CircleRing = CreateCircleRing(gd, size: 24, thickness: 2.2f);
        RadialGlow = CreateRadialGlow(gd, size: 48);
        SoftHudScrim = CreateSoftHudScrim(gd, width: 64, height: 16);

        _initialized = true;
        return true;
    }

    public static void Unload()
    {
        if (!_initialized)
            return;

        _initialized = false;
        Texture2D?[] textures =
        [
            Pixel, PanelFill, PanelBorder, SmallFill, SmallBorder,
            PillFill, PillBorder, SoftShadow, CircleFill, CircleRing,
            RadialGlow, SoftHudScrim
        ];

        Pixel = null;
        PanelFill = null;
        PanelBorder = null;
        SmallFill = null;
        SmallBorder = null;
        PillFill = null;
        PillBorder = null;
        SoftShadow = null;
        CircleFill = null;
        CircleRing = null;
        RadialGlow = null;
        SoftHudScrim = null;

        if (!Main.dedServ)
        {
            Main.QueueMainThreadAction(() =>
            {
                foreach (Texture2D? tex in textures)
                {
                    tex?.Dispose();
                }
            });
        }
    }

    public static void DrawPanel(
        SpriteBatch sb,
        Rectangle rect,
        Color fillColor,
        Color borderColor,
        bool withShadow = false,
        Color? outerOutlineColor = null)
    {
        if (!EnsureInitialized() || rect.Width <= 0 || rect.Height <= 0)
            return;

        ThemePalette theme = UITheme.Current;
        float alphaRatio = fillColor.A / 255f;

        if (withShadow && SoftShadow != null)
        {
            Rectangle shadowRect = new(rect.X - 10, rect.Y - 7, rect.Width + 20, rect.Height + 20);
            DrawNineSlice(sb, SoftShadow, shadowRect, ShadowCornerSlice, theme.ShadowColor * MathHelper.Clamp(alphaRatio * 1.1f, 0f, 1f));
        }

        // Crisp dark outer 1px silhouette (native Terraria window readability over bright backgrounds)
        Color outer = outerOutlineColor ?? (theme.OuterOutline * MathHelper.Clamp(alphaRatio * 1.12f, 0f, 1f));
        if (PanelBorder != null && outer.A > 0)
        {
            Rectangle outerRect = new(rect.X - 1, rect.Y - 1, rect.Width + 2, rect.Height + 2);
            DrawNineSlice(sb, PanelBorder, outerRect, PanelCornerSlice, outer);
        }

        if (PanelFill != null && fillColor.A > 0)
            DrawNineSlice(sb, PanelFill, rect, PanelCornerSlice, fillColor);

        if (PanelBorder != null && borderColor.A > 0)
            DrawNineSlice(sb, PanelBorder, rect, PanelCornerSlice, borderColor);

        // Subtle 1px top inner specular highlight (polished dark glass sheen)
        if (Pixel != null && rect.Width > 20 && alphaRatio > 0.05f)
        {
            Rectangle topSheen = new(rect.X + 9, rect.Y + 1, rect.Width - 18, 1);
            sb.Draw(Pixel, topSheen, Color.White * (0.09f * alphaRatio));
        }
    }

    public static void DrawRadialGlow(SpriteBatch sb, Rectangle bounds, Color color)
    {
        if (!EnsureInitialized() || RadialGlow == null || bounds.Width <= 0 || bounds.Height <= 0)
            return;

        sb.Draw(RadialGlow, bounds, color);
    }

    public static void DrawSoftScrim(SpriteBatch sb, Rectangle bounds, Color color)
    {
        if (!EnsureInitialized() || SoftHudScrim == null || bounds.Width <= 0 || bounds.Height <= 0)
            return;

        sb.Draw(SoftHudScrim, bounds, color);
    }

    public static void DrawSlotBox(SpriteBatch sb, Rectangle rect, Color fillColor, Color borderColor)
    {
        if (!EnsureInitialized() || rect.Width <= 0 || rect.Height <= 0)
            return;

        if (SmallFill != null && fillColor.A > 0)
            DrawNineSlice(sb, SmallFill, rect, SmallCornerSlice, fillColor);

        if (SmallBorder != null && borderColor.A > 0)
            DrawNineSlice(sb, SmallBorder, rect, SmallCornerSlice, borderColor);
    }

    public static void DrawPill(SpriteBatch sb, Rectangle rect, Color fillColor, Color borderColor)
    {
        if (!EnsureInitialized() || rect.Width <= 0 || rect.Height <= 0)
            return;

        if (PillFill != null && fillColor.A > 0)
            DrawNineSlice(sb, PillFill, rect, PillCornerSlice, fillColor);

        if (PillBorder != null && borderColor.A > 0)
            DrawNineSlice(sb, PillBorder, rect, PillCornerSlice, borderColor);
    }

    public static void DrawDragGrip(SpriteBatch sb, int x, int centerY, Color color)
    {
        if (!EnsureInitialized() || Pixel == null || color.A == 0)
            return;

        int startY = centerY - 5;
        for (int row = 0; row < 3; row++)
        {
            int dy = startY + row * 4;
            sb.Draw(Pixel, new Rectangle(x, dy, 2, 2), color);
            sb.Draw(Pixel, new Rectangle(x + 4, dy, 2, 2), color);
        }
    }

    public static void DrawGlyph(SpriteBatch sb, UIGlyphKind kind, Rectangle box, Color color)
    {
        if (kind == UIGlyphKind.None || !EnsureInitialized() || Pixel == null || color.A == 0)
            return;

        Vector2 c = new(box.X + box.Width * 0.5f, box.Y + box.Height * 0.5f);

        switch (kind)
        {
            case UIGlyphKind.ChevronLeft:
            {
                Vector2 top = new(c.X + 2.2f, c.Y - 4.5f);
                Vector2 mid = new(c.X - 2.6f, c.Y);
                Vector2 bot = new(c.X + 2.2f, c.Y + 4.5f);
                DrawLine(sb, top, mid, color, 1.85f);
                DrawLine(sb, mid, bot, color, 1.85f);
                break;
            }

            case UIGlyphKind.ChevronRight:
            {
                Vector2 top = new(c.X - 2.2f, c.Y - 4.5f);
                Vector2 mid = new(c.X + 2.6f, c.Y);
                Vector2 bot = new(c.X - 2.2f, c.Y + 4.5f);
                DrawLine(sb, top, mid, color, 1.85f);
                DrawLine(sb, mid, bot, color, 1.85f);
                break;
            }

            case UIGlyphKind.CloseCross:
            {
                const float r = 4.2f;
                DrawLine(sb, new Vector2(c.X - r, c.Y - r), new Vector2(c.X + r, c.Y + r), color, 1.85f);
                DrawLine(sb, new Vector2(c.X - r, c.Y + r), new Vector2(c.X + r, c.Y - r), color, 1.85f);
                break;
            }

            case UIGlyphKind.MinimizeDash:
            {
                sb.Draw(Pixel, new Rectangle((int)MathF.Round(c.X - 4.5f), (int)MathF.Round(c.Y - 1f), 9, 2), color);
                break;
            }

            case UIGlyphKind.Plus:
            {
                int cx = (int)MathF.Round(c.X);
                int cy = (int)MathF.Round(c.Y);
                sb.Draw(Pixel, new Rectangle(cx - 4, cy - 1, 9, 2), color);
                sb.Draw(Pixel, new Rectangle(cx - 1, cy - 4, 2, 9), color);
                break;
            }

            case UIGlyphKind.GridAll:
            {
                int gx = (int)MathF.Round(c.X - 6f);
                int gy = (int)MathF.Round(c.Y - 6f);
                sb.Draw(Pixel, new Rectangle(gx, gy, 5, 5), color);
                sb.Draw(Pixel, new Rectangle(gx + 7, gy, 5, 5), color);
                sb.Draw(Pixel, new Rectangle(gx, gy + 7, 5, 5), color);
                sb.Draw(Pixel, new Rectangle(gx + 7, gy + 7, 5, 5), color);
                break;
            }

            case UIGlyphKind.ResetDock:
            {
                // Crisp dock-frame icon: outer corner frame + inward diagonal snap arrow
                int rx = (int)MathF.Round(c.X - 5f);
                int ry = (int)MathF.Round(c.Y - 5f);
                sb.Draw(Pixel, new Rectangle(rx, ry, 10, 2), color);
                sb.Draw(Pixel, new Rectangle(rx + 8, ry, 2, 10), color);
                sb.Draw(Pixel, new Rectangle(rx, ry + 8, 6, 2), color);
                sb.Draw(Pixel, new Rectangle(rx, ry + 4, 2, 6), color);
                DrawLine(sb, new Vector2(c.X - 4f, c.Y + 4f), new Vector2(c.X + 2.5f, c.Y - 2.5f), color, 1.7f);
                break;
            }

            case UIGlyphKind.SearchMagnifier:
            {
                if (CircleRing != null)
                {
                    Rectangle ring = new((int)MathF.Round(c.X - 6f), (int)MathF.Round(c.Y - 6f), 10, 10);
                    sb.Draw(CircleRing, ring, color);
                }
                DrawLine(sb, new Vector2(c.X + 2.2f, c.Y + 2.2f), new Vector2(c.X + 6.0f, c.Y + 6.0f), color, 1.9f);
                break;
            }

            case UIGlyphKind.ThemePalette:
            {
                if (CircleRing != null)
                {
                    Rectangle ring = new((int)MathF.Round(c.X - 5.5f), (int)MathF.Round(c.Y - 5.5f), 11, 11);
                    sb.Draw(CircleRing, ring, color);
                }
                if (CircleFill != null)
                {
                    sb.Draw(CircleFill, new Rectangle((int)MathF.Round(c.X - 3f), (int)MathF.Round(c.Y - 3f), 3, 3), color);
                    sb.Draw(CircleFill, new Rectangle((int)MathF.Round(c.X + 1f), (int)MathF.Round(c.Y - 2f), 3, 3), color);
                    sb.Draw(CircleFill, new Rectangle((int)MathF.Round(c.X - 1f), (int)MathF.Round(c.Y + 1f), 3, 3), color);
                }
                break;
            }

            case UIGlyphKind.SettingsGear:
            {
                int cx = (int)MathF.Round(c.X);
                int cy = (int)MathF.Round(c.Y);
                // Crisp 4-axis gear teeth + central ring
                sb.Draw(Pixel, new Rectangle(cx - 1, cy - 6, 2, 12), color);
                sb.Draw(Pixel, new Rectangle(cx - 6, cy - 1, 12, 2), color);
                DrawLine(sb, new Vector2(c.X - 4.2f, c.Y - 4.2f), new Vector2(c.X + 4.2f, c.Y + 4.2f), color, 1.8f);
                DrawLine(sb, new Vector2(c.X - 4.2f, c.Y + 4.2f), new Vector2(c.X + 4.2f, c.Y - 4.2f), color, 1.8f);
                if (CircleFill != null)
                {
                    sb.Draw(CircleFill, new Rectangle(cx - 4, cy - 4, 8, 8), color);
                    Color hole = UITheme.Current.HeaderBg;
                    sb.Draw(CircleFill, new Rectangle(cx - 2, cy - 2, 4, 4), hole);
                }
                break;
            }

            case UIGlyphKind.PinTack:
            {
                // Crisp pushpin silhouette
                int cx = (int)MathF.Round(c.X);
                int cy = (int)MathF.Round(c.Y);
                sb.Draw(Pixel, new Rectangle(cx - 4, cy - 5, 8, 2), color);
                sb.Draw(Pixel, new Rectangle(cx - 3, cy - 3, 6, 3), color);
                sb.Draw(Pixel, new Rectangle(cx - 5, cy, 10, 2), color);
                sb.Draw(Pixel, new Rectangle(cx - 1, cy + 2, 2, 4), color);
                break;
            }

            case UIGlyphKind.SortArrows:
            {
                // Clean dual up/down sort arrows
                float lx = c.X - 2.6f;
                float rx = c.X + 2.6f;
                DrawLine(sb, new Vector2(lx, c.Y + 4.5f), new Vector2(lx, c.Y - 4.5f), color, 1.6f);
                DrawLine(sb, new Vector2(lx - 2.4f, c.Y - 2.0f), new Vector2(lx, c.Y - 4.5f), color, 1.5f);
                DrawLine(sb, new Vector2(lx + 2.4f, c.Y - 2.0f), new Vector2(lx, c.Y - 4.5f), color, 1.5f);

                DrawLine(sb, new Vector2(rx, c.Y - 4.5f), new Vector2(rx, c.Y + 4.5f), color, 1.6f);
                DrawLine(sb, new Vector2(rx - 2.4f, c.Y + 2.0f), new Vector2(rx, c.Y + 4.5f), color, 1.5f);
                DrawLine(sb, new Vector2(rx + 2.4f, c.Y + 2.0f), new Vector2(rx, c.Y + 4.5f), color, 1.5f);
                break;
            }

            case UIGlyphKind.ListRows:
            {
                int lx = (int)MathF.Round(c.X - 5f);
                int ty = (int)MathF.Round(c.Y - 4.5f);
                for (int r = 0; r < 3; r++)
                {
                    int ry = ty + r * 4;
                    sb.Draw(Pixel, new Rectangle(lx, ry, 2, 2), color);
                    sb.Draw(Pixel, new Rectangle(lx + 3, ry, 7, 2), color);
                }
                break;
            }

            case UIGlyphKind.TreeHierarchy:
            {
                int cx = (int)MathF.Round(c.X);
                int cy = (int)MathF.Round(c.Y);
                sb.Draw(Pixel, new Rectangle(cx - 2, cy - 6, 4, 4), color);
                sb.Draw(Pixel, new Rectangle(cx - 1, cy - 2, 2, 3), color);
                sb.Draw(Pixel, new Rectangle(cx - 5, cy, 10, 2), color);
                sb.Draw(Pixel, new Rectangle(cx - 6, cy + 2, 4, 4), color);
                sb.Draw(Pixel, new Rectangle(cx + 2, cy + 2, 4, 4), color);
                break;
            }

            case UIGlyphKind.RadarPing:
            {
                int cx = (int)MathF.Round(c.X);
                int cy = (int)MathF.Round(c.Y);
                if (CircleRing != null)
                    sb.Draw(CircleRing, new Rectangle(cx - 5, cy - 5, 10, 10), color);
                if (CircleFill != null)
                    sb.Draw(CircleFill, new Rectangle(cx - 2, cy - 2, 4, 4), color);
                sb.Draw(Pixel, new Rectangle(cx - 1, cy - 7, 2, 2), color);
                sb.Draw(Pixel, new Rectangle(cx - 1, cy + 5, 2, 2), color);
                sb.Draw(Pixel, new Rectangle(cx - 7, cy - 1, 2, 2), color);
                sb.Draw(Pixel, new Rectangle(cx + 5, cy - 1, 2, 2), color);
                break;
            }

            case UIGlyphKind.SidebarPanel:
            {
                int lx = (int)MathF.Round(c.X - 6f);
                int ty = (int)MathF.Round(c.Y - 5f);
                sb.Draw(Pixel, new Rectangle(lx, ty, 12, 1), color);
                sb.Draw(Pixel, new Rectangle(lx, ty + 9, 12, 1), color);
                sb.Draw(Pixel, new Rectangle(lx, ty, 1, 10), color);
                sb.Draw(Pixel, new Rectangle(lx + 11, ty, 1, 10), color);
                sb.Draw(Pixel, new Rectangle(lx + 7, ty + 1, 4, 8), color * 0.75f);
                break;
            }
        }
    }

    public static void DrawResizeGrip(SpriteBatch sb, Rectangle panelBounds, Color color)
    {
        if (!EnsureInitialized() || Pixel == null || color.A == 0)
            return;

        float rx = panelBounds.Right - 4f;
        float by = panelBounds.Bottom - 4f;
        DrawLine(sb, new Vector2(rx - 8f, by), new Vector2(rx, by - 8f), color, 1.5f);
        DrawLine(sb, new Vector2(rx - 4f, by), new Vector2(rx, by - 4f), color, 1.5f);
    }

    public static void DrawHorizontalArrow(SpriteBatch sb, Vector2 start, Vector2 end, Color color, bool pointLeft)
    {
        if (!EnsureInitialized() || Pixel == null || color.A == 0)
            return;

        DrawLine(sb, start, end, color, 1.8f);
        if (pointLeft)
        {
            DrawLine(sb, start, new Vector2(start.X + 4.5f, start.Y - 4f), color, 1.8f);
            DrawLine(sb, start, new Vector2(start.X + 4.5f, start.Y + 4f), color, 1.8f);
        }
        else
        {
            DrawLine(sb, end, new Vector2(end.X - 4.5f, end.Y - 4f), color, 1.8f);
            DrawLine(sb, end, new Vector2(end.X - 4.5f, end.Y + 4f), color, 1.8f);
        }
    }

    public static void DrawRect(SpriteBatch sb, Rectangle rect, Color color)
    {
        if (!EnsureInitialized() || Pixel == null || rect.Width <= 0 || rect.Height <= 0)
            return;

        sb.Draw(Pixel, rect, color);
    }

    public static void DrawLine(SpriteBatch sb, Vector2 start, Vector2 end, Color color, float thickness = 2f)
    {
        if (!EnsureInitialized() || Pixel == null)
            return;

        Vector2 delta = end - start;
        float length = delta.Length();
        if (length < 0.5f)
            return;

        float angle = MathF.Atan2(delta.Y, delta.X);
        sb.Draw(
            Pixel,
            start,
            null,
            color,
            angle,
            new Vector2(0f, 0.5f),
            new Vector2(length, thickness),
            SpriteEffects.None,
            0f);
    }

    public static void DrawCubicBezier(SpriteBatch sb, Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3, Color color, float thickness = 2f, int segments = 18)
    {
        if (!EnsureInitialized() || Pixel == null || segments < 2)
            return;

        Vector2 prev = p0;
        float invSegments = 1f / segments;
        for (int i = 1; i <= segments; i++)
        {
            float t = i * invSegments;
            float u = 1f - t;
            float tt = t * t;
            float uu = u * u;
            float uuu = uu * u;
            float ttt = tt * t;

            Vector2 next = uuu * p0 + 3f * uu * t * p1 + 3f * u * tt * p2 + ttt * p3;
            Vector2 dir = next - prev;
            float len = dir.Length();
            if (len > 0.001f)
            {
                Vector2 extended = next + dir * (0.6f / len);
                DrawLine(sb, prev, extended, color, thickness);
            }
            prev = next;
        }
    }

    public static void DrawNineSlice(SpriteBatch sb, Texture2D tex, Rectangle dest, int corner, Color color)
    {
        int texW = tex.Width;
        int texH = tex.Height;

        int cw = Math.Min(corner, dest.Width / 2);
        int ch = Math.Min(corner, dest.Height / 2);
        int midDestW = dest.Width - cw * 2;
        int midDestH = dest.Height - ch * 2;

        int srcMidW = texW - corner * 2;
        int srcMidH = texH - corner * 2;

        if (cw > 0 && ch > 0)
        {
            sb.Draw(tex, new Rectangle(dest.X, dest.Y, cw, ch), new Rectangle(0, 0, corner, corner), color);
            sb.Draw(tex, new Rectangle(dest.Right - cw, dest.Y, cw, ch), new Rectangle(texW - corner, 0, corner, corner), color);
            sb.Draw(tex, new Rectangle(dest.X, dest.Bottom - ch, cw, ch), new Rectangle(0, texH - corner, corner, corner), color);
            sb.Draw(tex, new Rectangle(dest.Right - cw, dest.Bottom - ch, cw, ch), new Rectangle(texW - corner, texH - corner, corner, corner), color);
        }

        if (midDestW > 0 && ch > 0)
        {
            sb.Draw(tex, new Rectangle(dest.X + cw, dest.Y, midDestW, ch), new Rectangle(corner, 0, srcMidW, corner), color);
            sb.Draw(tex, new Rectangle(dest.X + cw, dest.Bottom - ch, midDestW, ch), new Rectangle(corner, texH - corner, srcMidW, corner), color);
        }

        if (cw > 0 && midDestH > 0)
        {
            sb.Draw(tex, new Rectangle(dest.X, dest.Y + ch, cw, midDestH), new Rectangle(0, corner, corner, srcMidH), color);
            sb.Draw(tex, new Rectangle(dest.Right - cw, dest.Y + ch, cw, midDestH), new Rectangle(texW - corner, corner, corner, srcMidH), color);
        }

        if (midDestW > 0 && midDestH > 0)
        {
            sb.Draw(sbTex: tex, destRect: new Rectangle(dest.X + cw, dest.Y + ch, midDestW, midDestH), srcRect: new Rectangle(corner, corner, srcMidW, srcMidH), color: color);
        }
    }

    private static void Draw(this SpriteBatch sb, Texture2D sbTex, Rectangle destRect, Rectangle srcRect, Color color)
        => sb.Draw(sbTex, destRect, srcRect, color);

    private static Texture2D CreateSolidPixel(GraphicsDevice gd)
    {
        Texture2D tex = new(gd, 1, 1, false, SurfaceFormat.Color);
        tex.SetData([new Color(255, 255, 255, 255)]);
        return tex;
    }

    private static float SignedDistanceRoundedBox(Vector2 p, Vector2 halfSize, float radius)
    {
        Vector2 q = new Vector2(MathF.Abs(p.X), MathF.Abs(p.Y)) - (halfSize - new Vector2(radius));
        float outside = new Vector2(MathF.Max(q.X, 0f), MathF.Max(q.Y, 0f)).Length();
        float inside = MathF.Min(MathF.Max(q.X, q.Y), 0f);
        return outside + inside - radius;
    }

    private static Color PremultipliedWhite(float alpha)
    {
        byte b = (byte)Math.Clamp((int)MathF.Round(alpha * 255f), 0, 255);
        return new Color(b, b, b, b);
    }

    private static Texture2D CreateRoundedRectFill(GraphicsDevice gd, int size, float radius)
    {
        Texture2D tex = new(gd, size, size, false, SurfaceFormat.Color);
        Color[] data = new Color[size * size];
        Vector2 center = new(size * 0.5f, size * 0.5f);
        Vector2 half = new(size * 0.5f - 0.5f, size * 0.5f - 0.5f);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                Vector2 p = new Vector2(x + 0.5f, y + 0.5f) - center;
                float sdf = SignedDistanceRoundedBox(p, half, radius);
                float alpha = Math.Clamp(0.5f - sdf, 0f, 1f);
                data[y * size + x] = PremultipliedWhite(alpha);
            }
        }

        tex.SetData(data);
        return tex;
    }

    private static Texture2D CreateRoundedRectBorder(GraphicsDevice gd, int size, float radius, float thickness)
    {
        Texture2D tex = new(gd, size, size, false, SurfaceFormat.Color);
        Color[] data = new Color[size * size];
        Vector2 center = new(size * 0.5f, size * 0.5f);
        Vector2 half = new(size * 0.5f - 0.5f, size * 0.5f - 0.5f);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                Vector2 p = new Vector2(x + 0.5f, y + 0.5f) - center;
                float sdf = SignedDistanceRoundedBox(p, half, radius);
                float outerCoverage = Math.Clamp(0.5f - sdf, 0f, 1f);
                float innerCoverage = Math.Clamp(0.5f - (sdf + thickness), 0f, 1f);
                float ringAlpha = Math.Clamp(outerCoverage - innerCoverage, 0f, 1f);
                data[y * size + x] = PremultipliedWhite(ringAlpha);
            }
        }

        tex.SetData(data);
        return tex;
    }

    private static Texture2D CreateSoftShadow(GraphicsDevice gd, int size, float radius, float blur)
    {
        Texture2D tex = new(gd, size, size, false, SurfaceFormat.Color);
        Color[] data = new Color[size * size];
        Vector2 center = new(size * 0.5f, size * 0.5f);
        Vector2 half = new(size * 0.5f - blur, size * 0.5f - blur);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                Vector2 p = new Vector2(x + 0.5f, y + 0.5f) - center;
                float sdf = SignedDistanceRoundedBox(p, half, radius);
                float t = Math.Clamp(1f - sdf / blur, 0f, 1f);
                float smooth = t * t * (3f - 2f * t);
                data[y * size + x] = PremultipliedWhite(smooth);
            }
        }

        tex.SetData(data);
        return tex;
    }

    private static Texture2D CreateCircle(GraphicsDevice gd, int size)
    {
        Texture2D tex = new(gd, size, size, false, SurfaceFormat.Color);
        Color[] data = new Color[size * size];
        Vector2 center = new(size * 0.5f, size * 0.5f);
        float radius = size * 0.5f - 1f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dist = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), center);
                float alpha = Math.Clamp(0.5f - (dist - radius), 0f, 1f);
                data[y * size + x] = PremultipliedWhite(alpha);
            }
        }

        tex.SetData(data);
        return tex;
    }

    private static Texture2D CreateCircleRing(GraphicsDevice gd, int size, float thickness)
    {
        Texture2D tex = new(gd, size, size, false, SurfaceFormat.Color);
        Color[] data = new Color[size * size];
        Vector2 center = new(size * 0.5f, size * 0.5f);
        float radius = size * 0.5f - 1.5f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dist = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), center);
                float sdf = dist - radius;
                float outer = Math.Clamp(0.5f - sdf, 0f, 1f);
                float inner = Math.Clamp(0.5f - (sdf + thickness), 0f, 1f);
                data[y * size + x] = PremultipliedWhite(Math.Clamp(outer - inner, 0f, 1f));
            }
        }

        tex.SetData(data);
        return tex;
    }

    private static Texture2D CreateRadialGlow(GraphicsDevice gd, int size)
    {
        Texture2D tex = new(gd, size, size, false, SurfaceFormat.Color);
        Color[] data = new Color[size * size];
        Vector2 center = new(size * 0.5f, size * 0.5f);
        float maxR = size * 0.5f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float r = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), center) / maxR;
                float t = Math.Clamp(1f - r, 0f, 1f);
                float alpha = MathF.Pow(t, 2.2f);
                data[y * size + x] = PremultipliedWhite(alpha);
            }
        }

        tex.SetData(data);
        return tex;
    }

    private static Texture2D CreateSoftHudScrim(GraphicsDevice gd, int width, int height)
    {
        Texture2D tex = new(gd, width, height, false, SurfaceFormat.Color);
        Color[] data = new Color[width * height];

        for (int y = 0; y < height; y++)
        {
            float vy = (y + 0.5f) / height;
            // Gentle feather on very top & bottom 18% so adjacent HUD rows have zero hard edges
            float yFade = Math.Clamp(MathF.Min(vy / 0.18f, (1f - vy) / 0.18f), 0f, 1f);
            float ySmooth = yFade * yFade * (3f - 2f * yFade);

            for (int x = 0; x < width; x++)
            {
                float vx = (x + 0.5f) / width;
                float xFade;
                if (vx < 0.06f)
                {
                    float t = vx / 0.06f;
                    xFade = t * t * (3f - 2f * t);
                }
                else if (vx < 0.78f)
                {
                    xFade = 1f;
                }
                else
                {
                    float t = 1f - (vx - 0.78f) / 0.22f;
                    t = Math.Clamp(t, 0f, 1f);
                    xFade = t * t * (3f - 2f * t);
                }

                data[y * width + x] = PremultipliedWhite(xFade * ySmooth);
            }
        }

        tex.SetData(data);
        return tex;
    }
}
