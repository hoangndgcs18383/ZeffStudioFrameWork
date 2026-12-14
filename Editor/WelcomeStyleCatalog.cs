#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace ZeffStudio.Framework.Editor
{
    public enum WelcomeStyleId
    {
        UnityNativePro = 0,
        NotionCalmDocs = 1,
        StepByStepWizard = 2,
        BentoDashboard = 3,
        WarmEditorialPaper = 4,
        LinearPrecision = 5,
        CheatSheetAccordions = 6,
        StripeSplitDocsCode = 7,
        BlueprintArchitecture = 8,
        MinimalMonoDev = 9
    }

    internal readonly struct WelcomeStyleMeta
    {
        public readonly WelcomeStyleId Id;
        public readonly string Code;
        public readonly string Name;
        public readonly string ShortName;
        public readonly string Tagline;

        public WelcomeStyleMeta(WelcomeStyleId id, string code, string name, string shortName, string tagline)
        {
            Id = id;
            Code = code;
            Name = name;
            ShortName = shortName;
            Tagline = tagline;
        }
    }

    internal readonly struct WelcomePalette
    {
        public readonly bool IsDark;
        public readonly Color CanvasBg;
        public readonly Color SurfaceBg;
        public readonly Color CardBg;
        public readonly Color Line;
        public readonly Color Text;
        public readonly Color SubText;
        public readonly Color Accent;
        public readonly Color CodeBg;
        public readonly Color CodeText;
        public readonly Color Positive;
        public readonly Color Warning;

        public WelcomePalette(
            bool isDark,
            Color canvasBg,
            Color surfaceBg,
            Color cardBg,
            Color line,
            Color text,
            Color subText,
            Color accent,
            Color codeBg,
            Color codeText,
            Color positive,
            Color warning)
        {
            IsDark = isDark;
            CanvasBg = canvasBg;
            SurfaceBg = surfaceBg;
            CardBg = cardBg;
            Line = line;
            Text = text;
            SubText = subText;
            Accent = accent;
            CodeBg = codeBg;
            CodeText = codeText;
            Positive = positive;
            Warning = warning;
        }
    }

    internal sealed class GuideFact
    {
        public readonly string Key;
        public readonly string Value;

        public GuideFact(string key, string value)
        {
            Key = key;
            Value = value;
        }
    }

    internal sealed class GuideTopic
    {
        public readonly int Index;
        public readonly string Code;
        public readonly string ShortTitle;
        public readonly string Group;
        public readonly string Title;
        public readonly string Summary;
        public readonly string[] Bullets;
        public readonly GuideFact[] Facts;
        public readonly string TaskCode;
        public readonly string UniTaskCode;
        public readonly string AccentHex;
        public readonly string InitDisposeBadge;

        public GuideTopic(
            int index,
            string code,
            string shortTitle,
            string group,
            string title,
            string summary,
            string[] bullets,
            GuideFact[] facts,
            string taskCode,
            string uniTaskCode,
            string accentHex,
            string initDisposeBadge)
        {
            Index = index;
            Code = code;
            ShortTitle = shortTitle;
            Group = group;
            Title = title;
            Summary = summary;
            Bullets = bullets;
            Facts = facts;
            TaskCode = taskCode;
            UniTaskCode = uniTaskCode;
            AccentHex = accentHex;
            InitDisposeBadge = initDisposeBadge;
        }
    }

    internal sealed class WizardStepData
    {
        public readonly string StepNumber;
        public readonly string ShortLabel;
        public readonly string Title;
        public readonly string Description;
        public readonly string ActionLabel;
        public readonly string CodeSnippet;

        public WizardStepData(
            string stepNumber,
            string shortLabel,
            string title,
            string description,
            string actionLabel,
            string codeSnippet)
        {
            StepNumber = stepNumber;
            ShortLabel = shortLabel;
            Title = title;
            Description = description;
            ActionLabel = actionLabel;
            CodeSnippet = codeSnippet;
        }
    }

    internal static class WelcomeStyleCatalog
    {
        public static readonly WelcomeStyleMeta[] Styles =
        {
            new WelcomeStyleMeta(WelcomeStyleId.UnityNativePro, "01", "Unity Native Pro", "01 Native", "Tab ngang gọn, đúng phong cách Project Settings của Unity."),
            new WelcomeStyleMeta(WelcomeStyleId.NotionCalmDocs, "02", "Notion Calm Docs", "02 Notion", "Phẳng hoàn toàn, sidebar 1 dòng, khoảng trắng thoáng dễ đọc."),
            new WelcomeStyleMeta(WelcomeStyleId.StepByStepWizard, "03", "Step-by-Step Wizard", "03 Wizard", "Từng bước 1 → 2 → 3 → 4, mỗi màn chỉ đúng 1 việc cần làm."),
            new WelcomeStyleMeta(WelcomeStyleId.BentoDashboard, "04", "Bento Dashboard", "04 Bento", "Lưới ô vuông trực quan, bấm vào module để xem chi tiết."),
            new WelcomeStyleMeta(WelcomeStyleId.WarmEditorialPaper, "05", "Warm Editorial Paper", "05 Paper", "Tông giấy ấm / than ấm dịu mắt như đọc sách thiết kế."),
            new WelcomeStyleMeta(WelcomeStyleId.LinearPrecision, "06", "Linear Precision", "06 Linear", "Sắc nét kiểu Linear, phân nhóm rõ & bảng thông số thẳng hàng."),
            new WelcomeStyleMeta(WelcomeStyleId.CheatSheetAccordions, "07", "Cheat Sheet Accordions", "07 Foldout", "1 trang gập/mở kèm ô tìm kiếm nhanh API ngay tại chỗ."),
            new WelcomeStyleMeta(WelcomeStyleId.StripeSplitDocsCode, "08", "Stripe Split (Docs | Code)", "08 Split", "Giải thích bên trái, code Task/UniTask cố định bên phải."),
            new WelcomeStyleMeta(WelcomeStyleId.BlueprintArchitecture, "09", "Blueprint Architecture", "09 Blueprint", "Sơ đồ khối trên lưới chấm, bấm node xem vòng đời module."),
            new WelcomeStyleMeta(WelcomeStyleId.MinimalMonoDev, "10", "Minimal Mono Dev", "10 Mono", "Gọn gàng kiểu CLI/Terminal, 1 màu nhấn duy nhất.")
        };

        public static readonly GuideTopic[] Topics =
        {
            new GuideTopic(
                0, "01", "Bootstrap", "CORE",
                "Khởi tạo với FrameworkBootstrap",
                "Không dùng Singleton global. Mọi runtime service được tạo, cập nhật (Tick) và dọn dẹp theo thứ tự phụ thuộc ngược qua một host FrameworkBootstrap duy nhất.",
                new[]
                {
                    "Đặt FrameworkBootstrap trên GameObject ở scene khởi động (có nút tạo nhanh).",
                    "Truyền reference bootstrap.Services vào controller hoặc DI container (VContainer/Zenject).",
                    "Gom mọi Lease & EventSubscription vào LeaseBag rồi gọi _leases.Dispose() trong OnDestroy()."
                },
                new[]
                {
                    new GuideFact("Entry Point", "FrameworkServices / FrameworkBootstrap"),
                    new GuideFact("Khởi tạo", "Awake() trong scene startup"),
                    new GuideFact("Dispose order", "UI → Scene → Audio → Pools → Data → L10n → Addr → Net → Seq → Input → Tweens → Time → RedDot → Analytics → Diag → Events"),
                    new GuideFact("Singleton", "Không sử dụng")
                },
                "FrameworkServices services = bootstrap.Services;\nvar leases = new LeaseBag();\n// OnDestroy():\nleases.Dispose();",
                "#if ZEFF_UNITASK && !ZEFF_DISABLE_UNITASK\nusing Cysharp.Threading.Tasks;\nusing ZeffStudio.Framework.UniTaskIntegration;\n#endif\nFrameworkServices services = bootstrap.Services;",
                "#6366f1", "Root • 17 Modules"),

            new GuideTopic(
                1, "02", "Addressables", "CORE",
                "Addressables — Lease, Label & Download",
                "Mỗi lần load hoặc instantiate trả về 1 lease độc lập (AssetLease<T>, AssetGroupLease<T>, InstanceLease) để tránh lỗi share handle của AssetReference.",
                new[]
                {
                    "Luôn giữ lease khi asset còn được dùng và gọi Release() / LeaseBag.Dispose() khi xong.",
                    "Hủy CancellationToken khi rời scene — handle về muộn sẽ tự Release ngay lập tức.",
                    "Hỗ trợ LoadAssetsByLabelAsync, GetDownloadSizeAsync và DownloadDependenciesAsync có retry."
                },
                new[]
                {
                    new GuideFact("Entry Point", "services.Addressables"),
                    new GuideFact("Ownership", "AssetLease<T> / AssetGroupLease<T> / InstanceLease"),
                    new GuideFact("Init / Dispose", "Khởi tạo #11 • Dispose #7"),
                    new GuideFact("Tương thích", "Addressables 1.21+ và 2.x")
                },
                "AssetLease<Sprite> lease = _leases.Add(\n    await services.Addressables.LoadAssetAsync<Sprite>(iconRef, ct));\niconImage.sprite = lease.Asset;\n\nAssetGroupLease<AudioClip> pack =\n    await services.Addressables.LoadAssetsByLabelAsync<AudioClip>(\"sfx_ui\", ct);",
                "AssetLease<Sprite> lease = _leases.Add(\n    await services.Addressables.LoadAssetUniTaskAsync<Sprite>(iconRef, ct));\niconImage.sprite = lease.Asset;\n\nbool ok = await services.Addressables\n    .DownloadDependenciesUniTaskAsync(\"dlc_pack\", progress, maxRetries: 2, ct);",
                "#38bdf8", "Init #11 • Dispose #7"),

            new GuideTopic(
                2, "03", "Pooling", "CORE",
                "Pooling — Reset, Prewarm rải frame & VFX",
                "Quản lý vòng đời tái sử dụng object an toàn, chặn trả 2 lần (double-return) trong O(1), hỗ trợ prewarm rải nhiều frame và VFX tự trả về pool.",
                new[]
                {
                    "Rent(): set parent/pose & SetActive(true) TRƯỚC khi gọi IPoolable.OnRentFromPool().",
                    "Return(): gọi OnReturnToPool() khi object còn active, sau đó mới SetActive(false).",
                    "Dispose(): hủy hết active + idle instances TRƯỚC khi release AssetLease<GameObject>."
                },
                new[]
                {
                    new GuideFact("Entry Point", "services.Pools (PoolRegistry)"),
                    new GuideFact("Prewarm", "PrewarmAsync / PrewarmSpreadAsync"),
                    new GuideFact("Init / Dispose", "Khởi tạo #14 • Dispose #4"),
                    new GuideFact("Auto-Return", "PooledVfxAutoReturn (lifetime / ParticleSystem)")
                },
                "var pool = services.Pools.CreateAddressablesPrefabPool<PooledProjectileExample>(\n    bulletRef, new PoolOptions { MaxSize = 32 }, gameObject.scene);\nawait pool.PrewarmSpreadAsync(12, instancesPerFrame: 2, cancellationToken: ct);\nvar bullet = pool.Rent(pos, rot);\npool.Return(bullet);",
                "var pool = services.Pools.CreateAddressablesPrefabPool<PooledProjectileExample>(\n    bulletRef, new PoolOptions { MaxSize = 32 }, gameObject.scene);\nawait pool.PrewarmSpreadUniTaskAsync(12, instancesPerFrame: 2, ct: ct);\nvar bullet = await pool.RentUniTaskAsync(pos, rot, cancellationToken: ct);",
                "#34d399", "Init #14 • Dispose #4"),

            new GuideTopic(
                3, "04", "Audio", "CORE",
                "Audio — Crossfade, Playlist, 3D Follow & Snapshots",
                "Tách bạch MusicPlayer (BGM crossfade + ducking mượt + Playlist tự chuyển bài) và SfxPlayer (pooled AudioSource, 3D FollowTarget, giữ clip tới khi lượt phát cuối kết thúc).",
                new[]
                {
                    "Tự chống double-attenuation khi gắn AudioMixer + Group + TransitionToSnapshot.",
                    "Không trả AudioSource khi clip đang phát, đang pause hoặc AudioListener.pause == true.",
                    "Hỗ trợ PlayCueAttachedAsync theo Transform, maxConcurrentVoices & cooldownSeconds."
                },
                new[]
                {
                    new GuideFact("Entry Point", "services.Audio (.Volume / .Music / .Playlist / .Sfx)"),
                    new GuideFact("Ducking", "Music.AcquireDuckLease(0.3f, 0.2f)"),
                    new GuideFact("Init / Dispose", "Khởi tạo #15 • Dispose #3"),
                    new GuideFact("Handle", "Generational AudioPlaybackHandle")
                },
                "await services.Audio.Playlist.StartAsync(0, ct);\nusing (services.Audio.Music.AcquireDuckLease(0.3f, 0.2f))\n{\n    AudioPlaybackHandle sfx = await services.Audio.Sfx.PlayCueAttachedAsync(hitCue, targetTransform, ct);\n    sfx.Stop();\n}",
                "await services.Audio.Playlist.StartUniTaskAsync(0, ct);\nAudioPlaybackHandle sfx = await services.Audio.Sfx\n    .PlayCueAttachedUniTaskAsync(hitCue, targetTransform, ct);\nsfx.Stop();",
                "#fbbf24", "Init #15 • Dispose #3"),

            new GuideTopic(
                4, "05", "Events & Save", "ĐỢT 1+",
                "EventBus theo instance & Encrypted Multi-slot Save",
                "EventBus hỗ trợ struct ít GC; lưu JSON nguyên tử (.tmp → flush → replace + .bak), nâng cấp schema và tùy chọn mã hóa AES-256 + HMAC-SHA256 + multi-slot.",
                new[]
                {
                    "ProtectedSaveStorage bọc ISaveStorage theo Encrypt-then-MAC (AES-256-CBC + HMAC-SHA256).",
                    "Phát hiện sửa file/sai key tự fail-closed để SaveService phục hồi an toàn từ .bak.",
                    "Hỗ trợ ListSlots, GetSlotInfo, CopySlot và AudioSettingsSaveAdapter."
                },
                new[]
                {
                    new GuideFact("Entry Point", "services.Events & services.Save"),
                    new GuideFact("Protection", "ProtectedSaveStorage (ZSF1 AES+HMAC)"),
                    new GuideFact("Multi-slot", "ListSlots / GetSlotInfo / CopySlot"),
                    new GuideFact("Init / Dispose", "Events #1/#16 • Save #4")
                },
                "var storage = new ProtectedSaveStorage(new AtomicFileSaveStorage(), secretKey);\nvar save = new SaveService(storage);\nIReadOnlyList<SaveSlotInfo> slots = save.ListSlots(\"slot_\");\nsave.CopySlot(\"slot_1\", \"slot_2\");",
                "SaveLoadResult<Profile> res = await services.Save\n    .LoadUniTaskAsync<Profile>(\"profile\", targetSchemaVersion: 2, ct: ct);\n\nbool ok = await services.Save\n    .SaveUniTaskAsync(\"profile\", res.Data, schemaVersion: 2, ct: ct);",
                "#ec4899", "Init #1/#4 • Dispose #16"),

            new GuideTopic(
                5, "06", "SceneFlow & UI", "ĐỢT 1",
                "SceneFlow & UI Stack 5 tầng",
                "Chuyển scene an toàn cho cả Build Settings lẫn Addressables (dọn pool trước khi unload), và quản lý UI view theo 5 tầng kèm khóa input trong lúc transition.",
                new[]
                {
                    "SceneFlowService gọi PoolRegistry.DisposePoolsForScene trước khi unload hoặc chuyển Single.",
                    "Hủy load Additive giữa chừng sẽ tự unload scene về muộn.",
                    "UIManager hỗ trợ Hud, Screen, Popup, Overlay, Loading, TryHandleBack và Pooled views."
                },
                new[]
                {
                    new GuideFact("Entry Point", "services.SceneFlow & services.UI"),
                    new GuideFact("Ownership", "SceneLease & UIViewHandle (InstanceLease)"),
                    new GuideFact("Init / Dispose", "SceneFlow #16/#2 • UI #17/#1"),
                    new GuideFact("Cache Key", "Chuẩn hóa theo GUID qua DescribeKey")
                },
                "SceneLease level = await services.SceneFlow.LoadSceneAsync(\n    SceneLoadRequest.FromAddressables(\"scene/gameplay\", LoadSceneMode.Single), ct: ct);\n\nUIViewHandle popup = await services.UI.ShowAsync(\n    \"ui/confirm_popup\", UILayer.Popup, lifetime: UIViewLifetime.Pooled, cancellationToken: ct);\nservices.UI.TryHandleBack();",
                "SceneLease level = await services.SceneFlow.LoadSceneUniTaskAsync(\n    SceneLoadRequest.FromAddressables(\"scene/gameplay\", LoadSceneMode.Additive), ct: ct);\nawait level.UnloadUniTaskAsync();\n\nUIViewHandle popup = await services.UI.ShowUniTaskAsync(\"ui/confirm_popup\", UILayer.Popup, ct);",
                "#14b8a6", "Init #16/#17 • Dispose #2/#1"),

            new GuideTopic(
                6, "07", "Time & State", "ĐỢT 2",
                "Pause Lease, Timer & AsyncStateMachine",
                "Không bao giờ ghi đè Time.timeScale lẫn nhau. Nhiều hệ thống có thể cùng giữ PauseLease, kèm TimerService scaled/unscaled và FSM bất đồng bộ.",
                new[]
                {
                    "Namespace là ZeffStudio.Framework.Timing để không che khuất UnityEngine.Time.",
                    "Time.timeScale chỉ về lại bình thường khi TẤT CẢ PauseLease đều release.",
                    "AsyncStateMachine<TContext> cung cấp ActiveStateToken tự hủy khi đổi state."
                },
                new[]
                {
                    new GuideFact("Entry Point", "services.Time & AsyncStateMachine<T>"),
                    new GuideFact("Namespace", "ZeffStudio.Framework.Timing / StateMachine"),
                    new GuideFact("Init / Dispose", "Time #6/#12 • FSM do caller sở hữu"),
                    new GuideFact("Transition", "RejectIfTransitioning / CancelAndReplace")
                },
                "using (services.Time.Scale.AcquirePauseLease(\"PausePopup\"))\n{\n    // timeScale = 0 tới khi mọi PauseLease release\n}\nTimerHandle cd = services.Time.Timers.Schedule(2f, OnReady, useUnscaledTime: true);\n\nawait fsm.ChangeStateAsync(new GameplayState(), StateTransitionPolicy.CancelAndReplace, ct);",
                "using (services.Time.Scale.AcquirePauseLease(\"PausePopup\"))\n{\n    await fsm.ChangeStateUniTaskAsync(\n        new GameplayState(), StateTransitionPolicy.CancelAndReplace, ct);\n}",
                "#f97316", "Init #6 • Dispose #12"),

            new GuideTopic(
                7, "08", "Input, Data & Seq", "ĐỢT 4",
                "Bindable, Input Lease, Data Registry & Sequence",
                "BindableProperty<T> đồng bộ UI không cần UniRx; InputContextService xếp chồng ngữ cảnh & block lease; DataRegistry giữ bảng Addressables O(1); AsyncSequenceBuilder + CommandQueue điều phối chuỗi bất đồng bộ.",
                new[]
                {
                    "Input dùng namespace ZeffStudio.Framework.InputRouting để không che khuất UnityEngine.Input.",
                    "UIInputBridge nối tự động UIManager.InputLockChanged với InputContextService.",
                    "DataRegistry giữ AssetLease<TTable> cho ScriptableDataTable và release ngay TextAsset sau khi parse JSON.",
                    "AsyncSequence hỗ trợ Parallel, Retry, WithTimeout, rollback LIFO và delay tôn trọng TimeService pause."
                },
                new[]
                {
                    new GuideFact("Entry Point", "services.Input / .Data / .Sequences / CreateSequence()"),
                    new GuideFact("Observables", "BindableProperty<T> & BindableList<T>"),
                    new GuideFact("Data Table", "ScriptableDataTable / JSON / LoadByLabel O(1)"),
                    new GuideFact("Init / Dispose", "Input #8/#10 • Seq #9/#9 • Data #13/#5")
                },
                "_leases.Add(hp.Bind(val => hpText.text = val.ToString()));\nusing (_leases.Add(services.Input.BlockGameplay(\"Cutscene\")))\n{\n    var table = await services.Data.LoadScriptableTableAsync<ItemTable, string, ItemRow>(\"data/items\", ct);\n    await services.CreateSequence()\n        .Do(\"Init\", () => Grant(table.GetRequired(\"potion\")))\n        .Delay(0.5f)\n        .ExecuteAsync(ct);\n}",
                "var table = await services.Data.LoadScriptableTableUniTaskAsync<ItemTable, string, ItemRow>(\"data/items\", ct);\nawait services.CreateSequence()\n    .ThenUniTask(\"Load\", async token => await LoadStepAsync(token))\n    .ExecuteUniTaskAsync(ct);\nawait services.Sequences.EnqueueUniTaskAsync(\"Turn\", ct2 => RunTurnAsync(ct2), ct);",
                "#10b981", "Batch 4 • v0.5.0"),

            new GuideTopic(
                8, "09", "L10n, RedDot & UI+", "ĐỢT 5",
                "Localization, Red Dot, Dialog/Toast & Tweening",
                "Đổi ngôn ngữ nóng có lease nguyên tử & fallback; cây chấm đỏ cộng dồn O(chiều sâu); hộp thoại Task<TResult> + hàng đợi Toast pool và bộ tween/fade không cần DOTween.",
                new[]
                {
                    "LocalizationService giữ bảng cũ tới khi load xong bảng mới rồi mới Release lease cũ.",
                    "RedDotService cộng/trừ tăng dần lên các node cha (\"Menu/Shop/Daily\") và Bind vào LeaseBag.",
                    "UIManager.ConfirmAsync tự xử lý Back button/dispose/cancel; UI.Toasts tái sử dụng Overlay prefab.",
                    "TweenService & CanvasGroupSceneTransition dùng namespace ZeffStudio.Framework.Tweening (tránh UnityEngine.Motion)."
                },
                new[]
                {
                    new GuideFact("Entry Point", "services.Localization / .RedDot / .Tweens / UI.ConfirmAsync"),
                    new GuideFact("Namespace", "Localization, RedDot, UI, Tweening"),
                    new GuideFact("Scene Fade", "CanvasGroupSceneTransition : ISceneTransition"),
                    new GuideFact("Init / Dispose", "RedDot #5/#13 • Tweens #7/#11 • L10n #12/#6")
                },
                "await services.Localization.LoadScriptableLocaleAsync(\"l10n/vi\", cancellationToken: ct);\nservices.RedDot.SetCount(\"Menu/Shop/Daily\", 2);\n\nDialogChoice choice = await services.UI.ConfirmAsync(\"ui/confirm\", \"Thoát\", \"Lưu tiến độ?\", cancellationToken: ct);\nservices.UI.Toasts.Enqueue(\"ui/toast\", \"Đã lưu!\", 2f);\nawait services.Tweens.FadeCanvasGroupAsync(canvasGroup, 0f, 0.25f, cancellationToken: ct);",
                "await services.Localization.LoadScriptableLocaleUniTaskAsync(\"l10n/vi\", cancellationToken: ct);\nservices.RedDot.SetFlag(\"Menu/Mail/New\", true);\n\nDialogChoice choice = await services.UI.ConfirmUniTaskAsync(\"ui/confirm\", \"Thoát\", \"Lưu tiến độ?\", cancellationToken: ct);\nawait services.Tweens.FadeCanvasGroupUniTaskAsync(canvasGroup, 1f, 0.25f, cancellationToken: ct);",
                "#f43f5e", "Batch 5 • v0.6.0"),

            new GuideTopic(
                9, "10", "Net, Analytics & Diag", "ĐỢT 6",
                "HTTP TextureLease, Analytics & Debug Overlay",
                "Gọi HTTP có retry/backoff + TextureLease đếm tham chiếu; Analytics hỗ trợ consent & ring-buffer breadcrumbs; InGameDebugOverlay (IMGUI) xem FPS/Logs/Actions ngay trên bản build.",
                new[]
                {
                    "LoadTextureAsync dùng cache ref-count theo URL — texture tự Destroy khi mọi TextureLease release.",
                    "AnalyticsService tự đính kèm breadcrumbs khi gọi RecordException và tôn trọng SetConsent(false).",
                    "InGameDebugOverlay bật tùy chọn trên FrameworkBootstrap (phím ` hoặc chạm góc trên-trái 3 lần)."
                },
                new[]
                {
                    new GuideFact("Entry Point", "services.Network / .Analytics / .Diagnostics"),
                    new GuideFact("Sample Mới", "Samples~/MiniGameFlow"),
                    new GuideFact("Protection", "TextureLease & ProtectedSaveStorage"),
                    new GuideFact("Init / Dispose", "Diag #2/#15 • Analytics #3/#14 • Net #10/#8")
                },
                "TextureLease tex = _leases.Add(await services.Network.LoadTextureAsync(avatarUrl, useCache: true, cancellationToken: ct));\navatarImage.texture = tex.Texture;\n\nservices.Analytics.AddBreadcrumb(\"Shop\", \"Open bundle\");\nservices.Analytics.Track(\"shop_open\");\nservices.Diagnostics.Toggle();",
                "TextureLease tex = _leases.Add(await services.Network.LoadTextureUniTaskAsync(avatarUrl, useCache: true, cancellationToken: ct));\navatarImage.texture = tex.Texture;\n\nint flushed = await services.Analytics.FlushUniTaskAsync(ct);",
                "#0ea5e9", "Batch 6 • v0.7.0"),

            new GuideTopic(
                10, "11", "Task / UniTask", "ASYNC",
                "Chuyển đổi song song Task & UniTask",
                "Core assemblies không tham chiếu UniTask trực tiếp. Khi cài com.cysharp.unitask, versionDefines tự bật ZEFF_UNITASK để mở toàn bộ extension *UniTaskAsync.",
                new[]
                {
                    "Không cài UniTask: project luôn biên dịch sạch 100% ở chế độ Task chuẩn.",
                    "Có cài UniTask: dùng đồng thời cả Task lẫn UniTask (zero Task allocation).",
                    "Tắt nhanh nhánh UniTask bằng menu Tools → Zeff Studio → Async Flag → Toggle ZEFF_DISABLE_UNITASK."
                },
                new[]
                {
                    new GuideFact("Scripting Defines", "ZEFF_UNITASK / ZEFF_DISABLE_UNITASK"),
                    new GuideFact("Assembly riêng", "ZeffStudio.Framework.UniTask.asmdef"),
                    new GuideFact("Extension Class", "*UniTaskExtensions (13 module)"),
                    new GuideFact("Trạng thái", "Xem badge trên thanh trên cùng")
                },
                "AssetLease<Sprite> lease =\n    await services.Addressables.LoadAssetAsync<Sprite>(key, ct);",
                "#if ZEFF_UNITASK && !ZEFF_DISABLE_UNITASK\nAssetLease<Sprite> lease =\n    await services.Addressables.LoadAssetUniTaskAsync<Sprite>(key, ct);\n#endif",
                "#a78bfa", "Flag Controlled")
        };

        public static readonly WizardStepData[] WizardSteps =
        {
            new WizardStepData(
                "01", "Bootstrap",
                "Đặt FrameworkBootstrap vào scene đầu tiên",
                "Đây là bước duy nhất để khởi động đủ 17 module runtime mà không cần Singleton global.",
                "create_bootstrap",
                "FrameworkServices services = bootstrap.Services;"),
            new WizardStepData(
                "02", "Asset",
                "Tải Addressables bằng Lease & gom vào LeaseBag",
                "Mỗi lần load trả về một lease độc lập. Đưa vào LeaseBag để tự Release khi object bị hủy.",
                "open_validator",
                "AssetLease<Sprite> lease = _leases.Add(\n    await services.Addressables.LoadAssetAsync<Sprite>(key, ct));"),
            new WizardStepData(
                "03", "Audio",
                "Cấu hình AudioMixer, AudioCue & Data/L10n Tables",
                "Mở Project Validator để kiểm tra nhanh AudioConfig, AudioCue, DataTable và ScriptableLocalizationTable.",
                "open_debugger",
                "await services.Audio.Playlist.StartAsync(0, ct);\nusing (services.Audio.Music.AcquireDuckLease(0.3f, 0.2f)) { }"),
            new WizardStepData(
                "04", "Hoàn tất",
                "Sẵn sàng phát triển game trên v0.7.0",
                "Nhấn Play để theo dõi live lease, pool, SFX, UI/Toast, Input, DataTable, Localization, RedDot và Tweens trong Debugger.",
                "toggle_flag",
                "// Đổi sang UniTask bất cứ lúc nào khi cài com.cysharp.unitask:\nAssetLease<Sprite> lease =\n    await services.Addressables.LoadAssetUniTaskAsync<Sprite>(key, ct);")
        };

        public static WelcomePalette GetPalette(WelcomeStyleId styleId, bool isDark)
        {
            switch (styleId)
            {
                case WelcomeStyleId.UnityNativePro:
                    return isDark
                        ? new WelcomePalette(true, Rgb(40,40,40), Rgb(47,47,47), Rgb(50,50,50), Rgb(66,66,66), Rgb(229,229,229), Rgb(168,168,168), Rgb(79,156,249), Rgb(30,30,30), Rgb(212,212,212), Rgb(52,211,153), Rgb(251,191,36))
                        : new WelcomePalette(false, Rgb(240,240,240), Rgb(228,228,228), Rgb(248,248,248), Rgb(201,201,201), Rgb(28,28,28), Rgb(85,85,85), Rgb(29,111,214), Rgb(35,38,46), Rgb(230,237,243), Rgb(5,150,105), Rgb(217,119,6));

                case WelcomeStyleId.NotionCalmDocs:
                    return isDark
                        ? new WelcomePalette(true, Rgb(31,31,31), Rgb(36,36,36), Rgb(40,40,40), Rgb(51,51,51), Rgb(236,236,236), Rgb(158,158,158), Rgb(96,165,250), Rgb(24,24,24), Rgb(216,222,233), Rgb(52,211,153), Rgb(251,191,36))
                        : new WelcomePalette(false, Rgb(255,255,255), Rgb(247,247,245), Rgb(251,251,250), Rgb(233,233,231), Rgb(47,52,55), Rgb(120,119,116), Rgb(35,131,226), Rgb(243,243,241), Rgb(36,41,47), Rgb(5,150,105), Rgb(217,119,6));

                case WelcomeStyleId.StepByStepWizard:
                    return isDark
                        ? new WelcomePalette(true, Rgb(25,27,34), Rgb(32,35,45), Rgb(34,38,49), Rgb(50,56,72), Rgb(243,244,246), Rgb(156,163,175), Rgb(52,211,153), Rgb(18,20,26), Rgb(209,213,219), Rgb(52,211,153), Rgb(251,191,36))
                        : new WelcomePalette(false, Rgb(246,248,251), Rgb(255,255,255), Rgb(255,255,255), Rgb(223,228,236), Rgb(17,24,39), Rgb(107,114,128), Rgb(5,150,105), Rgb(17,24,39), Rgb(229,231,235), Rgb(5,150,105), Rgb(217,119,6));

                case WelcomeStyleId.BentoDashboard:
                    return isDark
                        ? new WelcomePalette(true, Rgb(20,23,31), Rgb(27,31,42), Rgb(29,34,46), Rgb(45,52,70), Rgb(241,245,249), Rgb(148,163,184), Rgb(129,140,248), Rgb(15,18,25), Rgb(226,232,240), Rgb(52,211,153), Rgb(251,191,36))
                        : new WelcomePalette(false, Rgb(241,245,249), Rgb(255,255,255), Rgb(255,255,255), Rgb(220,227,238), Rgb(15,23,42), Rgb(100,116,139), Rgb(79,70,229), Rgb(15,23,42), Rgb(226,232,240), Rgb(5,150,105), Rgb(217,119,6));

                case WelcomeStyleId.WarmEditorialPaper:
                    return isDark
                        ? new WelcomePalette(true, Rgb(33,30,27), Rgb(40,36,32), Rgb(43,39,34), Rgb(61,54,46), Rgb(239,232,222), Rgb(179,167,151), Rgb(217,160,91), Rgb(24,21,18), Rgb(230,223,211), Rgb(110,203,147), Rgb(217,160,91))
                        : new WelcomePalette(false, Rgb(250,246,239), Rgb(242,236,225), Rgb(255,252,247), Rgb(227,217,200), Rgb(43,37,30), Rgb(111,101,89), Rgb(161,98,7), Rgb(43,37,30), Rgb(245,239,228), Rgb(21,128,61), Rgb(161,98,7));

                case WelcomeStyleId.LinearPrecision:
                    return isDark
                        ? new WelcomePalette(true, Rgb(17,18,20), Rgb(22,23,26), Rgb(26,28,32), Rgb(38,41,48), Rgb(243,244,246), Rgb(139,146,158), Rgb(124,140,255), Rgb(11,12,14), Rgb(216,222,233), Rgb(52,211,153), Rgb(251,191,36))
                        : new WelcomePalette(false, Rgb(247,248,250), Rgb(239,241,245), Rgb(255,255,255), Rgb(225,228,234), Rgb(24,24,27), Rgb(113,113,122), Rgb(79,70,229), Rgb(24,24,27), Rgb(228,228,231), Rgb(5,150,105), Rgb(217,119,6));

                case WelcomeStyleId.CheatSheetAccordions:
                    return isDark
                        ? new WelcomePalette(true, Rgb(28,32,38), Rgb(34,39,46), Rgb(36,42,50), Rgb(52,60,71), Rgb(230,237,243), Rgb(154,166,178), Rgb(56,189,248), Rgb(20,23,28), Rgb(219,228,238), Rgb(52,211,153), Rgb(251,191,36))
                        : new WelcomePalette(false, Rgb(245,247,250), Rgb(255,255,255), Rgb(255,255,255), Rgb(220,226,234), Rgb(31,41,51), Rgb(97,110,124), Rgb(2,132,199), Rgb(31,41,51), Rgb(228,231,235), Rgb(5,150,105), Rgb(217,119,6));

                case WelcomeStyleId.StripeSplitDocsCode:
                    return isDark
                        ? new WelcomePalette(true, Rgb(26,29,36), Rgb(18,21,27), Rgb(34,38,48), Rgb(49,55,70), Rgb(237,242,247), Rgb(154,165,180), Rgb(167,139,250), Rgb(14,17,22), Rgb(226,232,240), Rgb(52,211,153), Rgb(251,191,36))
                        : new WelcomePalette(false, Rgb(255,255,255), Rgb(248,250,252), Rgb(248,250,252), Rgb(226,232,240), Rgb(15,23,42), Rgb(100,116,139), Rgb(99,102,241), Rgb(15,23,42), Rgb(226,232,240), Rgb(5,150,105), Rgb(217,119,6));

                case WelcomeStyleId.BlueprintArchitecture:
                    return isDark
                        ? new WelcomePalette(true, Rgb(18,28,42), Rgb(22,35,52), Rgb(26,42,62), Rgb(45,69,99), Rgb(230,241,255), Rgb(147,174,203), Rgb(56,189,248), Rgb(12,19,29), Rgb(207,227,248), Rgb(52,211,153), Rgb(251,191,36))
                        : new WelcomePalette(false, Rgb(240,246,252), Rgb(228,238,248), Rgb(255,255,255), Rgb(189,210,232), Rgb(16,42,67), Rgb(72,101,129), Rgb(3,105,161), Rgb(16,42,67), Rgb(230,241,255), Rgb(5,150,105), Rgb(217,119,6));

                default: // MinimalMonoDev
                    return isDark
                        ? new WelcomePalette(true, Rgb(18,20,18), Rgb(22,25,22), Rgb(25,29,25), Rgb(42,51,42), Rgb(215,227,212), Rgb(135,152,131), Rgb(74,222,128), Rgb(12,14,12), Rgb(205,226,201), Rgb(74,222,128), Rgb(251,191,36))
                        : new WelcomePalette(false, Rgb(244,246,244), Rgb(234,238,234), Rgb(255,255,255), Rgb(205,214,205), Rgb(30,38,30), Rgb(91,107,91), Rgb(21,128,61), Rgb(24,32,24), Rgb(216,236,214), Rgb(21,128,61), Rgb(217,119,6));
            }
        }

        public static Color ParseHex(string hex, Color fallback)
        {
            return ColorUtility.TryParseHtmlString(hex, out Color c) ? c : fallback;
        }

        public static Color Rgb(int r, int g, int b, float a = 1f)
        {
            return new Color(r / 255f, g / 255f, b / 255f, a);
        }

        public static Color WithAlpha(Color c, float a)
        {
            return new Color(c.r, c.g, c.b, a);
        }

        public static Texture2D CreateBlueprintDotTexture(Color bg, Color dot, int size = 512, int step = 16)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Repeat
            };

            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                bool dotY = (y % step) == 0;
                int row = y * size;
                for (int x = 0; x < size; x++)
                {
                    pixels[row + x] = (dotY && (x % step) == 0) ? dot : bg;
                }
            }

            tex.SetPixels(pixels);
            tex.Apply();
            return tex;
        }

        private static readonly HashSet<string> Keywords = new HashSet<string>(StringComparer.Ordinal)
        {
            "using", "namespace", "class", "struct", "interface", "public", "private", "protected",
            "internal", "static", "readonly", "const", "sealed", "void", "bool", "int", "float",
            "string", "var", "new", "return", "if", "else", "async", "await", "true", "false", "null"
        };

        private static readonly HashSet<string> FrameworkTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            "FrameworkServices", "FrameworkBootstrap", "LeaseBag", "AssetLease", "AssetGroupLease",
            "InstanceLease", "PoolOptions", "PooledProjectileExample", "AudioPlaybackHandle",
            "EventSubscription", "SaveLoadResult", "AudioSettingsSaveAdapter", "SceneLease",
            "SceneLoadRequest", "LoadSceneMode", "UIViewHandle", "UILayer", "UIViewLifetime",
            "TimerHandle", "AsyncStateMachine", "StateTransitionPolicy", "Sprite", "AudioClip"
        };

        public static string HighlightCSharp(string source)
        {
            if (string.IsNullOrEmpty(source)) return string.Empty;

            var sb = new StringBuilder(source.Length * 2);
            int i = 0;
            while (i < source.Length)
            {
                char ch = source[i];

                // Comment //
                if (ch == '/' && i + 1 < source.Length && source[i + 1] == '/')
                {
                    int start = i;
                    while (i < source.Length && source[i] != '\n') i++;
                    sb.Append("<color=#7A8899>").Append(source, start, i - start).Append("</color>");
                    continue;
                }

                // Preprocessor #
                if (ch == '#' && (i == 0 || source[i - 1] == '\n'))
                {
                    int start = i;
                    while (i < source.Length && source[i] != '\n') i++;
                    sb.Append("<color=#C792EA>").Append(source, start, i - start).Append("</color>");
                    continue;
                }

                // String literal
                if (ch == '"')
                {
                    int start = i++;
                    while (i < source.Length && source[i] != '"')
                    {
                        if (source[i] == '\\' && i + 1 < source.Length) i++;
                        i++;
                    }
                    if (i < source.Length) i++;
                    sb.Append("<color=#A6E3A1>").Append(source, start, i - start).Append("</color>");
                    continue;
                }

                // Identifier / keyword
                if (char.IsLetter(ch) || ch == '_')
                {
                    int start = i++;
                    while (i < source.Length && (char.IsLetterOrDigit(source[i]) || source[i] == '_')) i++;
                    string token = source.Substring(start, i - start);
                    if (Keywords.Contains(token))
                    {
                        sb.Append("<color=#C792EA>").Append(token).Append("</color>");
                    }
                    else if (FrameworkTypes.Contains(token))
                    {
                        sb.Append("<color=#89DDFF>").Append(token).Append("</color>");
                    }
                    else
                    {
                        sb.Append(token);
                    }
                    continue;
                }

                // Escape < and > for rich text safety
                if (ch == '<') sb.Append("&lt;");
                else if (ch == '>') sb.Append("&gt;");
                else sb.Append(ch);
                i++;
            }

            return sb.ToString();
        }
    }
}
#endif
