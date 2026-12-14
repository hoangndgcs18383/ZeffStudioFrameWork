#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using ZeffStudio.Framework.Bootstrap;
using ZeffStudio.Framework.Common;

namespace ZeffStudio.Framework.Editor
{
    /// <summary>
    /// Modern UI Toolkit onboarding and reference guide for Zeff Studio Framework.
    /// <para>
    /// Auto-open behavior:
    /// - Opens automatically once per Unity Editor session when the project loads (via <see cref="SessionState"/>),
    ///   never re-opening on script recompiles or Play Mode transitions.
    /// - Skips auto-open in batchmode/CI and when the user enables "Không hiện lại nữa" (persisted per-project
    ///   in <see cref="EditorPrefs"/> via a deterministic project-path hash).
    /// - Always re-openable via <c>Window -> Zeff Studio -> Getting Started Guide</c>.
    /// </para>
    /// </summary>
    [InitializeOnLoad]
    public sealed class FrameworkWelcomeWindow : EditorWindow
    {
        private const string MenuPath = "Window/Zeff Studio/Getting Started Guide";
        private const string ResetMenuPath = "Tools/Zeff Studio/Reset Welcome Guide (Show on Startup)";
        private const string SessionShownKey = "ZeffStudio.Framework.WelcomeWindow.ShownThisSession";
        private const string DontShowPrefPrefix = "ZeffStudio.Framework.WelcomeWindow.DontShowAgain.";

        private readonly struct NavItemDefinition
        {
            public readonly string Number;
            public readonly string Title;
            public readonly string Subtitle;

            public NavItemDefinition(string number, string title, string subtitle)
            {
                Number = number;
                Title = title;
                Subtitle = subtitle;
            }
        }

        private static readonly NavItemDefinition[] NavItems =
        {
            new NavItemDefinition("01", "Bắt đầu nhanh", "Bootstrap & 4 bước cài"),
            new NavItemDefinition("02", "Addressables", "Lease, Label & Download"),
            new NavItemDefinition("03", "Pooling", "Reset, Spread & VFX"),
            new NavItemDefinition("04", "Audio", "Crossfade, Duck & Limit"),
            new NavItemDefinition("05", "Messaging & Save", "EventBus & Atomic Save"),
            new NavItemDefinition("06", "SceneFlow & UI", "Transition & Layer Stack"),
            new NavItemDefinition("07", "Time & State", "Pause Lease, Timer & FSM"),
            new NavItemDefinition("08", "Task / UniTask", "Cờ biên dịch ZEFF_UNITASK")
        };

        private static readonly HashSet<string> CSharpKeywords = new HashSet<string>(StringComparer.Ordinal)
        {
            "using", "namespace", "class", "struct", "interface", "public", "private", "protected",
            "internal", "static", "readonly", "const", "sealed", "void", "bool", "int", "float",
            "string", "var", "new", "return", "if", "else", "async", "await", "true", "false", "null", "try", "catch"
        };

        private static readonly HashSet<string> FrameworkTypeNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "FrameworkServices", "FrameworkBootstrap", "LeaseBag", "SceneCancellationScope",
            "AssetLease", "AssetGroupLease", "InstanceLease", "AssetReferenceT", "Sprite", "AudioClip", "GameObject",
            "AddressablesPrefabPool", "PooledProjectileExample", "PooledVfxAutoReturn", "PoolOptions", "IPoolable",
            "AudioService", "MusicPlayer", "SfxPlayer", "AudioVolumeController", "AudioConfig",
            "AudioCue", "AudioPlaybackHandle", "AudioSource", "AudioListener", "PooledAudioSource",
            "EventBus", "EventSubscription", "SaveService", "SaveLoadResult", "AudioSettingsSaveAdapter",
            "SceneFlowService", "SceneLease", "SceneLoadRequest", "LoadSceneMode",
            "UIManager", "UIViewHandle", "UIViewBase", "UILayer", "UIViewLifetime",
            "TimeService", "PauseLease", "TimerHandle", "AsyncStateMachine", "StateTransitionPolicy",
            "CancellationToken", "Task", "UniTask", "AsyncBackendInfo"
        };

        [SerializeField] private int _selectedTab;

        private ThemePalette _theme;
        private ScrollView _scrollView;
        private VisualElement _contentHost;
        private VisualElement _toastBanner;
        private VisualElement _toastAccentBar;
        private Label _toastLabel;
        private IVisualElementScheduledItem _toastHideSchedule;
        private readonly List<NavButtonView> _navButtons = new List<NavButtonView>();

        static FrameworkWelcomeWindow()
        {
            // Defer until Editor initialization completes; calling GetWindow inside a static constructor is unsafe.
            EditorApplication.delayCall += TryAutoOpenOnProjectLoad;
        }

        private static string ProjectDontShowPrefKey
        {
            get
            {
                // Scope preference per Unity project with a deterministic hash so dismissing in one project
                // does not hide the onboarding guide in another project.
                string projectPath = Application.dataPath ?? "default";
                return DontShowPrefPrefix + ComputeStableHashHex(projectPath);
            }
        }

        public static bool DontShowAgain
        {
            get => EditorPrefs.GetBool(ProjectDontShowPrefKey, false);
            set => EditorPrefs.SetBool(ProjectDontShowPrefKey, value);
        }

        private static void TryAutoOpenOnProjectLoad()
        {
            if (Application.isBatchMode || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return;
            }

            if (DontShowAgain)
            {
                return;
            }

            if (SessionState.GetBool(SessionShownKey, false))
            {
                return;
            }

            SessionState.SetBool(SessionShownKey, true);
            Open();
        }

        [MenuItem(MenuPath, priority = 0)]
        public static void Open()
        {
            FrameworkWelcomeWindow window = GetWindow<FrameworkWelcomeWindow>(
                utility: false,
                title: "Zeff Framework Guide",
                focus: true);
            window.minSize = new Vector2(820f, 560f);
            Rect current = window.position;
            if (current.width < 820f || current.height < 560f)
            {
                window.position = new Rect(
                    current.x,
                    current.y,
                    Mathf.Max(current.width, 920f),
                    Mathf.Max(current.height, 640f));
            }

            window.Show();
        }

        [MenuItem(ResetMenuPath)]
        public static void ResetStartupPreference()
        {
            DontShowAgain = false;
            SessionState.SetBool(SessionShownKey, false);
            Debug.Log("[Zeff.Editor] Đã bật lại tự động mở Zeff Framework Guide khi mở project.");
            Open();
        }

        public void CreateGUI()
        {
            _theme = ThemePalette.Current();
            _navButtons.Clear();

            VisualElement root = rootVisualElement;
            root.Clear();
            root.style.flexDirection = FlexDirection.Column;
            root.style.flexGrow = 1f;
            root.style.backgroundColor = _theme.CanvasBg;

            var mainRow = new VisualElement();
            mainRow.style.flexDirection = FlexDirection.Row;
            mainRow.style.flexGrow = 1f;
            mainRow.style.overflow = Overflow.Hidden;
            root.Add(mainRow);

            mainRow.Add(BuildSidebar());
            mainRow.Add(BuildReadingPane());
            root.Add(BuildFooter());

            SelectTab(Mathf.Clamp(_selectedTab, 0, NavItems.Length - 1), resetScroll: false);
        }

        // ------------------------------------------------------------------
        // Sidebar Navigation
        // ------------------------------------------------------------------

