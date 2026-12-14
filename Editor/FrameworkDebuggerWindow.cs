#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using ZeffStudio.Framework.Addressables;
using ZeffStudio.Framework.Audio;
using ZeffStudio.Framework.Bootstrap;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.Pooling;
using ZeffStudio.Framework.RedDot;
using ZeffStudio.Framework.SceneFlow;

namespace ZeffStudio.Framework.Editor
{
    /// <summary>
    /// Modern UI Toolkit live Play Mode inspection window for Zeff Studio Framework v0.7.0.
    /// Monitors Addressables leases, Pool capacities, Audio playback/ducking, SceneFlow,
    /// UI/Toasts, Time, Input, Data, Sequences, Localization, RedDot, Tweens, and EventBus.
    /// Open via: Window -> Zeff Studio -> Framework Debugger.
    /// </summary>
    public sealed class FrameworkDebuggerWindow : EditorWindow
    {
        private static readonly string[] TabLabels =
        {
            "Addressables",
            "Pooling",
            "Audio",
            "Systems"
        };

        [SerializeField] private int _selectedServiceIndex;
        [SerializeField] private int _selectedTab;
        [SerializeField] private string _searchFilter = string.Empty;

        private FrameworkEditorTheme _theme;
        private ScrollView _scrollView;
        private VisualElement _kpiStrip;
        private VisualElement _contentHost;
        private Label _instanceLabel;
        private Label _statusBadge;
        private readonly List<Button> _tabButtons = new List<Button>();

        private readonly List<AddressablesLeaseDebugInfo> _leaseBuffer = new List<AddressablesLeaseDebugInfo>();
        private readonly List<PoolDebugSnapshot> _poolBuffer = new List<PoolDebugSnapshot>();
        private readonly List<ActiveSfxDebugInfo> _sfxBuffer = new List<ActiveSfxDebugInfo>();
        private readonly List<RedDotNodeDebugInfo> _redDotBuffer = new List<RedDotNodeDebugInfo>();

        [MenuItem("Window/Zeff Studio/Framework Debugger")]
        public static void Open()
        {
            FrameworkDebuggerWindow window = GetWindow<FrameworkDebuggerWindow>(
                utility: false,
                title: "Zeff Debugger",
                focus: true);
            window.minSize = new Vector2(680f, 440f);
            window.Show();
        }

        public void CreateGUI()
        {
            _theme = FrameworkEditorTheme.Current();
            _tabButtons.Clear();

            VisualElement root = rootVisualElement;
            root.Clear();
            root.style.flexDirection = FlexDirection.Column;
            root.style.flexGrow = 1f;
            root.style.backgroundColor = _theme.CanvasBg;

            root.Add(BuildHeader());
            root.Add(BuildToolbar());

            _kpiStrip = new VisualElement();
            _kpiStrip.style.flexDirection = FlexDirection.Row;
            FrameworkEditorTheme.SetPadding(_kpiStrip, 14f, 14f, 10f, 2f);
            root.Add(_kpiStrip);

            _scrollView = new ScrollView(ScrollViewMode.Vertical);
            _scrollView.style.flexGrow = 1f;
            _scrollView.verticalScrollerVisibility = ScrollerVisibility.Auto;
            _scrollView.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            FrameworkEditorTheme.SetPadding(_scrollView, 14f, 14f, 8f, 14f);

            _contentHost = new VisualElement();
            _contentHost.style.flexDirection = FlexDirection.Column;
            _scrollView.contentContainer.Add(_contentHost);
            root.Add(_scrollView);

            RefreshView();
            root.schedule.Execute(() =>
            {
                if (Application.isPlaying)
                {
                    RefreshView();
                }
            }).Every(250);
        }

        private VisualElement BuildHeader()
        {
            var header = new VisualElement();
            header.style.flexDirection = FlexDirection.Row;
            header.style.alignItems = Align.Center;
            header.style.justifyContent = Justify.SpaceBetween;
            header.style.backgroundColor = _theme.SurfaceBg;
            header.style.borderBottomWidth = 1f;
            header.style.borderBottomColor = _theme.Border;
            FrameworkEditorTheme.SetPadding(header, 14f, 14f, 10f, 10f);

            var left = new VisualElement();
            left.style.flexDirection = FlexDirection.Column;

            var titleRow = new VisualElement();
            titleRow.style.flexDirection = FlexDirection.Row;
            titleRow.style.alignItems = Align.Center;

            var title = new Label("Zeff Framework Debugger");
            title.style.fontSize = 15f;
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.color = _theme.TextPrimary;
            title.style.marginRight = 8f;
            titleRow.Add(title);

            _statusBadge = _theme.CreatePill(
                AsyncBackendInfo.IsUniTaskEnabled ? "UniTask Active" : "Task Only",
                AsyncBackendInfo.IsUniTaskEnabled ? _theme.Emerald : _theme.Indigo);
            titleRow.Add(_statusBadge);
            left.Add(titleRow);

            _instanceLabel = new Label("v0.7.0  •  Play Mode Live Diagnostics");
            _instanceLabel.style.fontSize = 11f;
            _instanceLabel.style.color = _theme.TextMuted;
            _instanceLabel.style.marginTop = 2f;
            left.Add(_instanceLabel);
            header.Add(left);

            var right = new VisualElement();
            right.style.flexDirection = FlexDirection.Row;
            right.style.alignItems = Align.Center;
            right.Add(_theme.CreateActionButton("Refresh", _theme.Sky, RefreshView));
            right.Add(_theme.CreateActionButton("Validator", _theme.Violet, FrameworkValidatorWindow.Open));
            right.Add(_theme.CreateActionButton("Guide", _theme.Indigo, FrameworkWelcomeWindow.Open));
            header.Add(right);

            return header;
        }

