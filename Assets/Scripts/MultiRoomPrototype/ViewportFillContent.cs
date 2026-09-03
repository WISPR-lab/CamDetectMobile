using UnityEngine;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype
{
    /// <summary>
    /// Gives scroll content at least the viewport height. Intrinsic content can still
    /// grow beyond it, so compact devices keep ordinary vertical scrolling.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform))]
    [RequireComponent(typeof(LayoutElement))]
    public sealed class ViewportFillContent : MonoBehaviour
    {
        [SerializeField] private ScrollRect scrollRect;
        [SerializeField] private VerticalLayoutGroup contentLayout;
        [SerializeField] private MultiRoomScreenLayoutMode mode;

        private MultiRoomLayoutProfile profile = MultiRoomLayoutProfile.StandardPhone;
        private MultiRoomResponsiveMetrics metrics = MultiRoomResponsiveMetrics.For(MultiRoomLayoutProfile.StandardPhone);
        private bool refreshRequested;

        public MultiRoomScreenLayoutMode Mode => mode;
        public float AppliedMinimumHeight { get; private set; }
        public ScrollRect ScrollRect => scrollRect;

        public void Configure(
            ScrollRect owner,
            VerticalLayoutGroup layout,
            MultiRoomScreenLayoutMode layoutMode)
        {
            scrollRect = owner;
            contentLayout = layout;
            mode = layoutMode;
            refreshRequested = true;
        }

        public void Apply(
            MultiRoomLayoutProfile currentProfile,
            MultiRoomResponsiveMetrics currentMetrics,
            float viewportHeight)
        {
            profile = currentProfile;
            metrics = currentMetrics;
            ApplyInternal(viewportHeight);
        }

        public void MarkContentDirty()
        {
            refreshRequested = true;
        }

        private void OnEnable()
        {
            refreshRequested = true;
        }

        private void OnRectTransformDimensionsChange()
        {
            refreshRequested = true;
        }

        private void OnTransformChildrenChanged()
        {
            refreshRequested = true;
        }

        private void LateUpdate()
        {
            if (!refreshRequested || scrollRect == null || scrollRect.viewport == null)
                return;
            float viewportHeight = scrollRect.viewport.rect.height;
            if (viewportHeight > 0f)
                ApplyInternal(viewportHeight);
        }

        private void ApplyInternal(float viewportHeight)
        {
            LayoutElement contentElement = GetComponent<LayoutElement>();
            AppliedMinimumHeight = Mathf.Max(0f, viewportHeight);
            contentElement.minHeight = AppliedMinimumHeight;
            contentElement.preferredHeight = -1f;
            contentElement.flexibleHeight = 0f;

            if (contentLayout != null)
            {
                float top = mode == MultiRoomScreenLayoutMode.Live ? metrics.StandardSpacing : metrics.SectionSpacing * 0.5f;
                float bottom = mode == MultiRoomScreenLayoutMode.LongList ? metrics.SectionSpacing : metrics.StandardSpacing;
                int horizontal = Mathf.RoundToInt(mode == MultiRoomScreenLayoutMode.LongList ? 6f : 0f);
                contentLayout.padding = new RectOffset(horizontal, horizontal, Mathf.RoundToInt(top), Mathf.RoundToInt(bottom));
                contentLayout.spacing = metrics.StandardSpacing;
                contentLayout.childAlignment = TextAnchor.UpperCenter;
                contentLayout.childControlWidth = true;
                contentLayout.childControlHeight = true;
                contentLayout.childForceExpandWidth = true;
                contentLayout.childForceExpandHeight = false;
            }

            foreach (MultiRoomAdaptiveRegion region in GetComponentsInChildren<MultiRoomAdaptiveRegion>(true))
                region.Apply(profile, metrics);

            MultiRoomAdaptiveSectionLayout sectionLayout = GetComponent<MultiRoomAdaptiveSectionLayout>();
            if (sectionLayout != null)
                sectionLayout.Apply(profile, metrics, viewportHeight);

            LayoutRebuilder.MarkLayoutForRebuild(transform as RectTransform);
            refreshRequested = false;
        }
    }

}
