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

        // Redesign v2: every mock-reachable screen at the mockup size (390 x 844 points at 2x), using the
        // mockups' example home, so each render can be compared side by side with screens/*.png.
        private static readonly Vector2Int MockupSize = new Vector2Int(780, 1688);

        [MenuItem("CamDetect/Multi-Room/Capture all v2 screens (mockup comparison)")]
        public static void CaptureAllV2Screens()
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
                Application.dataPath, "../docs/design/acceptance/results/v2_all_screens"));
            Directory.CreateDirectory(resultFolder);
            var reports = new List<string>();
            Vector2Int[] sizes = { MockupSize };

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

                MultiRoomPrototypeState state = controller.State;
                void Shot(PrototypeScreen screen, string name)
                {
                    Show(controller, screen);
                    CaptureSizes(controller, canvas, camera, sizes, resultFolder, name, reports);
                }

                ConfigureExampleHome(state, registered: false);
                Shot(PrototypeScreen.Welcome, "01_welcome");
                Shot(PrototypeScreen.Method, "02_method");
                Shot(PrototypeScreen.MapGuide, "04_map_guide");
                Shot(PrototypeScreen.SpaceCount, "05_how_many_spaces");
                Shot(PrototypeScreen.Connections, "06_connections");

                state.RegistrationIndex = 0;
                Shot(PrototypeScreen.Registration, "07a_register_ready");
                ConfigureExampleHome(state, registered: true);
                state.RegistrationIndex = 0;
                Shot(PrototypeScreen.Registration, "07c_register_done");
                Shot(PrototypeScreen.AreaReview, "08_review_spaces");
                Shot(PrototypeScreen.RoiSelection, "09a_roi");
                Shot(PrototypeScreen.Groups, "10_rounds");
                Shot(PrototypeScreen.Readiness, "11_ready");

                state.StartSession();
                Shot(PrototypeScreen.Baseline, "13_waiting_mock");
                Shot(PrototypeScreen.ActionReady, "15a_action_tap");
                state.StartAction();
                Shot(PrototypeScreen.ActionActive, "15b_action_walk");

                state.CompleteCurrentAction();
                state.CompleteCurrentAction();
                state.StopSession();
                SetStoppedEarly(controller, true);
                Shot(PrototypeScreen.Complete, "18b_study_stopped");
                SetStoppedEarly(controller, false);

                ConfigureExampleHome(state, registered: true);
                state.StartSession();
                while (state.Screen != PrototypeScreen.Complete)
                    state.CompleteCurrentAction();
                Shot(PrototypeScreen.Complete, "18a_study_complete");

                File.WriteAllText(
                    Path.Combine(resultFolder, "composition_report.txt"),
                    string.Join(Environment.NewLine + Environment.NewLine, reports));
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
            Debug.Log($"[Multi-room capture] Saved v2 mockup comparison renders to {resultFolder}.");
        }

        // The mock presentation keeps "stopped early" privately: controller.coordinator.presentation.sessionStoppedEarly.
        private static void SetStoppedEarly(MultiRoomPrototypeController controller, bool value)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            object coordinator = typeof(MultiRoomPrototypeController).GetField("coordinator", flags)?.GetValue(controller);
            object presentation = typeof(MultiRoomFlowControllerCore).GetField("presentation", flags)?.GetValue(coordinator);
            FieldInfo stopped = presentation?.GetType().GetField("sessionStoppedEarly", flags);
            if (stopped == null)
            {
                Debug.LogWarning("[Multi-room capture] sessionStoppedEarly not found; 18b renders as complete.");
                return;
            }
            stopped.SetValue(presentation, value);
        }

        // The example home from the mockups: six spaces, Kitchen and Study selected, two rounds.
        private static void ConfigureExampleHome(MultiRoomPrototypeState state, bool registered)
        {
            string[] names = { "Bedroom", "Bathroom", "Hallway", "Kitchen", "Living room", "Study" };
            string[] tags = { "04A1B2C32A81", "04A1B2C35F3E", "04A1B2C3910C", "04A1B2C3D447", "04A1B2C3B2E9", "04A1B2C3C06A" };
            state.Reset();
            state.Method = PrototypeActionMethod.NfcTag;
            state.ConfigureSpaces(names.Length);
            state.ApplySpaceNames(names);
            List<PrototypeArea> areas = state.Areas;
            void Link(int first, int second) => state.SetLinked(areas[first].Id, areas[second].Id, true);
            Link(0, 2); Link(1, 2); Link(2, 4); Link(3, 4); Link(3, 5);
            for (int index = 0; index < areas.Count; index++)
            {
                areas[index].IsRoi = index == 3 || index == 5;
                areas[index].IsRegistered = registered;
                areas[index].TagId = registered ? tags[index] : string.Empty;
            }
            if (!state.TryBuildGroups(out string error))
                throw new InvalidOperationException("Example home could not build rounds: " + error);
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
