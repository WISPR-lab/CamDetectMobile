using UnityEngine;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype
{
    /// <summary>
    /// Rounded ends for the timer ring's radial fill. The start cap sits at the top; the end cap follows
    /// the fill amount around the ring. Updated in LateUpdate only, outside Unity's layout and graphic
    /// rebuild, and only when something changed. Visibility uses Image.enabled, never SetActive.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MultiRoomTimerRingCaps : MonoBehaviour
    {
        [SerializeField] private Image progress;
        [SerializeField] private RectTransform startCap;
        [SerializeField] private RectTransform endCap;
        [SerializeField] private float radiusFraction = 0.44f;

        private float lastFill = -1f;
        private float lastSize = -1f;

        public void Configure(Image ring, RectTransform start, RectTransform end, float centerlineFraction)
        {
            progress = ring;
            startCap = start;
            endCap = end;
            radiusFraction = centerlineFraction;
        }

        private void LateUpdate()
        {
            if (progress == null || startCap == null || endCap == null)
                return;
            float size = ((RectTransform)transform).rect.width;
            float fill = Mathf.Clamp01(progress.fillAmount);
            if (Mathf.Approximately(size, lastSize) && Mathf.Approximately(fill, lastFill))
                return;
            lastSize = size;
            lastFill = fill;

            bool visible = fill > 0.001f && size > 0f;
            SetVisible(startCap, visible);
            SetVisible(endCap, visible);
            if (!visible)
                return;
            float radius = size * radiusFraction;
            startCap.anchoredPosition = new Vector2(0f, radius);
            float angle = fill * 2f * Mathf.PI;
            endCap.anchoredPosition = new Vector2(Mathf.Sin(angle) * radius, Mathf.Cos(angle) * radius);
        }

        private static void SetVisible(RectTransform cap, bool visible)
        {
            if (cap.TryGetComponent(out Image image) && image.enabled != visible)
                image.enabled = visible;
        }
    }
}