        private VisualElement BuildToolbar()
        {
            var bar = new VisualElement();
            bar.style.flexDirection = FlexDirection.Row;
            bar.style.alignItems = Align.Center;
            bar.style.justifyContent = Justify.SpaceBetween;
            bar.style.backgroundColor = _theme.SurfaceBg;
            bar.style.borderBottomWidth = 1f;
            bar.style.borderBottomColor = _theme.Border;
            FrameworkEditorTheme.SetPadding(bar, 14f, 14f, 7f, 7f);

            var tabs = new VisualElement();
            tabs.style.flexDirection = FlexDirection.Row;
            tabs.style.alignItems = Align.Center;

            for (int i = 0; i < TabLabels.Length; i++)
            {
                int index = i;
                var btn = new Button(() =>
                {
                    _selectedTab = index;
                    UpdateTabButtonStyles();
                    RefreshView();
                })
                {
                    text = TabLabels[i]
                };
                btn.style.backgroundImage = StyleKeyword.None;
                btn.style.fontSize = 11.5f;
                btn.style.unityFontStyleAndWeight = FontStyle.Bold;
                FrameworkEditorTheme.SetPadding(btn, 12f, 12f, 5f, 5f);
                FrameworkEditorTheme.SetRadius(btn, 6f);
                btn.style.marginRight = 5f;
                _tabButtons.Add(btn);
                tabs.Add(btn);
            }

            UpdateTabButtonStyles();
            bar.Add(tabs);

            var search = new TextField();
            search.label = string.Empty;
            search.value = _searchFilter;
            search.tooltip = "Lọc theo key, tên pool hoặc tên AudioClip...";
            search.style.width = 210f;
            search.RegisterValueChangedCallback(evt =>
            {
                _searchFilter = evt.newValue ?? string.Empty;
                RefreshView();
            });
            bar.Add(search);

            return bar;
        }

        private void UpdateTabButtonStyles()
        {
            for (int i = 0; i < _tabButtons.Count; i++)
            {
                bool active = i == _selectedTab;
                Button btn = _tabButtons[i];
                Color accent = AccentForTab(i);
                btn.style.backgroundColor = active ? FrameworkEditorTheme.WithAlpha(accent, _theme.IsDark ? 0.22f : 0.14f) : Color.clear;
                btn.style.color = active ? accent : _theme.TextSecondary;
                FrameworkEditorTheme.SetBorder(btn, 1f, active ? FrameworkEditorTheme.WithAlpha(accent, 0.45f) : Color.clear);
            }
        }

        private Color AccentForTab(int tab)
        {
            switch (tab)
            {
                case 0: return _theme.Sky;
                case 1: return _theme.Emerald;
                case 2: return _theme.Amber;
                default: return _theme.Violet;
            }
        }

        private void RefreshView()
        {
            if (_contentHost == null || _kpiStrip == null)
            {
                return;
            }

            _kpiStrip.Clear();
            _contentHost.Clear();

            IReadOnlyList<FrameworkServices> instances = FrameworkDebugRegistry.Instances;
            if (instances.Count == 0)
            {
                _instanceLabel.text = "Chưa có FrameworkServices đang hoạt động";
                VisualElement empty = _theme.CreateCard();
                var title = new Label(Application.isPlaying
                    ? "Không tìm thấy FrameworkServices trong scene"
                    : "Hãy nhấn Play để theo dõi dữ liệu trực tiếp");
                title.style.fontSize = 13f;
                title.style.unityFontStyleAndWeight = FontStyle.Bold;
                title.style.color = _theme.TextPrimary;

                var desc = new Label(Application.isPlaying
                    ? "Thêm component FrameworkBootstrap vào scene khởi động hoặc khởi tạo new FrameworkServices(...) trong DI container."
                    : "Trong chế độ Edit Mode bạn có thể mở Framework Validator để kiểm tra cấu hình AudioMixer, AudioCue và PoolConfig.");
                desc.style.fontSize = 11.5f;
                desc.style.color = _theme.TextSecondary;
                desc.style.whiteSpace = WhiteSpace.Normal;
                desc.style.marginTop = 4f;

                empty.Add(title);
                empty.Add(desc);
                _contentHost.Add(empty);
                return;
            }

            if (_selectedServiceIndex >= instances.Count)
            {
                _selectedServiceIndex = 0;
            }

            FrameworkServices services = instances[_selectedServiceIndex];
            _instanceLabel.text = $"Instance: {services.InstanceName} ({_selectedServiceIndex + 1}/{instances.Count})  •  {AsyncBackendInfo.Summary}";

            // Instance switcher when multiple roots exist
            if (instances.Count > 1)
            {
                var switcherRow = new VisualElement();
                switcherRow.style.flexDirection = FlexDirection.Row;
                switcherRow.style.marginBottom = 8f;
                for (int i = 0; i < instances.Count; i++)
                {
                    int idx = i;
                    bool isCurrent = idx == _selectedServiceIndex;
                    switcherRow.Add(_theme.CreateActionButton(
                        $"{instances[i].InstanceName} (#{i + 1})",
                        _theme.Indigo,
                        () => { _selectedServiceIndex = idx; RefreshView(); },
                        filled: isCurrent));
                }

                _contentHost.Add(switcherRow);
            }

            // KPI Strip
            _kpiStrip.Add(_theme.CreateKpiTile("LEASES", services.Addressables.ActiveTotalLeaseCount.ToString(), _theme.Sky));
            _kpiStrip.Add(_theme.CreateKpiTile("POOLS", services.Pools.PoolCount.ToString(), _theme.Emerald));
            _kpiStrip.Add(_theme.CreateKpiTile("SFX ACTIVE", services.Audio.Sfx.ActivePlaybackCount.ToString(), _theme.Amber));
            _kpiStrip.Add(_theme.CreateKpiTile("UI VIEWS", services.UI.ActiveViewCount.ToString(), _theme.Violet));
            _kpiStrip.Add(_theme.CreateKpiTile("TIMERS", services.Time.Timers.ActiveTimerCount.ToString(), _theme.Indigo, marginRight: 0f));

            switch (_selectedTab)
            {
                case 0:
                    BuildAddressablesView(services.Addressables);
                    break;
                case 1:
                    BuildPoolingView(services.Pools);
                    break;
                case 2:
                    BuildAudioView(services.Audio);
                    break;
                default:
                    BuildSystemsView(services);
                    break;
            }
        }

