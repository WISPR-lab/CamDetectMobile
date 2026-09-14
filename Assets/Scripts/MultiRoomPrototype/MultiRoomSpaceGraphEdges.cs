using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype
{
    /// <summary>Undirected solid doorway edges and dashed context edges; never arrows.</summary>
    public sealed class MultiRoomSpaceGraphEdges : MaskableGraphic
    {
        private MultiRoomSpaceGraphModel model;
        public void Bind(MultiRoomSpaceGraphModel value) { model = value; SetVerticesDirty(); }
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear(); if (model == null) return;
            var nodes = model.Nodes.ToDictionary(n => n.Id);
            foreach (var edge in model.Edges)
            {
                Vector2 a = nodes[edge.FirstId].Position, b = nodes[edge.SecondId].Position;
                if (edge.Walkable) Line(vh, a, b, new Color32(55, 99, 117, 255), 5);
                if (edge.Visibility || edge.PassThroughContext)
                {
                    Vector2 shift = new Vector2(-(b - a).normalized.y, (b - a).normalized.x) * (edge.Walkable ? 10 : 0);
                    float length = Vector2.Distance(a, b);
                    for (float d = 0; d < length; d += 22)
                        Line(vh, Vector2.Lerp(a, b, d / length) + shift,
                            Vector2.Lerp(a, b, Mathf.Min(d + 12, length) / length) + shift, new Color32(144, 99, 59, 255), 3);
                }
            }
        }
        private static void Line(VertexHelper vh, Vector2 a, Vector2 b, Color32 color, float width)
        {
            var normal = new Vector2(-(b - a).normalized.y, (b - a).normalized.x) * width / 2;
            int start = vh.currentVertCount;
            foreach (Vector2 point in new[] { a - normal, a + normal, b + normal, b - normal })
                vh.AddVert(point, color, Vector2.zero);
            vh.AddTriangle(start, start + 1, start + 2); vh.AddTriangle(start, start + 2, start + 3);
        }
    }
}
