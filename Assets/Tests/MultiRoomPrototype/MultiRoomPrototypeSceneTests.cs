using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype.Tests
{
    public sealed class MultiRoomPrototypeSceneTests
    {
        private const string ScenePath = "Assets/Scenes/MultiRoomPrototype.unity";
        private Scene scene;

        [SetUp]
        public void OpenSerializedScene()
        {
            scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        }

        [TearDown]
        public void CloseSerializedScene()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        [Test]
        public void PortraitCanvasAndCameraAreSerializedCorrectly()
        {
            Canvas canvas = Find("Canvas").GetComponent<Canvas>();
            CanvasScaler scaler = canvas.GetComponent<CanvasScaler>();

            Assert.AreEqual(RenderMode.ScreenSpaceOverlay, canvas.renderMode);
            Assert.AreEqual(CanvasScaler.ScaleMode.ScaleWithScreenSize, scaler.uiScaleMode);
            Assert.AreEqual(new Vector2(1080f, 2160f), scaler.referenceResolution);
            Assert.AreEqual(CanvasScaler.ScreenMatchMode.MatchWidthOrHeight, scaler.screenMatchMode);
            Assert.AreEqual(0.5f, scaler.matchWidthOrHeight);
            AssertVector(Quaternion.identity.eulerAngles, canvas.transform.localRotation.eulerAngles, "Canvas rotation");

            Camera[] enabledCameras = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                .Where(camera => camera.enabled && camera.gameObject.activeInHierarchy)
                .ToArray();
            Assert.AreEqual(1, enabledCameras.Length);
            Assert.AreEqual("Main Camera", enabledCameras[0].name);
            Assert.IsTrue(enabledCameras[0].CompareTag("MainCamera"));
            Assert.AreEqual(CameraClearFlags.SolidColor, enabledCameras[0].clearFlags);
            Assert.AreEqual(0, enabledCameras[0].cullingMask);
            AssertColor(Hex("F7F8FC"), enabledCameras[0].backgroundColor);

            Image background = Find("Background").GetComponent<Image>();
            AssertColor(Hex("F7F8FC"), background.color);
            Assert.IsNull(background.sprite, "A flat full-screen background must not stretch Unity's UISprite texture.");
            Assert.AreEqual(1, canvas.GetComponentsInChildren<Canvas>(true).Length);
        }

        [Test]
        public void PrototypeHasNoRenderingEffectsOrBadViewportMask()
        {
            Canvas canvas = Find("Canvas").GetComponent<Canvas>();
            Assert.AreEqual(0, canvas.GetComponentsInChildren<Shadow>(true).Count(shadow => shadow.GetType() == typeof(Shadow)));
            Assert.AreEqual(0, canvas.GetComponentsInChildren<Outline>(true).Length);

            foreach (MultiRoomPrototypeScreenView view in canvas.GetComponentsInChildren<MultiRoomPrototypeScreenView>(true))
            {
                Assert.IsNotNull(view.ScrollRect, view.Screen.ToString());
                Assert.IsNotNull(view.ScrollRect.viewport, view.Screen.ToString());
                Assert.IsNotNull(view.ScrollRect.viewport.GetComponent<RectMask2D>(), view.Screen.ToString());
                Assert.IsNull(view.ScrollRect.viewport.GetComponent<Mask>(), view.Screen.ToString());
            }

            foreach (TMP_Text text in canvas.GetComponentsInChildren<TMP_Text>(true))
            {
                Assert.IsNotNull(text.fontSharedMaterial, HierarchyPath(text.transform));
                Assert.AreEqual("PrototypeTextClean", text.fontSharedMaterial.name, HierarchyPath(text.transform));
                Assert.IsFalse(text.fontSharedMaterial.IsKeywordEnabled("OUTLINE_ON"), HierarchyPath(text.transform));
                Assert.IsFalse(text.fontSharedMaterial.IsKeywordEnabled("UNDERLAY_ON"), HierarchyPath(text.transform));
                if (text.fontSharedMaterial.HasProperty("_OutlineWidth"))
                    Assert.AreEqual(0f, text.fontSharedMaterial.GetFloat("_OutlineWidth"), 0.0001f, HierarchyPath(text.transform));
            }
        }

        [Test]
        public void ShellAndEveryProtocolScreenExistBeforePlayMode()
        {
            GameObject prototype = scene.GetRootGameObjects().Single(root => root.name == "MultiRoomPrototype");
            GameObject canvas = Descendant(prototype, "Canvas");
            GameObject safeArea = Descendant(canvas, "SafeArea");
            GameObject header = Descendant(safeArea, "Header");
            GameObject screenHost = Descendant(safeArea, "ScreenHost");
            GameObject footer = Descendant(safeArea, "Footer");
            GameObject modal = Descendant(safeArea, "ModalLayer");

            Assert.AreSame(canvas.transform, safeArea.transform.parent);
            Assert.AreSame(safeArea.transform, header.transform.parent);
            Assert.AreSame(safeArea.transform, screenHost.transform.parent);
            Assert.AreSame(safeArea.transform, footer.transform.parent);
            Assert.AreSame(safeArea.transform, modal.transform.parent);
            Assert.IsNull(safeArea.GetComponent<VerticalLayoutGroup>());
            Assert.IsTrue(PrefabUtility.IsPartOfPrefabInstance(header));
            Assert.IsTrue(PrefabUtility.IsPartOfPrefabInstance(footer));

            MultiRoomPrototypeScreenView[] views = canvas.GetComponentsInChildren<MultiRoomPrototypeScreenView>(true);
            Assert.AreEqual(Enum.GetValues(typeof(PrototypeScreen)).Length, views.Length);
            CollectionAssert.AreEquivalent(
                Enum.GetValues(typeof(PrototypeScreen)).Cast<PrototypeScreen>(),
                views.Select(view => view.Screen));
            Assert.AreEqual(1, views.Count(view => view.gameObject.activeSelf));
            Assert.IsTrue(views.Single(view => view.Screen == PrototypeScreen.Welcome).gameObject.activeSelf);
        }

        [Test]
        public void WelcomeAndMethodContentAreSerialized()
        {
            MultiRoomPrototypeScreenView welcome = Find("WelcomeScreen").GetComponent<MultiRoomPrototypeScreenView>();
            MultiRoomPrototypeScreenView method = Find("MethodScreen").GetComponent<MultiRoomPrototypeScreenView>();

            Assert.AreEqual("Check multiple spaces,\none clear step at a time.", welcome.Element("title").Text.text);
            Assert.IsNotNull(Descendant(welcome.gameObject, "BrandingSection"));
            Assert.IsNotNull(Descendant(welcome.gameObject, "SpaceMapHero"));
            Assert.IsNotNull(Descendant(welcome.gameObject, "DisclosureCard"));
            Assert.IsNotNull(Descendant(welcome.gameObject, "StopSessionNote"));

            foreach (string id in new[] { "ar", "qr", "nfc" })
            {
                MultiRoomPrototypeElementReference option = method.Element(id);
                Assert.IsNotNull(option.Button, id);
                Assert.IsNotNull(option.Image, id + " border");
                Assert.IsNotNull(option.FillImage, id + " fill");
                Assert.IsNotNull(option.SelectedIndicator, id + " selected indicator");
                Assert.IsNotNull(option.SelectedCaption, id + " selected caption");
            }
            Assert.IsNotNull(Descendant(method.gameObject, "OneActionCallout"));
        }

        [TestCase(1080f, 2160f)]
        [TestCase(1080f, 2400f)]
        [TestCase(1080f, 1920f)]
        [TestCase(720f, 1600f)]
        [TestCase(720f, 1280f)]
        public void PortraitShellRegionsArePositiveAndDoNotOverlap(float width, float height)
        {
            RectTransform header = Find("Header").GetComponent<RectTransform>();
            RectTransform host = Find("ScreenHost").GetComponent<RectTransform>();
            RectTransform footer = Find("Footer").GetComponent<RectTransform>();

            float headerHeight = header.offsetMax.y - header.offsetMin.y;
            float footerHeight = footer.offsetMax.y - footer.offsetMin.y;
            float hostHeight = height + host.offsetMax.y - host.offsetMin.y;
            float headerBottom = height + header.offsetMin.y;
            float hostTop = height + host.offsetMax.y;
            float footerTop = footer.offsetMax.y;
            float hostBottom = host.offsetMin.y;

            Assert.Greater(width - 96f, 0f);
            Assert.Greater(hostHeight, 0f);
            Assert.Greater(footerHeight, 0f);
            Assert.Less(headerHeight, 160f);
            Assert.Less(footerHeight, 170f);
            if (header.gameObject.activeSelf)
            {
                Assert.Greater(headerHeight, 0f);
                Assert.LessOrEqual(hostTop, headerBottom, "ScreenHost overlaps Header");
            }
            else
            {
                Assert.AreEqual(0f, headerHeight, 0.001f,
                    "Welcome uses its serialized in-content BrandingSection and suppresses the setup header.");
            }
            Assert.GreaterOrEqual(hostBottom, footerTop, "ScreenHost overlaps Footer");

            LayoutElement primary = Descendant(footer.gameObject, "PrimaryButton").GetComponent<LayoutElement>();
            Assert.That(primary.preferredHeight, Is.InRange(80f, 110f));
        }

        [Test]
        public void EveryPrototypeRectTransformHasUnitTransform()
        {
            foreach (RectTransform rect in Find("Canvas").GetComponentsInChildren<RectTransform>(true))
            {
                // Screen Space canvases are driven by CanvasScaler; child authored transforms must remain unit scale.
                if (rect.GetComponent<Canvas>() != null)
                    continue;
                AssertVector(Vector3.one, rect.localScale, HierarchyPath(rect));
                Assert.Less(Mathf.Abs(Quaternion.Dot(Quaternion.identity, rect.localRotation) - 1f), 0.0001f,
                    HierarchyPath(rect) + " rotation");
                Assert.AreEqual(0f, rect.localPosition.z, 0.0001f, HierarchyPath(rect) + " z");
            }
        }

        [Test]
        public void SpaceCountDynamicRoiAndRegistrationControlsAreSerialized()
        {
            MultiRoomPrototypeController controller = Find("Canvas").GetComponent<MultiRoomPrototypeController>();
            MultiRoomPrototypeScreenView count = Find("SpaceCountScreen").GetComponent<MultiRoomPrototypeScreenView>();
            MultiRoomPrototypeScreenView registration = Find("RegistrationScreen").GetComponent<MultiRoomPrototypeScreenView>();
            MultiRoomPrototypeScreenView roi = Find("RoiSelectionScreen").GetComponent<MultiRoomPrototypeScreenView>();

            Assert.IsNotNull(count.Element("countInput").Input);
            Assert.AreEqual(TMP_InputField.ContentType.IntegerNumber, count.Element("countInput").Input.contentType);
            Assert.AreEqual(TouchScreenKeyboardType.NumberPad, count.Element("countInput").Input.keyboardType);
            Assert.IsNotNull(count.Element("minus").Button);
            Assert.IsNotNull(count.Element("plus").Button);
            for (int index = 1; index <= controller.MaxSpaceCount; index++)
                Assert.IsNotNull(count.Element($"spaceName{index}").Input, $"spaceName{index}");
            Assert.IsNotNull(count.Element($"spaceName{controller.MaxSpaceCount}").Target.GetComponent<MultiRoomV2TextField>());
            Assert.IsFalse(count.TryElement("preview", out _), "The generated-name preview was replaced by name fields.");

            Assert.IsNotNull(controller.DynamicSpaceRowPrefab);
            Assert.IsNotNull(roi.Element("spaceList").Target);
            foreach (string removedId in new[] { "bedroom", "office", "kitchen" })
                Assert.IsFalse(roi.TryElement(removedId, out _), removedId);

            Assert.IsNotNull(registration.Element("spaceInput").Input);
            Assert.IsFalse(registration.TryElement("regularRole", out _), "The pass-through role toggle was removed.");
            Assert.IsFalse(registration.TryElement("transitRole", out _));
            Assert.IsNotNull(registration.Element("tagTip").Button);
            Assert.IsFalse(registration.TryElement("register", out _));
            Assert.AreEqual(0, registration.GetComponentsInChildren<Button>(true)
                .Count(button => button.GetComponentInChildren<TMP_Text>(true)?.text.Contains("Register") == true));

            RectTransform mark = Descendant(registration.gameObject, "MethodIcon").GetComponent<RectTransform>();
            LayoutElement markLayout = mark.GetComponent<LayoutElement>();
            Assert.AreEqual(markLayout.preferredWidth, markLayout.preferredHeight, 0.001f);
            Assert.AreEqual(0f, markLayout.flexibleWidth);
            Assert.AreEqual(0f, markLayout.flexibleHeight);
            Assert.IsTrue(mark.GetComponent<Image>().preserveAspect);

            foreach (MultiRoomPrototypeScreenView view in controller.Screens)
            {
                Assert.IsFalse(view.ScrollRect.horizontal, view.Screen.ToString());
                Assert.IsTrue(view.ScrollRect.vertical, view.Screen.ToString());
            }
        }

        [Test]
        public void ResponsiveShellAndEveryScreenPolicyAreSerialized()
        {
            MultiRoomPrototypeController controller = Find("Canvas").GetComponent<MultiRoomPrototypeController>();
            Assert.IsNotNull(controller.ResponsiveLayout);
            Assert.AreSame(controller.SafeAreaRoot.gameObject, controller.ResponsiveLayout.gameObject);
            Assert.IsNotNull(controller.ResponsiveLayout.FooterLayout);
            Assert.IsNull(controller.SafeAreaRoot.GetComponent<VerticalLayoutGroup>());

            var expectedModes = new Dictionary<PrototypeScreen, MultiRoomScreenLayoutMode>
            {
                { PrototypeScreen.Welcome, MultiRoomScreenLayoutMode.Hero },
                { PrototypeScreen.Readiness, MultiRoomScreenLayoutMode.BalancedTask },
                { PrototypeScreen.Complete, MultiRoomScreenLayoutMode.Hero },
                { PrototypeScreen.Method, MultiRoomScreenLayoutMode.BalancedTask },
                { PrototypeScreen.Connection, MultiRoomScreenLayoutMode.BalancedTask },
                { PrototypeScreen.MapGuide, MultiRoomScreenLayoutMode.BalancedTask },
                { PrototypeScreen.SpaceCount, MultiRoomScreenLayoutMode.BalancedTask },
                { PrototypeScreen.Registration, MultiRoomScreenLayoutMode.BalancedTask },
                { PrototypeScreen.Baseline, MultiRoomScreenLayoutMode.Live },
                { PrototypeScreen.ActionReady, MultiRoomScreenLayoutMode.Live },
                { PrototypeScreen.ActionActive, MultiRoomScreenLayoutMode.Live },
                { PrototypeScreen.WrongTag, MultiRoomScreenLayoutMode.Live },
                { PrototypeScreen.Ambiguity, MultiRoomScreenLayoutMode.Live }
            };

            foreach (MultiRoomPrototypeScreenView view in controller.Screens)
            {
                Assert.IsNotNull(view.Content.GetComponent<ResponsiveWidthLimiter>(), view.Screen.ToString());
                Assert.IsNotNull(view.ViewportFill, view.Screen.ToString());
                Assert.AreEqual(view.LayoutMode, view.ViewportFill.Mode, view.Screen.ToString());
                Assert.IsFalse(view.ScrollRect.horizontal, view.Screen.ToString());
                Assert.AreEqual(expectedModes.TryGetValue(view.Screen, out MultiRoomScreenLayoutMode expected)
                    ? expected
                    : MultiRoomScreenLayoutMode.LongList, view.LayoutMode, view.Screen.ToString());

                if (view.LayoutMode == MultiRoomScreenLayoutMode.LongList ||
                    view.LayoutMode == MultiRoomScreenLayoutMode.BalancedTask)
                {
                    foreach (LayoutElement element in view.Content.Cast<Transform>()
                                 .Select(child => child.GetComponent<LayoutElement>())
                                 .Where(element => element != null))
                        Assert.LessOrEqual(element.flexibleHeight, 0f, HierarchyPath(element.transform));
                }
            }
        }

        [Test]
        public void LiveScreensUseTopHeroAndSupportRegions()
        {
            foreach (PrototypeScreen screen in new[]
                     {
                         PrototypeScreen.Baseline, PrototypeScreen.ActionReady, PrototypeScreen.ActionActive,
                         PrototypeScreen.WrongTag, PrototypeScreen.Ambiguity
                     })
            {
                MultiRoomPrototypeScreenView view = Find(screen + "Screen").GetComponent<MultiRoomPrototypeScreenView>();
                Transform top = Descendant(view.gameObject, "LiveTop").transform;
                Transform hero = Descendant(view.gameObject, "LiveHero").transform;
                Transform support = Descendant(view.gameObject, "LiveSupport").transform;
                Assert.Less(top.GetSiblingIndex(), hero.GetSiblingIndex(), screen.ToString());
                Assert.Less(hero.GetSiblingIndex(), support.GetSiblingIndex(), screen.ToString());
                Assert.IsNotNull(hero.GetComponent<MultiRoomAdaptiveRegion>(), screen.ToString());
            }

            foreach (PrototypeScreen screen in new[] { PrototypeScreen.Baseline, PrototypeScreen.ActionActive })
            {
                GameObject timer = Descendant(Find(screen + "Screen"), "TimerHero");
                Assert.IsTrue(timer.GetComponent<Image>().preserveAspect);
                ResponsivePreferredSize preferred = timer.GetComponent<ResponsivePreferredSize>();
                Assert.IsNotNull(preferred);
                Assert.AreEqual(MultiRoomResponsiveSizeKind.LiveTimer, preferred.Kind);
            }
        }

        [Test]
        public void FormsSerializeKeyboardAvoidanceAndLongNameCapacity()
        {
            foreach (PrototypeScreen screen in new[] { PrototypeScreen.SpaceCount, PrototypeScreen.Registration })
            {
                MultiRoomKeyboardAwareForm keyboard = Find(screen + "Screen").GetComponent<MultiRoomKeyboardAwareForm>();
                Assert.IsNotNull(keyboard, screen.ToString());
                Assert.IsNotNull(keyboard.ScrollRect, screen.ToString());
                Assert.IsNotEmpty(keyboard.Fields, screen.ToString());
            }

            MultiRoomPrototypeController controller = Find("Canvas").GetComponent<MultiRoomPrototypeController>();
            MultiRoomPrototypeSpaceRowView row = controller.DynamicSpaceRowPrefab;
            Assert.GreaterOrEqual(row.NameLabel.GetComponent<LayoutElement>().preferredHeight, 60f);
            Assert.IsTrue(row.NameLabel.enableWordWrapping);
            Assert.AreEqual(TextOverflowModes.Overflow, row.NameLabel.overflowMode);
            LayoutElement rowLayout = row.GetComponent<LayoutElement>();
            Assert.GreaterOrEqual(rowLayout.preferredHeight, 132f);
            Assert.Less(row.StateLabel.GetComponent<LayoutElement>().preferredWidth, 220f);
        }

        private GameObject Find(string name)
        {
            GameObject result = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                .Select(transform => transform.gameObject)
                .FirstOrDefault(gameObject => gameObject.name == name);
            Assert.IsNotNull(result, name);
            return result;
        }

        private static GameObject Descendant(GameObject root, string name)
        {
            GameObject result = root.GetComponentsInChildren<Transform>(true)
                .Select(transform => transform.gameObject)
                .FirstOrDefault(gameObject => gameObject.name == name);
            Assert.IsNotNull(result, $"{name} under {root.name}");
            return result;
        }

        private static string HierarchyPath(Transform transform)
        {
            var names = new Stack<string>();
            while (transform != null)
            {
                names.Push(transform.name);
                transform = transform.parent;
            }
            return string.Join("/", names);
        }

        private static void AssertVector(Vector3 expected, Vector3 actual, string context)
        {
            Assert.AreEqual(expected.x, actual.x, 0.0001f, context);
            Assert.AreEqual(expected.y, actual.y, 0.0001f, context);
            Assert.AreEqual(expected.z, actual.z, 0.0001f, context);
        }

        private static void AssertColor(Color expected, Color actual)
        {
            Assert.AreEqual(expected.r, actual.r, 0.001f);
            Assert.AreEqual(expected.g, actual.g, 0.001f);
            Assert.AreEqual(expected.b, actual.b, 0.001f);
            Assert.AreEqual(expected.a, actual.a, 0.001f);
        }

        private static Color Hex(string value)
        {
            Assert.IsTrue(ColorUtility.TryParseHtmlString("#" + value, out Color color));
            return color;
        }
    }
}