        private VisualElement BuildSidebar()
        {
            var sidebar = new VisualElement();
            sidebar.style.width = 236f;
            sidebar.style.flexShrink = 0f;
            sidebar.style.flexDirection = FlexDirection.Column;
            sidebar.style.backgroundColor = _theme.SidebarBg;
            sidebar.style.borderRightWidth = 1f;
            sidebar.style.borderRightColor = _theme.Border;

            // Brand header
            var brandRow = new VisualElement();
            brandRow.style.flexDirection = FlexDirection.Row;
            brandRow.style.alignItems = Align.Center;
            SetPadding(brandRow, 16f, 16f, 16f, 14f);
            brandRow.style.borderBottomWidth = 1f;
            brandRow.style.borderBottomColor = _theme.Border;

            var logoBadge = new VisualElement();
            logoBadge.style.width = 34f;
            logoBadge.style.height = 34f;
            logoBadge.style.flexShrink = 0f;
            logoBadge.style.alignItems = Align.Center;
            logoBadge.style.justifyContent = Justify.Center;
            logoBadge.style.backgroundColor = _theme.Indigo;
            SetRadius(logoBadge, 9f);
            SetBorder(logoBadge, 1f, WithAlpha(Color.white, 0.22f));
            logoBadge.style.marginRight = 10f;

            var logoText = new Label("ZF");
            logoText.style.fontSize = 13f;
            logoText.style.unityFontStyleAndWeight = FontStyle.Bold;
            logoText.style.color = Color.white;
            logoText.style.unityTextAlign = TextAnchor.MiddleCenter;
            logoBadge.Add(logoText);
            brandRow.Add(logoBadge);

            var brandTitleCol = new VisualElement();
            brandTitleCol.style.flexDirection = FlexDirection.Column;
            var brandTitle = new Label("Zeff Studio");
            brandTitle.style.fontSize = 14f;
            brandTitle.style.unityFontStyleAndWeight = FontStyle.Bold;
            brandTitle.style.color = _theme.TextPrimary;
            var brandSub = new Label("Framework  •  v0.4.0");
            brandSub.style.fontSize = 10.5f;
            brandSub.style.color = _theme.TextMuted;
            brandSub.style.marginTop = 1f;
            brandTitleCol.Add(brandTitle);
            brandTitleCol.Add(brandSub);
            brandRow.Add(brandTitleCol);

            sidebar.Add(brandRow);

            // Section heading
            var navHeading = new Label("MỤC HƯỚNG DẪN");
            navHeading.style.fontSize = 10f;
            navHeading.style.unityFontStyleAndWeight = FontStyle.Bold;
            navHeading.style.color = _theme.TextMuted;
            SetPadding(navHeading, 14f, 14f, 12f, 4f);
            sidebar.Add(navHeading);

            // Scrollable navigation items (fits 8 modules cleanly at minimum height)
            var navScroll = new ScrollView(ScrollViewMode.Vertical);
            navScroll.style.flexGrow = 1f;
            navScroll.verticalScrollerVisibility = ScrollerVisibility.Auto;
            navScroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;

            for (int i = 0; i < NavItems.Length; i++)
            {
                int index = i;
                Color accent = _theme.AccentForTab(index);
                NavButtonView navView = CreateNavButton(NavItems[index], accent, () => SelectTab(index, resetScroll: true));
                _navButtons.Add(navView);
                navScroll.contentContainer.Add(navView.Button);
            }

            sidebar.Add(navScroll);

            // Sidebar bottom tools & status
            var utilSection = new VisualElement();
            utilSection.style.borderTopWidth = 1f;
            utilSection.style.borderTopColor = _theme.Border;
            SetPadding(utilSection, 12f, 12f, 12f, 12f);

            var statusPill = new VisualElement();
            statusPill.style.flexDirection = FlexDirection.Row;
            statusPill.style.alignItems = Align.Center;
            statusPill.style.backgroundColor = _theme.SubtleBg;
            SetBorder(statusPill, 1f, _theme.Border);
            SetRadius(statusPill, 6f);
            SetPadding(statusPill, 9f, 9f, 6f, 6f);
            statusPill.style.marginBottom = 8f;
            statusPill.tooltip = AsyncBackendInfo.Summary;

            Color statusColor = AsyncBackendInfo.IsUniTaskEnabled ? _theme.Emerald : _theme.Indigo;
            var statusDot = new VisualElement();
            statusDot.style.width = 8f;
            statusDot.style.height = 8f;
            statusDot.style.flexShrink = 0f;
            statusDot.style.backgroundColor = statusColor;
            SetRadius(statusDot, 4f);
            statusDot.style.marginRight = 7f;
            statusPill.Add(statusDot);

            var statusText = new Label(AsyncBackendInfo.IsUniTaskEnabled ? "UniTask Active" : "Task Only (C#)");
            statusText.style.fontSize = 11f;
            statusText.style.unityFontStyleAndWeight = FontStyle.Bold;
            statusText.style.color = _theme.TextSecondary;
            statusPill.Add(statusText);
            utilSection.Add(statusPill);

            Button debuggerBtn = CreateSecondaryButton("Mở Framework Debugger", () =>
            {
                FrameworkDebuggerWindow.Open();
                ShowToast("Đã mở cửa sổ Framework Debugger.", _theme.Indigo);
            });
            debuggerBtn.style.marginBottom = 6f;
            utilSection.Add(debuggerBtn);

            Button validatorBtn = CreateSecondaryButton("Mở Project Validator", () =>
            {
                FrameworkValidatorWindow.Open();
                ShowToast("Đã mở cửa sổ Framework Validator.", _theme.Violet);
            });
            validatorBtn.style.marginBottom = 6f;
            utilSection.Add(validatorBtn);

            Button handoffBtn = CreateSecondaryButton("Mở tài liệu Handoff", OpenHandoffDocument);
            utilSection.Add(handoffBtn);

            sidebar.Add(utilSection);
            return sidebar;
        }

        private NavButtonView CreateNavButton(NavItemDefinition def, Color accent, Action onClick)
        {
            var btn = new Button(onClick);
            btn.text = string.Empty;
            btn.style.backgroundImage = StyleKeyword.None;
            btn.style.flexDirection = FlexDirection.Row;
            btn.style.alignItems = Align.Center;
            btn.style.unityTextAlign = TextAnchor.MiddleLeft;
            SetMargin(btn, 10f, 10f, 2f, 2f);
            SetPadding(btn, 9f, 10f, 7f, 7f);
            SetRadius(btn, 8f);
            SetBorder(btn, 1f, Color.clear);
            btn.style.borderLeftWidth = 3f;

            var numBadge = new VisualElement();
            numBadge.style.width = 24f;
            numBadge.style.height = 24f;
            numBadge.style.flexShrink = 0f;
            numBadge.style.alignItems = Align.Center;
            numBadge.style.justifyContent = Justify.Center;
            SetRadius(numBadge, 6f);
            numBadge.style.marginRight = 9f;

            var numLabel = new Label(def.Number);
            numLabel.style.fontSize = 10.5f;
            numLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            numLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
            numBadge.Add(numLabel);
            btn.Add(numBadge);

            var textCol = new VisualElement();
            textCol.style.flexDirection = FlexDirection.Column;
            textCol.style.flexShrink = 1f;

            var titleLabel = new Label(def.Title);
            titleLabel.style.fontSize = 12f;

            var subLabel = new Label(def.Subtitle);
            subLabel.style.fontSize = 10f;
            subLabel.style.color = _theme.TextMuted;
            subLabel.style.marginTop = 1f;

            textCol.Add(titleLabel);
            textCol.Add(subLabel);
            btn.Add(textCol);

            var view = new NavButtonView(btn, numBadge, numLabel, titleLabel, accent);

            btn.RegisterCallback<MouseEnterEvent>(_ =>
            {
                view.IsHovered = true;
                ApplyNavButtonStyle(view);
            });
            btn.RegisterCallback<MouseLeaveEvent>(_ =>
            {
                view.IsHovered = false;
                ApplyNavButtonStyle(view);
            });

            return view;
        }

        private void SelectTab(int tabIndex, bool resetScroll)
        {
            _selectedTab = tabIndex;

            for (int i = 0; i < _navButtons.Count; i++)
            {
                _navButtons[i].IsActive = i == _selectedTab;
                ApplyNavButtonStyle(_navButtons[i]);
            }

            if (_contentHost == null)
            {
                return;
            }

            _contentHost.Clear();
            switch (_selectedTab)
            {
                case 0:
                    BuildQuickStartContent(_contentHost);
                    break;
                case 1:
                    BuildAddressablesContent(_contentHost);
                    break;
                case 2:
                    BuildPoolingContent(_contentHost);
                    break;
                case 3:
                    BuildAudioContent(_contentHost);
                    break;
                case 4:
                    BuildMessagingSaveContent(_contentHost);
                    break;
                case 5:
                    BuildSceneFlowUIContent(_contentHost);
                    break;
                case 6:
                    BuildTimeStateContent(_contentHost);
                    break;
                case 7:
                    BuildAsyncFlagContent(_contentHost);
                    break;
            }

            if (resetScroll && _scrollView != null)
            {
                _scrollView.scrollOffset = Vector2.zero;
            }
        }

        private void ApplyNavButtonStyle(NavButtonView view)
        {
            if (view.IsActive)
            {
                view.Button.style.backgroundColor = WithAlpha(view.Accent, _theme.IsDark ? 0.16f : 0.11f);
                view.Button.style.borderTopColor = WithAlpha(view.Accent, 0.28f);
                view.Button.style.borderRightColor = WithAlpha(view.Accent, 0.28f);
                view.Button.style.borderBottomColor = WithAlpha(view.Accent, 0.28f);
                view.Button.style.borderLeftColor = view.Accent;

                view.NumberBadge.style.backgroundColor = view.Accent;
                view.NumberLabel.style.color = Color.white;
                view.TitleLabel.style.color = _theme.TextPrimary;
                view.TitleLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            }
            else
            {
                view.Button.style.backgroundColor = view.IsHovered ? _theme.CardHoverBg : Color.clear;
                view.Button.style.borderTopColor = Color.clear;
                view.Button.style.borderRightColor = Color.clear;
                view.Button.style.borderBottomColor = Color.clear;
                view.Button.style.borderLeftColor = view.IsHovered ? WithAlpha(view.Accent, 0.45f) : Color.clear;

                view.NumberBadge.style.backgroundColor = WithAlpha(view.Accent, _theme.IsDark ? 0.16f : 0.12f);
                view.NumberLabel.style.color = view.Accent;
                view.TitleLabel.style.color = view.IsHovered ? _theme.TextPrimary : _theme.TextSecondary;
                view.TitleLabel.style.unityFontStyleAndWeight = FontStyle.Normal;
            }
        }

        // ------------------------------------------------------------------
        // Right Reading Pane + Toast
        // ------------------------------------------------------------------

