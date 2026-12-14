#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using ZeffStudio.Framework.Audio;
using ZeffStudio.Framework.Bootstrap;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.Data;
using ZeffStudio.Framework.Localization;
using ZeffStudio.Framework.Pooling;

namespace ZeffStudio.Framework.Editor
{
    /// <summary>
    /// UI Toolkit project validator scanning <see cref="AudioConfig"/>, <see cref="AudioCue"/>,
    /// <see cref="PoolConfig"/>, <see cref="DataTableAssetBase"/>, <see cref="LocalizationTableAssetBase"/>,
    /// active scene <see cref="FrameworkBootstrap"/> hosts, and async flags.
    /// Open via: Window -> Zeff Studio -> Framework Validator.
    /// </summary>
    public sealed class FrameworkValidatorWindow : EditorWindow
    {
        public enum IssueSeverity
        {
            Info = 0,
            Warning = 1,
            Error = 2
        }

        private sealed class ValidationIssue
        {
            public readonly IssueSeverity Severity;
            public readonly string Category;
            public readonly string Title;
            public readonly string Detail;
            public readonly UnityEngine.Object Target;

            public ValidationIssue(IssueSeverity severity, string category, string title, string detail, UnityEngine.Object target)
            {
                Severity = severity;
                Category = category;
                Title = title;
                Detail = detail;
                Target = target;
            }
        }

        private readonly List<ValidationIssue> _issues = new List<ValidationIssue>();
        private FrameworkEditorTheme _theme;
        private VisualElement _kpiStrip;
        private VisualElement _listHost;
        private int _filterMode; // 0 = All, 1 = Error, 2 = Warning, 3 = Info

        [MenuItem("Window/Zeff Studio/Framework Validator")]
        public static void Open()
        {
            FrameworkValidatorWindow window = GetWindow<FrameworkValidatorWindow>(
                utility: false,
                title: "Zeff Validator",
                focus: true);
            window.minSize = new Vector2(640f, 420f);
            window.Show();
        }

        public void CreateGUI()
        {
            _theme = FrameworkEditorTheme.Current();

            VisualElement root = rootVisualElement;
            root.Clear();
            root.style.flexDirection = FlexDirection.Column;
            root.style.flexGrow = 1f;
            root.style.backgroundColor = _theme.CanvasBg;

            // Header
            var header = new VisualElement();
            header.style.flexDirection = FlexDirection.Row;
            header.style.alignItems = Align.Center;
            header.style.justifyContent = Justify.SpaceBetween;
            header.style.backgroundColor = _theme.SurfaceBg;
            header.style.borderBottomWidth = 1f;
            header.style.borderBottomColor = _theme.Border;
            FrameworkEditorTheme.SetPadding(header, 14f, 14f, 10f, 10f);

            var titleCol = new VisualElement();
            var title = new Label("Zeff Framework Project Validator");
            title.style.fontSize = 15f;
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.color = _theme.TextPrimary;
            var sub = new Label("Kiểm tra AudioConfig, AudioCue, PoolConfig, DataTable, LocalizationTable và FrameworkBootstrap.");
            sub.style.fontSize = 11f;
            sub.style.color = _theme.TextMuted;
            titleCol.Add(title);
            titleCol.Add(sub);
            header.Add(titleCol);

            var actions = new VisualElement();
            actions.style.flexDirection = FlexDirection.Row;
            actions.Add(_theme.CreateActionButton("Quét lại Project", _theme.Indigo, RunScanAndRender, filled: true));
            actions.Add(_theme.CreateActionButton("Debugger", _theme.Sky, FrameworkDebuggerWindow.Open));
            header.Add(actions);
            root.Add(header);

            // Filter bar
            var filterBar = new VisualElement();
            filterBar.style.flexDirection = FlexDirection.Row;
            filterBar.style.alignItems = Align.Center;
            filterBar.style.backgroundColor = _theme.SurfaceBg;
            filterBar.style.borderBottomWidth = 1f;
            filterBar.style.borderBottomColor = _theme.Border;
            FrameworkEditorTheme.SetPadding(filterBar, 14f, 14f, 7f, 7f);

            filterBar.Add(_theme.CreateActionButton("Tất cả", _theme.Indigo, () => { _filterMode = 0; RenderIssues(); }));
            filterBar.Add(_theme.CreateActionButton("Lỗi", _theme.Rose, () => { _filterMode = 1; RenderIssues(); }));
            filterBar.Add(_theme.CreateActionButton("Cảnh báo", _theme.Amber, () => { _filterMode = 2; RenderIssues(); }));
            filterBar.Add(_theme.CreateActionButton("Thông tin", _theme.Sky, () => { _filterMode = 3; RenderIssues(); }));
            root.Add(filterBar);

            // KPI strip
            _kpiStrip = new VisualElement();
            _kpiStrip.style.flexDirection = FlexDirection.Row;
            FrameworkEditorTheme.SetPadding(_kpiStrip, 14f, 14f, 10f, 2f);
            root.Add(_kpiStrip);

            // Scrollable issue list
            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.style.flexGrow = 1f;
            scroll.verticalScrollerVisibility = ScrollerVisibility.Auto;
            scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            FrameworkEditorTheme.SetPadding(scroll, 14f, 14f, 8f, 14f);

            _listHost = new VisualElement();
            _listHost.style.flexDirection = FlexDirection.Column;
            scroll.contentContainer.Add(_listHost);
            root.Add(scroll);

            RunScanAndRender();
        }

