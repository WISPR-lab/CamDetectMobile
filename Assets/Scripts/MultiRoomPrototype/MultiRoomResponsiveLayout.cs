using System;
using UnityEngine;

namespace CamDetect.MultiRoomPrototype
{
    public enum MultiRoomLayoutProfile
    {
        CompactPhone,
        StandardPhone,
        TallPhone,
        TabletOrFoldable
    }

    public enum MultiRoomScreenLayoutMode
    {
        Hero = 0,
        // Preserve the serialized value previously used by FormOrList.
        LongList = 1,
        Live = 2,
        BalancedTask = 3
    }

    [Serializable]
    public struct MultiRoomResponsiveMetrics
    {
        public float HorizontalPageMargin;
        public float HeaderHeight;
        public float FooterHeight;
        public float StackedFooterHeight;
        public float ShellGap;
        public float StandardSpacing;
        public float SectionSpacing;
        public float CardPadding;
        public float MaximumBodyWidth;
        public float HeroMinimumHeight;
        public float HeroMaximumHeight;
        public float PrimaryButtonHeight;
        public float TypographyScale;
        public float WelcomeMapHeight;
        public float LiveTimerSize;

        public static MultiRoomResponsiveMetrics For(MultiRoomLayoutProfile profile)
        {
            switch (profile)
            {
                case MultiRoomLayoutProfile.CompactPhone:
                    return Create(32f, 112f, 128f, 232f, 12f, 12f, 24f, 20f,
                        960f, 330f, 500f, 88f, 0.94f, 330f, 230f);
                case MultiRoomLayoutProfile.TallPhone:
                    return Create(48f, 128f, 144f, 252f, 16f, 18f, 40f, 28f,
                        960f, 480f, 720f, 96f, 1.04f, 520f, 330f);
                case MultiRoomLayoutProfile.TabletOrFoldable:
                    return Create(56f, 128f, 144f, 252f, 16f, 18f, 36f, 28f,
                        960f, 440f, 660f, 96f, 1.02f, 460f, 310f);
                default:
                    return Create(48f, 128f, 144f, 244f, 16f, 16f, 32f, 24f,
                        960f, 400f, 620f, 96f, 1f, 420f, 280f);
            }
        }

        private static MultiRoomResponsiveMetrics Create(
            float margin,
            float header,
            float footer,
            float stackedFooter,
            float shellGap,
            float spacing,
            float sectionSpacing,
            float cardPadding,
            float maxBodyWidth,
            float heroMin,
            float heroMax,
            float buttonHeight,
            float typeScale,
            float mapHeight,
            float timerSize)
        {
            return new MultiRoomResponsiveMetrics
            {
                HorizontalPageMargin = margin,
                HeaderHeight = header,
                FooterHeight = footer,
                StackedFooterHeight = stackedFooter,
                ShellGap = shellGap,
                StandardSpacing = spacing,
                SectionSpacing = sectionSpacing,
                CardPadding = cardPadding,
                MaximumBodyWidth = maxBodyWidth,
                HeroMinimumHeight = heroMin,
                HeroMaximumHeight = heroMax,
                PrimaryButtonHeight = buttonHeight,
                TypographyScale = typeScale,
                WelcomeMapHeight = mapHeight,
                LiveTimerSize = timerSize
            };
        }
    }

    public struct MultiRoomShellGeometry
    {
        public Vector2 SafeReferenceSize;
        public Rect Header;
        public Rect ScreenHost;
        public Rect Footer;
        public float ContentWidth;
    }

    public static class MultiRoomResponsiveLayoutMath
    {
        public const float CompactAspectThreshold = 1.80f;
        public const float TallAspectThreshold = 2.05f;
        public const float CompactMaximumPixelWidth = 800f;
        public const float TabletMinimumPixelWidth = 1200f;

