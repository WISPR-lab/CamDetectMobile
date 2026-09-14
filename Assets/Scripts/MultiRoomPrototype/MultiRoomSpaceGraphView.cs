using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype
{
    /// <summary>One reusable Version A view. It owns only diagram display state, never study commands or timing.</summary>
    public sealed class MultiRoomSpaceGraphView : MonoBehaviour
    {
        [SerializeField] private TMP_Text heading, hint, note, legend, relationships, toggleLabel;
        [SerializeField] private GameObject expandedContent;
        [SerializeField] private RectTransform diagram;
        [SerializeField] private ScrollRect graphScroll;
        [SerializeField] private MultiRoomSpaceGraphNodeView nodePrefab;
        [SerializeField] private MultiRoomSpaceGraphEdges edges;
        [SerializeField] private Button toggle, previous, next, zoomIn, zoomOut, fit;
        private readonly Dictionary<string, MultiRoomSpaceGraphNodeView> nodes = new(StringComparer.Ordinal);
        private string contentKey;
        private float zoom = 1;
        public MultiRoomSpaceGraphModel Model { get; private set; }
        public IReadOnlyDictionary<string, MultiRoomSpaceGraphNodeView> NodeViews => nodes;
        public int MaterializationCount { get; private set; }
        public Button ToggleButton => toggle;
        public Button PreviousRoundButton => previous;
        public Button NextRoundButton => next;
        public Button ZoomInButton => zoomIn;
        public Button ZoomOutButton => zoomOut;
        public Button FitButton => fit;
        public bool Expanded => expandedContent.activeSelf;
        public int DisplayedRoundId { get; private set; }
        public string Heading => heading.text;
        public string RelationshipsText => relationships.text;

        public void Configure(TMP_Text title, TMP_Text waitingHint, TMP_Text setupNote, TMP_Text key, TMP_Text relations,
            TMP_Text expandLabel, GameObject body, RectTransform graphContent, ScrollRect scroll, MultiRoomSpaceGraphNodeView template,
            MultiRoomSpaceGraphEdges lines, Button expand, Button prior, Button following, Button plus, Button minus, Button fitButton)
        {
            heading = title; hint = waitingHint; note = setupNote; legend = key; relationships = relations; toggleLabel = expandLabel;
            expandedContent = body; diagram = graphContent; graphScroll = scroll; nodePrefab = template; edges = lines;
            toggle = expand; previous = prior; next = following; zoomIn = plus; zoomOut = minus; fit = fitButton;
        }
        public void SetExpanded(bool value)
        {
            expandedContent.SetActive(value); toggleLabel.text = value ? "Hide space graph" : "View space graph";
            LayoutRebuilder.MarkLayoutForRebuild((RectTransform)transform);
        }
        public void ToggleExpanded() => SetExpanded(!Expanded);
        public void ChangeZoom(float factor) { zoom = Mathf.Clamp(zoom * factor, 0.55f, 1.8f); ApplyZoom(); }
        public void FitWidth() { zoom = Mathf.Clamp(graphScroll.viewport.rect.width / 920f, 0.55f, 1.8f); ApplyZoom(); graphScroll.normalizedPosition = new Vector2(0, 1); }
        private void ApplyZoom()
        {
            diagram.localScale = Vector3.one * zoom;
            LayoutRebuilder.MarkLayoutForRebuild((RectTransform)transform);
        }
        public void Bind(MultiRoomSpaceGraphModel model, int roundId, int roundCount, bool canPreview, bool roundChanged)
        {
            Model = model; DisplayedRoundId = roundId;
            heading.text = roundId > 0 ? (roundChanged ? "Round changed \u2014 " : "") + $"Round {roundId} of {roundCount}" : "Full space connection graph";
            hint.text = roundId > 0 ? MultiRoomSpaceGraphModel.WaitingHint : "Schematic connections, not a geometric floor plan.";
            note.text = MultiRoomSpaceGraphModel.SafeAreaNote;
            legend.text = "ROI = this round's target set  |  Safe area = all other spaces\nSolid line: doorway / open boundary\nDashed line: visibility / pass-through context (not a doorway)";
            previous.transform.parent.gameObject.SetActive(canPreview);
            previous.gameObject.SetActive(canPreview); next.gameObject.SetActive(canPreview);
            previous.interactable = canPreview && roundId > 1; next.interactable = canPreview && roundId < roundCount;
            string key = string.Join("|", model.Nodes.Select(n => n.Id + ":" + n.Name + ":" + n.RoleLabel)) + "//" +
                string.Join("|", model.Edges.Select(e => e.FirstId + ":" + e.SecondId + ":" + e.Label));
            if (key == contentKey) return;
            bool geometryChanged = contentKey == null || nodes.Count != model.Nodes.Count || model.Nodes.Any(n => !nodes.ContainsKey(n.Id));
            foreach (string obsolete in nodes.Keys.Where(id => model.Nodes.All(n => n.Id != id)).ToArray())
            { Destroy(nodes[obsolete].gameObject); nodes.Remove(obsolete); }
            foreach (var node in model.Nodes)
            {
                if (!nodes.TryGetValue(node.Id, out var view))
                {
                    view = Instantiate(nodePrefab, diagram); view.name = "Space_" + node.Id;
                    view.gameObject.SetActive(true); nodes.Add(node.Id, view); MaterializationCount++;
                }
                view.Bind(node);
            }
            diagram.sizeDelta = model.CanvasSize; edges.rectTransform.sizeDelta = model.CanvasSize; edges.Bind(model);
            var names = model.Nodes.ToDictionary(n => n.Id, n => n.Name);
            relationships.text = model.Edges.Count == 0 ? "No confirmed relationships." : string.Join("\n", model.Edges.Select(e =>
                names[e.FirstId] + "  \u2014  " + names[e.SecondId] + ": " + e.Label));
            relationships.GetComponent<LayoutElement>().preferredHeight = Mathf.Max(38, relationships.GetPreferredValues(relationships.text, 820, 0).y + 12);
            contentKey = key;
            if (geometryChanged) FitWidth();
        }
    }
}
