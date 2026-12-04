#nullable enable
using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameInput;
using CraftFlow.UI.Theme;

namespace CraftFlow.UI.Primitives;

public readonly struct ScissorClipBackup
{
    public readonly Rectangle PreviousScissor;
    public readonly bool WasValid;

    public ScissorClipBackup(Rectangle previousScissor, bool wasValid)
    {
        PreviousScissor = previousScissor;
        WasValid = wasValid;
    }
}

public static class ScissorClipHelper
{
    private static RasterizerState? _scissorRasterizer;

    private static RasterizerState GetRasterizer()
        => _scissorRasterizer ??= new RasterizerState
        {
            CullMode = CullMode.None,
            ScissorTestEnable = true
        };

    public static void Unload()
    {
        RasterizerState? old = _scissorRasterizer;
        _scissorRasterizer = null;
        if (old != null && !Main.dedServ)
        {
            Main.QueueMainThreadAction(() => old.Dispose());
        }
    }

    public static bool BeginClip(SpriteBatch sb, Rectangle uiRect, out ScissorClipBackup backup, SamplerState? sampler = null)
    {
        GraphicsDevice gd = sb.GraphicsDevice;
        Rectangle prev = gd.ScissorRectangle;

        Vector2 topLeft = Vector2.Transform(new Vector2(uiRect.Left, uiRect.Top), Main.UIScaleMatrix);
        Vector2 bottomRight = Vector2.Transform(new Vector2(uiRect.Right, uiRect.Bottom), Main.UIScaleMatrix);

        Rectangle vp = gd.Viewport.Bounds;
        int x1 = Math.Clamp((int)MathF.Floor(topLeft.X), vp.Left, vp.Right);
        int y1 = Math.Clamp((int)MathF.Floor(topLeft.Y), vp.Top, vp.Bottom);
        int x2 = Math.Clamp((int)MathF.Ceiling(bottomRight.X), vp.Left, vp.Right);
        int y2 = Math.Clamp((int)MathF.Ceiling(bottomRight.Y), vp.Top, vp.Bottom);

        int w = Math.Max(0, x2 - x1);
        int h = Math.Max(0, y2 - y1);
        if (w <= 0 || h <= 0)
        {
            backup = new ScissorClipBackup(prev, false);
            return false;
        }

        sb.End();
        gd.ScissorRectangle = new Rectangle(x1, y1, w, h);
        sb.Begin(
            SpriteSortMode.Deferred,
            BlendState.AlphaBlend,
            sampler ?? SamplerState.LinearClamp,
            DepthStencilState.None,
            GetRasterizer(),
            null,
            Main.UIScaleMatrix);

        backup = new ScissorClipBackup(prev, true);
        return true;
    }

    public static void EndClip(SpriteBatch sb, in ScissorClipBackup backup)
    {
        if (!backup.WasValid)
            return;

        GraphicsDevice gd = sb.GraphicsDevice;
        sb.End();
        gd.ScissorRectangle = backup.PreviousScissor;
        sb.Begin(
            SpriteSortMode.Deferred,
            BlendState.AlphaBlend,
            SamplerState.LinearClamp,
            DepthStencilState.None,
            Main.Rasterizer,
            null,
            Main.UIScaleMatrix);
    }
}

public sealed class SmoothScrollContainer
{
    public Rectangle ViewportBounds { get; set; }
    public float ContentHeight { get; set; }
    public float ScrollStepPixels { get; set; } = 72f;

    public float TargetScroll { get; private set; }
    public float CurrentScroll { get; private set; }

    private bool _draggingThumb;
    private float _dragStartMouseY;
    private float _dragStartScroll;
    private float _scrollbarHoverAnim;

    public float MaxScroll => MathF.Max(0f, ContentHeight - ViewportBounds.Height);
    public bool HasScrollbar => ContentHeight > ViewportBounds.Height + 1f;

    public void ResetScroll()
    {
        TargetScroll = 0f;
        CurrentScroll = 0f;
    }

    public void SetTargetScroll(float value, bool snap = false)
    {
        TargetScroll = MathHelper.Clamp(value, 0f, MaxScroll);
        if (snap)
            CurrentScroll = TargetScroll;
    }

