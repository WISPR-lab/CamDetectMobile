using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype.Editor
{
    /// <summary>A measured snapshot of one serialized composition region.</summary>
    public sealed class MultiRoomCompositionRegionMeasurement
    {
        internal MultiRoomCompositionRegionMeasurement(
            MultiRoomAdaptiveSection section,
            string path,
            bool isTopLevel,
            bool visible,
            float top,
            float bottom)
        {
            Name = section.name;
            Path = path;
            IsTopLevel = isTopLevel;
            IsVisible = visible;
            IsAdaptive = section.IsAdaptive;
            CountedAsSemanticContent = section.CountedAsSemanticContent;
            MinimumHeight = section.MinimumHeight;
            PreferredHeight = section.PreferredHeight;
            MaximumHeight = section.MaximumHeight;
            GrowthWeight = section.GrowthWeight;
            GrowthStrategy = section.GrowthStrategy;
            CollapsesOnCompact = section.CollapsesOnCompact;
            FinalHeight = section.FinalHeight;
            Top = top;
            Bottom = bottom;
        }

        public string Name { get; }
        public string Path { get; }
        public bool IsTopLevel { get; }
        public bool IsVisible { get; }
        public bool IsAdaptive { get; }
        public bool CountedAsSemanticContent { get; }
        public float MinimumHeight { get; }
        public float PreferredHeight { get; }
        public float MaximumHeight { get; }
        public float GrowthWeight { get; }
        public MultiRoomAdaptiveGrowthStrategy GrowthStrategy { get; }
        public bool CollapsesOnCompact { get; }
        public float FinalHeight { get; }
        public float Top { get; }
        public float Bottom { get; }
    }

    /// <summary>
    /// Immutable result used by the Editor menu, composition tests, and screenshot
    /// capture. Measurements use Canvas reference units, not output pixels.
    /// </summary>
    public sealed class MultiRoomCompositionSnapshot
    {
        internal MultiRoomCompositionSnapshot(
            PrototypeScreen screen,
            float safeAreaHeight,
            float headerHeight,
            float footerHeight,
            float bodyViewportHeight,
            float intrinsicContentHeight,
            float finalContentHeight,
            float semanticSpan,
            float largestSemanticGap,
            string largestGapAfter,
            string largestGapBefore,
            float appliedInterSectionSpacing,
            float appliedTopMargin,
            float appliedBottomMargin,
            float remainingBackgroundHeight,
            bool hasWelcomeBrandingAndIntro,
            bool welcomeBrandingPrecedesIntro,
            float welcomeBrandingToIntroGap,
            string welcomeBrandingPath,
            string welcomeIntroPath,
            IReadOnlyList<MultiRoomCompositionRegionMeasurement> regions)
        {
            Screen = screen;
            SafeAreaHeight = safeAreaHeight;
            HeaderHeight = headerHeight;
            FooterHeight = footerHeight;
            BodyViewportHeight = bodyViewportHeight;
            IntrinsicContentHeight = intrinsicContentHeight;
            FinalContentHeight = finalContentHeight;
            SemanticSpan = semanticSpan;
            LargestSemanticGap = largestSemanticGap;
            LargestGapAfter = largestGapAfter;
            LargestGapBefore = largestGapBefore;
            AppliedInterSectionSpacing = appliedInterSectionSpacing;
            AppliedTopMargin = appliedTopMargin;
            AppliedBottomMargin = appliedBottomMargin;
            RemainingBackgroundHeight = remainingBackgroundHeight;
            HasWelcomeBrandingAndIntro = hasWelcomeBrandingAndIntro;
            WelcomeBrandingPrecedesIntro = welcomeBrandingPrecedesIntro;
            WelcomeBrandingToIntroGap = welcomeBrandingToIntroGap;
            WelcomeBrandingPath = welcomeBrandingPath;
            WelcomeIntroPath = welcomeIntroPath;
            Regions = regions;

            SemanticSpanRatio = bodyViewportHeight <= 0f ? 0f : semanticSpan / bodyViewportHeight;
            LargestSemanticGapRatio = bodyViewportHeight <= 0f ? 0f : largestSemanticGap / bodyViewportHeight;
            ScrollingRequired = finalContentHeight > bodyViewportHeight + 0.5f;

            MultiRoomPrototypeCompositionAudit.AcceptanceTargets(
                screen, out bool hasTargets, out float minimumSpanRatio, out float maximumGapRatio);
            HasAcceptanceTargets = hasTargets;
            RequiredSemanticSpanRatio = minimumSpanRatio;
            MaximumSemanticGapRatio = maximumGapRatio;
            MeetsSemanticSpanTarget = !hasTargets || SemanticSpanRatio + 0.0001f >= minimumSpanRatio;
            MeetsSemanticGapTarget = !hasTargets || LargestSemanticGapRatio <= maximumGapRatio + 0.0001f;
            MeetsWelcomeBrandingToIntroGapTarget = screen != PrototypeScreen.Welcome ||
                                                   (hasWelcomeBrandingAndIntro &&
                                                    welcomeBrandingPrecedesIntro &&
                                                    welcomeBrandingToIntroGap <=
                                                    MultiRoomPrototypeCompositionAudit.MaximumWelcomeBrandingToIntroGap +
                                                    0.0001f);

            PrimaryAdaptiveRegion = regions
                .Where(region => region.IsVisible && region.IsAdaptive && region.CountedAsSemanticContent)
                .OrderByDescending(region => region.GrowthWeight)
                .ThenByDescending(region => region.Top)
                .FirstOrDefault();
        }

        public PrototypeScreen Screen { get; }
        public float SafeAreaHeight { get; }
        public float HeaderHeight { get; }
        public float FooterHeight { get; }
        public float BodyViewportHeight { get; }
        public float IntrinsicContentHeight { get; }
        public float FinalContentHeight { get; }
        public float SemanticSpan { get; }
        public float SemanticSpanRatio { get; }
        public float LargestSemanticGap { get; }
        public float LargestSemanticGapRatio { get; }
        public string LargestGapAfter { get; }
        public string LargestGapBefore { get; }
        public float AppliedInterSectionSpacing { get; }
        public float AppliedTopMargin { get; }
        public float AppliedBottomMargin { get; }
        public float RemainingBackgroundHeight { get; }
        public bool HasWelcomeBrandingAndIntro { get; }
        public bool WelcomeBrandingPrecedesIntro { get; }
        public float WelcomeBrandingToIntroGap { get; }
        public float MaximumWelcomeBrandingToIntroGap =>
            MultiRoomPrototypeCompositionAudit.MaximumWelcomeBrandingToIntroGap;
        public bool MeetsWelcomeBrandingToIntroGapTarget { get; }
        public string WelcomeBrandingPath { get; }
        public string WelcomeIntroPath { get; }
        public bool ScrollingRequired { get; }
        public bool HasAcceptanceTargets { get; }
        public float RequiredSemanticSpanRatio { get; }
        public float MaximumSemanticGapRatio { get; }
        public bool MeetsSemanticSpanTarget { get; }
        public bool MeetsSemanticGapTarget { get; }
        public MultiRoomCompositionRegionMeasurement PrimaryAdaptiveRegion { get; }
        public IReadOnlyList<MultiRoomCompositionRegionMeasurement> Regions { get; }

        public string FormatReport()
        {
            var report = new StringBuilder(1024);
            report.AppendLine("[Multi-room composition audit]");
            Append(report, "Screen", Screen.ToString());
            Append(report, "SafeAreaHeight", SafeAreaHeight);
            Append(report, "HeaderHeight", HeaderHeight);
            Append(report, "FooterHeight", FooterHeight);
            Append(report, "BodyViewportHeight", BodyViewportHeight);
            Append(report, "IntrinsicContentHeight", IntrinsicContentHeight);
            Append(report, "FinalContentHeight", FinalContentHeight);
            Append(report, "SemanticSpan", SemanticSpan);
            Append(report, "SemanticSpanRatio", SemanticSpanRatio);
            Append(report, "LargestSemanticGap", LargestSemanticGap);
            Append(report, "LargestSemanticGapRatio", LargestSemanticGapRatio);
            Append(report, "LargestSemanticGapBetween",
                string.IsNullOrEmpty(LargestGapAfter)
                    ? "n/a"
                    : LargestGapAfter + " -> " + LargestGapBefore);
            Append(report, "ScrollingRequired", ScrollingRequired.ToString());
            Append(report, "AppliedInterSectionSpacing", AppliedInterSectionSpacing);
            Append(report, "AppliedTopMargin", AppliedTopMargin);
            Append(report, "AppliedBottomMargin", AppliedBottomMargin);
            Append(report, "RemainingBackgroundHeight", RemainingBackgroundHeight);

            if (HasAcceptanceTargets)
            {
                report.Append("Targets: semanticSpan >= ")
                    .Append(Percent(RequiredSemanticSpanRatio))
                    .Append(" [").Append(MeetsSemanticSpanTarget ? "PASS" : "FAIL").Append("], ")
                    .Append("largestGap <= ").Append(Percent(MaximumSemanticGapRatio))
                    .Append(" [").Append(MeetsSemanticGapTarget ? "PASS" : "FAIL").AppendLine("]");
            }

            if (Screen == PrototypeScreen.Welcome)
            {
                if (HasWelcomeBrandingAndIntro)
                {
                    report.Append("WelcomeBrandingToIntroGap=")
                        .Append(Number(WelcomeBrandingToIntroGap))
                        .Append("; Maximum=").Append(Number(MaximumWelcomeBrandingToIntroGap))
                        .Append("; Order=").Append(WelcomeBrandingPrecedesIntro ? "branding-before-intro" : "invalid")
                        .Append("; Sections=").Append(WelcomeBrandingPath)
                        .Append(" -> ").Append(WelcomeIntroPath)
                        .Append(" [").Append(MeetsWelcomeBrandingToIntroGapTarget ? "PASS" : "FAIL")
                        .AppendLine("]");
                }
                else
                {
                    report.AppendLine(
                        "WelcomeBrandingToIntroGap=n/a; expected two visible top-level semantic sections [FAIL]");
                }
            }

            if (PrimaryAdaptiveRegion != null)
            {
                report.Append("PrimaryAdaptiveRegion=").Append(PrimaryAdaptiveRegion.Path)
                    .Append("; FinalHeight=").Append(Number(PrimaryAdaptiveRegion.FinalHeight))
                    .AppendLine();
            }

            report.AppendLine("Regions (reference units):");
            foreach (MultiRoomCompositionRegionMeasurement region in Regions)
            {
                report.Append("- ").Append(region.Path)
                    .Append("; Strategy=").Append(region.GrowthStrategy)
                    .Append("; Semantic=").Append(region.CountedAsSemanticContent)
                    .Append("; TopLevel=").Append(region.IsTopLevel)
                    .Append("; Adaptive=").Append(region.IsAdaptive)
                    .Append("; CollapseOnCompact=").Append(region.CollapsesOnCompact)
                    .Append("; Weight=").Append(Number(region.GrowthWeight))
                    .Append("; Min=").Append(Number(region.MinimumHeight))
                    .Append("; Preferred=").Append(Number(region.PreferredHeight))
                    .Append("; Max=").Append(Number(region.MaximumHeight))
                    .Append("; Final=").Append(Number(region.FinalHeight))
                    .Append("; Visible=").Append(region.IsVisible)
                    .AppendLine();
            }

            report.AppendLine("Semantic sections, top to bottom (reference units):");
            foreach (MultiRoomCompositionRegionMeasurement region in Regions
                         .Where(region => region.IsVisible && region.CountedAsSemanticContent)
                         .OrderByDescending(region => region.Top))
            {
                report.Append("- ").Append(region.Path)
                    .Append("; Top=").Append(Number(region.Top))
                    .Append("; Bottom=").Append(Number(region.Bottom))
                    .Append("; Height=").Append(Number(region.FinalHeight))
                    .AppendLine();
            }

            return report.ToString().TrimEnd();
        }

        private static void Append(StringBuilder builder, string label, float value)
        {
            builder.Append(label).Append('=').Append(Number(value)).AppendLine();
        }

        private static void Append(StringBuilder builder, string label, string value)
        {
            builder.Append(label).Append('=').Append(value).AppendLine();
        }

        private static string Number(float value)
        {
            return value.ToString("0.###", CultureInfo.InvariantCulture);
        }

        private static string Percent(float value)
        {
            return value.ToString("P1", CultureInfo.InvariantCulture);
        }
    }

    /// <summary>Editor-only measurement and reporting for the active serialized screen.</summary>
    public static class MultiRoomPrototypeCompositionAudit
    {
        public const float MaximumWelcomeBrandingToIntroGap = 120f;

        [MenuItem("CamDetect/Multi-Room/Audit Active Screen Composition")]
        public static void AuditActiveScreenComposition()
        {
            try
            {
                Debug.Log(Capture().FormatReport());
            }
            catch (Exception exception)
            {
                Debug.LogError("[Multi-room composition audit] " + exception.Message);
                throw;
            }
        }

        /// <summary>
        /// Captures the active screen in the supplied controller. When no controller
        /// is supplied, the controller in the active scene is used.
        /// </summary>
        public static MultiRoomCompositionSnapshot Capture(
            MultiRoomPrototypeController controller = null,
            bool refreshLayout = true)
        {
            controller = controller == null ? FindControllerInActiveScene() : controller;
            if (controller == null)
                throw new InvalidOperationException("No MultiRoomPrototypeController exists in the active scene.");

            MultiRoomPrototypeScreenView[] activeScreens = controller.Screens
                .Where(view => view != null && view.gameObject.activeInHierarchy)
                .ToArray();
            if (activeScreens.Length != 1)
                throw new InvalidOperationException(
                    $"Expected exactly one active serialized screen, found {activeScreens.Length}.");

            MultiRoomPrototypeScreenView view = activeScreens[0];
            if (view.AdaptiveSectionLayout == null)
                throw new InvalidOperationException(
                    $"Active screen '{view.Screen}' has no {nameof(MultiRoomAdaptiveSectionLayout)} metadata.");

            if (refreshLayout)
                RefreshLayout(controller, view);
            view.AdaptiveSectionLayout.RefreshSections();

            RectTransform content = view.Content;
            RectTransform viewport = view.ScrollRect == null ? null : view.ScrollRect.viewport;
            if (content == null || viewport == null)
                throw new InvalidOperationException($"Active screen '{view.Screen}' has an incomplete ScrollRect hierarchy.");

            var regions = new List<MultiRoomCompositionRegionMeasurement>();
            foreach (MultiRoomAdaptiveSection section in view.AdaptiveSectionLayout.Sections)
            {
                if (section == null)
                    continue;
                bool visible = IsSectionVisible(section);
                GetVerticalBounds(content, section.Target, out float top, out float bottom);
                regions.Add(new MultiRoomCompositionRegionMeasurement(
                    section,
                    HierarchyPath(section.transform),
                    section.transform.parent == content,
                    visible,
                    top,
                    bottom));
            }

            MultiRoomCompositionRegionMeasurement[] semantic = regions
                .Where(region => region.IsVisible && region.CountedAsSemanticContent)
                .OrderByDescending(region => region.Top)
                .ToArray();

            float semanticSpan = semantic.Length == 0
                ? 0f
                : semantic.Max(region => region.Top) - semantic.Min(region => region.Bottom);
            float largestGap = 0f;
            string largestGapAfter = string.Empty;
            string largestGapBefore = string.Empty;
            if (semantic.Length > 0)
            {
                float occupiedBottom = semantic[0].Bottom;
                string occupiedBottomPath = semantic[0].Path;
                for (int i = 1; i < semantic.Length; i++)
                {
                    MultiRoomCompositionRegionMeasurement next = semantic[i];
                    if (next.Top >= occupiedBottom - 0.01f)
                    {
                        if (next.Bottom < occupiedBottom)
                        {
                            occupiedBottom = next.Bottom;
                            occupiedBottomPath = next.Path;
                        }
                        continue;
                    }

                    float gap = occupiedBottom - next.Top;
                    if (gap > largestGap)
                    {
                        largestGap = gap;
                        largestGapAfter = occupiedBottomPath;
                        largestGapBefore = next.Path;
                    }
                    occupiedBottom = next.Bottom;
                    occupiedBottomPath = next.Path;
                }
            }

            MultiRoomCompositionRegionMeasurement[] welcomeLeadSections = view.Screen == PrototypeScreen.Welcome
                ? semantic.Where(region => region.IsTopLevel).Take(2).ToArray()
                : Array.Empty<MultiRoomCompositionRegionMeasurement>();
            bool hasWelcomeBrandingAndIntro = welcomeLeadSections.Length == 2;
            bool welcomeBrandingPrecedesIntro = hasWelcomeBrandingAndIntro &&
                                                welcomeLeadSections[0].Top >= welcomeLeadSections[1].Top;
            float welcomeBrandingToIntroGap = hasWelcomeBrandingAndIntro
                ? Mathf.Max(0f, welcomeLeadSections[0].Bottom - welcomeLeadSections[1].Top)
                : 0f;

            MultiRoomAdaptiveSectionLayout adaptive = view.AdaptiveSectionLayout;
            float safeAreaHeight = Height(controller.SafeAreaRoot);
            if (controller.ResponsiveLayout != null &&
                controller.ResponsiveLayout.Geometry.SafeReferenceSize.y > 0f)
                safeAreaHeight = controller.ResponsiveLayout.Geometry.SafeReferenceSize.y;

            return new MultiRoomCompositionSnapshot(
                view.Screen,
                safeAreaHeight,
                Height(controller.Header == null ? null : controller.Header.transform as RectTransform),
                Height(controller.Footer == null ? null : controller.Footer.transform as RectTransform),
                Height(viewport),
                adaptive.IntrinsicPreferredContentHeight,
                Height(content),
                semanticSpan,
                largestGap,
                largestGapAfter,
                largestGapBefore,
                adaptive.AppliedSpacing,
                adaptive.AppliedTopMargin,
                adaptive.AppliedBottomMargin,
                adaptive.RemainingBackgroundHeight,
                hasWelcomeBrandingAndIntro,
                welcomeBrandingPrecedesIntro,
                welcomeBrandingToIntroGap,
                hasWelcomeBrandingAndIntro ? welcomeLeadSections[0].Path : string.Empty,
                hasWelcomeBrandingAndIntro ? welcomeLeadSections[1].Path : string.Empty,
                regions);
        }

        public static void AcceptanceTargets(
            PrototypeScreen screen,
            out bool hasTargets,
            out float minimumSemanticSpanRatio,
            out float maximumSemanticGapRatio)
        {
            hasTargets = true;
            switch (screen)
            {
                case PrototypeScreen.Welcome:
                    minimumSemanticSpanRatio = 0.78f;
                    maximumSemanticGapRatio = 0.14f;
                    return;
                case PrototypeScreen.Method:
                    minimumSemanticSpanRatio = 0.74f;
                    maximumSemanticGapRatio = 0.14f;
                    return;
                case PrototypeScreen.SpaceCount:
                    minimumSemanticSpanRatio = 0.70f;
                    maximumSemanticGapRatio = 0.15f;
                    return;
                case PrototypeScreen.Registration:
                    minimumSemanticSpanRatio = 0.74f;
                    maximumSemanticGapRatio = 0.14f;
                    return;
                default:
                    hasTargets = false;
                    minimumSemanticSpanRatio = 0f;
                    maximumSemanticGapRatio = 1f;
                    return;
            }
        }

        private static void RefreshLayout(
            MultiRoomPrototypeController controller,
            MultiRoomPrototypeScreenView view)
        {
            if (controller.ResponsiveLayout != null)
                controller.ResponsiveLayout.ApplyCurrentDevice();

            Canvas.ForceUpdateCanvases();
            if (controller.SafeAreaRoot != null)
                LayoutRebuilder.ForceRebuildLayoutImmediate(controller.SafeAreaRoot);
            if (view.Content != null)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(view.Content);
                Canvas.ForceUpdateCanvases();
                LayoutRebuilder.ForceRebuildLayoutImmediate(view.Content);
            }
            Canvas.ForceUpdateCanvases();
        }

        private static MultiRoomPrototypeController FindControllerInActiveScene()
        {
            Scene activeScene = SceneManager.GetActiveScene();
            return UnityEngine.Object.FindObjectsOfType<MultiRoomPrototypeController>(true)
                .FirstOrDefault(controller => controller.gameObject.scene == activeScene);
        }

        private static void GetVerticalBounds(
            RectTransform relativeTo,
            RectTransform target,
            out float top,
            out float bottom)
        {
            var corners = new Vector3[4];
            target.GetWorldCorners(corners);
            top = float.NegativeInfinity;
            bottom = float.PositiveInfinity;
            for (int i = 0; i < corners.Length; i++)
            {
                float y = relativeTo.InverseTransformPoint(corners[i]).y;
                top = Mathf.Max(top, y);
                bottom = Mathf.Min(bottom, y);
            }
        }

        private static bool IsSectionVisible(MultiRoomAdaptiveSection section)
        {
            const float epsilon = 0.001f;
            RectTransform target = section.Target;
            if (target == null || !target.gameObject.activeInHierarchy ||
                target.rect.width <= 0.01f || target.rect.height <= 0.01f)
                return false;

            Graphic[] graphics = target.GetComponentsInChildren<Graphic>(true);
            if (graphics.Length == 0)
                return EffectiveCanvasGroupAlpha(target) > epsilon;

            foreach (Graphic graphic in graphics)
            {
                if (graphic == null || !graphic.enabled || !graphic.gameObject.activeInHierarchy ||
                    graphic.color.a <= epsilon || graphic.canvasRenderer.GetAlpha() <= epsilon)
                    continue;
                if (EffectiveCanvasGroupAlpha(graphic.transform) > epsilon)
                    return true;
            }
            return false;
        }

        private static float EffectiveCanvasGroupAlpha(Transform transform)
        {
            float alpha = 1f;
            while (transform != null)
            {
                bool ignoreParents = false;
                CanvasGroup[] groups = transform.GetComponents<CanvasGroup>();
                foreach (CanvasGroup group in groups)
                {
                    if (group == null || !group.enabled)
                        continue;
                    alpha *= group.alpha;
                    ignoreParents |= group.ignoreParentGroups;
                }
                if (ignoreParents || alpha <= 0.001f)
                    break;
                transform = transform.parent;
            }
            return alpha;
        }

        private static float Height(RectTransform rect)
        {
            return rect == null ? 0f : Mathf.Abs(rect.rect.height);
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
    }
}