        private VisualElement BuildReadingPane()
        {
            var pane = new VisualElement();
            pane.style.flexGrow = 1f;
            pane.style.flexShrink = 1f;
            pane.style.flexDirection = FlexDirection.Column;
            pane.style.overflow = Overflow.Hidden;

            // Toast notification banner (collapsed until triggered)
            _toastBanner = new VisualElement();
            _toastBanner.style.display = DisplayStyle.None;
            _toastBanner.style.flexDirection = FlexDirection.Row;
            _toastBanner.style.alignItems = Align.Center;
            _toastBanner.style.backgroundColor = _theme.CardBg;
            _toastBanner.style.borderBottomWidth = 1f;
            _toastBanner.style.borderBottomColor = _theme.Border;
            SetPadding(_toastBanner, 16f, 16f, 9f, 9f);

            _toastAccentBar = new VisualElement();
            _toastAccentBar.style.width = 4f;
            _toastAccentBar.style.height = 16f;
            SetRadius(_toastAccentBar, 2f);
            _toastAccentBar.style.marginRight = 10f;
            _toastBanner.Add(_toastAccentBar);

            _toastLabel = new Label();
            _toastLabel.style.fontSize = 12f;
            _toastLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            _toastLabel.style.color = _theme.TextPrimary;
            _toastLabel.style.whiteSpace = WhiteSpace.Normal;
            _toastLabel.style.flexShrink = 1f;
            _toastBanner.Add(_toastLabel);
            pane.Add(_toastBanner);

            _scrollView = new ScrollView(ScrollViewMode.Vertical);
            _scrollView.style.flexGrow = 1f;
            _scrollView.verticalScrollerVisibility = ScrollerVisibility.Auto;
            _scrollView.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            SetPadding(_scrollView.contentContainer, 24f, 26f, 22f, 28f);

            _contentHost = new VisualElement();
            _contentHost.style.flexDirection = FlexDirection.Column;
            _scrollView.Add(_contentHost);
            pane.Add(_scrollView);

            return pane;
        }

        private void ShowToast(string message, Color accent)
        {
            if (_toastBanner == null || _toastLabel == null)
            {
                return;
            }

            _toastAccentBar.style.backgroundColor = accent;
            _toastLabel.text = message;
            _toastBanner.style.display = DisplayStyle.Flex;

            _toastHideSchedule?.Pause();
            _toastHideSchedule = _toastBanner.schedule.Execute(() =>
            {
                if (_toastBanner != null)
                {
                    _toastBanner.style.display = DisplayStyle.None;
                }
            }).StartingIn(3500);
        }

        // ------------------------------------------------------------------
        // Tab 1: Quick Start
        // ------------------------------------------------------------------

        private void BuildQuickStartContent(VisualElement parent)
        {
            Color accent = _theme.Indigo;
            VisualElement hero = CreateHeroBanner(
                "QUICK START",
                "Thiết lập Zeff Studio Framework",
                "Kiến trúc không Singleton global: mọi service (Addressables, Pooling, Audio) đều được khởi tạo và dọn dẹp tường minh qua FrameworkBootstrap / FrameworkServices.",
                accent,
                out VisualElement ctaRow);

            Button createBtn = CreatePrimaryButton("+ Tạo FrameworkBootstrap trong Scene", accent, CreateBootstrapInActiveScene);
            createBtn.style.marginRight = 8f;
            ctaRow.Add(createBtn);

            Button dbgBtn = CreateSecondaryButton("Mở Framework Debugger", () => FrameworkDebuggerWindow.Open(), fullWidth: false);
            ctaRow.Add(dbgBtn);
            parent.Add(hero);

            // Architecture Lifecycle Flow Card
            VisualElement flowCard = CreateCard(marginBottom: 14f);
            flowCard.Add(CreateCardHeading("Vòng đời khởi tạo & dọn dẹp xác định (Dependency DAG)", _theme.TextPrimary));

            flowCard.Add(CreateFlowStrip(
                "Khởi tạo:",
                135f,
                accent,
                "1. Addressables",
                "2. Pools",
                "3. Audio"));

            VisualElement teardownStrip = CreateFlowStrip(
                "Dọn dẹp (OnDestroy):",
                135f,
                _theme.Amber,
                "1. Audio",
                "2. Pools",
                "3. Addressables");
            teardownStrip.style.marginTop = 8f;
            flowCard.Add(teardownStrip);
            parent.Add(flowCard);

            // 4 Step Cards
            string cAccent = _theme.Hex(accent);
            string cSky = _theme.Hex(_theme.Sky);
            string cEmerald = _theme.Hex(_theme.Emerald);
            string cAmber = _theme.Hex(_theme.Amber);

            parent.Add(CreateStepCard(
                "01",
                "Thêm FrameworkBootstrap vào scene khởi động",
                accent,
                $"Bấm nút <color={cAccent}><b>+ Tạo FrameworkBootstrap trong Scene</b></color> ở trên hoặc tự gắn component <b>FrameworkBootstrap</b> lên GameObject gốc.",
                "Bật <b>Dont Destroy On Load</b> để giữ xuyên suốt các scene, và bật <b>Dispose Scene Pools On Unload</b> để tự giải phóng pool theo từng scene."));

            parent.Add(CreateStepCard(
                "02",
                "Cấu hình Audio & tái sử dụng nguồn âm thanh (tùy chọn)",
                _theme.Amber,
                $"Tạo ScriptableObject: <color={cAmber}><b>Assets → Create → Zeff Studio → Framework → Audio Config</b></color> rồi kéo vào <b>FrameworkBootstrap</b>.",
                "Nếu project đã có <b>AudioMixer</b>, <b>AudioSource</b> nhạc nền hoặc prefab SFX riêng, gán trực tiếp vào <b>AudioConfig</b> / <b>Existing Source</b> để kế thừa."));

            parent.Add(CreateStepCard(
                "03",
                "Truyền tham chiếu FrameworkServices cho caller",
                _theme.Sky,
                $"Kéo tham chiếu <b>FrameworkBootstrap</b> vào controller hoặc đăng ký <color={cSky}><b>bootstrap.Services</b></color> vào DI container (VContainer / Zenject).",
                "Caller giữ lease/pool gắn với vòng đời màn hình hoặc scene, không gọi qua biến global tĩnh."));

            parent.Add(CreateStepCard(
                "04",
                "Theo dõi & kiểm thử trực tiếp trong Play Mode",
                _theme.Emerald,
                $"Mở <color={cEmerald}><b>Window → Zeff Studio → Framework Debugger</b></color> để soi trực tiếp số lượng lease, Active/Idle từng pool và audio đang phát.",
                "Import mẫu chạy thử hoàn chỉnh tại <b>Package Manager → Zeff Studio Framework → Samples → Basic Usage</b>."));
        }

        // ------------------------------------------------------------------
        // Tab 2: Addressables
        // ------------------------------------------------------------------

        private void BuildAddressablesContent(VisualElement parent)
        {
            Color accent = _theme.Sky;
            parent.Add(CreateHeroBanner(
                "ADDRESSABLES",
                "Quyền sở hữu Handle tường minh",
                "Mỗi lời gọi Load hoặc Instantiate luôn trả về một Lease độc lập và có đường giải phóng tương ứng — không rò rỉ handle khi load lỗi hay đổi scene giữa chừng.",
                accent,
                out _));

            parent.Add(CreateCallout(
                "LƯU Ý QUAN TRỌNG",
                "Không gọi trực tiếp AssetReference.LoadAssetAsync() (vì Unity cache 1 handle duy nhất gây lỗi khi nhiều caller load đồng thời). Luôn đi qua services.Addressables và truyền CancellationToken.",
                _theme.Amber));

            // 2-Column Ownership Cards
            parent.Add(CreateTwoColumnRow(
                CreateInfoColumnCard(
                    "Load Asset  →  AssetLease<T>",
                    accent,
                    "Caller giữ <b>AssetLease&lt;T&gt;</b> trong suốt thời gian dùng <b>lease.Asset</b>.",
                    "Gom nhiều lease vào <b>LeaseBag</b> để tự release hàng loạt theo thứ tự LIFO trong <b>OnDestroy()</b>.",
                    "Gọi <b>lease.Release()</b> nhiều lần hoàn toàn an toàn (idempotent)."),
                CreateInfoColumnCard(
                    "Instantiate  →  InstanceLease",
                    _theme.Indigo,
                    "Trả về <b>InstanceLease</b> bọc <b>Addressables.ReleaseInstance</b>.",
                    "Nếu caller rời scene giữa lúc đang load (<b>SceneCancellationScope</b> hủy), loader tự release handle ngay khi Addressables hoàn tất.",
                    "Nhiều caller dùng chung 1 key giữ các lease độc lập dựa trên ref-count gốc của Unity.")));

            const string code =
@"private readonly LeaseBag _leases = new LeaseBag();

async Task LoadIconAsync(FrameworkServices services, AssetReferenceT<Sprite> iconRef)
{
    using var scope = SceneCancellationScope.CreateForScene(
        gameObject.scene, destroyCancellationToken);

    AssetLease<Sprite> lease = _leases.Add(
        await services.Addressables.LoadAssetAsync<Sprite>(iconRef, scope.Token));

    image.sprite = lease.Asset;
}

void OnDestroy() => _leases.Dispose(); // Tự gọi Release() mọi lease đang giữ";

            parent.Add(CreateCodeBlock("C#  •  Load Asset + LeaseBag + SceneCancellationScope", code));
        }

