using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype
{
    public enum MultiRoomAdaptiveGrowthStrategy
    {
        GrowContainerHeight,
        GrowInternalPadding,
        GrowInterSectionGap
    }

    /// <summary>
    /// Serialized sizing policy for one participant-visible semantic section.
    /// The companion layout controller allocates bounded height; this component
    /// applies it without creating children or changing protocol state.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform))]
    [RequireComponent(typeof(LayoutElement))]
    public sealed class MultiRoomAdaptiveSection : MonoBehaviour
    {
        [SerializeField] private bool adaptive;
        [SerializeField] private bool countedAsSemanticContent = true;
        [SerializeField] private float minimumHeight = -1f;
        [SerializeField] private float preferredHeight = -1f;
        [SerializeField] private float maximumHeight = -1f;
        [SerializeField] private float growthWeight = 1f;
        [SerializeField] private MultiRoomAdaptiveGrowthStrategy growthStrategy;
        [SerializeField] private bool collapsesOnCompact;
        [SerializeField] private bool resizeDirectChildren;
        [SerializeField] private float directChildMinimumHeight;
        [SerializeField] private float directChildMaximumHeight;
        [SerializeField] private int basePaddingTop;
        [SerializeField] private int basePaddingBottom;

        private float allocatedHeight = -1f;

        public RectTransform Target => transform as RectTransform;
        public LayoutElement Layout => GetComponent<LayoutElement>();
        public bool IsAdaptive => adaptive;
        public bool CountedAsSemanticContent => countedAsSemanticContent;
        public float MinimumHeight => minimumHeight;
        public float PreferredHeight => preferredHeight;
        public float MaximumHeight => maximumHeight;
        public float GrowthWeight => growthWeight;
        public MultiRoomAdaptiveGrowthStrategy GrowthStrategy => growthStrategy;
        public bool CollapsesOnCompact => collapsesOnCompact;
        public float AllocatedHeight => allocatedHeight;
        public float FinalHeight => Target.rect.height > 0f ? Target.rect.height : Mathf.Max(0f, allocatedHeight);

        public void ConfigureSemanticOnly(bool countsAsSemantic = true)
        {
            adaptive = false;
            countedAsSemanticContent = countsAsSemantic;
            minimumHeight = -1f;
            preferredHeight = -1f;
            maximumHeight = -1f;
            growthWeight = 0f;
            resizeDirectChildren = false;
            CaptureBasePadding();
        }

        public void Configure(
            float minimum,
            float preferred,
            float maximum,
            float weight,
            MultiRoomAdaptiveGrowthStrategy strategy,
            bool collapseOnCompact,
            bool countsAsSemantic = true,
            bool resizeChildren = false,
            float childMinimum = 0f,
            float childMaximum = 0f)
        {
            adaptive = true;
            countedAsSemanticContent = countsAsSemantic;
            minimumHeight = Mathf.Max(0f, minimum);
            preferredHeight = Mathf.Max(minimumHeight, preferred);
            maximumHeight = Mathf.Max(preferredHeight, maximum);
            growthWeight = Mathf.Max(0.01f, weight);
            growthStrategy = strategy;
            collapsesOnCompact = collapseOnCompact;
            resizeDirectChildren = resizeChildren;
            directChildMinimumHeight = Mathf.Max(0f, childMinimum);
            directChildMaximumHeight = Mathf.Max(directChildMinimumHeight, childMaximum);
            CaptureBasePadding();
        }

        public float Prepare(MultiRoomLayoutProfile profile)
        {
            RestoreBasePadding();
            if (!adaptive)
            {
                allocatedHeight = -1f;
                return LayoutUtility.GetPreferredHeight(Target);
            }

            float baseline = profile == MultiRoomLayoutProfile.CompactPhone
                ? (collapsesOnCompact ? 0f : minimumHeight)
                : preferredHeight;
            SetAllocatedHeight(baseline);
            return baseline;
        }

        public float GrowthCeiling(MultiRoomLayoutProfile profile)
        {
            if (!adaptive)
                return Mathf.Max(0f, allocatedHeight);
            return profile == MultiRoomLayoutProfile.CompactPhone
                ? (collapsesOnCompact ? 0f : minimumHeight)
                : maximumHeight;
        }

        public float RemainingCapacity(MultiRoomLayoutProfile profile)
        {
            return Mathf.Max(0f, GrowthCeiling(profile) - Mathf.Max(0f, allocatedHeight));
        }

        public float Allocate(float requested, MultiRoomLayoutProfile profile)
        {
            float accepted = Mathf.Min(Mathf.Max(0f, requested), RemainingCapacity(profile));
            if (accepted > 0f)
                SetAllocatedHeight(allocatedHeight + accepted);
            return accepted;
        }

        private void SetAllocatedHeight(float height)
        {
            allocatedHeight = Mathf.Max(0f, height);
            LayoutElement layout = Layout;
            layout.minHeight = allocatedHeight;
            layout.preferredHeight = allocatedHeight;
            layout.flexibleHeight = 0f;

            if (growthStrategy == MultiRoomAdaptiveGrowthStrategy.GrowInternalPadding)
                ApplyInternalPadding();
            if (resizeDirectChildren)
                ApplyDirectChildHeights();
        }

        private void ApplyInternalPadding()
        {
            float added = Mathf.Max(0f, allocatedHeight - minimumHeight);
            int upper = Mathf.RoundToInt(added * 0.5f);
            int lower = Mathf.RoundToInt(added) - upper;
            if (TryGetComponent(out VerticalLayoutGroup vertical))
                vertical.padding = new RectOffset(vertical.padding.left, vertical.padding.right,
                    basePaddingTop + upper, basePaddingBottom + lower);
            else if (TryGetComponent(out HorizontalLayoutGroup horizontal))
                horizontal.padding = new RectOffset(horizontal.padding.left, horizontal.padding.right,
                    basePaddingTop + upper, basePaddingBottom + lower);
        }

        private void ApplyDirectChildHeights()
        {
            if (!TryGetComponent(out VerticalLayoutGroup group))
                return;

            List<LayoutElement> children = Target.Cast<Transform>()
                .Where(child => child.gameObject.activeSelf)
                .Select(child => child.GetComponent<LayoutElement>())
                .Where(layout => layout != null && !layout.ignoreLayout)
                .ToList();
            if (children.Count == 0)
                return;

            float usable = allocatedHeight - group.padding.vertical - group.spacing * (children.Count - 1);
            float childHeight = Mathf.Clamp(usable / children.Count,
                directChildMinimumHeight, directChildMaximumHeight);
            foreach (LayoutElement child in children)
            {
                child.minHeight = childHeight;
                child.preferredHeight = childHeight;
                child.flexibleHeight = 0f;
            }
        }

        private void CaptureBasePadding()
        {
            if (TryGetComponent(out VerticalLayoutGroup vertical))
            {
                basePaddingTop = vertical.padding.top;
                basePaddingBottom = vertical.padding.bottom;
            }
            else if (TryGetComponent(out HorizontalLayoutGroup horizontal))
            {
                basePaddingTop = horizontal.padding.top;
                basePaddingBottom = horizontal.padding.bottom;
            }
        }

        private void RestoreBasePadding()
        {
            if (TryGetComponent(out VerticalLayoutGroup vertical))
                vertical.padding = new RectOffset(vertical.padding.left, vertical.padding.right,
                    basePaddingTop, basePaddingBottom);
            else if (TryGetComponent(out HorizontalLayoutGroup horizontal))
                horizontal.padding = new RectOffset(horizontal.padding.left, horizontal.padding.right,
                    basePaddingTop, basePaddingBottom);
        }
    }
}
