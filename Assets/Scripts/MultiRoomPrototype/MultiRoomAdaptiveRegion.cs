using UnityEngine;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype
{
    public enum MultiRoomAdaptiveRegionKind
    {
        LiveHero,
        StatusHero
    }

    /// <summary>Lets only deliberate hero regions absorb available body height.</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(LayoutElement))]
    public sealed class MultiRoomAdaptiveRegion : MonoBehaviour
    {
        [SerializeField] private MultiRoomAdaptiveRegionKind kind;

        public MultiRoomAdaptiveRegionKind Kind => kind;
        public LayoutElement Layout => GetComponent<LayoutElement>();

        public void Configure(MultiRoomAdaptiveRegionKind value)
        {
            kind = value;
        }

        public void Apply(MultiRoomLayoutProfile profile, MultiRoomResponsiveMetrics metrics)
        {
            LayoutElement layout = Layout;
            float minimum = kind == MultiRoomAdaptiveRegionKind.LiveHero
                ? metrics.HeroMinimumHeight
                : metrics.HeroMinimumHeight * 0.78f;
            layout.minHeight = profile == MultiRoomLayoutProfile.CompactPhone ? 0f : minimum;
            layout.preferredHeight = -1f;
            layout.flexibleHeight = profile == MultiRoomLayoutProfile.CompactPhone ? 0f : 1f;
        }
    }
}
