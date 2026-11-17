using UnityEngine;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype
{
    /// <summary>
    /// Redesign v2: lays children out left to right at their preferred width and wraps
    /// to a new row when the next one does not fit (chip lists). Reports its own height.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MultiRoomFlowLayoutGroup : LayoutGroup
    {
        [SerializeField] private float horizontalSpacing = 8f;
        [SerializeField] private float verticalSpacing = 8f;

        public void Configure(float horizontal, float vertical)
        {
            horizontalSpacing = horizontal;
            verticalSpacing = vertical;
            SetDirty();
        }

        public override void CalculateLayoutInputHorizontal()
        {
            base.CalculateLayoutInputHorizontal();
            float widest = 0f;
            foreach (RectTransform child in rectChildren)
                widest = Mathf.Max(widest, LayoutUtility.GetMinWidth(child));
            SetLayoutInputForAxis(widest + padding.horizontal, widest + padding.horizontal, 1f, 0);
        }

        public override void CalculateLayoutInputVertical()
        {
            float height = Arrange(false);
            SetLayoutInputForAxis(height, height, 0f, 1);
        }

        public override void SetLayoutHorizontal()
        {
        }

        public override void SetLayoutVertical()
        {
            Arrange(true);
        }

        private float Arrange(bool apply)
        {
            float available = Mathf.Max(0f, rectTransform.rect.width - padding.horizontal);
            float x = 0f;
            float y = 0f;
            float rowHeight = 0f;
            bool any = false;
            foreach (RectTransform child in rectChildren)
            {
                float width = Mathf.Min(LayoutUtility.GetPreferredWidth(child), available);
                float height = LayoutUtility.GetPreferredHeight(child);
                if (x > 0f && x + width > available)
                {
                    x = 0f;
                    y += rowHeight + verticalSpacing;
                    rowHeight = 0f;
                }
                if (apply)
                {
                    SetChildAlongAxis(child, 0, padding.left + x, width);
                    SetChildAlongAxis(child, 1, padding.top + y, height);
                }
                x += width + horizontalSpacing;
                rowHeight = Mathf.Max(rowHeight, height);
                any = true;
            }
            return padding.vertical + (any ? y + rowHeight : 0f);
        }
    }
}
