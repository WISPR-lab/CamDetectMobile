using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype.Editor
{
    /// <summary>Manual, Editor-only structural validation for the serialized Version A prototype.</summary>
    public static class MultiRoomPrototypeValidator
    {
        [MenuItem("CamDetect/Multi-Room/Validate Version A Prototype")]
        public static void Validate()
        {
            IReadOnlyList<string> errors = ValidateScene();
            if (errors.Count == 0)
            {
                Debug.Log("[Multi-room validation] PASS - serialized references and portrait shell are valid.");
                return;
            }

            foreach (string error in errors)
                Debug.LogError("[Multi-room validation] " + error);
            Debug.LogError($"[Multi-room validation] FAILED with {errors.Count} error(s).");
        }

        public static void ValidateFromCommandLine()
        {
            IReadOnlyList<string> errors = ValidateScene();
            if (errors.Count > 0)
                throw new InvalidOperationException(string.Join("\n", errors));
            Debug.Log("[Multi-room validation] PASS - serialized references and portrait shell are valid.");
        }

        public static IReadOnlyList<string> ValidateScene()
        {
            Scene scene = EditorSceneManager.OpenScene(MultiRoomPrototypeSceneBuilder.ScenePath, OpenSceneMode.Single);
            var errors = new List<string>();
            GameObject[] roots = scene.GetRootGameObjects();
            MultiRoomPrototypeController controller = FindInScene<MultiRoomPrototypeController>(roots);
            Canvas canvas = FindInScene<Canvas>(roots);

            if (controller == null)
            {
                AddMissing(errors, "Shell", "controller", nameof(MultiRoomPrototypeController), "MultiRoomPrototype/Canvas");
                return errors;
            }
            if (canvas == null)
            {
                AddMissing(errors, "Shell", "canvas", nameof(Canvas), "MultiRoomPrototype/Canvas");
                return errors;
            }

            CanvasScaler scaler = canvas.GetComponent<CanvasScaler>();
            if (scaler == null)
                AddMissing(errors, "Shell", "canvasScaler", nameof(CanvasScaler), PathOf(canvas.transform));
            else if (scaler.referenceResolution != new Vector2(1080f, 2160f))
                errors.Add($"Screen=Shell MissingElementID=canvasScaler ExpectedComponent={nameof(CanvasScaler)} " +
                           $"ObjectPath={PathOf(canvas.transform)} Error=ReferenceResolutionWas{scaler.referenceResolution}");

            if (canvas.renderMode != RenderMode.ScreenSpaceOverlay)
                errors.Add($"Screen=Shell MissingElementID=canvas ExpectedComponent={nameof(Canvas)} " +
                           $"ObjectPath={PathOf(canvas.transform)} Error=RenderModeWas{canvas.renderMode}");

            Require(errors, controller.SafeAreaRoot, "Shell", "safeAreaRoot", nameof(RectTransform),
                "MultiRoomPrototype/Canvas/SafeArea");
            Require(errors, controller.Header, "Shell", "header", nameof(MultiRoomPrototypeHeaderView),
                "MultiRoomPrototype/Canvas/SafeArea/Header");
            Require(errors, controller.ScreenHost, "Shell", "screenHost", nameof(RectTransform),
                "MultiRoomPrototype/Canvas/SafeArea/ScreenHost");
            Require(errors, controller.Footer, "Shell", "footer", nameof(MultiRoomPrototypeFooterView),
                "MultiRoomPrototype/Canvas/SafeArea/Footer");
            Require(errors, controller.ModalLayer, "Shell", "modalLayer", nameof(GameObject),
                "MultiRoomPrototype/Canvas/SafeArea/ModalLayer");
            Require(errors, controller.ResponsiveLayout, "Shell", "responsiveLayout", nameof(MultiRoomResponsiveLayout),
                "MultiRoomPrototype/Canvas/SafeArea");
            Require(errors, controller.DynamicSpaceRowPrefab, "Shell", "dynamicSpaceRowPrefab",
                nameof(MultiRoomPrototypeSpaceRowView),
                "Assets/UI/MultiRoomPrototype/Prefabs/DynamicSpaceRow.prefab");

            ValidateHeader(errors, controller.Header);
            ValidateFooter(errors, controller.Footer);
            ValidateModal(errors, controller);
            ValidateScreens(errors, controller);

            Canvas[] canvases = canvas.GetComponentsInChildren<Canvas>(true);
            Camera[] cameras = roots.SelectMany(root => root.GetComponentsInChildren<Camera>(true)).ToArray();
            Camera[] enabledCameras = cameras.Where(camera => camera.enabled && camera.gameObject.activeInHierarchy).ToArray();
            int shadowCount = canvas.GetComponentsInChildren<Shadow>(true).Count(shadow => shadow.GetType() == typeof(Shadow));
            int outlineCount = canvas.GetComponentsInChildren<Outline>(true).Length;
            int nestedCanvasCount = Math.Max(0, canvases.Length - 1);
            RectTransform[] badTransforms = canvas.GetComponentsInChildren<RectTransform>(true)
                .Where(rect => rect != canvas.transform &&
                               (!Approximately(rect.localScale, Vector3.one) ||
                               !Approximately(rect.localRotation, Quaternion.identity) ||
                               !Mathf.Approximately(rect.localPosition.z, 0f)))
                .ToArray();

            if (enabledCameras.Length != 1 || enabledCameras[0].name != "Main Camera" ||
                !enabledCameras[0].CompareTag("MainCamera"))
                errors.Add("Screen=Shell MissingElementID=mainCamera ExpectedComponent=one enabled tagged Camera " +
                           "ObjectPath=MultiRoomPrototype/Main Camera");
            if (shadowCount != 0)
                errors.Add($"Screen=Shell MissingElementID=shadow ExpectedComponent=none ObjectPath={PathOf(canvas.transform)} Count={shadowCount}");
            if (outlineCount != 0)
                errors.Add($"Screen=Shell MissingElementID=outline ExpectedComponent=none ObjectPath={PathOf(canvas.transform)} Count={outlineCount}");
            if (nestedCanvasCount != 0)
                errors.Add($"Screen=Shell MissingElementID=nestedCanvas ExpectedComponent=none ObjectPath={PathOf(canvas.transform)} Count={nestedCanvasCount}");
            foreach (RectTransform rect in badTransforms)
                errors.Add($"Screen=Shell MissingElementID=unitTransform ExpectedComponent={nameof(RectTransform)} " +
                           $"ObjectPath={PathOf(rect)} Scale={rect.localScale} Rotation={rect.localEulerAngles} Z={rect.localPosition.z}");

            Canvas.ForceUpdateCanvases();
            if (controller.SafeAreaRoot != null)
                LayoutRebuilder.ForceRebuildLayoutImmediate(controller.SafeAreaRoot);
            Canvas.ForceUpdateCanvases();

            float headerHeight = HeightOf(controller.Header);
            float hostHeight = controller.ScreenHost == null ? 0f : controller.ScreenHost.rect.height;
            float footerHeight = HeightOf(controller.Footer);
            Debug.Log(
                "[Multi-room validation] " +
                $"CanvasReferenceResolution={(scaler == null ? "missing" : scaler.referenceResolution.ToString())}; " +
                $"CanvasRenderMode={canvas.renderMode}; EnabledCameras={enabledCameras.Length}; " +
                $"Shadows={shadowCount}; Outlines={outlineCount}; NestedCanvases={nestedCanvasCount}; " +
                $"NonUnitRectTransforms={badTransforms.Length}; CanvasDrivenScale={canvas.transform.localScale}; " +
                $"HeaderHeight={headerHeight:0.##}; " +
                $"ScreenHostHeight={hostHeight:0.##}; FooterHeight={footerHeight:0.##}.");

            return errors;
        }

        private static void ValidateHeader(List<string> errors, MultiRoomPrototypeHeaderView header)
        {
            if (header == null)
                return;
            string path = PathOf(header.transform);
            Require(errors, header.BrandingGroup, "Header", "Branding", nameof(GameObject), path + "/Branding");
            Require(errors, header.SetupProgressGroup, "Header", "SetupProgress", nameof(GameObject), path + "/SetupProgress");
            Require(errors, header.BackButton, "Header", "BackButton", nameof(Button), path + "/SetupProgress/BackButton");
            Require(errors, header.StepText, "Header", "StepText", nameof(TMP_Text), path + "/SetupProgress/StepText");
            Require(errors, header.BadgeText, "Header", "BadgeText", nameof(TMP_Text), path + "/Branding/Badge/Label");
            Require(errors, header.ProgressFill, "Header", "ProgressFill", nameof(RectTransform),
                path + "/SetupProgress/ProgressTrack/Fill");
        }

        private static void ValidateFooter(List<string> errors, MultiRoomPrototypeFooterView footer)
        {
            if (footer == null)
                return;
            string path = PathOf(footer.transform);
            Require(errors, footer.PrimaryButton, "Footer", "PrimaryButton", nameof(Button), path + "/PrimaryButton");
            Require(errors, footer.PrimaryLabel, "Footer", "PrimaryLabel", nameof(TMP_Text), path + "/PrimaryButton/Label");
            Require(errors, footer.SecondaryButton, "Footer", "SecondaryButton", nameof(Button), path + "/SecondaryButton");
            Require(errors, footer.SecondaryLabel, "Footer", "SecondaryLabel", nameof(TMP_Text), path + "/SecondaryButton/Label");
        }

        private static void ValidateModal(List<string> errors, MultiRoomPrototypeController controller)
        {
            string path = controller.ModalLayer == null ? "MultiRoomPrototype/Canvas/SafeArea/ModalLayer" : PathOf(controller.ModalLayer.transform);
            Require(errors, controller.ModalTitle, "RecoveryModal", "Title", nameof(TMP_Text), path + "/ConfirmationRecoveryModal/Title");
            Require(errors, controller.ModalBody, "RecoveryModal", "Body", nameof(TMP_Text), path + "/ConfirmationRecoveryModal/Body");
            Require(errors, controller.ModalPrimaryButton, "RecoveryModal", "PrimaryButton", nameof(Button), path + "/ConfirmationRecoveryModal/PrimaryButton");
            Require(errors, controller.ModalPrimaryLabel, "RecoveryModal", "PrimaryLabel", nameof(TMP_Text), path + "/ConfirmationRecoveryModal/PrimaryButton/Label");
            Require(errors, controller.ModalSecondaryButton, "RecoveryModal", "SecondaryButton", nameof(Button), path + "/ConfirmationRecoveryModal/SecondaryButton");
            Require(errors, controller.ModalSecondaryLabel, "RecoveryModal", "SecondaryLabel", nameof(TMP_Text), path + "/ConfirmationRecoveryModal/SecondaryButton/Label");
        }

        private static void ValidateScreens(List<string> errors, MultiRoomPrototypeController controller)
        {
            MultiRoomPrototypeScreenView[] views = controller.Screens.Where(view => view != null).ToArray();
            foreach (PrototypeScreen screen in Enum.GetValues(typeof(PrototypeScreen)))
            {
                MultiRoomPrototypeScreenView[] matches = views.Where(view => view.Screen == screen).ToArray();
                if (matches.Length == 0)
                {
                    AddMissing(errors, screen.ToString(), "screenRoot", nameof(MultiRoomPrototypeScreenView),
                        $"MultiRoomPrototype/Canvas/SafeArea/ScreenHost/{screen}Screen");
                    continue;
                }
                if (matches.Length > 1)
                    errors.Add($"Screen={screen} MissingElementID=screenRoot ExpectedComponent=exactly one {nameof(MultiRoomPrototypeScreenView)} " +
                               $"ObjectPath={PathOf(matches[0].transform)} Error=DuplicateCount{matches.Length}");

                MultiRoomPrototypeScreenView view = matches[0];
                string screenPath = PathOf(view.transform);
                Require(errors, view.Content, screen.ToString(), "Content", nameof(RectTransform), screenPath + "/ScrollView/Viewport/Content");
                Require(errors, view.ScrollRect, screen.ToString(), "ScrollRect", nameof(ScrollRect), screenPath + "/ScrollView");
                Require(errors, view.ViewportFill, screen.ToString(), "ViewportFill", nameof(ViewportFillContent),
                    screenPath + "/ScrollView/Viewport/Content");
                if (view.Content != null && view.Content.GetComponent<ResponsiveWidthLimiter>() == null)
                    AddMissing(errors, screen.ToString(), "WidthLimiter", nameof(ResponsiveWidthLimiter),
                        screenPath + "/ScrollView/Viewport/Content");
                if (view.ScrollRect != null && view.ScrollRect.horizontal)
                    errors.Add($"Screen={screen} MissingElementID=ScrollRect ExpectedComponent=vertical-only {nameof(ScrollRect)} ObjectPath={screenPath}/ScrollView");
                if (view.ScrollRect != null && view.ScrollRect.viewport != null)
                {
                    string viewportPath = PathOf(view.ScrollRect.viewport);
                    if (view.ScrollRect.viewport.GetComponent<RectMask2D>() == null)
                        AddMissing(errors, screen.ToString(), "Viewport", nameof(RectMask2D), viewportPath);
                    if (view.ScrollRect.viewport.GetComponent<Mask>() != null)
                        errors.Add($"Screen={screen} MissingElementID=Viewport ExpectedComponent=no {nameof(Mask)} ObjectPath={viewportPath}");
                }

                MultiRoomScreenLayoutMode expectedMode = ExpectedMode(screen);
                if (view.LayoutMode != expectedMode)
                    errors.Add($"Screen={screen} MissingElementID=LayoutMode ExpectedComponent={expectedMode} " +
                               $"ObjectPath={screenPath} Error=ModeWas{view.LayoutMode}");
                if (expectedMode == MultiRoomScreenLayoutMode.Live)
                {
                    foreach (string region in new[] { "LiveTop", "LiveHero", "LiveSupport" })
                    {
                        if (!view.GetComponentsInChildren<Transform>(true).Any(child => child.name == region))
                            AddMissing(errors, screen.ToString(), region, nameof(RectTransform), screenPath);
                    }
                }
            }

            MultiRoomPrototypeScreenView method = views.SingleOrDefault(view => view.Screen == PrototypeScreen.Method);
            if (method != null)
            {
                foreach (string id in new[] { "ar", "qr", "nfc" })
                {
                    if (!method.TryElement(id, out MultiRoomPrototypeElementReference element) || element == null || element.Button == null)
                        AddMissing(errors, "Method", id, nameof(Button), PathOf(method.transform) + "/ScrollView/Viewport/Content/MethodOptions");
                }
            }

            MultiRoomPrototypeScreenView count = views.SingleOrDefault(view => view.Screen == PrototypeScreen.SpaceCount);
            if (count != null)
            {
                RequireElement<TMP_InputField>(errors, count, "countInput", element => element.Input);
                RequireElement<Button>(errors, count, "minus", element => element.Button);
                RequireElement<Button>(errors, count, "plus", element => element.Button);
                RequireElement<GameObject>(errors, count, "preview", element => element.Target);
                if (count.GetComponent<MultiRoomKeyboardAwareForm>() == null)
                    AddMissing(errors, "SpaceCount", "KeyboardAware", nameof(MultiRoomKeyboardAwareForm), PathOf(count.transform));
            }

            MultiRoomPrototypeScreenView registration = views.SingleOrDefault(view => view.Screen == PrototypeScreen.Registration);
            if (registration != null)
            {
                RequireElement<TMP_InputField>(errors, registration, "spaceInput", element => element.Input);
                RequireElement<Button>(errors, registration, "regularRole", element => element.Button);
                RequireElement<Button>(errors, registration, "transitRole", element => element.Button);
                if (registration.GetComponent<MultiRoomKeyboardAwareForm>() == null)
                    AddMissing(errors, "Registration", "KeyboardAware", nameof(MultiRoomKeyboardAwareForm), PathOf(registration.transform));
                if (registration.TryElement("register", out _))
                    errors.Add($"Screen=Registration MissingElementID=register ExpectedComponent=no duplicate body registration action ObjectPath={PathOf(registration.transform)}");

                Transform statusMark = registration.GetComponentsInChildren<Transform>(true)
                    .FirstOrDefault(item => item.name == "MethodIcon");
                if (statusMark == null)
                {
                    AddMissing(errors, "Registration", "MethodIcon", nameof(Image), PathOf(registration.transform));
                }
                else
                {
                    LayoutElement layout = statusMark.GetComponent<LayoutElement>();
                    Image image = statusMark.GetComponent<Image>();
                    if (layout == null || !Mathf.Approximately(layout.preferredWidth, layout.preferredHeight) ||
                        layout.flexibleWidth != 0f || layout.flexibleHeight != 0f)
                        errors.Add($"Screen=Registration MissingElementID=MethodIcon ExpectedComponent=square fixed {nameof(LayoutElement)} ObjectPath={PathOf(statusMark)}");
                    if (image == null || !image.preserveAspect)
                        errors.Add($"Screen=Registration MissingElementID=MethodIcon ExpectedComponent=preserve-aspect {nameof(Image)} ObjectPath={PathOf(statusMark)}");
                }
            }

            MultiRoomPrototypeScreenView roi = views.SingleOrDefault(view => view.Screen == PrototypeScreen.RoiSelection);
            if (roi != null)
            {
                RequireElement<GameObject>(errors, roi, "spaceList", element => element.Target);
                foreach (string fixedId in new[] { "bedroom", "office", "kitchen" })
                {
                    if (roi.TryElement(fixedId, out _))
                        errors.Add($"Screen=RoiSelection MissingElementID={fixedId} ExpectedComponent=no fixed ROI control ObjectPath={PathOf(roi.transform)}");
                }
            }
        }

        private static MultiRoomScreenLayoutMode ExpectedMode(PrototypeScreen screen)
        {
            switch (screen)
            {
                case PrototypeScreen.Welcome:
                case PrototypeScreen.Readiness:
                case PrototypeScreen.Complete:
                    return MultiRoomScreenLayoutMode.Hero;
                case PrototypeScreen.Method:
                case PrototypeScreen.Connection:
                case PrototypeScreen.SpaceCount:
                case PrototypeScreen.Registration:
                    return MultiRoomScreenLayoutMode.BalancedTask;
                case PrototypeScreen.Baseline:
                case PrototypeScreen.ActionReady:
                case PrototypeScreen.ActionActive:
                case PrototypeScreen.WrongTag:
                case PrototypeScreen.Ambiguity:
                    return MultiRoomScreenLayoutMode.Live;
                default:
                    return MultiRoomScreenLayoutMode.LongList;
            }
        }

        private static void RequireElement<T>(
            ICollection<string> errors,
            MultiRoomPrototypeScreenView view,
            string id,
            Func<MultiRoomPrototypeElementReference, T> selector)
            where T : UnityEngine.Object
        {
            if (!view.TryElement(id, out MultiRoomPrototypeElementReference element) ||
                element == null || selector(element) == null)
                AddMissing(errors, view.Screen.ToString(), id, typeof(T).Name, PathOf(view.transform));
        }

        private static T FindInScene<T>(IEnumerable<GameObject> roots) where T : Component
        {
            return roots.SelectMany(root => root.GetComponentsInChildren<T>(true)).FirstOrDefault();
        }

        private static float HeightOf(Component component)
        {
            RectTransform rect = component == null ? null : component.transform as RectTransform;
            return rect == null ? 0f : rect.rect.height;
        }

        private static bool Approximately(Vector3 a, Vector3 b)
        {
            return Mathf.Approximately(a.x, b.x) && Mathf.Approximately(a.y, b.y) && Mathf.Approximately(a.z, b.z);
        }

        private static bool Approximately(Quaternion a, Quaternion b)
        {
            return Mathf.Abs(Quaternion.Dot(a, b)) > 0.99999f;
        }

        private static void Require(
            ICollection<string> errors,
            UnityEngine.Object value,
            string screen,
            string id,
            string expected,
            string path)
        {
            if (value == null)
                AddMissing(errors, screen, id, expected, path);
        }

        private static void AddMissing(ICollection<string> errors, string screen, string id, string expected, string path)
        {
            errors.Add($"Screen={screen} MissingElementID={id} ExpectedComponent={expected} ObjectPath={path}");
        }

        private static string PathOf(Transform transform)
        {
            if (transform == null)
                return "<missing>";
            var names = new Stack<string>();
            while (transform != null)
            {
                names.Push(transform.name);
                transform = transform.parent;
            }
            return string.Join("/", names);
        }
    }
}
