using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype
{
    public sealed class MultiRoomSpaceGraphNodeView : MonoBehaviour
    {
        [SerializeField] private TMP_Text title, identity, role;
        [SerializeField] private Image card;
        public string SpaceId { get; private set; }
        public string RoleLabel => role.text;
        public void Configure(TMP_Text nameLabel, TMP_Text idLabel, TMP_Text roleLabel, Image background)
        { title = nameLabel; identity = idLabel; role = roleLabel; card = background; }
        public void Bind(MultiRoomSpaceGraphModel.Node node)
        {
            SpaceId = node.Id; title.text = node.Name; identity.text = node.Id; role.text = node.RoleLabel;
            card.color = node.IsRoundTarget ? new Color32(223, 216, 255, 255) : node.IsSafeArea ? new Color32(214, 241, 230, 255) : new Color32(232, 235, 244, 255);
            var outline = GetComponent<Outline>();
            if (outline != null) { outline.enabled = node.IsCurrentAction; outline.effectColor = new Color32(79, 54, 154, 255); }
            ((RectTransform)transform).anchoredPosition = node.Position;
        }
    }
}
