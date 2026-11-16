using UnityEngine;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype
{
    /// <summary>
    /// Chooses a compact two-column or regular three-column chip grid from the
    /// responsive profile. Recalculation is driven by layout/state changes.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform))]
    [RequireComponent(typeof(GridLayoutGroup))]
    [RequireComponent(typeof(LayoutElement))]
    public sealed class MultiRoomResponsiveSpaceGrid : MonoBehaviour
    {
        [SerializeField] private float cellHeight = 58f;
        [SerializeField] private float spacing = 10f;
        [SerializeField] private int regularColumns = 3;

        public int ColumnCount { get; private set; }
        public int ActiveCellCount { get; private set; }

        public void Configure(float chipHeight = 58f, float chipSpacing = 10f, int columns = 3)
        {
            cellHeight = Mathf.Max(1f, chipHeight);
            spacing = Mathf.Max(0f, chipSpacing);
            regularColumns = Mathf.Max(1, columns);
            ConstrainWidth(GetComponent<LayoutElement>());
        }

        public void Apply(MultiRoomLayoutProfile profile)
        {
            GridLayoutGroup grid = GetComponent<GridLayoutGroup>();
            LayoutElement layout = GetComponent<LayoutElement>();
            RectTransform rect = transform as RectTransform;
            ConstrainWidth(layout);
            ColumnCount = profile == MultiRoomLayoutProfile.CompactPhone ? 2 : regularColumns;
            float appliedCellHeight = profile == MultiRoomLayoutProfile.CompactPhone
                ? Mathf.Min(cellHeight, 44f)
                : cellHeight;
            float appliedSpacing = profile == MultiRoomLayoutProfile.CompactPhone
                ? Mathf.Min(spacing, 8f)
                : spacing;
            ActiveCellCount = 0;
            foreach (Transform child in transform)
            {
                if (child.gameObject.activeSelf)
                    ActiveCellCount++;
            }

            float width = rect == null ? 0f : rect.rect.width;
            if (rect != null && rect.parent is RectTransform parent)
            {
                width = parent.rect.width;
                if (parent.TryGetComponent(out VerticalLayoutGroup parentLayout))
                    width -= parentLayout.padding.horizontal;
            }
            width = Mathf.Max(1f, width - grid.padding.horizontal);
            float cellWidth = Mathf.Max(1f, (width - appliedSpacing * (ColumnCount - 1)) / ColumnCount);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = ColumnCount;
            grid.cellSize = new Vector2(cellWidth, appliedCellHeight);
            grid.spacing = new Vector2(appliedSpacing, appliedSpacing);
            grid.childAlignment = TextAnchor.MiddleCenter;

            int rows = Mathf.Max(1, Mathf.CeilToInt((float)Mathf.Max(1, ActiveCellCount) / ColumnCount));
            float height = rows * appliedCellHeight + Mathf.Max(0, rows - 1) * appliedSpacing;
            layout.minHeight = height;
            layout.preferredHeight = height;
            layout.flexibleHeight = 0f;
            LayoutRebuilder.MarkLayoutForRebuild(rect);
        }

        private static void ConstrainWidth(LayoutElement layout)
        {
            layout.layoutPriority = 2;
            layout.minWidth = 0f;
            layout.preferredWidth = 0f;
            layout.flexibleWidth = 1f;
        }
    }
}