        private void BuildAddressablesView(AddressablesAssetLoader loader)
        {
            var topCard = _theme.CreateCard();
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.justifyContent = Justify.SpaceBetween;

            var summary = new Label(
                $"Assets: {loader.ActiveAssetLeaseCount}   •   Instances: {loader.ActiveInstanceLeaseCount}   •   In-Flight: {loader.InFlightOperationCount}");
            summary.style.fontSize = 12f;
            summary.style.unityFontStyleAndWeight = FontStyle.Bold;
            summary.style.color = _theme.TextPrimary;
            row.Add(summary);

            row.Add(_theme.CreateActionButton("Release All Leases", _theme.Rose, () =>
            {
                loader.ReleaseAll();
                RefreshView();
            }));
            topCard.Add(row);

            if (loader.ActiveTotalLeaseCount >= 200)
            {
                var warn = new Label("⚠ Số lượng lease đang giữ khá cao (>= 200). Kiểm tra khả năng quên Release() hoặc LeaseBag.Dispose().");
                warn.style.color = _theme.Amber;
                warn.style.fontSize = 11f;
                warn.style.whiteSpace = WhiteSpace.Normal;
                warn.style.marginTop = 6f;
                topCard.Add(warn);
            }

            _contentHost.Add(topCard);

            loader.CopyActiveLeasesDebugInfo(_leaseBuffer);
            int shown = 0;
            for (int i = 0; i < _leaseBuffer.Count; i++)
            {
                AddressablesLeaseDebugInfo item = _leaseBuffer[i];
                if (!MatchesFilter(item.KeyDescription) && !MatchesFilter(item.AssetTypeName))
                {
                    continue;
                }

                shown++;
                var card = _theme.CreateCard(marginBottom: 5f);
                FrameworkEditorTheme.SetPadding(card, 12f, 12f, 8f, 8f);
                var line = new VisualElement();
                line.style.flexDirection = FlexDirection.Row;
                line.style.alignItems = Align.Center;

                var idLabel = new Label($"#{item.LeaseId}");
                idLabel.style.width = 42f;
                idLabel.style.fontSize = 11f;
                idLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
                idLabel.style.color = _theme.TextMuted;
                line.Add(idLabel);

                var kindPill = _theme.CreatePill(item.Kind.ToString(), item.Kind == AddressablesLeaseKind.Instance ? _theme.Violet : _theme.Sky);
                kindPill.style.marginRight = 8f;
                line.Add(kindPill);

                var keyLabel = new Label($"{item.KeyDescription}  ({item.AssetTypeName})");
                keyLabel.style.flexGrow = 1f;
                keyLabel.style.fontSize = 11.5f;
                keyLabel.style.color = _theme.TextPrimary;
                keyLabel.style.whiteSpace = WhiteSpace.Normal;
                line.Add(keyLabel);

                line.Add(_theme.CreatePill(item.IsValid ? "Valid" : "Destroyed", item.IsValid ? _theme.Emerald : _theme.Rose));
                card.Add(line);
                _contentHost.Add(card);
            }

            if (shown == 0)
            {
                AddEmptyHint("Không có Addressables lease nào khớp bộ lọc.");
            }
        }

