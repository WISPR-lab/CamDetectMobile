using UnityEngine;

namespace CamDetect.MultiRoomPrototype
{
    /// <summary>Keeps a phone content column fluid and a tablet column comfortably narrow.</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform))]
    public sealed class ResponsiveWidthLimiter : MonoBehaviour
    {
        [SerializeField] private RectTransform target;

        public float AppliedWidth { get; private set; }
        public RectTransform Target => target;

        public void Configure(RectTransform value)
        {
            target = value;
        }

        public void Apply(MultiRoomResponsiveMetrics metrics, float availableReferenceWidth)
        {
            if (target == null)
                target = transform as RectTransform;
            if (target == null)
                return;

            AppliedWidth = Mathf.Min(
                metrics.MaximumBodyWidth,
                Mathf.Max(0f, availableReferenceWidth - metrics.HorizontalPageMargin * 2f));
            target.anchorMin = new Vector2(0.5f, 1f);
            target.anchorMax = new Vector2(0.5f, 1f);
            target.pivot = new Vector2(0.5f, 1f);
            target.anchoredPosition = new Vector2(0f, target.anchoredPosition.y);
            target.sizeDelta = new Vector2(AppliedWidth, target.sizeDelta.y);
        }
    }
}
