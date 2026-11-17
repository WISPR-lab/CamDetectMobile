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

        // Redesign v2: before the session, connections are edited on one screen and the round preview is the
        // Rounds screen map. The serialized graph view is only shown once the study session is live.
        [UnityTest]
        public IEnumerator ActualConnectionsAndReciprocalRoundPreviewsUseOneStableLayout()
        {
            yield return ConfigureSyntheticTwoSpaceGraph();
            var graph = presenter.SpaceGraph;
            Assert.That(graph.gameObject.activeInHierarchy, Is.False, "The live graph stays hidden before the session.");
            coordinator.NavigateTo(PrototypeScreen.Connections); coordinator.RefreshPresentation(); yield return null;
            var connections = presenter.Screens.Single(s => s.Screen == PrototypeScreen.Connections);
            Assert.That(connections.Element("linkSummary1").Text.text, Is.EqualTo("SYNTHETIC TEST: room B"));
            Assert.That(connections.Element("linkSummary2").Text.text, Is.EqualTo("SYNTHETIC TEST: room A"));
            Assert.That(graph.gameObject.activeInHierarchy, Is.False);

            coordinator.NavigateTo(PrototypeScreen.RoiSelection); coordinator.RefreshPresentation(); yield return null;
            var roi = presenter.Screens.Single(s => s.Screen == PrototypeScreen.RoiSelection);
            Assert.That(roi.Element("roiMap").Target.GetComponent<MultiRoomV2SpaceMap>().LinkCount, Is.EqualTo(1));
            Click(presenter.Footer.PrimaryButton); yield return null; // Continue with 2 spaces.
            Assert.That(presenter.State.Screen, Is.EqualTo(PrototypeScreen.Groups));
            var groups = presenter.Screens.Single(s => s.Screen == PrototypeScreen.Groups);
            Assert.That(groups.Element("roundTitle").Text.text, Is.EqualTo("Round 1 of 2"));
            Assert.That(Near(groups.Element("roundNode1").FillImage.color, "5B4BE0"), Is.True);
            Assert.That(Near(groups.Element("roundNode2").FillImage.color, "E7F6EF"), Is.True);
            yield return null;
            var positions = Enumerable.Range(1, 2).Select(i => ((RectTransform)groups.Element($"roundNode{i}").Target.transform).anchoredPosition).ToArray();
            Click(groups.Element("nextRound").Button); yield return null;
            Assert.That(groups.Element("roundTitle").Text.text, Is.EqualTo("Round 2 of 2"));
            Assert.That(Near(groups.Element("roundNode2").FillImage.color, "5B4BE0"), Is.True);
            Assert.That(Near(groups.Element("roundNode1").FillImage.color, "E7F6EF"), Is.True);
            Assert.That(Enumerable.Range(1, 2).Select(i => ((RectTransform)groups.Element($"roundNode{i}").Target.transform).anchoredPosition),
                Is.EqualTo(positions), "Paging rounds keeps every box in place.");
            Assert.That(presenter.State.TargetCount, Is.EqualTo(2));
            Assert.That(graph.gameObject.activeInHierarchy, Is.False);
            AssertNoWaitingConfirmation();
            Assert.That(Count("multiroom.session.create"), Is.Zero);
        }

        [UnityTest]
        public IEnumerator ActualConnectionEditAndRenameShowOnTheRoundMap()
        {
            yield return ConfigureSyntheticTwoSpaceGraph();
            coordinator.NavigateTo(PrototypeScreen.Connections); coordinator.RefreshPresentation(); yield return null;
            var connections = presenter.Screens.Single(s => s.Screen == PrototypeScreen.Connections);
            Click(connections.Element("linkChip2").Button); yield return null; // unlink room B under room A
            Assert.That(presenter.State.AreLinked("space_01", "space_02"), Is.False);
            Click(connections.Element("linkChip2").Button); yield return null; // link again
            Assert.That(presenter.State.Connections.Single().DoorOrOpenBoundary, Is.True);
            Assert.That(presenter.State.Connections.Single().VisibleFromEachOther, Is.False);
            presenter.State.RegistrationIndex = 0;
            coordinator.NavigateTo(PrototypeScreen.Registration); coordinator.RefreshPresentation(); yield return null;
            var nameInput = presenter.Screens.Single(s => s.Screen == PrototypeScreen.Registration).Element("spaceInput").Input;
            nameInput.text = "SYNTHETIC TEST: renamed long living and dining room"; yield return null;
            coordinator.NavigateTo(PrototypeScreen.Groups); coordinator.RefreshPresentation(); yield return null;
            var groups = presenter.Screens.Single(s => s.Screen == PrototypeScreen.Groups);
            Assert.That(groups.Element("roundNode1").Text.text, Is.EqualTo(nameInput.text));
            Assert.That(groups.Element("roundMap").Target.GetComponent<MultiRoomV2SpaceMap>().LinkCount, Is.EqualTo(1));
            Assert.That(Count("multiroom.session.create"), Is.Zero);
        }

        private static bool Near(Color actual, string hex)
        {
            ColorUtility.TryParseHtmlString("#" + hex, out Color expected);
            return Mathf.Abs(actual.r - expected.r) < 0.01f && Mathf.Abs(actual.g - expected.g) < 0.01f &&
                   Mathf.Abs(actual.b - expected.b) < 0.01f;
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
