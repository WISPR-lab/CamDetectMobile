using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype
{
    [Serializable]
    public sealed class MultiRoomPrototypeElementReference
    {
        [SerializeField] private string id;
        [SerializeField] private GameObject target;
        [SerializeField] private TMP_Text text;
        [SerializeField] private Button button;
        [SerializeField] private Image image;
        [SerializeField] private Image fillImage;
        [SerializeField] private GameObject selectedIndicator;
        [SerializeField] private TMP_Text selectedCaption;
        [SerializeField] private TMP_InputField input;

        public string Id => id;
        public GameObject Target => target;
        public TMP_Text Text => text;
        public Button Button => button;
        public Image Image => image;
        public Image FillImage => fillImage;
        public GameObject SelectedIndicator => selectedIndicator;
        public TMP_Text SelectedCaption => selectedCaption;
        public TMP_InputField Input => input;

        public MultiRoomPrototypeElementReference(
            string id,
            GameObject target = null,
            TMP_Text text = null,
            Button button = null,
            Image image = null,
            Image fillImage = null,
            GameObject selectedIndicator = null,
            TMP_Text selectedCaption = null,
            TMP_InputField input = null)
        {
            this.id = id;
            this.target = target;
            this.text = text;
            this.button = button;
            this.image = image;
            this.fillImage = fillImage;
            this.selectedIndicator = selectedIndicator;
            this.selectedCaption = selectedCaption;
            this.input = input;
        }
    }

    /// <summary>
    /// A state-free, serialized view of one protocol screen. The presenter binds
    /// values through stable element IDs; this component owns no experiment data.
    /// </summary>
    public sealed class MultiRoomPrototypeScreenView : MonoBehaviour
    {
        [SerializeField] private PrototypeScreen screen;
        [SerializeField] private MultiRoomScreenLayoutMode layoutMode;
        [SerializeField] private RectTransform content;
        [SerializeField] private ScrollRect scrollRect;
        [SerializeField] private ViewportFillContent viewportFill;
        [SerializeField] private MultiRoomAdaptiveSectionLayout adaptiveSectionLayout;
        [SerializeField] private MultiRoomPrototypeElementReference[] elements = Array.Empty<MultiRoomPrototypeElementReference>();

        private Dictionary<string, MultiRoomPrototypeElementReference> lookup;

        public PrototypeScreen Screen => screen;
        public MultiRoomScreenLayoutMode LayoutMode => layoutMode;
        public RectTransform Content => content;
        public ScrollRect ScrollRect => scrollRect;
        public ViewportFillContent ViewportFill => viewportFill;
        public MultiRoomAdaptiveSectionLayout AdaptiveSectionLayout => adaptiveSectionLayout;
        public IReadOnlyList<MultiRoomPrototypeElementReference> Elements => elements;

        public MultiRoomPrototypeElementReference Element(string id)
        {
            EnsureLookup();
            if (!lookup.TryGetValue(id, out MultiRoomPrototypeElementReference result))
                throw new InvalidOperationException($"Screen '{screen}' has no serialized element named '{id}'.");
            return result;
        }

        public bool TryElement(string id, out MultiRoomPrototypeElementReference result)
        {
            EnsureLookup();
            return lookup.TryGetValue(id, out result);
        }

        private void EnsureLookup()
        {
            if (lookup != null)
                return;

            lookup = new Dictionary<string, MultiRoomPrototypeElementReference>(StringComparer.Ordinal);
            foreach (MultiRoomPrototypeElementReference element in elements)
                lookup[element.Id] = element;
        }

        public void Configure(
            PrototypeScreen value,
            RectTransform contentRoot,
            ScrollRect screenScrollRect,
            MultiRoomScreenLayoutMode responsiveMode,
            ViewportFillContent viewportFillContent,
            MultiRoomAdaptiveSectionLayout semanticSectionLayout,
            IReadOnlyList<MultiRoomPrototypeElementReference> serializedElements)
        {
            screen = value;
            layoutMode = responsiveMode;
            content = contentRoot;
            scrollRect = screenScrollRect;
            viewportFill = viewportFillContent;
            adaptiveSectionLayout = semanticSectionLayout;
            elements = new MultiRoomPrototypeElementReference[serializedElements.Count];
            for (int i = 0; i < serializedElements.Count; i++)
                elements[i] = serializedElements[i];
            lookup = null;
        }

        public void MarkLayoutDirty()
        {
            if (viewportFill != null)
                viewportFill.MarkContentDirty();
        }
    }
}
