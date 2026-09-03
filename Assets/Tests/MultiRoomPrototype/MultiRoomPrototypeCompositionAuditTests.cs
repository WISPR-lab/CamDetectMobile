using System;
using System.Linq;
using System.Reflection;
using CamDetect.MultiRoomPrototype.Editor;
using NUnit.Framework;
using TMPro;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype.Tests
{
    public sealed class MultiRoomPrototypeCompositionAuditTests
    {
        private Scene scene;
        private MultiRoomPrototypeController controller;

        [SetUp]
        public void OpenScene()
        {
            scene = EditorSceneManager.OpenScene(
                MultiRoomPrototypeSceneBuilder.ScenePath,
                OpenSceneMode.Single);
            controller = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<MultiRoomPrototypeController>(true))
                .Single();
            InvokeController("Awake");
            controller.State.Method = PrototypeActionMethod.NfcTag;
            controller.State.ConfigureSpaces(MultiRoomPrototypeState.DefaultSpaceCount);
            controller.State.ResetRegistration();
        }

        [TearDown]
        public void CloseScene()
        {
            if (controller != null && controller.ResponsiveLayout != null)
                controller.ResponsiveLayout.ClearCaptureViewport();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        [TestCase(PrototypeScreen.Welcome, 1080, 2160, 0.78f, 0.14f)]
        [TestCase(PrototypeScreen.Welcome, 1080, 2400, 0.78f, 0.14f)]
        [TestCase(PrototypeScreen.Method, 1080, 2160, 0.74f, 0.14f)]
        [TestCase(PrototypeScreen.Method, 1080, 2400, 0.74f, 0.14f)]
        [TestCase(PrototypeScreen.SpaceCount, 1080, 2160, 0.70f, 0.15f)]
        [TestCase(PrototypeScreen.SpaceCount, 1080, 2400, 0.70f, 0.15f)]
        [TestCase(PrototypeScreen.Registration, 1080, 2160, 0.74f, 0.14f)]
        [TestCase(PrototypeScreen.Registration, 1080, 2400, 0.74f, 0.14f)]
        public void TargetScreenMeetsCompositionContract(
            PrototypeScreen screen,
            int width,
            int height,
            float requiredSpanRatio,
            float maximumGapRatio)
        {
            Canvas canvas = controller.GetComponent<Canvas>();
            Camera camera = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                .Single(candidate => candidate.name == "Main Camera");
            MultiRoomPrototypeScreenView view = controller.Screens.Single(candidate => candidate.Screen == screen);

            RenderMode originalMode = canvas.renderMode;
            Camera originalWorldCamera = canvas.worldCamera;
            RenderTexture originalTarget = camera.targetTexture;
            float originalPlaneDistance = canvas.planeDistance;
            var target = new RenderTexture(width, height, 0);
            try
            {
                target.Create();
                camera.targetTexture = target;
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = camera;
                canvas.planeDistance = 1f;

                controller.State.Screen = screen;
                InvokeController("BindCurrentScreen");
                controller.ResponsiveLayout.ApplyCaptureViewport(
                    width, height, new Rect(0f, 0f, width, height));
                MultiRoomCompositionSnapshot snapshot =
                    MultiRoomPrototypeCompositionAudit.Capture(controller, true);
                string context = $"{screen} at {width}x{height}\n{snapshot.FormatReport()}";

                Assert.AreEqual(screen, snapshot.Screen, context);
                Assert.Greater(snapshot.BodyViewportHeight, 0f, context);
                Assert.AreEqual(requiredSpanRatio, snapshot.RequiredSemanticSpanRatio, 0.0001f, context);
                Assert.AreEqual(maximumGapRatio, snapshot.MaximumSemanticGapRatio, 0.0001f, context);
                Assert.IsTrue(snapshot.MeetsSemanticSpanTarget, context);
                Assert.IsTrue(snapshot.MeetsSemanticGapTarget, context);
                Assert.IsNotNull(snapshot.PrimaryAdaptiveRegion, context);
                Assert.IsFalse(view.ScrollRect.horizontal, context);
                Assert.LessOrEqual(snapshot.FinalContentHeight, snapshot.BodyViewportHeight + 0.5f, context);

                AssertAdaptiveRegionsStayWithinBounds(snapshot, context);
                AssertTextFieldsDoNotExpand(view, context);
                AssertShellDoesNotOverlap(controller.ResponsiveLayout.Geometry, context);
                AssertSemanticSectionsStayInsideContent(view, snapshot, context);

                if (screen == PrototypeScreen.Welcome)
                    Assert.IsTrue(snapshot.MeetsWelcomeBrandingToIntroGapTarget, context);
                if (height == 2400)
                {
                    Assert.Greater(
                        snapshot.PrimaryAdaptiveRegion.FinalHeight,
                        snapshot.PrimaryAdaptiveRegion.PreferredHeight + 0.5f,
                        "The primary semantic region did not receive additional tall-phone height.\n" + context);
                }
            }
            finally
            {
                controller.ResponsiveLayout.ClearCaptureViewport();
                canvas.renderMode = originalMode;
                canvas.worldCamera = originalWorldCamera;
                canvas.planeDistance = originalPlaneDistance;
                camera.targetTexture = originalTarget;
                target.Release();
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        [TestCase(PrototypeScreen.Welcome, 0)]
        [TestCase(PrototypeScreen.Method, 3)]
        [TestCase(PrototypeScreen.SpaceCount, 3)]
        [TestCase(PrototypeScreen.Registration, 3)]
        public void CompactRequiredControlsRemainReachable(
            PrototypeScreen screen,
            int minimumBodySelectables)
        {
            const int width = 720;
            const int height = 1280;
            Canvas canvas = controller.GetComponent<Canvas>();
            Camera camera = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                .Single(candidate => candidate.name == "Main Camera");
            MultiRoomPrototypeScreenView view = controller.Screens.Single(candidate => candidate.Screen == screen);

            RenderMode originalMode = canvas.renderMode;
            Camera originalWorldCamera = canvas.worldCamera;
            RenderTexture originalTarget = camera.targetTexture;
            float originalPlaneDistance = canvas.planeDistance;
            var target = new RenderTexture(width, height, 0);
            try
            {
                target.Create();
                camera.targetTexture = target;
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = camera;
                canvas.planeDistance = 1f;

                controller.State.Screen = screen;
                InvokeController("BindCurrentScreen");
                controller.ResponsiveLayout.ApplyCaptureViewport(
                    width, height, new Rect(0f, 0f, width, height));
                Canvas.ForceUpdateCanvases();
                LayoutRebuilder.ForceRebuildLayoutImmediate(controller.SafeAreaRoot);
                LayoutRebuilder.ForceRebuildLayoutImmediate(view.Content);
                Canvas.ForceUpdateCanvases();

                string context = $"{screen} at compact {width}x{height}";
                Assert.IsTrue(view.ScrollRect.vertical, context);
                Assert.IsFalse(view.ScrollRect.horizontal, context);
                Assert.GreaterOrEqual(
                    view.Content.rect.height + 0.5f,
                    view.ScrollRect.viewport.rect.height,
                    context);

                Selectable[] bodyControls = view.GetComponentsInChildren<Selectable>(true)
                    .Where(control => control.gameObject.activeInHierarchy)
                    .ToArray();
                Assert.GreaterOrEqual(bodyControls.Length, minimumBodySelectables, context);
                foreach (Selectable control in bodyControls)
                    AssertRectStaysInsideContent(view.Content, control.transform as RectTransform, context);

                MultiRoomCompositionSnapshot snapshot =
                    MultiRoomPrototypeCompositionAudit.Capture(controller, false);
                AssertSemanticSectionsStayInsideContent(view, snapshot, context);
                AssertShellDoesNotOverlap(controller.ResponsiveLayout.Geometry, context);
                Assert.GreaterOrEqual(
                    (controller.Footer.PrimaryButton.transform as RectTransform).rect.height,
                    88f,
                    "Persistent primary footer action is below the compact touch target. " + context);

                AssertCompactScreenTouchTargets(view, screen, context);

                // A content frame taller than its viewport must have positive travel;
                // otherwise every required control is already visible without scrolling.
                float travel = view.Content.rect.height - view.ScrollRect.viewport.rect.height;
                Assert.GreaterOrEqual(travel, -0.5f, context);
                view.ScrollRect.verticalNormalizedPosition = travel > 0.5f ? 0f : 1f;
                Canvas.ForceUpdateCanvases();
            }
            finally
            {
                controller.ResponsiveLayout.ClearCaptureViewport();
                canvas.renderMode = originalMode;
                canvas.worldCamera = originalWorldCamera;
                canvas.planeDistance = originalPlaneDistance;
                camera.targetTexture = originalTarget;
                target.Release();
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        private static void AssertAdaptiveRegionsStayWithinBounds(
            MultiRoomCompositionSnapshot snapshot,
            string context)
        {
            foreach (MultiRoomCompositionRegionMeasurement region in snapshot.Regions
                         .Where(region => region.IsVisible && region.IsAdaptive))
            {
                Assert.GreaterOrEqual(region.FinalHeight, region.MinimumHeight - 0.5f,
                    region.Path + " is below its minimum.\n" + context);
                Assert.LessOrEqual(region.FinalHeight, region.MaximumHeight + 0.5f,
                    region.Path + " exceeds its maximum.\n" + context);
                if (!region.CountedAsSemanticContent)
                {
                    Assert.LessOrEqual(region.FinalHeight, 220.5f,
                        region.Path + " is a blank adaptive spacer larger than 220 units.\n" + context);
                }
            }
        }

        private static void AssertTextFieldsDoNotExpand(
            MultiRoomPrototypeScreenView view,
            string context)
        {
            foreach (TMP_InputField input in view.GetComponentsInChildren<TMP_InputField>(true))
            {
                LayoutElement layout = input.GetComponent<LayoutElement>();
                if (layout != null)
                    Assert.LessOrEqual(layout.flexibleHeight, 0f, input.name + " has arbitrary flexible height.\n" + context);
            }
        }

        private static void AssertShellDoesNotOverlap(
            MultiRoomShellGeometry geometry,
            string context)
        {
            Assert.LessOrEqual(geometry.Footer.yMax, geometry.ScreenHost.yMin + 0.01f, context);
            Assert.LessOrEqual(geometry.ScreenHost.yMax, geometry.Header.yMin + 0.01f, context);
            Assert.GreaterOrEqual(geometry.Footer.yMin, -0.01f, context);
            Assert.LessOrEqual(geometry.Footer.yMax, geometry.SafeReferenceSize.y + 0.01f, context);
        }

        private static void AssertSemanticSectionsStayInsideContent(
            MultiRoomPrototypeScreenView view,
            MultiRoomCompositionSnapshot snapshot,
            string context)
        {
            Rect content = view.Content.rect;
            foreach (MultiRoomCompositionRegionMeasurement region in snapshot.Regions
                         .Where(region => region.IsVisible && region.CountedAsSemanticContent))
            {
                Assert.LessOrEqual(region.Top, content.yMax + 0.5f,
                    region.Path + " extends above its content viewport.\n" + context);
                Assert.GreaterOrEqual(region.Bottom, content.yMin - 0.5f,
                    region.Path + " extends below its content viewport.\n" + context);
            }
        }

        private static void AssertRectStaysInsideContent(
            RectTransform content,
            RectTransform target,
            string context)
        {
            Assert.IsNotNull(target, context);
            Bounds bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(content, target);
            Rect rect = content.rect;
            Assert.GreaterOrEqual(bounds.min.x, rect.xMin - 0.5f, target.name + " is left-clipped. " + context);
            Assert.LessOrEqual(bounds.max.x, rect.xMax + 0.5f, target.name + " is right-clipped. " + context);
            Assert.GreaterOrEqual(bounds.min.y, rect.yMin - 0.5f, target.name + " is below content. " + context);
            Assert.LessOrEqual(bounds.max.y, rect.yMax + 0.5f, target.name + " is above content. " + context);
        }

        private static void AssertCompactScreenTouchTargets(
            MultiRoomPrototypeScreenView view,
            PrototypeScreen screen,
            string context)
        {
            string[] ids;
            float minimumHeight;
            switch (screen)
            {
                case PrototypeScreen.Method:
                    ids = new[] { "ar", "qr", "nfc" };
                    minimumHeight = 150f;
                    break;
                case PrototypeScreen.SpaceCount:
                    ids = new[] { "minus", "plus" };
                    minimumHeight = 88f;
                    break;
                case PrototypeScreen.Registration:
                    ids = new[] { "regularRole", "transitRole" };
                    minimumHeight = 80f;
                    break;
                default:
                    return;
            }

            foreach (string id in ids)
            {
                Assert.IsTrue(view.TryElement(id, out MultiRoomPrototypeElementReference element), id + ". " + context);
                Assert.IsNotNull(element.Button, id + ". " + context);
                RectTransform rect = element.Button.transform as RectTransform;
                Assert.GreaterOrEqual(rect.rect.height, minimumHeight, id + ". " + context);
                if (screen == PrototypeScreen.SpaceCount)
                    Assert.GreaterOrEqual(rect.rect.width, 88f, id + ". " + context);
            }
        }

        private void InvokeController(string methodName)
        {
            MethodInfo method = typeof(MultiRoomPrototypeController).GetMethod(
                methodName, BindingFlags.Instance | BindingFlags.NonPublic);
            if (method == null)
                throw new MissingMethodException(nameof(MultiRoomPrototypeController), methodName);
            method.Invoke(controller, null);
        }
    }
}