        private void BuildPoolingView(PoolRegistry registry)
        {
            registry.CopyDebugSnapshots(_poolBuffer);
            int shown = 0;

            for (int i = 0; i < _poolBuffer.Count; i++)
            {
                PoolDebugSnapshot pool = _poolBuffer[i];
                if (!MatchesFilter(pool.PoolName) && !MatchesFilter(pool.ItemTypeName))
                {
                    continue;
                }

                shown++;
                var card = _theme.CreateCard();

                var header = new VisualElement();
                header.style.flexDirection = FlexDirection.Row;
                header.style.alignItems = Align.Center;
                header.style.justifyContent = Justify.SpaceBetween;

                var title = new Label($"{pool.PoolName}  ({pool.ItemTypeName})");
                title.style.fontSize = 12.5f;
                title.style.unityFontStyleAndWeight = FontStyle.Bold;
                title.style.color = _theme.TextPrimary;
                header.Add(title);

                var badges = new VisualElement();
                badges.style.flexDirection = FlexDirection.Row;
                if (pool.HoldsAddressablesResource)
                {
                    var addrPill = _theme.CreatePill("Addressables Lease", _theme.Sky);
                    addrPill.style.marginRight = 5f;
                    badges.Add(addrPill);
                }

                badges.Add(_theme.CreatePill(pool.IsDisposed ? "Disposed" : "Active", pool.IsDisposed ? _theme.Rose : _theme.Emerald));
                header.Add(badges);
                card.Add(header);

                var stats = new Label(
                    $"Active: {pool.ActiveCount}   •   Idle: {pool.IdleCount}   •   Created: {pool.TotalCreatedCount}   •   Max: {(pool.MaxSize == 0 ? "Unlimited" : pool.MaxSize.ToString())}");
                stats.style.fontSize = 11f;
                stats.style.color = _theme.TextSecondary;
                stats.style.marginTop = 5f;
                card.Add(stats);

                // Capacity bar
                int denom = pool.MaxSize > 0 ? pool.MaxSize : Math.Max(1, pool.ActiveCount + pool.IdleCount);
                float activeRatio = Mathf.Clamp01((float)pool.ActiveCount / denom);
                float idleRatio = Mathf.Clamp01((float)pool.IdleCount / denom);

                var track = new VisualElement();
                track.style.flexDirection = FlexDirection.Row;
                track.style.height = 7f;
                track.style.marginTop = 7f;
                track.style.backgroundColor = _theme.SubtleBg;
                track.style.overflow = Overflow.Hidden;
                FrameworkEditorTheme.SetRadius(track, 4f);

                var activeFill = new VisualElement();
                activeFill.style.flexGrow = activeRatio;
                activeFill.style.backgroundColor = _theme.Amber;
                track.Add(activeFill);

                var idleFill = new VisualElement();
                idleFill.style.flexGrow = idleRatio;
                idleFill.style.backgroundColor = _theme.Emerald;
                track.Add(idleFill);

                var remFill = new VisualElement();
                remFill.style.flexGrow = Mathf.Max(0f, 1f - activeRatio - idleRatio);
                track.Add(remFill);

                card.Add(track);
                _contentHost.Add(card);
            }

            if (shown == 0)
            {
                AddEmptyHint("Chưa có pool nào được đăng ký (hoặc khớp bộ lọc).");
            }
        }

        private void BuildAudioView(AudioService audio)
        {
            AudioVolumeController vol = audio.Volume;
            var volCard = _theme.CreateCard();
            var volHeader = new Label("Volume & Mute");
            volHeader.style.fontSize = 12.5f;
            volHeader.style.unityFontStyleAndWeight = FontStyle.Bold;
            volHeader.style.color = _theme.TextPrimary;
            volHeader.style.marginBottom = 6f;
            volCard.Add(volHeader);

            volCard.Add(CreateVolumeRow("Master", vol.MasterVolume, vol.MasterMuted, vol.SetMasterVolume, vol.SetMasterMuted));
            volCard.Add(CreateVolumeRow("Music", vol.MusicVolume, vol.MusicMuted, vol.SetMusicVolume, vol.SetMusicMuted));
            volCard.Add(CreateVolumeRow("SFX", vol.SfxVolume, vol.SfxMuted, vol.SetSfxVolume, vol.SetSfxMuted));
            _contentHost.Add(volCard);

            var musicCard = _theme.CreateCard();
            var musicRow = new VisualElement();
            musicRow.style.flexDirection = FlexDirection.Row;
            musicRow.style.alignItems = Align.Center;
            musicRow.style.justifyContent = Justify.SpaceBetween;
            var musicInfo = new Label(
                $"Music: {(string.IsNullOrEmpty(audio.Music.CurrentClipName) ? "<None>" : audio.Music.CurrentClipName)}   •   Playing: {audio.Music.IsPlaying}   •   Duck: {audio.Music.CurrentDuckMultiplier:0.00}x   •   Leases: {audio.Music.ActiveClipLeaseCount}");
            musicInfo.style.fontSize = 11.5f;
            musicInfo.style.color = _theme.TextPrimary;
            musicInfo.style.whiteSpace = WhiteSpace.Normal;
            musicInfo.style.flexShrink = 1f;
            musicRow.Add(musicInfo);
            musicRow.Add(_theme.CreateActionButton("Stop Music", _theme.Rose, () =>
            {
                audio.Music.Stop(0.25f);
                RefreshView();
            }));
            musicCard.Add(musicRow);
            _contentHost.Add(musicCard);

            var sfxCard = _theme.CreateCard();
            var sfxHeader = new VisualElement();
            sfxHeader.style.flexDirection = FlexDirection.Row;
            sfxHeader.style.alignItems = Align.Center;
            sfxHeader.style.justifyContent = Justify.SpaceBetween;
            var sfxTitle = new Label(
                $"SFX Playbacks: {audio.Sfx.ActivePlaybackCount}   •   Clip Leases: {audio.Sfx.ActiveClipLeaseCount}   •   Sources: {audio.Sfx.PooledActiveSourceCount} active / {audio.Sfx.PooledIdleSourceCount} idle");
            sfxTitle.style.fontSize = 11.5f;
            sfxTitle.style.unityFontStyleAndWeight = FontStyle.Bold;
            sfxTitle.style.color = _theme.TextPrimary;
            sfxTitle.style.whiteSpace = WhiteSpace.Normal;
            sfxTitle.style.flexShrink = 1f;
            sfxHeader.Add(sfxTitle);
            sfxHeader.Add(_theme.CreateActionButton("Stop All SFX", _theme.Rose, () =>
            {
                audio.Sfx.StopAll();
                RefreshView();
            }));
            sfxCard.Add(sfxHeader);

            audio.Sfx.CopyActiveDebugInfo(_sfxBuffer);
            for (int i = 0; i < _sfxBuffer.Count; i++)
            {
                ActiveSfxDebugInfo pb = _sfxBuffer[i];
                if (!MatchesFilter(pb.ClipName))
                {
                    continue;
                }

                var pbLabel = new Label($"• #{pb.PlaybackId}  '{pb.ClipName}'  |  Loop: {pb.IsLooping}  |  Paused: {pb.IsPaused}  |  Lease: {pb.OwnsAddressablesLease}");
                pbLabel.style.fontSize = 11f;
                pbLabel.style.color = _theme.TextSecondary;
                pbLabel.style.marginTop = 4f;
                sfxCard.Add(pbLabel);
            }

            _contentHost.Add(sfxCard);
        }

