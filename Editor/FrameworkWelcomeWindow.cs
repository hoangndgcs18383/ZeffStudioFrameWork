#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using ZeffStudio.Framework.Bootstrap;
using ZeffStudio.Framework.Common;

namespace ZeffStudio.Framework.Editor
{
    /// <summary>
    /// Interactive Getting Started guide for Zeff Studio Framework.
    /// <para>
    /// Auto-open behavior:
    /// - Opens automatically once per Unity Editor session when the project loads (via <see cref="SessionState"/>),
    ///   never re-opening on every script recompile or Play Mode exit.
    /// - Skips auto-open in batchmode/CI and when the user clicks "Không hiện lại nữa" (persisted per-project
    ///   in <see cref="EditorPrefs"/>).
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

        private static readonly string[] SectionTabs =
        {
            "1. Bắt đầu",
            "2. Addressables",
            "3. Pooling",
            "4. Audio",
            "5. Task / UniTask"
        };

        private int _selectedTab;
        private Vector2 _scrollPosition;

        static FrameworkWelcomeWindow()
        {
            // Defer until Editor initialization completes; calling GetWindow inside a static constructor is unsafe.
            EditorApplication.delayCall += TryAutoOpenOnProjectLoad;
        }

        private static string ProjectDontShowPrefKey
        {
            get
            {
                // Scope preference per Unity project with a deterministic hash so it persists reliably
                // across Editor restarts on both Mono and CoreCLR runtimes.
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
            FrameworkWelcomeWindow window = GetWindow<FrameworkWelcomeWindow>(utility: false, title: "Zeff Framework Guide", focus: true);
            window.minSize = new Vector2(620f, 480f);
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

        private void OnGUI()
        {
            DrawHeader();

            EditorGUILayout.Space(4f);
            _selectedTab = GUILayout.Toolbar(_selectedTab, SectionTabs);
            EditorGUILayout.Space(6f);

            _scrollPosition = EditorGUILayout.BeginScrollView(_scrollPosition);
            switch (_selectedTab)
            {
                case 0:
                    DrawQuickStartTab();
                    break;
                case 1:
                    DrawAddressablesTab();
                    break;
                case 2:
                    DrawPoolingTab();
                    break;
                case 3:
                    DrawAudioTab();
                    break;
                case 4:
                    DrawAsyncFlagTab();
                    break;
            }
            EditorGUILayout.EndScrollView();

            DrawFooter();
        }

        private static void DrawHeader()
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("Zeff Studio Framework — Hướng dẫn sử dụng", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Async Backend hiện tại", AsyncBackendInfo.Summary);

            EditorGUILayout.Space(4f);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Mở Framework Debugger", GUILayout.Height(24f)))
            {
                FrameworkDebuggerWindow.Open();
            }

            if (GUILayout.Button("Tạo FrameworkBootstrap trong Scene", GUILayout.Height(24f)))
            {
                CreateBootstrapInActiveScene();
            }

            if (GUILayout.Button("Mở tài liệu Handoff", GUILayout.Height(24f)))
            {
                OpenHandoffDocument();
            }
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.EndVertical();
        }

        private static void DrawQuickStartTab()
        {
            EditorGUILayout.LabelField("Thiết lập nhanh trong 4 bước", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "Framework không dùng Singleton global. Mọi service (Addressables, Pooling, Audio) được khởi tạo và dọn dẹp tường minh qua FrameworkBootstrap / FrameworkServices.",
                MessageType.Info);

            DrawStepBox(
                "Bước 1 — Thêm FrameworkBootstrap vào scene khởi động",
                "• Bấm nút 'Tạo FrameworkBootstrap trong Scene' ở thanh trên, hoặc tự gắn component FrameworkBootstrap vào một GameObject gốc.\n" +
                "• Bật 'Dont Destroy On Load' nếu muốn dùng xuyên suốt các scene, và bật 'Dispose Scene Pools On Unload' để tự dọn pool theo scene.");

            DrawStepBox(
                "Bước 2 — Cấu hình Audio (tùy chọn)",
                "• Tạo asset: Assets -> Create -> Zeff Studio -> Framework -> Audio Config.\n" +
                "• Gán AudioMixer & AudioMixerGroup (nếu project đã có) rồi kéo vào FrameworkBootstrap.\n" +
                "• Nếu project đã có AudioSource nhạc nền hoặc prefab SFX riêng, kéo vào các ô Existing Source trên FrameworkBootstrap để tái sử dụng.");

            DrawStepBox(
                "Bước 3 — Truyền tham chiếu FrameworkBootstrap / FrameworkServices",
                "• Kéo FrameworkBootstrap vào MonoBehaviour controller (hoặc đăng ký bootstrap.Services vào DI container như VContainer/Zenject).\n" +
                "• Thứ tự khởi tạo: Addressables -> Pools -> Audio.\n" +
                "• Thứ tự dọn dẹp khi OnDestroy: Audio -> Pools -> Addressables.");

            DrawStepBox(
                "Bước 4 — Debug trực tiếp trong Play Mode",
                "• Mở Window -> Zeff Studio -> Framework Debugger.\n" +
                "• Theo dõi thời gian thực số lượng AssetLease/InstanceLease, Active/Idle của từng Pool, âm lượng và clip đang phát của Music/SFX.\n" +
                "• Có thể import mẫu chạy thử tại Package Manager -> Zeff Studio Framework -> Samples -> Basic Usage.");
        }

        private static void DrawAddressablesTab()
        {
            EditorGUILayout.LabelField("Module Addressables — Quyền sở hữu Lease rõ ràng", EditorStyles.boldLabel);

            DrawStepBox(
                "Quy tắc bắt buộc",
                "• Mỗi lần LoadAssetAsync<T> trả về AssetLease<T>; InstantiateAsync trả về InstanceLease.\n" +
                "• Caller GIỮ lease trong suốt thời gian dùng asset và gọi lease.Release() (hoặc gom vào LeaseBag rồi gọi _leases.Dispose() trong OnDestroy).\n" +
                "• Luôn truyền CancellationToken (destroyCancellationToken hoặc SceneCancellationScope.CreateForScene) để tự release handle nếu rời scene giữa chừng.\n" +
                "• Không gọi trực tiếp AssetReference.LoadAssetAsync(); hãy truyền AssetReference vào services.Addressables.LoadAssetAsync<T>(assetRef, ct).");

            DrawCodeSnippet(
                "private readonly LeaseBag _leases = new LeaseBag();\n\n" +
                "async Task LoadIconAsync(FrameworkServices services, AssetReferenceT<Sprite> iconRef)\n" +
                "{\n" +
                "    using var scope = SceneCancellationScope.CreateForScene(gameObject.scene, destroyCancellationToken);\n" +
                "    AssetLease<Sprite> lease = _leases.Add(\n" +
                "        await services.Addressables.LoadAssetAsync<Sprite>(iconRef, scope.Token));\n" +
                "    image.sprite = lease.Asset;\n" +
                "}\n\n" +
                "void OnDestroy() => _leases.Dispose();");
        }

        private static void DrawPoolingTab()
        {
            EditorGUILayout.LabelField("Module Pooling — Reset state & Đóng pool an toàn", EditorStyles.boldLabel);

            DrawStepBox(
                "Phân chia trách nhiệm Reset State",
                "• Pool tự xử lý: SetParent, Position/Rotation, SetActive(true) TRƯỚC OnRentFromPool(); gọi OnReturnToPool() khi còn active, rồi SetActive(false) và reset localTransform.\n" +
                "• Component triển khai IPoolable tự reset state gameplay (HP, vận tốc, timer, particle, event).\n" +
                "• Double-return: Pool dùng HashSet kiểm tra O(1), bỏ qua + cảnh báo (hoặc throw nếu chọn PoolDuplicateReturnPolicy.ThrowException).");

            DrawStepBox(
                "AddressablesPrefabPool<T>",
                "• Giữ AssetLease<GameObject> trong suốt vòng đời mọi instance.\n" +
                "• Khi gọi Dispose() (hoặc scene unload nếu đăng ký ownerScene): hủy hết instance đang mượn (active) + instance đang chờ (idle) TRƯỚC, rồi mới release Addressables.");

            DrawCodeSnippet(
                "var pool = services.Pools.CreateAddressablesPrefabPool<PooledProjectileExample>(\n" +
                "    projectilePrefabRef,\n" +
                "    new PoolOptions { PoolName = \"[Pool] Projectile\", MaxSize = 32 },\n" +
                "    ownerScene: gameObject.scene);\n\n" +
                "await pool.PrewarmAsync(8, ct);\n" +
                "var bullet = pool.Rent(spawnPos, spawnRot);\n" +
                "pool.Return(bullet);");
        }

        private static void DrawAudioTab()
        {
            EditorGUILayout.LabelField("Module Audio — Tách BGM và SFX dùng Pool", EditorStyles.boldLabel);

            DrawStepBox(
                "MusicPlayer (Nhạc nền) vs SfxPlayer (Hiệu ứng)",
                "• MusicPlayer: hỗ trợ crossfade 2 kênh. Khi chuyển bài có fade, lease của bài cũ được giữ nguyên cho tới khi fade-out xong mới release.\n" +
                "• SfxPlayer: mượn PooledAudioSource từ pool; chỉ trả source về pool sau khi phát xong hoặc bị Stop() (không trả nhầm khi Pause hoặc AudioListener.pause).\n" +
                "• Clip Addressables của SFX: mỗi lượt phát giữ 1 lease độc lập -> nếu nhiều SFX phát chồng cùng 1 clip, clip chỉ unload khi lượt phát cuối kết thúc.\n" +
                "• Tạo AudioCue: Assets -> Create -> Zeff Studio -> Framework -> Audio Cue (hỗ trợ cả Direct AudioClip lẫn AssetReferenceT<AudioClip>).");

            DrawCodeSnippet(
                "services.Audio.Volume.SetMasterVolume(0.8f);\n" +
                "await services.Audio.Music.PlayCueAsync(bgmCue, cancellationToken: ct);\n\n" +
                "AudioPlaybackHandle sfx = await services.Audio.Sfx.PlayCueAsync(shootCue, transform.position, ct);\n" +
                "sfx.Stop(); // An toàn ngay cả khi AudioSource đã được tái sử dụng cho âm thanh khác.");
        }

        private static void DrawAsyncFlagTab()
        {
            EditorGUILayout.LabelField("Tách Task và UniTask bằng Flag biên dịch", EditorStyles.boldLabel);

            DrawStepBox(
                "Cách hoạt động của cờ ZEFF_UNITASK",
                "• Mặc định (không cài UniTask): toàn bộ API System.Threading.Tasks.Task hoạt động bình thường, không phụ thuộc UniTask.\n" +
                "• Khi cài com.cysharp.unitask (UPM): versionDefines tự bật ZEFF_UNITASK và kích hoạt ZeffStudio.Framework.UniTask (các hàm *UniTaskAsync không cấp phát Task).\n" +
                "• Nếu cài UniTask thủ công (.unitypackage): bấm 'Toggle ZEFF_UNITASK' bên dưới.\n" +
                "• Nếu đã cài UniTask nhưng muốn tắt nhánh UniTask của framework: bấm 'Toggle ZEFF_DISABLE_UNITASK'.");

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Toggle ZEFF_UNITASK", GUILayout.Height(26f)))
            {
                AsyncFlagMenuItems.ToggleUniTaskFlag();
            }

            if (GUILayout.Button("Toggle ZEFF_DISABLE_UNITASK", GUILayout.Height(26f)))
            {
                AsyncFlagMenuItems.ToggleDisableUniTaskFlag();
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(6f);
            DrawCodeSnippet(
                "#if ZEFF_UNITASK && !ZEFF_DISABLE_UNITASK\n" +
                "using Cysharp.Threading.Tasks;\n" +
                "using ZeffStudio.Framework.UniTaskIntegration;\n" +
                "AssetLease<Sprite> lease = await services.Addressables.LoadAssetUniTaskAsync<Sprite>(key, ct);\n" +
                "#else\n" +
                "AssetLease<Sprite> lease = await services.Addressables.LoadAssetAsync<Sprite>(key, ct);\n" +
                "#endif");
        }

        private void DrawFooter()
        {
            EditorGUILayout.Space(4f);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.BeginHorizontal();

            bool currentDontShow = DontShowAgain;
            bool updatedDontShow = GUILayout.Toggle(currentDontShow, " Không hiện lại khi mở project");
            if (updatedDontShow != currentDontShow)
            {
                DontShowAgain = updatedDontShow;
            }

            GUILayout.FlexibleSpace();

            if (GUILayout.Button("Không hiện lại nữa", GUILayout.Width(145f), GUILayout.Height(24f)))
            {
                DontShowAgain = true;
                Close();
                return;
            }

            if (GUILayout.Button("Đóng", GUILayout.Width(75f), GUILayout.Height(24f)))
            {
                Close();
            }

            EditorGUILayout.EndHorizontal();
            EditorGUILayout.LabelField(
                $"Mở lại bất cứ lúc nào tại: {MenuPath}",
                EditorStyles.miniLabel);
            EditorGUILayout.EndVertical();
        }

        private static void DrawStepBox(string title, string body)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
            EditorGUILayout.LabelField(body, EditorStyles.wordWrappedLabel);
            EditorGUILayout.EndVertical();
            EditorGUILayout.Space(3f);
        }

        private static void DrawCodeSnippet(string code)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.SelectableLabel(
                code,
                EditorStyles.wordWrappedMiniLabel,
                GUILayout.MinHeight(120f));
            EditorGUILayout.EndVertical();
        }

        private static void CreateBootstrapInActiveScene()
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
                Debug.Log("[Zeff.Editor] Đã tìm thấy FrameworkBootstrap có sẵn trong scene hiện tại.", existing);
                return;
            }