        // ------------------------------------------------------------------
        // Tab 3: Pooling
        // ------------------------------------------------------------------

        private void BuildPoolingContent(VisualElement parent)
        {
            Color accent = _theme.Emerald;
            parent.Add(CreateHeroBanner(
                "POOLING",
                "Object, Component & Addressables Prefab Pool",
                "Ranh giới reset state rạch ròi giữa Pool và IPoolable, chống trả hai lần O(1) và đảm bảo giải phóng tài nguyên Addressables theo đúng thứ tự an toàn.",
                accent,
                out _));

            parent.Add(CreateTwoColumnRow(
                CreateInfoColumnCard(
                    "Pool tự xử lý lúc Rent / Return",
                    accent,
                    "<b>Rent:</b> SetParent → Position/Rotation → <b>SetActive(true)</b> trước rồi mới gọi <b>OnRentFromPool()</b>.",
                    "<b>Return:</b> Gọi <b>OnReturnToPool()</b> khi còn active, sau đó mới <b>SetActive(false)</b> và reset local transform.",
                    "<b>Double-Return:</b> Kiểm tra O(1) bằng active/idle HashSet — mặc định ghi cảnh báo & bỏ qua (hoặc chọn ThrowException)."),
                CreateInfoColumnCard(
                    "Component (IPoolable) tự xử lý",
                    _theme.Sky,
                    "Reset dữ liệu gameplay riêng: HP, vận tốc, timer, trạng thái đã bắn.",
                    "Dọn coroutine, particle system, trail renderer hoặc event listener trong <b>OnReturnToPool()</b>.",
                    "Gắn <b>ownerScene</b> khi tạo qua <b>PoolRegistry</b> để tự động đóng pool lúc đổi scene.")));

            VisualElement teardownCard = CreateCard(marginBottom: 14f);
            teardownCard.Add(CreateCardHeading("Thứ tự đóng AddressablesPrefabPool<T>.Dispose() (Bắt buộc)", _theme.TextPrimary));
            teardownCard.Add(CreateFlowStrip(
                "Đóng Pool:",
                0f,
                accent,
                "1. Hủy Active Instances",
                "2. Hủy Idle Instances",
                "3. Release AssetLease<GameObject>"));
            parent.Add(teardownCard);

            const string code =
@"var pool = services.Pools.CreateAddressablesPrefabPool<PooledProjectileExample>(
    projectilePrefabRef,
    new PoolOptions { PoolName = ""[Pool] Projectile"", MaxSize = 32 },
    ownerScene: gameObject.scene);

await pool.PrewarmAsync(8, ct);

PooledProjectileExample bullet = pool.Rent(spawnPos, spawnRot);
// ... sau khi dùng xong:
pool.Return(bullet);";