        private void BuildSystemsView(FrameworkServices services)
        {
            // SceneFlow
            var sceneCard = _theme.CreateCard();
            var sceneTitle = new Label($"SceneFlow   •   Active Leases: {services.SceneFlow.ActiveLeaseCount}   •   Transitioning: {services.SceneFlow.IsTransitioning}");
            sceneTitle.style.fontSize = 12f;
            sceneTitle.style.unityFontStyleAndWeight = FontStyle.Bold;
            sceneTitle.style.color = _theme.TextPrimary;
            sceneCard.Add(sceneTitle);

            for (int i = 0; i < services.SceneFlow.ActiveLeases.Count; i++)
            {
                SceneLease lease = services.SceneFlow.ActiveLeases[i];
                var item = new Label($"• #{lease.LeaseId}  '{lease.KeyDescription}'  ({lease.Backend}, {lease.LoadMode})");
                item.style.fontSize = 11f;
                item.style.color = _theme.TextSecondary;
                item.style.marginTop = 4f;
                sceneCard.Add(item);
            }

            _contentHost.Add(sceneCard);

            // UI Manager & Toasts
            var uiCard = _theme.CreateCard();
            var uiRow = new VisualElement();
            uiRow.style.flexDirection = FlexDirection.Row;
            uiRow.style.alignItems = Align.Center;
            uiRow.style.justifyContent = Justify.SpaceBetween;
            var uiTitle = new Label(
                $"UI Manager   •   Active: {services.UI.ActiveViewCount}   •   Pooled: {services.UI.CachedViewCount}   •   Toasts: {services.UI.Toasts.ActiveToastCount} (+{services.UI.Toasts.QueuedToastCount} queued)   •   Locked: {services.UI.IsInputLocked}");
            uiTitle.style.fontSize = 12f;
            uiTitle.style.unityFontStyleAndWeight = FontStyle.Bold;
            uiTitle.style.color = _theme.TextPrimary;
            uiTitle.style.whiteSpace = WhiteSpace.Normal;
            uiTitle.style.flexShrink = 1f;
            uiRow.Add(uiTitle);

            var uiBtns = new VisualElement();
            uiBtns.style.flexDirection = FlexDirection.Row;
            uiBtns.Add(_theme.CreateActionButton("Dismiss Toasts", _theme.Sky, () =>
            {
                services.UI.Toasts.DismissAll();
                RefreshView();
            }));
            uiBtns.Add(_theme.CreateActionButton("Clear UI Cache", _theme.Amber, () =>
            {
                services.UI.ClearCachedViews();
                RefreshView();
            }));
            uiRow.Add(uiBtns);
            uiCard.Add(uiRow);
            _contentHost.Add(uiCard);

            // Time & Timers
            var timeCard = _theme.CreateCard();
            var timeRow = new VisualElement();
            timeRow.style.flexDirection = FlexDirection.Row;
            timeRow.style.alignItems = Align.Center;
            timeRow.style.justifyContent = Justify.SpaceBetween;
            var timeTitle = new Label(
                $"Time   •   Scale: {services.Time.Scale.EffectiveTimeScale:0.00}x   •   Paused: {services.Time.Scale.IsPaused} ({services.Time.Scale.ActivePauseCount} lease)   •   Timers: {services.Time.Timers.ActiveTimerCount}");
            timeTitle.style.fontSize = 12f;
            timeTitle.style.unityFontStyleAndWeight = FontStyle.Bold;
            timeTitle.style.color = _theme.TextPrimary;
            timeTitle.style.whiteSpace = WhiteSpace.Normal;
            timeTitle.style.flexShrink = 1f;
            timeRow.Add(timeTitle);

            var timeBtns = new VisualElement();
            timeBtns.style.flexDirection = FlexDirection.Row;
            timeBtns.Add(_theme.CreateActionButton("Reset Time", _theme.Sky, () =>
            {
                services.Time.Scale.Reset();
                RefreshView();
            }));
            timeBtns.Add(_theme.CreateActionButton("Cancel Timers", _theme.Rose, () =>
            {
                services.Time.Timers.CancelAll();
                RefreshView();
            }));
            timeRow.Add(timeBtns);
            timeCard.Add(timeRow);
            _contentHost.Add(timeCard);

            // Messaging
            var msgCard = _theme.CreateCard();
            var msgRow = new VisualElement();
            msgRow.style.flexDirection = FlexDirection.Row;
            msgRow.style.alignItems = Align.Center;
            msgRow.style.justifyContent = Justify.SpaceBetween;
            var msgTitle = new Label($"EventBus   •   Total Subscribers: {services.Events.TotalSubscriberCount}");
            msgTitle.style.fontSize = 12f;
            msgTitle.style.unityFontStyleAndWeight = FontStyle.Bold;
            msgTitle.style.color = _theme.TextPrimary;
            msgRow.Add(msgTitle);
            msgRow.Add(_theme.CreateActionButton("Clear Events", _theme.Rose, () =>
            {
                services.Events.ClearAll();
                RefreshView();
            }));
            msgCard.Add(msgRow);
            _contentHost.Add(msgCard);

            // Input Context
            var inputCard = _theme.CreateCard();
            var inputRow = new VisualElement();
            inputRow.style.flexDirection = FlexDirection.Row;
            inputRow.style.alignItems = Align.Center;
            inputRow.style.justifyContent = Justify.SpaceBetween;
            var inputTitle = new Label(
                $"Input   •   Channels: {services.Input.CurrentChannels}   •   Contexts: {services.Input.ActiveContextLeaseCount}   •   Blocks: {services.Input.ActiveBlockLeaseCount}");
            inputTitle.style.fontSize = 12f;
            inputTitle.style.unityFontStyleAndWeight = FontStyle.Bold;
            inputTitle.style.color = _theme.TextPrimary;
            inputTitle.style.whiteSpace = WhiteSpace.Normal;
            inputTitle.style.flexShrink = 1f;
            inputRow.Add(inputTitle);
            inputRow.Add(_theme.CreateActionButton("Reset Input", _theme.Sky, () =>
            {
                services.Input.Reset();
                RefreshView();
            }));
            inputCard.Add(inputRow);
            _contentHost.Add(inputCard);

            // Data Registry
            var dataCard = _theme.CreateCard();
            var dataRow = new VisualElement();
            dataRow.style.flexDirection = FlexDirection.Row;
            dataRow.style.alignItems = Align.Center;
            dataRow.style.justifyContent = Justify.SpaceBetween;
            var dataTitle = new Label(
                $"Data Registry   •   Tables: {services.Data.LoadedTableCount}   •   Owned Leases: {services.Data.OwnedLeaseCount}");
            dataTitle.style.fontSize = 12f;
            dataTitle.style.unityFontStyleAndWeight = FontStyle.Bold;
            dataTitle.style.color = _theme.TextPrimary;
            dataTitle.style.whiteSpace = WhiteSpace.Normal;
            dataTitle.style.flexShrink = 1f;
            dataRow.Add(dataTitle);
            dataRow.Add(_theme.CreateActionButton("Unload Tables", _theme.Amber, () =>
            {
                services.Data.UnloadAll();
                RefreshView();
            }));
            dataCard.Add(dataRow);
            _contentHost.Add(dataCard);

            // Command Queue / Sequences
            var seqCard = _theme.CreateCard();
            var seqRow = new VisualElement();
            seqRow.style.flexDirection = FlexDirection.Row;
            seqRow.style.alignItems = Align.Center;
            seqRow.style.justifyContent = Justify.SpaceBetween;
            string currentStep = string.IsNullOrEmpty(services.Sequences.CurrentStepName) ? "Idle" : services.Sequences.CurrentStepName;
            var seqTitle = new Label(
                $"Sequences   •   Running: {services.Sequences.IsRunning} ({currentStep})   •   Pending: {services.Sequences.PendingCount}   •   Paused: {services.Sequences.IsPaused}");
            seqTitle.style.fontSize = 12f;
            seqTitle.style.unityFontStyleAndWeight = FontStyle.Bold;
            seqTitle.style.color = _theme.TextPrimary;
            seqTitle.style.whiteSpace = WhiteSpace.Normal;
            seqTitle.style.flexShrink = 1f;
            seqRow.Add(seqTitle);

            var seqBtns = new VisualElement();
            seqBtns.style.flexDirection = FlexDirection.Row;
            seqBtns.Add(_theme.CreateActionButton(
                services.Sequences.IsPaused ? "Resume" : "Pause",
                services.Sequences.IsPaused ? _theme.Emerald : _theme.Amber,
                () =>
                {
                    services.Sequences.IsPaused = !services.Sequences.IsPaused;
                    RefreshView();
                }));
            seqBtns.Add(_theme.CreateActionButton("Cancel Queue", _theme.Rose, () =>
            {
                services.Sequences.CancelAll();
                RefreshView();
            }));
            seqRow.Add(seqBtns);
            seqCard.Add(seqRow);
            _contentHost.Add(seqCard);

            // Localization
            var locCard = _theme.CreateCard();
            var locRow = new VisualElement();
            locRow.style.flexDirection = FlexDirection.Row;
            locRow.style.alignItems = Align.Center;
            locRow.style.justifyContent = Justify.SpaceBetween;
            string activeLocale = string.IsNullOrEmpty(services.Localization.ActiveLocaleCode) ? "None" : services.Localization.ActiveLocaleCode;
            string fallbackLocale = string.IsNullOrEmpty(services.Localization.FallbackLocaleCode) ? "None" : services.Localization.FallbackLocaleCode;
            var locTitle = new Label(
                $"Localization   •   Locale: {activeLocale} ({services.Localization.ActiveEntryCount} keys)   •   Fallback: {fallbackLocale}   •   Leases: {services.Localization.OwnedLeaseCount}");
            locTitle.style.fontSize = 12f;
            locTitle.style.unityFontStyleAndWeight = FontStyle.Bold;
            locTitle.style.color = _theme.TextPrimary;
            locTitle.style.whiteSpace = WhiteSpace.Normal;
            locTitle.style.flexShrink = 1f;
            locRow.Add(locTitle);
            locRow.Add(_theme.CreateActionButton("Unload Locales", _theme.Amber, () =>
            {
                services.Localization.UnloadAll();
                RefreshView();
            }));
            locCard.Add(locRow);
            _contentHost.Add(locCard);

            // Red Dot Tree
            services.RedDot.CopyActiveNodesDebugInfo(_redDotBuffer);
            var redCard = _theme.CreateCard();
            var redRow = new VisualElement();
            redRow.style.flexDirection = FlexDirection.Row;
            redRow.style.alignItems = Align.Center;
            redRow.style.justifyContent = Justify.SpaceBetween;
            var redTitle = new Label(
                $"Red Dot Tree   •   Active Badges: {services.RedDot.ActiveBadgeNodeCount}/{services.RedDot.NodeCount}   •   Listeners: {services.RedDot.TotalListenerCount}");
            redTitle.style.fontSize = 12f;
            redTitle.style.unityFontStyleAndWeight = FontStyle.Bold;
            redTitle.style.color = _theme.TextPrimary;
            redTitle.style.whiteSpace = WhiteSpace.Normal;
            redTitle.style.flexShrink = 1f;
            redRow.Add(redTitle);
            redRow.Add(_theme.CreateActionButton("Clear Badges", _theme.Rose, () =>
            {
                services.RedDot.ClearAll();
                RefreshView();
            }));
            redCard.Add(redRow);
            if (_redDotBuffer.Count > 0)
            {
                int previewCount = Math.Min(5, _redDotBuffer.Count);
                var previewItems = new List<string>(previewCount);
                for (int i = 0; i < previewCount; i++)
                {
                    previewItems.Add($"{_redDotBuffer[i].Path}={_redDotBuffer[i].TotalCount}");
                }

                var redSub = new Label(string.Join("   |   ", previewItems));
                redSub.style.fontSize = 11f;
                redSub.style.color = _theme.TextMuted;
                redSub.style.marginTop = 4f;
                redSub.style.whiteSpace = WhiteSpace.Normal;
                redCard.Add(redSub);
            }
            _contentHost.Add(redCard);

            // Tweening
            var tweenCard = _theme.CreateCard();
            var tweenRow = new VisualElement();
            tweenRow.style.flexDirection = FlexDirection.Row;
            tweenRow.style.alignItems = Align.Center;
            tweenRow.style.justifyContent = Justify.SpaceBetween;
            var tweenTitle = new Label($"Tweening   •   Active Tweens: {services.Tweens.ActiveTweenCount}");
            tweenTitle.style.fontSize = 12f;
            tweenTitle.style.unityFontStyleAndWeight = FontStyle.Bold;
            tweenTitle.style.color = _theme.TextPrimary;
            tweenRow.Add(tweenTitle);
            tweenRow.Add(_theme.CreateActionButton("Cancel Tweens", _theme.Rose, () =>
            {
                services.Tweens.CancelAll();
                RefreshView();
            }));
            tweenCard.Add(tweenRow);
            _contentHost.Add(tweenCard);

            // Music Playlist
            var playlistCard = _theme.CreateCard();
            var playlistRow = new VisualElement();
            playlistRow.style.flexDirection = FlexDirection.Row;
            playlistRow.style.alignItems = Align.Center;
            playlistRow.style.justifyContent = Justify.SpaceBetween;
            var plTitle = new Label(
                $"Audio Playlist   •   Tracks: {services.Audio.Playlist.EntryCount}   •   Current: {(services.Audio.Playlist.IsActive ? services.Audio.Playlist.CurrentTrackName : "<Idle>")}   •   Order: {services.Audio.Playlist.Order}");
            plTitle.style.fontSize = 12f;
            plTitle.style.unityFontStyleAndWeight = FontStyle.Bold;
            plTitle.style.color = _theme.TextPrimary;
            plTitle.style.whiteSpace = WhiteSpace.Normal;
            plTitle.style.flexShrink = 1f;
            playlistRow.Add(plTitle);
            playlistRow.Add(_theme.CreateActionButton("Next Track", _theme.Sky, () =>
            {
                _ = services.Audio.Playlist.NextAsync();
                RefreshView();
            }));
            playlistCard.Add(playlistRow);
            _contentHost.Add(playlistCard);

            // Networking (HTTP & TextureLease)
            var netCard = _theme.CreateCard();
            var netRow = new VisualElement();
            netRow.style.flexDirection = FlexDirection.Row;
            netRow.style.alignItems = Align.Center;
            netRow.style.justifyContent = Justify.SpaceBetween;
            var netTitle = new Label(
                $"Networking   •   In-Flight: {services.Network.InFlightRequestCount}   •   Texture Leases: {services.Network.ActiveTextureLeaseCount}   •   Cached: {services.Network.CachedTextureCount}");
            netTitle.style.fontSize = 12f;
            netTitle.style.unityFontStyleAndWeight = FontStyle.Bold;
            netTitle.style.color = _theme.TextPrimary;
            netTitle.style.whiteSpace = WhiteSpace.Normal;
            netTitle.style.flexShrink = 1f;
            netRow.Add(netTitle);
            netRow.Add(_theme.CreateActionButton("Clear Unused", _theme.Amber, () =>
            {
                services.Network.ClearUnusedTextureCache();
                RefreshView();
            }));
            netCard.Add(netRow);
            _contentHost.Add(netCard);

            // Analytics & Breadcrumbs
            var analyticsCard = _theme.CreateCard();
            var anRow = new VisualElement();
            anRow.style.flexDirection = FlexDirection.Row;
            anRow.style.alignItems = Align.Center;
            anRow.style.justifyContent = Justify.SpaceBetween;
            var anTitle = new Label(
                $"Analytics   •   Queued: {services.Analytics.QueuedEventCount}   •   Breadcrumbs: {services.Analytics.BreadcrumbCount}   •   Providers: {services.Analytics.ProviderCount}   •   Consent: {services.Analytics.IsConsentGranted}");
            anTitle.style.fontSize = 12f;
            anTitle.style.unityFontStyleAndWeight = FontStyle.Bold;
            anTitle.style.color = _theme.TextPrimary;
            anTitle.style.whiteSpace = WhiteSpace.Normal;
            anTitle.style.flexShrink = 1f;
            anRow.Add(anTitle);
            anRow.Add(_theme.CreateActionButton("Flush Queue", _theme.Emerald, () =>
            {
                services.Analytics.Flush();
                RefreshView();
            }));
            analyticsCard.Add(anRow);
            _contentHost.Add(analyticsCard);

            // In-Game Diagnostics Overlay
            var diagCard = _theme.CreateCard();
            var diagRow = new VisualElement();
            diagRow.style.flexDirection = FlexDirection.Row;
            diagRow.style.alignItems = Align.Center;
            diagRow.style.justifyContent = Justify.SpaceBetween;
            var diagTitle = new Label(
                $"Diagnostics   •   {services.Diagnostics.AverageFps:0.0} FPS ({services.Diagnostics.AverageFrameMs:0.0} ms)   •   Heap: {services.Diagnostics.ManagedMemoryMb:0.0} MB   •   Logs: {services.Diagnostics.LogBuffer.Count}");
            diagTitle.style.fontSize = 12f;
            diagTitle.style.unityFontStyleAndWeight = FontStyle.Bold;
            diagTitle.style.color = _theme.TextPrimary;
            diagTitle.style.whiteSpace = WhiteSpace.Normal;
            diagTitle.style.flexShrink = 1f;
            diagRow.Add(diagTitle);
            diagRow.Add(_theme.CreateActionButton(services.Diagnostics.IsVisible ? "Hide Overlay" : "Show Overlay", _theme.Violet, () =>
            {
                services.Diagnostics.Toggle();
                RefreshView();
            }));
            diagCard.Add(diagRow);
            _contentHost.Add(diagCard);
        }

