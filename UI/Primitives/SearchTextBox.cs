#nullable enable
using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameInput;
using Terraria.Localization;
using CraftFlow.Common.Systems;
using CraftFlow.UI.Theme;

namespace CraftFlow.UI.Primitives;

public sealed class SearchTextBox
{
    public Rectangle Bounds { get; set; }
    public string Placeholder { get; set; } = string.Empty;
    public string? SyntaxHelpTooltip { get; set; }
    public bool ShowSearchIcon { get; set; } = true;
    public bool AllowHighlightToggle { get; set; }
    public bool IsHighlightActive { get; private set; }
    public bool IsFocused { get; private set; }
    public string Text { get; private set; } = string.Empty;

    public event Action<string>? OnTextChanged;
    public event Action<bool>? OnSubmitEnter; // bool = Shift held
    public event Action<bool>? OnHighlightToggled;

    private float _focusAnim;
    private float _caretBlinkTimer;
    private bool _pendingUnblockInput;
    private double _lastLeftClickSeconds;

    public void SetText(string value, bool notify = true)
    {
        string clean = value ?? string.Empty;
        if (string.Equals(Text, clean, StringComparison.Ordinal))
            return;

        Text = clean;
        if (notify)
            OnTextChanged?.Invoke(Text);
    }

    public void Focus()
    {
        _pendingUnblockInput = false;
        if (!IsFocused)
        {
            IsFocused = true;
            _caretBlinkTimer = 0f;
            Main.clrInput();
        }
    }

    public void Unfocus()
    {
        if (IsFocused || _pendingUnblockInput)
        {
            IsFocused = false;
            _pendingUnblockInput = false;
            Main.blockInput = false;
        }
    }

    public void Update(float deltaTime)
    {
        if (_pendingUnblockInput)
        {
            _pendingUnblockInput = false;
            if (!IsFocused)
                Main.blockInput = false;
        }
        Point mouse = new(Main.mouseX, Main.mouseY);
        bool hovered = Bounds.Contains(mouse);
        Rectangle clearBtn = GetClearButtonRect();
        bool overClear = Text.Length > 0 && clearBtn.Contains(mouse);

        if (overClear)
        {
            HoverCaptureSystem.RequestSimpleTooltip(Language.GetTextValue("Mods.CraftFlow.UI.Sidebar.ClearSearch"));
        }
        else if (ShowSearchIcon && !string.IsNullOrEmpty(SyntaxHelpTooltip))
        {
            Rectangle iconBox = new(Bounds.X + 4, Bounds.Y + 2, 20, Bounds.Height - 4);
            if (iconBox.Contains(mouse))
                HoverCaptureSystem.RequestSimpleTooltip(SyntaxHelpTooltip);
        }

        if (UIButtonHelper.JustLeftClicked)
        {
            if (overClear)
            {
                UIButtonHelper.ConsumeLeftClick();
                SetText(string.Empty);
                Focus();
            }
            else if (hovered)
            {
                UIButtonHelper.ConsumeLeftClick();
                double now = Main.gameTimeCache.TotalGameTime.TotalSeconds;
                if (AllowHighlightToggle && (now - _lastLeftClickSeconds) < 0.34)
                {
                    _lastLeftClickSeconds = 0;
                    IsHighlightActive = !IsHighlightActive;
                    UISoundHelper.PlayPin();
                    OnHighlightToggled?.Invoke(IsHighlightActive);
                }
                else
                {
                    _lastLeftClickSeconds = now;
                }
                Focus();
            }
            else if (IsFocused)
            {
                Unfocus();
            }
        }
        else if (UIButtonHelper.JustRightClicked && hovered)
        {
            // Right-click clears search and focuses (classic EMI/JEI workflow)
            UIButtonHelper.ConsumeRightClick();
            SetText(string.Empty);
            Focus();
        }

        _focusAnim = AnimationHelper.Damp(_focusAnim, IsFocused ? 1f : (hovered ? 0.35f : 0f), 18f, deltaTime);

        if (IsFocused)
        {
            _caretBlinkTimer += deltaTime;
            PlayerInput.WritingText = true;
            Main.blockInput = true;
            Main.LocalPlayer.mouseInterface = true;
        }
    }

