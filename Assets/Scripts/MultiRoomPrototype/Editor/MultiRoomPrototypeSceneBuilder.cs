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
        private const string V2IllustrationFolder = "Assets/UI/MultiRoomPrototype/Illustrations";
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
                   screen == PrototypeScreen.Connection || screen == PrototypeScreen.SpaceCount ||
                   screen == PrototypeScreen.MapGuide || screen == PrototypeScreen.Connections ||
                   screen == PrototypeScreen.Registration || screen == PrototypeScreen.AreaReview ||
                   screen == PrototypeScreen.RoiSelection || screen == PrototypeScreen.Groups ||
                   screen == PrototypeScreen.Readiness || screen == PrototypeScreen.ActionReady ||
                   screen == PrototypeScreen.ActionActive || screen == PrototypeScreen.Baseline ||
                   screen == PrototypeScreen.Complete;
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
            return LoadV2Sprite(V2IconFolder + "/" + name + ".png");
        }

        private static Sprite LoadV2Sprite(string path)
        {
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
            // Footer button labels use the body size (17) like every other button, not the old small 30 px.
            label.fontSize = 17f * V2;
            label.GetComponent<ResponsiveTypography>().Configure(17f * V2);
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
            // Redesign v2 (screen 12): busy spinner shown while capture starts; the presenter places it beside the label.
            GameObject spinner = CreateImage("Spinner", primaryObject.transform, V2Primary, false, false, LoadV2Icon("spinner"));
            SetCenteredSize(spinner.GetComponent<RectTransform>(), 22f * V2, 22f * V2);
            spinner.AddComponent<LayoutElement>().ignoreLayout = true;
            spinner.AddComponent<MultiRoomSpinner>();
            spinner.SetActive(false);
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
                else if (screen == PrototypeScreen.Method || screen == PrototypeScreen.SpaceCount ||
                         screen == PrototypeScreen.Registration)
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
                case PrototypeScreen.Complete:
                    return MultiRoomScreenLayoutMode.Hero;
                case PrototypeScreen.Readiness:
                case PrototypeScreen.Method:
                case PrototypeScreen.Connection:
                case PrototypeScreen.MapGuide:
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
                case PrototypeScreen.MapGuide:
                    PopulateMapGuideScreenV2(content, elements);
                    break;
                case PrototypeScreen.Registration:
                    PopulateRegistrationScreenV2(content, elements);
                    break;
                case PrototypeScreen.AreaReview:
                    PopulateAreaReviewScreenV2(content, elements);
                    break;
                case PrototypeScreen.Connections:
                    PopulateConnectionsScreenV2(content, elements);
                    break;
                case PrototypeScreen.RoiSelection:
                    PopulateRoiSelectionScreenV2(content, elements);
                    break;
                case PrototypeScreen.Groups:
                    PopulateGroupsScreenV2(content, elements);
                    break;
                case PrototypeScreen.Readiness:
                    PopulateReadinessScreenV2(content, elements);
                    break;
                case PrototypeScreen.Baseline:
                    PopulateBaselineScreenV2(content, elements);
                    break;
                case PrototypeScreen.ActionReady:
                    PopulateActionScreenV2(content, elements, false);
                    break;
                case PrototypeScreen.ActionActive:
                    PopulateActionScreenV2(content, elements, true);
                    break;
                case PrototypeScreen.WrongTag:
                    PopulateWrongTagScreen(content, elements);
                    break;
                case PrototypeScreen.Ambiguity:
                    PopulateAmbiguityScreen(content, elements);
                    break;
                case PrototypeScreen.Complete:
                    PopulateCompleteScreenV2(content, elements);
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
            px = V2Size(px);
            // At runtime ResponsiveTypography turns wrapping on and scales text up to 1.04x on larger phones.
            // A line taller than its box is then dropped entirely (blank names on the phone), so every
            // text box gets room for one full line at the largest scale.
            heightPx = Mathf.Max(heightPx, px * 1.4f);
            TMP_Text text = CreateText(name, parent, value, px * V2, color, heightPx * V2, alignment,
                bold ? FontStyles.Bold : FontStyles.Normal);
            text.overflowMode = TextOverflowModes.Overflow;
            return text;
        }

        // One type scale for the redesign: 13 small labels, 15 secondary text, 17 body, 20 card titles,
        // 26 screen titles and space names. The timer clock (44) and number displays are left as they are.
        private static float V2Size(float px)
        {
            if (px >= 44f) return px;
            if (px >= 24f) return 26f;
            if (px >= 18f) return 20f;
            if (px >= 16f) return 17f;
            if (px >= 14f) return 15f;
            return 13f;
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

        // Steps 3 onward (handoff v2): no eyebrow, 15/21 subtitle.
        private static void AddV2IntroPlain(Transform parent, List<MultiRoomPrototypeElementReference> elements,
            string title, string body, int titleLines, int bodyLines)
        {
            Transform intro = CreateSemanticSection("IntroSection", parent, 6f * V2, TextAnchor.UpperLeft);
            TMP_Text titleText = V2Text("Title", intro, title, 26f, Ink, 32f * titleLines, TextAlignmentOptions.TopLeft, true);
            TMP_Text bodyText = V2Text("Body", intro, body, 15f, V2Muted, 21f * bodyLines, TextAlignmentOptions.TopLeft);
            elements.Add(new MultiRoomPrototypeElementReference("title", titleText.gameObject, titleText));
            elements.Add(new MultiRoomPrototypeElementReference("body", bodyText.gameObject, bodyText));
        }

        // ---- Step 3: How to map your home (handoff screen 04) ----
        private static void PopulateMapGuideScreenV2(Transform content, List<MultiRoomPrototypeElementReference> elements)
        {
            Transform body = CreateV2Body(content, 14f);
            AddV2IntroPlain(body, elements, "How to map your home", "Use this home as an example.", 1, 1);

            GameObject card = CreateV2Card("FloorPlanCard", body, 0f, Card, true, out _);
            FitHeightToContent(card);
            ConfigureVertical(card.AddComponent<VerticalLayoutGroup>(), V2Pad(16f, 16f, 16f, 16f), 12f * V2,
                TextAnchor.UpperCenter);
            GameObject plan = CreateImage("FloorPlan", card.transform, Color.white, false, false,
                LoadV2Sprite(V2IllustrationFolder + "/map-guide-floorplan.png"));
            plan.GetComponent<Image>().preserveAspect = true;
            SetFixedHeight(plan.AddComponent<LayoutElement>(), 258f * V2);
            GameObject keyRow = V2Row("KeyRow", card.transform, 18f, 6f, TextAnchor.MiddleLeft);
            TMP_Text homeCount = V2Text("HomeSpaceCount", keyRow.transform, "This home has 6 spaces", 13f, V2Secondary, 18f,
                TextAlignmentOptions.MidlineLeft, true);
            homeCount.GetComponent<LayoutElement>().flexibleWidth = 1f;
            GameObject dash = CreateImage("NoWallKey", keyRow.transform, V2Primary, false, false, LoadV2Icon("dash"));
            SetFixedSize(dash.AddComponent<LayoutElement>(), 22f * V2, 4f * V2);
            V2Text("NoWallLabel", keyRow.transform, "No wall", 12f, V2Muted, 18f, TextAlignmentOptions.MidlineRight);

            AddV2CheckRow(body, "SpacesRule", "Every area is its own space, including hallways", 2);
            AddV2CheckRow(body, "OpenAreaRule",
                "Rooms joined without a door are still separate spaces, like 4, 5 and 6 above", 2);
        }

        private static void AddV2CheckRow(Transform parent, string name, string text, int lines)
        {
            GameObject row = V2Row(name, parent, Mathf.Max(28f, 21f * lines), 12f, TextAnchor.UpperLeft);
            GameObject badge = CreateImage("Check", row.transform, Hex("E7F6EF"), true, false, v2CardSprite);
            badge.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (14f * V2);
            SetFixedSize(badge.AddComponent<LayoutElement>(), 28f * V2, 28f * V2);
            AddV2Icon("Glyph", badge.transform, "check", Hex("17794B"), 14f * V2);
            TMP_Text label = V2Text("Label", row.transform, text, 15f, Ink, 21f * lines, TextAlignmentOptions.TopLeft);
            label.GetComponent<LayoutElement>().flexibleWidth = 1f;
            label.margin = new Vector4(0f, 3f * V2, 0f, 0f);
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
            runLabel.fontSize = 15f * V2;
            runLabel.GetComponent<ResponsiveTypography>().Configure(15f * V2);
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

        // ---- Step 3: How many spaces (handoff screen 05) ----
        private const int V2MaxSpaceRows = 20;

        private static void PopulateSpaceCountScreenV2(Transform content, List<MultiRoomPrototypeElementReference> elements)
        {
            Transform body = CreateV2Body(content, 14f);
            AddV2IntroPlain(body, elements, "How many spaces?", "Count every room and hallway, then name each one.", 1, 2);

            GameObject counter = CreateV2Card("SpaceCountControls", body, 76f * V2, Card, true, out _);
            ConfigureHorizontal(counter.AddComponent<HorizontalLayoutGroup>(), V2Pad(16f, 16f, 14f, 14f), 16f * V2,
                TextAnchor.MiddleLeft);
            TMP_Text countLabel = V2Text("CountLabel", counter.transform, "Spaces", 15f, Ink, 20f,
                TextAlignmentOptions.MidlineLeft, true);
            countLabel.GetComponent<LayoutElement>().flexibleWidth = 1f;
            GameObject minus = CreateButton("SpaceCountMinusButton", counter.transform, "−", Border, Ink, 48f * V2, 48f * V2);
            StyleV2CircleButton(minus, "minus", Ink, Card);
            TMP_InputField countInput = CreateInputField("SpaceCountInput", counter.transform, "5", "Space count");
            LayoutElement countLayout = countInput.GetComponent<LayoutElement>();
            countLayout.minWidth = 48f * V2;
            countLayout.preferredWidth = 48f * V2;
            countLayout.flexibleWidth = 0f;
            SetFixedHeight(countLayout, 48f * V2);
            countInput.GetComponent<Image>().color = Color.clear;
            countInput.contentType = TMP_InputField.ContentType.IntegerNumber;
            countInput.keyboardType = TouchScreenKeyboardType.NumberPad;
            countInput.characterLimit = 2;
            countInput.textComponent.alignment = TextAlignmentOptions.Center;
            countInput.textComponent.fontStyle = FontStyles.Bold;
            countInput.textComponent.fontSize = 36f * V2;
            countInput.textComponent.GetComponent<ResponsiveTypography>().Configure(36f * V2);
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
            GameObject plus = CreateButton("SpaceCountPlusButton", counter.transform, "+", V2Primary, Color.white, 48f * V2, 48f * V2);
            StyleV2CircleButton(plus, "plus", Color.white);
            elements.Add(ReferenceForButton("minus", minus));
            elements.Add(new MultiRoomPrototypeElementReference("countInput", countInput.gameObject, input: countInput));
            elements.Add(ReferenceForButton("plus", plus));

            // Only shown while the typed count is invalid.
            TMP_Text validation = V2Text("CountValidation", body, "Choose between 1 and 20 spaces.", 13f,
                Hex("B42318"), 18f, TextAlignmentOptions.MidlineLeft);
            elements.Add(new MultiRoomPrototypeElementReference("validation", validation.gameObject, validation));
            validation.gameObject.SetActive(false);

            GameObject list = V2Column("SpaceNameList", body, 10f, TextAnchor.UpperLeft);
            for (int index = 1; index <= V2MaxSpaceRows; index++)
            {
                GameObject row = V2Row($"SpaceRow{index}", list.transform, 46f, 12f, TextAnchor.MiddleLeft);
                AddV2NumberBadge(row.transform, index, 28f);
                TMP_InputField nameInput = CreateV2TextField($"SpaceName{index}", row.transform,
                    $"Name space {index}, e.g. Study", 46f);
                nameInput.GetComponent<LayoutElement>().flexibleWidth = 1f;
                elements.Add(new MultiRoomPrototypeElementReference($"spaceRow{index}", row));
                elements.Add(new MultiRoomPrototypeElementReference($"spaceName{index}", nameInput.gameObject,
                    image: nameInput.GetComponent<Image>(), input: nameInput));
                row.SetActive(index <= MultiRoomPrototypeState.DefaultSpaceCount);
            }
        }

        private static GameObject AddV2NumberBadge(Transform parent, int number, float sizePx)
        {
            GameObject badge = CreateImage("Badge", parent, V2Primary, true, false, v2CardSprite);
            badge.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (sizePx * 0.5f * V2);
            SetFixedSize(badge.AddComponent<LayoutElement>(), sizePx * V2, sizePx * V2);
            TMP_Text label = V2Text("Number", badge.transform, number.ToString(), 12f, Color.white, sizePx,
                TextAlignmentOptions.Center, true);
            Stretch(label.rectTransform);
            label.GetComponent<LayoutElement>().ignoreLayout = true;
            return badge;
        }

        // Root image is the border (presenter switches it to primary for the focus border), child "Fill" is the surface.
        private static TMP_InputField CreateV2TextField(string name, Transform parent, string placeholder, float heightPx)
        {
            TMP_InputField input = CreateInputField(name, parent, string.Empty, placeholder);
            GameObject root = input.gameObject;
            UseV2Shape(root, 46f / (12f * V2));
            root.GetComponent<Image>().color = Border;
            GameObject fill = CreateImage("Fill", root.transform, Card, true, false, v2CardSprite);
            fill.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (12f * V2 - 4f);
            StretchInset(fill.GetComponent<RectTransform>(), 4f);
            fill.transform.SetAsFirstSibling();
            SetFixedHeight(root.GetComponent<LayoutElement>(), heightPx * V2);
            input.textViewport.offsetMin = new Vector2(14f * V2, 0f);
            input.textViewport.offsetMax = new Vector2(-14f * V2, 0f);
            foreach (TMP_Text text in new[] { input.textComponent, input.placeholder as TMP_Text })
            {
                if (text == null)
                    continue;
                text.fontSize = 15f * V2;
                text.GetComponent<ResponsiveTypography>().Configure(15f * V2);
                text.enableWordWrapping = false;
            }
            input.textComponent.color = Ink;
            if (input.placeholder is TMP_Text placeholderText)
                placeholderText.color = V2Muted;
            input.characterLimit = 40;
            input.onFocusSelectAll = false;
            root.AddComponent<MultiRoomV2TextField>().Configure(root.GetComponent<Image>(), Border, V2Primary);
            return input;
        }

        // ---- Step 4: How do your spaces connect (handoff screen 06) ----
        private static void PopulateConnectionsScreenV2(Transform content, List<MultiRoomPrototypeElementReference> elements)
        {
            Transform body = CreateV2Body(content, 18f);
            AddV2IntroPlain(body, elements, "How do your spaces connect?",
                "Open each space and tap the ones you can walk into from it.", 2, 2);
            GameObject list = V2Column("SpaceLinkList", body, 10f, TextAnchor.UpperLeft);
            AddV2LinkList(list.transform, elements, "link");
        }

        // Rows plus one shared chip panel; the presenter moves the panel into whichever row is open.
        private static void AddV2LinkList(Transform list, List<MultiRoomPrototypeElementReference> elements, string prefix)
        {
            for (int index = 1; index <= V2MaxSpaceRows; index++)
                CreateV2LinkRow(list, index, elements, prefix);
            GameObject panel = CreateUiObject(prefix + "Chips", list, typeof(MultiRoomFlowLayoutGroup), typeof(LayoutElement));
            MultiRoomFlowLayoutGroup flow = panel.GetComponent<MultiRoomFlowLayoutGroup>();
            flow.padding = V2Pad(14f, 14f, 2f, 14f);
            flow.childAlignment = TextAnchor.UpperLeft;
            flow.Configure(8f * V2, 8f * V2);
            for (int index = 1; index <= V2MaxSpaceRows; index++)
                CreateV2LinkChip(panel.transform, index, elements, prefix);
            elements.Add(new MultiRoomPrototypeElementReference(prefix + "Chips", panel));
            panel.SetActive(false);
        }

        private static void CreateV2LinkRow(Transform parent, int index, List<MultiRoomPrototypeElementReference> elements, string prefix)
        {
            GameObject row = CreateV2BorderedCard($"{prefix}Row{index}", parent, 0f, Border, Card, false, out Image fill);
            FitHeightToContent(row);
            row.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (14f * V2);
            fill.pixelsPerUnitMultiplier = 46f / (14f * V2 - 3f);
            ConfigureVertical(row.AddComponent<VerticalLayoutGroup>(), new RectOffset(), 0f, TextAnchor.UpperLeft);

            GameObject header = CreateImage("Header", row.transform, Color.clear, false, true);
            Button button = header.AddComponent<Button>();
            button.targetGraphic = header.GetComponent<Image>();
            button.transition = Selectable.Transition.None;
            SetFixedHeight(header.AddComponent<LayoutElement>(), 60f * V2);
            ConfigureHorizontal(header.AddComponent<HorizontalLayoutGroup>(), V2Pad(14f, 14f, 0f, 0f), 12f * V2,
                TextAnchor.MiddleLeft);
            AddV2NumberBadge(header.transform, index, 26f);
            GameObject copy = V2Column("Copy", header.transform, 1f, TextAnchor.MiddleLeft);
            TMP_Text name = V2Text("Name", copy.transform, $"space{index}", 15f, Ink, 20f,
                TextAlignmentOptions.MidlineLeft, true);
            TMP_Text summary = V2Text("Summary", copy.transform, "Not connected yet", 13f, V2Muted, 17f,
                TextAlignmentOptions.MidlineLeft);
            foreach (TMP_Text text in new[] { name, summary })
            {
                text.enableWordWrapping = false;
                text.overflowMode = TextOverflowModes.Ellipsis;
            }
            // Authored transforms stay unrotated (scene test); the presenter flips the chevron when open.
            GameObject chevronSlot = AddV2IconSlot("Chevron", header.transform, "chevron", V2Muted, 14f);
            Transform chevron = chevronSlot.transform.GetChild(0);

            elements.Add(new MultiRoomPrototypeElementReference($"{prefix}Row{index}", row, name, button,
                row.GetComponent<Image>(), selectedIndicator: chevron.gameObject));
            elements.Add(new MultiRoomPrototypeElementReference($"{prefix}Summary{index}", summary.gameObject, summary));
            row.SetActive(false);
        }

        private static void CreateV2LinkChip(Transform parent, int index, List<MultiRoomPrototypeElementReference> elements, string prefix)
        {
            GameObject chip = CreateV2BorderedCard($"{prefix}Chip{index}", parent, 44f * V2, Border, Card, true, out Image fill);
            chip.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (22f * V2);
            fill.pixelsPerUnitMultiplier = 46f / (22f * V2 - 3f);
            Button button = chip.AddComponent<Button>();
            button.targetGraphic = chip.GetComponent<Image>();
            button.transition = Selectable.Transition.None;
            ConfigureHorizontal(chip.AddComponent<HorizontalLayoutGroup>(), V2Pad(14f, 14f, 0f, 0f), 6f * V2,
                TextAnchor.MiddleCenter);
            GameObject check = AddV2IconSlot("Check", chip.transform, "check", V2Primary, 14f);
            TMP_Text label = V2Text("Label", chip.transform, $"space{index}", 14f, Ink, 20f, TextAlignmentOptions.MidlineLeft);
            label.enableWordWrapping = false;
            label.overflowMode = TextOverflowModes.Ellipsis;
            check.SetActive(false);
            elements.Add(new MultiRoomPrototypeElementReference($"{prefix}Chip{index}", chip, label, button,
                chip.GetComponent<Image>(), fill, check));
            chip.SetActive(false);
        }

        // ===== Redesign v2, screens 07 to 11 =====
        private static readonly Color V2Green = Hex("1F9D63");
        private static readonly Color V2GreenSoft = Hex("E7F6EF");
        private static readonly Color V2GreenLine = Hex("7FD1AE");
        private static readonly Color V2MapBackground = Hex("F3F4F9");

        private static GameObject V2CardColumn(string name, Transform parent, RectOffset padding, float gapPx, bool shadow = true)
        {
            GameObject card = CreateV2Card(name, parent, 0f, Card, shadow, out _);
            FitHeightToContent(card);
            ConfigureVertical(card.AddComponent<VerticalLayoutGroup>(), padding, gapPx * V2, TextAnchor.UpperLeft);
            return card;
        }

        private static GameObject AddV2RowDivider(Transform row)
        {
            GameObject divider = CreateImage("Divider", row, V2Line, false, false);
            RectTransform rect = divider.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.offsetMin = new Vector2(0f, -3f);
            rect.offsetMax = Vector2.zero;
            divider.AddComponent<LayoutElement>().ignoreLayout = true;
            return divider;
        }

        private static TMP_Text AddV2NoteRow(Transform parent, string name, string text, int lines)
        {
            GameObject row = V2Row(name, parent, 20f * lines, 12f, TextAnchor.UpperLeft);
            row.GetComponent<HorizontalLayoutGroup>().padding = V2Pad(4f, 0f, 0f, 0f);
            AddV2IconSlot("Info", row.transform, "info", V2Muted, 18f);
            TMP_Text label = V2Text("Text", row.transform, text, 15f, V2Muted, 20f * lines, TextAlignmentOptions.TopLeft);
            label.GetComponent<LayoutElement>().flexibleWidth = 1f;
            return label;
        }

        // Collapsed card with an info icon, a title and a chevron. The body is shown by the presenter.
        private static TMP_Text AddV2Disclosure(Transform parent, List<MultiRoomPrototypeElementReference> elements,
            string id, string title, string body, bool bordered)
        {
            GameObject card;
            if (bordered)
            {
                card = CreateV2BorderedCard(id + "Card", parent, 0f, Border, Card, false, out Image fill);
                card.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (14f * V2);
                fill.pixelsPerUnitMultiplier = 46f / (14f * V2 - 3f);
                FitHeightToContent(card);
                ConfigureVertical(card.AddComponent<VerticalLayoutGroup>(), new RectOffset(), 0f, TextAnchor.UpperLeft);
            }
            else
            {
                card = V2CardColumn(id + "Card", parent, new RectOffset(), 0f);
            }

            GameObject header = CreateImage("Header", card.transform, Color.clear, false, true);
            Button button = header.AddComponent<Button>();
            button.targetGraphic = header.GetComponent<Image>();
            button.transition = Selectable.Transition.None;
            SetFixedHeight(header.AddComponent<LayoutElement>(), 48f * V2);
            ConfigureHorizontal(header.AddComponent<HorizontalLayoutGroup>(), V2Pad(16f, 16f, 0f, 0f), 12f * V2,
                TextAnchor.MiddleLeft);
            AddV2IconSlot("Info", header.transform, "info", V2Secondary, 18f);
            TMP_Text titleText = V2Text("Title", header.transform, title, 15f, V2Secondary, 20f,
                TextAlignmentOptions.MidlineLeft, true);
            titleText.GetComponent<LayoutElement>().flexibleWidth = 1f;
            GameObject chevronSlot = AddV2IconSlot("Chevron", header.transform, "chevron", V2Muted, 14f);

            TMP_Text bodyText = V2Text("Body", card.transform, body, 15f, V2Muted, 21f, TextAlignmentOptions.TopLeft);
            FitHeightToContent(bodyText.gameObject);
            bodyText.margin = new Vector4(46f * V2, 0f, 16f * V2, 16f * V2);
            bodyText.gameObject.SetActive(false);

            elements.Add(new MultiRoomPrototypeElementReference(id, card, titleText, button,
                selectedIndicator: chevronSlot.transform.GetChild(0).gameObject));
            elements.Add(new MultiRoomPrototypeElementReference(id + "Body", bodyText.gameObject, bodyText));
            return bodyText;
        }

        private static GameObject CreateV2Switch(Transform parent, out GameObject knob)
        {
            GameObject track = CreateImage("Switch", parent, Hex("D5D8E2"), true, false, v2CardSprite);
            track.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (15f * V2);
            SetFixedSize(track.AddComponent<LayoutElement>(), 50f * V2, 30f * V2);
            knob = CreateImage("Knob", track.transform, Color.white, true, false, v2CardSprite);
            knob.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (13f * V2);
            RectTransform rect = knob.GetComponent<RectTransform>();
            rect.anchorMin = rect.anchorMax = new Vector2(0f, 0.5f);
            rect.pivot = new Vector2(0f, 0.5f);
            rect.sizeDelta = new Vector2(26f * V2, 26f * V2);
            rect.anchoredPosition = new Vector2(2f * V2, 0f);
            return track;
        }

        // Map of every space (rows by distance from space 1). Boxes are laid out at runtime by MultiRoomV2SpaceMap.
        private static void CreateV2SpaceMap(Transform parent, List<MultiRoomPrototypeElementReference> elements,
            string prefix, bool interactive)
        {
            GameObject area = CreateImage(prefix + "Map", parent, V2MapBackground, true, false, v2CardSprite);
            area.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (12f * V2);
            LayoutElement layout = area.AddComponent<LayoutElement>();
            SetFixedHeight(layout, 232f * V2);
            RectTransform areaRect = area.GetComponent<RectTransform>();

            GameObject lines = CreateUiObject("Links", area.transform);
            Stretch(lines.GetComponent<RectTransform>());
            GameObject lineTemplate = CreateImage("LinkTemplate", lines.transform, Hex("C3C7D4"), false, false);
            lineTemplate.SetActive(false);

            var nodes = new List<RectTransform>();
            for (int index = 1; index <= V2MaxSpaceRows; index++)
            {
                GameObject node = CreateV2BorderedCard($"{prefix}Node{index}", area.transform, 48f * V2, Hex("D5D8E2"), Card,
                    interactive, out Image fill);
                node.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (12f * V2);
                fill.pixelsPerUnitMultiplier = 46f / (12f * V2 - 3f);
                node.GetComponent<LayoutElement>().ignoreLayout = true;
                Button button = null;
                if (interactive)
                {
                    button = node.AddComponent<Button>();
                    button.targetGraphic = node.GetComponent<Image>();
                    button.transition = Selectable.Transition.None;
                }
                ConfigureVertical(node.AddComponent<VerticalLayoutGroup>(), V2Pad(6f, 6f, 6f, 6f), 0f, TextAnchor.MiddleCenter);
                GameObject top = CreateUiObject("Top", node.transform, typeof(LayoutElement));
                SetFixedHeight(top.GetComponent<LayoutElement>(), 16f * V2);
                TMP_Text number = V2Text("Number", top.transform, index.ToString(), 12f, V2Muted, 16f,
                    TextAlignmentOptions.Center, true);
                Stretch(number.rectTransform);
                number.GetComponent<LayoutElement>().ignoreLayout = true;
                GameObject check = AddV2Icon("Check", top.transform, "check", Color.white, 13f * V2);
                check.SetActive(false);
                TMP_Text name = V2Text("Name", node.transform, $"space{index}", 14f, Ink, 18f, TextAlignmentOptions.Center, true);
                name.enableWordWrapping = false;
                name.overflowMode = TextOverflowModes.Ellipsis;
                name.enableAutoSizing = true;
                name.fontSizeMin = 10f * V2;
                name.fontSizeMax = 15f * V2;
                elements.Add(new MultiRoomPrototypeElementReference($"{prefix}Node{index}", node, name, button,
                    node.GetComponent<Image>(), fill, check, number));
                nodes.Add(node.GetComponent<RectTransform>());
                node.SetActive(false);
            }

            MultiRoomV2SpaceMap map = area.AddComponent<MultiRoomV2SpaceMap>();
            map.Configure(areaRect, lines.GetComponent<RectTransform>(), lineTemplate.GetComponent<Image>(), nodes, layout,
                96f * V2, 48f * V2, 28f * V2, 16f * V2, 2f * V2);
            elements.Add(new MultiRoomPrototypeElementReference(prefix + "Map", area));
        }

        // ---- Step 5: Register tag (handoff screens 07a, 07b, 07c) ----
        private static void PopulateRegistrationScreenV2(Transform content, List<MultiRoomPrototypeElementReference> elements)
        {
            Transform body = CreateV2Body(content, 14f);
            AddV2IntroPlain(body, elements, "Register space 1 of 5", "Name this space, then tap its tag.", 1, 1);

            Transform field = CreateFlowRegion("SpaceConfigurationSection", body, 8f * V2, TextAnchor.UpperLeft);
            V2Text("SpaceNameLabel", field, "Space name", 13f, V2Secondary, 18f, TextAlignmentOptions.MidlineLeft, true);
            TMP_InputField input = CreateV2TextField("SpaceNameInput", field, "Name this space", 48f);
            input.text = "space1";
            elements.Add(new MultiRoomPrototypeElementReference("spaceInput", input.gameObject, input: input));

            GameObject card = V2CardColumn("RegistrationHeroCard", body, V2Pad(20f, 20f, 20f, 22f), 0f);
            card.GetComponent<VerticalLayoutGroup>().childAlignment = TextAnchor.UpperCenter;

            GameObject ready = V2Column("RegisterReady", card.transform, 12f, TextAnchor.UpperCenter);
            GameObject stage = CreateUiObject("TapAnimation", ready.transform, typeof(LayoutElement));
            SetFixedHeight(stage.GetComponent<LayoutElement>(), 120f * V2);
            Vector2 tagPosition = new Vector2(46f * V2, -4f * V2);
            GameObject ripple = CreateImage("Ripple", stage.transform, V2Primary, true, false, v2CardSprite);
            ripple.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (29f * V2);
            SetCenteredSize(ripple.GetComponent<RectTransform>(), 58f * V2, 58f * V2);
            ripple.GetComponent<RectTransform>().anchoredPosition = tagPosition;
            ripple.SetActive(false);
            GameObject tag = CreateV2BorderedCard("MethodIcon", stage.transform, 58f * V2, V2Primary, PrimarySoft, false, out Image tagFill);
            SetFixedSize(tag.GetComponent<LayoutElement>(), 58f * V2, 58f * V2);
            tag.GetComponent<Image>().preserveAspect = true;
            tag.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (12f * V2);
            tagFill.pixelsPerUnitMultiplier = 46f / (12f * V2 - 6f);
            tagFill.GetComponent<RectTransform>().offsetMin = new Vector2(6f, 6f);
            tagFill.GetComponent<RectTransform>().offsetMax = new Vector2(-6f, -6f);
            SetCenteredSize(tag.GetComponent<RectTransform>(), 58f * V2, 58f * V2);
            tag.GetComponent<RectTransform>().anchoredPosition = tagPosition;
            TMP_Text tagLabel = V2Text("Label", tag.transform, "TAG", 13f, V2Accent, 58f, TextAlignmentOptions.Center, true);
            Stretch(tagLabel.rectTransform);
            tagLabel.GetComponent<LayoutElement>().ignoreLayout = true;
            GameObject tapped = CreateImage("TapCheck", stage.transform, V2Green, true, false, v2CardSprite);
            tapped.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (13f * V2);
            SetCenteredSize(tapped.GetComponent<RectTransform>(), 26f * V2, 26f * V2);
            tapped.GetComponent<RectTransform>().anchoredPosition = tagPosition + new Vector2(26f * V2, 26f * V2);
            AddV2Icon("Glyph", tapped.transform, "check", Color.white, 14f * V2);
            tapped.SetActive(false);
            GameObject phone = CreateImage("Phone", stage.transform, Color.white, false, false,
                LoadV2Sprite(V2IllustrationFolder + "/phone-outline.png"));
            phone.GetComponent<Image>().preserveAspect = true;
            RectTransform phoneRect = phone.GetComponent<RectTransform>();
            SetCenteredSize(phoneRect, 82f * V2, 100f * V2);
            phoneRect.anchoredPosition = new Vector2(-50f * V2, 0f);
            stage.AddComponent<MultiRoomTagTapAnimation>().Configure(phoneRect, ripple.GetComponent<Image>(), tapped,
                -50f * V2, 2f * V2);

            TMP_Text instruction = V2Text("RegistrationInstruction", ready.transform,
                "Tap the back of your phone to the space1 tag", 16f, Ink, 44f, TextAlignmentOptions.Top, true);
            TMP_Text status = V2Text("RegistrationStatus", ready.transform, "Ready to register", 13f, V2Muted, 18f,
                TextAlignmentOptions.Center);
            elements.Add(new MultiRoomPrototypeElementReference("registrationInstruction", instruction.gameObject, instruction));
            elements.Add(new MultiRoomPrototypeElementReference("detail", status.gameObject, status));
            elements.Add(new MultiRoomPrototypeElementReference("registrationReady", ready));

            GameObject done = V2Column("RegisterDone", card.transform, 8f, TextAnchor.UpperCenter);
            GameObject circleRow = V2Row("CheckRow", done.transform, 72f, 0f, TextAnchor.MiddleCenter);
            GameObject circle = CreateImage("RegisteredCheck", circleRow.transform, V2Green, true, false, v2CardSprite);
            circle.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (36f * V2);
            SetFixedSize(circle.AddComponent<LayoutElement>(), 72f * V2, 72f * V2);
            AddV2Icon("Glyph", circle.transform, "check", Color.white, 32f * V2);
            V2Text("RegisteredTitle", done.transform, "Space registered", 20f, Ink, 26f, TextAlignmentOptions.Center, true);
            TMP_Text identifier = V2Text("RegistrationIdentifier", done.transform, "Tag •••• ----", 14f,
                V2Muted, 20f, TextAlignmentOptions.Center);
            elements.Add(new MultiRoomPrototypeElementReference("registrationIdentifier", identifier.gameObject, identifier));
            elements.Add(new MultiRoomPrototypeElementReference("registrationDone", done));
            done.SetActive(false);

            AddV2Disclosure(body, elements, "tagTip", "Where should the tag go?",
                "Place the physical tag near the entrance to this space so participants can reach it immediately before entering and immediately after leaving.",
                true);

            GameObject warning = CreateV2Card("TagWarning", body, 0f, Hex("FFF6E5"), false, out Image warningSurface);
            warningSurface.pixelsPerUnitMultiplier = 46f / (14f * V2);
            FitHeightToContent(warning);
            ConfigureHorizontal(warning.AddComponent<HorizontalLayoutGroup>(), V2Pad(16f, 16f, 14f, 14f), 12f * V2,
                TextAnchor.UpperLeft);
            AddV2IconSlot("Icon", warning.transform, "warning", Hex("8A5A0B"), 18f);
            TMP_Text warningText = V2Text("Text", warning.transform,
                "Keep this tag at space1's doorway. Don't swap it with another space's tag.", 15f, Hex("7A4B00"), 42f,
                TextAlignmentOptions.TopLeft);
            warningText.GetComponent<LayoutElement>().flexibleWidth = 1f;
            elements.Add(new MultiRoomPrototypeElementReference("tagWarning", warning, warningText));
            warning.SetActive(false);
        }

        // ---- Step 5: Review spaces (handoff screen 08) ----
        private static void PopulateAreaReviewScreenV2(Transform content, List<MultiRoomPrototypeElementReference> elements)
        {
            Transform body = CreateV2Body(content, 16f);
            TMP_Text title = V2Text("Title", body, "5 spaces mapped", 26f, Ink, 32f, TextAlignmentOptions.TopLeft, true);
            elements.Add(new MultiRoomPrototypeElementReference("title", title.gameObject, title));

            GameObject card = V2CardColumn("AreaRows", body, V2Pad(16f, 16f, 2f, 2f), 0f);
            for (int index = 1; index <= V2MaxSpaceRows; index++)
            {
                GameObject row = V2Row($"ReviewRow{index}", card.transform, 66f, 14f, TextAnchor.MiddleLeft);
                GameObject divider = AddV2RowDivider(row.transform);
                GameObject badge = CreateImage("Badge", row.transform, PrimarySoft, true, false, v2CardSprite);
                badge.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (8f * V2);
                SetFixedSize(badge.AddComponent<LayoutElement>(), 32f * V2, 32f * V2);
                TMP_Text number = V2Text("Number", badge.transform, index.ToString(), 15f, V2Accent, 32f,
                    TextAlignmentOptions.Center, true);
                Stretch(number.rectTransform);
                number.GetComponent<LayoutElement>().ignoreLayout = true;
                GameObject copy = V2Column("Copy", row.transform, 1f, TextAnchor.MiddleLeft);
                TMP_Text name = V2Text("Name", copy.transform, $"space{index}", 16f, Ink, 21f, TextAlignmentOptions.MidlineLeft, true);
                TMP_Text tag = V2Text("Tag", copy.transform, "Tag •••• ----", 14f, V2Muted, 19f,
                    TextAlignmentOptions.MidlineLeft);
                foreach (TMP_Text text in new[] { name, tag })
                {
                    text.enableWordWrapping = false;
                    text.overflowMode = TextOverflowModes.Ellipsis;
                }
                GameObject check = CreateImage("Registered", row.transform, V2Green, true, false, v2CardSprite);
                check.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (11f * V2);
                SetFixedSize(check.AddComponent<LayoutElement>(), 22f * V2, 22f * V2);
                AddV2Icon("Glyph", check.transform, "check", Color.white, 13f * V2);
                elements.Add(new MultiRoomPrototypeElementReference($"reviewRow{index}", row, name,
                    image: check.GetComponent<Image>(), selectedIndicator: divider));
                elements.Add(new MultiRoomPrototypeElementReference($"reviewTag{index}", tag.gameObject, tag));
                row.SetActive(false);
            }

            GameObject add = CreateImage("AddAnotherSpaceButton", body, Hex("C9C2F5"), false, true,
                LoadV2Sprite(V2IllustrationFolder + "/dashed-button.png"));
            Button addButton = add.AddComponent<Button>();
            addButton.targetGraphic = add.GetComponent<Image>();
            SetFixedHeight(add.AddComponent<LayoutElement>(), 48f * V2);
            ConfigureHorizontal(add.AddComponent<HorizontalLayoutGroup>(), new RectOffset(), 10f * V2, TextAnchor.MiddleCenter);
            AddV2IconSlot("Plus", add.transform, "plus", V2Accent, 16f);
            TMP_Text addLabel = V2Text("Label", add.transform, "Add a hallway or another space", 15f, V2Accent, 20f,
                TextAlignmentOptions.MidlineLeft, true);
            addLabel.enableWordWrapping = false;
            elements.Add(ReferenceForButton("addArea", add));

            // Kept for tests and diagnostics; the list above is what participants see.
            TMP_Text detail = V2Text("AreaSummary", body, "", 13f, V2Muted, 18f, TextAlignmentOptions.TopLeft);
            elements.Add(new MultiRoomPrototypeElementReference("detail", detail.gameObject, detail));
            detail.gameObject.SetActive(false);
        }

        // ---- Step 6: Select regions of interest (handoff screens 09a, 09b, 09c) ----
        private static void PopulateRoiSelectionScreenV2(Transform content, List<MultiRoomPrototypeElementReference> elements)
        {
            Transform body = CreateV2Body(content, 14f);
            AddV2IntroPlain(body, elements, "Select regions of interest",
                "Check your map, then tap the spaces you intentionally want to test.", 1, 2);

            GameObject tabs = CreateImage("ViewTabs", body, Hex("ECEEF4"), true, false, v2CardSprite);
            tabs.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (14f * V2);
            SetFixedHeight(tabs.AddComponent<LayoutElement>(), 48f * V2);
            HorizontalLayoutGroup tabLayout = tabs.AddComponent<HorizontalLayoutGroup>();
            ConfigureHorizontal(tabLayout, V2Pad(4f, 4f, 4f, 4f), 4f * V2, TextAnchor.MiddleCenter);
            tabLayout.childForceExpandWidth = true;
            foreach ((string id, string label) in new[] { ("mapTab", "Map"), ("listTab", "List") })
            {
                GameObject tab = CreateButton(label + "Tab", tabs.transform, label, Card, Ink, 40f * V2, 0f);
                UseV2Shape(tab, 46f / (10f * V2));
                TMP_Text tabLabel = tab.GetComponentInChildren<TMP_Text>();
                tabLabel.fontSize = 15f * V2;
                tabLabel.GetComponent<ResponsiveTypography>().Configure(15f * V2);
                elements.Add(ReferenceForButton(id, tab));
            }

            GameObject mapPanel = V2CardColumn("RoiMapPanel", body, V2Pad(16f, 16f, 16f, 14f), 14f);
            CreateV2SpaceMap(mapPanel.transform, elements, "roi", true);
            GameObject fixRow = V2Row("FixRow", mapPanel.transform, 40f, 12f, TextAnchor.MiddleLeft);
            TMP_Text wrong = V2Text("MapWrong", fixRow.transform, "Map wrong?", 15f, V2Muted, 20f, TextAlignmentOptions.MidlineLeft);
            wrong.GetComponent<LayoutElement>().flexibleWidth = 1f;
            GameObject fix = CreateV2BorderedCard("FixConnectionsButton", fixRow.transform, 40f * V2, Hex("D9D4FB"), Card, true,
                out Image fixFill);
            fix.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (12f * V2);
            fixFill.pixelsPerUnitMultiplier = 46f / (12f * V2 - 3f);
            Button fixButton = fix.AddComponent<Button>();
            fixButton.targetGraphic = fix.GetComponent<Image>();
            ConfigureHorizontal(fix.AddComponent<HorizontalLayoutGroup>(), V2Pad(16f, 16f, 0f, 0f), 8f * V2, TextAnchor.MiddleCenter);
            AddV2IconSlot("Pencil", fix.transform, "pencil", V2Accent, 14f);
            TMP_Text fixLabel = V2Text("Label", fix.transform, "Fix connections", 15f, V2Accent, 20f, TextAlignmentOptions.MidlineLeft, true);
            fixLabel.enableWordWrapping = false;
            elements.Add(ReferenceForButton("fixConnections", fix));
            elements.Add(new MultiRoomPrototypeElementReference("roiMapPanel", mapPanel));

            GameObject listPanel = V2Column("RoiListPanel", body, 14f, TextAnchor.UpperLeft);
            GameObject all = CreateV2Card("WholeHomeCard", listPanel.transform, 60f * V2, Card, true, out Image allSurface);
            allSurface.raycastTarget = true;
            Button allButton = all.AddComponent<Button>();
            allButton.targetGraphic = allSurface;
            allButton.transition = Selectable.Transition.None;
            ConfigureHorizontal(all.AddComponent<HorizontalLayoutGroup>(), V2Pad(16f, 16f, 0f, 0f), 12f * V2, TextAnchor.MiddleLeft);
            TMP_Text allLabel = V2Text("Label", all.transform, "All spaces", 16f, Ink, 21f, TextAlignmentOptions.MidlineLeft, true);
            allLabel.GetComponent<LayoutElement>().flexibleWidth = 1f;
            GameObject allSwitch = CreateV2Switch(all.transform, out GameObject allKnob);
            elements.Add(new MultiRoomPrototypeElementReference("wholeHome", all, allLabel, allButton,
                allSwitch.GetComponent<Image>(), selectedIndicator: allKnob));

            GameObject list = V2CardColumn("DynamicSpaceList", listPanel.transform, V2Pad(16f, 16f, 2f, 2f), 0f);
            elements.Add(new MultiRoomPrototypeElementReference("spaceList", list));
            for (int index = 1; index <= V2MaxSpaceRows; index++)
            {
                GameObject row = CreateImage($"RoiRow{index}", list.transform, Color.clear, false, true);
                Button rowButton = row.AddComponent<Button>();
                rowButton.targetGraphic = row.GetComponent<Image>();
                rowButton.transition = Selectable.Transition.None;
                SetFixedHeight(row.AddComponent<LayoutElement>(), 56f * V2);
                ConfigureHorizontal(row.AddComponent<HorizontalLayoutGroup>(), new RectOffset(), 14f * V2, TextAnchor.MiddleLeft);
                GameObject divider = AddV2RowDivider(row.transform);
                AddV2NumberBadge(row.transform, index, 26f);
                TMP_Text name = V2Text("Name", row.transform, $"space{index}", 16f, Ink, 21f, TextAlignmentOptions.MidlineLeft);
                name.GetComponent<LayoutElement>().flexibleWidth = 1f;
                name.enableWordWrapping = false;
                name.overflowMode = TextOverflowModes.Ellipsis;
                GameObject toggle = CreateV2Switch(row.transform, out GameObject knob);
                elements.Add(new MultiRoomPrototypeElementReference($"roiRow{index}", row, name, rowButton,
                    toggle.GetComponent<Image>(), selectedIndicator: knob));
                elements.Add(new MultiRoomPrototypeElementReference($"roiDivider{index}", divider));
                row.SetActive(false);
            }
            elements.Add(new MultiRoomPrototypeElementReference("roiListPanel", listPanel));
            listPanel.SetActive(false);

            AddV2NoteRow(body, "ScopeNote",
                "Spaces you don't pick could still have cameras. They just won't be checked this time.", 2);
            TMP_Text detail = V2Text("RoiSummary", body, "", 13f, V2Muted, 18f, TextAlignmentOptions.TopLeft);
            elements.Add(new MultiRoomPrototypeElementReference("detail", detail.gameObject, detail));
            detail.gameObject.SetActive(false);

            // Content -> Viewport -> ScrollView -> screen root. The presenter lifts the sheet above the header and footer when open.
            BuildFixConnectionsSheet(content.parent.parent.parent, elements);
        }

        private static void BuildFixConnectionsSheet(Transform screenRoot, List<MultiRoomPrototypeElementReference> elements)
        {
            GameObject sheet = CreateImage("FixConnectionsSheet", screenRoot, new Color(0.09f, 0.10f, 0.17f, 0.45f), false, true);
            Stretch(sheet.GetComponent<RectTransform>());
            sheet.AddComponent<LayoutElement>().ignoreLayout = true;

            GameObject panel = CreateImage("Panel", sheet.transform, Background, true, true, v2CardSprite);
            panel.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (24f * V2);
            RectTransform panelRect = panel.GetComponent<RectTransform>();
            panelRect.anchorMin = new Vector2(0f, 0f);
            panelRect.anchorMax = new Vector2(1f, 0.86f);
            panelRect.pivot = new Vector2(0.5f, 0f);
            panelRect.offsetMin = new Vector2(0f, -80f);
            panelRect.offsetMax = Vector2.zero;
            ConfigureVertical(panel.AddComponent<VerticalLayoutGroup>(), V2Pad(20f, 20f, 10f, 24f + 80f / V2), 12f * V2,
                TextAnchor.UpperLeft);

            GameObject handleRow = V2Row("HandleRow", panel.transform, 5f, 0f, TextAnchor.MiddleCenter);
            GameObject handle = CreateImage("Handle", handleRow.transform, Hex("C9CDD9"), true, false, v2CardSprite);
            handle.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (2.5f * V2);
            SetFixedSize(handle.AddComponent<LayoutElement>(), 40f * V2, 5f * V2);

            GameObject header = V2Row("SheetHeader", panel.transform, 48f, 12f, TextAnchor.MiddleLeft);
            TMP_Text title = V2Text("Title", header.transform, "Fix connections", 26f, Ink, 32f, TextAlignmentOptions.MidlineLeft, true);
            title.GetComponent<LayoutElement>().flexibleWidth = 1f;
            GameObject close = CreateButton("CloseSheet", header.transform, "", Border, Ink, 44f * V2, 44f * V2);
            StyleV2CircleButton(close, "close", Ink, Card);
            elements.Add(ReferenceForButton("fixClose", close));
            V2Text("Subtitle", panel.transform, "Your tags and picks stay the same.", 15f, V2Muted, 21f, TextAlignmentOptions.TopLeft);

            GameObject scrollObject = CreateUiObject("SheetScroll", panel.transform, typeof(ScrollRect), typeof(LayoutElement));
            LayoutElement scrollLayout = scrollObject.GetComponent<LayoutElement>();
            scrollLayout.minHeight = 100f;
            scrollLayout.flexibleHeight = 1f;
            GameObject viewport = CreateImage("Viewport", scrollObject.transform, Color.clear, false, true);
            viewport.AddComponent<RectMask2D>();
            Stretch(viewport.GetComponent<RectTransform>());
            GameObject list = CreateUiObject("Content", viewport.transform, typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            RectTransform listRect = list.GetComponent<RectTransform>();
            listRect.anchorMin = new Vector2(0f, 1f);
            listRect.anchorMax = new Vector2(1f, 1f);
            listRect.pivot = new Vector2(0.5f, 1f);
            listRect.anchoredPosition = Vector2.zero;
            listRect.sizeDelta = Vector2.zero;
            ConfigureVertical(list.GetComponent<VerticalLayoutGroup>(), new RectOffset(0, 0, 2, 4), 10f * V2, TextAnchor.UpperLeft);
            list.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            ScrollRect scroll = scrollObject.GetComponent<ScrollRect>();
            scroll.viewport = viewport.GetComponent<RectTransform>();
            scroll.content = listRect;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 34f;
            AddV2LinkList(list.transform, elements, "fix");

            GameObject update = CreateButton("UpdateMapButton", panel.transform, "Update map", V2Primary, Color.white, 52f * V2, 0f);
            UseV2Shape(update, 1.2f);
            StyleV2ButtonLabel(update.GetComponentInChildren<TMP_Text>());
            elements.Add(ReferenceForButton("fixUpdate", update));
            elements.Add(new MultiRoomPrototypeElementReference("fixSheet", sheet));
            sheet.SetActive(false);
        }

        // ---- Step 7: Rounds (handoff screen 10) ----
        private static void PopulateGroupsScreenV2(Transform content, List<MultiRoomPrototypeElementReference> elements)
        {
            Transform body = CreateV2Body(content, 14f);
            AddV2IntroPlain(body, elements, "1 round created", "Connected spaces are checked in separate rounds.", 1, 2);

            GameObject card = V2CardColumn("RoundPreviewCard", body, V2Pad(16f, 16f, 14f, 16f), 14f);
            GameObject nav = V2Row("RoundNav", card.transform, 44f, 12f, TextAnchor.MiddleCenter);
            foreach ((string id, string icon, bool first) in new[] { ("prevRound", "back", true), ("nextRound", "next", false) })
            {
                if (!first)
                {
                    GameObject centre = V2Column("RoundHeading", nav.transform, 1f, TextAnchor.MiddleCenter);
                    TMP_Text roundTitle = V2Text("RoundTitle", centre.transform, "Round 1 of 1", 17f, Ink, 22f, TextAlignmentOptions.Center, true);
                    TMP_Text roundDetail = V2Text("RoundDetail", centre.transform, "Checking space1 · 4 actions", 14f, V2Muted, 19f,
                        TextAlignmentOptions.Center);
                    roundDetail.enableWordWrapping = false;
                    roundDetail.overflowMode = TextOverflowModes.Ellipsis;
                    elements.Add(new MultiRoomPrototypeElementReference("roundTitle", roundTitle.gameObject, roundTitle));
                    elements.Add(new MultiRoomPrototypeElementReference("roundDetail", roundDetail.gameObject, roundDetail));
                }
                GameObject arrow = CreateV2BorderedCard(id == "prevRound" ? "PreviousRound" : "NextRound", nav.transform, 44f * V2,
                    Border, Card, true, out Image arrowFill);
                SetFixedSize(arrow.GetComponent<LayoutElement>(), 44f * V2, 44f * V2);
                arrow.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (12f * V2);
                arrowFill.pixelsPerUnitMultiplier = 46f / (12f * V2 - 3f);
                Button arrowButton = arrow.AddComponent<Button>();
                arrowButton.targetGraphic = arrow.GetComponent<Image>();
                arrowButton.transition = Selectable.Transition.None;
                GameObject glyph = AddV2Icon("Glyph", arrow.transform, icon, Ink, 16f * V2);
                elements.Add(new MultiRoomPrototypeElementReference(id, arrow, null, arrowButton, arrow.GetComponent<Image>(),
                    arrowFill, glyph));
            }

            CreateV2SpaceMap(card.transform, elements, "round", false);
            GameObject legend = V2Row("Legend", card.transform, 22f, 8f, TextAnchor.MiddleLeft);
            legend.GetComponent<HorizontalLayoutGroup>().padding = V2Pad(4f, 0f, 0f, 0f);
            GameObject checking = CreateImage("CheckingSwatch", legend.transform, V2Primary, true, false, v2CardSprite);
            checking.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (4f * V2);
            SetFixedSize(checking.AddComponent<LayoutElement>(), 16f * V2, 16f * V2);
            V2Text("CheckingLabel", legend.transform, "Checking this round", 14f, V2Secondary, 20f, TextAlignmentOptions.MidlineLeft)
                .enableWordWrapping = false;
            AddV2Spacer(legend.transform, 0f);
            legend.transform.GetChild(legend.transform.childCount - 1).GetComponent<LayoutElement>().minWidth = 8f * V2;
            GameObject wait = CreateV2BorderedCard("WaitSwatch", legend.transform, 16f * V2, V2GreenLine, V2GreenSoft, false, out Image waitFill);
            SetFixedSize(wait.GetComponent<LayoutElement>(), 16f * V2, 16f * V2);
            wait.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (4f * V2);
            waitFill.pixelsPerUnitMultiplier = 46f / (4f * V2 - 3f);
            V2Text("WaitLabel", legend.transform, "Wait here", 14f, V2Secondary, 20f, TextAlignmentOptions.MidlineLeft)
                .enableWordWrapping = false;

            GameObject list = V2CardColumn("RoundList", body, V2Pad(16f, 16f, 2f, 2f), 0f);
            for (int index = 1; index <= V2MaxSpaceRows; index++)
            {
                GameObject row = V2Row($"RoundRow{index}", list.transform, 50f, 12f, TextAnchor.MiddleLeft);
                GameObject divider = AddV2RowDivider(row.transform);
                TMP_Text label = V2Text("Label", row.transform, $"<b>Round {index}</b> · space{index}", 16f, Ink, 21f,
                    TextAlignmentOptions.MidlineLeft);
                label.GetComponent<LayoutElement>().flexibleWidth = 1f;
                label.enableWordWrapping = false;
                label.overflowMode = TextOverflowModes.Ellipsis;
                TMP_Text actions = V2Text("Actions", row.transform, "4 actions", 16f, V2Muted, 21f, TextAlignmentOptions.MidlineRight);
                actions.enableWordWrapping = false;
                elements.Add(new MultiRoomPrototypeElementReference($"roundRow{index}", row, label, selectedIndicator: divider));
                elements.Add(new MultiRoomPrototypeElementReference($"roundActions{index}", actions.gameObject, actions));
                row.SetActive(false);
            }

            TMP_Text details = AddV2Disclosure(body, elements, "groupDetails", "Study details", "", false);
            elements.Add(new MultiRoomPrototypeElementReference("detail", details.gameObject, details));
        }

        // ---- Setup complete: Ready to start (handoff screen 11) ----
        private static void PopulateReadinessScreenV2(Transform content, List<MultiRoomPrototypeElementReference> elements)
        {
            Transform body = CreateV2Body(content, 14f);
            GameObject iconRow = V2Row("ReadyIconRow", body, 72f, 0f, TextAnchor.MiddleCenter);
            GameObject outer = CreateImage("ReadyIcon", iconRow.transform, PrimarySoft, true, false, v2CardSprite);
            outer.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (36f * V2);
            SetFixedSize(outer.AddComponent<LayoutElement>(), 72f * V2, 72f * V2);
            GameObject inner = CreateImage("Inner", outer.transform, V2Primary, true, false, v2CardSprite);
            inner.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (23f * V2);
            SetCenteredSize(inner.GetComponent<RectTransform>(), 46f * V2, 46f * V2);
            AddV2Icon("Glyph", inner.transform, "play", Color.white, 20f * V2);
            elements.Add(new MultiRoomPrototypeElementReference("readyIcon", iconRow));

            // 13 and 17: small purple label above "Wait in the safe area".
            TMP_Text waitEyebrow = V2Text("WaitEyebrow", body, "READY", 13f, V2Accent, 18f, TextAlignmentOptions.Top, true);
            waitEyebrow.characterSpacing = 8f;
            elements.Add(new MultiRoomPrototypeElementReference("waitEyebrow", waitEyebrow.gameObject, waitEyebrow));
            waitEyebrow.gameObject.SetActive(false);

            TMP_Text title = V2Text("Title", body, "Ready to start", 26f, Ink, 32f, TextAlignmentOptions.Top, true);
            FitHeightToContent(title.gameObject); // two-line titles ("Interrupted experiment details") must not overlap the text below
            TMP_Text text = V2Text("Body", body,
                "The app tells you where to go and when. It starts with 5 minutes of waiting.", 15f, V2Muted, 42f,
                TextAlignmentOptions.Top);
            FitHeightToContent(text.gameObject);
            elements.Add(new MultiRoomPrototypeElementReference("title", title.gameObject, title));
            elements.Add(new MultiRoomPrototypeElementReference("body", text.gameObject, text));

            GameObject summary = V2Column("ReadySummary", body, 14f, TextAnchor.UpperLeft);
            GameObject card = V2CardColumn("SummaryCard", summary.transform, V2Pad(16f, 16f, 2f, 2f), 0f);
            foreach ((string id, string label, bool first) in new[]
                     { ("readyMapped", "Spaces mapped", true), ("readyTargets", "Spaces to test", false), ("readyRounds", "Rounds", false) })
            {
                GameObject row = V2Row(label.Replace(" ", "") + "Row", card.transform, 50f, 12f, TextAnchor.MiddleLeft);
                if (!first)
                    AddV2RowDivider(row.transform);
                TMP_Text name = V2Text("Label", row.transform, label, 16f, V2Muted, 21f, TextAlignmentOptions.MidlineLeft);
                name.enableWordWrapping = false;
                SetFixedSize(name.GetComponent<LayoutElement>(), 120f * V2, 21f * V2);
                TMP_Text value = V2Text("Value", row.transform, "0", 16f, Ink, 42f, TextAlignmentOptions.MidlineRight, true);
                value.GetComponent<LayoutElement>().flexibleWidth = 1f;
                value.overflowMode = TextOverflowModes.Ellipsis;
                elements.Add(new MultiRoomPrototypeElementReference(id, value.gameObject, value));
            }
            AddV2NoteRow(summary.transform, "WaitNote", "While waiting, go to a space that isn't currently being tested.", 2);
            AddV2Disclosure(summary.transform, elements, "readyDetails", "Study details", "", false);
            elements.Add(new MultiRoomPrototypeElementReference("readySummary", summary));

            AddV2WaitingView(body, elements);
            BuildSessionDetailsSheet(content.parent.parent.parent, elements);

            AddV2RecoveryOptions(body, elements);
            // 19a "Error details" / 19b "Recovery details": the status text lives in a collapsed dropdown.
            AddV2Disclosure(body, elements, "statusDetails", "Error details", "", false);
            elements.Single(element => element.Id == "statusDetails").Target.SetActive(false);

            // Status text for starting, recovering, failed or interrupted sessions.
            GameObject live = V2CardColumn("LiveDetailCard", body, V2Pad(16f, 16f, 14f, 14f), 0f);
            TMP_Text detail = V2Text("Detail", live.transform, "", 14f, Ink, 20f, TextAlignmentOptions.TopLeft);
            FitHeightToContent(detail.gameObject);
            elements.Add(new MultiRoomPrototypeElementReference("detail", detail.gameObject, detail));
            elements.Add(new MultiRoomPrototypeElementReference("liveDetail", live));
            live.SetActive(false);
        }


        // ---- Live study: waiting (handoff part 2, screens 13, 16, 17) ----
        private static TMP_Text AddV2Pill(Transform parent, string name, string text, Color fill, Color textColor)
        {
            GameObject pill = CreateImage(name, parent, fill, true, false, v2CardSprite);
            pill.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (16f * V2);
            LayoutElement layout = pill.AddComponent<LayoutElement>();
            SetFixedHeight(layout, 32f * V2);
            ConfigureHorizontal(pill.AddComponent<HorizontalLayoutGroup>(), V2Pad(12f, 12f, 0f, 0f), 0f, TextAnchor.MiddleCenter);
            TMP_Text label = V2Text("Label", pill.transform, text, 15f, textColor, 20f, TextAlignmentOptions.Center, true);
            label.enableWordWrapping = false;
            return label;
        }

        private static GameObject AddV2Dot(Transform parent, Color color)
        {
            GameObject slot = CreateUiObject("Dot", parent, typeof(LayoutElement));
            SetFixedSize(slot.GetComponent<LayoutElement>(), 12f * V2, 12f * V2);
            GameObject dot = CreateImage("Fill", slot.transform, color, true, false, v2CardSprite);
            dot.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (5f * V2);
            SetCenteredSize(dot.GetComponent<RectTransform>(), 10f * V2, 10f * V2);
            return slot;
        }

        private static void AddV2WaitingView(Transform body, List<MultiRoomPrototypeElementReference> elements)
        {
            GameObject view = V2Column("WaitingView", body, 14f, TextAnchor.UpperCenter);

            GameObject banner = CreateV2Card("RoundBanner", view.transform, 0f, V2Primary, true, out Image bannerSurface);
            bannerSurface.pixelsPerUnitMultiplier = 46f / (16f * V2);
            FitHeightToContent(banner);
            ConfigureHorizontal(banner.AddComponent<HorizontalLayoutGroup>(), V2Pad(18f, 18f, 14f, 14f), 14f * V2, TextAnchor.MiddleLeft);
            AddV2IconSlot("Icon", banner.transform, "refresh", Color.white, 22f);
            GameObject bannerCopy = V2Column("Copy", banner.transform, 2f, TextAnchor.UpperLeft);
            TMP_Text bannerTitle = V2Text("Title", bannerCopy.transform, "New round: Round 2 of 2", 17f, Color.white, 22f,
                TextAlignmentOptions.TopLeft, true);
            TMP_Text bannerLine = V2Text("Line", bannerCopy.transform, "Now testing the Study. Your waiting spot changed.", 14f,
                Hex("E6E2FF"), 19f, TextAlignmentOptions.TopLeft);
            FitHeightToContent(bannerLine.gameObject);
            elements.Add(new MultiRoomPrototypeElementReference("roundBanner", banner, bannerTitle));
            elements.Add(new MultiRoomPrototypeElementReference("roundBannerLine", bannerLine.gameObject, bannerLine));
            banner.SetActive(false);

            // Shown during the wait after a target space finishes analysis ("Kitchen analysis done").
            GameObject done = CreateV2Card("AnalysisBanner", view.transform, 0f, V2GreenSoft, true, out Image doneSurface);
            doneSurface.pixelsPerUnitMultiplier = 46f / (16f * V2);
            FitHeightToContent(done);
            ConfigureHorizontal(done.AddComponent<HorizontalLayoutGroup>(), V2Pad(18f, 18f, 14f, 14f), 14f * V2, TextAnchor.MiddleLeft);
            AddV2IconSlot("Icon", done.transform, "check", Hex("17794B"), 22f);
            GameObject doneCopy = V2Column("Copy", done.transform, 2f, TextAnchor.UpperLeft);
            TMP_Text doneTitle = V2Text("Title", doneCopy.transform, "Kitchen analysis done", 17f, Hex("17794B"), 22f,
                TextAlignmentOptions.TopLeft, true);
            TMP_Text doneLine = V2Text("Line", doneCopy.transform, "1 flagged. More in Session details.", 15f,
                Hex("2E5E47"), 19f, TextAlignmentOptions.TopLeft);
            FitHeightToContent(doneLine.gameObject);
            elements.Add(new MultiRoomPrototypeElementReference("analysisBanner", done, doneTitle));
            elements.Add(new MultiRoomPrototypeElementReference("analysisBannerLine", doneLine.gameObject, doneLine));
            done.SetActive(false);

            TMP_Text room = V2Text("WaitSubtitle", view.transform, "Wait in the Living room.", 16f, V2Secondary, 22f,
                TextAlignmentOptions.Top);
            elements.Add(new MultiRoomPrototypeElementReference("waitSubtitle", room.gameObject, room));

            AddV2TimerRing(view.transform, "Phase 1 · next action in", "5:00", out TMP_Text timerLabel, out TMP_Text clock,
                out Image progressImage);
            progressImage.fillAmount = 0.85f;
            elements.Add(new MultiRoomPrototypeElementReference("waitTimerLabel", timerLabel.gameObject, timerLabel));
            elements.Add(new MultiRoomPrototypeElementReference("waitClock", clock.gameObject, clock, image: progressImage));

            TMP_Text line = V2Text("WaitLine", view.transform, "When the timer ends, the app will tell you what to do next.",
                15f, V2Muted, 21f, TextAlignmentOptions.Top);
            FitHeightToContent(line.gameObject);
            elements.Add(new MultiRoomPrototypeElementReference("waitLine", line.gameObject, line));

            GameObject rows = V2CardColumn("WaitRows", view.transform, V2Pad(16f, 16f, 2f, 2f), 0f);
            foreach ((string id, string label, Color dot, Color fill, Color text, bool first) in new[]
                     {
                         ("waitRoom", "Wait here", Hex("39B996"), V2GreenSoft, Hex("17794B"), true),
                         ("waitTarget", "Next target", V2Primary, PrimarySoft, V2Accent, false),
                         ("waitAnalysis", "Analysis", Color.clear, Hex("ECEEF4"), V2Secondary, false)
                     })
            {
                GameObject row = V2Row(label.Replace(" ", "") + "Row", rows.transform, 54f, 12f, TextAnchor.MiddleLeft);
                if (!first)
                    AddV2RowDivider(row.transform);
                if (dot.a > 0f)
                    AddV2Dot(row.transform, dot);
                TMP_Text name = V2Text("Label", row.transform, label, 16f, Ink, 21f, TextAlignmentOptions.MidlineLeft);
                name.GetComponent<LayoutElement>().flexibleWidth = 1f;
                name.enableWordWrapping = false;
                elements.Add(new MultiRoomPrototypeElementReference(id, row, AddV2Pill(row.transform, "Pill", "-", fill, text)));
            }

            // Same collapsed "Study details" as the action screens, so testing info is one tap away while waiting.
            AddV2Disclosure(view.transform, elements, "waitDetails", "Study details", "", false);

            GameObject mapCard = V2CardColumn("MiniMapCard", view.transform, V2Pad(16f, 16f, 14f, 14f), 10f);
            GameObject mapHeader = V2Row("Header", mapCard.transform, 20f, 8f, TextAnchor.MiddleLeft);
            TMP_Text roundLabel = V2Text("Round", mapHeader.transform, "Round 1 of 2", 16f, Ink, 20f, TextAlignmentOptions.MidlineLeft, true);
            roundLabel.GetComponent<LayoutElement>().flexibleWidth = 1f;
            roundLabel.enableWordWrapping = false;
            V2Text("Hint", mapHeader.transform, "Drag or zoom in full view", 13f, V2Muted, 18f, TextAlignmentOptions.MidlineRight)
                .enableWordWrapping = false;
            elements.Add(new MultiRoomPrototypeElementReference("waitRound", roundLabel.gameObject, roundLabel));
            GameObject mini = CreateImage("MiniMap", mapCard.transform, V2MapBackground, true, false, v2CardSprite);
            mini.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (12f * V2);
            SetFixedHeight(mini.AddComponent<LayoutElement>(), 72f * V2);
            ConfigureHorizontal(mini.AddComponent<HorizontalLayoutGroup>(), V2Pad(20f, 20f, 14f, 14f), 0f, TextAnchor.MiddleCenter);
            foreach ((string id, string name, string caption, Color border, Color fill, Color text) in new[]
                     {
                         ("miniTarget", "Kitchen", "Next target", Hex("B9B0F5"), PrimarySoft, V2Accent),
                         ("miniRoom", "Living room", "Wait here", V2GreenLine, V2GreenSoft, Hex("17794B"))
                     })
            {
                if (id == "miniRoom")
                {
                    GameObject link = CreateImage("Link", mini.transform, Hex("4A4E63"), false, false);
                    LayoutElement linkLayout = link.AddComponent<LayoutElement>();
                    SetFixedHeight(linkLayout, 2f * V2);
                    linkLayout.flexibleWidth = 1f;
                    linkLayout.minWidth = 20f * V2;
                    elements.Add(new MultiRoomPrototypeElementReference("miniLink", link));
                }
                GameObject node = CreateV2BorderedCard(id + "Node", mini.transform, 44f * V2, border, fill, false, out Image nodeFill);
                SetFixedSize(node.GetComponent<LayoutElement>(), 104f * V2, 44f * V2);
                node.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (12f * V2);
                nodeFill.pixelsPerUnitMultiplier = 46f / (12f * V2 - 3f);
                ConfigureVertical(node.AddComponent<VerticalLayoutGroup>(), V2Pad(6f, 6f, 4f, 4f), 0f, TextAnchor.MiddleCenter);
                TMP_Text nodeName = V2Text("Name", node.transform, name, 14f, text, 18f, TextAlignmentOptions.Center, true);
                nodeName.enableWordWrapping = false;
                nodeName.overflowMode = TextOverflowModes.Ellipsis;
                V2Text("Caption", node.transform, caption, 11f, text, 14f, TextAlignmentOptions.Center);
                elements.Add(new MultiRoomPrototypeElementReference(id, node, nodeName));
            }

            GameObject details = CreateV2BorderedCard("SessionDetailsButton", view.transform, 48f * V2, Border, Background, true, out Image detailsFill);
            details.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (14f * V2);
            detailsFill.pixelsPerUnitMultiplier = 46f / (14f * V2 - 3f);
            Button detailsButton = details.AddComponent<Button>();
            detailsButton.targetGraphic = details.GetComponent<Image>();
            detailsButton.transition = Selectable.Transition.None;
            ConfigureHorizontal(details.AddComponent<HorizontalLayoutGroup>(), V2Pad(16f, 16f, 0f, 0f), 12f * V2, TextAnchor.MiddleLeft);
            TMP_Text detailsLabel = V2Text("Label", details.transform, "Session details", 15f, V2Muted, 20f, TextAlignmentOptions.MidlineLeft);
            detailsLabel.GetComponent<LayoutElement>().flexibleWidth = 1f;
            AddV2IconSlot("Chevron", details.transform, "chevron", V2Muted, 14f);
            elements.Add(ReferenceForButton("sessionDetails", details));

            elements.Add(new MultiRoomPrototypeElementReference("waitingView", view));
            view.SetActive(false);
        }

        // ---- Live study: Session details sheet (handoff part 2, screen 14) ----
        private static void BuildSessionDetailsSheet(Transform screenRoot, List<MultiRoomPrototypeElementReference> elements)
        {
            GameObject sheet = CreateImage("SessionDetailsSheet", screenRoot, new Color(0.09f, 0.10f, 0.17f, 0.45f), false, true);
            Stretch(sheet.GetComponent<RectTransform>());
            sheet.AddComponent<LayoutElement>().ignoreLayout = true;
            GameObject panel = CreateImage("Panel", sheet.transform, Card, true, true, v2CardSprite);
            panel.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (24f * V2);
            RectTransform panelRect = panel.GetComponent<RectTransform>();
            panelRect.anchorMin = new Vector2(0f, 0f);
            panelRect.anchorMax = new Vector2(1f, 0.68f);
            panelRect.pivot = new Vector2(0.5f, 0f);
            panelRect.offsetMin = new Vector2(0f, -80f);
            panelRect.offsetMax = Vector2.zero;
            ConfigureVertical(panel.AddComponent<VerticalLayoutGroup>(), V2Pad(20f, 20f, 10f, 16f + 80f / V2), 10f * V2,
                TextAnchor.UpperLeft);
            GameObject handleRow = V2Row("HandleRow", panel.transform, 5f, 0f, TextAnchor.MiddleCenter);
            GameObject handle = CreateImage("Handle", handleRow.transform, Hex("C9CDD9"), true, false, v2CardSprite);
            handle.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (2.5f * V2);
            SetFixedSize(handle.AddComponent<LayoutElement>(), 40f * V2, 5f * V2);
            GameObject header = V2Row("SheetHeader", panel.transform, 48f, 12f, TextAnchor.MiddleLeft);
            TMP_Text title = V2Text("Title", header.transform, "Session details", 22f, Ink, 28f, TextAlignmentOptions.MidlineLeft, true);
            title.GetComponent<LayoutElement>().flexibleWidth = 1f;
            GameObject close = CreateButton("CloseSessionDetails", header.transform, "", Border, Ink, 44f * V2, 44f * V2);
            StyleV2CircleButton(close, "close", Ink, Card);
            elements.Add(ReferenceForButton("sessionClose", close));

            GameObject scrollObject = CreateUiObject("SheetScroll", panel.transform, typeof(ScrollRect), typeof(LayoutElement));
            LayoutElement scrollLayout = scrollObject.GetComponent<LayoutElement>();
            scrollLayout.minHeight = 100f;
            scrollLayout.flexibleHeight = 1f;
            GameObject viewport = CreateImage("Viewport", scrollObject.transform, Color.clear, false, true);
            viewport.AddComponent<RectMask2D>();
            Stretch(viewport.GetComponent<RectTransform>());
            GameObject list = CreateUiObject("Content", viewport.transform, typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            RectTransform listRect = list.GetComponent<RectTransform>();
            listRect.anchorMin = new Vector2(0f, 1f);
            listRect.anchorMax = new Vector2(1f, 1f);
            listRect.pivot = new Vector2(0.5f, 1f);
            listRect.sizeDelta = Vector2.zero;
            ConfigureVertical(list.GetComponent<VerticalLayoutGroup>(), new RectOffset(0, 0, 0, 8), 0f, TextAnchor.UpperLeft);
            list.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            ScrollRect scroll = scrollObject.GetComponent<ScrollRect>();
            scroll.viewport = viewport.GetComponent<RectTransform>();
            scroll.content = listRect;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 34f;

            void Section(string label)
            {
                TMP_Text heading = V2Text(label.Replace(" ", "") + "Heading", list.transform, label, 13f, V2Muted, 34f,
                    TextAlignmentOptions.BottomLeft, true);
                heading.characterSpacing = 8f;
                heading.margin = new Vector4(0f, 0f, 0f, 6f * V2);
            }
            void Row(string id, string label, bool pill, bool divider)
            {
                GameObject row = V2Row(id + "Row", list.transform, 38f, 12f, TextAnchor.MiddleLeft);
                if (divider)
                    AddV2RowDivider(row.transform);
                TMP_Text name = V2Text("Label", row.transform, label, 15f, Ink, 20f, TextAlignmentOptions.MidlineLeft);
                name.GetComponent<LayoutElement>().flexibleWidth = 1f;
                name.enableWordWrapping = false;
                name.overflowMode = TextOverflowModes.Ellipsis;
                TMP_Text value = pill
                    ? AddV2Pill(row.transform, "Value", "-", Hex("ECEEF4"), V2Secondary)
                    : V2Text("Value", row.transform, "-", 15f, Ink, 20f, TextAlignmentOptions.MidlineRight, true);
                if (pill)
                {
                    value.fontSize = 13f * V2;
                    value.GetComponent<ResponsiveTypography>().Configure(13f * V2);
                    value.transform.parent.GetComponent<LayoutElement>().minHeight = 26f * V2;
                    value.transform.parent.GetComponent<LayoutElement>().preferredHeight = 26f * V2;
                }
                value.enableWordWrapping = false;
                elements.Add(new MultiRoomPrototypeElementReference(id, row, value, selectedCaption: name));
            }

            Section("THIS WAIT");
            Row("sdRound", "Round", false, false);
            Row("sdPhase", "Timing phase", false, true);
            Row("sdRepetition", "Repetition", false, true);
            Row("sdTarget", "Next target", false, true);
            Section("ANALYSIS");
            for (int index = 1; index <= V2MaxSpaceRows; index++)
            {
                Row($"sdSpace{index}", $"space{index}", true, index > 1);
                elements.Single(element => element.Id == $"sdSpace{index}").Target.SetActive(false);
            }
            TMP_Text status = V2Text("Status", list.transform, "", 14f, V2Secondary, 20f, TextAlignmentOptions.TopLeft);
            FitHeightToContent(status.gameObject);
            status.margin = new Vector4(0f, 6f * V2, 0f, 0f);
            elements.Add(new MultiRoomPrototypeElementReference("sdStatus", status.gameObject, status));
            Section("NOTES");
            TMP_Text notes = V2Text("Notes", list.transform, "", 14f, V2Muted, 20f, TextAlignmentOptions.TopLeft);
            FitHeightToContent(notes.gameObject);
            elements.Add(new MultiRoomPrototypeElementReference("sdNotes", notes.gameObject, notes));

            elements.Add(new MultiRoomPrototypeElementReference("sessionSheet", sheet));
            sheet.SetActive(false);
        }

        // ---- Live study: Action (handoff part 2, screens 15a, 15b, 15c) ----
        // One layout for ActionReady and ActionActive. The card switches between tap the tag, walk around and
        // done; the done state is drawn by the ActionActive view over the waiting screen (presentation only).
        private static void AddV2TapAnimation(Transform parent, float heightPx)
        {
            GameObject stage = CreateUiObject("TapAnimation", parent, typeof(LayoutElement));
            SetFixedHeight(stage.GetComponent<LayoutElement>(), heightPx * V2);
            Vector2 tagPosition = new Vector2(46f * V2, -4f * V2);
            GameObject ripple = CreateImage("Ripple", stage.transform, V2Primary, true, false, v2CardSprite);
            ripple.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (29f * V2);
            SetCenteredSize(ripple.GetComponent<RectTransform>(), 58f * V2, 58f * V2);
            ripple.GetComponent<RectTransform>().anchoredPosition = tagPosition;
            ripple.SetActive(false);
            GameObject tag = CreateV2BorderedCard("TagTile", stage.transform, 58f * V2, V2Primary, PrimarySoft, false, out Image tagFill);
            tag.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (12f * V2);
            tagFill.pixelsPerUnitMultiplier = 46f / (12f * V2 - 6f);
            tagFill.GetComponent<RectTransform>().offsetMin = new Vector2(6f, 6f);
            tagFill.GetComponent<RectTransform>().offsetMax = new Vector2(-6f, -6f);
            tag.GetComponent<LayoutElement>().ignoreLayout = true;
            SetCenteredSize(tag.GetComponent<RectTransform>(), 58f * V2, 58f * V2);
            tag.GetComponent<RectTransform>().anchoredPosition = tagPosition;
            TMP_Text tagLabel = V2Text("Label", tag.transform, "TAG", 13f, V2Accent, 58f, TextAlignmentOptions.Center, true);
            Stretch(tagLabel.rectTransform);
            tagLabel.GetComponent<LayoutElement>().ignoreLayout = true;
            GameObject tapped = CreateImage("TapCheck", stage.transform, V2Green, true, false, v2CardSprite);
            tapped.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (13f * V2);
            SetCenteredSize(tapped.GetComponent<RectTransform>(), 26f * V2, 26f * V2);
            tapped.GetComponent<RectTransform>().anchoredPosition = tagPosition + new Vector2(26f * V2, 26f * V2);
            AddV2Icon("Glyph", tapped.transform, "check", Color.white, 14f * V2);
            tapped.SetActive(false);
            GameObject phone = CreateImage("Phone", stage.transform, Color.white, false, false,
                LoadV2Sprite(V2IllustrationFolder + "/phone-outline.png"));
            phone.GetComponent<Image>().preserveAspect = true;
            RectTransform phoneRect = phone.GetComponent<RectTransform>();
            SetCenteredSize(phoneRect, 82f * V2, 100f * V2);
            phoneRect.anchoredPosition = new Vector2(-50f * V2, 0f);
            stage.AddComponent<MultiRoomTagTapAnimation>().Configure(phoneRect, ripple.GetComponent<Image>(), tapped,
                -50f * V2, 2f * V2);
        }

        private static TMP_Text V2HiddenText(Transform parent, string name, string id, List<MultiRoomPrototypeElementReference> elements)
        {
            TMP_Text text = V2Text(name, parent, "", 13f, V2Muted, 18f, TextAlignmentOptions.TopLeft);
            elements.Add(new MultiRoomPrototypeElementReference(id, text.gameObject, text));
            text.gameObject.SetActive(false);
            return text;
        }

        private static void PopulateActionScreenV2(Transform content, List<MultiRoomPrototypeElementReference> elements, bool active)
        {
            if (active)
            {
                // The done state is drawn over the waiting screen, so this view needs its own opaque background.
                Transform root = content.parent.parent.parent;
                GameObject backdrop = CreateImage("OpaqueBackground", root, Background, false, true);
                Stretch(backdrop.GetComponent<RectTransform>());
                backdrop.AddComponent<LayoutElement>().ignoreLayout = true;
                backdrop.transform.SetAsFirstSibling();
            }

            CreateLiveRegions(content, out Transform top, out Transform hero, out Transform support);
            AddV2ActionTopBar(top, elements);

            V2Text("TargetLabel", hero, "Target space", 15f, V2Accent, 20f, TextAlignmentOptions.Center, true);
            TMP_Text area = V2Text("TargetSpace", hero, "space1", 40f, Ink, 48f, TextAlignmentOptions.Center, true);
            area.enableAutoSizing = true;
            area.fontSizeMin = 20f * V2;
            area.fontSizeMax = 26f * V2;
            area.enableWordWrapping = false;
            elements.Add(new MultiRoomPrototypeElementReference("area", area.gameObject, area));

            GameObject card = CreateV2BorderedCard("ActionCard", hero, 0f, V2Primary, Card, false, out Image cardFill);
            FitHeightToContent(card);
            card.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (16f * V2);
            cardFill.pixelsPerUnitMultiplier = 46f / (16f * V2 - 6f);
            cardFill.GetComponent<RectTransform>().offsetMin = new Vector2(6f, 6f);
            cardFill.GetComponent<RectTransform>().offsetMax = new Vector2(-6f, -6f);
            ConfigureVertical(card.AddComponent<VerticalLayoutGroup>(), V2Pad(20f, 20f, 18f, 20f), 0f, TextAnchor.UpperCenter);
            elements.Add(new MultiRoomPrototypeElementReference("actionCard", card, image: card.GetComponent<Image>()));

            GameObject ready = V2Column("TapState", card.transform, 8f, TextAnchor.UpperCenter);
            AddV2TapAnimation(ready.transform, 120f);
            TMP_Text readyTitle = V2Text("Title", ready.transform, "Tap the tag to start", 20f, Ink, 26f, TextAlignmentOptions.Center, true);
            TMP_Text readyLine = V2Text("Line", ready.transform, "Stand outside the door first.", 15f, V2Muted, 21f, TextAlignmentOptions.Center);
            elements.Add(new MultiRoomPrototypeElementReference("actionStateReady", ready, readyTitle));
            elements.Add(new MultiRoomPrototypeElementReference("readyLine", readyLine.gameObject, readyLine));

            GameObject walk = V2Column("WalkState", card.transform, 8f, TextAnchor.UpperCenter);
            GameObject walkRow = V2Row("WalkIconRow", walk.transform, 112f, 0f, TextAnchor.MiddleCenter);
            GameObject walkIcon = CreateUiObject("WalkIcon", walkRow.transform, typeof(LayoutElement));
            SetFixedSize(walkIcon.GetComponent<LayoutElement>(), 112f * V2, 112f * V2);
            GameObject walkRing = CreateImage("Ring", walkIcon.transform, V2Primary, false, false,
                LoadV2Sprite(V2IllustrationFolder + "/walk-ring.png"));
            Stretch(walkRing.GetComponent<RectTransform>());
            walkRing.AddComponent<MultiRoomSpinner>().Configure(45f);
            GameObject figure = CreateImage("Figure", walkIcon.transform, V2Primary, false, false,
                LoadV2Sprite(V2IllustrationFolder + "/walk-figure.png"));
            Stretch(figure.GetComponent<RectTransform>());
            TMP_Text walkTitle = V2Text("Title", walk.transform, "Walk around the entire space1", 20f, Ink, 26f, TextAlignmentOptions.Center, true);
            FitHeightToContent(walkTitle.gameObject);
            V2Text("Line", walk.transform, "When you leave, tap the tag again.", 15f, V2Muted, 21f, TextAlignmentOptions.Center);
            elements.Add(new MultiRoomPrototypeElementReference("actionStateWalk", walk, walkTitle));
            walk.SetActive(false);

            GameObject done = V2Column("DoneState", card.transform, 8f, TextAnchor.UpperCenter);
            GameObject doneRow = V2Row("DoneIconRow", done.transform, 120f, 0f, TextAnchor.MiddleCenter);
            GameObject halo = CreateImage("Halo", doneRow.transform, V2GreenSoft, true, false, v2CardSprite);
            halo.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (60f * V2);
            SetFixedSize(halo.AddComponent<LayoutElement>(), 120f * V2, 120f * V2);
            GameObject doneCircle = CreateImage("Check", halo.transform, V2Green, true, false, v2CardSprite);
            doneCircle.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (48f * V2);
            SetCenteredSize(doneCircle.GetComponent<RectTransform>(), 96f * V2, 96f * V2);
            AddV2Icon("Glyph", doneCircle.transform, "check", Color.white, 40f * V2);
            TMP_Text doneTitle = V2Text("Title", done.transform, "Action 1 done", 20f, Ink, 26f, TextAlignmentOptions.Center, true);
            TMP_Text doneLine = V2Text("Line", done.transform, "Go back to the Living room.", 15f, V2Muted, 21f, TextAlignmentOptions.Center);
            elements.Add(new MultiRoomPrototypeElementReference("actionStateDone", done, doneTitle));
            elements.Add(new MultiRoomPrototypeElementReference("doneLine", doneLine.gameObject, doneLine));
            done.SetActive(false);

            TMP_Text avoid = V2Text("AvoidLine", card.transform, "Don't walk through the Study on the way.", 14f, Hex("7A4B00"), 20f,
                TextAlignmentOptions.Center);
            avoid.margin = new Vector4(0f, 8f * V2, 0f, 0f);
            elements.Add(new MultiRoomPrototypeElementReference("avoidLine", avoid.gameObject, avoid));
            avoid.gameObject.SetActive(false);

            GameObject steps = V2CardColumn("ActionSteps", support, V2Pad(16f, 16f, 2f, 2f), 0f);
            string[] labels = { "Tap the tag outside the space1 door", "Walk around the entire space1", "Leave and tap the tag again" };
            for (int index = 1; index <= labels.Length; index++)
            {
                GameObject row = V2Row($"Step{index}", steps.transform, 0f, 14f, TextAnchor.MiddleLeft);
                FitHeightToContent(row);
                row.GetComponent<HorizontalLayoutGroup>().padding = V2Pad(0f, 0f, 14f, 14f);
                if (index > 1)
                    AddV2RowDivider(row.transform);
                GameObject badge = CreateImage("Badge", row.transform, Hex("ECEEF4"), true, false, v2CardSprite);
                badge.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (15f * V2);
                SetFixedSize(badge.AddComponent<LayoutElement>(), 30f * V2, 30f * V2);
                TMP_Text number = V2Text("Number", badge.transform, index.ToString(), 14f, V2Secondary, 30f, TextAlignmentOptions.Center, true);
                Stretch(number.rectTransform);
                number.GetComponent<LayoutElement>().ignoreLayout = true;
                GameObject check = AddV2Icon("Check", badge.transform, "check", Color.white, 15f * V2);
                check.SetActive(false);
                TMP_Text label = V2Text("Label", row.transform, labels[index - 1], 16f, V2Secondary, 22f, TextAlignmentOptions.MidlineLeft);
                label.GetComponent<LayoutElement>().flexibleWidth = 1f;
                FitHeightToContent(label.gameObject);
                elements.Add(new MultiRoomPrototypeElementReference($"actionStep{index}", row, label,
                    image: badge.GetComponent<Image>(), selectedIndicator: check, selectedCaption: number));
            }

            TMP_Text details = AddV2Disclosure(support, elements, "actionDetails", "Study details", "", false);
            elements.Add(new MultiRoomPrototypeElementReference("actionStatus", details.gameObject, details));

            GameObject resume = CreateButton("ActionContinueButton", support, "Continue", V2Primary, Color.white, 54f * V2, 0f);
            UseV2Shape(resume, 1.2f);
            StyleV2ButtonLabel(resume.GetComponentInChildren<TMP_Text>());
            elements.Add(ReferenceForButton("actionContinue", resume));
            resume.SetActive(false);

            GameObject stop = CreateV2BorderedCard("StopSessionButton", support, 54f * V2, Border, Card, true, out _);
            stop.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (14f * V2);
            Button stopButton = stop.AddComponent<Button>();
            stopButton.targetGraphic = stop.GetComponent<Image>();
            ConfigureHorizontal(stop.AddComponent<HorizontalLayoutGroup>(), new RectOffset(), 0f, TextAnchor.MiddleCenter);
            V2Text("Label", stop.transform, "Stop study safely", 16f, V2Secondary, 22f, TextAlignmentOptions.Center, true)
                .enableWordWrapping = false;
            elements.Add(ReferenceForButton("stopSession", stop));

            GameObject report = CreateImage("ReportMistakeButton", support, Color.clear, false, true);
            Button reportButton = report.AddComponent<Button>();
            reportButton.targetGraphic = report.GetComponent<Image>();
            SetFixedHeight(report.AddComponent<LayoutElement>(), 44f * V2);
            ConfigureHorizontal(report.AddComponent<HorizontalLayoutGroup>(), new RectOffset(), 0f, TextAnchor.MiddleCenter);
            V2Text("Label", report.transform, "Report a mistake", 15f, Hex("C2264B"), 20f, TextAlignmentOptions.Center, true)
                .enableWordWrapping = false;
            elements.Add(ReferenceForButton("reportMistake", report));

            // Kept for other builds, diagnostics and tests; participants never see these.
            V2HiddenText(support, "Instruction", "instruction", elements);
            V2HiddenText(support, "ExpectedTag", "tag", elements);
            V2HiddenText(support, "Repetition", "repetition", elements);
            if (active)
            {
                TMP_Text timer = CreateTimerHero(support, "00:12", Primary);
                elements.Add(new MultiRoomPrototypeElementReference("timer", timer.transform.parent.parent.gameObject, timer));
                timer.transform.parent.parent.gameObject.SetActive(false);
            }
            else
            {
                GameObject wrongTagHint = CreateV2Card("WrongTagHint", support, 0f, Hex("FFF6E5"), false, out Image hintSurface);
                hintSurface.pixelsPerUnitMultiplier = 46f / (14f * V2);
                FitHeightToContent(wrongTagHint);
                ConfigureVertical(wrongTagHint.AddComponent<VerticalLayoutGroup>(), V2Pad(16f, 16f, 12f, 12f), 0f, TextAnchor.MiddleLeft);
                TMP_Text hint = V2Text("Text", wrongTagHint.transform, "Wrong-tag simulation needs another registered space.", 14f,
                    Hex("7A4B00"), 20f, TextAlignmentOptions.MidlineLeft);
                FitHeightToContent(hint.gameObject);
                elements.Add(new MultiRoomPrototypeElementReference("wrongTagHint", wrongTagHint, hint));
                wrongTagHint.SetActive(false);
            }
        }

        // ===== Redesign v2, part 2: Baseline restyle, End of study (18) and Errors (19) =====
        private static void AddV2ActionTopBar(Transform top, List<MultiRoomPrototypeElementReference> elements)
        {
            GameObject bar = V2Row("ActionTopBar", top, 36f, 8f, TextAnchor.MiddleLeft);
            TMP_Text round = AddV2Pill(bar.transform, "RoundPill", "Round 1 of 2", Hex("ECEEF4"), V2Secondary);
            round.GetComponent<ResponsiveTypography>().Configure(15f * V2);
            round.fontSize = 15f * V2;
            elements.Add(new MultiRoomPrototypeElementReference("round", round.transform.parent.gameObject, round));
            AddV2Spacer(bar.transform, 0f);
            bar.transform.GetChild(bar.transform.childCount - 1).GetComponent<LayoutElement>().flexibleWidth = 1f;
            TMP_Text count = V2Text("ActionCount", bar.transform, "Action 1 of 4", 15f, V2Secondary, 20f, TextAlignmentOptions.MidlineRight, true);
            count.enableWordWrapping = false;
            elements.Add(new MultiRoomPrototypeElementReference("actionCount", count.gameObject, count));
            GameObject dots = V2Row("ActionDots", bar.transform, 10f, 4f, TextAnchor.MiddleRight);
            for (int index = 1; index <= MultiRoomAnalyzedStudyBuildProfile.ValidActionsPerRoi; index++)
            {
                GameObject dot = CreateImage($"Dot{index}", dots.transform, Border, true, false, v2CardSprite);
                dot.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (5f * V2);
                SetFixedSize(dot.AddComponent<LayoutElement>(), 10f * V2, 10f * V2);
                elements.Add(new MultiRoomPrototypeElementReference($"actionDot{index}", dot, image: dot.GetComponent<Image>()));
            }
        }

        private static void AddV2TimerRing(Transform parent, string labelText, string clockText,
            out TMP_Text label, out TMP_Text clock, out Image progressImage)
        {
            GameObject timerRow = V2Row("TimerRow", parent, 168f, 0f, TextAnchor.MiddleCenter);
            GameObject timer = CreateUiObject("Timer", timerRow.transform, typeof(LayoutElement));
            SetFixedSize(timer.GetComponent<LayoutElement>(), 168f * V2, 168f * V2);
            Sprite ringSprite = LoadV2Sprite(V2IllustrationFolder + "/timer-ring.png");
            GameObject face = CreateImage("Face", timer.transform, Card, true, false, v2CardSprite);
            face.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (80f * V2);
            SetCenteredSize(face.GetComponent<RectTransform>(), 160f * V2, 160f * V2);
            GameObject track = CreateImage("Track", timer.transform, Border, false, false, ringSprite);
            Stretch(track.GetComponent<RectTransform>());
            GameObject progress = CreateImage("Progress", timer.transform, V2Primary, false, false, ringSprite);
            Stretch(progress.GetComponent<RectTransform>());
            progressImage = progress.GetComponent<Image>();
            progressImage.type = Image.Type.Filled;
            progressImage.fillMethod = Image.FillMethod.Radial360;
            progressImage.fillOrigin = (int)Image.Origin360.Top;
            progressImage.fillClockwise = true;
            progressImage.fillAmount = 1f;
            GameObject timerText = CreateUiObject("Text", timer.transform, typeof(VerticalLayoutGroup));
            Stretch(timerText.GetComponent<RectTransform>());
            ConfigureVertical(timerText.GetComponent<VerticalLayoutGroup>(), V2Pad(18f, 18f, 0f, 0f), 0f, TextAnchor.MiddleCenter);
            label = V2Text("Label", timerText.transform, labelText, 12f, V2Muted, 18f, TextAlignmentOptions.Center, true);
            clock = V2Text("Clock", timerText.transform, clockText, 44f, Ink, 52f, TextAlignmentOptions.Center, true);
            clock.characterSpacing = -4f;
            // The ring is a fixed size, so its text keeps fixed sizes too. ResponsiveTypography would turn
            // wrapping back on and split the label onto two lines.
            foreach (TMP_Text text in new[] { label, clock })
            {
                UnityEngine.Object.DestroyImmediate(text.GetComponent<ResponsiveTypography>());
                text.enableWordWrapping = false;
            }
            // The label sits above the centre where the circle is narrower than the ring, so inset it to the
            // chord width there and let it shrink: "Phase 1 · next action in" must never touch the ring.
            label.margin = new Vector4(16f * V2, 0f, 16f * V2, 0f);
            label.enableAutoSizing = true;
            label.fontSizeMin = 8f * V2;
            label.fontSizeMax = 12f * V2;

            // Rounded ends on the progress arc, like the mockups (a radial fill alone gives square ends).
            float stroke = 168f * V2 * 29f / 512f;
            GameObject startCap = CreateImage("CapStart", timer.transform, V2Primary, true, false, v2CardSprite);
            GameObject endCap = CreateImage("CapEnd", timer.transform, V2Primary, true, false, v2CardSprite);
            foreach (GameObject cap in new[] { startCap, endCap })
            {
                cap.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (stroke * 0.5f);
                SetCenteredSize(cap.GetComponent<RectTransform>(), stroke, stroke);
            }
            timerText.transform.SetAsLastSibling();
            MultiRoomTimerRingCaps caps = timer.AddComponent<MultiRoomTimerRingCaps>();
            caps.Configure(progressImage, startCap.GetComponent<RectTransform>(), endCap.GetComponent<RectTransform>(),
                (240f - 14.5f) / 512f);
        }

        // Mock and validation builds wait here before each action. Same look as the study waiting screen (13).
        private static void PopulateBaselineScreenV2(Transform content, List<MultiRoomPrototypeElementReference> elements)
        {
            CreateLiveRegions(content, out Transform top, out Transform hero, out Transform support);
            // Top-stacked like mockup 13: everything sits in the top region, the hero region is the
            // flexible gap, and the stop button stays at the bottom.
            top.GetComponent<VerticalLayoutGroup>().spacing = 14f * V2;
            support.GetComponent<VerticalLayoutGroup>().spacing = 12f * V2;
            AddV2ActionTopBar(top, elements);
            Transform heroRegion = hero;
            hero = top;
            TMP_Text title = V2Text("Title", hero, "Wait in the safe area", 26f, Ink, 32f, TextAlignmentOptions.Top, true);
            FitHeightToContent(title.gameObject);
            elements.Add(new MultiRoomPrototypeElementReference("title", title.gameObject, title));
            TMP_Text room = V2Text("WaitSubtitle", hero, "Wait in the Living room.", 16f, V2Secondary, 22f, TextAlignmentOptions.Top);
            elements.Add(new MultiRoomPrototypeElementReference("waitSubtitle", room.gameObject, room));
            AddV2TimerRing(hero, "Phase 1 · next action in", "5:00", out TMP_Text label, out TMP_Text clock, out Image ring);
            elements.Add(new MultiRoomPrototypeElementReference("baselineLabel", label.gameObject, label));
            elements.Add(new MultiRoomPrototypeElementReference("baselineClock", clock.gameObject, clock, image: ring));
            TMP_Text line = V2Text("Line", hero, "When the timer ends, the app will tell you what to do next.", 15f, V2Muted, 21f,
                TextAlignmentOptions.Top);
            FitHeightToContent(line.gameObject);
            elements.Add(new MultiRoomPrototypeElementReference("body", line.gameObject, line));

            GameObject rows = V2CardColumn("WaitRows", top, V2Pad(16f, 16f, 2f, 2f), 0f);
            foreach ((string id, string text, Color dot, Color fill, Color color, bool first) in new[]
                     {
                         ("waitRoom", "Wait here", Hex("39B996"), V2GreenSoft, Hex("17794B"), true),
                         ("waitTarget", "Next target", V2Primary, PrimarySoft, V2Accent, false),
                         // Same Analysis row as the study waiting screen (13).
                         ("waitAnalysis", "Analysis", Color.clear, Hex("ECEEF4"), V2Secondary, false)
                     })
            {
                GameObject row = V2Row(text.Replace(" ", "") + "Row", rows.transform, 54f, 12f, TextAnchor.MiddleLeft);
                if (!first)
                    AddV2RowDivider(row.transform);
                if (dot.a > 0f)
                    AddV2Dot(row.transform, dot);
                TMP_Text name = V2Text("Label", row.transform, text, 16f, Ink, 21f, TextAlignmentOptions.MidlineLeft);
                name.GetComponent<LayoutElement>().flexibleWidth = 1f;
                name.enableWordWrapping = false;
                elements.Add(new MultiRoomPrototypeElementReference(id, row, AddV2Pill(row.transform, "Pill", "-", fill, color)));
            }
            // Mock and validation waits get the same collapsed Study details as the study waiting screen.
            AddV2Disclosure(top, elements, "baselineDetails", "Study details", "", false);

            GameObject stop = CreateV2BorderedCard("StopSessionButton", support, 54f * V2, Border, Card, true, out _);
            stop.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (14f * V2);
            Button stopButton = stop.AddComponent<Button>();
            stopButton.targetGraphic = stop.GetComponent<Image>();
            ConfigureHorizontal(stop.AddComponent<HorizontalLayoutGroup>(), new RectOffset(), 0f, TextAnchor.MiddleCenter);
            V2Text("Label", stop.transform, "Stop study safely", 16f, V2Secondary, 22f, TextAlignmentOptions.Center, true)
                .enableWordWrapping = false;
            elements.Add(ReferenceForButton("stopSession", stop));

            V2HiddenText(support, "TargetSpace", "area", elements);
            V2HiddenText(support, "StartingPosition", "startingPosition", elements);
            TMP_Text oldTimer = CreateTimerHero(heroRegion, "00:24", Ink);
            elements.Add(new MultiRoomPrototypeElementReference("timer", oldTimer.transform.parent.parent.gameObject, oldTimer));
            oldTimer.transform.parent.parent.gameObject.SetActive(false);
        }

        // Status icon: soft halo, coloured circle and one of four glyphs (check, close, stop, refresh).
        private static void AddV2StatusIcon(Transform parent, string prefix, List<MultiRoomPrototypeElementReference> elements)
        {
            GameObject row = V2Row(prefix + "IconRow", parent, 96f, 0f, TextAnchor.MiddleCenter);
            GameObject halo = CreateImage("Halo", row.transform, V2GreenSoft, true, false, v2CardSprite);
            halo.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (48f * V2);
            SetFixedSize(halo.AddComponent<LayoutElement>(), 96f * V2, 96f * V2);
            GameObject circle = CreateImage("Circle", halo.transform, V2Green, true, false, v2CardSprite);
            circle.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (36f * V2);
            SetCenteredSize(circle.GetComponent<RectTransform>(), 72f * V2, 72f * V2);
            foreach (string glyph in new[] { "check", "close", "refresh" })
            {
                GameObject icon = AddV2Icon(prefix + "Glyph_" + glyph, circle.transform, glyph, Color.white, 30f * V2);
                elements.Add(new MultiRoomPrototypeElementReference(prefix + "Glyph_" + glyph, icon));
                icon.SetActive(glyph == "check");
            }
            GameObject stop = CreateImage(prefix + "Glyph_stop", circle.transform, Color.white, true, false, v2CardSprite);
            stop.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (3f * V2);
            SetCenteredSize(stop.GetComponent<RectTransform>(), 18f * V2, 18f * V2);
            stop.AddComponent<LayoutElement>().ignoreLayout = true;
            elements.Add(new MultiRoomPrototypeElementReference(prefix + "Glyph_stop", stop));
            stop.SetActive(false);
            elements.Add(new MultiRoomPrototypeElementReference(prefix + "Icon", row, image: halo.GetComponent<Image>(),
                fillImage: circle.GetComponent<Image>()));
        }

        private static void AddV2ErrorSteps(Transform parent, string prefix, List<MultiRoomPrototypeElementReference> elements)
        {
            GameObject group = V2Column(prefix + "Steps", parent, 10f, TextAnchor.UpperLeft);
            TMP_Text heading = V2Text("Heading", group.transform, "What to do", 15f, V2Secondary, 20f, TextAlignmentOptions.MidlineLeft, true);
            heading.margin = new Vector4(4f * V2, 0f, 0f, 0f);
            GameObject card = V2CardColumn("StepsCard", group.transform, V2Pad(16f, 16f, 2f, 2f), 0f);
            string[] steps = { "Check the detector's capture error", "Make sure capture has stopped", "Close this session and start a new experiment" };
            for (int index = 1; index <= steps.Length; index++)
            {
                GameObject row = V2Row($"Step{index}", card.transform, 0f, 14f, TextAnchor.MiddleLeft);
                FitHeightToContent(row);
                row.GetComponent<HorizontalLayoutGroup>().padding = V2Pad(0f, 0f, 14f, 14f);
                if (index > 1)
                    AddV2RowDivider(row.transform);
                AddV2NumberBadge(row.transform, index, 30f);
                TMP_Text label = V2Text("Label", row.transform, steps[index - 1], 16f, Ink, 22f, TextAlignmentOptions.MidlineLeft);
                label.GetComponent<LayoutElement>().flexibleWidth = 1f;
                FitHeightToContent(label.gameObject);
            }
            elements.Add(new MultiRoomPrototypeElementReference(prefix + "Steps", group));
            group.SetActive(false);
        }

        private static void PopulateCompleteScreenV2(Transform content, List<MultiRoomPrototypeElementReference> elements)
        {
            // Top-stacked like mockups 18 and 19; the adaptive hero region after the content is the flexible gap.
            Transform hero = CreateV2Body(content, 10f);
            hero.GetComponent<VerticalLayoutGroup>().childAlignment = TextAnchor.UpperCenter;
            AddV2StatusIcon(hero, "complete", elements);
            TMP_Text title = V2Text("Title", hero, "Study complete", 30f, Ink, 38f, TextAlignmentOptions.Top, true);
            FitHeightToContent(title.gameObject);
            TMP_Text line = V2Text("Line", hero, "Thank you. Everything was saved.", 16f, V2Muted, 22f, TextAlignmentOptions.Top);
            FitHeightToContent(line.gameObject);
            elements.Add(new MultiRoomPrototypeElementReference("title", title.gameObject, title));
            elements.Add(new MultiRoomPrototypeElementReference("completeLine", line.gameObject, line));

            Transform body = CreateV2Body(content, 14f);
            body.GetComponent<VerticalLayoutGroup>().padding = V2Pad(0f, 0f, 8f, 12f);
            GameObject stats = CreateV2Card("SummaryStrip", body, 0f, Card, true, out _);
            FitHeightToContent(stats);
            ConfigureHorizontal(stats.AddComponent<HorizontalLayoutGroup>(), V2Pad(8f, 8f, 16f, 16f), 0f, TextAnchor.MiddleCenter);
            foreach ((string id, string label, bool first) in new[] { ("statSpaces", "Spaces tested", true), ("statActions", "Actions", false), ("statRounds", "Rounds", false) })
            {
                if (!first)
                {
                    GameObject divider = CreateImage("Divider", stats.transform, V2Line, false, false);
                    SetFixedSize(divider.AddComponent<LayoutElement>(), 1f * V2, 46f * V2);
                }
                GameObject column = V2Column(id, stats.transform, 2f, TextAnchor.MiddleCenter);
                TMP_Text value = V2Text("Value", column.transform, "0", 26f, Ink, 32f, TextAlignmentOptions.Center, true);
                V2Text("Label", column.transform, label, 14f, V2Muted, 19f, TextAlignmentOptions.Center).enableWordWrapping = false;
                elements.Add(new MultiRoomPrototypeElementReference(id, column, value));
            }
            elements.Add(new MultiRoomPrototypeElementReference("completeStats", stats));

            GameObject results = V2CardColumn("ResultsCard", body, V2Pad(16f, 16f, 14f, 6f), 0f);
            TMP_Text heading = V2Text("Heading", results.transform, "RESULTS", 13f, V2Muted, 22f, TextAlignmentOptions.MidlineLeft, true);
            heading.characterSpacing = 8f;
            for (int index = 1; index <= V2MaxSpaceRows; index++)
            {
                GameObject row = V2Column($"ResultRow{index}", results.transform, 0f, TextAnchor.UpperLeft);
                GameObject divider = AddV2RowDivider(row.transform);
                GameObject header = CreateImage("Header", row.transform, Color.clear, false, true);
                Button button = header.AddComponent<Button>();
                button.targetGraphic = header.GetComponent<Image>();
                button.transition = Selectable.Transition.None;
                SetFixedHeight(header.AddComponent<LayoutElement>(), 56f * V2);
                ConfigureHorizontal(header.AddComponent<HorizontalLayoutGroup>(), new RectOffset(), 12f * V2, TextAnchor.MiddleLeft);
                GameObject badge = AddV2NumberBadge(header.transform, index, 26f);
                TMP_Text name = V2Text("Name", header.transform, $"space{index}", 17f, Ink, 22f, TextAlignmentOptions.MidlineLeft, true);
                name.GetComponent<LayoutElement>().flexibleWidth = 1f;
                name.enableWordWrapping = false;
                name.overflowMode = TextOverflowModes.Ellipsis;
                TMP_Text status = AddV2Pill(header.transform, "Status", "Nothing flagged", Hex("FFF1E6"), Hex("8A3B12"));
                status.fontSize = 15f * V2;
                status.GetComponent<ResponsiveTypography>().Configure(15f * V2);
                GameObject chevronSlot = AddV2IconSlot("Chevron", header.transform, "chevron", V2Secondary, 14f);
                GameObject macs = CreateUiObject("Devices", row.transform, typeof(MultiRoomFlowLayoutGroup), typeof(LayoutElement));
                MultiRoomFlowLayoutGroup flow = macs.GetComponent<MultiRoomFlowLayoutGroup>();
                flow.padding = V2Pad(38f, 0f, 0f, 12f);
                flow.childAlignment = TextAnchor.UpperLeft;
                flow.Configure(8f * V2, 8f * V2);
                for (int chip = 1; chip <= 6; chip++)
                {
                    TMP_Text mac = AddV2Pill(macs.transform, $"Device{chip}", "••:00:00", Hex("FFF1E6"), Hex("8A3B12"));
                    mac.fontSize = 15f * V2;
                    mac.GetComponent<ResponsiveTypography>().Configure(15f * V2);
                    elements.Add(new MultiRoomPrototypeElementReference($"resultMac{index}_{chip}", mac.transform.parent.gameObject, mac));
                    mac.transform.parent.gameObject.SetActive(false);
                }
                TMP_Text detail = V2Text("Detail", row.transform, "", 13f, V2Muted, 18f, TextAlignmentOptions.TopLeft);
                FitHeightToContent(detail.gameObject);
                detail.margin = new Vector4(38f * V2, 0f, 0f, 12f * V2);
                detail.gameObject.SetActive(false);
                elements.Add(new MultiRoomPrototypeElementReference($"resultRow{index}", row, name, button,
                    status.transform.parent.GetComponent<Image>(), badge.GetComponent<Image>(), chevronSlot.transform.GetChild(0).gameObject, status));
                elements.Add(new MultiRoomPrototypeElementReference($"resultDivider{index}", divider));
                elements.Add(new MultiRoomPrototypeElementReference($"resultMacs{index}", macs));
                elements.Add(new MultiRoomPrototypeElementReference($"resultDetail{index}", detail.gameObject, detail));
                row.SetActive(false);
            }
            elements.Add(new MultiRoomPrototypeElementReference("completeResults", results));
            results.SetActive(false);

            AddV2ErrorSteps(body, "complete", elements);
            TMP_Text note = AddV2NoteRow(body, "CompleteNote",
                "A flagged device is not proof of a camera, and no flags does not mean a space is camera-free.", 2);
            elements.Add(new MultiRoomPrototypeElementReference("completeNote", note.transform.parent.gameObject, note));

            // Full text kept for diagnostics and tests; participants see the layout above.
            TMP_Text fullBody = V2Text("Body", body, "", 13f, V2Muted, 18f, TextAlignmentOptions.TopLeft);
            FitHeightToContent(fullBody.gameObject);
            elements.Add(new MultiRoomPrototypeElementReference("body", fullBody.gameObject, fullBody));
            fullBody.gameObject.SetActive(false);
            V2HiddenText(body, "Eyebrow", "eyebrow", elements);
            CreateAdaptiveRegion("StatusHero", content, MultiRoomAdaptiveRegionKind.StatusHero);

            // 18a to 18c: Study details sits at the bottom of the screen, below the flexible gap.
            Transform bottom = CreateV2Body(content, 0f);
            bottom.GetComponent<VerticalLayoutGroup>().padding = V2Pad(0f, 0f, 0f, 16f);
            TMP_Text details = AddV2Disclosure(bottom, elements, "completeDetails", "Study details", "", false);
            elements.Add(new MultiRoomPrototypeElementReference("detail", details.gameObject, details));
        }

        // 19b: recovery choices on the status layout of the Ready screen.
        private static void AddV2RecoveryOptions(Transform body, List<MultiRoomPrototypeElementReference> elements)
        {
            AddV2StatusIcon(body, "status", elements);
            GameObject statusIcon = elements.Single(element => element.Id == "statusIcon").Target;
            statusIcon.transform.SetSiblingIndex(1); // above the title, beside the ready icon (only one shows)
            statusIcon.SetActive(false);
            GameObject options = V2Column("RecoveryOptions", body, 12f, TextAnchor.UpperLeft);
            foreach ((string id, string title, string line) in new[]
                     {
                         ("optionSync", "Sync the saved data", "Sends what was already recorded. The old session stays as an unfinished experiment."),
                         ("optionNew", "Start a new experiment", "Keeps the old data on this phone and starts fresh.")
                     })
            {
                GameObject card = CreateV2BorderedCard(id + "Card", options.transform, 0f, Border, Card, true, out Image fill);
                FitHeightToContent(card);
                card.GetComponent<Image>().pixelsPerUnitMultiplier = 46f / (16f * V2);
                fill.pixelsPerUnitMultiplier = 46f / (16f * V2 - 3f);
                Button button = card.AddComponent<Button>();
                button.targetGraphic = card.GetComponent<Image>();
                ConfigureHorizontal(card.AddComponent<HorizontalLayoutGroup>(), V2Pad(18f, 18f, 16f, 16f), 12f * V2, TextAnchor.MiddleLeft);
                GameObject copy = V2Column("Copy", card.transform, 4f, TextAnchor.UpperLeft);
                V2Text("Title", copy.transform, title, 17f, Ink, 22f, TextAlignmentOptions.TopLeft, true);
                TMP_Text text = V2Text("Line", copy.transform, line, 14f, V2Muted, 19f, TextAlignmentOptions.TopLeft);
                FitHeightToContent(text.gameObject);
                GameObject arrow = AddV2IconSlot("Arrow", card.transform, "next", V2Accent, 16f);
                elements.Add(new MultiRoomPrototypeElementReference(id, card, text, button, card.GetComponent<Image>(), fill, arrow));
            }
            elements.Add(new MultiRoomPrototypeElementReference("recoveryOptions", options));
            options.SetActive(false);
            AddV2ErrorSteps(body, "status", elements);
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

            // Redesign v2: button labels use the body size (17) like the rest of the screen, not the old 23 px.
            TMP_Text text = CreateText("Label", root.transform, label, 17f * V2, foreground, height, TextAlignmentOptions.Center, FontStyles.Bold);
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
