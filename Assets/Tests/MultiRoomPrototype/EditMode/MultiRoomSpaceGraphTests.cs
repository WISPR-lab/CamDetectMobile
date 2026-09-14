using System;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace CamDetect.MultiRoomPrototype.Tests
{
    public sealed class MultiRoomSpaceGraphTests
    {
        private static MultiRoomPrototypeState Layout(int count)
        {
            var state = new MultiRoomPrototypeState(); state.ConfigureSpaces(count);
            foreach (var area in state.Areas) { area.IsTransit = false; area.IsRoi = true; }
            foreach (var edge in state.Connections) edge.DoorOrOpenBoundary = edge.RequiredPassThrough = edge.VisibleFromEachOther = false;
            for (int i = 1; i < count; i++)
            {
                var edge = state.Connections.First(c => c.Connects(state.Areas[i - 1].Id, state.Areas[i].Id));
                edge.DoorOrOpenBoundary = true;
            }
            return state;
        }
        [TestCase(2)] [TestCase(5)] [TestCase(8)] [TestCase(20)]
        public void EveryConfiguredNodeAndConfirmedUndirectedEdgeIsRepresented(int count)
        {
            var state = Layout(count); state.Areas[count - 1].IsTransit = true;
            state.Areas[0].Name = "A long participant-provided name for the connected living and dining space";
            var graph = MultiRoomSpaceGraphModel.Build(state);
            Assert.That(graph.Nodes.Select(n => n.Id), Is.EquivalentTo(state.Areas.Select(a => a.Id)));
            Assert.That(graph.Nodes[0].Name, Is.EqualTo(state.Areas[0].Name));
            Assert.That(graph.Edges.Count, Is.EqualTo(count - 1));
            Assert.That(graph.Nodes.Last().IsTransit, Is.True);
            Assert.That(graph.Nodes.Select(n => n.Position).Distinct().Count(), Is.EqualTo(count));
            Assert.That(graph.Nodes.All(n => n.Position.x >= 0 && n.Position.x < graph.CanvasSize.x &&
                n.Position.y < 0 && -n.Position.y < graph.CanvasSize.y), Is.True);
        }
        [Test]
        public void ReciprocalRoundPreviewChangesRolesButKeepsIdsAndPositions()
        {
            var state = Layout(2); string a = state.Areas[0].Id, b = state.Areas[1].Id;
            var first = MultiRoomSpaceGraphModel.Build(state, new AdaptiveStudyRound(1, new[] { a }, new[] { b }), a);
            var second = MultiRoomSpaceGraphModel.Build(state, new AdaptiveStudyRound(2, new[] { b }, new[] { a }), b);
            Assert.That(first.Nodes.Select(n => n.Id), Is.EqualTo(second.Nodes.Select(n => n.Id)));
            Assert.That(first.Nodes.Select(n => n.Position), Is.EqualTo(second.Nodes.Select(n => n.Position)));
            Assert.That(first.Nodes.Single(n => n.Id == a).IsRoundTarget, Is.True);
            Assert.That(first.Nodes.Single(n => n.Id == b).IsSafeArea, Is.True);
            Assert.That(second.Nodes.Single(n => n.Id == b).IsRoundTarget, Is.True);
            Assert.That(second.Nodes.Single(n => n.Id == a).IsSafeArea, Is.True);
            Assert.That(state.TargetCount, Is.EqualTo(2));
        }
        [Test]
        public void CurrentSingleActionDoesNotRecolorTheOtherRoundRoiSafe()
        {
            var state = Layout(5); var targets = state.Areas.Take(2).Select(a => a.Id).ToArray();
            var safe = state.Areas.Skip(2).Select(a => a.Id).ToArray();
            var graph = MultiRoomSpaceGraphModel.Build(state, new AdaptiveStudyRound(1, targets, safe), targets[0]);
            Assert.That(graph.Nodes.Count(n => n.IsSafeArea), Is.EqualTo(3));
            Assert.That(graph.Nodes.Where(n => targets.Contains(n.Id)).All(n => n.IsRoundTarget && !n.IsSafeArea), Is.True);
            Assert.That(graph.Nodes.Count(n => n.IsCurrentAction), Is.EqualTo(1));
        }
        [Test]
        public void VisibilityAndPassThroughContextDoNotInventAWalkableDoorway()
        {
            var state = Layout(2); var edge = state.Connections.Single();
            edge.DoorOrOpenBoundary = false; edge.VisibleFromEachOther = true; edge.RequiredPassThrough = true;
            var graph = MultiRoomSpaceGraphModel.Build(state);
            Assert.That(graph.Edges.Single().Walkable, Is.False);
            Assert.That(graph.Edges.Single().Label, Does.Contain("Visibility / conflict"));
            Assert.That(graph.Nodes.All(n => n.IsGuardContext), Is.True);
        }
        [Test]
        public void ReverseDuplicateRelationshipIsOneUndirectedEdgeWithCombinedContext()
        {
            var state = Layout(2); var edge = state.Connections.Single();
            state.Connections.Add(new PrototypeConnection(edge.ToId, edge.FromId, visibleFromEachOther: true));
            var graph = MultiRoomSpaceGraphModel.Build(state);
            Assert.That(graph.Edges.Count, Is.EqualTo(1));
            Assert.That(graph.Edges[0].Walkable && graph.Edges[0].Visibility, Is.True);
        }
        [Test]
        public void InvalidConnectionOrNonPartitionRoundFailsClosed()
        {
            var state = Layout(2);
            Assert.Throws<InvalidOperationException>(() => MultiRoomSpaceGraphModel.Build(state,
                new AdaptiveStudyRound(1, new[] { state.Areas[0].Id }, new[] { "invented_outside" })));
            state.Connections.Add(new PrototypeConnection("missing", state.Areas[0].Id, true));
            Assert.Throws<InvalidOperationException>(() => MultiRoomSpaceGraphModel.Build(state));
        }
        [Test]
        public void NameAndRelationshipEditsUpdateGraphWithoutChangingConfiguredIdentity()
        {
            var state = Layout(2); var before = MultiRoomSpaceGraphModel.Build(state);
            state.Areas[0].Name = "Updated room name"; state.Connections.Single().VisibleFromEachOther = true;
            var after = MultiRoomSpaceGraphModel.Build(state);
            Assert.That(after.Nodes[0].Name, Is.EqualTo("Updated room name"));
            Assert.That(after.Edges.Single().Visibility, Is.True);
            Assert.That(after.Nodes.Select(n => n.Id), Is.EqualTo(before.Nodes.Select(n => n.Id)));
            Assert.That(after.Nodes.Select(n => n.Position), Is.EqualTo(before.Nodes.Select(n => n.Position)));
        }
    }
}
