using System.Collections.Generic;
using NUnit.Framework;
using TMPro;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype.Tests
{
    public sealed class MultiRoomResponsiveLayoutTests
    {
        private const string ScenePath = "Assets/Scenes/MultiRoomPrototype.unity";
        private Scene scene;

        [SetUp]
        public void OpenScene()
        {
            scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        }

        [TearDown]
        public void CloseScene()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        [TestCase(720f, 1280f, MultiRoomLayoutProfile.CompactPhone)]
        [TestCase(1080f, 1920f, MultiRoomLayoutProfile.StandardPhone)]
        [TestCase(1080f, 2160f, MultiRoomLayoutProfile.StandardPhone)]
        [TestCase(1080f, 2340f, MultiRoomLayoutProfile.TallPhone)]
        [TestCase(1080f, 2400f, MultiRoomLayoutProfile.TallPhone)]
        [TestCase(1440f, 3200f, MultiRoomLayoutProfile.TallPhone)]
        [TestCase(1200f, 1920f, MultiRoomLayoutProfile.TabletOrFoldable)]
        [TestCase(1600f, 2560f, MultiRoomLayoutProfile.TabletOrFoldable)]
        [TestCase(1768f, 2208f, MultiRoomLayoutProfile.TabletOrFoldable)]
        public void SafeAreaProfileUsesWidthAndAspect(
            float width,
            float height,
            MultiRoomLayoutProfile expected)
        {
            Assert.AreEqual(expected,
                MultiRoomResponsiveLayoutMath.Classify(new Vector2(width, height)));
        }

        [Test]
        public void ShellGeometryStaysInsideSafeAreaAcrossAcceptanceRange()
        {
            foreach (Vector2 display in AcceptanceDisplays())
            {
                foreach (Rect safeArea in SafeAreas(display))
                {
                    MultiRoomLayoutProfile profile = MultiRoomResponsiveLayoutMath.Classify(safeArea.size);
                    MultiRoomResponsiveMetrics metrics = MultiRoomResponsiveMetrics.For(profile);
                    foreach (float footerHeight in new[] { metrics.FooterHeight, metrics.StackedFooterHeight })
                    {
                        MultiRoomShellGeometry geometry = MultiRoomResponsiveLayoutMath.Calculate(
                            display, safeArea, metrics, footerHeight);
                        Assert.Greater(geometry.Header.height, 0f, Context(display, safeArea));
                        Assert.Greater(geometry.ScreenHost.height, 0f, Context(display, safeArea));
                        Assert.Greater(geometry.Footer.height, 0f, Context(display, safeArea));
                        Assert.LessOrEqual(geometry.Footer.yMax, geometry.ScreenHost.yMin, Context(display, safeArea));
                        Assert.LessOrEqual(geometry.ScreenHost.yMax, geometry.Header.yMin, Context(display, safeArea));
                        Assert.GreaterOrEqual(geometry.Footer.yMin, 0f, Context(display, safeArea));
                        Assert.LessOrEqual(geometry.Header.yMax, geometry.SafeReferenceSize.y, Context(display, safeArea));
                        Assert.LessOrEqual(geometry.ContentWidth, metrics.MaximumBodyWidth, Context(display, safeArea));
                    }
                }
            }
        }

        [Test]
        public void WidthRuleUsesPhoneMarginsAndCapsTabletColumn()
        {
            AssertWidthRule(new Vector2(1080f, 2400f));
            AssertWidthRule(new Vector2(720f, 1280f));

            Vector2 tablet = new Vector2(1600f, 2560f);
            MultiRoomResponsiveMetrics metrics = MultiRoomResponsiveMetrics.For(MultiRoomLayoutProfile.TabletOrFoldable);
            MultiRoomShellGeometry geometry = MultiRoomResponsiveLayoutMath.Calculate(
                tablet, new Rect(Vector2.zero, tablet), metrics, metrics.FooterHeight);
            Assert.AreEqual(960f, geometry.ContentWidth, 0.01f);
            Assert.Greater(geometry.SafeReferenceSize.x, geometry.ContentWidth);
        }

        [Test]
        public void ViewportFillAndAdaptiveRegionsRespondToCompactAndTallProfiles()
        {
            MultiRoomPrototypeController controller = Find<MultiRoomPrototypeController>();
            MultiRoomResponsiveLayout responsive = controller.ResponsiveLayout;
            Assert.IsNotNull(responsive);

            responsive.ApplyCaptureViewport(720, 1280, new Rect(0f, 0f, 720f, 1280f));
            foreach (MultiRoomPrototypeScreenView view in controller.Screens)
                Assert.AreEqual(responsive.Geometry.ScreenHost.height, view.ViewportFill.AppliedMinimumHeight, 0.01f);
            foreach (MultiRoomAdaptiveRegion region in FindAll<MultiRoomAdaptiveRegion>())
                Assert.AreEqual(0f, region.Layout.flexibleHeight, region.name);

            responsive.ApplyCaptureViewport(1080, 2400, new Rect(0f, 0f, 1080f, 2400f));
            foreach (MultiRoomAdaptiveRegion region in FindAll<MultiRoomAdaptiveRegion>())
                Assert.Greater(region.Layout.flexibleHeight, 0f, region.name);
        }

        [Test]
        public void FooterUsesFullWidthPrimaryAndStacksOnlyWhenLabelsNeedIt()
        {
            ResponsiveFooterLayout footer = Find<ResponsiveFooterLayout>();
            MultiRoomPrototypeFooterView view = footer.GetComponent<MultiRoomPrototypeFooterView>();
            MultiRoomResponsiveMetrics standard = MultiRoomResponsiveMetrics.For(MultiRoomLayoutProfile.StandardPhone);

            view.SecondaryButton.gameObject.SetActive(false);
            footer.Apply(MultiRoomLayoutProfile.StandardPhone, standard, 960f);
            Assert.IsFalse(footer.IsStacked);
            Assert.AreEqual(1f, view.PrimaryButton.GetComponent<LayoutElement>().flexibleWidth);

            view.SecondaryButton.gameObject.SetActive(true);
            view.SecondaryLabel.text = "Back";
            view.PrimaryLabel.text = "Continue";
            view.SecondaryLabel.ForceMeshUpdate();
            view.PrimaryLabel.ForceMeshUpdate();
            footer.Apply(MultiRoomLayoutProfile.StandardPhone, standard, 960f);
            Assert.IsFalse(footer.IsStacked);

            view.SecondaryLabel.text = "Report a configuration mistake and restart this entire step";
            view.PrimaryLabel.text = "Continue to the participant questionnaire and final study handoff";
            view.SecondaryLabel.ForceMeshUpdate();
            view.PrimaryLabel.ForceMeshUpdate();
            MultiRoomResponsiveMetrics compact = MultiRoomResponsiveMetrics.For(MultiRoomLayoutProfile.CompactPhone);
            float height = footer.Apply(MultiRoomLayoutProfile.CompactPhone, compact, 700f);
            Assert.IsTrue(footer.IsStacked);
            Assert.AreEqual(compact.StackedFooterHeight, height);
            Assert.IsTrue(footer.enabled);
        }

        [Test]
        public void ResponsiveVisualsStayWithinDeclaredBounds()
        {
            MultiRoomPrototypeController controller = Find<MultiRoomPrototypeController>();
            foreach (MultiRoomLayoutProfile profile in (MultiRoomLayoutProfile[])System.Enum.GetValues(typeof(MultiRoomLayoutProfile)))
            {
                MultiRoomResponsiveMetrics metrics = MultiRoomResponsiveMetrics.For(profile);
                Assert.That(metrics.WelcomeMapHeight, Is.InRange(300f, 560f), profile.ToString());
                Assert.That(metrics.LiveTimerSize, Is.InRange(220f, 360f), profile.ToString());
                Assert.That(metrics.PrimaryButtonHeight, Is.InRange(88f, 96f), profile.ToString());
                Assert.That(metrics.TypographyScale, Is.InRange(0.9f, 1.06f), profile.ToString());
            }

            RectTransform registrationMark = FindNamed("MethodIcon").GetComponent<RectTransform>();
            LayoutElement markLayout = registrationMark.GetComponent<LayoutElement>();
            Assert.AreEqual(markLayout.preferredWidth, markLayout.preferredHeight, 0.001f);
            Assert.IsTrue(registrationMark.GetComponent<Image>().preserveAspect);
            Assert.IsNotNull(controller);
        }

        [Test]
        public void KeyboardAvoidanceTemporarilyInsetsAndThenRestoresTheFormViewport()
        {
            MultiRoomPrototypeController controller = Find<MultiRoomPrototypeController>();
            controller.ResponsiveLayout.ApplyCaptureViewport(720, 1280, new Rect(0f, 0f, 720f, 1280f));

            MultiRoomPrototypeScreenView registration = null;
            foreach (MultiRoomPrototypeScreenView view in controller.Screens)
            {
                if (view.Screen == PrototypeScreen.Registration)
                {
                    registration = view;
                    break;
                }
            }

            Assert.IsNotNull(registration);
            MultiRoomKeyboardAwareForm keyboard = registration.GetComponent<MultiRoomKeyboardAwareForm>();
            RectTransform viewport = keyboard.ScrollRect.viewport;
            Vector2 originalOffset = viewport.offsetMin;

            keyboard.EnsureFieldVisibleForTest(keyboard.Fields[0], 720f);
            Assert.Greater(viewport.offsetMin.y, originalOffset.y);

            keyboard.RestoreForTest();
            Assert.AreEqual(originalOffset, viewport.offsetMin);
        }

        [TestCase(1080, 2160)]
        [TestCase(1080, 2400)]
        public void BaselineLiveHeroOccupiesTheCentralViewportBand(int width, int height)
        {
            MultiRoomPrototypeController controller = Find<MultiRoomPrototypeController>();
            Canvas canvas = controller.GetComponent<Canvas>();
            Camera camera = Find<Camera>();
            MultiRoomPrototypeScreenView baseline = null;
            foreach (MultiRoomPrototypeScreenView view in controller.Screens)
            {
                view.gameObject.SetActive(view.Screen == PrototypeScreen.Baseline);
                if (view.Screen == PrototypeScreen.Baseline)
                    baseline = view;
            }

            Assert.IsNotNull(baseline);
            RenderMode originalMode = canvas.renderMode;
            Camera originalCamera = canvas.worldCamera;
            RenderTexture originalTarget = camera.targetTexture;
            var target = new RenderTexture(width, height, 0);
            try
            {
                target.Create();
                camera.targetTexture = target;
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = camera;
                controller.ResponsiveLayout.ApplyCaptureViewport(width, height, new Rect(0f, 0f, width, height));
                Canvas.ForceUpdateCanvases();
                LayoutRebuilder.ForceRebuildLayoutImmediate(controller.SafeAreaRoot);
                LayoutRebuilder.ForceRebuildLayoutImmediate(baseline.Content);
                Canvas.ForceUpdateCanvases();

                // Redesign v2 (mockup 13): the wait is top-stacked. The timer ring sits in the upper part of
                // the screen and the empty LiveHero region is the flexible gap above the stop button.
                RectTransform ring = null;
                foreach (Transform child in baseline.GetComponentsInChildren<Transform>(true))
                {
                    if (child.name == "TimerRow")
                    {
                        ring = child as RectTransform;
                        break;
                    }
                }

                Assert.IsNotNull(ring);
                Bounds bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(baseline.ScrollRect.viewport, ring);
                Rect viewport = baseline.ScrollRect.viewport.rect;
                float normalizedCenter = Mathf.InverseLerp(viewport.yMin, viewport.yMax, bounds.center.y);
                Assert.That(normalizedCenter, Is.InRange(0.45f, 0.92f), "Timer ring sits in the upper part of the wait screen.");
            }
            finally
            {
                controller.ResponsiveLayout.ClearCaptureViewport();
                canvas.renderMode = originalMode;
                canvas.worldCamera = originalCamera;
                camera.targetTexture = originalTarget;
                target.Release();
                Object.DestroyImmediate(target);
            }
        }

        private void AssertWidthRule(Vector2 display)
        {
            Rect safe = new Rect(Vector2.zero, display);
            MultiRoomLayoutProfile profile = MultiRoomResponsiveLayoutMath.Classify(display);
            MultiRoomResponsiveMetrics metrics = MultiRoomResponsiveMetrics.For(profile);
            MultiRoomShellGeometry geometry = MultiRoomResponsiveLayoutMath.Calculate(display, safe, metrics, metrics.FooterHeight);
            float expected = Mathf.Min(metrics.MaximumBodyWidth,
                geometry.SafeReferenceSize.x - metrics.HorizontalPageMargin * 2f);
            Assert.AreEqual(expected, geometry.ContentWidth, 0.01f);
        }

        private static IEnumerable<Vector2> AcceptanceDisplays()
        {
            yield return new Vector2(720f, 1280f);
            yield return new Vector2(720f, 1600f);
            yield return new Vector2(1080f, 1920f);
            yield return new Vector2(1080f, 2160f);
            yield return new Vector2(1080f, 2340f);
            yield return new Vector2(1080f, 2400f);
            yield return new Vector2(1440f, 3200f);
            yield return new Vector2(1200f, 1920f);
            yield return new Vector2(1600f, 2560f);
            yield return new Vector2(1768f, 2208f);
        }

        private static IEnumerable<Rect> SafeAreas(Vector2 display)
        {
            yield return new Rect(0f, 0f, display.x, display.y);
            yield return new Rect(0f, 0f, display.x, display.y - 72f); // center-notch / top inset
            yield return new Rect(0f, 0f, display.x, display.y - 140f); // tall top inset
            yield return new Rect(0f, 84f, display.x, display.y - 84f); // bottom gesture inset
            yield return new Rect(0f, 64f, display.x, display.y - 176f); // top and bottom insets
        }

        private T Find<T>() where T : Component
        {
            T result = null;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                result = root.GetComponentInChildren<T>(true);
                if (result != null)
                    break;
            }
            Assert.IsNotNull(result, typeof(T).Name);
            return result;
        }

        private T[] FindAll<T>() where T : Component
        {
            var results = new List<T>();
            foreach (GameObject root in scene.GetRootGameObjects())
                results.AddRange(root.GetComponentsInChildren<T>(true));
            return results.ToArray();
        }

        private GameObject FindNamed(string name)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (Transform transform in root.GetComponentsInChildren<Transform>(true))
                {
                    if (transform.name == name)
                        return transform.gameObject;
                }
            }
            Assert.Fail(name);
            return null;
        }

        private static string Context(Vector2 display, Rect safeArea)
        {
            return $"display={display} safe={safeArea}";
        }
    }
}
