using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype.Editor
{
    /// <summary>Renders the four-screen composition-v2 acceptance set from the serialized scene.</summary>
    public static class MultiRoomPrototypeScreenshotCapture
    {
        private static readonly Vector2Int[] CompositionSizes =
        {
            new Vector2Int(720, 1280), new Vector2Int(1080, 2160),
            new Vector2Int(1080, 2400)
        };

        [MenuItem("CamDetect/Multi-Room/Capture composition v2 acceptance set")]
        public static void Capture()
        {
            CaptureFromCommandLine();
        }

        public static void CaptureFromCommandLine()
        {
            Scene scene = EditorSceneManager.OpenScene(MultiRoomPrototypeSceneBuilder.ScenePath, OpenSceneMode.Single);
            MultiRoomPrototypeController controller = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<MultiRoomPrototypeController>(true))
                .Single();
            Canvas canvas = controller.GetComponent<Canvas>();
            Camera camera = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                .Single(candidate => candidate.name == "Main Camera");

            Invoke(controller, "Awake");
            if (controller.ResponsiveLayout == null)
                throw new InvalidOperationException("The active serialized scene has no responsive layout component.");

            string resultFolder = Path.GetFullPath(Path.Combine(
                Application.dataPath, "../docs/design/acceptance/results/composition_v2"));
            Directory.CreateDirectory(resultFolder);
            var compositionReports = new List<string>();

            RenderMode originalMode = canvas.renderMode;
            Camera originalWorldCamera = canvas.worldCamera;
            RenderTexture originalTarget = camera.targetTexture;
            int originalMask = camera.cullingMask;
            bool originalOrthographic = camera.orthographic;
            float originalPlaneDistance = canvas.planeDistance;

            try
            {
                camera.cullingMask = 1 << 5;
                camera.orthographic = true;
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = camera;
                canvas.planeDistance = 1f;

                ConfigureCompositionState(controller);

                Show(controller, PrototypeScreen.Welcome);
                CaptureSizes(controller, canvas, camera, CompositionSizes, resultFolder, "welcome", compositionReports);

                Show(controller, PrototypeScreen.Method);
                CaptureSizes(controller, canvas, camera, CompositionSizes, resultFolder, "method", compositionReports);

                Show(controller, PrototypeScreen.SpaceCount);
                CaptureSizes(controller, canvas, camera, CompositionSizes, resultFolder, "space_count", compositionReports);

                Show(controller, PrototypeScreen.Registration);
                CaptureSizes(controller, canvas, camera, CompositionSizes, resultFolder, "registration", compositionReports);

                File.WriteAllText(
                    Path.Combine(resultFolder, "composition_report.txt"),
                    string.Join(Environment.NewLine + Environment.NewLine, compositionReports));
            }
            finally
            {
                controller.ResponsiveLayout.ClearCaptureViewport();
                canvas.renderMode = originalMode;
                canvas.worldCamera = originalWorldCamera;
                canvas.planeDistance = originalPlaneDistance;
                camera.targetTexture = originalTarget;
                camera.cullingMask = originalMask;
                camera.orthographic = originalOrthographic;
                RenderTexture.active = null;
                EditorSceneManager.OpenScene(MultiRoomPrototypeSceneBuilder.ScenePath, OpenSceneMode.Single);
            }

            AssetDatabase.Refresh();
            Debug.Log($"[Multi-room capture] Saved four-screen composition-v2 renders to {resultFolder}.");
        }

        private static void ConfigureCompositionState(MultiRoomPrototypeController controller)
        {
            MultiRoomPrototypeState state = controller.State;
            state.Reset();
            state.Method = PrototypeActionMethod.NfcTag;
            state.ConfigureSpaces(MultiRoomPrototypeState.DefaultSpaceCount);
            state.ResetRegistration();
            state.RegistrationIndex = 0;
        }

        private static void Show(MultiRoomPrototypeController controller, PrototypeScreen screen)
        {
            controller.State.Screen = screen;
            Invoke(controller, "BindCurrentScreen");
        }

        private static void CaptureSizes(
            MultiRoomPrototypeController controller,
            Canvas canvas,
            Camera camera,
            Vector2Int[] sizes,
            string folder,
            string prefix,
            ICollection<string> compositionReports)
        {
            foreach (Vector2Int size in sizes)
            {
                string path = Path.Combine(folder, $"{prefix}_{size.x}x{size.y}.png");
                MultiRoomCompositionSnapshot snapshot = CaptureCurrent(
                    controller, canvas, camera, size.x, size.y, path);
                compositionReports.Add(
                    $"Screenshot={Path.GetFileName(path)}{Environment.NewLine}" + snapshot.FormatReport());
            }
        }

        private static MultiRoomCompositionSnapshot CaptureCurrent(
            MultiRoomPrototypeController controller,
            Canvas canvas,
            Camera camera,
            int width,
            int height,
            string path)
        {
            var texture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32)
            {
                name = $"MultiRoomResponsiveCapture_{width}x{height}",
                antiAliasing = 1
            };
            texture.Create();
            RenderTexture previousTarget = camera.targetTexture;
            try
            {
                camera.targetTexture = texture;
                controller.ResponsiveLayout.ApplyCaptureViewport(width, height, new Rect(0f, 0f, width, height));
                Canvas.ForceUpdateCanvases();
                LayoutRebuilder.ForceRebuildLayoutImmediate(controller.SafeAreaRoot);
                foreach (MultiRoomPrototypeScreenView screen in controller.Screens.Where(screen => screen.gameObject.activeSelf))
                {
                    LayoutRebuilder.ForceRebuildLayoutImmediate(screen.Content);
                    screen.ScrollRect.StopMovement();
                    screen.ScrollRect.verticalNormalizedPosition = 1f;
                }
                Canvas.ForceUpdateCanvases();
                foreach (MultiRoomPrototypeScreenView screen in controller.Screens.Where(screen => screen.gameObject.activeSelf))
                    LayoutRebuilder.ForceRebuildLayoutImmediate(screen.Content);
                Canvas.ForceUpdateCanvases();
                MultiRoomCompositionSnapshot composition =
                    MultiRoomPrototypeCompositionAudit.Capture(controller, false);

                RenderTexture previousActive = RenderTexture.active;
                camera.Render();
                RenderTexture.active = texture;
                var image = new Texture2D(width, height, TextureFormat.RGBA32, false);
                try
                {
                    image.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                    image.Apply(false, false);
                    File.WriteAllBytes(path, image.EncodeToPNG());
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(image);
                    RenderTexture.active = previousActive;
                }

                return composition;
            }
            finally
            {
                camera.targetTexture = previousTarget;
                texture.Release();
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        private static void Invoke(MultiRoomPrototypeController controller, string methodName)
        {
            MethodInfo method = typeof(MultiRoomPrototypeController).GetMethod(
                methodName, BindingFlags.Instance | BindingFlags.NonPublic);
            if (method == null)
                throw new MissingMethodException(nameof(MultiRoomPrototypeController), methodName);
            method.Invoke(controller, null);
        }
    }
}