        private void RunScanAndRender()
        {
            _issues.Clear();
            ValidateAsyncBackend();
            ValidateAudioConfigs();
            ValidateAudioCues();
            ValidatePoolConfigs();
            ValidateDataTables();
            ValidateLocalizationTables();
            ValidateActiveSceneBootstrap();
            RenderIssues();
        }

        private void ValidateAsyncBackend()
        {
            _issues.Add(new ValidationIssue(
                IssueSeverity.Info,
                "Async Flag",
                AsyncBackendInfo.IsUniTaskEnabled ? "UniTask đang bật" : "Đang chạy chế độ Task thuần",
                AsyncBackendInfo.Summary,
                null));
        }

        private void ValidateAudioConfigs()
        {
            string[] guids = AssetDatabase.FindAssets("t:AudioConfig");
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                AudioConfig config = AssetDatabase.LoadAssetAtPath<AudioConfig>(path);
                if (config == null) continue;

                if (config.mixer != null)
                {
                    if (config.musicGroup == null)
                    {
                        _issues.Add(new ValidationIssue(
                            IssueSeverity.Warning, "AudioConfig", $"'{config.name}' thiếu musicGroup",
                            "Đã gán AudioMixer nhưng chưa gán musicGroup; MusicPlayer sẽ fallback volume tuyến tính.", config));
                    }

                    if (config.sfxGroup == null)
                    {
                        _issues.Add(new ValidationIssue(
                            IssueSeverity.Warning, "AudioConfig", $"'{config.name}' thiếu sfxGroup",
                            "Đã gán AudioMixer nhưng chưa gán sfxGroup; SfxPlayer sẽ fallback volume tuyến tính.", config));
                    }

                    if (string.IsNullOrWhiteSpace(config.masterVolumeParameter)
                        || string.IsNullOrWhiteSpace(config.musicVolumeParameter)
                        || string.IsNullOrWhiteSpace(config.sfxVolumeParameter))
                    {
                        _issues.Add(new ValidationIssue(
                            IssueSeverity.Warning, "AudioConfig", $"'{config.name}' thiếu tên exposed parameter",
                            "Kiểm tra masterVolumeParameter / musicVolumeParameter / sfxVolumeParameter trùng với AudioMixer.", config));
                    }
                }

                if (config.maxSfxPoolSize < config.initialSfxPoolSize)
                {
                    _issues.Add(new ValidationIssue(
                        IssueSeverity.Error, "AudioConfig", $"'{config.name}': maxSfxPoolSize < initialSfxPoolSize",
                        $"maxSfxPoolSize ({config.maxSfxPoolSize}) nhỏ hơn initialSfxPoolSize ({config.initialSfxPoolSize}).", config));
                }
            }
        }