            parent.Add(CreateCodeBlock("C#  •  AddressablesPrefabPool<T>", code));
        }

        // ------------------------------------------------------------------
        // Tab 4: Audio
        // ------------------------------------------------------------------

        private void BuildAudioContent(VisualElement parent)
        {
            Color accent = _theme.Amber;
            parent.Add(CreateHeroBanner(
                "AUDIO",
                "Tách biệt Nhạc nền (BGM) & Hiệu ứng (SFX)",
                "Tận dụng AudioMixer có sẵn, quản lý pooled AudioSource thông minh và giữ AudioClip Addressables cho tới khi mọi lượt phát kết thúc.",
                accent,
                out _));

            parent.Add(CreateTwoColumnRow(
                CreateInfoColumnCard(
                    "MusicPlayer (BGM + Crossfade)",
                    accent,
                    "2 kênh crossfade mượt theo <b>unscaledDeltaTime</b>.",
                    "Trong lúc crossfade, cả lease bài cũ lẫn bài mới đều được giữ; lease bài cũ chỉ release sau khi fade-out xong.",
                    "Đổi bài giữa lúc đang load sẽ hủy lượt load cũ ngay để tránh phát đè."),
                CreateInfoColumnCard(
                    "SfxPlayer (Pooled AudioSource)",
                    _theme.Sky,
                    "Chỉ trả <b>PooledAudioSource</b> về pool khi phát xong tự nhiên hoặc bị gọi <b>Stop()</b> (an toàn khi Pause / AudioListener.pause).",
                    "Mỗi lượt phát Addressables giữ 1 lease riêng — clip chỉ unload khi lượt phát chồng cuối cùng kết thúc.",
                    "<b>AudioPlaybackHandle</b> theo thế hệ ID, không dừng nhầm source đã tái sử dụng.")));

            parent.Add(CreateCallout(
                "CẤU HÌNH AUDIO TRONG INSPECTOR",
                "Tạo AudioCue qua Assets → Create → Zeff Studio → Framework → Audio Cue (hỗ trợ cả Direct Clip lẫn Addressable Clip) và AudioConfig để tránh giảm âm 2 lần khi dùng AudioMixer.",
                accent));

            const string code =
@"services.Audio.Volume.SetMasterVolume(0.8f);
await services.Audio.Music.PlayCueAsync(bgmCue, cancellationToken: ct);

AudioPlaybackHandle sfx = await services.Audio.Sfx.PlayCueAsync(
    shootCue, transform.position, ct);

// Dừng sớm an toàn — tự giải phóng clip lease & trả AudioSource về pool
sfx.Stop();";

            parent.Add(CreateCodeBlock("C#  •  Volume, MusicPlayer & Pooled SfxPlayer", code));
        }

        // ------------------------------------------------------------------
        // Tab 5: Task / UniTask Flag
        // ------------------------------------------------------------------

        private void BuildAsyncFlagContent(VisualElement parent)
        {
            Color accent = _theme.Violet;
            parent.Add(CreateHeroBanner(
                "ASYNC BACKEND",
                "Tách biệt Task và UniTask bằng Flag",
                "Dùng đồng thời cả C# Task lẫn UniTask (zero Task allocation) thông qua assembly ZeffStudio.Framework.UniTask và cờ biên dịch ZEFF_UNITASK.",
                accent,
                out _));

            // Live Control Card
            VisualElement controlCard = CreateCard(marginBottom: 14f);
            controlCard.Add(CreateCardHeading("Trạng thái cờ biên dịch hiện tại", _theme.TextPrimary));

            var statusRow = new VisualElement();
            statusRow.style.flexDirection = FlexDirection.Row;
            statusRow.style.alignItems = Align.Center;
            statusRow.style.marginBottom = 10f;

            bool uniTaskActive = AsyncBackendInfo.IsUniTaskEnabled;
            Color dotColor = uniTaskActive ? _theme.Emerald : _theme.Indigo;
            var dot = new VisualElement();
            dot.style.width = 10f;
            dot.style.height = 10f;
            dot.style.backgroundColor = dotColor;
            SetRadius(dot, 5f);
            dot.style.marginRight = 8f;
            statusRow.Add(dot);

            var summaryLabel = new Label(AsyncBackendInfo.Summary);
            summaryLabel.style.fontSize = 12.5f;
            summaryLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            summaryLabel.style.color = _theme.TextPrimary;
            statusRow.Add(summaryLabel);
            controlCard.Add(statusRow);

            var buttonRow = new VisualElement();
            buttonRow.style.flexDirection = FlexDirection.Row;
            Button toggleUniTaskBtn = CreatePrimaryButton("Toggle ZEFF_UNITASK", accent, () =>
            {
                AsyncFlagMenuItems.ToggleUniTaskFlag();
                ShowToast("Đã đảo cờ ZEFF_UNITASK trong PlayerSettings (Unity sẽ tự biên dịch lại).", accent);
            });
            toggleUniTaskBtn.style.marginRight = 8f;
            buttonRow.Add(toggleUniTaskBtn);

            Button toggleDisableBtn = CreateSecondaryButton("Toggle ZEFF_DISABLE_UNITASK", () =>
            {
                AsyncFlagMenuItems.ToggleDisableUniTaskFlag();
                ShowToast("Đã đảo cờ ZEFF_DISABLE_UNITASK trong PlayerSettings.", _theme.Amber);
            }, fullWidth: false);
            buttonRow.Add(toggleDisableBtn);
            controlCard.Add(buttonRow);
            parent.Add(controlCard);

            parent.Add(CreateTwoColumnRow(
                CreateInfoColumnCard(
                    "Chế độ Task (Mặc định)",
                    _theme.Indigo,
                    "Core assemblies hoàn toàn không tham chiếu UniTask — luôn biên dịch sạch 100% khi project không cài UniTask.",
                    "Gọi <b>LoadAssetAsync</b>, <b>PrewarmAsync</b>, <b>PlayCueAsync</b> trả về <b>Task</b> chuẩn.",
                    "Tắt nhánh UniTask chủ động bất cứ lúc nào bằng cờ <b>ZEFF_DISABLE_UNITASK</b>."),
                CreateInfoColumnCard(
                    "Chế độ UniTask (ZEFF_UNITASK)",
                    accent,
                    "Khi cài <b>com.cysharp.unitask</b> qua UPM, <b>versionDefines</b> tự bật <b>ZEFF_UNITASK</b>.",
                    "Dùng chung state machine callback với bản Task — không cấp phát <b>Task</b> trung gian.",
                    "Gọi <b>LoadAssetUniTaskAsync</b>, <b>RentUniTaskAsync</b>, <b>PlayUniTaskAsync</b>.")));

            const string code =
                "#if ZEFF_UNITASK && !ZEFF_DISABLE_UNITASK\n" +
                "using Cysharp.Threading.Tasks;\n" +
                "using ZeffStudio.Framework.UniTaskIntegration;\n\n" +
                "AssetLease<Sprite> lease =\n" +
                "    await services.Addressables.LoadAssetUniTaskAsync<Sprite>(key, ct);\n" +
                "#else\n" +
                "AssetLease<Sprite> lease =\n" +
                "    await services.Addressables.LoadAssetAsync<Sprite>(key, ct);\n" +
                "#endif";

            parent.Add(CreateCodeBlock("C#  •  Chuyển đổi linh hoạt giữa UniTask và Task", code));
        }

        private void BuildMessagingSaveContent(VisualElement parent)
        {
            Color accent = _theme.AccentForTab(4);
            parent.Add(CreateHeroBanner(
                "ĐỢT 1  •  MESSAGING & SAVE",
                "EventBus theo instance & Save nguyên tử có phiên bản",
                "Truyền sự kiện struct ít GC không dùng static event, và lưu JSON an toàn (.tmp -> replace + .bak) kèm nâng cấp schema.",
                accent,
                out _));

            parent.Add(CreateTwoColumnRow(
                CreateInfoColumnCard(
                    "EventBus (Runtime/Messaging)",
                    accent,
                    "<b>Subscribe&lt;T&gt;(handler, priority)</b> trả về <b>EventSubscription</b> (IDisposable) để đưa thẳng vào <b>LeaseBag</b>.",
                    "An toàn khi thêm/hủy listener ngay trong lúc <b>Publish</b>; cách ly ngoại lệ giữa các subscriber."),
                CreateInfoColumnCard(
                    "SaveService (Runtime/Save)",
                    accent,
                    "<b>AtomicFileSaveStorage</b> ghi <b>.tmp -> flush -> replace</b> và giữ bản dự phòng <b>.bak</b> khi mất điện.",
                    "Bọc phiên bản bằng <b>SaveEnvelope</b>; hỗ trợ <b>ISaveMigration</b> và <b>AudioSettingsSaveAdapter</b>.")));

            const string code =
                "_leases.Add(services.Events.Subscribe<DamageEvent>(e => UpdateHp(e.Amount), priority: 10));\n" +
                "services.Events.Publish(new DamageEvent(25));\n\n" +
                "services.Save.RegisterMigration(\"profile\", new ProfileV1ToV2Migration());\n" +
                "SaveLoadResult<Profile> res = await services.Save.LoadAsync<Profile>(\"profile\", 2, persistIfMigrated: true);\n" +
                "_leases.Add(AudioSettingsSaveAdapter.AttachAutoSave(services.Save, services.Audio.Volume));";

            parent.Add(CreateCodeBlock("C#  •  EventBus, SaveService & AudioSettingsSaveAdapter", code));
        }

        private void BuildSceneFlowUIContent(VisualElement parent)
        {
            Color accent = _theme.AccentForTab(5);
            parent.Add(CreateHeroBanner(
                "ĐỢT 1  •  SCENEFLOW & UI",
                "Chuyển scene an toàn & Quản lý UI theo tầng",
                "Dọn PoolRegistry trước khi unload scene, hỗ trợ cả SceneManager lẫn Addressables và khóa input trong transition UI.",
                accent,
                out _));

            parent.Add(CreateTwoColumnRow(
                CreateInfoColumnCard(
                    "SceneFlowService",
                    accent,
                    "Hỗ trợ <b>FromBuildSettings</b> và <b>FromAddressables</b> (trả về <b>SceneLease</b>).",
                    "Tự unload scene Additive nếu bị hủy giữa chừng và báo tiến độ qua <b>IProgress&lt;float&gt;</b>."),
                CreateInfoColumnCard(
                    "UIManager & UIViewBase",
                    accent,
                    "5 tầng: <b>Hud, Screen, Popup, Overlay, Loading</b> kèm <b>OnFocus / OnBlur / TryHandleBack</b>.",
                    "Hỗ trợ <b>DestroyOnClose</b> và <b>Pooled</b>; giải phóng mọi <b>InstanceLease</b> trước Addressables.")));

            const string code =
                "SceneLease level = await services.SceneFlow.LoadSceneAsync(\n" +
                "    SceneLoadRequest.FromAddressables(\"scene/gameplay\", LoadSceneMode.Single),\n" +
                "    progress: new Progress<float>(p => loadingBar.value = p), cancellationToken: ct);\n\n" +
                "UIViewHandle popup = await services.UI.ShowAsync(\n" +
                "    \"ui/confirm_popup\", UILayer.Popup, lifetime: UIViewLifetime.Pooled, cancellationToken: ct);\n" +
                "await popup.CloseAsync();";

            parent.Add(CreateCodeBlock("C#  •  SceneFlowService & UIManager", code));
        }

        private void BuildTimeStateContent(VisualElement parent)
        {
            Color accent = _theme.AccentForTab(6);
            parent.Add(CreateHeroBanner(
                "ĐỢT 2  •  TIME & STATEMACHINE",
                "Pause theo Lease, Timer & AsyncStateMachine",
                "Không bao giờ đè Time.timeScale lẫn nhau, tách timer scaled/unscaled và chống chuyển state chồng chéo.",
                accent,
                out _));

            parent.Add(CreateTwoColumnRow(
                CreateInfoColumnCard(
                    "TimeService (ZeffStudio.Framework.Timing)",
                    accent,
                    "Nhiều hệ thống giữ <b>PauseLease</b> -> chỉ resume khi TẤT CẢ đều dispose.",
                    "<b>TimeScaleOverrideLease</b> theo priority; <b>TimerService</b> hỗ trợ repeating &amp; unscaled."),
                CreateInfoColumnCard(
                    "AsyncStateMachine<TContext>",
                    accent,
                    "<b>EnterAsync / Tick / ExitAsync</b> kèm <b>ActiveStateToken</b> tự hủy khi rời state.",
                    "Chính sách <b>RejectIfTransitioning</b> hoặc <b>CancelAndReplace</b>.")));

            const string code =
                "using (services.Time.Scale.AcquirePauseLease(\"PausePopup\"))\n" +
                "using (services.Audio.Music.AcquireDuckLease(duckScale: 0.3f, fadeSeconds: 0.2f))\n" +
                "{\n" +
                "    // timeScale = 0 & BGM tự giảm xuống 0.3 trong lúc mở popup.\n" +
                "}\n" +
                "TimerHandle cd = services.Time.Timers.Schedule(2f, OnReady, useUnscaledTime: false);\n\n" +
                "var fsm = new AsyncStateMachine<GameContext>(ctx);\n" +
                "await fsm.ChangeStateAsync(new GameplayState(), StateTransitionPolicy.CancelAndReplace, ct);";

            parent.Add(CreateCodeBlock("C#  •  PauseLease, MusicDuckLease, Timer & AsyncStateMachine", code));
        }

        // ------------------------------------------------------------------
        // Sticky Footer Bar
        // ------------------------------------------------------------------

        private VisualElement BuildFooter()
        {
            var footer = new VisualElement();
            footer.style.flexDirection = FlexDirection.Row;
            footer.style.alignItems = Align.Center;
            footer.style.justifyContent = Justify.SpaceBetween;
            footer.style.flexShrink = 0f;
            footer.style.backgroundColor = _theme.FooterBg;
            footer.style.borderTopWidth = 1f;
            footer.style.borderTopColor = _theme.Border;
            SetPadding(footer, 18f, 18f, 10f, 10f);

            var leftCol = new VisualElement();
            leftCol.style.flexDirection = FlexDirection.Column;

            // Use Toggle.text (not constructor label) so checkbox sits cleanly on the left with no inspector column gap.
            var startupToggle = new Toggle
            {
                text = "Không tự mở lại khi mở project này",
                value = DontShowAgain
            };
            startupToggle.style.color = _theme.TextPrimary;
            startupToggle.style.fontSize = 12f;
            SetMargin(startupToggle, 0f, 0f, 0f, 2f);
            startupToggle.RegisterValueChangedCallback(evt => DontShowAgain = evt.newValue);
            leftCol.Add(startupToggle);

            var hintLabel = new Label($"Mở lại bất cứ lúc nào: {MenuPath}");
            hintLabel.style.fontSize = 10.5f;
            hintLabel.style.color = _theme.TextMuted;
            leftCol.Add(hintLabel);
            footer.Add(leftCol);

            var rightGroup = new VisualElement();
            rightGroup.style.flexDirection = FlexDirection.Row;
            rightGroup.style.alignItems = Align.Center;

            Button dontShowBtn = CreateSecondaryButton("Không hiện lại nữa", () =>
            {
                DontShowAgain = true;
                Close();
            }, fullWidth: false);
            dontShowBtn.style.marginRight = 8f;
            rightGroup.Add(dontShowBtn);

            Button closeBtn = CreatePrimaryButton("Đóng", _theme.Indigo, Close);
            rightGroup.Add(closeBtn);

            footer.Add(rightGroup);
            return footer;
        }

        // ------------------------------------------------------------------
        // Reusable UI Building Blocks
        // ------------------------------------------------------------------

        private VisualElement CreateHeroBanner(
            string category,
            string title,
            string subtitle,
            Color accent,
            out VisualElement ctaRow)
        {
            var banner = new VisualElement();
            banner.style.backgroundColor = WithAlpha(accent, _theme.IsDark ? 0.11f : 0.08f);
            SetBorder(banner, 1f, WithAlpha(accent, _theme.IsDark ? 0.34f : 0.25f));
            SetRadius(banner, 12f);
            SetPadding(banner, 20f, 20f, 18f, 18f);
            banner.style.marginBottom = 14f;

            var pillRow = new VisualElement();
            pillRow.style.flexDirection = FlexDirection.Row;

            var pill = new Label(category);
            pill.style.fontSize = 9.5f;
            pill.style.unityFontStyleAndWeight = FontStyle.Bold;
            pill.style.color = accent;
            pill.style.backgroundColor = WithAlpha(accent, _theme.IsDark ? 0.20f : 0.14f);
            SetPadding(pill, 8f, 8f, 3f, 3f);
            SetRadius(pill, 5f);
            pillRow.Add(pill);
            banner.Add(pillRow);

            var titleLabel = new Label(title);
            titleLabel.style.fontSize = 19f;
            titleLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            titleLabel.style.color = _theme.TextPrimary;
            titleLabel.style.whiteSpace = WhiteSpace.Normal;
            titleLabel.style.marginTop = 8f;
            banner.Add(titleLabel);

            var subLabel = new Label(subtitle);
            subLabel.style.fontSize = 12f;
            subLabel.style.color = _theme.TextSecondary;
            subLabel.style.whiteSpace = WhiteSpace.Normal;
            subLabel.style.marginTop = 5f;
            banner.Add(subLabel);

            ctaRow = new VisualElement();
            ctaRow.style.flexDirection = FlexDirection.Row;
            ctaRow.style.flexWrap = Wrap.Wrap;
            ctaRow.style.marginTop = 12f;
            banner.Add(ctaRow);

            return banner;
        }

        private VisualElement CreateCard(float marginBottom = 10f)
        {
            var card = new VisualElement();
            card.style.backgroundColor = _theme.CardBg;
            SetBorder(card, 1f, _theme.Border);
            SetRadius(card, 10f);
            SetPadding(card, 16f, 16f, 14f, 14f);
            card.style.marginBottom = marginBottom;
            return card;
        }

        private static Label CreateCardHeading(string text, Color color)
        {
            var label = new Label(text);
            label.style.fontSize = 13f;
            label.style.unityFontStyleAndWeight = FontStyle.Bold;
            label.style.color = color;
            label.style.whiteSpace = WhiteSpace.Normal;
            label.style.marginBottom = 8f;
            return label;
        }

        private VisualElement CreateFlowStrip(string caption, float captionWidth, Color accent, params string[] steps)
        {
            var strip = new VisualElement();
            strip.style.flexDirection = FlexDirection.Row;
            strip.style.alignItems = Align.Center;
            strip.style.flexWrap = Wrap.Wrap;

            var captionLabel = new Label(caption);
            if (captionWidth > 0f)
            {
                captionLabel.style.width = captionWidth;
            }
            captionLabel.style.fontSize = 11.5f;
            captionLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            captionLabel.style.color = _theme.TextMuted;
            captionLabel.style.marginRight = 8f;
            strip.Add(captionLabel);

            for (int i = 0; i < steps.Length; i++)
            {
                var chip = new Label(steps[i]);
                chip.style.fontSize = 11.5f;
                chip.style.unityFontStyleAndWeight = FontStyle.Bold;
                chip.style.color = accent;
                chip.style.backgroundColor = WithAlpha(accent, _theme.IsDark ? 0.15f : 0.10f);
                SetBorder(chip, 1f, WithAlpha(accent, 0.30f));
                SetRadius(chip, 6f);
                SetPadding(chip, 9f, 9f, 4f, 4f);
                SetMargin(chip, 0f, 0f, 2f, 2f);
                strip.Add(chip);

                if (i < steps.Length - 1)
                {
                    var arrow = new Label("→");
                    arrow.style.fontSize = 13f;
                    arrow.style.unityFontStyleAndWeight = FontStyle.Bold;
                    arrow.style.color = _theme.TextMuted;
                    SetMargin(arrow, 6f, 6f, 0f, 0f);
                    strip.Add(arrow);
                }
            }

            return strip;
        }

        private VisualElement CreateStepCard(string stepNumber, string title, Color accent, params string[] bullets)
        {
            VisualElement card = CreateCard(marginBottom: 10f);

            var header = new VisualElement();
            header.style.flexDirection = FlexDirection.Row;
            header.style.alignItems = Align.Center;
            header.style.marginBottom = 8f;

            var badge = new VisualElement();
            badge.style.width = 26f;
            badge.style.height = 26f;
            badge.style.flexShrink = 0f;
            badge.style.alignItems = Align.Center;
            badge.style.justifyContent = Justify.Center;
            badge.style.backgroundColor = WithAlpha(accent, _theme.IsDark ? 0.18f : 0.13f);
            SetBorder(badge, 1f, WithAlpha(accent, 0.35f));
            SetRadius(badge, 7f);
            badge.style.marginRight = 10f;

            var badgeNum = new Label(stepNumber);
            badgeNum.style.fontSize = 11f;
            badgeNum.style.unityFontStyleAndWeight = FontStyle.Bold;
            badgeNum.style.color = accent;
            badgeNum.style.unityTextAlign = TextAnchor.MiddleCenter;
            badge.Add(badgeNum);
            header.Add(badge);

            var titleLabel = new Label(title);
            titleLabel.style.fontSize = 13.5f;
            titleLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            titleLabel.style.color = _theme.TextPrimary;
            titleLabel.style.whiteSpace = WhiteSpace.Normal;
            titleLabel.style.flexShrink = 1f;
            header.Add(titleLabel);
            card.Add(header);

            for (int i = 0; i < bullets.Length; i++)
            {
                card.Add(CreateBulletRow(bullets[i], accent));
            }

            return card;
        }

        private static VisualElement CreateTwoColumnRow(VisualElement leftCard, VisualElement rightCard)
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.marginBottom = 14f;
            leftCard.style.marginRight = 10f;
            rightCard.style.marginRight = 0f;
            row.Add(leftCard);
            row.Add(rightCard);
            return row;
        }

        private VisualElement CreateInfoColumnCard(string title, Color accent, params string[] bullets)
        {
            VisualElement card = CreateCard(marginBottom: 0f);
            card.style.flexBasis = 0f;
            card.style.flexGrow = 1f;
            card.style.borderTopWidth = 3f;
            card.style.borderTopColor = accent;

            card.Add(CreateCardHeading(title, _theme.TextPrimary));
            for (int i = 0; i < bullets.Length; i++)
            {
                card.Add(CreateBulletRow(bullets[i], accent));
            }

            return card;
        }

        private VisualElement CreateBulletRow(string richText, Color bulletColor)
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.FlexStart;
            row.style.marginBottom = 4f;

            var dot = new Label("•");
            dot.style.fontSize = 13f;
            dot.style.unityFontStyleAndWeight = FontStyle.Bold;
            dot.style.color = bulletColor;
            dot.style.marginRight = 7f;
            row.Add(dot);

            var text = new Label(richText);
            text.enableRichText = true;
            text.style.fontSize = 12f;
            text.style.color = _theme.TextSecondary;
            text.style.whiteSpace = WhiteSpace.Normal;
            text.style.flexShrink = 1f;
            row.Add(text);

            return row;
        }

        private VisualElement CreateCallout(string heading, string body, Color accent)
        {
            var callout = new VisualElement();
            callout.style.backgroundColor = WithAlpha(accent, _theme.IsDark ? 0.12f : 0.08f);
            SetBorder(callout, 1f, WithAlpha(accent, 0.28f));
            callout.style.borderLeftWidth = 4f;
            callout.style.borderLeftColor = accent;
            SetRadius(callout, 8f);
            SetPadding(callout, 14f, 14f, 11f, 11f);
            callout.style.marginBottom = 14f;

            var headLabel = new Label(heading);
            headLabel.style.fontSize = 10.5f;
            headLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            headLabel.style.color = accent;
            headLabel.style.marginBottom = 3f;
            callout.Add(headLabel);

            var bodyLabel = new Label(body);
            bodyLabel.style.fontSize = 12f;
            bodyLabel.style.color = _theme.TextPrimary;
            bodyLabel.style.whiteSpace = WhiteSpace.Normal;
            callout.Add(bodyLabel);

            return callout;
        }

        private VisualElement CreateCodeBlock(string title, string rawCode)
        {
            var container = new VisualElement();
            container.style.backgroundColor = _theme.CodeBg;
            SetBorder(container, 1f, _theme.CodeBorder);
            SetRadius(container, 10f);
            container.style.overflow = Overflow.Hidden;
            container.style.marginTop = 2f;
            container.style.marginBottom = 6f;

            var header = new VisualElement();
            header.style.flexDirection = FlexDirection.Row;
            header.style.alignItems = Align.Center;
            header.style.justifyContent = Justify.SpaceBetween;
            header.style.backgroundColor = _theme.CodeHeaderBg;
            header.style.borderBottomWidth = 1f;
            header.style.borderBottomColor = _theme.CodeBorder;
            SetPadding(header, 12f, 10f, 8f, 8f);

            var leftGroup = new VisualElement();
            leftGroup.style.flexDirection = FlexDirection.Row;
            leftGroup.style.alignItems = Align.Center;

            leftGroup.Add(CreateTrafficDot(Rgb(239, 68, 68, 0.80f)));
            leftGroup.Add(CreateTrafficDot(Rgb(245, 158, 11, 0.80f)));
            leftGroup.Add(CreateTrafficDot(Rgb(34, 197, 94, 0.80f)));

            var titleLabel = new Label(title);
            titleLabel.style.fontSize = 11f;
            titleLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            titleLabel.style.color = Rgb(148, 163, 184);
            titleLabel.style.marginLeft = 4f;
            leftGroup.Add(titleLabel);
            header.Add(leftGroup);

            Button copyBtn = null;
            IVisualElementScheduledItem resetCopySchedule = null;
            copyBtn = new Button(() =>
            {
                EditorGUIUtility.systemCopyBuffer = rawCode;
                if (copyBtn != null)
                {
                    copyBtn.text = "✓ Đã copy";
                    copyBtn.style.color = _theme.Emerald;
                    resetCopySchedule?.Pause();
                    resetCopySchedule = copyBtn.schedule.Execute(() =>
                    {
                        if (copyBtn != null)
                        {
                            copyBtn.text = "Copy";
                            copyBtn.style.color = Rgb(226, 232, 240);
                        }
                    }).StartingIn(1600);
                }
            });
            copyBtn.text = "Copy";
            copyBtn.style.backgroundImage = StyleKeyword.None;
            copyBtn.style.backgroundColor = Rgb(41, 50, 69);
            copyBtn.style.color = Rgb(226, 232, 240);
            copyBtn.style.fontSize = 11f;
            copyBtn.style.unityFontStyleAndWeight = FontStyle.Bold;
            SetBorder(copyBtn, 1f, Rgb(59, 71, 96));
            SetRadius(copyBtn, 5f);
            SetPadding(copyBtn, 10f, 10f, 3f, 3f);
            copyBtn.RegisterCallback<MouseEnterEvent>(_ => copyBtn.style.backgroundColor = Rgb(52, 64, 88));
            copyBtn.RegisterCallback<MouseLeaveEvent>(_ => copyBtn.style.backgroundColor = Rgb(41, 50, 69));
            header.Add(copyBtn);

            container.Add(header);

            var codeBody = new VisualElement();
            SetPadding(codeBody, 14f, 14f, 12f, 12f);

            var codeLabel = new Label(HighlightCSharp(rawCode));
            codeLabel.enableRichText = true;
            codeLabel.style.fontSize = 11.5f;
            codeLabel.style.color = Rgb(226, 232, 240);
            codeLabel.style.whiteSpace = WhiteSpace.Normal;
            codeBody.Add(codeLabel);

            container.Add(codeBody);
            return container;
        }

        private static VisualElement CreateTrafficDot(Color color)
        {
            var dot = new VisualElement();
            dot.style.width = 8f;
            dot.style.height = 8f;
            dot.style.backgroundColor = color;
            SetRadius(dot, 4f);
            dot.style.marginRight = 5f;
            return dot;
        }

        private Button CreatePrimaryButton(string label, Color fillColor, Action onClick)
        {
            Color hoverColor = Color.Lerp(fillColor, Color.white, 0.14f);
            var btn = new Button(onClick);
            btn.text = label;
            btn.style.backgroundImage = StyleKeyword.None;
            btn.style.backgroundColor = fillColor;
            btn.style.color = Color.white;
            btn.style.fontSize = 12f;
            btn.style.unityFontStyleAndWeight = FontStyle.Bold;
            btn.style.height = 29f;
            SetBorder(btn, 1f, WithAlpha(Color.white, 0.14f));
            SetRadius(btn, 7f);
            SetPadding(btn, 14f, 14f, 0f, 0f);
            SetMargin(btn, 0f, 0f, 0f, 0f);
            btn.RegisterCallback<MouseEnterEvent>(_ => btn.style.backgroundColor = hoverColor);
            btn.RegisterCallback<MouseLeaveEvent>(_ => btn.style.backgroundColor = fillColor);
            return btn;
        }

        private Button CreateSecondaryButton(string label, Action onClick, bool fullWidth = true)
        {
            var btn = new Button(onClick);
            btn.text = label;
            btn.style.backgroundImage = StyleKeyword.None;
            btn.style.backgroundColor = _theme.SubtleBg;
            btn.style.color = _theme.TextPrimary;
            btn.style.fontSize = 11.5f;
            btn.style.unityFontStyleAndWeight = FontStyle.Bold;
            btn.style.height = 29f;
            if (!fullWidth)
            {
                SetPadding(btn, 13f, 13f, 0f, 0f);
            }

            SetBorder(btn, 1f, _theme.BorderStrong);
            SetRadius(btn, 7f);
            SetMargin(btn, 0f, 0f, 0f, 0f);
            btn.RegisterCallback<MouseEnterEvent>(_ => btn.style.backgroundColor = _theme.CardHoverBg);
            btn.RegisterCallback<MouseLeaveEvent>(_ => btn.style.backgroundColor = _theme.SubtleBg);
            return btn;
        }

        // ------------------------------------------------------------------
        // Single-Pass C# RichText Highlighter (No nested tags)
        // ------------------------------------------------------------------

        private static string HighlightCSharp(string source)
        {
            if (string.IsNullOrEmpty(source))
            {
                return string.Empty;
            }

            const string commentColor = "#6A738C";
            const string directiveColor = "#F472B6";
            const string stringColor = "#86EFAC";
            const string numberColor = "#FBBF24";
            const string keywordColor = "#C084FC";
            const string typeColor = "#38BDF8";
            const string methodColor = "#93C5FD";

            var sb = new StringBuilder(source.Length * 2);
            int i = 0;
            int len = source.Length;

            while (i < len)
            {
                char ch = source[i];

                // Line comment //
                if (ch == '/' && i + 1 < len && source[i + 1] == '/')
                {
                    int start = i;
                    while (i < len && source[i] != '\n')
                    {
                        i++;
                    }

                    AppendColored(sb, commentColor, source, start, i - start);
                    continue;
                }

                // String literal "..."
                if (ch == '"')
                {
                    int start = i++;
                    while (i < len)
                    {
                        if (source[i] == '\\' && i + 1 < len)
                        {
                            i += 2;
                            continue;
                        }

                        if (source[i] == '"')
                        {
                            i++;
                            break;
                        }

                        i++;
                    }

                    AppendColored(sb, stringColor, source, start, i - start);
                    continue;
                }

                // Preprocessor directive (#if, #else, #endif, ...)
                if (ch == '#')
                {
                    int start = i++;
                    while (i < len && char.IsLetter(source[i]))
                    {
                        i++;
                    }

                    AppendColored(sb, directiveColor, source, start, i - start);
                    continue;
                }

                // Numeric literal
                if (char.IsDigit(ch))
                {
                    int start = i++;
                    while (i < len && (char.IsDigit(source[i]) || source[i] == '.' || source[i] == 'f'))
                    {
                        i++;
                    }

                    AppendColored(sb, numberColor, source, start, i - start);
                    continue;
                }

                // Identifier or keyword
                if (char.IsLetter(ch) || ch == '_')
                {
                    int start = i++;
                    while (i < len && (char.IsLetterOrDigit(source[i]) || source[i] == '_'))
                    {
                        i++;
                    }

                    string ident = source.Substring(start, i - start);
                    if (CSharpKeywords.Contains(ident))
                    {
                        AppendColored(sb, keywordColor, ident);
                    }
                    else if (FrameworkTypeNames.Contains(ident))
                    {
                        AppendColored(sb, typeColor, ident);
                    }
                    else if (i < len && (source[i] == '(' || source[i] == '<'))
                    {
                        AppendColored(sb, methodColor, ident);
                    }
                    else
                    {
                        sb.Append(ident);
                    }

                    continue;
                }

                sb.Append(ch);
                i++;
            }

            return sb.ToString();
        }

        private static void AppendColored(StringBuilder sb, string hex, string text)
        {
            sb.Append("<color=").Append(hex).Append('>').Append(text).Append("</color>");
        }

        private static void AppendColored(StringBuilder sb, string hex, string source, int start, int length)
        {
            sb.Append("<color=").Append(hex).Append('>').Append(source, start, length).Append("</color>");
        }

        // ------------------------------------------------------------------
        // Actions & Helpers
        // ------------------------------------------------------------------

        private void CreateBootstrapInActiveScene()
        {
#if UNITY_2023_1_OR_NEWER
            FrameworkBootstrap existing = UnityEngine.Object.FindFirstObjectByType<FrameworkBootstrap>();
#else
            FrameworkBootstrap existing = UnityEngine.Object.FindObjectOfType<FrameworkBootstrap>();
#endif
            if (existing != null)
            {
                Selection.activeGameObject = existing.gameObject;
                EditorGUIUtility.PingObject(existing.gameObject);
                ShowToast($"Đã tìm thấy FrameworkBootstrap có sẵn ('{existing.gameObject.name}').", _theme.Sky);
                return;
            }

            var go = new GameObject("FrameworkBootstrap");
            Undo.RegisterCreatedObjectUndo(go, "Create FrameworkBootstrap");
            go.AddComponent<FrameworkBootstrap>();
            Selection.activeGameObject = go;
            EditorGUIUtility.PingObject(go);
            ShowToast("Đã tạo mới GameObject 'FrameworkBootstrap' trong scene hiện tại.", _theme.Emerald);
        }

        private void OpenHandoffDocument()
        {
            const string packageRelativePath = "Packages/com.zeffstudio.framework/docs/FRAMEWORK_HANDOFF.md";
            string fullPath = Path.GetFullPath(packageRelativePath);
            if (!File.Exists(fullPath))
            {
                string assetsFallback = Path.GetFullPath(
                    Path.Combine(Application.dataPath ?? string.Empty, "docs/FRAMEWORK_HANDOFF.md"));
                if (File.Exists(assetsFallback))
                {
                    fullPath = assetsFallback;
                }
            }

            if (File.Exists(fullPath))
            {
                EditorUtility.OpenWithDefaultApp(fullPath);
                ShowToast("Đã mở tài liệu bàn giao docs/FRAMEWORK_HANDOFF.md.", _theme.Sky);
            }
            else
            {
                ShowToast($"Không tìm thấy file handoff tại '{packageRelativePath}'.", _theme.Amber);
                Debug.LogWarning($"[Zeff.Editor] Không tìm thấy file handoff tại '{packageRelativePath}'.");
            }
        }

        private static Color Rgb(int r, int g, int b, float a = 1f)
        {
            return new Color(r / 255f, g / 255f, b / 255f, a);
        }

        private static Color WithAlpha(Color color, float alpha)
        {
            return new Color(color.r, color.g, color.b, alpha);
        }

        private static void SetPadding(VisualElement el, float left, float right, float top, float bottom)
        {
            el.style.paddingLeft = left;
            el.style.paddingRight = right;
            el.style.paddingTop = top;
            el.style.paddingBottom = bottom;
        }

        private static void SetMargin(VisualElement el, float left, float right, float top, float bottom)
        {
            el.style.marginLeft = left;
            el.style.marginRight = right;
            el.style.marginTop = top;
            el.style.marginBottom = bottom;
        }

        private static void SetBorder(VisualElement el, float width, Color color)
        {
            el.style.borderLeftWidth = width;
            el.style.borderRightWidth = width;
            el.style.borderTopWidth = width;
            el.style.borderBottomWidth = width;
            el.style.borderLeftColor = color;
            el.style.borderRightColor = color;
            el.style.borderTopColor = color;
            el.style.borderBottomColor = color;
        }

        private static void SetRadius(VisualElement el, float radius)
        {
            el.style.borderTopLeftRadius = radius;
            el.style.borderTopRightRadius = radius;
            el.style.borderBottomLeftRadius = radius;
            el.style.borderBottomRightRadius = radius;
        }

        private static string ComputeStableHashHex(string input)
        {
            unchecked
            {
                uint hash = 2166136261u;
                for (int i = 0; i < input.Length; i++)
                {
                    hash ^= input[i];
                    hash *= 16777619u;
                }

                return hash.ToString("X8");
            }
        }

        // ------------------------------------------------------------------
        // Theme & Nav State Structures
        // ------------------------------------------------------------------

        private sealed class NavButtonView
        {
            public readonly Button Button;
            public readonly VisualElement NumberBadge;
            public readonly Label NumberLabel;
            public readonly Label TitleLabel;
            public readonly Color Accent;
            public bool IsActive;
            public bool IsHovered;

            public NavButtonView(
                Button button,
                VisualElement numberBadge,
                Label numberLabel,
                Label titleLabel,
                Color accent)
            {
                Button = button;
                NumberBadge = numberBadge;
                NumberLabel = numberLabel;
                TitleLabel = titleLabel;
                Accent = accent;
            }
        }

        private readonly struct ThemePalette
        {
            public readonly bool IsDark;
            public readonly Color CanvasBg;
            public readonly Color SidebarBg;
            public readonly Color CardBg;
            public readonly Color CardHoverBg;
            public readonly Color SubtleBg;
            public readonly Color FooterBg;
            public readonly Color Border;
            public readonly Color BorderStrong;
            public readonly Color TextPrimary;
            public readonly Color TextSecondary;
            public readonly Color TextMuted;
            public readonly Color CodeBg;
            public readonly Color CodeHeaderBg;
            public readonly Color CodeBorder;
            public readonly Color Indigo;
            public readonly Color Sky;
            public readonly Color Emerald;
            public readonly Color Amber;
            public readonly Color Violet;

            private ThemePalette(
                bool isDark,
                Color canvasBg,
                Color sidebarBg,
                Color cardBg,
                Color cardHoverBg,
                Color subtleBg,
                Color footerBg,
                Color border,
                Color borderStrong,
                Color textPrimary,
                Color textSecondary,
                Color textMuted,
                Color codeBg,
                Color codeHeaderBg,
                Color codeBorder,
                Color indigo,
                Color sky,
                Color emerald,
                Color amber,
                Color violet)
            {
                IsDark = isDark;
                CanvasBg = canvasBg;
                SidebarBg = sidebarBg;
                CardBg = cardBg;
                CardHoverBg = cardHoverBg;
                SubtleBg = subtleBg;
                FooterBg = footerBg;
                Border = border;
                BorderStrong = borderStrong;
                TextPrimary = textPrimary;
                TextSecondary = textSecondary;
                TextMuted = textMuted;
                CodeBg = codeBg;
                CodeHeaderBg = codeHeaderBg;
                CodeBorder = codeBorder;
                Indigo = indigo;
                Sky = sky;
                Emerald = emerald;
                Amber = amber;
                Violet = violet;
            }

            public static ThemePalette Current()
            {
                if (EditorGUIUtility.isProSkin)
                {
                    return new ThemePalette(
                        isDark: true,
                        canvasBg: Rgb(22, 24, 30),
                        sidebarBg: Rgb(28, 31, 39),
                        cardBg: Rgb(34, 38, 48),
                        cardHoverBg: Rgb(42, 47, 60),
                        subtleBg: Rgb(41, 46, 59),
                        footerBg: Rgb(26, 29, 36),
                        border: Rgb(50, 56, 71),
                        borderStrong: Rgb(68, 76, 96),
                        textPrimary: Rgb(241, 245, 249),
                        textSecondary: Rgb(196, 204, 217),
                        textMuted: Rgb(139, 149, 168),
                        codeBg: Rgb(17, 20, 27),
                        codeHeaderBg: Rgb(24, 29, 39),
                        codeBorder: Rgb(43, 49, 64),
                        indigo: Rgb(99, 102, 241),
                        sky: Rgb(56, 189, 248),
                        emerald: Rgb(52, 211, 153),
                        amber: Rgb(245, 158, 11),
                        violet: Rgb(167, 139, 250));
                }

                return new ThemePalette(
                    isDark: false,
                    canvasBg: Rgb(246, 248, 251),
                    sidebarBg: Rgb(237, 241, 247),
                    cardBg: Rgb(255, 255, 255),
                    cardHoverBg: Rgb(241, 245, 252),
                    subtleBg: Rgb(232, 238, 247),
                    footerBg: Rgb(238, 242, 247),
                    border: Rgb(216, 223, 234),
                    borderStrong: Rgb(190, 201, 218),
                    textPrimary: Rgb(17, 24, 39),
                    textSecondary: Rgb(55, 65, 81),
                    textMuted: Rgb(100, 116, 139),
                    codeBg: Rgb(24, 29, 41),
                    codeHeaderBg: Rgb(33, 40, 56),
                    codeBorder: Rgb(50, 59, 79),
                    indigo: Rgb(79, 70, 229),
                    sky: Rgb(2, 132, 199),
                    emerald: Rgb(5, 150, 105),
                    amber: Rgb(217, 119, 6),
                    violet: Rgb(124, 58, 237));
            }

            public Color AccentForTab(int index)
            {
                switch (index)
                {
                    case 0: return Indigo;
                    case 1: return Sky;
                    case 2: return Emerald;
                    case 3: return Amber;
                    case 4: return Rgb(236, 72, 153);
                    case 5: return Rgb(20, 184, 166);
                    case 6: return Rgb(249, 115, 22);
                    case 7: return Violet;
                    default: return Indigo;
                }
            }

            public string Hex(Color color)
            {
                return "#" + ColorUtility.ToHtmlStringRGB(color);
            }
        }
    }
}
#endif
