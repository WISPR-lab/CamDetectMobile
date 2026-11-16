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
using UnityEngine.TextCore.LowLevel;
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
        // Redesign v2 (screens 1 to 5): generated large-radius card and soft shadow sprites.
        private static Sprite v2CardSprite;
        private static Sprite v2ShadowSprite;
        private const string V2SpriteFolder = "Assets/UI/MultiRoomPrototype/Generated";
        private const string V2FontFolder = "Assets/UI/MultiRoomPrototype/Fonts";
        private const string V2IconFolder = "Assets/UI/MultiRoomPrototype/Icons";
        private static TMP_FontAsset v2Font;
        private static Material v2TextMaterial;
        private static TMP_FontAsset font;
        private static Material cleanTextMaterial;

        [MenuItem("Tools/CamDetect/Rebuild Multi-Room Version A UI")]
        public static void Build()
        {
            LoadBuiltInAssets();
            EnsureFolders();
            EnsureV2Sprites();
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

        private static void EnsureV2Sprites()
        {
            EnsureFolder("Assets/UI/MultiRoomPrototype", "Generated");
            v2CardSprite = GenerateRoundedSprite(V2SpriteFolder + "/V2Card.png", 128, 44f, 0f, 46);
            v2ShadowSprite = GenerateRoundedSprite(V2SpriteFolder + "/V2Shadow.png", 192, 44f, 30f, 80);
            EnsureV2Font();
        }

        private static bool IsV2Screen(PrototypeScreen screen)
        {
            return screen == PrototypeScreen.Welcome || screen == PrototypeScreen.Method ||
                   screen == PrototypeScreen.Connection || screen == PrototypeScreen.SpaceCount;
        }

        private static void EnsureV2Font()
        {
            v2Font = LoadOrCreateFontAsset("Inter-Regular");
            TMP_FontAsset bold = LoadOrCreateFontAsset("Inter-Bold");
            TMP_FontWeightPair[] table = v2Font.fontWeightTable;
            if (table != null && table.Length > 7 && table[7].regularTypeface != bold)
            {
                table[7].regularTypeface = bold;
                EditorUtility.SetDirty(v2Font);
                AssetDatabase.SaveAssets();
            }
            EnsureV2TextMaterial();
        }

        // Same "clean" treatment as PrototypeTextClean (no outline or underlay), applied to the Inter
        // font asset's own material. A separate copy gets swapped back by TMP when it reloads the scene,
        // so the font's material itself is cleaned and given the name the scene test expects.
        private static void EnsureV2TextMaterial()
        {
            TMP_FontAsset bold = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(V2FontFolder + "/Inter-Bold SDF.asset");
            CleanV2Material(bold != null ? bold.material : null);
            v2TextMaterial = CleanV2Material(v2Font.material);
            AssetDatabase.SaveAssets();
        }

        private static Material CleanV2Material(Material material)
        {
            if (material == null)
                return null;
            material.name = "PrototypeTextClean";
            material.shaderKeywords = Array.Empty<string>();
            material.DisableKeyword("OUTLINE_ON");
            material.DisableKeyword("UNDERLAY_ON");
            SetMaterialFloatIfPresent(material, "_OutlineWidth", 0f);
            SetMaterialFloatIfPresent(material, "_UnderlayOffsetX", 0f);
            SetMaterialFloatIfPresent(material, "_UnderlayOffsetY", 0f);
            SetMaterialFloatIfPresent(material, "_UnderlayDilate", 0f);
            SetMaterialFloatIfPresent(material, "_UnderlaySoftness", 0f);
            if (material.HasProperty("_UnderlayColor"))
                material.SetColor("_UnderlayColor", Color.clear);
            EditorUtility.SetDirty(material);
            return material;
        }

        private static TMP_FontAsset LoadOrCreateFontAsset(string name)
        {
            string assetPath = V2FontFolder + "/" + name + " SDF.asset";
            TMP_FontAsset existing = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(assetPath);
            if (existing != null)
                return existing;
            Font source = AssetDatabase.LoadAssetAtPath<Font>(V2FontFolder + "/" + name + ".ttf");
            if (source == null)
                throw new InvalidOperationException("Missing font file " + V2FontFolder + "/" + name + ".ttf");
            TMP_FontAsset asset = TMP_FontAsset.CreateFontAsset(source, 90, 9, GlyphRenderMode.SDFAA, 1024, 1024,
                AtlasPopulationMode.Dynamic, false);
            asset.name = name + " SDF";
            AssetDatabase.CreateAsset(asset, assetPath);
            asset.material.name = name + " SDF Material";
            AssetDatabase.AddObjectToAsset(asset.material, asset);
            asset.atlasTexture.name = name + " SDF Atlas";
            AssetDatabase.AddObjectToAsset(asset.atlasTexture, asset);
            AssetDatabase.SaveAssets();
            return asset;
        }

        private static void ApplyV2Font(GameObject root)
        {
            if (v2Font == null)
                return;
            foreach (TMP_Text text in root.GetComponentsInChildren<TMP_Text>(true))
            {
                text.font = v2Font;
                text.fontSharedMaterial = v2TextMaterial != null ? v2TextMaterial : v2Font.material;
            }
        }

        private static Sprite LoadV2Icon(string name)
        {
            string path = V2IconFolder + "/" + name + ".png";
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null)
                throw new InvalidOperationException("Missing icon " + path);
            if (importer.textureType != TextureImporterType.Sprite || importer.mipmapEnabled)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.alphaIsTransparency = true;
                importer.mipmapEnabled = false;
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }

        private static GameObject AddV2Icon(string name, Transform parent, string icon, Color color, float size)
        {
            GameObject glyph = CreateImage(name, parent, color, false, false, LoadV2Icon(icon));
            glyph.GetComponent<Image>().preserveAspect = true;
            SetCenteredSize(glyph.GetComponent<RectTransform>(), size, size);
            glyph.AddComponent<LayoutElement>().ignoreLayout = true;
            return glyph;
        }

        private static Sprite GenerateRoundedSprite(string path, int size, float radius, float blur, int border)
        {
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float half = size * 0.5f;
            float extent = half - blur;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float px = Mathf.Abs(x + 0.5f - half) - (extent - radius);
                    float py = Mathf.Abs(y + 0.5f - half) - (extent - radius);
                    float outside = new Vector2(Mathf.Max(px, 0f), Mathf.Max(py, 0f)).magnitude;
                    float inside = Mathf.Min(Mathf.Max(px, py), 0f);
                    float distance = outside + inside - radius;
                    float alpha = blur > 0f
                        ? 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-blur * 0.5f, blur, distance))
                        : Mathf.Clamp01(0.5f - distance);
                    texture.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
                }
            }
            texture.Apply();
            File.WriteAllBytes(path, texture.EncodeToPNG());
            Object.DestroyImmediate(texture);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spriteBorder = new Vector4(border, border, border, border);
            importer.spritePixelsPerUnit = 100f;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.SaveAndReimport();
            Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (sprite == null)
                throw new InvalidOperationException("Could not generate " + path);
            return sprite;
        }

        // A card container: soft shadow and rounded surface behind whatever layout the caller adds.
        private static GameObject CreateV2Card(string name, Transform parent, float height, Color color,
            bool shadow, out Image surface)
        {
            GameObject root = CreateUiObject(name, parent, typeof(LayoutElement));
            SetFixedHeight(root.GetComponent<LayoutElement>(), height);
            if (shadow)
            {
                GameObject shadowObject = CreateImage("Shadow", root.transform, new Color(0.09f, 0.10f, 0.17f, 0.10f),
                    true, false, v2ShadowSprite);
                RectTransform shadowRect = shadowObject.GetComponent<RectTransform>();
                shadowRect.anchorMin = Vector2.zero;
                shadowRect.anchorMax = Vector2.one;
                shadowRect.pivot = new Vector2(0.5f, 0.5f);
                shadowRect.offsetMin = new Vector2(-30f, -42f);
                shadowRect.offsetMax = new Vector2(30f, 18f);
                shadowObject.AddComponent<LayoutElement>().ignoreLayout = true;
            }
            GameObject surfaceObject = CreateImage("Surface", root.transform, color, true, false, v2CardSprite);
            Stretch(surfaceObject.GetComponent<RectTransform>());
            surfaceObject.AddComponent<LayoutElement>().ignoreLayout = true;
            surface = surfaceObject.GetComponent<Image>();
            return root;
        }

        // Same contract as CreateBorderedCard (root image = border, child "Fill" = surface) with v2 corners.
        private static GameObject CreateV2BorderedCard(string name, Transform parent, float height, Color border,
            Color fillColor, bool raycast, out Image fillImage)
        {
            GameObject root = CreateImage(name, parent, border, true, raycast, v2CardSprite);
            SetFixedHeight(root.AddComponent<LayoutElement>(), height);
            GameObject fill = CreateImage("Fill", root.transform, fillColor, true, false, v2CardSprite);
            StretchInset(fill.GetComponent<RectTransform>(), 3f);
            fill.AddComponent<LayoutElement>().ignoreLayout = true;
            fillImage = fill.GetComponent<Image>();
            return root;
        }

        private static void StyleV2ButtonLabel(TMP_Text label)
        {
            label.fontSize = 30f;
            label.GetComponent<ResponsiveTypography>().Configure(30f);
        }

        private static void UseV2Shape(GameObject target, float cornerScale = 1f)
        {
            Image image = target.GetComponent<Image>();
            image.sprite = v2CardSprite;
            image.type = Image.Type.Sliced;
            image.pixelsPerUnitMultiplier = cornerScale;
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

            GameObject backObject = CreateButton("BackButton", setup.transform, "<", Border, Ink, 80f, 80f);
            Image backImage = backObject.GetComponent<Image>();
            backImage.sprite = v2CardSprite;
            backImage.type = Image.Type.Sliced;
            backImage.pixelsPerUnitMultiplier = 46f / 40f;
            backObject.GetComponentInChildren<TMP_Text>().gameObject.SetActive(false);
            GameObject backFill = CreateImage("Fill", backObject.transform, Card, true, false, v2CardSprite);
            backFill.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / 37f;
            StretchInset(backFill.GetComponent<RectTransform>(), 3f);
            backFill.AddComponent<LayoutElement>().ignoreLayout = true;
            AddV2Icon("BackIcon", backObject.transform, "back", Ink, 40f);
            Button back = backObject.GetComponent<Button>();
            TMP_Text step = CreateText("StepText", setup.transform, "Step 1 of 7", 22f, Muted, 72f,
                TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            LayoutElement stepLayout = step.GetComponent<LayoutElement>();
            stepLayout.minWidth = 164f;
            stepLayout.preferredWidth = 164f;
            stepLayout.flexibleWidth = 0f;

            GameObject track = CreateImage("ProgressTrack", setup.transform, Border, true, false);
            UseV2Shape(track, 9.5f);
            LayoutElement trackLayout = track.AddComponent<LayoutElement>();
            trackLayout.flexibleWidth = 1f;
            SetFixedHeight(trackLayout, 10f);
            GameObject fill = CreateImage("Fill", track.transform, Primary, true, false);
            UseV2Shape(fill, 9.5f);
            RectTransform fillRect = fill.GetComponent<RectTransform>();
            Stretch(fillRect);
            fillRect.anchorMax = new Vector2(0f, 1f);

            setup.SetActive(false);
            ApplyV2Font(root);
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
            UseV2Shape(secondaryObject, 1.2f);
            StyleV2ButtonLabel(secondaryLabel);
            secondaryObject.SetActive(false);

            GameObject primaryObject = CreateButton("PrimaryButton", root.transform, "Begin setup  >", Primary, Color.white, 96f, 0f);
            LayoutElement primaryLayout = primaryObject.GetComponent<LayoutElement>();
            primaryLayout.flexibleWidth = 1f;
            Button primary = primaryObject.GetComponent<Button>();
            TMP_Text primaryLabel = primaryObject.GetComponentInChildren<TMP_Text>();
            UseV2Shape(primaryObject, 1.2f);
            StyleV2ButtonLabel(primaryLabel);
            ApplyV2Font(root);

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
            {
                AddNotice(contentObject.transform, elements);
                if (IsV2Screen(screen))
                    StyleV2Notice(contentObject.transform.Find("Notice"));
            }
            if (IsV2Screen(screen))
                ApplyV2Font(root);

            MultiRoomAdaptiveSectionLayout adaptiveSectionLayout = null;
            if (screen == PrototypeScreen.Welcome || screen == PrototypeScreen.Method ||
                screen == PrototypeScreen.SpaceCount || screen == PrototypeScreen.Registration)
            {
                adaptiveSectionLayout = contentObject.AddComponent<MultiRoomAdaptiveSectionLayout>();
                adaptiveSectionLayout.Configure(scroll, contentLayout);
                if (screen == PrototypeScreen.Welcome)
                    adaptiveSectionLayout.ConfigureExpansionLimits(120f, 120f, 128f, 160f);
                else if (screen == PrototypeScreen.Method || screen == PrototypeScreen.SpaceCount)
                    // Redesign v2: these stack top-down like the mockups. Caps equal the base spacing
                    // (16 standard, 18 tall), so gaps and margins never stretch to fill the screen.
                    adaptiveSectionLayout.ConfigureExpansionLimits(16f, 18f, 16f, 18f);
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
                    PopulateMethodScreenV2(content, elements);
                    break;
                case PrototypeScreen.Connection:
                    PopulateConnectionScreenV2(content, elements);
                    break;
                case PrototypeScreen.SpaceCount:
                    PopulateSpaceCountScreenV2(content, elements);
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
            // Redesign v2: centered branding, one privacy line, Begin setup in the footer.
            // Older sections stay in the hierarchy (inactive) so element IDs and presenters keep working.
            AddWelcomeSpacer("WelcomeTopSpacer", content);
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
            intro.gameObject.SetActive(false);

            // Not configured as adaptive sections, so hidden cards never take layout space.
            GameObject map = AddWelcomeMap(content);
            map.SetActive(false);
            GameObject disclosure = AddDisclosureCard(content);
            disclosure.SetActive(false);

            AddWelcomeSpacer("WelcomeBottomSpacer", content);
            TMP_Text stop = CreateText("StopSessionNote", content, "No names, audio, or video. Stop anytime.", 22f, Muted, 44f,
                TextAlignmentOptions.Center);
            stop.gameObject.AddComponent<MultiRoomAdaptiveSection>().ConfigureSemanticOnly();
        }

        private static void AddWelcomeSpacer(string name, Transform parent)
        {
            GameObject spacer = CreateUiObject(name, parent, typeof(LayoutElement));
            SetFixedHeight(spacer.GetComponent<LayoutElement>(), 0f);
            MultiRoomAdaptiveSection section = spacer.AddComponent<MultiRoomAdaptiveSection>();
            section.Configure(0f, 0f, 2000f, 1f, MultiRoomAdaptiveGrowthStrategy.GrowContainerHeight, false, false);
        }

        private static void AddWelcomeBranding(Transform parent)
        {
            GameObject branding = CreateUiObject("BrandingSection", parent,
                typeof(VerticalLayoutGroup), typeof(LayoutElement));
            SetFixedHeight(branding.GetComponent<LayoutElement>(), 420f);
            VerticalLayoutGroup brandingLayout = branding.GetComponent<VerticalLayoutGroup>();
            ConfigureVertical(brandingLayout, new RectOffset(), 18f, TextAnchor.MiddleCenter);
            brandingLayout.childForceExpandWidth = false;

            GameObject appIcon = CreateImage("AppIcon", branding.transform, Primary, true, false, v2CardSprite);
            appIcon.GetComponent<Image>().pixelsPerUnitMultiplier = 0.75f;
            SetFixedSize(appIcon.AddComponent<LayoutElement>(), 220f, 220f);
            GameObject lensOuter = CreateImage("LensOuter", appIcon.transform, Color.white, false, false, circleSprite);
            SetCenteredSize(lensOuter.GetComponent<RectTransform>(), 120f, 120f);
            GameObject lensInner = CreateImage("LensInner", appIcon.transform, Primary, false, false, circleSprite);
            SetCenteredSize(lensInner.GetComponent<RectTransform>(), 92f, 92f);
            GameObject lensDot = CreateImage("LensDot", appIcon.transform, Color.white, false, false, circleSprite);
            SetCenteredSize(lensDot.GetComponent<RectTransform>(), 36f, 36f);

            TMP_Text brandTitle = CreateText("Title", branding.transform, "CamDetect", 80f, Ink, 100f,
                TextAlignmentOptions.Center, FontStyles.Bold);
            brandTitle.GetComponent<LayoutElement>().flexibleWidth = 1f;
            TMP_Text brandSubtitle = CreateText("Subtitle", branding.transform, "Multi-room study", 40f, Muted, 52f,
                TextAlignmentOptions.Center);
            brandSubtitle.GetComponent<LayoutElement>().flexibleWidth = 1f;
            branding.AddComponent<MultiRoomAdaptiveSection>().ConfigureSemanticOnly();
        }

        private static void PopulateMethodScreen(
            Transform content,
            List<MultiRoomPrototypeElementReference> elements)
        {
            Transform intro = CreateSemanticSection("IntroSection", content, 8f, TextAnchor.UpperLeft);
            TMP_Text eyebrow = CreateText("Eyebrow", intro, "ACTION SIGNAL", 21f, PrimaryText, 34f,
                TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            TMP_Text title = CreateText("Title", intro, "Choose your method", 62f, Ink, 80f,
                TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            TMP_Text body = CreateText("Body", intro, "Use the condition assigned for this study session.", 30f, Muted, 84f,
                TextAlignmentOptions.TopLeft);
            elements.Add(new MultiRoomPrototypeElementReference("eyebrow", eyebrow.gameObject, eyebrow));
            elements.Add(new MultiRoomPrototypeElementReference("title", title.gameObject, title));
            elements.Add(new MultiRoomPrototypeElementReference("body", body.gameObject, body));

            GameObject options = CreateUiObject("MethodOptionsSection", content, typeof(VerticalLayoutGroup), typeof(LayoutElement));
            SetFixedHeight(options.GetComponent<LayoutElement>(), 587f);
            ConfigureVertical(options.GetComponent<VerticalLayoutGroup>(), new RectOffset(), 16f, TextAnchor.UpperCenter);
            AddMethodOption(elements, "nfc", options.transform, "NFC", "NFC Tag",
                "Tap the assigned space tag before and\nafter the action.");
            AddMethodOption(elements, "ar", options.transform, "AR", "AR + Button",
                "Tap Start Action before entry and\nAction Finished after exit.");
            AddMethodOption(elements, "qr", options.transform, "QR", "QR Code",
                "Scan the assigned space code before\nand after the action.");
            ConfigureAdaptiveSection(options, 512f, 587f, 692f, 3f,
                MultiRoomAdaptiveGrowthStrategy.GrowContainerHeight, resizeChildren: true,
                childMinimum: 150f, childMaximum: 220f);

            GameObject preview = CreateV2Card("SelectedMethodPreview", content, 300f, Card, true, out _);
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
                "1  Before entering  ·  Tap the assigned space tag", 24f, Ink, 56f,
                TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            TMP_Text previewStep2 = CreateText("AfterStep", preview.transform,
                "2  After exiting  ·  Tap the same space tag", 24f, Ink, 56f,
                TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            elements.Add(new MultiRoomPrototypeElementReference("methodPreviewIcon", previewIcon.gameObject, previewIcon));
            elements.Add(new MultiRoomPrototypeElementReference("methodPreviewTitle", previewTitle.gameObject, previewTitle));
            elements.Add(new MultiRoomPrototypeElementReference("methodPreviewStep1", previewStep1.gameObject, previewStep1));
            elements.Add(new MultiRoomPrototypeElementReference("methodPreviewStep2", previewStep2.gameObject, previewStep2));
            ConfigureAdaptiveSection(preview, 220f, 300f, 380f, 1f,
                MultiRoomAdaptiveGrowthStrategy.GrowInternalPadding);

            GameObject callout = AddOneActionCallout(content);
            callout.AddComponent<MultiRoomAdaptiveSection>().ConfigureSemanticOnly();
            callout.SetActive(false);
        }

        private static void PopulateSpaceCountScreen(
            Transform content,
            List<MultiRoomPrototypeElementReference> elements)
        {
            Transform intro = CreateSemanticSection("IntroSection", content, 8f, TextAnchor.UpperLeft);
            TMP_Text countEyebrow = CreateText("Eyebrow", intro, "SPACE SETUP", 21f, PrimaryText, 34f,
                TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            TMP_Text countTitle = CreateText("Title", intro, "How many spaces will you map?", 62f, Ink, 160f,
                TextAlignmentOptions.TopLeft, FontStyles.Bold);
            TMP_Text countBody = CreateText("Body", intro,
                "Include target spaces and any hallway or pass-through space needed to describe movement during the study.",
                30f, Muted, 130f, TextAlignmentOptions.TopLeft);
            elements.Add(new MultiRoomPrototypeElementReference("title", countTitle.gameObject, countTitle));
            elements.Add(new MultiRoomPrototypeElementReference("body", countBody.gameObject, countBody));
            elements.Add(new MultiRoomPrototypeElementReference("eyebrow", countEyebrow.gameObject, countEyebrow));

            GameObject hero = CreateV2Card("CountHeroCard", content, 360f, Card, true, out _);
            VerticalLayoutGroup heroLayout = hero.AddComponent<VerticalLayoutGroup>();
            ConfigureVertical(heroLayout, new RectOffset(24, 24, 24, 24), 8f, TextAnchor.MiddleCenter);
            CreateText("CountLabel", hero.transform, "SPACES TO MAP", 19f, PrimaryText, 34f,
                TextAlignmentOptions.Center, FontStyles.Bold);
            GameObject counter = CreateUiObject("SpaceCountControls", hero.transform,
                typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            SetFixedHeight(counter.GetComponent<LayoutElement>(), 132f);
            ConfigureHorizontal(counter.GetComponent<HorizontalLayoutGroup>(), new RectOffset(), 18f,
                TextAnchor.MiddleCenter);
            GameObject minus = CreateButton("SpaceCountMinusButton", counter.transform, "−", PrimarySoft, PrimaryText, 104f, 104f);
            StyleRoundCounterButton(minus);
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
            GameObject plus = CreateButton("SpaceCountPlusButton", counter.transform, "+", PrimarySoft, PrimaryText, 104f, 104f);
            StyleRoundCounterButton(plus);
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

            GameObject preview = CreateV2Card("GeneratedSpacesPreview", content, 320f, Card, true, out _);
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
                GameObject chip = CreatePill($"Space{index}Chip", grid.transform, $"space{index}", PrimarySoft,
                    PrimaryText, 0f, 58f);
                UseV2Shape(chip, 1.7f);
                chip.GetComponent<LayoutElement>().flexibleWidth = 1f;
                chipLabels.Add(chip.GetComponentInChildren<TMP_Text>());
            }
            GameObject morePill = CreatePill("MoreSpacesChip", grid.transform, "+ 0 more", PrimarySoft,
                PrimaryText, 0f, 58f);
            UseV2Shape(morePill, 1.7f);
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
            UseV2Shape(guidance.transform.parent.gameObject);
            guidance.transform.parent.gameObject.AddComponent<MultiRoomAdaptiveSection>().ConfigureSemanticOnly();
        }

        // ===== Redesign v2, screens 2 to 5 =====
        // Sizes are written in mockup pixels (390 px wide phone) and multiplied by V2 (1080 / 390).
        private const float V2 = 2.77f;
        private const int V2ConnectionRows = 7;
        private static readonly Color V2Muted = Hex("646A7E");
        private static readonly Color V2Accent = Hex("4A3BD0");
        private static readonly Color V2Primary = Hex("5B4BE0");
        private static readonly Color V2Disabled = Hex("F1F2F7");
        private static readonly Color V2Line = Hex("EEF0F6");
        private static readonly Color V2Info = Hex("EEF0FB");
        private static readonly Color V2InfoText = Hex("2F2785");
        private static readonly Color V2Secondary = Hex("454B5E");

        private static TMP_Text V2Text(string name, Transform parent, string value, float px, Color color,
            float heightPx, TextAlignmentOptions alignment, bool bold = false)
        {
            TMP_Text text = CreateText(name, parent, value, px * V2, color, heightPx * V2, alignment,
                bold ? FontStyles.Bold : FontStyles.Normal);
            text.overflowMode = TextOverflowModes.Overflow;
            return text;
        }

        private static RectOffset V2Pad(float left, float right, float top, float bottom)
        {
            return new RectOffset(Mathf.RoundToInt(left * V2), Mathf.RoundToInt(right * V2),
                Mathf.RoundToInt(top * V2), Mathf.RoundToInt(bottom * V2));
        }

        private static Transform CreateV2Body(Transform content, float gapPx)
        {
            Transform body = CreateFlowRegion("V2Body", content, gapPx * V2, TextAnchor.UpperLeft);
            body.GetComponent<VerticalLayoutGroup>().padding = V2Pad(0f, 0f, 18f, 12f);
            return body;
        }

        private static void AddV2Intro(Transform parent, List<MultiRoomPrototypeElementReference> elements,
            string eyebrow, string title, string body, int titleLines, int bodyLines)
        {
            Transform intro = CreateSemanticSection("IntroSection", parent, 6f * V2, TextAnchor.UpperLeft);
            TMP_Text eyebrowText = V2Text("Eyebrow", intro, eyebrow, 11f, V2Accent, 15f, TextAlignmentOptions.MidlineLeft, true);
            eyebrowText.characterSpacing = 10f;
            TMP_Text titleText = V2Text("Title", intro, title, 26f, Ink, 32f * titleLines, TextAlignmentOptions.TopLeft, true);
            TMP_Text bodyText = V2Text("Body", intro, body, 14f, V2Muted, 20f * bodyLines, TextAlignmentOptions.TopLeft);
            elements.Add(new MultiRoomPrototypeElementReference("title", titleText.gameObject, titleText));
            elements.Add(new MultiRoomPrototypeElementReference("body", bodyText.gameObject, bodyText));
            elements.Add(new MultiRoomPrototypeElementReference("eyebrow", eyebrowText.gameObject, eyebrowText));
        }

        private static void AddV2Spacer(Transform parent, float px)
        {
            GameObject spacer = CreateUiObject("Spacer", parent, typeof(LayoutElement));
            SetFixedHeight(spacer.GetComponent<LayoutElement>(), px * V2);
        }

        private static GameObject V2Row(string name, Transform parent, float heightPx, float spacingPx, TextAnchor alignment)
        {
            GameObject row = CreateUiObject(name, parent, typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            SetFixedHeight(row.GetComponent<LayoutElement>(), heightPx * V2);
            ConfigureHorizontal(row.GetComponent<HorizontalLayoutGroup>(), new RectOffset(), spacingPx * V2, alignment);
            return row;
        }

        private static GameObject V2Column(string name, Transform parent, float spacingPx, TextAnchor alignment)
        {
            GameObject column = CreateUiObject(name, parent, typeof(VerticalLayoutGroup), typeof(LayoutElement));
            ConfigureVertical(column.GetComponent<VerticalLayoutGroup>(), new RectOffset(), spacingPx * V2, alignment);
            column.GetComponent<LayoutElement>().flexibleWidth = 1f;
            return column;
        }

        private static GameObject V2Tile(string name, Transform parent, float sizePx, float radiusPx, Color color,
            string icon, Color iconColor, float iconPx)
        {
            GameObject tile = CreateImage(name, parent, color, true, false, v2CardSprite);
            tile.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (radiusPx * V2);
            SetFixedSize(tile.AddComponent<LayoutElement>(), sizePx * V2, sizePx * V2);
            if (!string.IsNullOrEmpty(icon))
                AddV2Icon("Glyph", tile.transform, icon, iconColor, iconPx * V2);
            return tile;
        }

        private static GameObject AddV2IconSlot(string name, Transform parent, string icon, Color color, float px)
        {
            GameObject slot = CreateUiObject(name, parent, typeof(LayoutElement));
            SetFixedSize(slot.GetComponent<LayoutElement>(), px * V2, px * V2);
            AddV2Icon("Glyph", slot.transform, icon, color, px * V2);
            return slot;
        }

        private static void FitHeightToContent(GameObject target)
        {
            LayoutElement layout = target.GetComponent<LayoutElement>();
            layout.minHeight = 0f;
            layout.preferredHeight = -1f;
        }

        // ---- Screen 2: Choose method ----
        private static void PopulateMethodScreenV2(Transform content, List<MultiRoomPrototypeElementReference> elements)
        {
            Transform body = CreateV2Body(content, 10f);
            AddV2Intro(body, elements, "ACTION SIGNAL", "Choose your method",
                "Use NFC doorway taps to mark instructed actions. While waiting, please stay in the safe area.", 1, 2);
            AddV2Spacer(body, 0f);

            GameObject options = CreateUiObject("MethodOptionsSection", body, typeof(VerticalLayoutGroup), typeof(LayoutElement));
            ConfigureVertical(options.GetComponent<VerticalLayoutGroup>(), new RectOffset(), 10f * V2, TextAnchor.UpperCenter);
            FitHeightToContent(options);
            AddMethodOptionV2(elements, "nfc", options.transform, "NFC Tag",
                "Tap the assigned space tag before and after the action.", 87f, 2);
            AddMethodOptionV2(elements, "ar", options.transform, "AR + Button",
                "Tap Start Action before entry and Action Finished after exit.", 69f, 1);
            AddMethodOptionV2(elements, "qr", options.transform, "QR Code",
                "Scan the assigned space code before and after the action.", 69f, 1);

            GameObject preview = CreateV2Card("SelectedMethodPreview", body, 146f * V2, Card, true, out _);
            ConfigureVertical(preview.AddComponent<VerticalLayoutGroup>(), V2Pad(16f, 16f, 16f, 16f), 12f * V2,
                TextAnchor.UpperLeft);
            GameObject header = V2Row("PreviewHeader", preview.transform, 20f, 8f, TextAnchor.MiddleLeft);
            AddV2IconSlot("MethodGlyph", header.transform, "nfc", V2Accent, 16f);
            TMP_Text previewIcon = V2Text("MethodIconLabel", header.transform, "NFC", 12f, V2Accent, 16f,
                TextAlignmentOptions.MidlineLeft, true);
            previewIcon.gameObject.SetActive(false);
            TMP_Text previewTitle = V2Text("MethodName", header.transform, "NFC Tag", 14f, Ink, 20f,
                TextAlignmentOptions.MidlineLeft, true);
            previewTitle.GetComponent<LayoutElement>().flexibleWidth = 1f;
            TMP_Text step1 = AddMethodStepV2(preview.transform, "BeforeStep", "1", "Before entering", "Tap the assigned space tag");
            TMP_Text step2 = AddMethodStepV2(preview.transform, "AfterStep", "2", "After exiting", "Tap the same space tag");
            elements.Add(new MultiRoomPrototypeElementReference("methodPreviewIcon", previewIcon.gameObject, previewIcon));
            elements.Add(new MultiRoomPrototypeElementReference("methodPreviewTitle", previewTitle.gameObject, previewTitle));
            elements.Add(new MultiRoomPrototypeElementReference("methodPreviewStep1", step1.gameObject, step1));
            elements.Add(new MultiRoomPrototypeElementReference("methodPreviewStep2", step2.gameObject, step2));

            // Removed from the design; kept inactive because tests look it up.
            GameObject callout = AddOneActionCallout(body);
            callout.SetActive(false);
        }

        private static void AddMethodOptionV2(List<MultiRoomPrototypeElementReference> elements, string id,
            Transform parent, string title, string description, float heightPx, int descriptionLines)
        {
            GameObject root = CreateV2BorderedCard(id + "Option", parent, heightPx * V2, Border, Card, true, out Image fill);
            StretchInset(fill.rectTransform, 5f);
            Button button = root.AddComponent<Button>();
            button.targetGraphic = root.GetComponent<Image>();
            HorizontalLayoutGroup row = root.AddComponent<HorizontalLayoutGroup>();
            ConfigureHorizontal(row, V2Pad(16f, 16f, 14f, 14f), 14f * V2, TextAnchor.MiddleLeft);

            bool primary = id == "nfc";
            GameObject icon = V2Tile("Icon", root.transform, 44f, 12f, primary ? PrimarySoft : Border, id,
                primary ? V2Accent : V2Muted, 22f);
            TMP_Text iconLabel = V2Text("IconLabel", icon.transform, id.ToUpperInvariant(), 12f, V2Muted, 44f,
                TextAlignmentOptions.Center, true);
            Stretch(iconLabel.rectTransform);
            iconLabel.gameObject.SetActive(false);

            GameObject copy = V2Column("Copy", root.transform, 2f, TextAnchor.MiddleLeft);
            TMP_Text titleText = V2Text("Title", copy.transform, title, 15f, Ink, 21f, TextAlignmentOptions.MidlineLeft, true);
            V2Text("Description", copy.transform, description, 13f, V2Muted, 18f * descriptionLines,
                TextAlignmentOptions.TopLeft);
            TMP_Text selectedCaption = V2Text("SelectedCaption", copy.transform, string.Empty, 12f, V2Accent, 0f,
                TextAlignmentOptions.MidlineLeft, true);
            selectedCaption.GetComponent<LayoutElement>().ignoreLayout = true;
            selectedCaption.gameObject.SetActive(false);

            GameObject selection = CreateUiObject("Selection", root.transform, typeof(LayoutElement));
            SetFixedSize(selection.GetComponent<LayoutElement>(), 22f * V2, 22f * V2);
            GameObject dot = CreateImage("SelectedDot", selection.transform, V2Primary, false, false, circleSprite);
            Stretch(dot.GetComponent<RectTransform>());
            AddV2Icon("Check", dot.transform, "check", Color.white, 13f * V2);
            dot.SetActive(false);

            elements.Add(new MultiRoomPrototypeElementReference(id, root, titleText, button, root.GetComponent<Image>(),
                fill, dot, selectedCaption));
        }

        private static TMP_Text AddMethodStepV2(Transform parent, string name, string number, string label, string value)
        {
            GameObject row = V2Row(name, parent, 34f, 12f, TextAnchor.MiddleLeft);
            GameObject badge = CreateImage("Number", row.transform, PrimarySoft, false, false, circleSprite);
            SetFixedSize(badge.AddComponent<LayoutElement>(), 26f * V2, 26f * V2);
            TMP_Text numberText = V2Text("Label", badge.transform, number, 13f, V2Accent, 26f, TextAlignmentOptions.Center, true);
            Stretch(numberText.rectTransform);
            GameObject column = V2Column("Copy", row.transform, 0f, TextAnchor.MiddleLeft);
            V2Text("StepLabel", column.transform, label, 12f, V2Muted, 15f, TextAlignmentOptions.MidlineLeft, true);
            return V2Text("StepValue", column.transform, value, 14f, Ink, 19f, TextAlignmentOptions.MidlineLeft);
        }

        // ---- Screens 3 and 4: Connect the Raspberry Pi ----
        private static void PopulateConnectionScreenV2(Transform content, List<MultiRoomPrototypeElementReference> elements)
        {
            Transform body = CreateV2Body(content, 12f);
            AddV2Intro(body, elements, "DETECTOR LINK", "Connect the Raspberry Pi",
                "Verify the detector before configuring spaces.", 1, 1);
            AddV2Spacer(body, -4f);

            GameObject diagram = CreateV2Card("ConnectionDiagram", body, 109f * V2, Card, true, out _);
            ConfigureHorizontal(diagram.AddComponent<HorizontalLayoutGroup>(), V2Pad(24f, 24f, 18f, 18f), 10f * V2,
                TextAnchor.MiddleCenter);
            AddConnectionEndpointV2(diagram.transform, "Phone", "Phone", "phone", PrimarySoft, V2Accent);
            GameObject link = V2Column("Link", diagram.transform, 6f, TextAnchor.MiddleCenter);
            link.GetComponent<VerticalLayoutGroup>().padding = V2Pad(0f, 0f, 0f, 20f);
            GameObject line = CreateImage("Line", link.transform, Hex("C3C7D4"), false, false);
            SetFixedHeight(line.AddComponent<LayoutElement>(), 2f * V2);
            TMP_Text linkLabel = V2Text("Label", link.transform, "RFCOMM", 11f, V2Muted, 14f, TextAlignmentOptions.Center, true);
            linkLabel.characterSpacing = 6f;
            GameObject detectorTile = AddConnectionEndpointV2(diagram.transform, "Detector", "RPi", "chip", V2Disabled, V2Muted);
            // Presenter turns the link and RPi tile green once the connection test passes.
            elements.Add(new MultiRoomPrototypeElementReference("connLink", line, linkLabel, image: line.GetComponent<Image>()));
            elements.Add(new MultiRoomPrototypeElementReference("connDetector", detectorTile, image: detectorTile.GetComponent<Image>(),
                fillImage: detectorTile.transform.Find("Glyph").GetComponent<Image>()));

            GameObject status = CreateV2Card("ConnectionStatus", body, 0f, Card, true, out _);
            FitHeightToContent(status);
            ConfigureVertical(status.AddComponent<VerticalLayoutGroup>(), V2Pad(16f, 16f, 4f, 4f), 0f, TextAnchor.UpperLeft);
            TMP_Text message = V2Text("Detail", status.transform, "Run the connection test before setup can continue.",
                13f, V2Secondary, 42f, TextAlignmentOptions.MidlineLeft);
            message.margin = new Vector4(0f, 14f * V2, 0f, 10f * V2);
            FitHeightToContent(message.gameObject);
            elements.Add(new MultiRoomPrototypeElementReference("detail", message.gameObject, message));
            for (int index = 0; index < V2ConnectionRows; index++)
                AddConnectionRowV2(status.transform, elements, index);

            GameObject runTest = CreateButton("RunConnectionTestButton", body, "Run connection test", PrimarySoft, V2Accent,
                48f * V2, 0f);
            UseV2Shape(runTest, 46f / (12f * V2));
            TMP_Text runLabel = runTest.GetComponentInChildren<TMP_Text>();
            runLabel.fontSize = 14f * V2;
            runLabel.GetComponent<ResponsiveTypography>().Configure(14f * V2);
            // Inner fill so the button can switch to a white, outlined look after a passed test.
            GameObject runFill = CreateImage("Fill", runTest.transform, PrimarySoft, true, false, v2CardSprite);
            runFill.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (12f * V2);
            StretchInset(runFill.GetComponent<RectTransform>(), 4f);
            runFill.AddComponent<LayoutElement>().ignoreLayout = true;
            runFill.transform.SetAsFirstSibling();
            elements.Add(ReferenceForButton("runTest", runTest));
            elements.Add(new MultiRoomPrototypeElementReference("runTestFill", runFill, image: runFill.GetComponent<Image>()));
        }

        private static GameObject AddConnectionEndpointV2(Transform parent, string name, string label, string icon,
            Color tile, Color iconColor)
        {
            GameObject column = CreateUiObject(name, parent, typeof(VerticalLayoutGroup), typeof(LayoutElement));
            VerticalLayoutGroup layout = column.GetComponent<VerticalLayoutGroup>();
            ConfigureVertical(layout, new RectOffset(), 6f * V2, TextAnchor.MiddleCenter);
            layout.childForceExpandWidth = false;
            SetFixedSize(column.GetComponent<LayoutElement>(), 60f * V2, 73f * V2);
            GameObject tileObject = V2Tile("Tile", column.transform, 52f, 16f, tile, icon, iconColor, 22f);
            V2Text("Label", column.transform, label, 12f, V2Muted, 15f, TextAlignmentOptions.Center, true);
            return tileObject;
        }

        private static void AddConnectionRowV2(Transform parent, List<MultiRoomPrototypeElementReference> elements, int index)
        {
            GameObject row = V2Row("StatusRow" + index, parent, 44f, 10f, TextAnchor.MiddleLeft);
            GameObject divider = CreateImage("Divider", row.transform, V2Line, false, false);
            RectTransform dividerRect = divider.GetComponent<RectTransform>();
            dividerRect.anchorMin = new Vector2(0f, 1f);
            dividerRect.anchorMax = new Vector2(1f, 1f);
            dividerRect.pivot = new Vector2(0.5f, 1f);
            dividerRect.offsetMin = new Vector2(0f, -3f);
            dividerRect.offsetMax = Vector2.zero;
            divider.AddComponent<LayoutElement>().ignoreLayout = true;

            GameObject stateIcon = CreateImage("StateIcon", row.transform, Border, false, false, circleSprite);
            SetFixedSize(stateIcon.AddComponent<LayoutElement>(), 18f * V2, 18f * V2);
            GameObject check = AddV2Icon("Check", stateIcon.transform, "check", Color.white, 11f * V2);
            check.SetActive(false);

            TMP_Text label = V2Text("Label", row.transform, "Component", 14f, Ink, 20f, TextAlignmentOptions.MidlineLeft);
            label.GetComponent<LayoutElement>().flexibleWidth = 1f;
            label.enableWordWrapping = false;
            TMP_Text value = V2Text("Value", row.transform, "Not checked", 12f, V2Muted, 20f, TextAlignmentOptions.MidlineRight);
            value.enableWordWrapping = false;

            elements.Add(new MultiRoomPrototypeElementReference("connRow" + index, row, label,
                image: stateIcon.GetComponent<Image>(), selectedIndicator: check));
            elements.Add(new MultiRoomPrototypeElementReference("connValue" + index, value.gameObject, value));
            row.SetActive(false);
        }

        // ---- Screen 5: How many spaces ----
        private static void PopulateSpaceCountScreenV2(Transform content, List<MultiRoomPrototypeElementReference> elements)
        {
            Transform body = CreateV2Body(content, 12f);
            AddV2Intro(body, elements, "SPACE SETUP", "How many spaces will you map?",
                "Include target spaces and any hallway or pass-through space needed to describe movement during the study.", 2, 3);
            AddV2Spacer(body, -2f);

            GameObject hero = CreateV2Card("CountHeroCard", body, 191f * V2, Card, true, out _);
            ConfigureVertical(hero.AddComponent<VerticalLayoutGroup>(), V2Pad(20f, 20f, 20f, 20f), 12f * V2,
                TextAnchor.UpperCenter);
            TMP_Text countLabel = V2Text("CountLabel", hero.transform, "SPACES TO MAP", 11f, V2Accent, 15f,
                TextAlignmentOptions.Center, true);
            countLabel.characterSpacing = 10f;
            GameObject counter = V2Row("SpaceCountControls", hero.transform, 76f, 22f, TextAnchor.MiddleCenter);
            GameObject minus = CreateButton("SpaceCountMinusButton", counter.transform, "−", Border, Ink, 56f * V2, 56f * V2);
            StyleV2CircleButton(minus, "minus", Ink, Card);
            TMP_InputField countInput = CreateInputField("SpaceCountInput", counter.transform, "5", "Space count");
            LayoutElement countLayout = countInput.GetComponent<LayoutElement>();
            countLayout.minWidth = 96f * V2;
            countLayout.preferredWidth = 96f * V2;
            countLayout.flexibleWidth = 0f;
            SetFixedHeight(countLayout, 76f * V2);
            countInput.GetComponent<Image>().color = Color.clear;
            countInput.contentType = TMP_InputField.ContentType.IntegerNumber;
            countInput.keyboardType = TouchScreenKeyboardType.NumberPad;
            countInput.characterLimit = 2;
            countInput.textComponent.alignment = TextAlignmentOptions.Center;
            countInput.textComponent.fontStyle = FontStyles.Bold;
            countInput.textComponent.fontSize = 60f * V2;
            countInput.textComponent.GetComponent<ResponsiveTypography>().Configure(60f * V2);
            countInput.textComponent.overflowMode = TextOverflowModes.Overflow;
            countInput.textComponent.enableWordWrapping = false;
            countInput.textComponent.color = Ink;
            countInput.textViewport.offsetMin = Vector2.zero;
            countInput.textViewport.offsetMax = Vector2.zero;
            if (countInput.placeholder is TMP_Text countPlaceholder)
            {
                countPlaceholder.text = string.Empty;
                countPlaceholder.overflowMode = TextOverflowModes.Overflow;
            }
            GameObject plus = CreateButton("SpaceCountPlusButton", counter.transform, "+", V2Primary, Color.white, 56f * V2, 56f * V2);
            StyleV2CircleButton(plus, "plus", Color.white);
            elements.Add(ReferenceForButton("minus", minus));
            elements.Add(new MultiRoomPrototypeElementReference("countInput", countInput.gameObject, input: countInput));
            elements.Add(ReferenceForButton("plus", plus));
            GameObject limits = V2Column("CountLimits", hero.transform, 2f, TextAnchor.UpperCenter);
            V2Text("CountRange", limits.transform, "Minimum 1 · Maximum 20", 12f, V2Muted, 16f, TextAlignmentOptions.Center);
            TMP_Text validation = V2Text("CountValidation", limits.transform, "Choose between 1 and 20 spaces.", 13f,
                V2Secondary, 18f, TextAlignmentOptions.Center);
            elements.Add(new MultiRoomPrototypeElementReference("validation", validation.gameObject, validation));

            GameObject preview = CreateV2Card("GeneratedSpacesPreview", body, 0f, Card, true, out _);
            FitHeightToContent(preview);
            ConfigureVertical(preview.AddComponent<VerticalLayoutGroup>(), V2Pad(16f, 16f, 16f, 16f), 12f * V2,
                TextAnchor.UpperLeft);
            V2Text("Title", preview.transform, "Generated space names", 13f, V2Secondary, 18f,
                TextAlignmentOptions.MidlineLeft, true);
            GameObject grid = CreateUiObject("SpaceChipGrid", preview.transform,
                typeof(GridLayoutGroup), typeof(LayoutElement), typeof(MultiRoomResponsiveSpaceGrid));
            GridLayoutGroup gridLayout = grid.GetComponent<GridLayoutGroup>();
            gridLayout.padding = new RectOffset();
            gridLayout.startCorner = GridLayoutGroup.Corner.UpperLeft;
            gridLayout.startAxis = GridLayoutGroup.Axis.Horizontal;
            // Four per row: six names plus "+ N more" always fit in two rows, so the card never grows and the page never shifts.
            grid.GetComponent<MultiRoomResponsiveSpaceGrid>().Configure(32f * V2, 8f * V2, 4);
            var chipLabels = new List<TMP_Text>();
            for (int index = 1; index <= 6; index++)
                chipLabels.Add(CreateV2Chip($"Space{index}Chip", grid.transform, $"space{index}"));
            TMP_Text moreLabel = CreateV2Chip("MoreSpacesChip", grid.transform, "+ 0 more");
            GameObject empty = V2Text("EmptyState", preview.transform, "Enter a valid count to preview generated names.",
                13f, V2Muted, 18f, TextAlignmentOptions.Center).gameObject;
            MultiRoomSpaceChipPreview chipPreview = preview.AddComponent<MultiRoomSpaceChipPreview>();
            chipPreview.Configure(chipLabels, moreLabel, empty);
            elements.Add(new MultiRoomPrototypeElementReference("preview", preview));

            GameObject guidance = CreateV2Card("GuidanceCard", body, 76f * V2, V2Info, false, out Image guidanceSurface);
            guidanceSurface.pixelsPerUnitMultiplier = 46f / (12f * V2);
            ConfigureHorizontal(guidance.AddComponent<HorizontalLayoutGroup>(), V2Pad(14f, 14f, 12f, 12f), 12f * V2,
                TextAnchor.UpperLeft);
            AddV2IconSlot("InfoIcon", guidance.transform, "info", V2InfoText, 18f);
            GameObject guidanceCopy = V2Column("Copy", guidance.transform, 2f, TextAnchor.UpperLeft);
            TMP_Text next = V2Text("Heading", guidanceCopy.transform, "NEXT", 11f, V2InfoText, 14f,
                TextAlignmentOptions.MidlineLeft, true);
            next.characterSpacing = 6f;
            V2Text("Body", guidanceCopy.transform,
                "You will name, assign a role, and register each space on the next screen.", 13f, V2InfoText, 36f,
                TextAlignmentOptions.TopLeft);
        }

        private static void StyleV2Notice(Transform notice)
        {
            if (notice == null)
                return;
            UseV2Shape(notice.gameObject, 46f / (12f * V2));
            notice.GetComponent<Image>().color = V2Info;
            SetFixedHeight(notice.GetComponent<LayoutElement>(), 42f * V2);
            notice.GetComponent<VerticalLayoutGroup>().padding = V2Pad(14f, 14f, 12f, 12f);
            TMP_Text text = notice.GetComponentInChildren<TMP_Text>(true);
            text.color = V2InfoText;
            text.fontStyle = FontStyles.Normal;
            text.fontSize = 13f * V2;
            text.GetComponent<ResponsiveTypography>().Configure(13f * V2);
            SetFixedHeight(text.GetComponent<LayoutElement>(), 18f * V2);
        }

        private static TMP_Text CreateV2Chip(string name, Transform parent, string label)
        {
            GameObject chip = CreatePill(name, parent, label, PrimarySoft, V2Accent, 0f, 32f * V2);
            chip.GetComponent<LayoutElement>().flexibleWidth = 1f;
            UseV2Shape(chip, 46f / (16f * V2));
            TMP_Text text = chip.GetComponentInChildren<TMP_Text>();
            text.fontSize = 13f * V2;
            text.GetComponent<ResponsiveTypography>().Configure(13f * V2);
            return text;
        }

        // Smooth circle from the v2 card sprite (Unity's built-in knob sprite has a dark rim).
        // With an innerFill colour the root becomes a thin outline around that fill.
        private static void StyleV2CircleButton(GameObject button, string icon, Color iconColor, Color? innerFill = null)
        {
            Image image = button.GetComponent<Image>();
            float diameter = button.GetComponent<LayoutElement>().preferredWidth;
            image.sprite = v2CardSprite;
            image.type = Image.Type.Sliced;
            image.pixelsPerUnitMultiplier = 46f / (diameter * 0.5f);
            button.GetComponentInChildren<TMP_Text>().gameObject.SetActive(false);
            if (innerFill.HasValue)
            {
                GameObject fill = CreateImage("Fill", button.transform, innerFill.Value, true, false, v2CardSprite);
                fill.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (diameter * 0.5f - 4f);
                StretchInset(fill.GetComponent<RectTransform>(), 4f);
                fill.AddComponent<LayoutElement>().ignoreLayout = true;
            }
            AddV2Icon("Glyph", button.transform, icon, iconColor, 22f * V2);
        }

        private static void StyleRoundCounterButton(GameObject button)
        {
            Image image = button.GetComponent<Image>();
            image.sprite = circleSprite;
            image.type = Image.Type.Simple;
            image.preserveAspect = true;
            TMP_Text label = button.GetComponentInChildren<TMP_Text>();
            label.fontSize = 56f;
            label.GetComponent<ResponsiveTypography>().Configure(56f);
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
            GameObject root = CreateV2BorderedCard(id + "Option", parent, 196f, Border, Card, true, out Image fill);
            Button button = root.AddComponent<Button>();
            button.targetGraphic = root.GetComponent<Image>();
            HorizontalLayoutGroup row = root.AddComponent<HorizontalLayoutGroup>();
            ConfigureHorizontal(row, new RectOffset(22, 22, 16, 16), 20f, TextAnchor.MiddleLeft);

            GameObject icon = CreateImage("Icon", root.transform, id == "nfc" ? PrimarySoft : SafeSoft, true, false, v2CardSprite);
            icon.GetComponent<Image>().pixelsPerUnitMultiplier = 1.6f;
            SetFixedSize(icon.AddComponent<LayoutElement>(), 72f, 72f);
            TMP_Text iconText = CreateText("IconLabel", icon.transform, iconLabel, iconLabel.Length > 2 ? 17f : 22f,
                id == "nfc" ? PrimaryText : Muted, 72f, TextAlignmentOptions.Center, FontStyles.Bold);
            Stretch(iconText.rectTransform);
            iconText.gameObject.SetActive(false);
            AddV2Icon("Glyph", icon.transform, id, id == "nfc" ? PrimaryText : Muted, 40f);

            GameObject copy = CreateUiObject("Copy", root.transform, typeof(VerticalLayoutGroup), typeof(LayoutElement));
            LayoutElement copyLayout = copy.GetComponent<LayoutElement>();
            copyLayout.flexibleWidth = 1f;
            SetFixedHeight(copyLayout, 126f);
            ConfigureVertical(copy.GetComponent<VerticalLayoutGroup>(), new RectOffset(), 2f, TextAnchor.MiddleLeft);
            TMP_Text titleText = CreateText("Title", copy.transform, title, 32f, Ink, 42f,
                TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            CreateText("Description", copy.transform, description, 24f, Muted, 62f, TextAlignmentOptions.TopLeft);
            TMP_Text selectedCaption = CreateText("SelectedCaption", copy.transform, "Selected", 18f, PrimaryText, 24f,
                TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            selectedCaption.gameObject.SetActive(false);
            selectedCaption.text = string.Empty;
            selectedCaption.GetComponent<LayoutElement>().ignoreLayout = true;

            GameObject radio = CreateImage("Selection", root.transform, Color.clear, false, false, circleSprite);
            SetFixedSize(radio.AddComponent<LayoutElement>(), 52f, 52f);
            GameObject radioFill = CreateImage("SelectionFill", radio.transform, Color.clear, false, false, circleSprite);
            StretchInset(radioFill.GetComponent<RectTransform>(), 2f);
            GameObject dot = CreateImage("SelectedDot", radio.transform, Primary, false, false, circleSprite);
            RectTransform dotRect = dot.GetComponent<RectTransform>();
            SetCenteredSize(dotRect, 52f, 52f);
            AddV2Icon("Check", dot.transform, "check", Color.white, 30f);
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
            GameObject callout = CreateV2Card("OneActionCallout", parent, 98f, PrimarySoft, false, out _);
            HorizontalLayoutGroup row = callout.AddComponent<HorizontalLayoutGroup>();
            ConfigureHorizontal(row, new RectOffset(20, 20, 18, 18), 16f, TextAnchor.MiddleLeft);
            CreateCircleMark("InfoIcon", callout.transform, "i", PrimaryText, Card, 42f);
            TMP_Text label = CreateText("Label", callout.transform,
                "Only one target-space action can be active at a time.", 24f, PrimaryText, 62f,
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
