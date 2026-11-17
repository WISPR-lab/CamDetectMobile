using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype
{
    /// <summary>
    /// Redesign v2 space map. Spaces are placed in rows by distance from space 1 (connected spaces
    /// in the next row), at most three per row, so boxes never overlap. The map grows taller with
    /// more spaces and the page scrolls. Lines are drawn under the boxes.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MultiRoomV2SpaceMap : MonoBehaviour
    {
        [SerializeField] private RectTransform area;
        [SerializeField] private RectTransform edgeLayer;
        [SerializeField] private Image edgeTemplate;
        [SerializeField] private List<RectTransform> nodes = new();
        [SerializeField] private LayoutElement layout;
        [SerializeField] private float nodeWidth = 266f;
        [SerializeField] private float nodeHeight = 133f;
        [SerializeField] private float rowGap = 78f;
        [SerializeField] private float padding = 44f;
        [SerializeField] private float lineWidth = 6f;
        private const int MaxPerRow = 3;
        private readonly List<Image> edgePool = new();
        private readonly List<(int row, int slot, int slots)> placement = new();
        private readonly List<(int a, int b)> edges = new();
        private int count;
        private float laidOutWidth = -1f;

        public IReadOnlyList<RectTransform> Nodes => nodes;
        public int LinkCount => edges.Count;
        public int RowCount { get; private set; }

        public void Configure(RectTransform mapArea, RectTransform lines, Image lineTemplate, List<RectTransform> nodeRects,
            LayoutElement mapLayout, float width, float height, float gap, float pad, float line)
        {
            area = mapArea;
            edgeLayer = lines;
            edgeTemplate = lineTemplate;
            nodes = nodeRects;
            layout = mapLayout;
            nodeWidth = width;
            nodeHeight = height;
            rowGap = gap;
            padding = pad;
            lineWidth = line;
        }

        public void SetGraph(int spaceCount, IEnumerable<(int a, int b)> links)
        {
            count = Mathf.Clamp(spaceCount, 0, nodes.Count);
            edges.Clear();
            var adjacency = new List<int>[count];
            for (int i = 0; i < count; i++)
                adjacency[i] = new List<int>();
            foreach ((int a, int b) in links)
            {
                if (a < 0 || b < 0 || a >= count || b >= count || a == b)
                    continue;
                edges.Add((a, b));
                adjacency[a].Add(b);
                adjacency[b].Add(a);
            }

            // Distance levels by breadth first search from space 1; unreached spaces start new levels.
            var level = new int[count];
            for (int i = 0; i < count; i++)
                level[i] = -1;
            int nextLevel = 0;
            for (int start = 0; start < count; start++)
            {
                if (level[start] >= 0)
                    continue;
                var queue = new Queue<int>();
                level[start] = nextLevel;
                queue.Enqueue(start);
                int deepest = nextLevel;
                while (queue.Count > 0)
                {
                    int current = queue.Dequeue();
                    foreach (int neighbour in adjacency[current])
                    {
                        if (level[neighbour] >= 0)
                            continue;
                        level[neighbour] = level[current] + 1;
                        deepest = Mathf.Max(deepest, level[neighbour]);
                        queue.Enqueue(neighbour);
                    }
                }
                nextLevel = deepest + 1;
            }

            // Order each level under its neighbours in the level above to limit crossings, then wrap at three.
            placement.Clear();
            for (int i = 0; i < count; i++)
                placement.Add((0, 0, 1));
            var position = new float[count];
            int row = 0;
            for (int l = 0; l < nextLevel; l++)
            {
                var members = new List<int>();
                for (int i = 0; i < count; i++)
                    if (level[i] == l)
                        members.Add(i);
                if (members.Count == 0)
                    continue;
                members.Sort((x, y) =>
                {
                    int byParent = Barycenter(x, l, level, adjacency, position).CompareTo(Barycenter(y, l, level, adjacency, position));
                    return byParent != 0 ? byParent : x.CompareTo(y);
                });
                for (int start = 0; start < members.Count; start += MaxPerRow)
                {
                    int slots = Mathf.Min(MaxPerRow, members.Count - start);
                    for (int s = 0; s < slots; s++)
                    {
                        int node = members[start + s];
                        placement[node] = (row, s, slots);
                        position[node] = (s + 0.5f) / slots;
                    }
                    row++;
                }
            }

            int rows = Mathf.Max(1, row);
            RowCount = row;
            float height = padding * 2f + rows * nodeHeight + (rows - 1) * rowGap;
            if (layout != null)
            {
                layout.minHeight = height;
                layout.preferredHeight = height;
                layout.flexibleHeight = 0f;
            }
            for (int i = 0; i < nodes.Count; i++)
                if (nodes[i] != null)
                    nodes[i].gameObject.SetActive(i < count);
            laidOutWidth = -1f;
            ApplyPositions();
        }

        private static float Barycenter(int node, int nodeLevel, int[] level, List<int>[] adjacency, float[] position)
        {
            float sum = 0f;
            int found = 0;
            foreach (int neighbour in adjacency[node])
            {
                if (level[neighbour] != nodeLevel - 1)
                    continue;
                sum += position[neighbour];
                found++;
            }
            return found == 0 ? 0.5f : sum / found;
        }

        private void LateUpdate()
        {
            if (area != null && !Mathf.Approximately(area.rect.width, laidOutWidth))
                ApplyPositions();
        }

        private Vector2 Centre(int node, float width)
        {
            (int row, int slot, int slots) = placement[node];
            float usable = Mathf.Max(0f, width - padding * 2f);
            float x = padding + usable * (slot + 0.5f) / slots;
            float y = padding + row * (nodeHeight + rowGap) + nodeHeight * 0.5f;
            return new Vector2(x, -y);
        }

        private void ApplyPositions()
        {
            if (area == null)
                return;
            float width = area.rect.width;
            laidOutWidth = width;
            float boxWidth = Mathf.Min(nodeWidth, (width - padding * 2f - 2f * 24f) / MaxPerRow);
            for (int i = 0; i < count && i < nodes.Count; i++)
            {
                RectTransform node = nodes[i];
                node.anchorMin = node.anchorMax = new Vector2(0f, 1f);
                node.pivot = new Vector2(0.5f, 0.5f);
                node.sizeDelta = new Vector2(Mathf.Max(80f, boxWidth), nodeHeight);
                node.anchoredPosition = Centre(i, width);
            }

            while (edgePool.Count < edges.Count && edgeTemplate != null)
            {
                Image line = Instantiate(edgeTemplate, edgeLayer != null ? edgeLayer : area);
                line.name = "Link";
                edgePool.Add(line);
            }
            for (int e = 0; e < edgePool.Count; e++)
            {
                Image line = edgePool[e];
                bool shown = e < edges.Count;
                line.gameObject.SetActive(shown);
                if (!shown)
                    continue;
                Vector2 from = Centre(edges[e].a, width);
                Vector2 to = Centre(edges[e].b, width);
                RectTransform rect = line.rectTransform;
                rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
                rect.pivot = new Vector2(0.5f, 0.5f);
                rect.anchoredPosition = (from + to) * 0.5f;
                rect.sizeDelta = new Vector2(Vector2.Distance(from, to), lineWidth);
                rect.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(to.y - from.y, to.x - from.x) * Mathf.Rad2Deg);
            }
        }
    }
}
