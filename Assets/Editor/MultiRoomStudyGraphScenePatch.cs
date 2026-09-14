using System;
using System.Linq;
using CamDetect.MultiRoomPrototype;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Adds an editable graph to the existing Version A study scene without rebuilding that scene.</summary>
public static class MultiRoomStudyGraphScenePatch
{
    private const string NodePath = "Assets/UI/MultiRoomPrototype/Prefabs/StudySpaceGraphNode.prefab";
    private static TMP_Text textTemplate;
    private static Image cardTemplate;
    [MenuItem("Tools/CamDetect/Update Study Space Graph")]
    public static void ApplyToStudyScene()
    {
        var scene = EditorSceneManager.OpenScene(MultiRoomStudySceneBuilder.StudyScenePath);
        var presenter = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<MultiRoomPrototypeController>(true)).Single();
        if (presenter.SpaceGraph != null)
        {
            NormalizeGraphControls(presenter.SpaceGraph);
            // Append the additive graph in authored data so legacy sibling addresses stay exact.
            presenter.SpaceGraph.transform.SetAsLastSibling();
            EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene); return;
        }
        textTemplate = presenter.Footer.PrimaryLabel;
        cardTemplate = presenter.Footer.PrimaryButton.GetComponent<Image>();
        var connection = presenter.Screens.Single(s => s.Screen == PrototypeScreen.Connections);
        var root = Box("StudySpaceGraph", connection.Content, new Color32(244, 246, 251, 255));
        var layout = root.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(18, 18, 14, 16); layout.spacing = 10;
        layout.childControlHeight = true; layout.childControlWidth = true; layout.childForceExpandHeight = false;
        root.AddComponent<LayoutElement>();
        var graph = root.AddComponent<MultiRoomSpaceGraphView>();
        var title = Text("GraphHeading", root.transform, "Full space connection graph", 25, 38);
        title.fontStyle = FontStyles.Bold;
        var hint = Text("WaitingInstruction", root.transform, MultiRoomSpaceGraphModel.WaitingHint, 23, 68);
        var toggle = Button("ViewSpaceGraph", root.transform, "View space graph");
        var body = Box("ExpandedGraph", root.transform, Color.clear);
        var bodyLayout = body.AddComponent<VerticalLayoutGroup>();
        bodyLayout.spacing = 10; bodyLayout.childControlHeight = bodyLayout.childControlWidth = true;
        bodyLayout.childForceExpandHeight = false;
        var previews = Row("RoundPreviewControls", body.transform);
        var previous = Button("PreviousRound", previews.transform, "Previous round");
        var next = Button("NextRound", previews.transform, "Next round");
        var tools = Row("GraphZoomControls", body.transform);
        var minus = Button("ZoomOut", tools.transform, "Zoom out");
        var plus = Button("ZoomIn", tools.transform, "Zoom in");
        var fit = Button("FitWidth", tools.transform, "Fit width");
        var scrollObject = Box("GraphViewport", body.transform, Color.white);
        scrollObject.AddComponent<LayoutElement>().preferredHeight = 390;
        var viewport = scrollObject.GetComponent<RectTransform>();
        scrollObject.AddComponent<RectMask2D>();
        var scroll = scrollObject.AddComponent<ScrollRect>();
        scroll.viewport = viewport; scroll.horizontal = scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped; scroll.scrollSensitivity = 25;
        var diagram = Box("GraphCanvas", viewport, Color.clear).GetComponent<RectTransform>();
        diagram.anchorMin = diagram.anchorMax = diagram.pivot = new Vector2(0, 1);
        diagram.sizeDelta = new Vector2(920, 290); scroll.content = diagram;
        var edgeObject = new GameObject("UndirectedRelationships", typeof(RectTransform), typeof(CanvasRenderer), typeof(MultiRoomSpaceGraphEdges));
        edgeObject.layer = 5;
        edgeObject.transform.SetParent(diagram, false);
        var edgeRect = (RectTransform)edgeObject.transform;
        edgeRect.anchorMin = edgeRect.anchorMax = edgeRect.pivot = new Vector2(0, 1);
        var edges = edgeObject.GetComponent<MultiRoomSpaceGraphEdges>(); edges.raycastTarget = false;
        Text("PanHint", body.transform, "Drag the diagram to see all spaces; zoom for long names.", 20, 42);
        var legend = Text("GraphLegend", body.transform, "", 19, 108);
        var relations = Text("ConfirmedRelationships", body.transform, "", 19, 44);
        var note = Text("SafeAreaMeaning", body.transform, MultiRoomSpaceGraphModel.SafeAreaNote, 19, 60);
        var template = CreateNodePrefab();
        graph.Configure(title, hint, note, legend, relations, toggle.GetComponentInChildren<TMP_Text>(), body, diagram, scroll, template,
            edges, toggle, previous, next, plus, minus, fit);
        NormalizeGraphControls(graph);
        graph.SetExpanded(true); presenter.ConfigureSpaceGraph(graph);
        root.transform.SetAsLastSibling();
        EditorUtility.SetDirty(presenter); EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene); AssetDatabase.SaveAssets();
        Debug.Log("[MultiRoomGraph] Added one reusable, serialized study graph; prototype and hardware settings retained.");
    }
    private static MultiRoomSpaceGraphNodeView CreateNodePrefab()
    {
        var root = Box("StudySpaceGraphNode", null, new Color32(232, 235, 244, 255));
        var rect = (RectTransform)root.transform;
        rect.anchorMin = rect.anchorMax = new Vector2(0, 1); rect.pivot = new Vector2(.5f, .5f); rect.sizeDelta = new Vector2(340, 178);
        root.AddComponent<Outline>().effectDistance = new Vector2(4, 4);
        var layout = root.AddComponent<VerticalLayoutGroup>(); layout.padding = new RectOffset(12, 12, 8, 8); layout.spacing = 2;
        layout.childControlHeight = layout.childControlWidth = true; layout.childForceExpandHeight = false;
        var name = Text("SpaceName", root.transform, "Configured space", 22, 58); name.fontStyle = FontStyles.Bold;
        name.enableAutoSizing = true; name.fontSizeMin = 15; name.fontSizeMax = 22; name.overflowMode = TextOverflowModes.Overflow;
        var id = Text("StableSpaceId", root.transform, "space_id", 15, 20);
        var role = Text("RoundRole", root.transform, "Configured space", 18, 76);
        var node = root.AddComponent<MultiRoomSpaceGraphNodeView>(); node.Configure(name, id, role, root.GetComponent<Image>());
        var prefab = PrefabUtility.SaveAsPrefabAsset(root, NodePath); UnityEngine.Object.DestroyImmediate(root);
        return prefab.GetComponent<MultiRoomSpaceGraphNodeView>();
    }
    private static GameObject Row(string name, Transform parent)
    {
        var row = Box(name, parent, Color.clear); row.AddComponent<LayoutElement>().preferredHeight = 62;
        var layout = row.AddComponent<HorizontalLayoutGroup>(); layout.spacing = 10;
        layout.childControlWidth = layout.childControlHeight = true; layout.childForceExpandWidth = true; layout.childForceExpandHeight = false;
        return row;
    }
    private static void NormalizeGraphControls(MultiRoomSpaceGraphView graph)
    {
        foreach (var row in graph.GetComponentsInChildren<HorizontalLayoutGroup>(true))
        {
            row.childForceExpandHeight = false;
            var metrics = row.GetComponent<LayoutElement>();
            metrics.minHeight = metrics.preferredHeight = 62; metrics.flexibleHeight = 0;
        }
        foreach (var button in graph.GetComponentsInChildren<Button>(true))
        {
            var metrics = button.GetComponent<LayoutElement>();
            metrics.minHeight = metrics.preferredHeight = 62; metrics.flexibleHeight = 0;
        }
    }
    private static GameObject Box(string name, Transform parent, Color color)
    {
        var result = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        result.layer = 5;
        result.transform.SetParent(parent, false); var image = result.GetComponent<Image>();
        image.color = color; image.sprite = cardTemplate.sprite; image.type = cardTemplate.type; image.raycastTarget = color.a > 0;
        return result;
    }
    private static TMP_Text Text(string name, Transform parent, string value, float size, float height)
    {
        var root = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI), typeof(LayoutElement));
        root.layer = 5;
        root.transform.SetParent(parent, false); var text = root.GetComponent<TextMeshProUGUI>();
        text.font = textTemplate.font; text.fontSharedMaterial = textTemplate.fontSharedMaterial;
        text.text = value; text.fontSize = size; text.color = new Color32(31, 36, 59, 255);
        text.enableWordWrapping = true; text.raycastTarget = false; text.overflowMode = TextOverflowModes.Overflow;
        root.GetComponent<LayoutElement>().preferredHeight = height; return text;
    }
    private static Button Button(string name, Transform parent, string label)
    {
        var root = Box(name, parent, new Color32(228, 224, 250, 255)); root.AddComponent<LayoutElement>().preferredHeight = 62;
        var button = root.AddComponent<Button>(); button.targetGraphic = root.GetComponent<Image>();
        var text = Text("Label", root.transform, label, 21, 54); text.alignment = TextAlignmentOptions.Center;
        var rect = text.rectTransform; rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(8, 4); rect.offsetMax = new Vector2(-8, -4); return button;
    }
}
