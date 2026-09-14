using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype.Tests
{
    public sealed partial class MultiRoomActualAnalyzedStudyButtonsTests
    {
        private IEnumerator ConfigureSyntheticTwoSpaceGraph()
        {
            presenter.State.ConfigureSpaces(2);
            foreach (var area in presenter.State.Areas) { area.IsRoi = true; area.IsTransit = false; }
            presenter.State.Areas[0].Name = "SYNTHETIC TEST: room A";
            presenter.State.Areas[1].Name = "SYNTHETIC TEST: room B";
            presenter.State.Connections.Single().DoorOrOpenBoundary = true;
            coordinator.SyncNfcRegistry(); presenter.State.TryBuildGroups(out _);
            coordinator.NavigateTo(PrototypeScreen.Readiness); coordinator.RefreshPresentation();
            yield return null; yield return null;
            Assert.That(presenter.SpaceGraph, Is.Not.Null, "The actual authored production scene must bind the reusable graph.");
            Assert.That(coordinator.CanStartAnalyzedStudy, Is.True);
        }

        [UnityTest]
        public IEnumerator ActualGraphReviewAndReciprocalRoundPreviewsUseOneStableLayout()
        {
            yield return ConfigureSyntheticTwoSpaceGraph();
            var graph = presenter.SpaceGraph;
            coordinator.NavigateTo(PrototypeScreen.Connections); coordinator.RefreshPresentation();
            Click(presenter.Footer.PrimaryButton); yield return null; // Real serialized Review graph control.
            Assert.That(presenter.State.GraphReviewVisible, Is.True);
            Assert.That(graph.gameObject.activeInHierarchy && graph.Expanded, Is.True);
            Assert.That(graph.Model.Nodes.Count, Is.EqualTo(2)); Assert.That(graph.Model.Edges.Count, Is.EqualTo(1));
            Assert.That(graph.Model.Nodes.Select(n => n.Id), Is.EquivalentTo(presenter.State.Areas.Select(a => a.Id)));
            Assert.That(graph.RelationshipsText, Does.Contain("Door / open boundary"));
            yield return CaptureActualGraph("01-synthetic-full-connection-review");
            Click(presenter.Footer.PrimaryButton); yield return null; // ROI selection.
            Click(presenter.Footer.PrimaryButton); yield return null; // Build detection groups.
            Assert.That(presenter.State.Screen, Is.EqualTo(PrototypeScreen.Groups));
            Assert.That(graph.DisplayedRoundId, Is.EqualTo(1));
            var positions = graph.Model.Nodes.Select(n => n.Position).ToArray();
            var instances = graph.NodeViews.ToDictionary(p => p.Key, p => p.Value.GetInstanceID());
            Assert.That(graph.Model.Nodes.Single(n => n.Id == "space_01").IsRoundTarget, Is.True);
            Assert.That(graph.Model.Nodes.Single(n => n.Id == "space_02").IsSafeArea, Is.True);
            yield return CaptureActualGraph("02-synthetic-round-1-preview");
            Click(graph.NextRoundButton); yield return null;
            Assert.That(graph.DisplayedRoundId, Is.EqualTo(2));
            Assert.That(graph.Model.Nodes.Single(n => n.Id == "space_02").IsRoundTarget, Is.True);
            Assert.That(graph.Model.Nodes.Single(n => n.Id == "space_01").IsSafeArea, Is.True);
            Assert.That(graph.Model.Nodes.Select(n => n.Position), Is.EqualTo(positions));
            Assert.That(graph.NodeViews.All(p => instances[p.Key] == p.Value.GetInstanceID()), Is.True);
            Assert.That(presenter.State.TargetCount, Is.EqualTo(2));
            yield return CaptureActualGraph("03-synthetic-round-2-preview");
            AssertNoWaitingConfirmation();
            Assert.That(Count("multiroom.session.create"), Is.Zero);
        }

        [UnityTest]
        public IEnumerator ActualGraphEditReturnUpdatesNamesRelationshipsAndInvalidatesRoundPlan()
        {
            yield return ConfigureSyntheticTwoSpaceGraph();
            var graph = presenter.SpaceGraph;
            Click(graph.NextRoundButton); yield return null;
            Assert.That(graph.DisplayedRoundId, Is.EqualTo(2));
            coordinator.NavigateTo(PrototypeScreen.Connections); coordinator.RefreshPresentation();
            Click(presenter.Footer.PrimaryButton); yield return null;
            Click(presenter.Footer.SecondaryButton); yield return null; // Edit pairs, not graph-only state mutation.
            Assert.That(presenter.State.GraphReviewVisible, Is.False);
            var connections = presenter.Screens.Single(s => s.Screen == PrototypeScreen.Connections);
            Click(connections.Element("visible").Button); yield return null;
            Assert.That(presenter.State.Connections.Single().VisibleFromEachOther, Is.True);
            presenter.State.RegistrationIndex = 0;
            coordinator.NavigateTo(PrototypeScreen.Registration); coordinator.RefreshPresentation(); yield return null;
            var nameInput = presenter.Screens.Single(s => s.Screen == PrototypeScreen.Registration).Element("spaceInput").Input;
            nameInput.text = "SYNTHETIC TEST: renamed long living and dining room"; yield return null;
            coordinator.NavigateTo(PrototypeScreen.Readiness); coordinator.RefreshPresentation(); yield return null;
            Assert.That(graph.DisplayedRoundId, Is.EqualTo(1), "Edited setup invalidates the prior round preview plan.");
            Assert.That(graph.Model.Nodes.Single(n => n.Id == "space_01").Name, Is.EqualTo(nameInput.text));
            Assert.That(graph.Model.Edges.Single().Visibility, Is.True);
            Assert.That(graph.Model.Edges.Single().Walkable, Is.True);
            Assert.That(Count("multiroom.session.create"), Is.Zero);
        }

        [UnityTest]
        public IEnumerator ActualGraphRemainsAccessibleAfterExitWithoutChangingDeadlineOrOwnership()
        {
            yield return ConfigureSyntheticTwoSpaceGraph();
            var graph = presenter.SpaceGraph; var sink = presenter.CommandSink;
            Click(presenter.Footer.PrimaryButton); yield return AwaitPhase(CapturePhase.Active);
            double cooldownDeadline = coordinator.AdaptiveStudy.Deadline;
            int materializations = graph.MaterializationCount;
            Click(graph.ToggleButton); yield return null;
            Click(presenter.Footer.PrimaryButton); yield return null; // View space graph.
            Assert.That(graph.Expanded, Is.True);
            Assert.That(coordinator.AdaptiveStudy.Deadline, Is.EqualTo(cooldownDeadline));
            Advance(300); yield return null; AckReader(); yield return null;
            Scan("040001"); yield return null;
            Advance(2); yield return new WaitForSeconds(1.1f);
            Scan("040001"); yield return null;
            Assert.That(coordinator.AdaptiveStudy.State, Is.EqualTo(AdaptiveStudyState.Idle));
            Assert.That(graph.gameObject.activeInHierarchy && graph.Expanded, Is.True);
            double idleDeadline = coordinator.AdaptiveStudy.Deadline;
            Assert.That(coordinator.Vectors.Vector, Is.EqualTo(new[] { 0, 0 }));
            Assert.That(graph.Model.Nodes.Single(n => n.Id == "space_01").IsRoundTarget, Is.True);
            Assert.That(graph.Model.Nodes.Single(n => n.Id == "space_02").IsSafeArea, Is.True);
            Assert.That(graph.Model.Nodes.Any(n => n.IsCurrentAction), Is.False, "Idle must not depict an active action or guessed participant location.");
            Click(graph.ZoomInButton); Click(graph.ZoomOutButton); Click(graph.FitButton);
            Click(graph.ToggleButton);
            var idleScreen = presenter.Screens.Single(s => s.Screen == PrototypeScreen.Readiness);
            idleScreen.ScrollRect.verticalNormalizedPosition = 0;
            Click(presenter.Footer.PrimaryButton); yield return null;
            Assert.That(idleScreen.ScrollRect.verticalNormalizedPosition, Is.EqualTo(1).Within(.01), "View graph brings its diagram back into view.");
            Assert.That(graph.MaterializationCount, Is.EqualTo(materializations), "Timer/role/view changes retain graph node objects.");
            Assert.That(presenter.CommandSink, Is.SameAs(sink));
            Assert.That(coordinator.AdaptiveStudy.Deadline, Is.EqualTo(idleDeadline));
            Assert.That(presenter.Footer.SecondaryButton.interactable, Is.True, "Safe stop stays accessible beside the graph.");
            AssertNoWaitingConfirmation();
            yield return CaptureActualGraph("04-synthetic-idle-after-accepted-exit");
            Advance(29); Assert.That(coordinator.AdaptiveStudy.State, Is.EqualTo(AdaptiveStudyState.Idle));
            Advance(1); Assert.That(coordinator.AdaptiveStudy.State, Is.EqualTo(AdaptiveStudyState.Ready));
            yield return StopStudy();
        }

        private IEnumerator CaptureActualGraph(string filename)
        {
            // The actual serialized Canvas is rendered by Unity. Only this test's configured layout is synthetic.
            const int width = 1080, height = 2220;
            var canvas = presenter.GetComponent<Canvas>();
            Assert.That(canvas, Is.Not.Null);
            var camera = Camera.main; Assert.That(camera, Is.Not.Null);
            var originalMode = canvas.renderMode; var originalCamera = canvas.worldCamera;
            var originalTarget = camera.targetTexture; int originalMask = camera.cullingMask;
            bool originalOrthographic = camera.orthographic; float originalPlane = canvas.planeDistance;
            var previousActive = RenderTexture.active;
            var texture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 1 };
            texture.Create();
            try
            {
                camera.cullingMask = ~0; camera.orthographic = true; camera.targetTexture = texture;
                canvas.renderMode = RenderMode.ScreenSpaceCamera; canvas.worldCamera = camera; canvas.planeDistance = 1;
                presenter.ResponsiveLayout.ApplyCaptureViewport(width, height, new Rect(0, 78, width, height - 144));
                coordinator.RefreshPresentation(); presenter.SpaceGraph.SetExpanded(true);
                Canvas.ForceUpdateCanvases(); LayoutRebuilder.ForceRebuildLayoutImmediate(presenter.SafeAreaRoot);
                foreach (var screen in presenter.Screens.Where(s => s.gameObject.activeSelf))
                { LayoutRebuilder.ForceRebuildLayoutImmediate(screen.Content); screen.ScrollRect.StopMovement(); screen.ScrollRect.verticalNormalizedPosition = 1; }
                presenter.SpaceGraph.FitWidth(); Canvas.ForceUpdateCanvases();
                yield return null;
                Assert.That(((RectTransform)presenter.SpaceGraph.ZoomInButton.transform).rect.height, Is.LessThanOrEqualTo(80),
                    "Graph controls must not stretch into oversized cards and displace the diagram.");
                camera.Render(); RenderTexture.active = texture;
                var screenshot = new Texture2D(width, height, TextureFormat.RGBA32, false);
                try
                {
                    screenshot.ReadPixels(new Rect(0, 0, width, height), 0, 0, false); screenshot.Apply(false, false);
                    string folder = Path.GetFullPath(Path.Combine(Application.dataPath, "../../.graph-waiting-20260913/screenshots"));
                    Directory.CreateDirectory(folder); File.WriteAllBytes(Path.Combine(folder, filename + ".png"), screenshot.EncodeToPNG());
                    File.WriteAllText(Path.Combine(folder, "README.txt"), "Actual Unity scene renders from clearly labeled SYNTHETIC TEST layouts; not the participant's home and not physical test evidence.\n");
                }
                finally { UnityEngine.Object.Destroy(screenshot); }
            }
            finally
            {
                presenter.ResponsiveLayout.ClearCaptureViewport(); canvas.renderMode = originalMode; canvas.worldCamera = originalCamera;
                canvas.planeDistance = originalPlane; camera.targetTexture = originalTarget; camera.cullingMask = originalMask;
                camera.orthographic = originalOrthographic; RenderTexture.active = previousActive;
                texture.Release(); UnityEngine.Object.Destroy(texture);
            }
        }
    }
}
