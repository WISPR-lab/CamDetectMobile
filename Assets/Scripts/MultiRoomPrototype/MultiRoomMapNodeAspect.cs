using UnityEngine;

namespace CamDetect.MultiRoomPrototype
{
    /// <summary>
    /// Keeps one decorative welcome-map node proportional inside its normalized
    /// region as the hero grows. Driven by RectTransform changes, never Update.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform))]
    public sealed class MultiRoomMapNodeAspect : MonoBehaviour
    {
        [SerializeField] private Vector2 regionMin;
        [SerializeField] private Vector2 regionMax = Vector2.one;
        [SerializeField] private float aspectRatio = 2f;
        [SerializeField] private float inset = 8f;

        private bool applying;

        public float AspectRatio => aspectRatio;

        public void Configure(Vector2 minimum, Vector2 maximum, float ratio, float padding = 8f)
        {
            regionMin = minimum;
            regionMax = maximum;
            aspectRatio = Mathf.Max(0.1f, ratio);
            inset = Mathf.Max(0f, padding);
            Apply();
        }

        private void OnEnable()
        {
            Apply();
        }

        private void OnRectTransformDimensionsChange()
        {
            Apply();
        }

        public void Apply()
        {
            if (applying || !(transform is RectTransform rect) || !(rect.parent is RectTransform parent))
                return;

            applying = true;
            Vector2 regionSize = regionMax - regionMin;
            float availableWidth = Mathf.Max(1f, parent.rect.width * regionSize.x - inset * 2f);
            float availableHeight = Mathf.Max(1f, parent.rect.height * regionSize.y - inset * 2f);
            float width = availableWidth;
            float height = width / aspectRatio;
            if (height > availableHeight)
            {
                height = availableHeight;
                width = height * aspectRatio;
            }

            Vector2 center = (regionMin + regionMax) * 0.5f;
            rect.anchorMin = center;
            rect.anchorMax = center;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(width, height);
            applying = false;
        }
    }
}
