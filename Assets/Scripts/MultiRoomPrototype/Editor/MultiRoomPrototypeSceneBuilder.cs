using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace CamDetect.MultiRoomPrototype.Editor
{
    /// <summary>
    /// Deterministic editor-time authoring for the serialized Version A scene and
    /// component kit. Runtime code does not call this builder.
    /// </summary>
    public static class MultiRoomPrototypeSceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/MultiRoomPrototype.unity";
        public const string PrefabFolder = "Assets/UI/MultiRoomPrototype/Prefabs";
        public const string MaterialFolder = "Assets/UI/MultiRoomPrototype/Materials";
        public const string TextMaterialPath = MaterialFolder + "/PrototypeTextClean.mat";

        private static readonly Color Background = Hex("F7F8FC");
        private static readonly Color Card = Color.white;
        private static readonly Color Ink = Hex("17192B");
        private static readonly Color Muted = Hex("72788D");
        private static readonly Color Border = Hex("E5E7F0");
        private static readonly Color Primary = Hex("6758E8");
        private static readonly Color PrimarySoft = Hex("F0EDFF");
        private static readonly Color PrimaryText = Hex("5546DA");
        private static readonly Color Teal = Hex("39B996");
        private static readonly Color TealSoft = Hex("EAF9F4");
        private static readonly Color Amber = Hex("E9A33B");
        private static readonly Color AmberSoft = Hex("FFF5E3");
        private static readonly Color Rose = Hex("E76472");
        private static readonly Color RoseSoft = Hex("FFF0F2");
        private static readonly Color Safe = Hex("AAB0BF");
        private static readonly Color SafeSoft = Hex("F0F2F6");
        private static readonly Color Dark = Hex("171A2D");

        private static Sprite roundedRectangleSprite;
        private static Sprite circleSprite;
        private static TMP_FontAsset font;
        private static Material cleanTextMaterial;

        [MenuItem("Tools/CamDetect/Rebuild Multi-Room Version A UI")]
        public static void Build()
        {
            LoadBuiltInAssets();
            EnsureFolders();
            EnsureCleanTextMaterial();
            CreateComponentPrefabs();
            CreateSerializedScene();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[Multi-room UI] Rebuilt serialized Version A scene and reusable prefab kit.");
        }

        public static void BuildFromCommandLine()
        {
            try
            {
                Build();
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                throw;
            }
        }

        private static void LoadBuiltInAssets()
        {
            roundedRectangleSprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");
            circleSprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd");
            font = TMP_Settings.defaultFontAsset;
            if (font == null)
                font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(
                    "Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset");
            if (roundedRectangleSprite == null || circleSprite == null || font == null)
                throw new InvalidOperationException("Required built-in uGUI/TMP assets were not available.");
        }

        private static void EnsureFolders()
        {
            EnsureFolder("Assets", "UI");
            EnsureFolder("Assets/UI", "MultiRoomPrototype");
            EnsureFolder("Assets/UI/MultiRoomPrototype", "Prefabs");
            EnsureFolder("Assets/UI/MultiRoomPrototype", "Materials");
        }

        private static void EnsureFolder(string parent, string child)
        {
            string path = parent + "/" + child;
            if (!AssetDatabase.IsValidFolder(path))
                AssetDatabase.CreateFolder(parent, child);
        }

        private static void EnsureCleanTextMaterial()
        {
            cleanTextMaterial = AssetDatabase.LoadAssetAtPath<Material>(TextMaterialPath);
            if (cleanTextMaterial == null)
            {
                cleanTextMaterial = new Material(font.material) { name = "PrototypeTextClean" };
                AssetDatabase.CreateAsset(cleanTextMaterial, TextMaterialPath);
            }
            else
            {
                cleanTextMaterial.CopyPropertiesFromMaterial(font.material);
            }

            cleanTextMaterial.shaderKeywords = Array.Empty<string>();
            cleanTextMaterial.DisableKeyword("OUTLINE_ON");
            cleanTextMaterial.DisableKeyword("UNDERLAY_ON");
            SetMaterialFloatIfPresent(cleanTextMaterial, "_OutlineWidth", 0f);
            SetMaterialFloatIfPresent(cleanTextMaterial, "_UnderlayOffsetX", 0f);
            SetMaterialFloatIfPresent(cleanTextMaterial, "_UnderlayOffsetY", 0f);
            SetMaterialFloatIfPresent(cleanTextMaterial, "_UnderlayDilate", 0f);
            SetMaterialFloatIfPresent(cleanTextMaterial, "_UnderlaySoftness", 0f);
            if (cleanTextMaterial.HasProperty("_UnderlayColor"))
                cleanTextMaterial.SetColor("_UnderlayColor", Color.clear);
            EditorUtility.SetDirty(cleanTextMaterial);
        }

        private static void SetMaterialFloatIfPresent(Material material, string property, float value)
        {
            if (material.HasProperty(property))
                material.SetFloat(property, value);
        }

        private static void CreateComponentPrefabs()
        {
            SaveButtonPrefab("PrimaryButton", Primary, Color.white);
            SaveButtonPrefab("SecondaryButton", SafeSoft, Ink);
            SaveButtonPrefab("DestructiveButton", RoseSoft, Rose);
            SaveHeaderPrefab();
            SaveFooterPrefab();
            SaveOptionCardPrefab("MethodOptionCard", "NFC Tag", "Tap the assigned space tag before and after the action.");
            SaveTextCardPrefab("InformationCard", "INFORMATION", "Protocol-bounded information card", Card, Ink);
            SaveTextCardPrefab("StatusRow", "OK", "Connection status", Card, Ink, 88f);
            SaveTextCardPrefab("Callout", "i", "Participant instruction or disclosure", PrimarySoft, PrimaryText, 104f);
            SaveTextCardPrefab("AreaRow", "1", "space1 | NFC 01 | Regular", Card, Ink, 92f);
            SaveTextCardPrefab("RelationshipRow", "OK", "Door / open boundary", PrimarySoft, PrimaryText, 104f);
            SaveTextCardPrefab("GroupCard", "1", "space1 | space3 | 8 actions", Card, Ink, 108f);
            SaveDynamicSpaceRowPrefab();
            SaveModalPrefab();
        }

        private static void SaveButtonPrefab(string name, Color background, Color foreground)
        {
            GameObject root = CreateButton(name, null, name.Replace("Button", string.Empty), background, foreground, 84f, 260f);
            PrefabUtility.SaveAsPrefabAsset(root, $"{PrefabFolder}/{name}.prefab");
            Object.DestroyImmediate(root);
        }

        private static void SaveHeaderPrefab()
        {
            GameObject root = CreateHeader(null, out _);
            PrefabUtility.SaveAsPrefabAsset(root, $"{PrefabFolder}/Header.prefab");
            Object.DestroyImmediate(root);
        }

        private static void SaveFooterPrefab()
        {
            GameObject root = CreateFooter(null, out _);
            PrefabUtility.SaveAsPrefabAsset(root, $"{PrefabFolder}/FooterActionBar.prefab");
            Object.DestroyImmediate(root);
        }

        private static void SaveOptionCardPrefab(string name, string title, string description)
        {
            GameObject root = CreateOptionCard(name, null, title, description, out _, out _, 132f);
            PrefabUtility.SaveAsPrefabAsset(root, $"{PrefabFolder}/{name}.prefab");
            Object.DestroyImmediate(root);
        }

        private static void SaveTextCardPrefab(
            string name,
            string leading,
            string body,
            Color background,
            Color foreground,
            float height = 118f)
        {
            GameObject root = CreateCard(name, null, height, background, true);
            HorizontalLayoutGroup row = root.AddComponent<HorizontalLayoutGroup>();
            row.padding = new RectOffset(22, 22, 18, 18);
            row.spacing = 18f;
            row.childAlignment = TextAnchor.MiddleLeft;
            row.childControlWidth = true;
            row.childControlHeight = true;
            row.childForceExpandWidth = false;
            row.childForceExpandHeight = false;
            CreateCircleMark("Leading", root.transform, leading, foreground, background == Card ? SafeSoft : Card, 52f);
            TMP_Text label = CreateText("Label", root.transform, body, 23f, foreground, height - 36f, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            LayoutElement textLayout = label.GetComponent<LayoutElement>();
            textLayout.flexibleWidth = 1f;
            PrefabUtility.SaveAsPrefabAsset(root, $"{PrefabFolder}/{name}.prefab");
            Object.DestroyImmediate(root);
        }

        private static void SaveModalPrefab()
        {
            GameObject root = CreateCard("ConfirmationRecoveryModal", null, 510f, Card, true);
            VerticalLayoutGroup layout = root.AddComponent<VerticalLayoutGroup>();
            ConfigureVertical(layout, new RectOffset(30, 30, 30, 30), 16f, TextAnchor.UpperCenter);
            CreateCircleMark("WarningIcon", root.transform, "!", Rose, RoseSoft, 76f);
            CreateText("Title", root.transform, "Wrong space tag detected", 34f, Ink, 62f, TextAlignmentOptions.Center, FontStyles.Bold);
            CreateText("Body", root.transform, "Expected and detected action-source details appear here.", 22f, Muted, 150f, TextAlignmentOptions.TopLeft);
            CreateButton("PrimaryButton", root.transform, "Try expected tag again", Primary, Color.white, 80f, 0f);
            CreateButton("SecondaryButton", root.transform, "Report mistake & restart step", RoseSoft, Rose, 80f, 0f);
            PrefabUtility.SaveAsPrefabAsset(root, $"{PrefabFolder}/ConfirmationRecoveryModal.prefab");
            Object.DestroyImmediate(root);
        }

        private static void SaveDynamicSpaceRowPrefab()
        {
            GameObject root = CreateImage("DynamicSpaceRow", null, Card, true, true);
            SetFixedHeight(root.AddComponent<LayoutElement>(), 136f);
            HorizontalLayoutGroup layout = root.AddComponent<HorizontalLayoutGroup>();
            ConfigureHorizontal(layout, new RectOffset(24, 24, 18, 18), 18f, TextAnchor.MiddleLeft);

            Button toggle = root.AddComponent<Button>();
            toggle.targetGraphic = root.GetComponent<Image>();

            GameObject copy = CreateUiObject("Copy", root.transform, typeof(VerticalLayoutGroup), typeof(LayoutElement));
            copy.GetComponent<LayoutElement>().flexibleWidth = 1f;
            ConfigureVertical(copy.GetComponent<VerticalLayoutGroup>(), new RectOffset(), 2f, TextAnchor.MiddleLeft);
            TMP_Text name = CreateText("SpaceName", copy.transform, "space1", 26f, Ink, 40f,
                TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            SetFixedHeight(name.GetComponent<LayoutElement>(), 64f);
            name.overflowMode = TextOverflowModes.Overflow;
            TMP_Text role = CreateText("SpaceRole", copy.transform, "Regular / target-capable space", 18f, Muted, 34f,
                TextAlignmentOptions.MidlineLeft);
            TMP_Text state = CreateText("SelectionState", root.transform, "Safe Zone", 19f, Muted, 62f,
                TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            SetFixedSize(state.GetComponent<LayoutElement>(), 200f, 70f);

            MultiRoomPrototypeSpaceRowView view = root.AddComponent<MultiRoomPrototypeSpaceRowView>();
            view.ConfigureReferences(name, role, state, toggle, root.GetComponent<Image>());
            PrefabUtility.SaveAsPrefabAsset(root, $"{PrefabFolder}/DynamicSpaceRow.prefab");
            Object.DestroyImmediate(root);
        }

        private static void CreateSerializedScene()
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            GameObject prototypeRoot = new GameObject("MultiRoomPrototype");

            GameObject cameraObject = new GameObject("Main Camera", typeof(Camera));
            cameraObject.tag = "MainCamera";
            cameraObject.transform.SetParent(prototypeRoot.transform, false);
            Camera mainCamera = cameraObject.GetComponent<Camera>();
            mainCamera.enabled = true;
            mainCamera.clearFlags = CameraClearFlags.SolidColor;
            mainCamera.backgroundColor = Background;
            mainCamera.cullingMask = 0;
            mainCamera.depth = -100f;

            GameObject eventSystem = new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
            eventSystem.transform.SetParent(prototypeRoot.transform, false);

            GameObject canvasObject = CreateUiObject(
                "Canvas",
                prototypeRoot.transform,
                typeof(Canvas),
                typeof(CanvasScaler),
                typeof(GraphicRaycaster),
                typeof(MultiRoomMockFlowController),
                typeof(MultiRoomPrototypeController));
            Canvas canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.pixelPerfect = false;
            CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1080f, 2160f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            Stretch(canvasObject.GetComponent<RectTransform>());

            GameObject background = CreateImage("Background", canvasObject.transform, Background, false, false);
            Stretch(background.GetComponent<RectTransform>());

            GameObject safeArea = CreateUiObject("SafeArea", canvasObject.transform);
            RectTransform safeAreaRect = safeArea.GetComponent<RectTransform>();
            Stretch(safeAreaRect);

            GameObject headerObject = InstantiatePrefab("Header", safeArea.transform);
            MultiRoomPrototypeHeaderView header = headerObject.GetComponent<MultiRoomPrototypeHeaderView>();
            AnchorTop(headerObject.GetComponent<RectTransform>(), 48f, 0f, 128f);

            GameObject screenHostObject = CreateUiObject("ScreenHost", safeArea.transform);
            RectTransform screenHost = screenHostObject.GetComponent<RectTransform>();
            AnchorBetween(screenHost, 48f, 160f, 144f);

            var screenViews = new List<MultiRoomPrototypeScreenView>();
            foreach (PrototypeScreen screen in Enum.GetValues(typeof(PrototypeScreen)))
                screenViews.Add(CreateScreen(screen, screenHost));

            GameObject footerObject = InstantiatePrefab("FooterActionBar", safeArea.transform);
            footerObject.name = "Footer";
            MultiRoomPrototypeFooterView footer = footerObject.GetComponent<MultiRoomPrototypeFooterView>();
            AnchorBottom(footerObject.GetComponent<RectTransform>(), 48f, 0f, 144f);
            GameObject modal = CreateModalLayer(
                safeArea.transform,
                out TMP_Text modalTitle,
                out TMP_Text modalBody,
                out Button modalPrimary,
                out TMP_Text modalPrimaryLabel,
                out Button modalSecondary,
                out TMP_Text modalSecondaryLabel);
            GameObject dynamicRowAsset = AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabFolder}/DynamicSpaceRow.prefab");
            MultiRoomPrototypeSpaceRowView dynamicRowPrefab = dynamicRowAsset == null
                ? null
                : dynamicRowAsset.GetComponent<MultiRoomPrototypeSpaceRowView>();
            MultiRoomResponsiveLayout responsiveLayout = safeArea.AddComponent<MultiRoomResponsiveLayout>();
            responsiveLayout.Configure(
                safeAreaRect,
                headerObject.GetComponent<RectTransform>(),
                screenHost,
                footerObject.GetComponent<RectTransform>(),
                modal.GetComponent<RectTransform>(),
                footerObject.GetComponent<ResponsiveFooterLayout>());

            MultiRoomMockFlowController coordinator = canvasObject.GetComponent<MultiRoomMockFlowController>();
            coordinator.ConfigureScene(MultiRoomRuntimeMode.Mock, true, null);
            canvasObject.GetComponent<MultiRoomPrototypeController>().Configure(
                safeAreaRect,
                header,
                screenHost,
                footer,
                modal,
                screenViews,
                modalTitle,
                modalBody,
                modalPrimary,
                modalPrimaryLabel,
                modalSecondary,
                modalSecondaryLabel,
                dynamicRowPrefab,
                responsiveLayout,
                20,
                coordinator);

            headerObject.SetActive(false);
            responsiveLayout.SetHeaderSuppressed(true);
            responsiveLayout.ApplyCaptureViewport(1080, 2160, new Rect(0f, 0f, 1080f, 2160f));

            headerObject.transform.SetSiblingIndex(0);
            screenHostObject.transform.SetSiblingIndex(1);
            footerObject.transform.SetSiblingIndex(2);
            modal.transform.SetSiblingIndex(3);
            modal.SetActive(false);
            for (int i = 0; i < screenViews.Count; i++)
                screenViews[i].gameObject.SetActive(screenViews[i].Screen == PrototypeScreen.Welcome);

            SanitizePrototypeRendering(canvasObject);
            Stretch(canvasObject.GetComponent<RectTransform>());

            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new InvalidOperationException("Unity did not save the multi-room prototype scene.");
        }

        private static GameObject CreateHeader(Transform parent, out MultiRoomPrototypeHeaderView view)
        {
            GameObject root = CreateUiObject("Header", parent);

            GameObject branding = CreateUiObject("Branding", root.transform, typeof(HorizontalLayoutGroup));
            Stretch(branding.GetComponent<RectTransform>());
            HorizontalLayoutGroup brandingLayout = branding.GetComponent<HorizontalLayoutGroup>();
            ConfigureHorizontal(brandingLayout, new RectOffset(), 18f, TextAnchor.MiddleLeft);

            GameObject appIcon = CreateImage("AppIcon", branding.transform, Primary, true, false);
            SetFixedSize(appIcon.AddComponent<LayoutElement>(), 72f, 72f);
            TMP_Text appMark = CreateText("AppMark", appIcon.transform, "C", 32f, Color.white, 72f,
                TextAlignmentOptions.Center, FontStyles.Bold);
            Stretch(appMark.rectTransform);

            GameObject brandText = CreateUiObject("BrandText", branding.transform, typeof(VerticalLayoutGroup), typeof(LayoutElement));
            LayoutElement brandTextLayout = brandText.GetComponent<LayoutElement>();
            brandTextLayout.flexibleWidth = 1f;
            SetFixedHeight(brandTextLayout, 72f);
            VerticalLayoutGroup brandTextGroup = brandText.GetComponent<VerticalLayoutGroup>();
            ConfigureVertical(brandTextGroup, new RectOffset(), 0f, TextAnchor.MiddleLeft);
            CreateText("Title", brandText.transform, "CamDetect", 31f, Ink, 38f,
                TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            CreateText("Subtitle", brandText.transform, "Multi-room study", 21f, Muted, 28f,
                TextAlignmentOptions.MidlineLeft);

            GameObject badge = CreatePill("Badge", branding.transform, "v1 prototype", SafeSoft, Muted, 180f, 46f);
            TMP_Text badgeText = badge.GetComponentInChildren<TMP_Text>();

            GameObject setup = CreateUiObject("SetupProgress", root.transform, typeof(HorizontalLayoutGroup));
            Stretch(setup.GetComponent<RectTransform>());
            HorizontalLayoutGroup setupLayout = setup.GetComponent<HorizontalLayoutGroup>();
            ConfigureHorizontal(setupLayout, new RectOffset(), 18f, TextAnchor.MiddleLeft);

            GameObject backObject = CreateButton("BackButton", setup.transform, "<", SafeSoft, Ink, 72f, 72f);
            Button back = backObject.GetComponent<Button>();
            TMP_Text step = CreateText("StepText", setup.transform, "Step 1 of 7", 22f, Muted, 72f,
                TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            LayoutElement stepLayout = step.GetComponent<LayoutElement>();
            stepLayout.minWidth = 164f;
            stepLayout.preferredWidth = 164f;
            stepLayout.flexibleWidth = 0f;

            GameObject track = CreateImage("ProgressTrack", setup.transform, Border, true, false);
            LayoutElement trackLayout = track.AddComponent<LayoutElement>();
            trackLayout.flexibleWidth = 1f;
            SetFixedHeight(trackLayout, 10f);
            GameObject fill = CreateImage("Fill", track.transform, Primary, true, false);
            RectTransform fillRect = fill.GetComponent<RectTransform>();
            Stretch(fillRect);
            fillRect.anchorMax = new Vector2(0f, 1f);

            setup.SetActive(false);
            view = root.AddComponent<MultiRoomPrototypeHeaderView>();
            view.Configure(branding, setup, back, step, badgeText, fillRect);
            return root;
        }

        private static GameObject CreateFooter(Transform parent, out MultiRoomPrototypeFooterView view)
        {
            GameObject root = CreateUiObject("Footer", parent, typeof(ResponsiveFooterLayout));
            ResponsiveFooterLayout responsive = root.GetComponent<ResponsiveFooterLayout>();

            GameObject secondaryObject = CreateButton("SecondaryButton", root.transform, "Back", SafeSoft, Ink, 96f, 310f);
            LayoutElement secondaryLayout = secondaryObject.GetComponent<LayoutElement>();
            secondaryLayout.flexibleWidth = 0f;
            Button secondary = secondaryObject.GetComponent<Button>();
            TMP_Text secondaryLabel = secondaryObject.GetComponentInChildren<TMP_Text>();
            secondaryObject.SetActive(false);

            GameObject primaryObject = CreateButton("PrimaryButton", root.transform, "Begin setup  >", Primary, Color.white, 96f, 0f);
            LayoutElement primaryLayout = primaryObject.GetComponent<LayoutElement>();
            primaryLayout.flexibleWidth = 1f;
            Button primary = primaryObject.GetComponent<Button>();
            TMP_Text primaryLabel = primaryObject.GetComponentInChildren<TMP_Text>();

            view = root.AddComponent<MultiRoomPrototypeFooterView>();
            view.Configure(secondary, secondaryLabel, primary, primaryLabel);
            responsive.Configure(secondary, secondaryLabel, primary, primaryLabel);
            return root;
        }

        private static MultiRoomPrototypeScreenView CreateScreen(PrototypeScreen screen, Transform parent)
        {
            GameObject root = CreateUiObject(screen + "Screen", parent, typeof(MultiRoomPrototypeScreenView));
            Stretch(root.GetComponent<RectTransform>());

            GameObject scrollObject = CreateUiObject("ScrollView", root.transform, typeof(ScrollRect), typeof(LayoutElement));
            Stretch(scrollObject.GetComponent<RectTransform>());
            LayoutElement scrollLayout = scrollObject.GetComponent<LayoutElement>();
            scrollLayout.minHeight = 0f;
            scrollLayout.preferredHeight = -1f;
            scrollLayout.flexibleHeight = 1f;

            GameObject viewport = CreateUiObject("Viewport", scrollObject.transform, typeof(RectMask2D));
            Stretch(viewport.GetComponent<RectTransform>());

            GameObject contentObject = CreateUiObject(
                "Content",
                viewport.transform,
                typeof(VerticalLayoutGroup),
                typeof(ContentSizeFitter),
                typeof(LayoutElement),
                typeof(ResponsiveWidthLimiter),
                typeof(ViewportFillContent));
            RectTransform content = contentObject.GetComponent<RectTransform>();
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.anchoredPosition = Vector2.zero;
            content.sizeDelta = Vector2.zero;
            VerticalLayoutGroup contentLayout = contentObject.GetComponent<VerticalLayoutGroup>();
            RectOffset contentPadding = screen == PrototypeScreen.Welcome || screen == PrototypeScreen.Method
                ? new RectOffset(0, 0, 24, 28)
                : new RectOffset(6, 16, 18, 26);
            float contentSpacing = screen == PrototypeScreen.Welcome ? 18f : 14f;
            ConfigureVertical(contentLayout, contentPadding, contentSpacing, TextAnchor.UpperCenter);
            ContentSizeFitter fitter = contentObject.GetComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            ScrollRect scroll = scrollObject.GetComponent<ScrollRect>();
            scroll.viewport = viewport.GetComponent<RectTransform>();
            scroll.content = content;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Elastic;
            scroll.elasticity = 0.08f;
            scroll.inertia = true;
            scroll.decelerationRate = 0.12f;
            scroll.scrollSensitivity = 34f;
            scroll.verticalNormalizedPosition = 1f;

            MultiRoomScreenLayoutMode layoutMode = LayoutModeFor(screen);
            ResponsiveWidthLimiter widthLimiter = contentObject.GetComponent<ResponsiveWidthLimiter>();
            widthLimiter.Configure(content);
            ViewportFillContent viewportFill = contentObject.GetComponent<ViewportFillContent>();
            viewportFill.Configure(scroll, contentLayout, layoutMode);

            var elements = new List<MultiRoomPrototypeElementReference>();
            PopulateScreen(screen, contentObject.transform, elements);
            if (screen != PrototypeScreen.Welcome && screen != PrototypeScreen.Method)
                AddNotice(contentObject.transform, elements);

            MultiRoomAdaptiveSectionLayout adaptiveSectionLayout = null;
            if (screen == PrototypeScreen.Welcome || screen == PrototypeScreen.Method ||
                screen == PrototypeScreen.SpaceCount || screen == PrototypeScreen.Registration)
            {
                adaptiveSectionLayout = contentObject.AddComponent<MultiRoomAdaptiveSectionLayout>();
                adaptiveSectionLayout.Configure(scroll, contentLayout);
                if (screen == PrototypeScreen.Welcome)
                    adaptiveSectionLayout.ConfigureExpansionLimits(120f, 120f, 128f, 160f);
                else
                    adaptiveSectionLayout.ConfigureExpansionLimits(144f, 160f, 128f, 160f);
            }

            if (screen == PrototypeScreen.SpaceCount || screen == PrototypeScreen.Registration)
            {
                TMP_InputField[] inputs = elements
                    .Where(element => element.Input != null)
                    .Select(element => element.Input)
                    .ToArray();
                MultiRoomKeyboardAwareForm keyboardAware = root.AddComponent<MultiRoomKeyboardAwareForm>();
                keyboardAware.Configure(scroll, inputs);
            }

            MultiRoomPrototypeScreenView view = root.GetComponent<MultiRoomPrototypeScreenView>();
            view.Configure(screen, content, scroll, layoutMode, viewportFill, adaptiveSectionLayout, elements);
            return view;
        }

        private static MultiRoomScreenLayoutMode LayoutModeFor(PrototypeScreen screen)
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
                case PrototypeScreen.AreaReview:
                case PrototypeScreen.Connections:
                case PrototypeScreen.RoiSelection:
                case PrototypeScreen.Groups:
                case PrototypeScreen.ComponentReference:
                    return MultiRoomScreenLayoutMode.LongList;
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

        private static void PopulateScreen(
            PrototypeScreen screen,
            Transform content,
            List<MultiRoomPrototypeElementReference> elements)
        {
            switch (screen)
            {
                case PrototypeScreen.Welcome:
                    PopulateWelcomeScreen(content, elements);
                    break;
                case PrototypeScreen.Method:
                    PopulateMethodScreen(content, elements);
                    break;
                case PrototypeScreen.Connection:
                    AddIntro(content, elements, "DETECTOR LINK", "Connect the Raspberry Pi",
                        "Verify the detector before configuring spaces.");
                    AddConnectionDiagram(content);
                    TMP_Text status = AddDetailCard(content, "ConnectionStatus",
                        "Run the connection test before setup can continue.\n\nBluetooth        Not checked\nDetection server Not checked\nWi-Fi sniffer    Not checked\nNetwork capture  Starts with Detection", 276f);
                    elements.Add(new MultiRoomPrototypeElementReference("detail", status.gameObject, status));
                    GameObject runTest = CreateButton("RunConnectionTestButton", content, "Run connection test", PrimarySoft, PrimaryText, 82f, 0f);
                    elements.Add(ReferenceForButton("runTest", runTest));
                    break;
                case PrototypeScreen.SpaceCount:
                    PopulateSpaceCountScreen(content, elements);
                    break;
                case PrototypeScreen.Registration:
                    PopulateRegistrationScreen(content, elements);
                    break;
                case PrototypeScreen.AreaReview:
                    AddIntro(content, elements, "REVIEW", "5 spaces mapped",
                        "Include every hallway or connected space you may pass through.", 44f, out TMP_Text reviewTitle);
                    ReplaceReference(elements, "title", reviewTitle);
                    TMP_Text areaRows = AddDetailCard(content, "AreaRows",
                        "1.  space1 | Regular / target-capable\n2.  space2 | Regular / target-capable\n3.  space3 | Pass-through / Safe", 330f);
                    elements.Add(new MultiRoomPrototypeElementReference("detail", areaRows.transform.parent.gameObject, areaRows));
                    GameObject addArea = CreateButton("AddAnotherSpaceButton", content, "Add another space", PrimarySoft, PrimaryText, 80f, 0f);
                    elements.Add(ReferenceForButton("addArea", addArea));
                    AddInfoBlock(content, "!", "Missing transit spaces can make space attribution ambiguous.", AmberSoft, Hex("996114"), 106f);
                    break;
                case PrototypeScreen.Connections:
                    AddIntro(content, elements, "CONNECTION GRAPH", "How are these spaces connected?",
                        "Describe movement and shared visibility.", 44f, out TMP_Text connectionTitle);
                    ReplaceReference(elements, "title", connectionTitle);
                    TMP_Text pair = AddDetailCard(content, "SpacePair", "FROM\nspace1\n\nTO\nspace2", 190f);
                    elements.Add(new MultiRoomPrototypeElementReference("pair", pair.gameObject, pair));
                    AddOption(elements, "boundary", content, "Door / open boundary", "Directly connected", 104f);
                    AddOption(elements, "passThrough", content, "Required pass-through", "Needed to reach another space", 104f);
                    AddOption(elements, "visible", content, "Visible from each other", "Movement may be shared", 104f);
                    TMP_Text relationDetail = CreateText("PairProgress", content, "Pair 1 of 4", 20f, Muted, 42f, TextAlignmentOptions.Center);
                    elements.Add(new MultiRoomPrototypeElementReference("detail", relationDetail.gameObject, relationDetail));
                    break;
                case PrototypeScreen.RoiSelection:
                    AddIntro(content, elements, "TEST SCOPE", "Select Regions of Interest",
                        "Choose the spaces you intentionally want to test.");
                    AddOption(elements, "wholeHome", content, "Whole study space", "Select every regular / target-capable space", 98f);
                    GameObject spaceList = CreateStack("DynamicSpaceList", content, 12f);
                    elements.Add(new MultiRoomPrototypeElementReference("spaceList", spaceList));
                    TMP_Text roiDetail = CreateText("RoiSummary", content, "Select at least one target-capable space.", 20f, PrimaryText, 70f, TextAlignmentOptions.Center);
                    elements.Add(new MultiRoomPrototypeElementReference("detail", roiDetail.gameObject, roiDetail));
                    AddInfoBlock(content, "i", "Safe Zone does not mean camera-free. It is only out of scope as a target.", PrimarySoft, PrimaryText, 104f);
                    break;
                case PrototypeScreen.Groups:
                    AddIntro(content, elements, "AUTOMATIC GROUPING", "1 round created",
                        "Connected or conflicting ROIs are separated.", 44f, out TMP_Text groupsTitle);
                    ReplaceReference(elements, "title", groupsTitle);
                    AddGraph(content);
                    TMP_Text groupsDetail = AddDetailCard(content, "GroupCards",
                        "ROUND 1   space1 | space2\n8 actions", 236f);
                    elements.Add(new MultiRoomPrototypeElementReference("detail", groupsDetail.gameObject, groupsDetail));
                    CreateText("Caption", content, "Pass-through spaces remain guards whenever the configured route requires them.", 19f, Muted, 58f, TextAlignmentOptions.Left);
                    break;
                case PrototypeScreen.Readiness:
                    PopulateReadinessScreen(content, elements);
                    break;
                case PrototypeScreen.Baseline:
                    PopulateBaselineScreen(content, elements);
                    break;
                case PrototypeScreen.ActionReady:
                    PopulateActionReadyScreen(content, elements);
                    break;
                case PrototypeScreen.ActionActive:
                    PopulateActionActiveScreen(content, elements);
                    break;
                case PrototypeScreen.WrongTag:
                    PopulateWrongTagScreen(content, elements);
                    break;
                case PrototypeScreen.Ambiguity:
                    PopulateAmbiguityScreen(content, elements);
                    break;
                case PrototypeScreen.Complete:
                    PopulateCompleteScreen(content, elements);
                    break;
                case PrototypeScreen.ComponentReference:
                    AddIntro(content, elements, "UNITY COMPONENT KIT", "Reusable states",
                        "Questionnaire handoff is outside this UI-only prototype.");
                    TMP_Text componentDetail = AddDetailCard(content, "SelectedMethod", "Selected method: NFC Tag", 90f);
                    elements.Add(new MultiRoomPrototypeElementReference("detail", componentDetail.gameObject, componentDetail));
                    AddInfoBlock(content, "TARGET", "Purple | participant action space", PrimarySoft, PrimaryText, 88f);
                    AddInfoBlock(content, "GUARD / TRANSIT", "Amber | route context", AmberSoft, Hex("996114"), 88f);
                    AddInfoBlock(content, "CAPTURING", "Green | session state", TealSoft, Teal, 88f);
                    AddInfoBlock(content, "MISTAKE", "Red | persistent recovery", RoseSoft, Rose, 88f);
                    break;
            }
        }

        private static void PopulateReadinessScreen(
            Transform content,
            List<MultiRoomPrototypeElementReference> elements)
        {
            Transform hero = CreateAdaptiveRegion("StatusHero", content, MultiRoomAdaptiveRegionKind.StatusHero);
            CreateCircleMark("ReadyIcon", hero, "OK", Primary, PrimarySoft, 124f);
            AddIntro(hero, elements, "READY", "Start the guided session",
                "One tap starts the session timer and network capture. Both are mocked here.", 48f, true);

            Transform support = CreateFlowRegion("HeroSupport", content, 14f, TextAnchor.UpperCenter);
            TMP_Text readyDetail = AddDetailCard(support, "ReadinessChecklist",
                "OK  NFC Tag action method\nOK  5 spaces mapped and confirmed\nOK  ROI choices and rounds ready\nOK  RPi and sniffer connected | mock", 260f);
            elements.Add(new MultiRoomPrototypeElementReference("detail", readyDetail.gameObject, readyDetail));
            AddInfoBlock(support, "LINK", "The participant does not operate the sniffer separately.", TealSoft, Teal, 100f);
        }

        private static void PopulateBaselineScreen(
            Transform content,
            List<MultiRoomPrototypeElementReference> elements)
        {
            CreateLiveRegions(content, out Transform top, out Transform hero, out Transform support);
            AddLiveStats(top, elements);
            AddIntro(hero, elements, "IDLE BASELINE", "Stay outside the target space",
                "Keep the phone with you. Do not enter unprompted.", 48f, true);
            TMP_Text area = CreateText("TargetSpace", hero, "space1", 48f, Ink, 104f,
                TextAlignmentOptions.Center, FontStyles.Bold);
            area.overflowMode = TextOverflowModes.Overflow;
            elements.Add(new MultiRoomPrototypeElementReference("area", area.gameObject, area));
            TMP_Text timer = CreateTimerHero(hero, "00:24", Ink);
            elements.Add(new MultiRoomPrototypeElementReference("timer", timer.transform.parent.gameObject, timer));
            TMP_Text startingPosition = AddInfoBlock(support, "STARTING POSITION",
                "Outside the configured target space", AmberSoft, Hex("996114"), 126f);
            elements.Add(new MultiRoomPrototypeElementReference(
                "startingPosition", startingPosition.transform.parent.gameObject, startingPosition));
            AddStopSessionLink(support, elements);
        }

        private static void PopulateActionReadyScreen(
            Transform content,
            List<MultiRoomPrototypeElementReference> elements)
        {
            CreateLiveRegions(content, out Transform top, out Transform hero, out Transform support);
            AddLiveStats(top, elements);
            AddIntro(hero, elements, "TARGET SPACE", "space1", "Stand outside the space.", 52f, true,
                out TMP_Text areaTitle);
            SetFixedHeight(areaTitle.GetComponent<LayoutElement>(), 112f);
            areaTitle.overflowMode = TextOverflowModes.Overflow;
            elements.Add(new MultiRoomPrototypeElementReference("area", areaTitle.gameObject, areaTitle));

            GameObject startCard = CreateCard("ActionCard", hero, 300f, PrimarySoft, true);
            VerticalLayoutGroup startLayout = startCard.AddComponent<VerticalLayoutGroup>();
            ConfigureVertical(startLayout, new RectOffset(24, 24, 24, 24), 10f, TextAnchor.MiddleCenter);
            CreateCircleMark("ActionIcon", startCard.transform, "S", Primary, Card, 92f);
            TMP_Text instruction = CreateText("Instruction", startCard.transform,
                "Tap the space1 tag before entering.", 27f, Ink, 86f,
                TextAlignmentOptions.Center, FontStyles.Bold);
            instruction.overflowMode = TextOverflowModes.Overflow;
            TMP_Text tag = CreateText("ExpectedTag", startCard.transform, "Expected: NFC 01", 18f, Muted, 36f,
                TextAlignmentOptions.Center);
            elements.Add(new MultiRoomPrototypeElementReference("instruction", instruction.gameObject, instruction));
            elements.Add(new MultiRoomPrototypeElementReference("tag", tag.gameObject, tag));

            GameObject wrongTagHint = CreateCard("WrongTagHint", support, 94f, AmberSoft, true);
            VerticalLayoutGroup wrongTagLayout = wrongTagHint.AddComponent<VerticalLayoutGroup>();
            ConfigureVertical(wrongTagLayout, new RectOffset(18, 18, 14, 14), 0f, TextAnchor.MiddleLeft);
            TMP_Text wrongTagHintText = CreateText("Text", wrongTagHint.transform,
                "Wrong-tag simulation needs another registered space.", 18f, Hex("996114"), 66f,
                TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            elements.Add(new MultiRoomPrototypeElementReference("wrongTagHint", wrongTagHint, wrongTagHintText));
            wrongTagHint.SetActive(false);
            GameObject report = CreateButton("ReportMistakeButton", support, "Report Mistake", RoseSoft, Rose, 72f, 0f);
            elements.Add(ReferenceForButton("reportMistake", report));
            AddStopSessionLink(support, elements);
        }

        private static void PopulateActionActiveScreen(
            Transform content,
            List<MultiRoomPrototypeElementReference> elements)
        {
            CreateLiveRegions(content, out Transform top, out Transform hero, out Transform support);
            AddLiveStats(top, elements);
            AddIntro(hero, elements, "ACTION ACTIVE", "Action in progress",
                "Follow the instructed path, then exit normally.", 48f, true);
            TMP_Text area = CreateText("TargetSpace", hero, "space1", 42f, PrimaryText, 92f,
                TextAlignmentOptions.Center, FontStyles.Bold);
            area.overflowMode = TextOverflowModes.Overflow;
            elements.Add(new MultiRoomPrototypeElementReference("area", area.gameObject, area));
            TMP_Text timer = CreateTimerHero(hero, "00:12", Primary);
            elements.Add(new MultiRoomPrototypeElementReference("timer", timer.transform.parent.gameObject, timer));

            TMP_Text steps = AddDetailCard(support, "ActionSteps",
                "1   Follow the instructed path.\n\n2   Exit the target space normally.\n\n3   Tap the same tag after you are outside.", 248f);
            TMP_Text tag = CreateText("ExpectedTag", support, "Expected: NFC 01", 18f, Muted, 36f,
                TextAlignmentOptions.Center);
            elements.Add(new MultiRoomPrototypeElementReference("instruction", steps.gameObject, steps));
            elements.Add(new MultiRoomPrototypeElementReference("tag", tag.gameObject, tag));
            TMP_Text actionStatus = AddInfoBlock(support, "ACTIVE", "Waiting for completion | the mock action signal is active", Dark,
                Color.white, 98f);
            elements.Add(new MultiRoomPrototypeElementReference(
                "actionStatus", actionStatus.transform.parent.gameObject, actionStatus));
            GameObject report = CreateButton("ReportMistakeButton", support, "Report Mistake", RoseSoft, Rose, 72f, 0f);
            elements.Add(ReferenceForButton("reportMistake", report));
            AddStopSessionLink(support, elements);
        }

        private static void PopulateWrongTagScreen(
            Transform content,
            List<MultiRoomPrototypeElementReference> elements)
        {
            CreateLiveRegions(content, out Transform top, out Transform hero, out Transform support);
            AddLiveStats(top, elements);
            AddIntro(hero, elements, "TARGET SPACE", "space1", "The interrupted action remains unchanged.", 50f,
                true, out TMP_Text area);
            SetFixedHeight(area.GetComponent<LayoutElement>(), 112f);
            area.overflowMode = TextOverflowModes.Overflow;
            elements.Add(new MultiRoomPrototypeElementReference("area", area.gameObject, area));
            TMP_Text detail = AddDetailCard(support, "InterruptedState",
                "Expected space1, detected another configured space. The attempted signal was not counted.", 190f);
            elements.Add(new MultiRoomPrototypeElementReference("detail", detail.gameObject, detail));
        }

        private static void PopulateAmbiguityScreen(
            Transform content,
            List<MultiRoomPrototypeElementReference> elements)
        {
            CreateLiveRegions(content, out Transform top, out Transform hero, out Transform support);
            AddLiveStats(top, elements);
            AddIntro(hero, elements, "DISAMBIGUATION", "Transit-only control",
                "A short check separates the possible causes.", 46f, true, out TMP_Text title);
            ReplaceReference(elements, "title", title);
            AddGraph(hero);
            TMP_Text detail = AddDetailCard(support, "TransitInstructions",
                "Follow the configured transit route to the target doorway, then return.\n\nDo not enter or walk inside the target. Target-space signals remain 0 during this check.", 250f);
            elements.Add(new MultiRoomPrototypeElementReference("detail", detail.gameObject, detail));
            AddStopSessionLink(support, elements);
        }

        private static void PopulateCompleteScreen(
            Transform content,
            List<MultiRoomPrototypeElementReference> elements)
        {
            Transform hero = CreateAdaptiveRegion("StatusHero", content, MultiRoomAdaptiveRegionKind.StatusHero);
            CreateCircleMark("CompleteIcon", hero, "OK", Teal, TealSoft, 124f);
            AddIntro(hero, elements, "SESSION COMPLETE", "Guided detection finished",
                "The prototype stopped its mock timer and mock capture.", 48f, true, out TMP_Text title);
            ReplaceReference(elements, "title", title);

            Transform support = CreateFlowRegion("HeroSupport", content, 14f, TextAnchor.UpperCenter);
            TMP_Text detail = AddDetailCard(support, "SessionSummary",
                "2 rounds | 12 target-space actions\nMock capture saved | no participant or network data was stored.", 194f);
            elements.Add(new MultiRoomPrototypeElementReference("detail", detail.gameObject, detail));
            AddInfoBlock(support, "i",
                "This protocol does not prove that a detected device is a camera or provide a safety guarantee.",
                PrimarySoft, PrimaryText, 116f);
        }

        private static void CreateLiveRegions(
            Transform content,
            out Transform top,
            out Transform hero,
            out Transform support)
        {
            top = CreateFlowRegion("LiveTop", content, 8f, TextAnchor.UpperCenter);
            hero = CreateAdaptiveRegion("LiveHero", content, MultiRoomAdaptiveRegionKind.LiveHero);
            support = CreateFlowRegion("LiveSupport", content, 12f, TextAnchor.UpperCenter);
        }

        private static Transform CreateAdaptiveRegion(
            string name,
            Transform parent,
            MultiRoomAdaptiveRegionKind kind)
        {
            Transform region = CreateFlowRegion(name, parent, 14f, TextAnchor.MiddleCenter);
            region.gameObject.AddComponent<MultiRoomAdaptiveRegion>().Configure(kind);
            return region;
        }

        private static Transform CreateFlowRegion(
            string name,
            Transform parent,
            float spacing,
            TextAnchor alignment)
        {
            GameObject region = CreateUiObject(name, parent, typeof(VerticalLayoutGroup), typeof(LayoutElement));
            ConfigureVertical(region.GetComponent<VerticalLayoutGroup>(), new RectOffset(), spacing, alignment);
            LayoutElement layout = region.GetComponent<LayoutElement>();
            layout.minHeight = 0f;
            layout.preferredHeight = -1f;
            layout.flexibleHeight = 0f;
            return region.transform;
        }

        private static Transform CreateSemanticSection(
            string name,
            Transform parent,
            float spacing,
            TextAnchor alignment)
        {
            Transform section = CreateFlowRegion(name, parent, spacing, alignment);
            section.gameObject.AddComponent<MultiRoomAdaptiveSection>().ConfigureSemanticOnly();
            return section;
        }

        private static MultiRoomAdaptiveSection ConfigureAdaptiveSection(
            GameObject target,
            float minimum,
            float preferred,
            float maximum,
            float weight,
            MultiRoomAdaptiveGrowthStrategy strategy,
            bool collapseOnCompact = false,
            bool resizeChildren = false,
            float childMinimum = 0f,
            float childMaximum = 0f)
        {
            MultiRoomAdaptiveSection section = target.GetComponent<MultiRoomAdaptiveSection>();
            if (section == null)
                section = target.AddComponent<MultiRoomAdaptiveSection>();
            section.Configure(minimum, preferred, maximum, weight, strategy, collapseOnCompact,
                true, resizeChildren, childMinimum, childMaximum);
            return section;
        }

        private static TMP_Text CreateTimerHero(Transform parent, string value, Color foreground)
        {
            GameObject timer = CreateImage("TimerHero", parent, PrimarySoft, false, false, circleSprite);
            Image timerImage = timer.GetComponent<Image>();
            timerImage.preserveAspect = true;
            LayoutElement timerLayout = timer.AddComponent<LayoutElement>();
            SetFixedSize(timerLayout, 280f, 280f);
            timer.AddComponent<ResponsivePreferredSize>().Configure(MultiRoomResponsiveSizeKind.LiveTimer, true);

            GameObject inner = CreateImage("TimerFace", timer.transform, Card, false, false, circleSprite);
            inner.GetComponent<Image>().preserveAspect = true;
            StretchInset(inner.GetComponent<RectTransform>(), 12f);
            TMP_Text timerText = CreateText("Timer", inner.transform, value, 68f, foreground, 120f,
                TextAlignmentOptions.Center, FontStyles.Bold);
            Stretch(timerText.rectTransform);
            return timerText;
        }

        private static void PopulateWelcomeScreen(
            Transform content,
            List<MultiRoomPrototypeElementReference> elements)
        {
            AddWelcomeBranding(content);
            Transform intro = CreateSemanticSection("IntroSection", content, 8f, TextAnchor.UpperLeft);
            TMP_Text eyebrow = CreateText("Eyebrow", intro, "GUIDED USER STUDY", 21f, PrimaryText, 34f,
                TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            TMP_Text title = CreateText("Title", intro, "Check multiple spaces,\none clear step at a time.", 54f, Ink, 142f,
                TextAlignmentOptions.TopLeft, FontStyles.Bold);
            TMP_Text body = CreateText("Body", intro,
                "The app coordinates your movements with a connected Wi-Fi sniffer. Follow each prompt exactly.",
                27f, Muted, 112f, TextAlignmentOptions.TopLeft);
            elements.Add(new MultiRoomPrototypeElementReference("eyebrow", eyebrow.gameObject, eyebrow));
            elements.Add(new MultiRoomPrototypeElementReference("title", title.gameObject, title));
            elements.Add(new MultiRoomPrototypeElementReference("body", body.gameObject, body));

            GameObject map = AddWelcomeMap(content);
            ConfigureAdaptiveSection(map, 320f, 440f, 580f, 3f,
                MultiRoomAdaptiveGrowthStrategy.GrowContainerHeight);
            GameObject disclosure = AddDisclosureCard(content);
            ConfigureAdaptiveSection(disclosure, 268f, 300f, 360f, 1f,
                MultiRoomAdaptiveGrowthStrategy.GrowInternalPadding);
            TMP_Text stop = CreateText("StopSessionNote", content, "You may stop the session at any time.", 20f, Muted, 44f,
                TextAlignmentOptions.Center);
            stop.gameObject.AddComponent<MultiRoomAdaptiveSection>().ConfigureSemanticOnly();
        }

        private static void AddWelcomeBranding(Transform parent)
        {
            GameObject branding = CreateUiObject("BrandingSection", parent,
                typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            SetFixedHeight(branding.GetComponent<LayoutElement>(), 82f);
            ConfigureHorizontal(branding.GetComponent<HorizontalLayoutGroup>(), new RectOffset(), 18f,
                TextAnchor.MiddleLeft);

            GameObject appIcon = CreateImage("AppIcon", branding.transform, Primary, true, false);
            SetFixedSize(appIcon.AddComponent<LayoutElement>(), 72f, 72f);
            TMP_Text appMark = CreateText("AppMark", appIcon.transform, "C", 32f, Color.white, 72f,
                TextAlignmentOptions.Center, FontStyles.Bold);
            Stretch(appMark.rectTransform);

            GameObject brandText = CreateUiObject("BrandText", branding.transform,
                typeof(VerticalLayoutGroup), typeof(LayoutElement));
            brandText.GetComponent<LayoutElement>().flexibleWidth = 1f;
            SetFixedHeight(brandText.GetComponent<LayoutElement>(), 72f);
            ConfigureVertical(brandText.GetComponent<VerticalLayoutGroup>(), new RectOffset(), 0f,
                TextAnchor.MiddleLeft);
            CreateText("Title", brandText.transform, "CamDetect", 31f, Ink, 38f,
                TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            CreateText("Subtitle", brandText.transform, "Multi-room study", 21f, Muted, 28f,
                TextAlignmentOptions.MidlineLeft);
            CreatePill("Badge", branding.transform, "v1 prototype", SafeSoft, Muted, 180f, 46f);
            branding.AddComponent<MultiRoomAdaptiveSection>().ConfigureSemanticOnly();
        }

        private static void PopulateMethodScreen(
            Transform content,
            List<MultiRoomPrototypeElementReference> elements)
        {
            Transform intro = CreateSemanticSection("IntroSection", content, 8f, TextAnchor.UpperLeft);
            TMP_Text eyebrow = CreateText("Eyebrow", intro, "ACTION SIGNAL", 21f, PrimaryText, 34f,
                TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            TMP_Text title = CreateText("Title", intro, "Choose your method", 50f, Ink, 72f,
                TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            TMP_Text body = CreateText("Body", intro, "Use the condition assigned for this study session.", 25f, Muted, 58f,
                TextAlignmentOptions.TopLeft);
            elements.Add(new MultiRoomPrototypeElementReference("eyebrow", eyebrow.gameObject, eyebrow));
            elements.Add(new MultiRoomPrototypeElementReference("title", title.gameObject, title));
            elements.Add(new MultiRoomPrototypeElementReference("body", body.gameObject, body));

            GameObject options = CreateUiObject("MethodOptionsSection", content, typeof(VerticalLayoutGroup), typeof(LayoutElement));
            SetFixedHeight(options.GetComponent<LayoutElement>(), 587f);
            ConfigureVertical(options.GetComponent<VerticalLayoutGroup>(), new RectOffset(), 16f, TextAnchor.UpperCenter);
            AddMethodOption(elements, "ar", options.transform, "AR", "AR + Button",
                "Tap Start Action before entry and\nAction Finished after exit.");
            AddMethodOption(elements, "qr", options.transform, "QR", "QR Code",
                "Scan the assigned space code before\nand after the action.");
            AddMethodOption(elements, "nfc", options.transform, "NFC", "NFC Tag",
                "Tap the assigned space tag before and\nafter the action.");
            ConfigureAdaptiveSection(options, 512f, 587f, 692f, 3f,
                MultiRoomAdaptiveGrowthStrategy.GrowContainerHeight, resizeChildren: true,
                childMinimum: 150f, childMaximum: 220f);

            GameObject preview = CreateBorderedCard("SelectedMethodPreview", content, 300f, Border, PrimarySoft,
                false, out _);
            VerticalLayoutGroup previewLayout = preview.AddComponent<VerticalLayoutGroup>();
            ConfigureVertical(previewLayout, new RectOffset(24, 24, 20, 20), 6f, TextAnchor.MiddleLeft);
            GameObject previewHeader = CreateUiObject("PreviewHeader", preview.transform,
                typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            SetFixedHeight(previewHeader.GetComponent<LayoutElement>(), 60f);
            ConfigureHorizontal(previewHeader.GetComponent<HorizontalLayoutGroup>(), new RectOffset(), 14f,
                TextAnchor.MiddleLeft);
            CreateCircleMark("MethodIcon", previewHeader.transform, "NFC", PrimaryText, Card, 54f);
            TMP_Text previewIcon = previewHeader.transform.Find("MethodIcon/Label").GetComponent<TMP_Text>();
            TMP_Text previewTitle = CreateText("MethodName", previewHeader.transform, "NFC Tag", 25f, Ink, 54f,
                TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            previewTitle.GetComponent<LayoutElement>().flexibleWidth = 1f;
            TMP_Text previewStep1 = CreateText("BeforeStep", preview.transform,
                "1  Before entering  ·  Tap the assigned space tag", 20f, Ink, 50f,
                TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            TMP_Text previewStep2 = CreateText("AfterStep", preview.transform,
                "2  After exiting  ·  Tap the same space tag", 20f, Ink, 50f,
                TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            elements.Add(new MultiRoomPrototypeElementReference("methodPreviewIcon", previewIcon.gameObject, previewIcon));
            elements.Add(new MultiRoomPrototypeElementReference("methodPreviewTitle", previewTitle.gameObject, previewTitle));
            elements.Add(new MultiRoomPrototypeElementReference("methodPreviewStep1", previewStep1.gameObject, previewStep1));
            elements.Add(new MultiRoomPrototypeElementReference("methodPreviewStep2", previewStep2.gameObject, previewStep2));
            ConfigureAdaptiveSection(preview, 220f, 300f, 380f, 1f,
                MultiRoomAdaptiveGrowthStrategy.GrowInternalPadding);

            GameObject callout = AddOneActionCallout(content);
            callout.AddComponent<MultiRoomAdaptiveSection>().ConfigureSemanticOnly();
        }

        private static void PopulateSpaceCountScreen(
            Transform content,
            List<MultiRoomPrototypeElementReference> elements)
        {
            Transform intro = CreateSemanticSection("IntroSection", content, 8f, TextAnchor.UpperLeft);
            AddIntro(intro, elements, "SPACE SETUP", "How many spaces will you map?",
                "Include target spaces and any hallway or pass-through space needed to describe movement during the study.");

            GameObject hero = CreateCard("CountHeroCard", content, 360f, Card, true);
            VerticalLayoutGroup heroLayout = hero.AddComponent<VerticalLayoutGroup>();
            ConfigureVertical(heroLayout, new RectOffset(24, 24, 24, 24), 8f, TextAnchor.MiddleCenter);
            CreateText("CountLabel", hero.transform, "SPACES TO MAP", 19f, PrimaryText, 34f,
                TextAlignmentOptions.Center, FontStyles.Bold);
            GameObject counter = CreateUiObject("SpaceCountControls", hero.transform,
                typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            SetFixedHeight(counter.GetComponent<LayoutElement>(), 132f);
            ConfigureHorizontal(counter.GetComponent<HorizontalLayoutGroup>(), new RectOffset(), 18f,
                TextAnchor.MiddleCenter);
            GameObject minus = CreateButton("SpaceCountMinusButton", counter.transform, "−", SafeSoft, Ink, 104f, 104f);
            TMP_InputField countInput = CreateInputField("SpaceCountInput", counter.transform, "5", "Space count");
            LayoutElement countLayout = countInput.GetComponent<LayoutElement>();
            countLayout.minWidth = 240f;
            countLayout.preferredWidth = 240f;
            countLayout.flexibleWidth = 1f;
            SetFixedHeight(countLayout, 132f);
            countInput.contentType = TMP_InputField.ContentType.IntegerNumber;
            countInput.keyboardType = TouchScreenKeyboardType.NumberPad;
            countInput.characterLimit = 2;
            countInput.textComponent.alignment = TextAlignmentOptions.Center;
            countInput.textComponent.fontSize = 88f;
            countInput.textComponent.GetComponent<ResponsiveTypography>().Configure(88f);
            GameObject plus = CreateButton("SpaceCountPlusButton", counter.transform, "+", SafeSoft, Ink, 104f, 104f);
            elements.Add(ReferenceForButton("minus", minus));
            elements.Add(new MultiRoomPrototypeElementReference("countInput", countInput.gameObject, input: countInput));
            elements.Add(ReferenceForButton("plus", plus));
            CreateText("CountRange", hero.transform, "Minimum 1  ·  Maximum 20", 19f, Muted, 32f,
                TextAlignmentOptions.Center);
            TMP_Text countValidation = CreateText("CountValidation", hero.transform, "Choose between 1 and 20 spaces.",
                20f, Muted, 44f, TextAlignmentOptions.Center);
            elements.Add(new MultiRoomPrototypeElementReference("validation", countValidation.gameObject, countValidation));
            ConfigureAdaptiveSection(hero, 320f, 400f, 480f, 3f,
                MultiRoomAdaptiveGrowthStrategy.GrowInternalPadding);

            GameObject preview = CreateCard("GeneratedSpacesPreview", content, 320f, SafeSoft, true);
            VerticalLayoutGroup previewLayout = preview.AddComponent<VerticalLayoutGroup>();
            ConfigureVertical(previewLayout, new RectOffset(24, 24, 20, 20), 12f, TextAnchor.MiddleCenter);
            GameObject previewHeader = CreateUiObject("PreviewHeader", preview.transform,
                typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            SetFixedHeight(previewHeader.GetComponent<LayoutElement>(), 52f);
            ConfigureHorizontal(previewHeader.GetComponent<HorizontalLayoutGroup>(), new RectOffset(), 12f,
                TextAnchor.MiddleLeft);
            TMP_Text previewTitle = CreateText("Title", previewHeader.transform, "Generated space names", 22f, Ink, 52f,
                TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            previewTitle.GetComponent<LayoutElement>().flexibleWidth = 1f;

            GameObject grid = CreateUiObject("SpaceChipGrid", preview.transform,
                typeof(GridLayoutGroup), typeof(LayoutElement), typeof(MultiRoomResponsiveSpaceGrid));
            GridLayoutGroup gridLayout = grid.GetComponent<GridLayoutGroup>();
            gridLayout.padding = new RectOffset();
            gridLayout.startCorner = GridLayoutGroup.Corner.UpperLeft;
            gridLayout.startAxis = GridLayoutGroup.Axis.Horizontal;
            grid.GetComponent<MultiRoomResponsiveSpaceGrid>().Configure(58f, 10f);
            var chipLabels = new List<TMP_Text>();
            for (int index = 1; index <= 6; index++)
            {
                GameObject chip = CreatePill($"Space{index}Chip", grid.transform, $"space{index}", Card,
                    PrimaryText, 0f, 58f);
                chip.GetComponent<LayoutElement>().flexibleWidth = 1f;
                chipLabels.Add(chip.GetComponentInChildren<TMP_Text>());
            }
            GameObject morePill = CreatePill("MoreSpacesChip", grid.transform, "+ 0 more", PrimarySoft,
                PrimaryText, 0f, 58f);
            morePill.GetComponent<LayoutElement>().flexibleWidth = 1f;
            TMP_Text moreLabel = morePill.GetComponentInChildren<TMP_Text>();
            GameObject empty = CreateText("EmptyState", preview.transform,
                "Enter a valid count to preview generated names.", 20f, Muted, 52f,
                TextAlignmentOptions.Center).gameObject;
            MultiRoomSpaceChipPreview chipPreview = preview.AddComponent<MultiRoomSpaceChipPreview>();
            chipPreview.Configure(chipLabels, moreLabel, empty);
            elements.Add(new MultiRoomPrototypeElementReference("preview", preview));
            ConfigureAdaptiveSection(preview, 310f, 340f, 380f, 1.5f,
                MultiRoomAdaptiveGrowthStrategy.GrowContainerHeight);

            TMP_Text guidance = AddInfoBlock(content, "NEXT", "You will name, assign a role, and register each space on the next screen.",
                PrimarySoft, PrimaryText, 112f);
            guidance.transform.parent.name = "GuidanceCard";
            guidance.transform.parent.gameObject.AddComponent<MultiRoomAdaptiveSection>().ConfigureSemanticOnly();
        }

        private static void PopulateRegistrationScreen(
            Transform content,
            List<MultiRoomPrototypeElementReference> elements)
        {
            Transform intro = CreateSemanticSection("IntroSection", content, 8f, TextAnchor.UpperLeft);
            AddIntro(intro, elements, "NFC SPACE SETUP", "Register space 1 of 5",
                "Register this space's assigned action source, then save it.", 44f, out TMP_Text registrationTitle);
            ReplaceReference(elements, "title", registrationTitle);

            Transform configuration = CreateSemanticSection("SpaceConfigurationSection", content, 10f, TextAnchor.UpperLeft);
            CreateText("SpaceNameLabel", configuration, "Space name", 20f, Muted, 34f,
                TextAlignmentOptions.Left, FontStyles.Bold);
            TMP_InputField input = CreateInputField("SpaceNameInput", configuration, "space1", "Space name");
            elements.Add(new MultiRoomPrototypeElementReference("spaceInput", input.gameObject, input: input));
            CreateText("SpaceRoleLabel", configuration, "Space role", 20f, Muted, 34f,
                TextAlignmentOptions.Left, FontStyles.Bold);
            GameObject roles = CreateUiObject("RoleSelector", configuration,
                typeof(VerticalLayoutGroup), typeof(LayoutElement));
            ConfigureVertical(roles.GetComponent<VerticalLayoutGroup>(), new RectOffset(), 10f, TextAnchor.UpperCenter);
            SetFixedHeight(roles.GetComponent<LayoutElement>(), 206f);
            AddOption(elements, "regularRole", roles.transform, "Regular / target-capable space",
                "May be selected as a Region of Interest", 98f);
            AddOption(elements, "transitRole", roles.transform, "Pass-through space",
                "Shown as Safe / Transit graph context", 98f);

            GameObject hero = CreateBorderedCard("RegistrationHeroCard", content, 360f, Hex("DAD4FF"), PrimarySoft,
                false, out _);
            VerticalLayoutGroup heroLayout = hero.AddComponent<VerticalLayoutGroup>();
            ConfigureVertical(heroLayout, new RectOffset(24, 24, 8, 8), 2f, TextAnchor.MiddleCenter);
            CreateCircleMark("MethodIcon", hero.transform, "NFC", PrimaryText, Card, 88f);
            TMP_Text methodIcon = hero.transform.Find("MethodIcon/Label").GetComponent<TMP_Text>();
            TMP_Text status = CreateText("RegistrationStatus", hero.transform, "Ready to register", 19f, PrimaryText,
                22f, TextAlignmentOptions.Center, FontStyles.Bold);
            TMP_Text areaName = CreateText("RegisteredSpaceName", hero.transform, "space1", 28f, Ink, 32f,
                TextAlignmentOptions.Center, FontStyles.Bold);
            TMP_Text instruction = CreateText("RegistrationInstruction", hero.transform,
                "Hold the phone near the tag assigned to this space.", 18f, Ink, 38f, TextAlignmentOptions.Center);
            TMP_Text identifier = CreateText("RegistrationIdentifier", hero.transform, "No tag assigned", 18f, Muted,
                22f, TextAlignmentOptions.Center);
            GameObject badge = CreatePill("RegistrationBadge", hero.transform, "WAITING FOR MOCK TAG", Card,
                PrimaryText, 300f, 32f);
            TMP_Text badgeText = badge.GetComponentInChildren<TMP_Text>();
            elements.Add(new MultiRoomPrototypeElementReference("registrationIcon", methodIcon.gameObject, methodIcon));
            elements.Add(new MultiRoomPrototypeElementReference("detail", status.gameObject, status));
            elements.Add(new MultiRoomPrototypeElementReference("registrationName", areaName.gameObject, areaName));
            elements.Add(new MultiRoomPrototypeElementReference("registrationInstruction", instruction.gameObject, instruction));
            elements.Add(new MultiRoomPrototypeElementReference("registrationIdentifier", identifier.gameObject, identifier));
            elements.Add(new MultiRoomPrototypeElementReference("registrationBadge", badge, badgeText));
            ConfigureAdaptiveSection(hero, 260f, 360f, 500f, 4f,
                MultiRoomAdaptiveGrowthStrategy.GrowInternalPadding);

            TMP_Text guidance = AddInfoBlock(content, "HOW IT WORKS",
                "Place the physical tag near the entrance to this space so participants can reach it immediately before entering and immediately after leaving.",
                SafeSoft, Muted, 112f);
            guidance.transform.parent.name = "RegistrationGuidance";
            ConfigureAdaptiveSection(guidance.transform.parent.gameObject, 112f, 150f, 190f, 1f,
                MultiRoomAdaptiveGrowthStrategy.GrowInternalPadding);
        }

        private static void AddMethodOption(
            List<MultiRoomPrototypeElementReference> elements,
            string id,
            Transform parent,
            string iconLabel,
            string title,
            string description)
        {
            GameObject root = CreateBorderedCard(id + "Option", parent, 196f, Border, Card, true, out Image fill);
            Button button = root.AddComponent<Button>();
            button.targetGraphic = root.GetComponent<Image>();
            HorizontalLayoutGroup row = root.AddComponent<HorizontalLayoutGroup>();
            ConfigureHorizontal(row, new RectOffset(22, 22, 16, 16), 20f, TextAnchor.MiddleLeft);

            GameObject icon = CreateImage("Icon", root.transform, id == "nfc" ? PrimarySoft : SafeSoft, true, false);
            SetFixedSize(icon.AddComponent<LayoutElement>(), 72f, 72f);
            TMP_Text iconText = CreateText("IconLabel", icon.transform, iconLabel, iconLabel.Length > 2 ? 17f : 22f,
                id == "nfc" ? PrimaryText : Muted, 72f, TextAlignmentOptions.Center, FontStyles.Bold);
            Stretch(iconText.rectTransform);

            GameObject copy = CreateUiObject("Copy", root.transform, typeof(VerticalLayoutGroup), typeof(LayoutElement));
            LayoutElement copyLayout = copy.GetComponent<LayoutElement>();
            copyLayout.flexibleWidth = 1f;
            SetFixedHeight(copyLayout, 126f);
            ConfigureVertical(copy.GetComponent<VerticalLayoutGroup>(), new RectOffset(), 2f, TextAnchor.MiddleLeft);
            TMP_Text titleText = CreateText("Title", copy.transform, title, 27f, Ink, 36f,
                TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            CreateText("Description", copy.transform, description, 20f, Muted, 58f, TextAlignmentOptions.TopLeft);
            TMP_Text selectedCaption = CreateText("SelectedCaption", copy.transform, "Selected", 18f, PrimaryText, 24f,
                TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            selectedCaption.gameObject.SetActive(false);

            GameObject radio = CreateImage("Selection", root.transform, Border, false, false, circleSprite);
            SetFixedSize(radio.AddComponent<LayoutElement>(), 52f, 52f);
            GameObject radioFill = CreateImage("SelectionFill", radio.transform, Card, false, false, circleSprite);
            StretchInset(radioFill.GetComponent<RectTransform>(), 2f);
            GameObject dot = CreateImage("SelectedDot", radio.transform, Primary, false, false, circleSprite);
            RectTransform dotRect = dot.GetComponent<RectTransform>();
            SetCenteredSize(dotRect, 28f, 28f);
            dot.SetActive(false);

            elements.Add(new MultiRoomPrototypeElementReference(
                id,
                root,
                titleText,
                button,
                root.GetComponent<Image>(),
                fill,
                dot,
                selectedCaption));
        }

        private static GameObject AddOneActionCallout(Transform parent)
        {
            GameObject callout = CreateBorderedCard("OneActionCallout", parent, 98f, Hex("DAD4FF"), PrimarySoft,
                false, out _);
            HorizontalLayoutGroup row = callout.AddComponent<HorizontalLayoutGroup>();
            ConfigureHorizontal(row, new RectOffset(20, 20, 18, 18), 16f, TextAnchor.MiddleLeft);
            CreateCircleMark("InfoIcon", callout.transform, "i", PrimaryText, Card, 42f);
            TMP_Text label = CreateText("Label", callout.transform,
                "Only one target-space action can be active at a time.", 20f, PrimaryText, 58f,
                TextAlignmentOptions.MidlineLeft);
            label.GetComponent<LayoutElement>().flexibleWidth = 1f;
            return callout;
        }

        private static GameObject AddDisclosureCard(Transform parent)
        {
            GameObject card = CreateBorderedCard("DisclosureCard", parent, 268f, Border, Hex("F5F6FA"), false, out _);
            VerticalLayoutGroup layout = card.AddComponent<VerticalLayoutGroup>();
            ConfigureVertical(layout, new RectOffset(24, 24, 22, 22), 12f, TextAnchor.UpperLeft);
            AddDisclosureRow(card.transform, "i", "Records", "Action timing and pseudonymized Wi-Fi metadata");
            AddDisclosureRow(card.transform, "-", "Does not require", "Names, address, audio, or video");
            return card;
        }

        private static void AddDisclosureRow(Transform parent, string iconLabel, string title, string body)
        {
            GameObject row = CreateUiObject(title.Replace(" ", string.Empty) + "Row", parent,
                typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            SetFixedHeight(row.GetComponent<LayoutElement>(), 106f);
            ConfigureHorizontal(row.GetComponent<HorizontalLayoutGroup>(), new RectOffset(), 16f, TextAnchor.MiddleLeft);
            CreateCircleMark("Icon", row.transform, iconLabel, PrimaryText, Card, 44f);

            GameObject copy = CreateUiObject("Copy", row.transform, typeof(VerticalLayoutGroup), typeof(LayoutElement));
            LayoutElement copyLayout = copy.GetComponent<LayoutElement>();
            copyLayout.flexibleWidth = 1f;
            SetFixedHeight(copyLayout, 92f);
            ConfigureVertical(copy.GetComponent<VerticalLayoutGroup>(), new RectOffset(), 2f, TextAnchor.MiddleLeft);
            CreateText("Title", copy.transform, title, 23f, Ink, 36f, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            CreateText("Body", copy.transform, body, 19f, Muted, 52f, TextAlignmentOptions.TopLeft);
        }

        private static void AddIntro(
            Transform parent,
            List<MultiRoomPrototypeElementReference> elements,
            string eyebrow,
            string title,
            string body,
            float titleSize = 46f,
            bool centered = false)
        {
            AddIntro(parent, elements, eyebrow, title, body, titleSize, centered, out _);
        }

        private static void AddIntro(
            Transform parent,
            List<MultiRoomPrototypeElementReference> elements,
            string eyebrow,
            string title,
            string body,
            float titleSize,
            out TMP_Text titleText)
        {
            AddIntro(parent, elements, eyebrow, title, body, titleSize, false, out titleText);
        }

        private static void AddIntro(
            Transform parent,
            List<MultiRoomPrototypeElementReference> elements,
            string eyebrow,
            string title,
            string body,
            float titleSize,
            bool centered,
            out TMP_Text titleText)
        {
            TextAlignmentOptions alignment = centered ? TextAlignmentOptions.Center : TextAlignmentOptions.Left;
            TMP_Text eyebrowText = CreateText("Eyebrow", parent, eyebrow, 19f, PrimaryText, 34f, alignment, FontStyles.Bold);
            titleText = CreateText("Title", parent, title, titleSize, Ink, title.Contains("\n") ? 128f : 74f, alignment, FontStyles.Bold);
            TMP_Text bodyText = CreateText("Body", parent, body, 23f, Muted, 92f, alignment);
            elements.Add(new MultiRoomPrototypeElementReference("title", titleText.gameObject, titleText));
            elements.Add(new MultiRoomPrototypeElementReference("body", bodyText.gameObject, bodyText));
            elements.Add(new MultiRoomPrototypeElementReference("eyebrow", eyebrowText.gameObject, eyebrowText));
        }

        private static void AddLiveStats(Transform parent, List<MultiRoomPrototypeElementReference> elements)
        {
            GameObject row = CreateUiObject("LiveStats", parent, typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            SetFixedHeight(row.GetComponent<LayoutElement>(), 70f);
            HorizontalLayoutGroup layout = row.GetComponent<HorizontalLayoutGroup>();
            ConfigureHorizontal(layout, new RectOffset(), 8f, TextAnchor.MiddleCenter);
            AddStat("Round", "ROUND 1 OF 2", "round");
            AddStat("Repetition", "REPETITION 1 OF 4", "repetition");
            AddStat("Action", "ACTION 1 OF 12", "actionCount");

            void AddStat(string name, string value, string id)
            {
                GameObject pill = CreatePill(name, row.transform, value, SafeSoft, Muted, 0f);
                pill.GetComponent<LayoutElement>().flexibleWidth = 1f;
                TMP_Text label = pill.GetComponentInChildren<TMP_Text>();
                elements.Add(new MultiRoomPrototypeElementReference(id, pill, label, image: pill.GetComponent<Image>()));
            }
        }

        private static void AddOption(
            List<MultiRoomPrototypeElementReference> elements,
            string id,
            Transform parent,
            string title,
            string description,
            float height = 132f)
        {
            GameObject option = CreateOptionCard(id + "Option", parent, title, description, out Button button, out TMP_Text titleText, height);
            elements.Add(new MultiRoomPrototypeElementReference(id, option, titleText, button, option.GetComponent<Image>()));
        }

        private static GameObject CreateOptionCard(
            string name,
            Transform parent,
            string title,
            string description,
            out Button button,
            out TMP_Text titleText,
            float height)
        {
            GameObject root = CreateCard(name, parent, height, Card, true);
            button = root.AddComponent<Button>();
            button.targetGraphic = root.GetComponent<Image>();
            VerticalLayoutGroup layout = root.AddComponent<VerticalLayoutGroup>();
            ConfigureVertical(layout, new RectOffset(24, 24, 18, 18), 4f, TextAnchor.MiddleLeft);
            titleText = CreateText("Title", root.transform, title, 26f, Ink, 40f, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            CreateText("Description", root.transform, description, 19f, Muted, height - 76f, TextAlignmentOptions.TopLeft);
            return root;
        }

        private static GameObject AddWelcomeMap(Transform parent)
        {
            GameObject map = CreateBorderedCard("SpaceMapHero", parent, 420f, Hex("D6D9EA"), Hex("F0F2FF"),
                false, out _);

            CreateMapLine("Space1Space2", map.transform, new Vector2(0.40f, 0.70f), new Vector2(0.50f, 0.70f), 10f);
            CreateMapLine("Space1Space3", map.transform, new Vector2(0.18f, 0.43f), new Vector2(0.18f, 0.55f), 10f);
            CreateMapLine("Space2Space4", map.transform, new Vector2(0.51f, 0.43f), new Vector2(0.51f, 0.55f), 10f);
            CreateMapLine("Space4Space5", map.transform, new Vector2(0.62f, 0.27f), new Vector2(0.69f, 0.27f), 10f);

            CreateMapArea("Space1", map.transform, "space1", new Vector2(0.04f, 0.52f), new Vector2(0.40f, 0.90f),
                Hex("D9D3FF"), Ink);
            CreateMapArea("Space2", map.transform, "space2", new Vector2(0.45f, 0.52f), new Vector2(0.96f, 0.90f),
                Hex("FFEBCB"), Ink);
            CreateMapArea("Space3", map.transform, "space3", new Vector2(0.04f, 0.10f), new Vector2(0.30f, 0.43f),
                Hex("E3E6ED"), Ink);
            CreateMapArea("Space4", map.transform, "space4", new Vector2(0.34f, 0.10f), new Vector2(0.62f, 0.43f),
                Hex("FFDDE2"), Ink);
            CreateMapArea("Space5", map.transform, "space5", new Vector2(0.68f, 0.10f), new Vector2(0.96f, 0.43f),
                Hex("D8F2EB"), Ink);
            return map;
        }

        private static void CreateMapLine(
            string name,
            Transform parent,
            Vector2 startAnchor,
            Vector2 endAnchor,
            float thickness)
        {
            GameObject line = CreateImage(name, parent, Hex("8189A6"), true, false);
            RectTransform rect = line.GetComponent<RectTransform>();
            rect.anchorMin = Vector2.Min(startAnchor, endAnchor);
            rect.anchorMax = Vector2.Max(startAnchor, endAnchor);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = Mathf.Approximately(startAnchor.x, endAnchor.x)
                ? new Vector2(thickness, 0f)
                : new Vector2(0f, thickness);
        }

        private static void CreateMapArea(
            string name,
            Transform parent,
            string label,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Color background,
            Color foreground)
        {
            GameObject area = CreateImage(name, parent, background, true, false);
            RectTransform rect = area.GetComponent<RectTransform>();
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.offsetMin = new Vector2(8f, 8f);
            rect.offsetMax = new Vector2(-8f, -8f);
            float referenceWidth = Mathf.Max(1f, (anchorMax.x - anchorMin.x) * 960f - 16f);
            float referenceHeight = Mathf.Max(1f, (anchorMax.y - anchorMin.y) * 420f - 16f);
            area.AddComponent<MultiRoomMapNodeAspect>().Configure(
                anchorMin, anchorMax, referenceWidth / referenceHeight);
            TMP_Text text = CreateText("Label", area.transform, label, 22f, foreground, 60f,
                TextAlignmentOptions.Center, FontStyles.Bold);
            Stretch(text.rectTransform);
        }

        private static void AddGraph(Transform parent)
        {
            GameObject graph = CreateCard("AreaGraph", parent, 188f, SafeSoft, true);
            graph.AddComponent<ResponsivePreferredSize>().Configure(MultiRoomResponsiveSizeKind.Graph);
            VerticalLayoutGroup layout = graph.AddComponent<VerticalLayoutGroup>();
            ConfigureVertical(layout, new RectOffset(18, 18, 18, 18), 10f, TextAnchor.MiddleCenter);
            CreateChipRow(graph.transform, ("1", Primary, Color.white), ("2", Amber, Color.white), ("3", Teal, Color.white));
            CreateChipRow(graph.transform, ("4", Safe, Color.white), ("5", Primary, Color.white));
        }

        private static void CreateChipRow(Transform parent, params (string, Color, Color)[] chips)
        {
            GameObject row = CreateUiObject("ChipRow", parent, typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            SetFixedHeight(row.GetComponent<LayoutElement>(), 92f);
            HorizontalLayoutGroup rowLayout = row.GetComponent<HorizontalLayoutGroup>();
            ConfigureHorizontal(rowLayout, new RectOffset(), 10f, TextAnchor.MiddleCenter);
            foreach ((string label, Color background, Color foreground) in chips)
            {
                GameObject chip = CreatePill(label, row.transform, label, background, foreground, 0f);
                chip.GetComponent<LayoutElement>().flexibleWidth = 1f;
            }
        }

        private static void AddSpaceChipRow(
            Transform parent,
            List<TMP_Text> labels,
            int first,
            int last)
        {
            GameObject row = CreateUiObject($"SpaceChipRow{first}", parent,
                typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            SetFixedHeight(row.GetComponent<LayoutElement>(), 64f);
            ConfigureHorizontal(row.GetComponent<HorizontalLayoutGroup>(), new RectOffset(), 10f,
                TextAnchor.MiddleCenter);
            for (int index = first; index <= last; index++)
            {
                GameObject chip = CreatePill($"Space{index}Chip", row.transform, $"space{index}", Card,
                    PrimaryText, 0f, 58f);
                chip.GetComponent<LayoutElement>().flexibleWidth = 1f;
                labels.Add(chip.GetComponentInChildren<TMP_Text>());
            }
        }

        private static void AddConnectionDiagram(Transform parent)
        {
            GameObject card = CreateCard("ConnectionDiagram", parent, 188f, PrimarySoft, true);
            HorizontalLayoutGroup layout = card.AddComponent<HorizontalLayoutGroup>();
            ConfigureHorizontal(layout, new RectOffset(28, 28, 28, 28), 16f, TextAnchor.MiddleCenter);
            CreateCircleMark("Phone", card.transform, "P", Primary, Card, 76f);
            TMP_Text link = CreateText("Link", card.transform, "--  RFCOMM  --", 19f, PrimaryText, 56f, TextAlignmentOptions.Center, FontStyles.Bold);
            link.GetComponent<LayoutElement>().flexibleWidth = 1f;
            CreateCircleMark("Detector", card.transform, "RPi", Primary, Card, 76f);
        }

        private static TMP_Text AddDetailCard(Transform parent, string name, string value, float height)
        {
            GameObject card = CreateCard(name, parent, height, Card, true);
            VerticalLayoutGroup layout = card.AddComponent<VerticalLayoutGroup>();
            ConfigureVertical(layout, new RectOffset(24, 24, 22, 22), 0f, TextAnchor.UpperLeft);
            return CreateText("Detail", card.transform, value, 22f, Ink, height - 44f, TextAlignmentOptions.TopLeft);
        }

        private static TMP_Text AddInfoBlock(
            Transform parent,
            string heading,
            string body,
            Color background,
            Color foreground,
            float height)
        {
            GameObject card = CreateCard("InformationCard", parent, height, background, true);
            VerticalLayoutGroup layout = card.AddComponent<VerticalLayoutGroup>();
            ConfigureVertical(layout, new RectOffset(22, 22, 16, 16), 4f, TextAnchor.MiddleLeft);
            CreateText("Heading", card.transform, heading, 19f, foreground, 30f, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            return CreateText("Body", card.transform, body, 19f, foreground, height - 66f, TextAlignmentOptions.TopLeft);
        }

        private static void AddNotice(Transform parent, List<MultiRoomPrototypeElementReference> elements)
        {
            GameObject notice = CreateCard("Notice", parent, 88f, PrimarySoft, true);
            VerticalLayoutGroup layout = notice.AddComponent<VerticalLayoutGroup>();
            ConfigureVertical(layout, new RectOffset(18, 18, 14, 14), 0f, TextAnchor.MiddleLeft);
            TMP_Text text = CreateText("NoticeText", notice.transform, string.Empty, 18f, PrimaryText, 60f, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            notice.AddComponent<MultiRoomAdaptiveSection>().ConfigureSemanticOnly();
            elements.Add(new MultiRoomPrototypeElementReference("notice", notice, text));
            notice.SetActive(false);
        }

        private static void AddStopSessionLink(Transform parent, List<MultiRoomPrototypeElementReference> elements)
        {
            GameObject button = CreateButton("StopSessionButton", parent, "Stop session", Color.clear, Muted, 54f, 210f);
            elements.Add(ReferenceForButton("stopSession", button));
        }

        private static TMP_InputField CreateInputField(Transform parent, string value)
        {
            return CreateInputField("InputField", parent, value, "Space name");
        }

        private static TMP_InputField CreateInputField(string name, Transform parent, string value, string placeholderValue = "Space name")
        {
            GameObject root = CreateImage(name, parent, Card, true, true);
            SetFixedHeight(root.AddComponent<LayoutElement>(), 86f);
            TMP_InputField input = root.AddComponent<TMP_InputField>();

            GameObject viewport = CreateUiObject("TextArea", root.transform, typeof(RectMask2D));
            RectTransform viewportRect = viewport.GetComponent<RectTransform>();
            Stretch(viewportRect);
            viewportRect.offsetMin = new Vector2(22f, 10f);
            viewportRect.offsetMax = new Vector2(-22f, -10f);

            TMP_Text placeholder = CreateText("Placeholder", viewport.transform, placeholderValue, 23f, Muted, 66f, TextAlignmentOptions.MidlineLeft);
            Stretch(placeholder.rectTransform);
            TMP_Text text = CreateText("Text", viewport.transform, value, 24f, Ink, 66f, TextAlignmentOptions.MidlineLeft);
            Stretch(text.rectTransform);

            input.textViewport = viewportRect;
            input.textComponent = text;
            input.placeholder = placeholder;
            input.text = value;
            input.lineType = TMP_InputField.LineType.SingleLine;
            return input;
        }

        private static GameObject CreateModalLayer(
            Transform parent,
            out TMP_Text title,
            out TMP_Text body,
            out Button primary,
            out TMP_Text primaryLabel,
            out Button secondary,
            out TMP_Text secondaryLabel)
        {
            GameObject layer = CreateImage("ModalLayer", parent, new Color(0.07f, 0.08f, 0.15f, 0.48f), false, true);
            Stretch(layer.GetComponent<RectTransform>());
            LayoutElement ignore = layer.AddComponent<LayoutElement>();
            ignore.ignoreLayout = true;

            GameObject modal = CreateCard("ConfirmationRecoveryModal", layer.transform, 520f, Card, true);
            RectTransform modalRect = modal.GetComponent<RectTransform>();
            modalRect.anchorMin = new Vector2(0f, 0f);
            modalRect.anchorMax = new Vector2(1f, 0f);
            modalRect.pivot = new Vector2(0.5f, 0f);
            modalRect.offsetMin = new Vector2(8f, 8f);
            modalRect.offsetMax = new Vector2(-8f, 528f);
            VerticalLayoutGroup layout = modal.AddComponent<VerticalLayoutGroup>();
            ConfigureVertical(layout, new RectOffset(30, 30, 30, 30), 14f, TextAnchor.UpperCenter);

            CreateCircleMark("WarningIcon", modal.transform, "!", Rose, RoseSoft, 72f);
            CreateText("Eyebrow", modal.transform, "WRONG SPACE TAG", 18f, Rose, 28f, TextAlignmentOptions.Center, FontStyles.Bold);
            title = CreateText("Title", modal.transform, "Unexpected space tag detected", 34f, Ink, 60f, TextAlignmentOptions.Center, FontStyles.Bold);
            body = CreateText("Body", modal.transform, "Expected and detected details", 21f, Muted, 150f, TextAlignmentOptions.TopLeft);
            GameObject primaryObject = CreateButton("PrimaryButton", modal.transform, "Try expected tag again", Primary, Color.white, 76f, 0f);
            primary = primaryObject.GetComponent<Button>();
            primaryLabel = primaryObject.GetComponentInChildren<TMP_Text>();
            GameObject secondaryObject = CreateButton("SecondaryButton", modal.transform, "Report mistake & restart step", RoseSoft, Rose, 76f, 0f);
            secondary = secondaryObject.GetComponent<Button>();
            secondaryLabel = secondaryObject.GetComponentInChildren<TMP_Text>();
            return layer;
        }

        private static GameObject CreateStack(string name, Transform parent, float spacing)
        {
            GameObject stack = CreateUiObject(name, parent, typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            VerticalLayoutGroup layout = stack.GetComponent<VerticalLayoutGroup>();
            ConfigureVertical(layout, new RectOffset(), spacing, TextAnchor.UpperCenter);
            ContentSizeFitter fitter = stack.GetComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            return stack;
        }

        private static GameObject CreateCard(string name, Transform parent, float height, Color color, bool raycast)
        {
            GameObject root = CreateImage(name, parent, color, true, raycast);
            SetFixedHeight(root.AddComponent<LayoutElement>(), height);
            return root;
        }

        private static GameObject CreateBorderedCard(
            string name,
            Transform parent,
            float height,
            Color border,
            Color fillColor,
            bool raycast,
            out Image fillImage)
        {
            GameObject root = CreateImage(name, parent, border, true, raycast);
            SetFixedHeight(root.AddComponent<LayoutElement>(), height);
            GameObject fill = CreateImage("Fill", root.transform, fillColor, true, false);
            StretchInset(fill.GetComponent<RectTransform>(), 2f);
            LayoutElement ignore = fill.AddComponent<LayoutElement>();
            ignore.ignoreLayout = true;
            fillImage = fill.GetComponent<Image>();
            return root;
        }

        private static GameObject CreatePill(
            string name,
            Transform parent,
            string label,
            Color background,
            Color foreground,
            float width,
            float height = 52f)
        {
            GameObject pill = CreateImage(name, parent, background, true, false);
            LayoutElement layout = pill.AddComponent<LayoutElement>();
            layout.minWidth = width;
            layout.preferredWidth = width;
            layout.flexibleWidth = 0f;
            SetFixedHeight(layout, height);
            TMP_Text text = CreateText("Label", pill.transform, label, 17f, foreground, height, TextAlignmentOptions.Center, FontStyles.Bold);
            Stretch(text.rectTransform);
            return pill;
        }

        private static void CreateCircleMark(
            string name,
            Transform parent,
            string label,
            Color foreground,
            Color background,
            float size)
        {
            GameObject circle = CreateImage(name, parent, background, false, false, circleSprite);
            RectTransform circleRect = circle.GetComponent<RectTransform>();
            circleRect.anchorMin = new Vector2(0.5f, 0.5f);
            circleRect.anchorMax = new Vector2(0.5f, 0.5f);
            circleRect.sizeDelta = new Vector2(size, size);
            circle.GetComponent<Image>().preserveAspect = true;
            LayoutElement layout = circle.AddComponent<LayoutElement>();
            layout.minWidth = size;
            layout.preferredWidth = size;
            layout.flexibleWidth = 0f;
            SetFixedHeight(layout, size);
            TMP_Text text = CreateText("Label", circle.transform, label, Mathf.Min(30f, size * 0.38f), foreground, size, TextAlignmentOptions.Center, FontStyles.Bold);
            Stretch(text.rectTransform);
        }

        private static GameObject CreateButton(
            string name,
            Transform parent,
            string label,
            Color background,
            Color foreground,
            float height,
            float width)
        {
            GameObject root = CreateImage(name, parent, background, true, true);
            Button button = root.AddComponent<Button>();
            button.targetGraphic = root.GetComponent<Image>();
            ColorBlock colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(0.96f, 0.96f, 1f, 1f);
            colors.pressedColor = new Color(0.84f, 0.82f, 0.98f, 1f);
            colors.selectedColor = colors.highlightedColor;
            colors.disabledColor = new Color(0.78f, 0.79f, 0.84f, 0.55f);
            button.colors = colors;

            LayoutElement layout = root.AddComponent<LayoutElement>();
            layout.minWidth = width;
            layout.preferredWidth = width;
            layout.flexibleWidth = width <= 0f ? 1f : 0f;
            SetFixedHeight(layout, height);

            TMP_Text text = CreateText("Label", root.transform, label, 23f, foreground, height, TextAlignmentOptions.Center, FontStyles.Bold);
            Stretch(text.rectTransform);
            return root;
        }

        private static TMP_Text CreateText(
            string name,
            Transform parent,
            string value,
            float size,
            Color color,
            float height,
            TextAlignmentOptions alignment,
            FontStyles style = FontStyles.Normal)
        {
            GameObject root = CreateUiObject(name, parent, typeof(TextMeshProUGUI), typeof(LayoutElement));
            TextMeshProUGUI text = root.GetComponent<TextMeshProUGUI>();
            text.font = font;
            text.fontSharedMaterial = cleanTextMaterial;
            text.text = value;
            text.fontSize = size;
            text.fontStyle = style;
            text.color = color;
            text.alignment = alignment;
            text.enableWordWrapping = true;
            text.overflowMode = TextOverflowModes.Ellipsis;
            text.raycastTarget = false;
            ResponsiveTypography typography = root.AddComponent<ResponsiveTypography>();
            typography.Configure(size);
            SetFixedHeight(root.GetComponent<LayoutElement>(), height);
            return text;
        }

        private static GameObject CreateImage(
            string name,
            Transform parent,
            Color color,
            bool sliced,
            bool raycast,
            Sprite overrideSprite = null)
        {
            GameObject root = CreateUiObject(name, parent, typeof(Image));
            Image image = root.GetComponent<Image>();
            image.color = color;
            image.raycastTarget = raycast;
            image.sprite = overrideSprite != null
                ? overrideSprite
                : sliced
                    ? roundedRectangleSprite
                    : null;
            image.type = sliced && image.sprite != null ? Image.Type.Sliced : Image.Type.Simple;
            return root;
        }

        private static GameObject CreateUiObject(string name, Transform parent, params Type[] components)
        {
            Type[] allComponents = new Type[components.Length + 1];
            allComponents[0] = typeof(RectTransform);
            Array.Copy(components, 0, allComponents, 1, components.Length);
            GameObject root = new GameObject(name, allComponents);
            if (parent != null)
                root.transform.SetParent(parent, false);
            RectTransform rect = root.GetComponent<RectTransform>();
            rect.localScale = Vector3.one;
            rect.localRotation = Quaternion.identity;
            rect.localPosition = new Vector3(rect.localPosition.x, rect.localPosition.y, 0f);
            root.layer = 5;
            return root;
        }

        private static GameObject InstantiatePrefab(string assetName, Transform parent)
        {
            GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabFolder}/{assetName}.prefab");
            if (asset == null)
                throw new InvalidOperationException($"Missing generated prefab: {assetName}");
            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(asset, parent);
            instance.name = asset.name;
            return instance;
        }

        private static MultiRoomPrototypeElementReference ReferenceForButton(string id, GameObject root)
        {
            return new MultiRoomPrototypeElementReference(
                id,
                root,
                root.GetComponentInChildren<TMP_Text>(),
                root.GetComponent<Button>(),
                root.GetComponent<Image>());
        }

        private static void ReplaceReference(
            List<MultiRoomPrototypeElementReference> elements,
            string id,
            TMP_Text text)
        {
            elements.RemoveAll(element => element.Id == id);
            elements.Add(new MultiRoomPrototypeElementReference(id, text.gameObject, text));
        }

        private static void SetFixedHeight(LayoutElement element, float height)
        {
            element.minHeight = height;
            element.preferredHeight = height;
            element.flexibleHeight = 0f;
        }

        private static void SetFixedSize(LayoutElement element, float width, float height)
        {
            element.minWidth = width;
            element.preferredWidth = width;
            element.flexibleWidth = 0f;
            SetFixedHeight(element, height);
        }

        private static void ConfigureVertical(
            VerticalLayoutGroup layout,
            RectOffset padding,
            float spacing,
            TextAnchor alignment)
        {
            layout.padding = padding;
            layout.spacing = spacing;
            layout.childAlignment = alignment;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
        }

        private static void ConfigureHorizontal(
            HorizontalLayoutGroup layout,
            RectOffset padding,
            float spacing,
            TextAnchor alignment)
        {
            layout.padding = padding;
            layout.spacing = spacing;
            layout.childAlignment = alignment;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            rect.localScale = Vector3.one;
        }

        private static void StretchInset(RectTransform rect, float inset)
        {
            Stretch(rect);
            rect.offsetMin = new Vector2(inset, inset);
            rect.offsetMax = new Vector2(-inset, -inset);
        }

        private static void SetCenteredSize(RectTransform rect, float width, float height)
        {
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(width, height);
            rect.localScale = Vector3.one;
            rect.localRotation = Quaternion.identity;
        }

        private static void AnchorTop(RectTransform rect, float horizontalMargin, float topInset, float height)
        {
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.offsetMin = new Vector2(horizontalMargin, -topInset - height);
            rect.offsetMax = new Vector2(-horizontalMargin, -topInset);
            rect.localScale = Vector3.one;
        }

        private static void AnchorBottom(RectTransform rect, float horizontalMargin, float bottomInset, float height)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = new Vector2(1f, 0f);
            rect.pivot = new Vector2(0.5f, 0f);
            rect.offsetMin = new Vector2(horizontalMargin, bottomInset);
            rect.offsetMax = new Vector2(-horizontalMargin, bottomInset + height);
            rect.localScale = Vector3.one;
        }

        private static void AnchorBetween(RectTransform rect, float horizontalMargin, float bottomInset, float topInset)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = new Vector2(horizontalMargin, bottomInset);
            rect.offsetMax = new Vector2(-horizontalMargin, -topInset);
            rect.localScale = Vector3.one;
        }

        private static void SanitizePrototypeRendering(GameObject canvasObject)
        {
            foreach (Outline outline in canvasObject.GetComponentsInChildren<Outline>(true))
                Object.DestroyImmediate(outline);
            foreach (Shadow shadow in canvasObject.GetComponentsInChildren<Shadow>(true))
            {
                if (!(shadow is Outline))
                    Object.DestroyImmediate(shadow);
            }

            foreach (RectTransform rect in canvasObject.GetComponentsInChildren<RectTransform>(true))
            {
                rect.localScale = Vector3.one;
                rect.localRotation = Quaternion.identity;
                Vector3 localPosition = rect.localPosition;
                rect.localPosition = new Vector3(localPosition.x, localPosition.y, 0f);
            }

            foreach (TMP_Text text in canvasObject.GetComponentsInChildren<TMP_Text>(true))
                text.fontSharedMaterial = cleanTextMaterial;
        }

        private static Color Hex(string value)
        {
            return ColorUtility.TryParseHtmlString("#" + value, out Color color) ? color : Color.white;
        }
    }
}
