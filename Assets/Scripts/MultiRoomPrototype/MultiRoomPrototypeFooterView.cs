using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype
{
    /// <summary>Serialized, state-free footer references.</summary>
    public sealed class MultiRoomPrototypeFooterView : MonoBehaviour
    {
        [SerializeField] private Button secondaryButton;
        [SerializeField] private TMP_Text secondaryLabel;
        [SerializeField] private Button primaryButton;
        [SerializeField] private TMP_Text primaryLabel;

        public Button SecondaryButton => secondaryButton;
        public TMP_Text SecondaryLabel => secondaryLabel;
        public Button PrimaryButton => primaryButton;
        public TMP_Text PrimaryLabel => primaryLabel;

        public void Configure(Button secondary, TMP_Text secondaryText, Button primary, TMP_Text primaryText)
        {
            secondaryButton = secondary;
            secondaryLabel = secondaryText;
            primaryButton = primary;
            primaryLabel = primaryText;
        }
    }
}
