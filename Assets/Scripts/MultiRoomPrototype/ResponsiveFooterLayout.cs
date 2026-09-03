using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype
{
    /// <summary>A single uGUI layout group that arranges footer actions as a row or stack.</summary>
    [DisallowMultipleComponent]
    public sealed class ResponsiveFooterLayout : LayoutGroup
    {
        [SerializeField] private Button secondaryButton;
        [SerializeField] private TMP_Text secondaryLabel;
        [SerializeField] private Button primaryButton;
        [SerializeField] private TMP_Text primaryLabel;

        private float buttonHeight = 96f;
        private float spacing = 16f;

        public bool IsStacked { get; private set; }
        public float RequiredHeight { get; private set; }

        public void Configure(
            Button secondary,
            TMP_Text secondaryText,
            Button primary,
            TMP_Text primaryText)
        {
            secondaryButton = secondary;
            secondaryLabel = secondaryText;
            primaryButton = primary;
            primaryLabel = primaryText;
        }

        public float Apply(
            MultiRoomLayoutProfile profile,
            MultiRoomResponsiveMetrics metrics,
            float availableWidth)
        {
            bool hasSecondary = secondaryButton != null && secondaryButton.gameObject.activeSelf;
            float desiredWidth = ButtonDesiredWidth(primaryLabel) +
                                 (hasSecondary ? ButtonDesiredWidth(secondaryLabel) + metrics.StandardSpacing : 0f);
            IsStacked = hasSecondary && desiredWidth > availableWidth;
            buttonHeight = metrics.PrimaryButtonHeight;
            spacing = IsStacked ? 12f : metrics.StandardSpacing;
            padding = IsStacked ? new RectOffset(0, 0, 12, 24) : new RectOffset(0, 0, 16, 32);
            childAlignment = TextAnchor.MiddleCenter;

            ConfigureButton(primaryButton, buttonHeight, !IsStacked);
            ConfigureButton(secondaryButton, buttonHeight, !IsStacked);
            RequiredHeight = IsStacked ? metrics.StackedFooterHeight : metrics.FooterHeight;
            SetDirty();
            return RequiredHeight;
        }

        public override void CalculateLayoutInputHorizontal()
        {
            base.CalculateLayoutInputHorizontal();
            SetLayoutInputForAxis(padding.horizontal, padding.horizontal, -1f, 0);
        }

        public override void CalculateLayoutInputVertical()
        {
            int count = ActiveButtons().Count;
            float required = padding.vertical + (count * buttonHeight) + Mathf.Max(0, count - 1) * spacing;
            SetLayoutInputForAxis(required, required, 0f, 1);
        }

        public override void SetLayoutHorizontal()
        {
            List<RectTransform> buttons = ActiveButtons();
            if (buttons.Count == 0)
                return;

            float available = rectTransform.rect.width - padding.horizontal;
            float width = IsStacked || buttons.Count == 1
                ? available
                : (available - spacing * (buttons.Count - 1)) / buttons.Count;
            float position = padding.left;
            foreach (RectTransform button in buttons)
            {
                SetChildAlongAxis(button, 0, position, Mathf.Max(0f, width));
                position += width + spacing;
            }
        }

        public override void SetLayoutVertical()
        {
            List<RectTransform> buttons = ActiveButtons();
            if (buttons.Count == 0)
                return;

            if (IsStacked)
            {
                float position = padding.top;
                foreach (RectTransform button in buttons)
                {
                    SetChildAlongAxis(button, 1, position, buttonHeight);
                    position += buttonHeight + spacing;
                }
                return;
            }

            float centered = padding.top + Mathf.Max(0f,
                (rectTransform.rect.height - padding.vertical - buttonHeight) * 0.5f);
            foreach (RectTransform button in buttons)
                SetChildAlongAxis(button, 1, centered, buttonHeight);
        }

        private List<RectTransform> ActiveButtons()
        {
            var buttons = new List<RectTransform>(2);
            if (secondaryButton != null && secondaryButton.gameObject.activeSelf)
                buttons.Add(secondaryButton.transform as RectTransform);
            if (primaryButton != null && primaryButton.gameObject.activeSelf)
                buttons.Add(primaryButton.transform as RectTransform);
            return buttons;
        }

        private static float ButtonDesiredWidth(TMP_Text label)
        {
            return Mathf.Max(220f, (label == null ? 0f : label.preferredWidth) + 80f);
        }

        private static void ConfigureButton(Button button, float height, bool horizontal)
        {
            if (button == null)
                return;
            LayoutElement layout = button.GetComponent<LayoutElement>();
            if (layout == null)
                return;
            layout.minHeight = height;
            layout.preferredHeight = height;
            layout.flexibleHeight = 0f;
            layout.minWidth = horizontal ? 220f : 0f;
            layout.preferredWidth = horizontal ? 260f : -1f;
            layout.flexibleWidth = 1f;
        }
    }
}