    public void Update(float deltaTime, bool acceptMouseWheel = true)
    {
        float max = MaxScroll;
        TargetScroll = MathHelper.Clamp(TargetScroll, 0f, max);

        Point mouse = new(Main.mouseX, Main.mouseY);
        bool inViewport = ViewportBounds.Contains(mouse);

        if (inViewport)
        {
            PlayerInput.LockVanillaMouseScroll("CraftFlow");
            if (acceptMouseWheel && PlayerInput.ScrollWheelDeltaForUI != 0)
            {
                float notches = PlayerInput.ScrollWheelDeltaForUI / 120f;
                TargetScroll = MathHelper.Clamp(TargetScroll - notches * ScrollStepPixels, 0f, max);
            }
        }

        Rectangle trackRect = GetTrackRect();
        Rectangle thumbRect = GetThumbRect(trackRect);
        bool overScrollbar = HasScrollbar && (trackRect.Contains(mouse) || _draggingThumb);
        _scrollbarHoverAnim = AnimationHelper.Damp(_scrollbarHoverAnim, overScrollbar ? 1f : 0f, 16f, deltaTime);

        if (HasScrollbar)
        {
            if (!_draggingThumb && UIButtonHelper.JustLeftClicked && trackRect.Contains(mouse))
            {
                UIButtonHelper.ConsumeLeftClick();
                if (thumbRect.Contains(mouse))
                {
                    _draggingThumb = true;
                    _dragStartMouseY = mouse.Y;
                    _dragStartScroll = TargetScroll;
                }
                else
                {
                    float clickRatio = (mouse.Y - trackRect.Y - thumbRect.Height * 0.5f) / MathF.Max(1f, trackRect.Height - thumbRect.Height);
                    TargetScroll = MathHelper.Clamp(clickRatio * max, 0f, max);
                    _draggingThumb = true;
                    _dragStartMouseY = mouse.Y;
                    _dragStartScroll = TargetScroll;
                }
            }

            if (_draggingThumb)
            {
                if (Main.mouseLeft)
                {
                    float trackTravel = MathF.Max(1f, trackRect.Height - thumbRect.Height);
                    float deltaY = mouse.Y - _dragStartMouseY;
                    TargetScroll = MathHelper.Clamp(_dragStartScroll + (deltaY / trackTravel) * max, 0f, max);
                }
                else
                {
                    _draggingThumb = false;
                }
            }
        }
        else
        {
            _draggingThumb = false;
        }

        CurrentScroll = AnimationHelper.Damp(CurrentScroll, TargetScroll, 20f, deltaTime);
    }

    public void DrawScrollbar(SpriteBatch sb, float opacity = 1f)
    {
        if (!HasScrollbar || opacity <= 0.01f)
            return;

        ThemePalette theme = UITheme.Current;
        Rectangle track = GetTrackRect();
        Rectangle thumb = GetThumbRect(track);

        ProceduralTextures.DrawPill(sb, track, theme.SubtleBorder * (0.6f * opacity), Color.Transparent);
        Color thumbColor = Color.Lerp(theme.TextMuted, theme.AccentBlue, _scrollbarHoverAnim) * opacity;
        ProceduralTextures.DrawPill(sb, thumb, thumbColor, Color.Transparent);
    }

    private Rectangle GetTrackRect()
        => new(ViewportBounds.Right - 6, ViewportBounds.Y + 2, 5, Math.Max(12, ViewportBounds.Height - 4));

    private Rectangle GetThumbRect(Rectangle track)
    {
        if (ContentHeight <= 0f)
            return track;

        float visibleRatio = MathHelper.Clamp(ViewportBounds.Height / ContentHeight, 0.08f, 1f);
        int thumbH = Math.Max(22, (int)(track.Height * visibleRatio));
        float scrollRatio = MaxScroll > 0.01f ? MathHelper.Clamp(CurrentScroll / MaxScroll, 0f, 1f) : 0f;
        int thumbY = track.Y + (int)((track.Height - thumbH) * scrollRatio);
        return new Rectangle(track.X, thumbY, track.Width, thumbH);
    }
}
