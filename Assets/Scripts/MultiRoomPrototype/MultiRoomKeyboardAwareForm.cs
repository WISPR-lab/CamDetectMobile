using System.Collections;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype
{
    /// <summary>Temporarily reduces and scrolls a form viewport while its Android keyboard is visible.</summary>
    [DisallowMultipleComponent]
    public sealed class MultiRoomKeyboardAwareForm : MonoBehaviour
    {
        [SerializeField] private ScrollRect scrollRect;
        [SerializeField] private TMP_InputField[] fields;

        private MultiRoomResponsiveLayout responsiveLayout;
        private Vector2 normalViewportOffsetMin;
        private bool viewportOffsetCaptured;
        private bool keyboardLayoutActive;

        public ScrollRect ScrollRect => scrollRect;
        public TMP_InputField[] Fields => fields;

        public void Configure(ScrollRect owner, TMP_InputField[] inputs)
        {
            scrollRect = owner;
            fields = inputs ?? new TMP_InputField[0];
        }

        public void SetResponsiveLayout(MultiRoomResponsiveLayout value)
        {
            responsiveLayout = value;
        }

        private void OnEnable()
        {
            CaptureNormalViewportOffset();
        }

        private void OnDisable()
        {
            RestoreViewport();
        }

        private void Update()
        {
            TMP_InputField focused = fields == null ? null : fields.FirstOrDefault(field => field != null && field.isFocused);
            float keyboardPixels = focused == null ? 0f : TouchScreenKeyboard.area.height;
            if (focused != null && keyboardPixels > 0f)
            {
                ApplyKeyboardInset(keyboardPixels);
                StartCoroutine(ScrollFocusedFieldIntoView(focused));
            }
            else if (keyboardLayoutActive)
            {
                RestoreViewport();
            }
        }

        public void EnsureFieldVisibleForTest(TMP_InputField field, float keyboardHeightPixels)
        {
            ApplyKeyboardInset(keyboardHeightPixels);
            if (field != null)
                ScrollFieldIntoView(field.transform as RectTransform);
        }

        public void RestoreForTest()
        {
            RestoreViewport();
        }

        private void ApplyKeyboardInset(float keyboardPixels)
        {
            if (scrollRect == null || scrollRect.viewport == null)
                return;
            CaptureNormalViewportOffset();
            Canvas canvas = GetComponentInParent<Canvas>();
            float scale = canvas == null || canvas.scaleFactor <= 0f ? 1f : canvas.scaleFactor;
            float keyboardReferenceHeight = keyboardPixels / scale;
            float footerAndGap = responsiveLayout == null
                ? 0f
                : responsiveLayout.Geometry.Footer.height + responsiveLayout.Metrics.ShellGap;
            float hostOcclusion = Mathf.Max(0f, keyboardReferenceHeight - footerAndGap);
            scrollRect.viewport.offsetMin = new Vector2(normalViewportOffsetMin.x, normalViewportOffsetMin.y + hostOcclusion + 16f);
            keyboardLayoutActive = true;
            LayoutRebuilder.ForceRebuildLayoutImmediate(scrollRect.viewport);
            if (responsiveLayout != null)
                responsiveLayout.RefreshContent();
        }

        private IEnumerator ScrollFocusedFieldIntoView(TMP_InputField field)
        {
            yield return null;
            if (field != null && field.isFocused)
                ScrollFieldIntoView(field.transform as RectTransform);
        }

        private void ScrollFieldIntoView(RectTransform field)
        {
            if (field == null || scrollRect == null || scrollRect.viewport == null || scrollRect.content == null)
                return;

            Canvas.ForceUpdateCanvases();
            Bounds bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(scrollRect.viewport, field);
            Rect viewportRect = scrollRect.viewport.rect;
            float bottomLimit = viewportRect.yMin + 24f;
            float topLimit = viewportRect.yMax - 24f;
            Vector2 position = scrollRect.content.anchoredPosition;
            if (bounds.min.y < bottomLimit)
                position.y += bottomLimit - bounds.min.y;
            else if (bounds.max.y > topLimit)
                position.y -= bounds.max.y - topLimit;
            scrollRect.content.anchoredPosition = position;
        }

        private void CaptureNormalViewportOffset()
        {
            if (viewportOffsetCaptured || scrollRect == null || scrollRect.viewport == null)
                return;
            normalViewportOffsetMin = scrollRect.viewport.offsetMin;
            viewportOffsetCaptured = true;
        }

        private void RestoreViewport()
        {
            if (viewportOffsetCaptured && scrollRect != null && scrollRect.viewport != null)
            {
                scrollRect.viewport.offsetMin = normalViewportOffsetMin;
                LayoutRebuilder.MarkLayoutForRebuild(scrollRect.viewport);
                if (responsiveLayout != null)
                    responsiveLayout.RefreshContent();
            }
            keyboardLayoutActive = false;
        }
    }
}
