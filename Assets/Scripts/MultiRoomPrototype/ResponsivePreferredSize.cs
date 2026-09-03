using UnityEngine;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype
{
    public enum MultiRoomResponsiveSizeKind
    {
        WelcomeMap,
        LiveTimer,
        RegistrationStatus,
        Graph,
        SpacePreview
    }

    /// <summary>Applies the few profile-dependent visual sizes from the centralized token set.</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(LayoutElement))]
    public sealed class ResponsivePreferredSize : MonoBehaviour
    {
        [SerializeField] private MultiRoomResponsiveSizeKind kind;
        [SerializeField] private bool square;

        public MultiRoomResponsiveSizeKind Kind => kind;

        public void Configure(MultiRoomResponsiveSizeKind value, bool keepSquare = false)
        {
            kind = value;
            square = keepSquare;
        }

        public void Apply(MultiRoomLayoutProfile profile, MultiRoomResponsiveMetrics metrics)
        {
            LayoutElement layout = GetComponent<LayoutElement>();
            float height;
            switch (kind)
            {
                case MultiRoomResponsiveSizeKind.WelcomeMap:
                    height = metrics.WelcomeMapHeight;
                    break;
                case MultiRoomResponsiveSizeKind.LiveTimer:
                    height = metrics.LiveTimerSize;
                    break;
                case MultiRoomResponsiveSizeKind.RegistrationStatus:
                    height = profile == MultiRoomLayoutProfile.CompactPhone ? 224f :
                        profile == MultiRoomLayoutProfile.TallPhone ? 292f : 260f;
                    break;
                case MultiRoomResponsiveSizeKind.Graph:
                    height = profile == MultiRoomLayoutProfile.TallPhone ? 232f :
                        profile == MultiRoomLayoutProfile.CompactPhone ? 172f : 196f;
                    break;
                case MultiRoomResponsiveSizeKind.SpacePreview:
                    height = profile == MultiRoomLayoutProfile.TallPhone ? 210f :
                        profile == MultiRoomLayoutProfile.CompactPhone ? 126f : 156f;
                    break;
                default:
                    height = layout.preferredHeight;
                    break;
            }

            layout.minHeight = height;
            layout.preferredHeight = height;
            layout.flexibleHeight = 0f;
            if (square)
            {
                layout.minWidth = height;
                layout.preferredWidth = height;
                layout.flexibleWidth = 0f;
            }
        }
    }
}
