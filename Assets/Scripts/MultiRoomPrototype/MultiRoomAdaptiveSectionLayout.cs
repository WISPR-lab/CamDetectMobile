using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype
{
    /// <summary>
    /// Fills short task compositions by growing participant-visible sections first,
    /// then bounded gaps and balanced margins. It never inserts an unbounded spacer.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform))]
    public sealed class MultiRoomAdaptiveSectionLayout : MonoBehaviour
    {
        [SerializeField] private ScrollRect scrollRect;
        [SerializeField] private VerticalLayoutGroup contentLayout;
        [SerializeField] private float compactMaximumGap = 40f;
        [SerializeField] private float standardMaximumGap = 96f;
        [SerializeField] private float tallMaximumGap = 110f;
        [SerializeField] private float tabletMaximumGap = 76f;
        [SerializeField] private float compactMaximumBalanceMargin = 36f;
        [SerializeField] private float standardMaximumBalanceMargin = 64f;
        [SerializeField] private float tallMaximumBalanceMargin = 80f;
        [SerializeField] private float tabletMaximumBalanceMargin = 68f;

        private MultiRoomAdaptiveSection[] sections = Array.Empty<MultiRoomAdaptiveSection>();

        public ScrollRect ScrollRect => scrollRect;
        public IReadOnlyList<MultiRoomAdaptiveSection> Sections => sections;
        public float IntrinsicPreferredContentHeight { get; private set; }
        public float FinalContentHeight { get; private set; }
        public float RemainingBackgroundHeight { get; private set; }
        public float AppliedSpacing { get; private set; }
        public float AppliedTopMargin { get; private set; }
        public float AppliedBottomMargin { get; private set; }
        public int Revision { get; private set; }

        public void Configure(ScrollRect owner, VerticalLayoutGroup layout)
        {
            scrollRect = owner;
            contentLayout = layout;
            RefreshSections();
        }

        /// <summary>
        /// Sets per-composition caps used after semantic regions have grown. The
        /// values remain serialized with the authored screen, so the allocation is
        /// deterministic in builds as well as in Editor captures.
        /// </summary>
        public void ConfigureExpansionLimits(
            float standardGap,
            float tallGap,
            float standardBalanceMargin,
            float tallBalanceMargin)
        {
            standardMaximumGap = Mathf.Max(0f, standardGap);
            tallMaximumGap = Mathf.Max(0f, tallGap);
            standardMaximumBalanceMargin = Mathf.Max(0f, standardBalanceMargin);
            tallMaximumBalanceMargin = Mathf.Max(0f, tallBalanceMargin);
        }

        public void RefreshSections()
        {
            sections = GetComponentsInChildren<MultiRoomAdaptiveSection>(true);
        }

        public void Apply(
            MultiRoomLayoutProfile profile,
            MultiRoomResponsiveMetrics metrics,
            float viewportHeight)
        {
            if (contentLayout == null)
                return;
            RefreshSections();

            float baseSpacing = metrics.StandardSpacing;
            float baseMargin = metrics.StandardSpacing;
            SetContentMetrics(baseSpacing, baseMargin, baseMargin);
            foreach (MultiRoomAdaptiveSection section in sections)
                section.Prepare(profile);

            int visibleChildren = DirectLayoutChildCount();
            IntrinsicPreferredContentHeight = DirectPreferredHeight() +
                                              baseSpacing * Mathf.Max(0, visibleChildren - 1) +
                                              baseMargin * 2f;
            float remaining = Mathf.Max(0f, viewportHeight - IntrinsicPreferredContentHeight);

            remaining = AllocateToSections(remaining, profile,
                MultiRoomAdaptiveGrowthStrategy.GrowContainerHeight);
            remaining = AllocateToSections(remaining, profile,
                MultiRoomAdaptiveGrowthStrategy.GrowInternalPadding);
            remaining = AllocateToSections(remaining, profile,
                MultiRoomAdaptiveGrowthStrategy.GrowInterSectionGap);

            float maximumGap = MaximumGap(profile);
            int gapCount = Mathf.Max(0, visibleChildren - 1);
            float gapGrowth = gapCount == 0
                ? 0f
                : Mathf.Min(remaining, Mathf.Max(0f, maximumGap - baseSpacing) * gapCount);
            AppliedSpacing = gapCount == 0 ? baseSpacing : baseSpacing + gapGrowth / gapCount;
            remaining -= gapGrowth;

            float maximumMargin = MaximumBalanceMargin(profile);
            float marginCapacity = Mathf.Max(0f, maximumMargin - baseMargin) * 2f;
            float marginGrowth = Mathf.Min(remaining, marginCapacity);
            AppliedTopMargin = baseMargin + marginGrowth * 0.5f;
            AppliedBottomMargin = baseMargin + marginGrowth * 0.5f;
            remaining -= marginGrowth;

            SetContentMetrics(AppliedSpacing, AppliedTopMargin, AppliedBottomMargin);
            float allocatedHeight = IntrinsicPreferredContentHeight +
                                    sections.Where(section => section.IsAdaptive)
                                        .Sum(section => Mathf.Max(0f, section.AllocatedHeight - Baseline(section, profile))) +
                                    gapGrowth + marginGrowth;
            FinalContentHeight = Mathf.Max(viewportHeight, allocatedHeight);
            RemainingBackgroundHeight = Mathf.Max(0f, remaining);
            LayoutRebuilder.MarkLayoutForRebuild(transform as RectTransform);
            Revision++;
        }

        private float AllocateToSections(
            float available,
            MultiRoomLayoutProfile profile,
            MultiRoomAdaptiveGrowthStrategy strategy)
        {
            const float epsilon = 0.01f;
            while (available > epsilon)
            {
                MultiRoomAdaptiveSection[] eligible = sections
                    .Where(section => section.IsAdaptive && section.GrowthStrategy == strategy &&
                                      section.RemainingCapacity(profile) > epsilon)
                    .ToArray();
                if (eligible.Length == 0)
                    break;

                float totalWeight = eligible.Sum(section => section.GrowthWeight);
                float pool = available;
                float used = 0f;
                foreach (MultiRoomAdaptiveSection section in eligible)
                {
                    float share = pool * section.GrowthWeight / totalWeight;
                    used += section.Allocate(share, profile);
                }
                if (used <= epsilon)
                    break;
                available -= used;
            }
            return Mathf.Max(0f, available);
        }

        private float DirectPreferredHeight()
        {
            float total = 0f;
            foreach (Transform child in transform)
            {
                if (!child.gameObject.activeSelf)
                    continue;
                LayoutElement element = child.GetComponent<LayoutElement>();
                if (element != null && element.ignoreLayout)
                    continue;
                total += LayoutUtility.GetPreferredHeight(child as RectTransform);
            }
            return total;
        }

        private int DirectLayoutChildCount()
        {
            int count = 0;
            foreach (Transform child in transform)
            {
                if (!child.gameObject.activeSelf)
                    continue;
                LayoutElement element = child.GetComponent<LayoutElement>();
                if (element == null || !element.ignoreLayout)
                    count++;
            }
            return count;
        }

        private void SetContentMetrics(float spacing, float top, float bottom)
        {
            contentLayout.spacing = spacing;
            contentLayout.padding = new RectOffset(contentLayout.padding.left, contentLayout.padding.right,
                Mathf.RoundToInt(top), Mathf.RoundToInt(bottom));
            contentLayout.childAlignment = TextAnchor.UpperCenter;
            AppliedSpacing = spacing;
            AppliedTopMargin = top;
            AppliedBottomMargin = bottom;
        }

        private static float Baseline(MultiRoomAdaptiveSection section, MultiRoomLayoutProfile profile)
        {
            return profile == MultiRoomLayoutProfile.CompactPhone
                ? (section.CollapsesOnCompact ? 0f : section.MinimumHeight)
                : section.PreferredHeight;
        }

        private float MaximumGap(MultiRoomLayoutProfile profile)
        {
            switch (profile)
            {
                case MultiRoomLayoutProfile.CompactPhone: return compactMaximumGap;
                case MultiRoomLayoutProfile.TallPhone: return tallMaximumGap;
                case MultiRoomLayoutProfile.TabletOrFoldable: return tabletMaximumGap;
                default: return standardMaximumGap;
            }
        }

        private float MaximumBalanceMargin(MultiRoomLayoutProfile profile)
        {
            switch (profile)
            {
                case MultiRoomLayoutProfile.CompactPhone: return compactMaximumBalanceMargin;
                case MultiRoomLayoutProfile.TallPhone: return tallMaximumBalanceMargin;
                case MultiRoomLayoutProfile.TabletOrFoldable: return tabletMaximumBalanceMargin;
                default: return standardMaximumBalanceMargin;
            }
        }
    }
}
