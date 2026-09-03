using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype
{
    /// <summary>Serialized, state-free header references.</summary>
    public sealed class MultiRoomPrototypeHeaderView : MonoBehaviour
    {
        [SerializeField] private GameObject brandingGroup;
        [SerializeField] private GameObject setupProgressGroup;
        [SerializeField] private Button backButton;
        [SerializeField] private TMP_Text stepText;
        [SerializeField] private TMP_Text badgeText;
        [SerializeField] private RectTransform progressFill;

        public GameObject BrandingGroup => brandingGroup;
        public GameObject SetupProgressGroup => setupProgressGroup;
        public Button BackButton => backButton;
        public TMP_Text StepText => stepText;
        public TMP_Text BadgeText => badgeText;
        public RectTransform ProgressFill => progressFill;

        public void Configure(
            GameObject branding,
            GameObject setupProgress,
            Button back,
            TMP_Text step,
            TMP_Text badge,
            RectTransform fill)
        {
            brandingGroup = branding;
            setupProgressGroup = setupProgress;
            backButton = back;
            stepText = step;
            badgeText = badge;
            progressFill = fill;
        }

        public void SetWelcomeMode(bool welcome)
        {
            brandingGroup.SetActive(welcome);
            setupProgressGroup.SetActive(!welcome);
        }
    }
}
