using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype
{
    /// <summary>A serialized repeated-row prefab bound by stable space ID.</summary>
    public sealed class MultiRoomPrototypeSpaceRowView : MonoBehaviour
    {
        [SerializeField] private TMP_Text nameLabel;
        [SerializeField] private TMP_Text roleLabel;
        [SerializeField] private TMP_Text stateLabel;
        [SerializeField] private Button toggleButton;
        [SerializeField] private Image background;

        public string SpaceId { get; private set; }
        public TMP_Text NameLabel => nameLabel;
        public TMP_Text RoleLabel => roleLabel;
        public TMP_Text StateLabel => stateLabel;
        public Button ToggleButton => toggleButton;

        public void ConfigureReferences(
            TMP_Text spaceName,
            TMP_Text role,
            TMP_Text state,
            Button toggle,
            Image rowBackground)
        {
            nameLabel = spaceName;
            roleLabel = role;
            stateLabel = state;
            toggleButton = toggle;
            background = rowBackground;
        }

        public void Bind(
            string spaceId,
            string spaceName,
            string role,
            string state,
            bool selected,
            bool interactable,
            UnityAction action)
        {
            SpaceId = spaceId;
            nameLabel.text = spaceName;
            roleLabel.text = role;
            stateLabel.text = state;
            toggleButton.interactable = interactable;
            toggleButton.onClick.RemoveAllListeners();
            if (action != null)
                toggleButton.onClick.AddListener(action);

            if (ColorUtility.TryParseHtmlString(selected ? "#F0EDFF" : "#FFFFFF", out Color fill))
                background.color = fill;
            if (ColorUtility.TryParseHtmlString(selected ? "#5546DA" : "#72788D", out Color stateColor))
                stateLabel.color = stateColor;
        }
    }
}
