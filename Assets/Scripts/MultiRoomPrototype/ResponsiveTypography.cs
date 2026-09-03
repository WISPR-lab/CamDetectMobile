using TMPro;
using UnityEngine;

namespace CamDetect.MultiRoomPrototype
{
    /// <summary>Applies a restrained profile scale without enabling aggressive TMP auto-size.</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(TMP_Text))]
    public sealed class ResponsiveTypography : MonoBehaviour
    {
        [SerializeField] private float authoredSize;

        public float AuthoredSize => authoredSize;

        public void Configure(float size)
        {
            authoredSize = size;
        }

        public void Apply(MultiRoomResponsiveMetrics metrics)
        {
            TMP_Text text = GetComponent<TMP_Text>();
            if (authoredSize <= 0f)
                authoredSize = text.fontSize;
            text.enableAutoSizing = false;
            text.fontSize = authoredSize * metrics.TypographyScale;
            text.enableWordWrapping = true;
        }
    }
}
