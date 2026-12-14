#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace ZeffStudio.Framework.Editor
{
    /// <summary>
    /// Shared Dark/Light UI Toolkit palette and layout helpers used by the
    /// Framework Debugger and Framework Validator windows (Unity 2022.3 LTS+ / Unity 6 safe).
    /// </summary>
    internal sealed class FrameworkEditorTheme
    {
        public readonly bool IsDark;
        public readonly Color CanvasBg;
        public readonly Color SurfaceBg;
        public readonly Color CardBg;
        public readonly Color SubtleBg;
        public readonly Color Border;
        public readonly Color TextPrimary;
        public readonly Color TextSecondary;
        public readonly Color TextMuted;
        public readonly Color Indigo;
        public readonly Color Sky;
        public readonly Color Emerald;
        public readonly Color Amber;
        public readonly Color Rose;
        public readonly Color Violet;

        private FrameworkEditorTheme(bool isDark)
        {
            IsDark = isDark;
            if (isDark)
            {
                CanvasBg = Rgb(18, 21, 29);
                SurfaceBg = Rgb(23, 27, 37);
                CardBg = Rgb(28, 33, 45);
                SubtleBg = Rgb(36, 42, 56);
                Border = Rgb(51, 60, 78);
                TextPrimary = Rgb(236, 240, 248);
                TextSecondary = Rgb(183, 194, 212);
                TextMuted = Rgb(126, 140, 164);
                Indigo = Rgb(118, 130, 255);
                Sky = Rgb(56, 189, 248);
                Emerald = Rgb(52, 211, 153);
                Amber = Rgb(251, 191, 36);
                Rose = Rgb(251, 113, 133);
                Violet = Rgb(167, 139, 250);
            }
            else
            {
                CanvasBg = Rgb(243, 245, 249);
                SurfaceBg = Rgb(236, 240, 246);
                CardBg = Rgb(255, 255, 255);
                SubtleBg = Rgb(229, 234, 242);
                Border = Rgb(208, 215, 227);
                TextPrimary = Rgb(20, 27, 40);
                TextSecondary = Rgb(58, 70, 92);
                TextMuted = Rgb(100, 116, 139);
                Indigo = Rgb(79, 70, 229);
                Sky = Rgb(2, 132, 199);
                Emerald = Rgb(5, 150, 105);
                Amber = Rgb(217, 119, 6);
                Rose = Rgb(225, 29, 72);
                Violet = Rgb(124, 58, 237);
            }
        }

        public static FrameworkEditorTheme Current() => new FrameworkEditorTheme(EditorGUIUtility.isProSkin);

        public static Color Rgb(int r, int g, int b) => new Color(r / 255f, g / 255f, b / 255f, 1f);

        public static Color WithAlpha(Color color, float alpha) => new Color(color.r, color.g, color.b, alpha);

        public static void SetPadding(VisualElement el, float left, float right, float top, float bottom)
        {
            el.style.paddingLeft = left;
            el.style.paddingRight = right;
            el.style.paddingTop = top;
            el.style.paddingBottom = bottom;
        }

        public static void SetMargin(VisualElement el, float left, float right, float top, float bottom)
        {
            el.style.marginLeft = left;
            el.style.marginRight = right;
            el.style.marginTop = top;
            el.style.marginBottom = bottom;
        }

        public static void SetBorder(VisualElement el, float width, Color color)
        {
            el.style.borderLeftWidth = width;
            el.style.borderRightWidth = width;
            el.style.borderTopWidth = width;
            el.style.borderBottomWidth = width;
            el.style.borderLeftColor = color;
            el.style.borderRightColor = color;
            el.style.borderTopColor = color;
            el.style.borderBottomColor = color;
        }

        public static void SetRadius(VisualElement el, float radius)
        {
            el.style.borderTopLeftRadius = radius;
            el.style.borderTopRightRadius = radius;
            el.style.borderBottomLeftRadius = radius;
            el.style.borderBottomRightRadius = radius;
        }

        public VisualElement CreateCard(float marginBottom = 8f)
        {
            var card = new VisualElement();
            card.style.backgroundColor = CardBg;
            SetBorder(card, 1f, Border);
            SetRadius(card, 9f);
            SetPadding(card, 14f, 14f, 12f, 12f);
            card.style.marginBottom = marginBottom;
            return card;
        }

        public Label CreatePill(string text, Color accent)
        {
            var label = new Label(text);
            label.style.fontSize = 10f;
            label.style.unityFontStyleAndWeight = FontStyle.Bold;
            label.style.color = accent;
            label.style.backgroundColor = WithAlpha(accent, IsDark ? 0.18f : 0.12f);
            SetBorder(label, 1f, WithAlpha(accent, IsDark ? 0.35f : 0.25f));
            SetPadding(label, 7f, 7f, 2f, 2f);
            SetRadius(label, 5f);
            return label;
        }

        public Button CreateActionButton(string text, Color accent, Action onClick, bool filled = false)
        {
            var btn = new Button(onClick) { text = text };
            btn.style.backgroundImage = StyleKeyword.None;
            btn.style.fontSize = 11f;
            btn.style.unityFontStyleAndWeight = FontStyle.Bold;
            SetPadding(btn, 10f, 10f, 5f, 5f);
            SetRadius(btn, 6f);
            btn.style.marginRight = 6f;

            Color normalBg = filled ? accent : WithAlpha(accent, IsDark ? 0.14f : 0.10f);
            Color hoverBg = filled ? Color.Lerp(accent, Color.white, 0.12f) : WithAlpha(accent, IsDark ? 0.24f : 0.18f);
            Color fg = filled ? Color.white : accent;

            btn.style.backgroundColor = normalBg;
            btn.style.color = fg;
            SetBorder(btn, 1f, filled ? Color.clear : WithAlpha(accent, 0.36f));

            btn.RegisterCallback<MouseEnterEvent>(_ => btn.style.backgroundColor = hoverBg);
            btn.RegisterCallback<MouseLeaveEvent>(_ => btn.style.backgroundColor = normalBg);
            return btn;
        }

        public VisualElement CreateKpiTile(string title, string value, Color accent, float marginRight = 8f)
        {
            var tile = new VisualElement();
            tile.style.flexGrow = 1f;
            tile.style.flexBasis = 0f;
            tile.style.backgroundColor = CardBg;
            SetBorder(tile, 1f, Border);
            tile.style.borderTopWidth = 2f;
            tile.style.borderTopColor = accent;
            SetRadius(tile, 8f);
            SetPadding(tile, 10f, 10f, 8f, 8f);
            tile.style.marginRight = marginRight;

            var titleLabel = new Label(title);
            titleLabel.style.fontSize = 10f;
            titleLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            titleLabel.style.color = TextMuted;

            var valueLabel = new Label(value);
            valueLabel.style.fontSize = 18f;
            valueLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            valueLabel.style.color = TextPrimary;
            valueLabel.style.marginTop = 2f;

            tile.Add(titleLabel);
            tile.Add(valueLabel);
            return tile;
        }
    }
}
#endif
