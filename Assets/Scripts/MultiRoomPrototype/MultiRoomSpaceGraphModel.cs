using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace CamDetect.MultiRoomPrototype
{
    /// <summary>Schematic topology only. Positions are stable IDs/order, never measured locations.</summary>
    public sealed class MultiRoomSpaceGraphModel
    {
        public const string WaitingHint = "While waiting, please stay in the safe area.";
        public const string SafeAreaNote = "Safe area means outside this round's targets, not verified camera-free.";
        public sealed class Node
        {
            public string Id, Name;
            public Vector2 Position;
            public bool IsSessionTarget, IsRoundTarget, IsSafeArea, IsCurrentAction, IsTransit, IsGuardContext;
            public string RoleLabel => (IsRoundTarget ? "ROI \u2014 this round" : IsSafeArea ? "Safe area \u2014 wait here" : IsSessionTarget ? "Session target" : "Configured space") +
                (IsCurrentAction ? "\nCurrent action" : "") + (IsTransit ? "\nTransit context" : IsGuardContext ? "\nGuard context" : "");
        }
        public sealed class Edge
        {
            public string FirstId, SecondId;
            public bool Walkable, PassThroughContext, Visibility;
            public string Label => string.Join("; ", new[] { Walkable ? "Door / open boundary" : null,
                PassThroughContext ? "Pass-through context" : null, Visibility ? "Visibility / conflict" : null }.Where(x => x != null));
        }
        public IReadOnlyList<Node> Nodes { get; private set; }
        public IReadOnlyList<Edge> Edges { get; private set; }
        public Vector2 CanvasSize { get; private set; }

        public static MultiRoomSpaceGraphModel Build(MultiRoomPrototypeState state, AdaptiveStudyRound round = null, string currentActionId = null)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            var areas = state.Areas.OrderBy(a => a.Id, StringComparer.Ordinal).ToArray();
            var ids = new HashSet<string>(areas.Select(a => a.Id), StringComparer.Ordinal);
            if (ids.Count != areas.Length || ids.Contains(null)) throw new InvalidOperationException("Invalid space graph IDs.");
            var targets = new HashSet<string>(state.TargetAreas.Select(a => a.Id), StringComparer.Ordinal);
            var roundTargets = new HashSet<string>(round?.TargetSpaceIds ?? Array.Empty<string>(), StringComparer.Ordinal);
            var safe = new HashSet<string>(round?.SafeSpaceIds ?? Array.Empty<string>(), StringComparer.Ordinal);
            if (round != null && (roundTargets.Overlaps(safe) || !ids.SetEquals(roundTargets.Concat(safe))))
                throw new InvalidOperationException("Round ROI and safe-area sets must partition all configured spaces.");
            var edges = new List<Edge>();
            foreach (var relationship in state.Connections.Where(c => c.IsConnected))
            {
                if (!ids.Contains(relationship.FromId) || !ids.Contains(relationship.ToId) || relationship.FromId == relationship.ToId)
                    throw new InvalidOperationException("Connection refers to an invalid configured space.");
                string first = string.CompareOrdinal(relationship.FromId, relationship.ToId) < 0 ? relationship.FromId : relationship.ToId;
                string second = first == relationship.FromId ? relationship.ToId : relationship.FromId;
                var edge = edges.FirstOrDefault(e => e.FirstId == first && e.SecondId == second);
                if (edge == null) { edge = new Edge { FirstId = first, SecondId = second }; edges.Add(edge); }
                // Visibility and a required pass-through constraint alone never establish a doorway.
                edge.Walkable |= relationship.DoorOrOpenBoundary;
                edge.PassThroughContext |= relationship.RequiredPassThrough;
                edge.Visibility |= relationship.VisibleFromEachOther;
            }
            return new MultiRoomSpaceGraphModel
            {
                CanvasSize = new Vector2(920, Math.Max(290, (int)Math.Ceiling(areas.Length / 2.0) * 225 + 55)),
                Nodes = areas.Select((a, index) => new Node { Id = a.Id, Name = a.Name,
                    Position = new Vector2(index % 2 == 0 ? 220 : 700, -140 - index / 2 * 225),
                    IsSessionTarget = targets.Contains(a.Id), IsRoundTarget = roundTargets.Contains(a.Id), IsSafeArea = safe.Contains(a.Id),
                    IsCurrentAction = a.Id == currentActionId, IsTransit = a.IsTransit,
                    IsGuardContext = edges.Any(e => e.PassThroughContext && (e.FirstId == a.Id || e.SecondId == a.Id)) }).ToArray(),
                Edges = edges.OrderBy(e => e.FirstId, StringComparer.Ordinal).ThenBy(e => e.SecondId, StringComparer.Ordinal).ToArray()
            };
        }
    }
}