        private VisualElement CreateVolumeRow(
            string label,
            float value,
            bool muted,
            Action<float> onValue,
            Action<bool> onMute)
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.marginBottom = 5f;

            var nameLabel = new Label(label);
            nameLabel.style.width = 56f;
            nameLabel.style.fontSize = 11.5f;
            nameLabel.style.color = _theme.TextSecondary;
            row.Add(nameLabel);

            var slider = new Slider(0f, 1f);
            slider.SetValueWithoutNotify(value);
            slider.style.flexGrow = 1f;
            slider.style.marginRight = 10f;
            slider.RegisterValueChangedCallback(evt => onValue(evt.newValue));
            row.Add(slider);

            var pct = new Label($"{Mathf.RoundToInt(value * 100f)}%");
            pct.style.width = 40f;
            pct.style.fontSize = 11f;
            pct.style.color = _theme.TextMuted;
            row.Add(pct);

            var toggle = new Toggle();
            toggle.text = "Mute";
            toggle.SetValueWithoutNotify(muted);
            toggle.RegisterValueChangedCallback(evt => onMute(evt.newValue));
            row.Add(toggle);

            return row;
        }

        private void AddEmptyHint(string message)
        {
            var card = _theme.CreateCard();
            var label = new Label(message);
            label.style.fontSize = 11.5f;
            label.style.color = _theme.TextMuted;
            card.Add(label);
            _contentHost.Add(card);
        }

        private bool MatchesFilter(string value)
        {
            if (string.IsNullOrWhiteSpace(_searchFilter))
            {
                return true;
            }

            return !string.IsNullOrEmpty(value)
                && value.IndexOf(_searchFilter, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
#endif