            var go = new GameObject("FrameworkBootstrap");
            Undo.RegisterCreatedObjectUndo(go, "Create FrameworkBootstrap");
            go.AddComponent<FrameworkBootstrap>();
            Selection.activeGameObject = go;
            EditorGUIUtility.PingObject(go);
            Debug.Log("[Zeff.Editor] Đã tạo FrameworkBootstrap trong scene hiện tại.", go);
        }

        private static void OpenHandoffDocument()
        {
            const string packageRelativePath = "Packages/com.zeffstudio.framework/docs/FRAMEWORK_HANDOFF.md";
            string fullPath = Path.GetFullPath(packageRelativePath);
            if (!File.Exists(fullPath))
            {
                // Fallback when package is placed under Assets/
                string assetsFallback = Path.GetFullPath(Path.Combine(Application.dataPath ?? string.Empty, "docs/FRAMEWORK_HANDOFF.md"));
                if (File.Exists(assetsFallback))
                {
                    fullPath = assetsFallback;
                }
            }

            if (File.Exists(fullPath))
            {
                EditorUtility.OpenWithDefaultApp(fullPath);
            }
            else
            {
                Debug.LogWarning($"[Zeff.Editor] Không tìm thấy file handoff tại '{packageRelativePath}'.");
            }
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
