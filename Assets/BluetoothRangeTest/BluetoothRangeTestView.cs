using UnityEngine;
using UnityEngine.UI;

namespace CamDetect.BluetoothRangeTest
{
    /// <summary>Serialized controls for the standalone range test; owns no Bluetooth behavior.</summary>
    public sealed class BluetoothRangeTestView : MonoBehaviour
    {
        public InputField sessionIdInput;
        public InputField routeIdInput;
        public InputField distanceInput;
        public InputField positionInput;
        public InputField notesInput;

        public Text statusText;
        public Text outputText;
        public Text warningText;
        public Text configText;

        public Button connectButton;
        public Button verifyButton;
        public Button startButton;
        public Button markButton;
        public Button stopButton;
        public Button disconnectButton;
        public Button resetButton;

        [SerializeField] private RectTransform safeAreaRoot;
        [SerializeField] private RectTransform contentRoot;
        private Rect lastSafeArea;
        private Vector2Int lastScreenSize;
        private RectTransform[] rows;
        private Vector2[] initialPositions;
        private Vector2[] initialSizes;
        private float initialContentHeight;

        private void OnEnable()
        {
            ApplySafeArea();
            if (contentRoot == null || rows != null) return;
            initialContentHeight = contentRoot.sizeDelta.y;
            rows = new RectTransform[contentRoot.childCount];
            initialPositions = new Vector2[rows.Length];
            initialSizes = new Vector2[rows.Length];
            for (int i = 0; i < rows.Length; i++)
            {
                rows[i] = contentRoot.GetChild(i) as RectTransform;
                if (rows[i] == null) continue;
                initialPositions[i] = rows[i].anchoredPosition;
                initialSizes[i] = rows[i].sizeDelta;
            }
        }

        private void Update()
        {
            if (Screen.safeArea != lastSafeArea || Screen.width != lastScreenSize.x ||
                Screen.height != lastScreenSize.y)
            {
                ApplySafeArea();
            }
        }

        private void LateUpdate()
        {
            if (rows == null) return;
            float addedHeight = 0;
            for (int i = 0; i < rows.Length; i++)
            {
                RectTransform row = rows[i];
                if (row == null) continue;
                row.anchoredPosition = initialPositions[i] - new Vector2(0, addedHeight);
                Text expandingText = row == statusText.rectTransform ? statusText
                    : row == warningText.rectTransform ? warningText
                    : row == outputText.rectTransform ? outputText
                    : row == configText.rectTransform ? configText : null;
                if (expandingText == null) continue;

                // Keep long errors, latched-loss warnings and output paths readable without
                // shrinking text. The serialized scroll view provides access to lower rows.
                float height = Mathf.Max(initialSizes[i].y, Mathf.Ceil(expandingText.preferredHeight) + 8);
                row.sizeDelta = new Vector2(initialSizes[i].x, height);
                addedHeight += height - initialSizes[i].y;
            }
            contentRoot.sizeDelta = new Vector2(contentRoot.sizeDelta.x, initialContentHeight + addedHeight);
        }

        private void ApplySafeArea()
        {
            if (safeAreaRoot == null || Screen.width <= 0 || Screen.height <= 0)
                return;

            lastSafeArea = Screen.safeArea;
            lastScreenSize = new Vector2Int(Screen.width, Screen.height);
            safeAreaRoot.anchorMin = new Vector2(lastSafeArea.xMin / Screen.width,
                lastSafeArea.yMin / Screen.height);
            safeAreaRoot.anchorMax = new Vector2(lastSafeArea.xMax / Screen.width,
                lastSafeArea.yMax / Screen.height);
            safeAreaRoot.offsetMin = Vector2.zero;
            safeAreaRoot.offsetMax = Vector2.zero;
        }
    }
}
