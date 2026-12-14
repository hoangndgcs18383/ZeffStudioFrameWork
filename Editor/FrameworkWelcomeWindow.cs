#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using ZeffStudio.Framework.Bootstrap;
using ZeffStudio.Framework.Common;

namespace ZeffStudio.Framework.Editor
{
    /// <summary>
    /// Interactive UI Toolkit onboarding guide featuring 10 switchable layout &amp; visual styles
    /// (persisted via <see cref="EditorPrefs"/>), auto-open once per session, and "Không hiện lại nữa".
    /// Open via: Window -> Zeff Studio -> Getting Started Guide.
    /// </summary>
    [InitializeOnLoad]
    public sealed class FrameworkWelcomeWindow : EditorWindow
    {
        private const string MenuPath = "Window/Zeff Studio/Getting Started Guide";
        private const string ResetMenuPath = "Tools/Zeff Studio/Reset Welcome Guide (Show on Startup)";
        private const string SessionShownKey = "ZeffStudio.Framework.WelcomeWindow.ShownThisSession";
        private const string DontShowPrefPrefix = "ZeffStudio.Framework.WelcomeWindow.DontShowAgain.";
        private const string StylePrefKey = "ZeffStudio.Framework.WelcomeWindow.SelectedStyle";

        [SerializeField] private int _selectedTopic;
        [SerializeField] private int _wizardStep;
        [SerializeField] private int _bentoDetailTopic = -1;
        [SerializeField] private int _codeMode; // 0 = Task, 1 = UniTask
        [SerializeField] private string _cheatSearch = string.Empty;
        [SerializeField] private bool _pickerExpanded;

        private bool[] _accordionOpen;
        private readonly bool[] _wizardDone = new bool[4];

        private WelcomeStyleId _styleId;
        private WelcomePalette _pal;
        private VisualElement _toastBanner;
        private Label _toastLabel;
        private IVisualElementScheduledItem _toastHideSchedule;
        private Texture2D _blueprintTex;
        private Color _blueprintTexBg;
        private Color _blueprintTexDot;

        static FrameworkWelcomeWindow()
        {
            EditorApplication.delayCall += TryAutoOpenOnProjectLoad;
        }

        private static string ProjectDontShowPrefKey
        {
            get
            {
                string projectPath = Application.dataPath ?? "default";
                return DontShowPrefPrefix + ComputeStableHashHex(projectPath);
            }
        }

        public static bool DontShowAgain
        {
            get => EditorPrefs.GetBool(ProjectDontShowPrefKey, false);
            set => EditorPrefs.SetBool(ProjectDontShowPrefKey, value);
        }

        public static WelcomeStyleId SelectedStyle
        {
            get
            {
                int raw = EditorPrefs.GetInt(StylePrefKey, (int)WelcomeStyleId.NotionCalmDocs);
                return (WelcomeStyleId)Mathf.Clamp(raw, 0, WelcomeStyleCatalog.Styles.Length - 1);
            }
            set => EditorPrefs.SetInt(StylePrefKey, Mathf.Clamp((int)value, 0, WelcomeStyleCatalog.Styles.Length - 1));
        }