        public static MultiRoomLayoutProfile Classify(Vector2 safeAreaPixels)
        {
            if (safeAreaPixels.x <= 0f || safeAreaPixels.y <= 0f)
                return MultiRoomLayoutProfile.StandardPhone;

            float aspect = safeAreaPixels.y / safeAreaPixels.x;
            if (safeAreaPixels.x >= TabletMinimumPixelWidth && aspect < CompactAspectThreshold)
                return MultiRoomLayoutProfile.TabletOrFoldable;
            if (safeAreaPixels.x <= CompactMaximumPixelWidth)
                return MultiRoomLayoutProfile.CompactPhone;
            if (aspect > TallAspectThreshold)
                return MultiRoomLayoutProfile.TallPhone;
            return MultiRoomLayoutProfile.StandardPhone;
        }

        public static float CanvasScaleFactor(float width, float height)
        {
            if (width <= 0f || height <= 0f)
                return 1f;

            float logWidth = Mathf.Log(width / 1080f, 2f);
            float logHeight = Mathf.Log(height / 2160f, 2f);
            return Mathf.Pow(2f, Mathf.Lerp(logWidth, logHeight, 0.5f));
        }

        public static MultiRoomShellGeometry Calculate(
            Vector2 displayPixels,
            Rect safeAreaPixels,
            MultiRoomResponsiveMetrics metrics,
            float footerHeight)
        {
            float scale = CanvasScaleFactor(displayPixels.x, displayPixels.y);
            float safeWidth = safeAreaPixels.width / scale;
            float safeHeight = safeAreaPixels.height / scale;
            float contentWidth = Mathf.Min(
                metrics.MaximumBodyWidth,
                Mathf.Max(0f, safeWidth - metrics.HorizontalPageMargin * 2f));
            float hostBottom = footerHeight + metrics.ShellGap;
            float hostTop = safeHeight - metrics.HeaderHeight - metrics.ShellGap;

            return new MultiRoomShellGeometry
            {
                SafeReferenceSize = new Vector2(safeWidth, safeHeight),
                Header = new Rect((safeWidth - contentWidth) * 0.5f,
                    safeHeight - metrics.HeaderHeight, contentWidth, metrics.HeaderHeight),
                ScreenHost = new Rect(0f, hostBottom, safeWidth, Mathf.Max(0f, hostTop - hostBottom)),
                Footer = new Rect((safeWidth - contentWidth) * 0.5f, 0f, contentWidth, footerHeight),
                ContentWidth = contentWidth
            };
        }
    }