    public void HandleTextInputInDraw()
    {
        if (!IsFocused)
            return;

        PlayerInput.WritingText = true;
        Main.instance.HandleIME();
        Main.blockInput = true;

        if (Main.inputTextEscape || (Main.keyState.IsKeyDown(Keys.Escape) && !Main.oldKeyState.IsKeyDown(Keys.Escape)))
        {
            Main.inputTextEscape = false;
            IsFocused = false;
            _pendingUnblockInput = true;
            // Keep blockInput true for this single frame so Escape does not close vanilla inventory,
            // then release Main.blockInput on the very next frame!
            Main.LocalPlayer.releaseInventory = false;
            return;
        }

        if (Main.keyState.IsKeyDown(Keys.Enter) && !Main.oldKeyState.IsKeyDown(Keys.Enter))
        {
            bool shift = Main.keyState.IsKeyDown(Keys.LeftShift) || Main.keyState.IsKeyDown(Keys.RightShift);
            IsFocused = false;
            Main.blockInput = false;
            OnSubmitEnter?.Invoke(shift);
            return;
        }

        string next = Main.GetInputText(Text);
        if (next.Length > 80)
            next = next[..80];

        if (!string.Equals(next, Text, StringComparison.Ordinal))
        {
            Text = next;
            _caretBlinkTimer = 0f;
            OnTextChanged?.Invoke(Text);
        }
    }

    public void Draw(SpriteBatch sb, float opacity = 1f)
    {
        if (Bounds.Width <= 0 || Bounds.Height <= 0 || opacity <= 0.01f)
            return;

        HandleTextInputInDraw();

        ThemePalette theme = UITheme.Current;
        Color fill = Color.Lerp(theme.RecessedBg, theme.SlotBg, _focusAnim * 0.65f) * opacity;
        Color border = IsHighlightActive
            ? theme.GoldHighlight * opacity
            : Color.Lerp(theme.SubtleBorder, theme.AccentBlue, _focusAnim) * opacity;

        ProceduralTextures.DrawSlotBox(sb, Bounds, fill, border);
        if (IsHighlightActive)
        {
            ProceduralTextures.DrawRect(sb, new Rectangle(Bounds.X + 4, Bounds.Bottom - 2, Bounds.Width - 8, 2), theme.GoldHighlight * (0.9f * opacity));
        }

        int textLeft = Bounds.X + 9;
        if (ShowSearchIcon)
        {
            Rectangle iconBox = new(Bounds.X + 6, Bounds.Y + (Bounds.Height - 16) / 2, 16, 16);
            Color iconColor = Color.Lerp(theme.TextMuted, theme.AccentBlue, _focusAnim) * opacity;
            ProceduralTextures.DrawGlyph(sb, UIGlyphKind.SearchMagnifier, iconBox, iconColor);
            textLeft = Bounds.X + 25;
        }

        const float textScale = 0.74f;
        int rightReserve = Text.Length > 0 ? 28 : 8;
        int maxTextWidth = Math.Max(20, Bounds.Right - rightReserve - textLeft);

        string displayStr = Text.Length > 0 ? Text : Placeholder;
        Color textColor = (Text.Length > 0 ? theme.TextPrimary : theme.TextMuted) * opacity;

        string visibleText = displayStr;
        if (Text.Length > 0)
        {
            while (visibleText.Length > 1 && UITextRenderer.MeasureWidth(visibleText, textScale) > maxTextWidth)
            {
                visibleText = visibleText[1..];
            }
        }
        else
        {
            while (visibleText.Length > 4 && UITextRenderer.MeasureWidth(visibleText, textScale) > maxTextWidth)
            {
                visibleText = visibleText[..^2] + "…";
            }
        }

        if (visibleText.Length > 0)
        {
            UITextRenderer.DrawVCentered(sb, visibleText, textLeft, Bounds.Y, Bounds.Height, textColor, textScale);
        }

        if (IsFocused && ((int)(_caretBlinkTimer * 2.2f) % 2 == 0))
        {
            float caretOffset = Text.Length > 0
                ? UITextRenderer.MeasureWidth(visibleText, textScale) + 2f
                : 0f;
            Rectangle caretRect = new(
                (int)(textLeft + caretOffset),
                Bounds.Y + 6,
                2,
                Math.Max(8, Bounds.Height - 12));
            ProceduralTextures.DrawRect(sb, caretRect, theme.AccentBlue * opacity);
        }

        if (Text.Length > 0)
        {
            Rectangle clearRect = GetClearButtonRect();
            bool hoverClear = clearRect.Contains(new Point(Main.mouseX, Main.mouseY));
            if (hoverClear)
            {
                ProceduralTextures.DrawSlotBox(sb, clearRect, theme.SlotHoverBg * opacity, Color.Transparent);
            }
            Color clearColor = (hoverClear ? theme.TextPrimary : theme.TextSecondary) * opacity;
            ProceduralTextures.DrawGlyph(sb, UIGlyphKind.CloseCross, clearRect, clearColor);
        }
    }

    private Rectangle GetClearButtonRect()
        => new(Bounds.Right - 23, Bounds.Y + (Bounds.Height - 18) / 2, 18, 18);
}