        private static void TryAutoOpenOnProjectLoad()
        {
            if (Application.isBatchMode || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return;
            }

            if (DontShowAgain || SessionState.GetBool(SessionShownKey, false))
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
            window.minSize = new Vector2(820f, 540f);
            Rect current = window.position;
            if (current.width < 820f || current.height < 540f)
            {
                window.position = new Rect(
                    current.x,
                    current.y,
                    Mathf.Max(current.width, 940f),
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
            _styleId = SelectedStyle;
            RebuildUI();
        }

        private void OnDisable()
        {
            ReleaseBlueprintTexture();
        }

        private void OnDestroy()
        {
            ReleaseBlueprintTexture();
        }

        private void ReleaseBlueprintTexture()
        {
            if (_blueprintTex != null)
            {
                UnityEngine.Object.DestroyImmediate(_blueprintTex);
                _blueprintTex = null;
            }
        }

        private void SetStyle(WelcomeStyleId styleId, bool closePicker = false)
        {
            _styleId = styleId;
            SelectedStyle = styleId;
            if (closePicker)
            {
                _pickerExpanded = false;
            }

            RebuildUI();
            WelcomeStyleMeta meta = WelcomeStyleCatalog.Styles[(int)styleId];
            ShowToast($"Đã chuyển sang Style {meta.Code}: {meta.Name}", _pal.Accent);
        }

        private void CycleStyle(int delta)
        {
            int count = WelcomeStyleCatalog.Styles.Length;
            int next = (((int)_styleId + delta) % count + count) % count;
            SetStyle((WelcomeStyleId)next, closePicker: false);
        }

        private void RebuildUI()
        {
            _pal = WelcomeStyleCatalog.GetPalette(_styleId, EditorGUIUtility.isProSkin);

            VisualElement root = rootVisualElement;
            root.Clear();
            root.style.flexDirection = FlexDirection.Column;
            root.style.flexGrow = 1f;
            root.style.backgroundColor = _pal.CanvasBg;

            // Persistent Top Style Switcher Bar + optional 10-style grid drawer
            root.Add(BuildStyleSwitcherBar());
            if (_pickerExpanded)
            {
                root.Add(BuildStylePickerDrawer());
            }

            // Inline Toast Banner
            root.Add(BuildToastBanner());

            // Body Area (renders 1 of the 10 distinct layout engines)
            var bodyHost = new VisualElement();
            bodyHost.style.flexGrow = 1f;
            bodyHost.style.flexDirection = FlexDirection.Column;
            bodyHost.style.overflow = Overflow.Hidden;

            switch (_styleId)
            {
                case WelcomeStyleId.UnityNativePro:
                    BuildStyle01_UnityNativePro(bodyHost);
                    break;
                case WelcomeStyleId.NotionCalmDocs:
                    BuildStyle02_NotionCalmDocs(bodyHost);
                    break;
                case WelcomeStyleId.StepByStepWizard:
                    BuildStyle03_StepByStepWizard(bodyHost);
                    break;
                case WelcomeStyleId.BentoDashboard:
                    BuildStyle04_BentoDashboard(bodyHost);
                    break;
                case WelcomeStyleId.WarmEditorialPaper:
                    BuildStyle05_WarmEditorialPaper(bodyHost);
                    break;
                case WelcomeStyleId.LinearPrecision:
                    BuildStyle06_LinearPrecision(bodyHost);
                    break;
                case WelcomeStyleId.CheatSheetAccordions:
                    BuildStyle07_CheatSheetAccordions(bodyHost);
                    break;
                case WelcomeStyleId.StripeSplitDocsCode:
                    BuildStyle08_StripeSplitDocsCode(bodyHost);
                    break;
                case WelcomeStyleId.BlueprintArchitecture:
                    BuildStyle09_BlueprintArchitecture(bodyHost);
                    break;
                default:
                    BuildStyle10_MinimalMonoDev(bodyHost);
                    break;
            }

            root.Add(bodyHost);
            root.Add(BuildFooter());
        }

        // ------------------------------------------------------------------
        // Shared Persistent Top Bar (Style Switcher) & Toast & Footer
        // ------------------------------------------------------------------

        private VisualElement BuildStyleSwitcherBar()
        {
            WelcomeStyleMeta meta = WelcomeStyleCatalog.Styles[(int)_styleId];

            var bar = new VisualElement();
            bar.style.flexDirection = FlexDirection.Row;
            bar.style.alignItems = Align.Center;
            bar.style.justifyContent = Justify.SpaceBetween;
            bar.style.flexShrink = 0f;
            bar.style.backgroundColor = _pal.SurfaceBg;
            bar.style.borderBottomWidth = 1f;
            bar.style.borderBottomColor = _pal.Line;
            SetPadding(bar, 12f, 12f, 7f, 7f);

            // Left: Style switcher controls
            var left = new VisualElement();
            left.style.flexDirection = FlexDirection.Row;
            left.style.alignItems = Align.Center;

            Button prevBtn = CreateCompactButton("◄", () => CycleStyle(-1));
            prevBtn.tooltip = "Style trước";
            prevBtn.style.marginRight = 4f;
            left.Add(prevBtn);

            Button pickerBtn = CreateCompactButton(
                $"Style {meta.Code}/10: {meta.Name}  {(_pickerExpanded ? "▴" : "▾")}",
                () => { _pickerExpanded = !_pickerExpanded; RebuildUI(); },
                accentFill: _pickerExpanded);
            pickerBtn.tooltip = "Mở bảng chọn nhanh 10 style giao diện";
            pickerBtn.style.marginRight = 4f;
            left.Add(pickerBtn);

            Button nextBtn = CreateCompactButton("►", () => CycleStyle(1));
            nextBtn.tooltip = "Style sau";
            left.Add(nextBtn);

            bar.Add(left);

            // Right: Tools & Async status
            var right = new VisualElement();
            right.style.flexDirection = FlexDirection.Row;
            right.style.alignItems = Align.Center;

            var flagPill = new Label(AsyncBackendInfo.IsUniTaskEnabled ? "UniTask" : "Task Only");
            flagPill.style.fontSize = 10f;
            flagPill.style.unityFontStyleAndWeight = FontStyle.Bold;
            flagPill.style.color = AsyncBackendInfo.IsUniTaskEnabled ? _pal.Positive : _pal.SubText;
            flagPill.style.backgroundColor = WelcomeStyleCatalog.WithAlpha(
                AsyncBackendInfo.IsUniTaskEnabled ? _pal.Positive : _pal.Line,
                _pal.IsDark ? 0.18f : 0.25f);
            SetPadding(flagPill, 7f, 7f, 3f, 3f);
            SetRadius(flagPill, 4f);
            flagPill.style.marginRight = 6f;
            flagPill.tooltip = AsyncBackendInfo.Summary;
            right.Add(flagPill);

            Button dbgBtn = CreateCompactButton("Debugger", () =>
            {
                FrameworkDebuggerWindow.Open();
                ShowToast("Đã mở Framework Debugger.", _pal.Accent);
            });
            dbgBtn.style.marginRight = 4f;
            right.Add(dbgBtn);

            Button valBtn = CreateCompactButton("Validator", () =>
            {
                FrameworkValidatorWindow.Open();
                ShowToast("Đã mở Framework Validator.", _pal.Accent);
            });
            valBtn.style.marginRight = 4f;
            right.Add(valBtn);

            Button docBtn = CreateCompactButton("Handoff", OpenHandoffDocument);
            right.Add(docBtn);

            bar.Add(right);
            return bar;
        }

        private VisualElement BuildStylePickerDrawer()
        {
            var drawer = new VisualElement();
            drawer.style.flexDirection = FlexDirection.Column;
            drawer.style.flexShrink = 0f;
            drawer.style.backgroundColor = _pal.CardBg;
            drawer.style.borderBottomWidth = 1f;
            drawer.style.borderBottomColor = _pal.Line;
            SetPadding(drawer, 12f, 12f, 10f, 10f);

            var hintRow = new VisualElement();
            hintRow.style.flexDirection = FlexDirection.Row;
            hintRow.style.alignItems = Align.Center;
            hintRow.style.justifyContent = Justify.SpaceBetween;
            hintRow.style.marginBottom = 8f;

            var hint = new Label("CHỌN NHANH 1 TRONG 10 STYLE GIAO DIỆN (TỰ LƯU CHO LẦN MỞ SAU)");
            hint.style.fontSize = 10f;
            hint.style.unityFontStyleAndWeight = FontStyle.Bold;
            hint.style.color = _pal.SubText;
            hintRow.Add(hint);

            hintRow.Add(CreateCompactButton("Ẩn bảng ✕", () => { _pickerExpanded = false; RebuildUI(); }));
            drawer.Add(hintRow);

            // 2 rows x 5 columns grid
            for (int r = 0; r < 2; r++)
            {
                var row = new VisualElement();
                row.style.flexDirection = FlexDirection.Row;
                row.style.marginBottom = r == 0 ? 5f : 0f;

                for (int c = 0; c < 5; c++)
                {
                    int idx = r * 5 + c;
                    WelcomeStyleMeta meta = WelcomeStyleCatalog.Styles[idx];
                    WelcomeStyleId id = meta.Id;
                    bool isActive = id == _styleId;

                    var btn = new Button(() => SetStyle(id, closePicker: true)) { text = meta.ShortName };
                    btn.tooltip = $"{meta.Name} — {meta.Tagline}";
                    btn.style.backgroundImage = StyleKeyword.None;
                    btn.style.flexGrow = 1f;
                    btn.style.flexBasis = 0f;
                    btn.style.fontSize = 11f;
                    btn.style.unityFontStyleAndWeight = isActive ? FontStyle.Bold : FontStyle.Normal;
                    btn.style.marginRight = c < 4 ? 5f : 0f;
                    SetPadding(btn, 6f, 6f, 6f, 6f);
                    SetRadius(btn, 6f);
                    btn.style.backgroundColor = isActive
                        ? _pal.Accent
                        : WelcomeStyleCatalog.WithAlpha(_pal.Line, _pal.IsDark ? 0.35f : 0.45f);
                    btn.style.color = isActive ? Color.white : _pal.Text;
                    SetBorder(btn, 1f, isActive ? _pal.Accent : _pal.Line);
                    row.Add(btn);
                }

                drawer.Add(row);
            }

            return drawer;
        }

        private VisualElement BuildToastBanner()
        {
            _toastBanner = new VisualElement();
            _toastBanner.style.display = DisplayStyle.None;
            _toastBanner.style.flexShrink = 0f;
            _toastBanner.style.backgroundColor = _pal.CardBg;
            _toastBanner.style.borderBottomWidth = 1f;
            _toastBanner.style.borderBottomColor = _pal.Accent;
            SetPadding(_toastBanner, 14f, 14f, 6f, 6f);

            _toastLabel = new Label();
            _toastLabel.style.fontSize = 11.5f;
            _toastLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            _toastLabel.style.color = _pal.Text;
            _toastBanner.Add(_toastLabel);
            return _toastBanner;
        }

        private void ShowToast(string message, Color accent)
        {
            if (_toastBanner == null || _toastLabel == null)
            {
                return;
            }

            _toastLabel.text = message;
            _toastBanner.style.borderBottomColor = accent;
            _toastBanner.style.display = DisplayStyle.Flex;

            _toastHideSchedule?.Pause();
            _toastHideSchedule = _toastBanner.schedule.Execute(() =>
            {
                if (_toastBanner != null)
                {
                    _toastBanner.style.display = DisplayStyle.None;
                }
            }).StartingIn(2800);
        }

        private VisualElement BuildFooter()
        {
            var footer = new VisualElement();
            footer.style.flexDirection = FlexDirection.Row;
            footer.style.alignItems = Align.Center;
            footer.style.justifyContent = Justify.SpaceBetween;
            footer.style.flexShrink = 0f;
            footer.style.backgroundColor = _pal.SurfaceBg;
            footer.style.borderTopWidth = 1f;
            footer.style.borderTopColor = _pal.Line;
            SetPadding(footer, 14f, 14f, 8f, 8f);

            var toggle = new Toggle();
            toggle.text = "Không hiện lại nữa";
            toggle.value = DontShowAgain;
            toggle.style.color = _pal.SubText;
            toggle.style.fontSize = 11.5f;
            toggle.RegisterValueChangedCallback(evt =>
            {
                DontShowAgain = evt.newValue;
                ShowToast(
                    evt.newValue
                        ? "Đã tắt tự động mở cửa sổ này khi load project."
                        : "Đã bật lại tự động mở cửa sổ này khi load project.",
                    evt.newValue ? _pal.Warning : _pal.Positive);
            });
            footer.Add(toggle);

            var right = new VisualElement();
            right.style.flexDirection = FlexDirection.Row;
            right.style.alignItems = Align.Center;

            var ver = new Label("v0.6.0");
            ver.style.fontSize = 11f;
            ver.style.color = _pal.SubText;
            ver.style.marginRight = 10f;
            right.Add(ver);

            Button neverBtn = CreateCompactButton("Không hiện lại nữa", () =>
            {
                DontShowAgain = true;
                Close();
            });
            neverBtn.style.marginRight = 6f;
            right.Add(neverBtn);

            Button closeBtn = CreateCompactButton("Đóng", Close, accentFill: true);
            right.Add(closeBtn);

            footer.Add(right);
            return footer;
        }

        // ------------------------------------------------------------------
        // STYLE 01: Unity Native Pro (Top toolbar + centered reading column)
        // ------------------------------------------------------------------

        private void BuildStyle01_UnityNativePro(VisualElement parent)
        {
            var tabStrip = new ScrollView(ScrollViewMode.Horizontal);
            tabStrip.style.flexShrink = 0f;
            tabStrip.style.backgroundColor = _pal.SurfaceBg;
            tabStrip.style.borderBottomWidth = 1f;
            tabStrip.style.borderBottomColor = _pal.Line;
            tabStrip.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            tabStrip.horizontalScrollerVisibility = ScrollerVisibility.Auto;
            SetPadding(tabStrip, 12f, 12f, 6f, 6f);
            tabStrip.contentContainer.style.flexDirection = FlexDirection.Row;

            for (int i = 0; i < WelcomeStyleCatalog.Topics.Length; i++)
            {
                int idx = i;
                GuideTopic t = WelcomeStyleCatalog.Topics[i];
                bool active = idx == _selectedTopic;
                var btn = new Button(() => { _selectedTopic = idx; RebuildUI(); }) { text = t.ShortTitle };
                btn.style.backgroundImage = StyleKeyword.None;
                btn.style.fontSize = 11.5f;
                btn.style.unityFontStyleAndWeight = active ? FontStyle.Bold : FontStyle.Normal;
                btn.style.marginRight = 4f;
                SetPadding(btn, 10f, 10f, 5f, 5f);
                SetRadius(btn, 4f);
                btn.style.backgroundColor = active ? _pal.CardBg : Color.clear;
                btn.style.color = active ? _pal.Text : _pal.SubText;
                SetBorder(btn, 1f, active ? _pal.Line : Color.clear);
                tabStrip.contentContainer.Add(btn);
            }
            parent.Add(tabStrip);

            ScrollView scroll = CreateVerticalScroll(parent, 18f);
            var col = new VisualElement();
            col.style.width = Length.Percent(100f);
            col.style.maxWidth = 720f;
            col.style.alignSelf = Align.Center;

            GuideTopic topic = CurrentTopic();
            col.Add(CreateHeading(topic.Title, 20f));
            col.Add(CreateBody(topic.Summary, 4f, 14f));

            var divider = CreateDivider(12f);
            col.Add(divider);

            for (int i = 0; i < topic.Bullets.Length; i++)
            {
                var row = new VisualElement();
                row.style.flexDirection = FlexDirection.Row;
                row.style.alignItems = Align.Center;
                row.style.justifyContent = Justify.SpaceBetween;
                row.style.backgroundColor = _pal.CardBg;
                SetBorder(row, 1f, _pal.Line);
                SetRadius(row, 4f);
                SetPadding(row, 12f, 12f, 9f, 9f);
                row.style.marginBottom = 7f;

                var lbl = new Label($"<b>{i + 1}.</b>  {topic.Bullets[i]}");
                lbl.enableRichText = true;
                lbl.style.fontSize = 12f;
                lbl.style.color = _pal.Text;
                lbl.style.whiteSpace = WhiteSpace.Normal;
                lbl.style.flexShrink = 1f;
                row.Add(lbl);

                if (i == 0 && topic.Index == 0)
                {
                    row.Add(CreateCompactButton("Tạo ngay", CreateBootstrapInActiveScene, accentFill: true));
                }

                col.Add(row);
            }

            col.Add(CreateCodeBlock(topic, marginTop: 10f, showSwitcher: true));
            scroll.contentContainer.Add(col);
        }

        // ------------------------------------------------------------------
        // STYLE 02: Notion Calm Docs (Flat sidebar, borderless reading flow)
        // ------------------------------------------------------------------

        private void BuildStyle02_NotionCalmDocs(VisualElement parent)
        {
            var split = new VisualElement();
            split.style.flexDirection = FlexDirection.Row;
            split.style.flexGrow = 1f;

            // Airy single-line sidebar
            var side = new ScrollView(ScrollViewMode.Vertical);
            side.style.width = 180f;
            side.style.flexShrink = 0f;
            side.style.backgroundColor = _pal.SurfaceBg;
            side.style.borderRightWidth = 1f;
            side.style.borderRightColor = _pal.Line;
            side.verticalScrollerVisibility = ScrollerVisibility.Auto;
            SetPadding(side, 10f, 10f, 14f, 14f);

            var brand = new Label("Zeff Guide");
            brand.style.fontSize = 13f;
            brand.style.unityFontStyleAndWeight = FontStyle.Bold;
            brand.style.color = _pal.Text;
            SetPadding(brand, 8f, 8f, 2f, 10f);
            side.contentContainer.Add(brand);

            for (int i = 0; i < WelcomeStyleCatalog.Topics.Length; i++)
            {
                int idx = i;
                GuideTopic t = WelcomeStyleCatalog.Topics[i];
                bool active = idx == _selectedTopic;
                var btn = new Button(() => { _selectedTopic = idx; RebuildUI(); }) { text = $"•  {t.ShortTitle}" };
                btn.style.backgroundImage = StyleKeyword.None;
                btn.style.unityTextAlign = TextAnchor.MiddleLeft;
                btn.style.fontSize = 12f;
                btn.style.unityFontStyleAndWeight = active ? FontStyle.Bold : FontStyle.Normal;
                SetPadding(btn, 8f, 8f, 6f, 6f);
                SetRadius(btn, 5f);
                btn.style.marginBottom = 2f;
                SetBorder(btn, 0f, Color.clear);
                btn.style.backgroundColor = active ? WelcomeStyleCatalog.WithAlpha(_pal.Line, 0.7f) : Color.clear;
                btn.style.color = active ? _pal.Text : _pal.SubText;
                side.contentContainer.Add(btn);
            }
            split.Add(side);

            ScrollView scroll = CreateVerticalScroll(split, 30f);
            var col = new VisualElement();
            col.style.width = Length.Percent(100f);
            col.style.maxWidth = 660f;
            col.style.alignSelf = Align.Center;

            GuideTopic topic = CurrentTopic();
            col.Add(CreateHeading(topic.Title, 24f));
            col.Add(CreateBody(topic.Summary, 8f, 18f));
            col.Add(CreateDivider(16f));

            var subHead = CreateHeading("Điểm cần nhớ", 14f);
            subHead.style.marginBottom = 8f;
            col.Add(subHead);

            for (int i = 0; i < topic.Bullets.Length; i++)
            {
                var line = new Label($"—   {topic.Bullets[i]}");
                line.style.fontSize = 13f;
                line.style.color = _pal.Text;
                line.style.whiteSpace = WhiteSpace.Normal;
                line.style.marginBottom = 8f;
                col.Add(line);
            }

            if (topic.Index == 0)
            {
                var actionRow = new VisualElement();
                actionRow.style.flexDirection = FlexDirection.Row;
                actionRow.style.marginTop = 8f;
                actionRow.style.marginBottom = 10f;
                actionRow.Add(CreateCompactButton("+ Tạo FrameworkBootstrap", CreateBootstrapInActiveScene, accentFill: true));
                col.Add(actionRow);
            }

            col.Add(CreateCodeBlock(topic, marginTop: 14f, showSwitcher: true));
            scroll.contentContainer.Add(col);
            parent.Add(split);
        }

        // ------------------------------------------------------------------
        // STYLE 03: Step-by-Step Wizard (1 step per screen, low cognitive load)
        // ------------------------------------------------------------------

        private void BuildStyle03_StepByStepWizard(VisualElement parent)
        {
            _wizardStep = Mathf.Clamp(_wizardStep, 0, WelcomeStyleCatalog.WizardSteps.Length - 1);

            // Stepper bar
            var stepper = new VisualElement();
            stepper.style.flexDirection = FlexDirection.Row;
            stepper.style.alignItems = Align.Center;
            stepper.style.justifyContent = Justify.Center;
            stepper.style.flexShrink = 0f;
            stepper.style.backgroundColor = _pal.SurfaceBg;
            stepper.style.borderBottomWidth = 1f;
            stepper.style.borderBottomColor = _pal.Line;
            SetPadding(stepper, 16f, 16f, 12f, 12f);

            for (int i = 0; i < WelcomeStyleCatalog.WizardSteps.Length; i++)
            {
                int idx = i;
                WizardStepData st = WelcomeStyleCatalog.WizardSteps[i];
                bool isCurrent = idx == _wizardStep;
                bool isDone = _wizardDone[i];

                var stepBtn = new Button(() => { _wizardStep = idx; RebuildUI(); })
                {
                    text = $"{(isDone ? "✓" : (i + 1).ToString())}  {st.ShortLabel}"
                };
                stepBtn.style.backgroundImage = StyleKeyword.None;
                stepBtn.style.fontSize = 11.5f;
                stepBtn.style.unityFontStyleAndWeight = isCurrent ? FontStyle.Bold : FontStyle.Normal;
                SetPadding(stepBtn, 11f, 11f, 5f, 5f);
                SetRadius(stepBtn, 16f);
                btnColor(stepBtn, isCurrent ? _pal.Accent : (isDone ? WelcomeStyleCatalog.WithAlpha(_pal.Positive, 0.2f) : _pal.CardBg),
                    isCurrent ? Color.white : (isDone ? _pal.Positive : _pal.SubText),
                    isCurrent ? _pal.Accent : _pal.Line);
                stepper.Add(stepBtn);

                if (i < WelcomeStyleCatalog.WizardSteps.Length - 1)
                {
                    var connector = new VisualElement();
                    connector.style.width = 24f;
                    connector.style.height = 2f;
                    connector.style.backgroundColor = isDone ? _pal.Positive : _pal.Line;
                    connector.style.marginLeft = 6f;
                    connector.style.marginRight = 6f;
                    stepper.Add(connector);
                }
            }
            parent.Add(stepper);

            ScrollView scroll = CreateVerticalScroll(parent, 24f);
            WizardStepData step = WelcomeStyleCatalog.WizardSteps[_wizardStep];

            var card = new VisualElement();
            card.style.width = Length.Percent(100f);
            card.style.maxWidth = 560f;
            card.style.alignSelf = Align.Center;
            card.style.backgroundColor = _pal.CardBg;
            SetBorder(card, 1f, _pal.Line);
            SetRadius(card, 12f);
            SetPadding(card, 28f, 28f, 26f, 24f);

            var badge = new Label($"BƯỚC {step.StepNumber} / 04");
            badge.style.fontSize = 11f;
            badge.style.unityFontStyleAndWeight = FontStyle.Bold;
            badge.style.color = _pal.Accent;
            badge.style.alignSelf = Align.Center;
            badge.style.marginBottom = 8f;
            card.Add(badge);

            var title = CreateHeading(step.Title, 20f);
            title.style.unityTextAlign = TextAnchor.MiddleCenter;
            card.Add(title);

            var desc = CreateBody(step.Description, 8f, 16f);
            desc.style.unityTextAlign = TextAnchor.MiddleCenter;
            card.Add(desc);

            // Primary step action
            Button actBtn = CreatePrimaryWizardAction(step.ActionLabel);
            actBtn.style.alignSelf = Align.Center;
            actBtn.style.marginBottom = 14f;
            card.Add(actBtn);

            card.Add(CreateSimpleCodeBox(step.CodeSnippet, "C#"));

            var doneToggle = new Toggle();
            doneToggle.text = "Đánh dấu đã hoàn thành bước này";
            doneToggle.value = _wizardDone[_wizardStep];
            doneToggle.style.marginTop = 14f;
            doneToggle.style.alignSelf = Align.Center;
            doneToggle.style.color = _pal.SubText;
            doneToggle.RegisterValueChangedCallback(evt =>
            {
                _wizardDone[_wizardStep] = evt.newValue;
                RebuildUI();
            });
            card.Add(doneToggle);

            // Prev / Next row
            var navRow = new VisualElement();
            navRow.style.flexDirection = FlexDirection.Row;
            navRow.style.justifyContent = Justify.SpaceBetween;
            navRow.style.borderTopWidth = 1f;
            navRow.style.borderTopColor = _pal.Line;
            navRow.style.paddingTop = 14f;
            navRow.style.marginTop = 16f;

            Button backBtn = CreateCompactButton("← Quay lại", () =>
            {
                _wizardStep = Math.Max(0, _wizardStep - 1);
                RebuildUI();
            });
            backBtn.SetEnabled(_wizardStep > 0);
            navRow.Add(backBtn);

            bool isLast = _wizardStep == WelcomeStyleCatalog.WizardSteps.Length - 1;
            Button nextBtn = CreateCompactButton(
                isLast ? "Xem tài liệu đầy đủ →" : "Bước tiếp theo →",
                () =>
                {
                    if (isLast)
                    {
                        SetStyle(WelcomeStyleId.StripeSplitDocsCode, closePicker: true);
                    }
                    else
                    {
                        _wizardDone[_wizardStep] = true;
                        _wizardStep++;
                        RebuildUI();
                    }
                },
                accentFill: true);
            navRow.Add(nextBtn);

            card.Add(navRow);
            scroll.contentContainer.Add(card);
        }

        // ------------------------------------------------------------------
        // STYLE 04: Bento Dashboard Cards (Overview grid -> detail view)
        // ------------------------------------------------------------------

        private void BuildStyle04_BentoDashboard(VisualElement parent)
        {
            ScrollView scroll = CreateVerticalScroll(parent, 18f);

            if (_bentoDetailTopic >= 0 && _bentoDetailTopic < WelcomeStyleCatalog.Topics.Length)
            {
                GuideTopic topic = WelcomeStyleCatalog.Topics[_bentoDetailTopic];
                var col = new VisualElement();
                col.style.maxWidth = 760f;
                col.style.width = Length.Percent(100f);
                col.style.alignSelf = Align.Center;

                var backBtn = CreateCompactButton("← Về lưới tổng quan Bento", () => { _bentoDetailTopic = -1; RebuildUI(); });
                backBtn.style.alignSelf = Align.FlexStart;
                backBtn.style.marginBottom = 12f;
                col.Add(backBtn);

                var detailCard = new VisualElement();
                detailCard.style.backgroundColor = _pal.CardBg;
                SetBorder(detailCard, 1f, _pal.Line);
                detailCard.style.borderTopWidth = 3f;
                detailCard.style.borderTopColor = WelcomeStyleCatalog.ParseHex(topic.AccentHex, _pal.Accent);
                SetRadius(detailCard, 10f);
                SetPadding(detailCard, 20f, 20f, 18f, 18f);

                detailCard.Add(CreateHeading(topic.Title, 20f));
                detailCard.Add(CreateBody(topic.Summary, 6f, 12f));
                for (int i = 0; i < topic.Bullets.Length; i++)
                {
                    var b = new Label($"•  {topic.Bullets[i]}");
                    b.style.fontSize = 12.5f;
                    b.style.color = _pal.Text;
                    b.style.whiteSpace = WhiteSpace.Normal;
                    b.style.marginBottom = 5f;
                    detailCard.Add(b);
                }
                detailCard.Add(CreateCodeBlock(topic, marginTop: 12f, showSwitcher: true));
                col.Add(detailCard);
                scroll.contentContainer.Add(col);
                return;
            }

            // Hero row (2:1)
            var heroRow = new VisualElement();
            heroRow.style.flexDirection = FlexDirection.Row;
            heroRow.style.marginBottom = 12f;

            var hero = new VisualElement();
            hero.style.flexGrow = 2f;
            hero.style.flexBasis = 0f;
            hero.style.backgroundColor = _pal.CardBg;
            SetBorder(hero, 1f, _pal.Line);
            SetRadius(hero, 10f);
            SetPadding(hero, 18f, 18f, 16f, 16f);
            hero.style.marginRight = 10f;
            var k = new Label("KHỞI ĐỘNG NHANH  •  v0.6.0");
            k.style.fontSize = 10.5f;
            k.style.unityFontStyleAndWeight = FontStyle.Bold;
            k.style.color = _pal.Accent;
            hero.Add(k);
            hero.Add(CreateHeading("Zeff Studio Framework", 20f));
            hero.Add(CreateBody("Bấm vào bất kỳ ô module nào bên dưới để mở hướng dẫn và code mẫu tương ứng.", 4f, 0f));
            heroRow.Add(hero);

            var quick = new VisualElement();
            quick.style.flexGrow = 1f;
            quick.style.flexBasis = 0f;
            quick.style.backgroundColor = _pal.CardBg;
            SetBorder(quick, 1f, _pal.Line);
            SetRadius(quick, 10f);
            SetPadding(quick, 14f, 14f, 14f, 14f);
            quick.style.justifyContent = Justify.Center;
            Button createBoot = CreateCompactButton("+ Tạo Bootstrap", CreateBootstrapInActiveScene, accentFill: true);
            createBoot.style.marginBottom = 6f;
            quick.Add(createBoot);
            Button openVal = CreateCompactButton("Quét Validator", FrameworkValidatorWindow.Open);
            openVal.style.marginBottom = 6f;
            quick.Add(openVal);
            quick.Add(CreateCompactButton("Mở Debugger", FrameworkDebuggerWindow.Open));
            heroRow.Add(quick);
            scroll.contentContainer.Add(heroRow);

            // Module Bento tiles (3-column rows)
            int rows = (WelcomeStyleCatalog.Topics.Length + 2) / 3;
            for (int r = 0; r < rows; r++)
            {
                var row = new VisualElement();
                row.style.flexDirection = FlexDirection.Row;
                row.style.marginBottom = 10f;
                for (int c = 0; c < 3; c++)
                {
                    int idx = r * 3 + c;
                    if (idx >= WelcomeStyleCatalog.Topics.Length)
                    {
                        var empty = new VisualElement();
                        empty.style.flexGrow = 1f;
                        empty.style.flexBasis = 0f;
                        empty.style.marginRight = c < 2 ? 10f : 0f;
                        row.Add(empty);
                        continue;
                    }

                    GuideTopic t = WelcomeStyleCatalog.Topics[idx];
                    Color accent = WelcomeStyleCatalog.ParseHex(t.AccentHex, _pal.Accent);
                    var tile = new Button(() => { _bentoDetailTopic = idx; RebuildUI(); }) { text = string.Empty };
                    tile.style.backgroundImage = StyleKeyword.None;
                    tile.style.flexGrow = 1f;
                    tile.style.flexBasis = 0f;
                    tile.style.flexDirection = FlexDirection.Column;
                    tile.style.alignItems = Align.FlexStart;
                    tile.style.backgroundColor = _pal.CardBg;
                    SetBorder(tile, 1f, _pal.Line);
                    tile.style.borderTopWidth = 3f;
                    tile.style.borderTopColor = accent;
                    SetRadius(tile, 10f);
                    SetPadding(tile, 14f, 14f, 12f, 12f);
                    tile.style.marginRight = c < 2 ? 10f : 0f;

                    var tag = new Label(t.Group);
                    tag.style.fontSize = 9.5f;
                    tag.style.unityFontStyleAndWeight = FontStyle.Bold;
                    tag.style.color = accent;
                    tile.Add(tag);

                    var name = new Label(t.ShortTitle);
                    name.style.fontSize = 14f;
                    name.style.unityFontStyleAndWeight = FontStyle.Bold;
                    name.style.color = _pal.Text;
                    name.style.marginTop = 3f;
                    tile.Add(name);

                    var badge = new Label(t.InitDisposeBadge);
                    badge.style.fontSize = 10.5f;
                    badge.style.color = _pal.SubText;
                    badge.style.marginTop = 4f;
                    tile.Add(badge);

                    row.Add(tile);
                }
                scroll.contentContainer.Add(row);
            }
        }

        // ------------------------------------------------------------------
        // STYLE 05: Warm Editorial Paper (Book-like centered reading flow)
        // ------------------------------------------------------------------

        private void BuildStyle05_WarmEditorialPaper(VisualElement parent)
        {
            ScrollView scroll = CreateVerticalScroll(parent, 28f);
            var col = new VisualElement();
            col.style.width = Length.Percent(100f);
            col.style.maxWidth = 640f;
            col.style.alignSelf = Align.Center;

            GuideTopic topic = CurrentTopic();

            var chapterBar = new VisualElement();
            chapterBar.style.flexDirection = FlexDirection.Row;
            chapterBar.style.justifyContent = Justify.SpaceBetween;
            chapterBar.style.alignItems = Align.Center;
            chapterBar.style.borderBottomWidth = 1f;
            chapterBar.style.borderBottomColor = _pal.Line;
            chapterBar.style.paddingBottom = 8f;
            chapterBar.style.marginBottom = 18f;

            var chapterLbl = new Label($"CHƯƠNG {topic.Code}  —  {topic.ShortTitle.ToUpperInvariant()}");
            chapterLbl.style.fontSize = 10.5f;
            chapterLbl.style.unityFontStyleAndWeight = FontStyle.Bold;
            chapterLbl.style.color = _pal.Accent;
            chapterBar.Add(chapterLbl);

            var countLbl = new Label($"{topic.Index + 1} / {WelcomeStyleCatalog.Topics.Length}");
            countLbl.style.fontSize = 11f;
            countLbl.style.color = _pal.SubText;
            chapterBar.Add(countLbl);
            col.Add(chapterBar);

            col.Add(CreateHeading(topic.Title, 24f));
            col.Add(CreateBody(topic.Summary, 10f, 18f));

            // Editorial pull-quote
            var quote = new VisualElement();
            quote.style.borderLeftWidth = 3f;
            quote.style.borderLeftColor = _pal.Accent;
            quote.style.paddingLeft = 14f;
            quote.style.marginBottom = 18f;
            for (int i = 0; i < topic.Bullets.Length; i++)
            {
                var p = new Label(topic.Bullets[i]);
                p.style.fontSize = 12.5f;
                p.style.color = _pal.Text;
                p.style.whiteSpace = WhiteSpace.Normal;
                p.style.marginBottom = i < topic.Bullets.Length - 1 ? 6f : 0f;
                quote.Add(p);
            }
            col.Add(quote);

            col.Add(CreateCodeBlock(topic, marginTop: 4f, showSwitcher: true));

            // Chapter prev/next
            var pager = new VisualElement();
            pager.style.flexDirection = FlexDirection.Row;
            pager.style.justifyContent = Justify.SpaceBetween;
            pager.style.marginTop = 20f;
            pager.style.paddingTop = 12f;
            pager.style.borderTopWidth = 1f;
            pager.style.borderTopColor = _pal.Line;

            Button prev = CreateCompactButton("← Chương trước", () =>
            {
                _selectedTopic = (_selectedTopic - 1 + WelcomeStyleCatalog.Topics.Length) % WelcomeStyleCatalog.Topics.Length;
                RebuildUI();
            });
            Button next = CreateCompactButton("Chương tiếp →", () =>
            {
                _selectedTopic = (_selectedTopic + 1) % WelcomeStyleCatalog.Topics.Length;
                RebuildUI();
            }, accentFill: true);
            pager.Add(prev);
            pager.Add(next);
            col.Add(pager);

            scroll.contentContainer.Add(col);
        }

        // ------------------------------------------------------------------
        // STYLE 06: Linear Precision (Grouped sidebar + crisp key/value table)
        // ------------------------------------------------------------------

        private void BuildStyle06_LinearPrecision(VisualElement parent)
        {
            var split = new VisualElement();
            split.style.flexDirection = FlexDirection.Row;
            split.style.flexGrow = 1f;

            var side = new ScrollView(ScrollViewMode.Vertical);
            side.style.width = 188f;
            side.style.flexShrink = 0f;
            side.style.backgroundColor = _pal.SurfaceBg;
            side.style.borderRightWidth = 1f;
            side.style.borderRightColor = _pal.Line;
            side.verticalScrollerVisibility = ScrollerVisibility.Auto;
            SetPadding(side, 8f, 8f, 10f, 10f);

            string lastGroup = null;
            for (int i = 0; i < WelcomeStyleCatalog.Topics.Length; i++)
            {
                int idx = i;
                GuideTopic t = WelcomeStyleCatalog.Topics[i];
                if (t.Group != lastGroup)
                {
                    lastGroup = t.Group;
                    var gh = new Label(lastGroup);
                    gh.style.fontSize = 9.5f;
                    gh.style.unityFontStyleAndWeight = FontStyle.Bold;
                    gh.style.color = _pal.SubText;
                    SetPadding(gh, 8f, 8f, i == 0 ? 2f : 12f, 4f);
                    side.contentContainer.Add(gh);
                }

                bool active = idx == _selectedTopic;
                var btn = new Button(() => { _selectedTopic = idx; RebuildUI(); }) { text = t.ShortTitle };
                btn.style.backgroundImage = StyleKeyword.None;
                btn.style.unityTextAlign = TextAnchor.MiddleLeft;
                btn.style.fontSize = 11.5f;
                btn.style.unityFontStyleAndWeight = active ? FontStyle.Bold : FontStyle.Normal;
                SetPadding(btn, 8f, 8f, 5f, 5f);
                SetRadius(btn, 5f);
                btn.style.marginBottom = 2f;
                SetBorder(btn, 0f, Color.clear);
                btn.style.backgroundColor = active ? WelcomeStyleCatalog.WithAlpha(_pal.Accent, _pal.IsDark ? 0.18f : 0.12f) : Color.clear;
                btn.style.color = active ? _pal.Accent : _pal.SubText;
                side.contentContainer.Add(btn);
            }
            split.Add(side);

            ScrollView scroll = CreateVerticalScroll(split, 20f);
            GuideTopic topic = CurrentTopic();

            var topRow = new VisualElement();
            topRow.style.flexDirection = FlexDirection.Row;
            topRow.style.justifyContent = Justify.SpaceBetween;
            topRow.style.alignItems = Align.Center;
            topRow.Add(CreateHeading(topic.ShortTitle, 19f));

            var badge = new Label(topic.InitDisposeBadge);
            badge.style.fontSize = 10.5f;
            badge.style.color = _pal.SubText;
            badge.style.backgroundColor = _pal.CardBg;
            SetBorder(badge, 1f, _pal.Line);
            SetRadius(badge, 4f);
            SetPadding(badge, 8f, 8f, 3f, 3f);
            topRow.Add(badge);
            scroll.contentContainer.Add(topRow);
            scroll.contentContainer.Add(CreateBody(topic.Summary, 4f, 14f));

            // Sharp Key / Value specification table
            var table = new VisualElement();
            table.style.backgroundColor = _pal.CardBg;
            SetBorder(table, 1f, _pal.Line);
            SetRadius(table, 8f);
            table.style.overflow = Overflow.Hidden;
            table.style.marginBottom = 14f;

            for (int i = 0; i < topic.Facts.Length; i++)
            {
                var tr = new VisualElement();
                tr.style.flexDirection = FlexDirection.Row;
                SetPadding(tr, 12f, 12f, 8f, 8f);
                if (i > 0)
                {
                    tr.style.borderTopWidth = 1f;
                    tr.style.borderTopColor = _pal.Line;
                }

                var k = new Label(topic.Facts[i].Key);
                k.style.width = 130f;
                k.style.flexShrink = 0f;
                k.style.fontSize = 11.5f;
                k.style.unityFontStyleAndWeight = FontStyle.Bold;
                k.style.color = _pal.SubText;

                var v = new Label(topic.Facts[i].Value);
                v.style.fontSize = 11.5f;
                v.style.color = _pal.Text;
                v.style.whiteSpace = WhiteSpace.Normal;
                v.style.flexShrink = 1f;

                tr.Add(k);
                tr.Add(v);
                table.Add(tr);
            }
            scroll.contentContainer.Add(table);

            scroll.contentContainer.Add(CreateCodeBlock(topic, marginTop: 0f, showSwitcher: true));

            var actions = new VisualElement();
            actions.style.flexDirection = FlexDirection.Row;
            actions.style.marginTop = 12f;
            actions.Add(CreateCompactButton("Tạo Bootstrap", CreateBootstrapInActiveScene, accentFill: true));
            actions.Add(CreateCompactButton("Mở Debugger", FrameworkDebuggerWindow.Open));
            actions.Add(CreateCompactButton("Mở Validator", FrameworkValidatorWindow.Open));
            scroll.contentContainer.Add(actions);

            parent.Add(split);
        }

        // ------------------------------------------------------------------
        // STYLE 07: Cheat Sheet Accordions (Search + 8 Foldout panels)
        // ------------------------------------------------------------------

        private void BuildStyle07_CheatSheetAccordions(VisualElement parent)
        {
            EnsureAccordionArray();

            var top = new VisualElement();
            top.style.flexDirection = FlexDirection.Row;
            top.style.alignItems = Align.Center;
            top.style.flexShrink = 0f;
            top.style.backgroundColor = _pal.SurfaceBg;
            top.style.borderBottomWidth = 1f;
            top.style.borderBottomColor = _pal.Line;
            SetPadding(top, 14f, 14f, 8f, 8f);

            var search = new TextField();
            search.label = string.Empty;
            search.value = _cheatSearch;
            search.tooltip = "Tìm kiếm module, từ khóa, ví dụ (vd: Duck, Save, Lease, Prewarm)...";
            search.style.flexGrow = 1f;
            search.style.marginRight = 8f;
            search.RegisterValueChangedCallback(evt =>
            {
                _cheatSearch = evt.newValue ?? string.Empty;
                RebuildUI();
            });
            top.Add(search);

            Button expandAll = CreateCompactButton("Mở hết", () =>
            {
                for (int i = 0; i < _accordionOpen.Length; i++) _accordionOpen[i] = true;
                RebuildUI();
            });
            expandAll.style.marginRight = 4f;
            top.Add(expandAll);

            top.Add(CreateCompactButton("Thu gọn", () =>
            {
                for (int i = 0; i < _accordionOpen.Length; i++) _accordionOpen[i] = false;
                RebuildUI();
            }));
            parent.Add(top);

            ScrollView scroll = CreateVerticalScroll(parent, 14f);
            bool hasFilter = !string.IsNullOrWhiteSpace(_cheatSearch);
            int shown = 0;

            for (int i = 0; i < WelcomeStyleCatalog.Topics.Length; i++)
            {
                int idx = i;
                GuideTopic t = WelcomeStyleCatalog.Topics[i];
                if (hasFilter && !TopicMatchesSearch(t, _cheatSearch))
                {
                    continue;
                }

                shown++;
                bool isOpen = hasFilter || _accordionOpen[idx];
                var box = new VisualElement();
                box.style.backgroundColor = _pal.CardBg;
                SetBorder(box, 1f, isOpen ? _pal.Accent : _pal.Line);
                SetRadius(box, 8f);
                box.style.marginBottom = 7f;
                box.style.overflow = Overflow.Hidden;

                var headerBtn = new Button(() =>
                {
                    _accordionOpen[idx] = !_accordionOpen[idx];
                    RebuildUI();
                })
                {
                    text = $"{(isOpen ? "▾" : "▸")}   {t.Code}.  {t.Title}   —   {t.InitDisposeBadge}"
                };
                headerBtn.style.backgroundImage = StyleKeyword.None;
                headerBtn.style.unityTextAlign = TextAnchor.MiddleLeft;
                headerBtn.style.fontSize = 12.5f;
                headerBtn.style.unityFontStyleAndWeight = FontStyle.Bold;
                headerBtn.style.color = isOpen ? _pal.Accent : _pal.Text;
                headerBtn.style.backgroundColor = Color.clear;
                SetBorder(headerBtn, 0f, Color.clear);
                SetPadding(headerBtn, 12f, 12f, 10f, 10f);
                box.Add(headerBtn);

                if (isOpen)
                {
                    var body = new VisualElement();
                    body.style.borderTopWidth = 1f;
                    body.style.borderTopColor = _pal.Line;
                    SetPadding(body, 14f, 14f, 10f, 12f);
                    body.Add(CreateBody(t.Summary, 0f, 8f));
                    body.Add(CreateCodeBlock(t, marginTop: 4f, showSwitcher: true));
                    box.Add(body);
                }

                scroll.contentContainer.Add(box);
            }

            if (shown == 0)
            {
                scroll.contentContainer.Add(CreateBody($"Không tìm thấy mục nào khớp từ khóa \"{_cheatSearch}\".", 6f, 6f));
            }
        }

        // ------------------------------------------------------------------
        // STYLE 08: Stripe Split (Docs Left | Pinned Code Right)
        // ------------------------------------------------------------------

        private void BuildStyle08_StripeSplitDocsCode(VisualElement parent)
        {
            var split = new VisualElement();
            split.style.flexDirection = FlexDirection.Row;
            split.style.flexGrow = 1f;

            // Left pane: Docs (46%)
            var leftScroll = new ScrollView(ScrollViewMode.Vertical);
            leftScroll.style.flexGrow = 46f;
            leftScroll.style.flexBasis = 0f;
            leftScroll.verticalScrollerVisibility = ScrollerVisibility.Auto;
            leftScroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            SetPadding(leftScroll, 20f, 20f, 16f, 16f);

            // Topic chips wrap
            var chipRow = new VisualElement();
            chipRow.style.flexDirection = FlexDirection.Row;
            chipRow.style.flexWrap = Wrap.Wrap;
            chipRow.style.marginBottom = 14f;
            for (int i = 0; i < WelcomeStyleCatalog.Topics.Length; i++)
            {
                int idx = i;
                GuideTopic t = WelcomeStyleCatalog.Topics[i];
                bool active = idx == _selectedTopic;
                var chip = new Button(() => { _selectedTopic = idx; RebuildUI(); }) { text = t.ShortTitle };
                chip.style.backgroundImage = StyleKeyword.None;
                chip.style.fontSize = 11f;
                chip.style.unityFontStyleAndWeight = active ? FontStyle.Bold : FontStyle.Normal;
                chip.style.marginRight = 4f;
                chip.style.marginBottom = 4f;
                SetPadding(chip, 8f, 8f, 4f, 4f);
                SetRadius(chip, 5f);
                btnColor(chip, active ? WelcomeStyleCatalog.WithAlpha(_pal.Accent, 0.2f) : Color.clear,
                    active ? _pal.Accent : _pal.SubText,
                    active ? _pal.Accent : _pal.Line);
                chipRow.Add(chip);
            }
            leftScroll.contentContainer.Add(chipRow);

            GuideTopic topic = CurrentTopic();
            leftScroll.contentContainer.Add(CreateHeading(topic.Title, 20f));
            leftScroll.contentContainer.Add(CreateBody(topic.Summary, 6f, 14f));
            for (int i = 0; i < topic.Bullets.Length; i++)
            {
                var b = new Label($"•  {topic.Bullets[i]}");
                b.style.fontSize = 12.5f;
                b.style.color = _pal.Text;
                b.style.whiteSpace = WhiteSpace.Normal;
                b.style.marginBottom = 7f;
                leftScroll.contentContainer.Add(b);
            }

            var leftActions = new VisualElement();
            leftActions.style.flexDirection = FlexDirection.Row;
            leftActions.style.marginTop = 14f;
            leftActions.Add(CreateCompactButton("+ Tạo Bootstrap", CreateBootstrapInActiveScene, accentFill: true));
            leftActions.Add(CreateCompactButton("Debugger", FrameworkDebuggerWindow.Open));
            leftScroll.contentContainer.Add(leftActions);
            split.Add(leftScroll);

            // Right pane: Pinned dark code viewer (54%)
            var rightPane = new VisualElement();
            rightPane.style.flexGrow = 54f;
            rightPane.style.flexBasis = 0f;
            rightPane.style.backgroundColor = _pal.CodeBg;
            rightPane.style.borderLeftWidth = 1f;
            rightPane.style.borderLeftColor = _pal.Line;
            rightPane.style.flexDirection = FlexDirection.Column;
            SetPadding(rightPane, 18f, 18f, 14f, 14f);

            var codeHeader = new VisualElement();
            codeHeader.style.flexDirection = FlexDirection.Row;
            codeHeader.style.justifyContent = Justify.SpaceBetween;
            codeHeader.style.alignItems = Align.Center;
            codeHeader.style.borderBottomWidth = 1f;
            codeHeader.style.borderBottomColor = WelcomeStyleCatalog.WithAlpha(Color.white, 0.14f);
            codeHeader.style.paddingBottom = 8f;
            codeHeader.style.marginBottom = 12f;

            var modeTabs = new VisualElement();
            modeTabs.style.flexDirection = FlexDirection.Row;
            modeTabs.Add(CreateCodeModeTab("Task (C#)", 0));
            modeTabs.Add(CreateCodeModeTab("UniTask", 1));
            codeHeader.Add(modeTabs);

            string activeCode = _codeMode == 1 ? topic.UniTaskCode : topic.TaskCode;
            codeHeader.Add(CreateCompactButton("Copy Code", () => CopyCode(activeCode)));
            rightPane.Add(codeHeader);

            var codeScroll = new ScrollView(ScrollViewMode.Vertical);
            codeScroll.style.flexGrow = 1f;
            var codeLabel = new Label(WelcomeStyleCatalog.HighlightCSharp(activeCode));
            codeLabel.enableRichText = true;
            codeLabel.style.fontSize = 12f;
            codeLabel.style.color = _pal.CodeText;
            codeLabel.style.whiteSpace = WhiteSpace.Normal;
            codeScroll.contentContainer.Add(codeLabel);
            rightPane.Add(codeScroll);

            split.Add(rightPane);
            parent.Add(split);
        }

        // ------------------------------------------------------------------
        // STYLE 09: Blueprint Architecture (Dotted canvas + interactive nodes)
        // ------------------------------------------------------------------

        private void BuildStyle09_BlueprintArchitecture(VisualElement parent)
        {
            var canvas = new VisualElement();
            canvas.style.flexGrow = 1f;
            canvas.style.flexDirection = FlexDirection.Column;
            canvas.style.justifyContent = Justify.SpaceBetween;
            SetPadding(canvas, 20f, 20f, 18f, 18f);

            Color dotColor = _pal.IsDark
                ? WelcomeStyleCatalog.Rgb(72, 100, 134, 0.45f)
                : WelcomeStyleCatalog.Rgb(120, 152, 188, 0.45f);
            EnsureBlueprintTexture(_pal.CanvasBg, dotColor);
            canvas.style.backgroundImage = new StyleBackground(_blueprintTex);

            var topLabel = new Label("BLUEPRINT  •  THỨ TỰ KHỞI TẠO (TRÁI → PHẢI)  &  DISPOSE NGƯỢC (PHẢI → TRÁI)");
            topLabel.style.fontSize = 10.5f;
            topLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            topLabel.style.color = _pal.Accent;
            canvas.Add(topLabel);

            // Interactive node chain (2 tidy rows)
            var nodesHost = new VisualElement();
            nodesHost.style.flexDirection = FlexDirection.Column;
            nodesHost.style.alignItems = Align.Center;
            nodesHost.style.marginTop = 10f;
            nodesHost.style.marginBottom = 10f;

            int totalTopics = WelcomeStyleCatalog.Topics.Length;
            int cols = (totalTopics + 1) / 2;
            for (int r = 0; r < 2; r++)
            {
                var row = new VisualElement();
                row.style.flexDirection = FlexDirection.Row;
                row.style.alignItems = Align.Center;
                row.style.justifyContent = Justify.Center;
                row.style.marginBottom = r == 0 ? 10f : 0f;

                for (int c = 0; c < cols; c++)
                {
                    int idx = r * cols + c;
                    if (idx >= totalTopics)
                    {
                        break;
                    }

                    GuideTopic t = WelcomeStyleCatalog.Topics[idx];
                    bool active = idx == _selectedTopic;
                    Color nodeAccent = WelcomeStyleCatalog.ParseHex(t.AccentHex, _pal.Accent);

                    var node = new Button(() => { _selectedTopic = idx; RebuildUI(); }) { text = $"{t.Code}  {t.ShortTitle}" };
                    node.style.backgroundImage = StyleKeyword.None;
                    node.style.width = 118f;
                    node.style.fontSize = 11f;
                    node.style.whiteSpace = WhiteSpace.Normal;
                    node.style.unityFontStyleAndWeight = FontStyle.Bold;
                    SetPadding(node, 8f, 8f, 10f, 10f);
                    SetRadius(node, 7f);
                    btnColor(node, _pal.CardBg, active ? nodeAccent : _pal.Text, active ? nodeAccent : _pal.Line);
                    SetBorder(node, active ? 2f : 1f, active ? nodeAccent : _pal.Line);
                    row.Add(node);

                    if (c < cols - 1 && idx + 1 < totalTopics)
                    {
                        var arrow = new Label("→");
                        arrow.style.fontSize = 13f;
                        arrow.style.unityFontStyleAndWeight = FontStyle.Bold;
                        arrow.style.color = _pal.SubText;
                        arrow.style.marginLeft = 4f;
                        arrow.style.marginRight = 4f;
                        row.Add(arrow);
                    }
                }
                nodesHost.Add(row);
            }
            canvas.Add(nodesHost);

            // Bottom blueprint spec sheet
            GuideTopic topic = CurrentTopic();
            Color selectedAccent = WelcomeStyleCatalog.ParseHex(topic.AccentHex, _pal.Accent);
            var sheet = new VisualElement();
            sheet.style.backgroundColor = _pal.CardBg;
            SetBorder(sheet, 1f, _pal.Line);
            sheet.style.borderLeftWidth = 4f;
            sheet.style.borderLeftColor = selectedAccent;
            SetRadius(sheet, 8f);
            SetPadding(sheet, 16f, 16f, 14f, 14f);

            var sheetTop = new VisualElement();
            sheetTop.style.flexDirection = FlexDirection.Row;
            sheetTop.style.justifyContent = Justify.SpaceBetween;
            sheetTop.style.alignItems = Align.Center;
            sheetTop.Add(CreateHeading($"{topic.Title}  ({topic.InitDisposeBadge})", 14.5f));
            sheetTop.Add(CreateCompactButton("Tạo Bootstrap", CreateBootstrapInActiveScene));
            sheet.Add(sheetTop);

            sheet.Add(CreateBody(topic.Summary, 4f, 10f));
            sheet.Add(CreateCodeBlock(topic, marginTop: 0f, showSwitcher: true));
            canvas.Add(sheet);

            parent.Add(canvas);
        }

        // ------------------------------------------------------------------
        // STYLE 10: Minimal Mono Dev (CLI breadcrumb + single accent)
        // ------------------------------------------------------------------

        private void BuildStyle10_MinimalMonoDev(VisualElement parent)
        {
            GuideTopic topic = CurrentTopic();

            var crumb = new VisualElement();
            crumb.style.flexDirection = FlexDirection.Row;
            crumb.style.justifyContent = Justify.SpaceBetween;
            crumb.style.alignItems = Align.Center;
            crumb.style.flexShrink = 0f;
            crumb.style.backgroundColor = _pal.SurfaceBg;
            crumb.style.borderBottomWidth = 1f;
            crumb.style.borderBottomColor = _pal.Line;
            SetPadding(crumb, 14f, 14f, 8f, 8f);

            var pathLbl = new Label($"zeff://framework/{topic.ShortTitle.ToLowerInvariant().Replace(" ", "-")}");
            pathLbl.style.fontSize = 11.5f;
            pathLbl.style.unityFontStyleAndWeight = FontStyle.Bold;
            pathLbl.style.color = _pal.Accent;
            crumb.Add(pathLbl);

            var modeLbl = new Label($"[backend: {(AsyncBackendInfo.IsUniTaskEnabled ? "unitask" : "task")}]  [v0.6.0]");
            modeLbl.style.fontSize = 11f;
            modeLbl.style.color = _pal.SubText;
            crumb.Add(modeLbl);
            parent.Add(crumb);

            ScrollView scroll = CreateVerticalScroll(parent, 18f);

            // Bracket index strip [1]..[N]
            var jumpRow = new VisualElement();
            jumpRow.style.flexDirection = FlexDirection.Row;
            jumpRow.style.flexWrap = Wrap.Wrap;
            jumpRow.style.marginBottom = 14f;
            for (int i = 0; i < WelcomeStyleCatalog.Topics.Length; i++)
            {
                int idx = i;
                GuideTopic t = WelcomeStyleCatalog.Topics[i];
                bool active = idx == _selectedTopic;
                var b = new Button(() => { _selectedTopic = idx; RebuildUI(); }) { text = $"[{i + 1}] {t.ShortTitle}" };
                b.style.backgroundImage = StyleKeyword.None;
                b.style.fontSize = 11f;
                b.style.unityFontStyleAndWeight = active ? FontStyle.Bold : FontStyle.Normal;
                b.style.marginRight = 6f;
                b.style.marginBottom = 4f;
                SetPadding(b, 6f, 6f, 3f, 3f);
                SetRadius(b, 3f);
                btnColor(b, active ? WelcomeStyleCatalog.WithAlpha(_pal.Accent, 0.16f) : Color.clear,
                    active ? _pal.Accent : _pal.SubText,
                    active ? _pal.Accent : _pal.Line);
                jumpRow.Add(b);
            }
            scroll.contentContainer.Add(jumpRow);

            var title = new Label($"# {topic.Title.ToUpperInvariant()}");
            title.style.fontSize = 15f;
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.color = _pal.Accent;
            title.style.marginBottom = 6f;
            scroll.contentContainer.Add(title);

            scroll.contentContainer.Add(CreateBody(topic.Summary, 0f, 12f));

            for (int i = 0; i < topic.Bullets.Length; i++)
            {
                var line = new Label($"[{i + 1}] {topic.Bullets[i]}");
                line.style.fontSize = 11.5f;
                line.style.color = _pal.Text;
                line.style.whiteSpace = WhiteSpace.Normal;
                line.style.marginBottom = 5f;
                scroll.contentContainer.Add(line);
            }

            scroll.contentContainer.Add(CreateDivider(12f));

            for (int i = 0; i < topic.Facts.Length; i++)
            {
                var kv = new Label($"{topic.Facts[i].Key,-16}: {topic.Facts[i].Value}");
                kv.style.fontSize = 11f;
                kv.style.color = _pal.SubText;
                kv.style.marginBottom = 3f;
                scroll.contentContainer.Add(kv);
            }

            scroll.contentContainer.Add(CreateCodeBlock(topic, marginTop: 12f, showSwitcher: true));
        }

        // ------------------------------------------------------------------
        // Shared UI Builders
        // ------------------------------------------------------------------

        private void EnsureAccordionArray()
        {
            int len = WelcomeStyleCatalog.Topics.Length;
            if (_accordionOpen != null && _accordionOpen.Length == len)
            {
                return;
            }

            var next = new bool[len];
            if (_accordionOpen != null)
            {
                int copy = Math.Min(_accordionOpen.Length, len);
                Array.Copy(_accordionOpen, next, copy);
            }
            else if (len > 0)
            {
                next[0] = true;
            }

            _accordionOpen = next;
        }

        private GuideTopic CurrentTopic()
        {
            _selectedTopic = Mathf.Clamp(_selectedTopic, 0, WelcomeStyleCatalog.Topics.Length - 1);
            return WelcomeStyleCatalog.Topics[_selectedTopic];
        }

        private ScrollView CreateVerticalScroll(VisualElement parent, float padding)
        {
            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.style.flexGrow = 1f;
            scroll.verticalScrollerVisibility = ScrollerVisibility.Auto;
            scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            SetPadding(scroll, padding, padding, padding, padding);
            parent.Add(scroll);
            return scroll;
        }

        private Label CreateHeading(string text, float fontSize)
        {
            var label = new Label(text);
            label.style.fontSize = fontSize;
            label.style.unityFontStyleAndWeight = FontStyle.Bold;
            label.style.color = _pal.Text;
            label.style.whiteSpace = WhiteSpace.Normal;
            return label;
        }

        private Label CreateBody(string text, float marginTop, float marginBottom)
        {
            var label = new Label(text);
            label.style.fontSize = 12.5f;
            label.style.color = _pal.SubText;
            label.style.whiteSpace = WhiteSpace.Normal;
            label.style.marginTop = marginTop;
            label.style.marginBottom = marginBottom;
            return label;
        }

        private VisualElement CreateDivider(float marginBottom)
        {
            var div = new VisualElement();
            div.style.height = 1f;
            div.style.backgroundColor = _pal.Line;
            div.style.marginTop = 4f;
            div.style.marginBottom = marginBottom;
            return div;
        }

        private VisualElement CreateCodeBlock(GuideTopic topic, float marginTop, bool showSwitcher)
        {
            string code = _codeMode == 1 ? topic.UniTaskCode : topic.TaskCode;
            var box = new VisualElement();
            box.style.backgroundColor = _pal.CodeBg;
            SetBorder(box, 1f, _pal.Line);
            SetRadius(box, 7f);
            box.style.marginTop = marginTop;
            box.style.overflow = Overflow.Hidden;

            var header = new VisualElement();
            header.style.flexDirection = FlexDirection.Row;
            header.style.alignItems = Align.Center;
            header.style.justifyContent = Justify.SpaceBetween;
            header.style.borderBottomWidth = 1f;
            header.style.borderBottomColor = WelcomeStyleCatalog.WithAlpha(Color.white, 0.12f);
            SetPadding(header, 10f, 10f, 5f, 5f);

            var left = new VisualElement();
            left.style.flexDirection = FlexDirection.Row;
            if (showSwitcher)
            {
                left.Add(CreateCodeModeTab("Task", 0));
                left.Add(CreateCodeModeTab("UniTask", 1));
            }
            else
            {
                var lbl = new Label("C#");
                lbl.style.fontSize = 10.5f;
                lbl.style.color = _pal.CodeText;
                left.Add(lbl);
            }
            header.Add(left);

            header.Add(CreateCompactButton("Copy", () => CopyCode(code)));
            box.Add(header);

            var codeLabel = new Label(WelcomeStyleCatalog.HighlightCSharp(code));
            codeLabel.enableRichText = true;
            codeLabel.style.fontSize = 11.5f;
            codeLabel.style.color = _pal.CodeText;
            codeLabel.style.whiteSpace = WhiteSpace.Normal;
            SetPadding(codeLabel, 12f, 12f, 10f, 10f);
            box.Add(codeLabel);
            return box;
        }

        private VisualElement CreateSimpleCodeBox(string code, string headerTitle)
        {
            var box = new VisualElement();
            box.style.width = Length.Percent(100f);
            box.style.backgroundColor = _pal.CodeBg;
            SetBorder(box, 1f, _pal.Line);
            SetRadius(box, 7f);
            box.style.overflow = Overflow.Hidden;

            var header = new VisualElement();
            header.style.flexDirection = FlexDirection.Row;
            header.style.justifyContent = Justify.SpaceBetween;
            header.style.alignItems = Align.Center;
            header.style.borderBottomWidth = 1f;
            header.style.borderBottomColor = WelcomeStyleCatalog.WithAlpha(Color.white, 0.12f);
            SetPadding(header, 10f, 10f, 5f, 5f);

            var title = new Label(headerTitle);
            title.style.fontSize = 10.5f;
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.color = _pal.CodeText;
            header.Add(title);
            header.Add(CreateCompactButton("Copy", () => CopyCode(code)));
            box.Add(header);

            var codeLabel = new Label(WelcomeStyleCatalog.HighlightCSharp(code));
            codeLabel.enableRichText = true;
            codeLabel.style.fontSize = 11.5f;
            codeLabel.style.color = _pal.CodeText;
            codeLabel.style.whiteSpace = WhiteSpace.Normal;
            SetPadding(codeLabel, 12f, 12f, 10f, 10f);
            box.Add(codeLabel);
            return box;
        }

        private Button CreateCodeModeTab(string text, int mode)
        {
            bool active = _codeMode == mode;
            var btn = new Button(() => { _codeMode = mode; RebuildUI(); }) { text = text };
            btn.style.backgroundImage = StyleKeyword.None;
            btn.style.fontSize = 10.5f;
            btn.style.unityFontStyleAndWeight = active ? FontStyle.Bold : FontStyle.Normal;
            btn.style.marginRight = 6f;
            SetPadding(btn, 7f, 7f, 2f, 2f);
            SetRadius(btn, 4f);
            btnColor(btn,
                active ? WelcomeStyleCatalog.WithAlpha(_pal.Accent, 0.25f) : Color.clear,
                active ? _pal.Accent : WelcomeStyleCatalog.WithAlpha(Color.white, 0.65f),
                Color.clear);
            return btn;
        }

        private Button CreateCompactButton(string text, Action onClick, bool accentFill = false)
        {
            var btn = new Button(onClick) { text = text };
            btn.style.backgroundImage = StyleKeyword.None;
            btn.style.fontSize = 11f;
            btn.style.unityFontStyleAndWeight = FontStyle.Bold;
            SetPadding(btn, 9f, 9f, 4f, 4f);
            SetRadius(btn, 5f);

            Color bg = accentFill ? _pal.Accent : WelcomeStyleCatalog.WithAlpha(_pal.Line, _pal.IsDark ? 0.35f : 0.4f);
            Color fg = accentFill ? Color.white : _pal.Text;
            Color border = accentFill ? _pal.Accent : _pal.Line;
            btnColor(btn, bg, fg, border);
            return btn;
        }

        private Button CreatePrimaryWizardAction(string actionId)
        {
            switch (actionId)
            {
                case "create_bootstrap":
                    return CreateCompactButton("+ Tạo FrameworkBootstrap trong Scene", CreateBootstrapInActiveScene, accentFill: true);
                case "open_validator":
                    return CreateCompactButton("Mở Project Validator", FrameworkValidatorWindow.Open, accentFill: true);
                case "open_debugger":
                    return CreateCompactButton("Mở Framework Debugger", FrameworkDebuggerWindow.Open, accentFill: true);
                default:
                    return CreateCompactButton("Toggle ZEFF_DISABLE_UNITASK", () =>
                    {
                        AsyncFlagMenuItems.ToggleDisableUniTaskFlag();
                        ShowToast("Đã đảo cờ ZEFF_DISABLE_UNITASK trong PlayerSettings.", _pal.Warning);
                    }, accentFill: true);
            }
        }

        private void CopyCode(string code)
        {
            EditorGUIUtility.systemCopyBuffer = code;
            ShowToast("Đã sao chép code vào clipboard!", _pal.Positive);
        }

        private static bool TopicMatchesSearch(GuideTopic topic, string query)
        {
            if (string.IsNullOrWhiteSpace(query)) return true;
            if (topic.Title.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (topic.ShortTitle.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (topic.Summary.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (topic.TaskCode.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (topic.UniTaskCode.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            for (int i = 0; i < topic.Bullets.Length; i++)
            {
                if (topic.Bullets[i].IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        private void EnsureBlueprintTexture(Color bg, Color dot)
        {
            if (_blueprintTex != null && ColorEquals(_blueprintTexBg, bg) && ColorEquals(_blueprintTexDot, dot))
            {
                return;
            }

            ReleaseBlueprintTexture();
            _blueprintTexBg = bg;
            _blueprintTexDot = dot;
            _blueprintTex = WelcomeStyleCatalog.CreateBlueprintDotTexture(bg, dot);
        }

        private static bool ColorEquals(Color a, Color b)
        {
            return Mathf.Approximately(a.r, b.r) && Mathf.Approximately(a.g, b.g)
                && Mathf.Approximately(a.b, b.b) && Mathf.Approximately(a.a, b.a);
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
                ShowToast($"Đã tìm thấy FrameworkBootstrap có sẵn ('{existing.gameObject.name}').", _pal.Accent);
                return;
            }

            var go = new GameObject("FrameworkBootstrap");
            Undo.RegisterCreatedObjectUndo(go, "Create FrameworkBootstrap");
            go.AddComponent<FrameworkBootstrap>();
            Selection.activeGameObject = go;
            EditorGUIUtility.PingObject(go);
            ShowToast("Đã tạo mới GameObject 'FrameworkBootstrap' trong scene hiện tại.", _pal.Positive);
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
                ShowToast("Đã mở tài liệu bàn giao docs/FRAMEWORK_HANDOFF.md.", _pal.Accent);
            }
            else
            {
                ShowToast($"Không tìm thấy file handoff tại '{packageRelativePath}'.", _pal.Warning);
                Debug.LogWarning($"[Zeff.Editor] Không tìm thấy file handoff tại '{packageRelativePath}'.");
            }
        }

        private static void btnColor(Button btn, Color bg, Color fg, Color border)
        {
            btn.style.backgroundColor = bg;
            btn.style.color = fg;
            SetBorder(btn, 1f, border);
        }

        private static void SetPadding(VisualElement el, float left, float right, float top, float bottom)
        {
            el.style.paddingLeft = left;
            el.style.paddingRight = right;
            el.style.paddingTop = top;
            el.style.paddingBottom = bottom;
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
    }
}
#endif