        private void ValidateAudioCues()
        {
            string[] guids = AssetDatabase.FindAssets("t:AudioCue");
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                AudioCue cue = AssetDatabase.LoadAssetAtPath<AudioCue>(path);
                if (cue == null) continue;

                if (!cue.HasDirectClip && !cue.HasAddressableClip)
                {
                    _issues.Add(new ValidationIssue(
                        IssueSeverity.Error, "AudioCue", $"'{cue.name}' chưa có AudioClip",
                        "Hãy gán directClip HOẶC addressableClip hợp lệ để phát được âm thanh.", cue));
                }
                else if (cue.HasDirectClip && cue.HasAddressableClip)
                {
                    _issues.Add(new ValidationIssue(
                        IssueSeverity.Warning, "AudioCue", $"'{cue.name}' gán cả 2 nguồn clip",
                        "Nên chỉ gán directClip HOẶC addressableClip; runtime sẽ ưu tiên directClip.", cue));
                }

                if (cue.pitchMin > cue.pitchMax)
                {
                    _issues.Add(new ValidationIssue(
                        IssueSeverity.Warning, "AudioCue", $"'{cue.name}': pitchMin > pitchMax",
                        $"pitchMin ({cue.pitchMin:0.00}) lớn hơn pitchMax ({cue.pitchMax:0.00}).", cue));
                }

                if (cue.minDistance > cue.maxDistance)
                {
                    _issues.Add(new ValidationIssue(
                        IssueSeverity.Warning, "AudioCue", $"'{cue.name}': minDistance > maxDistance",
                        $"minDistance ({cue.minDistance:0.00}) lớn hơn maxDistance ({cue.maxDistance:0.00}).", cue));
                }
            }
        }

        private void ValidatePoolConfigs()
        {
            string[] guids = AssetDatabase.FindAssets("t:PoolConfig");
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                PoolConfig cfg = AssetDatabase.LoadAssetAtPath<PoolConfig>(path);
                if (cfg == null) continue;

                if (cfg.maxSize > 0 && cfg.initialSize > cfg.maxSize)
                {
                    _issues.Add(new ValidationIssue(
                        IssueSeverity.Warning, "PoolConfig", $"'{cfg.name}': initialSize > maxSize",
                        $"initialSize ({cfg.initialSize}) vượt quá maxSize ({cfg.maxSize}); Prewarm sẽ bị kẹp ở maxSize.", cfg));
                }
            }
        }

        private void ValidateDataTables()
        {
            string[] guids = AssetDatabase.FindAssets("t:DataTableAssetBase");
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                DataTableAssetBase table = AssetDatabase.LoadAssetAtPath<DataTableAssetBase>(path);
                if (table == null) continue;

                if (table.RawRowCount == 0)
                {
                    _issues.Add(new ValidationIssue(
                        IssueSeverity.Warning,
                        "DataTable",
                        $"'{table.name}' chưa có dòng dữ liệu",
                        "Bảng dữ liệu đang rỗng (0 dòng).",
                        table));
                    continue;
                }

                IReadOnlyList<string> errors = table.ValidateRows();
                if (errors != null)
                {
                    for (int e = 0; e < errors.Count; e++)
                    {
                        _issues.Add(new ValidationIssue(
                            IssueSeverity.Error,
                            "DataTable",
                            $"'{table.name}': lỗi dữ liệu",
                            errors[e],
                            table));
                    }
                }
            }
        }

        private void ValidateLocalizationTables()
        {
            string[] guids = AssetDatabase.FindAssets("t:LocalizationTableAssetBase");
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                LocalizationTableAssetBase table = AssetDatabase.LoadAssetAtPath<LocalizationTableAssetBase>(path);
                if (table == null) continue;

                if (table.RawEntryCount == 0)
                {
                    _issues.Add(new ValidationIssue(
                        IssueSeverity.Warning,
                        "Localization",
                        $"'{table.name}' ({table.LocaleCode}) chưa có chuỗi dịch",
                        "Bảng localization đang rỗng (0 dòng).",
                        table));
                    continue;
                }

                IReadOnlyList<string> errors = table.ValidateEntries();
                if (errors != null)
                {
                    for (int e = 0; e < errors.Count; e++)
                    {
                        _issues.Add(new ValidationIssue(
                            IssueSeverity.Error,
                            "Localization",
                            $"'{table.name}' ({table.LocaleCode}): lỗi localization",
                            errors[e],
                            table));
                    }
                }
            }
        }

        private void ValidateActiveSceneBootstrap()
        {
#if UNITY_2023_1_OR_NEWER
            FrameworkBootstrap[] bootstraps = UnityEngine.Object.FindObjectsByType<FrameworkBootstrap>(FindObjectsSortMode.None);
#else
            FrameworkBootstrap[] bootstraps = UnityEngine.Object.FindObjectsOfType<FrameworkBootstrap>();
#endif
            if (bootstraps == null || bootstraps.Length == 0)
            {
                _issues.Add(new ValidationIssue(
                    IssueSeverity.Info,
                    "Scene",
                    "Scene hiện tại chưa có FrameworkBootstrap",
                    "Bình thường nếu scene này được load sau scene Startup chứa FrameworkBootstrap.",
                    null));
            }
            else if (bootstraps.Length > 1)
            {
                _issues.Add(new ValidationIssue(
                    IssueSeverity.Warning,
                    "Scene",
                    $"Phát hiện {bootstraps.Length} FrameworkBootstrap trong scene hiện tại",
                    "Đảm bảo bạn chủ ý tạo nhiều scope riêng để tránh trùng AudioListener/Event/UI.",
                    bootstraps[0]));
            }
        }

        private void RenderIssues()
        {
            _kpiStrip.Clear();
            _listHost.Clear();

            int errorCount = 0;
            int warnCount = 0;
            int infoCount = 0;
            for (int i = 0; i < _issues.Count; i++)
            {
                switch (_issues[i].Severity)
                {
                    case IssueSeverity.Error: errorCount++; break;
                    case IssueSeverity.Warning: warnCount++; break;
                    default: infoCount++; break;
                }
            }

            _kpiStrip.Add(_theme.CreateKpiTile("LỖI (ERROR)", errorCount.ToString(), _theme.Rose));
            _kpiStrip.Add(_theme.CreateKpiTile("CẢNH BÁO", warnCount.ToString(), _theme.Amber));
            _kpiStrip.Add(_theme.CreateKpiTile("THÔNG TIN", infoCount.ToString(), _theme.Sky, marginRight: 0f));

            int rendered = 0;
            for (int i = 0; i < _issues.Count; i++)
            {
                ValidationIssue issue = _issues[i];
                if (_filterMode == 1 && issue.Severity != IssueSeverity.Error) continue;
                if (_filterMode == 2 && issue.Severity != IssueSeverity.Warning) continue;
                if (_filterMode == 3 && issue.Severity != IssueSeverity.Info) continue;

                rendered++;
                Color accent = issue.Severity == IssueSeverity.Error
                    ? _theme.Rose
                    : (issue.Severity == IssueSeverity.Warning ? _theme.Amber : _theme.Sky);

                var card = _theme.CreateCard(marginBottom: 6f);
                card.style.borderLeftWidth = 3f;
                card.style.borderLeftColor = accent;

                var topRow = new VisualElement();
                topRow.style.flexDirection = FlexDirection.Row;
                topRow.style.alignItems = Align.Center;
                topRow.style.justifyContent = Justify.SpaceBetween;

                var titleRow = new VisualElement();
                titleRow.style.flexDirection = FlexDirection.Row;
                titleRow.style.alignItems = Align.Center;
                var pill = _theme.CreatePill(issue.Category, accent);
                pill.style.marginRight = 8f;
                titleRow.Add(pill);

                var titleLabel = new Label(issue.Title);
                titleLabel.style.fontSize = 12f;
                titleLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
                titleLabel.style.color = _theme.TextPrimary;
                titleRow.Add(titleLabel);
                topRow.Add(titleRow);

                if (issue.Target != null)
                {
                    UnityEngine.Object target = issue.Target;
                    topRow.Add(_theme.CreateActionButton("Ping", accent, () =>
                    {
                        Selection.activeObject = target;
                        EditorGUIUtility.PingObject(target);
                    }));
                }

                card.Add(topRow);

                var detailLabel = new Label(issue.Detail);
                detailLabel.style.fontSize = 11f;
                detailLabel.style.color = _theme.TextSecondary;
                detailLabel.style.whiteSpace = WhiteSpace.Normal;
                detailLabel.style.marginTop = 4f;
                card.Add(detailLabel);

                _listHost.Add(card);
            }

            if (rendered == 0)
            {
                var okCard = _theme.CreateCard();
                var okLabel = new Label("Không có mục nào trong bộ lọc hiện tại.");
                okLabel.style.fontSize = 12f;
                okLabel.style.color = _theme.Emerald;
                okCard.Add(okLabel);
                _listHost.Add(okCard);
            }
        }
    }
}
#endif