    /// <summary>
    /// Owns device classification and the explicit Header/ScreenHost/Footer shell.
    /// It changes RectTransform metrics only; protocol state remains in the presenter.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MultiRoomResponsiveLayout : MonoBehaviour
    {
        [SerializeField] private RectTransform safeAreaRoot;
        [SerializeField] private RectTransform header;
        [SerializeField] private RectTransform screenHost;
        [SerializeField] private RectTransform footer;
        [SerializeField] private RectTransform modalLayer;
        [SerializeField] private ResponsiveFooterLayout footerLayout;

        private int lastWidth = -1;
        private int lastHeight = -1;
        private Rect lastSafeArea;
        private bool captureOverride;
        private Vector2 overrideDisplayPixels;
        private Rect overrideSafeAreaPixels;
        private bool refreshRequested = true;
        private bool headerSuppressed;

        public MultiRoomLayoutProfile Profile { get; private set; } = MultiRoomLayoutProfile.StandardPhone;
        public MultiRoomResponsiveMetrics Metrics { get; private set; } =
            MultiRoomResponsiveMetrics.For(MultiRoomLayoutProfile.StandardPhone);
        public MultiRoomShellGeometry Geometry { get; private set; }
        public int Revision { get; private set; }
        public RectTransform SafeAreaRoot => safeAreaRoot;
        public RectTransform Header => header;
        public RectTransform ScreenHost => screenHost;
        public RectTransform Footer => footer;
        public ResponsiveFooterLayout FooterLayout => footerLayout;
        public bool HeaderSuppressed => headerSuppressed;

        public void Configure(
            RectTransform safeRoot,
            RectTransform headerRoot,
            RectTransform host,
            RectTransform footerRoot,
            RectTransform modal,
            ResponsiveFooterLayout adaptiveFooter)
        {
            safeAreaRoot = safeRoot;
            header = headerRoot;
            screenHost = host;
            footer = footerRoot;
            modalLayer = modal;
            footerLayout = adaptiveFooter;
            refreshRequested = true;
        }

        private void OnEnable()
        {
            refreshRequested = true;
        }

        private void Update()
        {
            if (captureOverride)
            {
                if (refreshRequested)
                    Apply(overrideDisplayPixels, overrideSafeAreaPixels, true);
                return;
            }

            Rect currentSafeArea = Screen.safeArea;
            if (refreshRequested || Screen.width != lastWidth || Screen.height != lastHeight || currentSafeArea != lastSafeArea)
                Apply(new Vector2(Screen.width, Screen.height), currentSafeArea, true);
        }

        public void ApplyCurrentDevice()
        {
            if (captureOverride)
                Apply(overrideDisplayPixels, overrideSafeAreaPixels, true);
            else
                Apply(new Vector2(Screen.width, Screen.height), Screen.safeArea, true);
        }

        public void RequestRefresh()
        {
            refreshRequested = true;
        }

        public void SetHeaderSuppressed(bool suppressed)
        {
            if (headerSuppressed == suppressed)
                return;
            headerSuppressed = suppressed;
            refreshRequested = true;
        }

        public void ApplyCaptureViewport(int width, int height, Rect safeAreaPixels)
        {
            captureOverride = true;
            overrideDisplayPixels = new Vector2(width, height);
            overrideSafeAreaPixels = safeAreaPixels;
            Apply(overrideDisplayPixels, overrideSafeAreaPixels, true);
        }

        public void ClearCaptureViewport()
        {
            captureOverride = false;
            refreshRequested = true;
            ApplyCurrentDevice();
        }

        public void RefreshContent()
        {
            Apply(captureOverride ? overrideDisplayPixels : new Vector2(Screen.width, Screen.height),
                captureOverride ? overrideSafeAreaPixels : Screen.safeArea, false);
        }

        private void Apply(Vector2 displayPixels, Rect safeAreaPixels, bool applySafeArea)
        {
            if (safeAreaRoot == null || header == null || screenHost == null || footer == null)
                return;

            if (displayPixels.x <= 0f || displayPixels.y <= 0f)
                displayPixels = new Vector2(1080f, 2160f);
            if (safeAreaPixels.width <= 0f || safeAreaPixels.height <= 0f)
                safeAreaPixels = new Rect(Vector2.zero, displayPixels);

            Profile = MultiRoomResponsiveLayoutMath.Classify(safeAreaPixels.size);
            Metrics = MultiRoomResponsiveMetrics.For(Profile);

            if (applySafeArea)
                ApplySafeAreaAnchors(displayPixels, safeAreaPixels);

            float preliminaryScale = MultiRoomResponsiveLayoutMath.CanvasScaleFactor(displayPixels.x, displayPixels.y);
            float safeReferenceWidth = safeAreaPixels.width / preliminaryScale;
            float availableFooterWidth = Mathf.Min(
                Metrics.MaximumBodyWidth,
                Mathf.Max(0f, safeReferenceWidth - Metrics.HorizontalPageMargin * 2f));
            float requiredFooterHeight = footerLayout == null
                ? Metrics.FooterHeight
                : footerLayout.Apply(Profile, Metrics, availableFooterWidth);

            MultiRoomResponsiveMetrics shellMetrics = Metrics;
            if (headerSuppressed)
                shellMetrics.HeaderHeight = 0f;
            Geometry = MultiRoomResponsiveLayoutMath.Calculate(displayPixels, safeAreaPixels, shellMetrics, requiredFooterHeight);
            ApplyShell(Geometry);

            ResponsivePreferredSize[] preferredSizes = safeAreaRoot.GetComponentsInChildren<ResponsivePreferredSize>(true);
            foreach (ResponsivePreferredSize preferredSize in preferredSizes)
                preferredSize.Apply(Profile, Metrics);

            ResponsiveTypography[] typography = safeAreaRoot.GetComponentsInChildren<ResponsiveTypography>(true);
            foreach (ResponsiveTypography text in typography)
                text.Apply(Metrics);

            ResponsiveWidthLimiter[] widthLimiters = safeAreaRoot.GetComponentsInChildren<ResponsiveWidthLimiter>(true);
            foreach (ResponsiveWidthLimiter limiter in widthLimiters)
                limiter.Apply(Metrics, Geometry.SafeReferenceSize.x);
            Canvas.ForceUpdateCanvases();

            MultiRoomResponsiveSpaceGrid[] spaceGrids = safeAreaRoot.GetComponentsInChildren<MultiRoomResponsiveSpaceGrid>(true);
            foreach (MultiRoomResponsiveSpaceGrid grid in spaceGrids)
                grid.Apply(Profile);
            Canvas.ForceUpdateCanvases();

            ViewportFillContent[] viewportFillers = safeAreaRoot.GetComponentsInChildren<ViewportFillContent>(true);
            foreach (ViewportFillContent filler in viewportFillers)
                filler.Apply(Profile, Metrics, Geometry.ScreenHost.height);
            Canvas.ForceUpdateCanvases();

            MultiRoomMapNodeAspect[] mapNodes = safeAreaRoot.GetComponentsInChildren<MultiRoomMapNodeAspect>(true);
            foreach (MultiRoomMapNodeAspect node in mapNodes)
                node.Apply();

            MultiRoomKeyboardAwareForm[] keyboardForms = safeAreaRoot.GetComponentsInChildren<MultiRoomKeyboardAwareForm>(true);
            foreach (MultiRoomKeyboardAwareForm keyboardForm in keyboardForms)
                keyboardForm.SetResponsiveLayout(this);

            lastWidth = Mathf.RoundToInt(displayPixels.x);
            lastHeight = Mathf.RoundToInt(displayPixels.y);
            lastSafeArea = safeAreaPixels;
            refreshRequested = false;
            Revision++;
        }

        private void ApplySafeAreaAnchors(Vector2 displayPixels, Rect safeAreaPixels)
        {
            Vector2 min = safeAreaPixels.position;
            Vector2 max = safeAreaPixels.position + safeAreaPixels.size;
            min.x /= displayPixels.x;
            min.y /= displayPixels.y;
            max.x /= displayPixels.x;
            max.y /= displayPixels.y;
            safeAreaRoot.anchorMin = min;
            safeAreaRoot.anchorMax = max;
            safeAreaRoot.offsetMin = Vector2.zero;
            safeAreaRoot.offsetMax = Vector2.zero;
        }

        private void ApplyShell(MultiRoomShellGeometry geometry)
        {
            SetTopCentered(header, geometry.Header.width, geometry.Header.height);
            SetBottomCentered(footer, geometry.Footer.width, geometry.Footer.height);

            screenHost.anchorMin = new Vector2(0f, 0f);
            screenHost.anchorMax = new Vector2(1f, 1f);
            screenHost.pivot = new Vector2(0.5f, 0.5f);
            screenHost.anchoredPosition = Vector2.zero;
            screenHost.offsetMin = new Vector2(0f, geometry.ScreenHost.yMin);
            screenHost.offsetMax = new Vector2(0f, geometry.ScreenHost.yMax - geometry.SafeReferenceSize.y);

            if (modalLayer != null)
            {
                modalLayer.anchorMin = Vector2.zero;
                modalLayer.anchorMax = Vector2.one;
                modalLayer.pivot = new Vector2(0.5f, 0.5f);
                modalLayer.anchoredPosition = Vector2.zero;
                modalLayer.sizeDelta = Vector2.zero;
            }
        }

        private static void SetTopCentered(RectTransform rect, float width, float height)
        {
            rect.anchorMin = new Vector2(0.5f, 1f);
            rect.anchorMax = new Vector2(0.5f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(width, height);
        }

        private static void SetBottomCentered(RectTransform rect, float width, float height)
        {
            rect.anchorMin = new Vector2(0.5f, 0f);
            rect.anchorMax = new Vector2(0.5f, 0f);
            rect.pivot = new Vector2(0.5f, 0f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(width, height);
        }
    }
}
