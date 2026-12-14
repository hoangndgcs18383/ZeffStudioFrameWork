using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using ZeffStudio.Framework.Audio;
using ZeffStudio.Framework.Bootstrap;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.InputRouting;
using ZeffStudio.Framework.Localization;
using ZeffStudio.Framework.Networking;
using ZeffStudio.Framework.Save;
using ZeffStudio.Framework.StateMachine;
using ZeffStudio.Framework.Tweening;
using ZeffStudio.Framework.UI;

namespace ZeffStudio.Framework.Samples.MiniGameFlow
{
    [Serializable]
    public sealed class MiniGameSaveData
    {
        public int highScore;
        public string lastPlayerName;
    }

    public sealed class MiniGameContext
    {
        public FrameworkServices Services;
        public int Score;
        public IDisposable GameplayInputBlock;
    }

    /// <summary>
    /// End-to-end sample demonstrating how Batch 1-6 modules cooperate without global Singletons:
    /// AsyncStateMachine, Time pause leases, Input routing, ProtectedSaveStorage multi-slot,
    /// Audio playlist + 3D attached SFX + ducking, Localization, RedDot, UI Dialog/Toasts,
    /// Tweening, HTTP TextureLease, Analytics &amp; breadcrumbs, and In-Game Debug Overlay.
    /// </summary>
    public sealed class MiniGameFlowController : MonoBehaviour
    {
        [Header("Required Host")]
        [SerializeField] private FrameworkBootstrap bootstrap;

        [Header("Optional Scene References")]
        [SerializeField] private CanvasGroup fadeOverlay;
        [SerializeField] private RawImage avatarImage;
        [SerializeField] private AudioCue bgmTrackA;
        [SerializeField] private AudioCue bgmTrackB;
        [SerializeField] private AudioCue engineLoopSfx;
        [SerializeField] private Transform movingAudioTarget;
        [SerializeField] private string avatarUrl = "";
        [SerializeField] private string confirmDialogAddressableKey = "ui/confirm_dialog";
        [SerializeField] private string toastAddressableKey = "ui/toast";

        private readonly LeaseBag _leases = new LeaseBag();
        private AsyncStateMachine<MiniGameContext> _fsm;
        private SaveService _protectedSave;
        private CancellationTokenSource _destroyCts;

        private void Start()
        {
            if (bootstrap == null)
            {
                Debug.LogWarning("[MiniGameFlow] Assign FrameworkBootstrap in the Inspector before entering Play Mode.");
                return;
            }

            _destroyCts = new CancellationTokenSource();
            FrameworkServices services = bootstrap.Services;
            services.UI.Toasts.DefaultToastKey = toastAddressableKey;

            // Optional encrypted multi-slot save wrapper (use per-project/user secret key in production).
            var rawStorage = new AtomicFileSaveStorage();
            var encryptedStorage = new ProtectedSaveStorage(rawStorage, "replace-with-project-secret-key-min-16");
            _protectedSave = new SaveService(encryptedStorage, logger: services.Logger);

            // Localization + RedDot reactive bindings cleaned up automatically in OnDestroy via LeaseBag.
            var defaultVi = new MemoryLocalizationTable("vi", new[]
            {
                new LocalizationEntry("game.saved", "Đã lưu điểm cao: {0}"),
                new LocalizationEntry("game.pause", "Đã tạm dừng")
            });
            services.Localization.SetTable(defaultVi);
            _leases.Add(services.RedDot.BindFlag("Menu/Rewards", active =>
            {
                Debug.Log($"[MiniGameFlow] Reward badge active = {active}");
            }));
            services.RedDot.SetFlag("Menu/Rewards/DailyLogin", true);

            // Audio playlist (auto-advances when non-looping tracks end).
            var entries = new List<MusicPlaylistEntry>();
            if (bgmTrackA != null) entries.Add(MusicPlaylistEntry.FromCue(bgmTrackA));
            if (bgmTrackB != null) entries.Add(MusicPlaylistEntry.FromCue(bgmTrackB));
            if (entries.Count > 0)
            {
                services.Audio.Playlist.SetEntries(entries);
                _ = services.Audio.Playlist.StartAsync(0, _destroyCts.Token);
            }

            // Optional 3D follow SFX attached to a moving Transform.
            if (engineLoopSfx != null && movingAudioTarget != null)
            {
                _ = services.Audio.Sfx.PlayCueAttachedAsync(engineLoopSfx, movingAudioTarget, _destroyCts.Token);
            }

            // Optional remote avatar TextureLease (automatically destroyed on OnDestroy via LeaseBag).
            if (!string.IsNullOrWhiteSpace(avatarUrl) && avatarImage != null)
            {
                _ = LoadAvatarAsync(services, avatarUrl, _destroyCts.Token);
            }

            // Analytics breadcrumb + event.
            services.Analytics.AddBreadcrumb("MiniGame", "Initialized flow");
            services.Analytics.Track("minigame_started");

            // State machine: Menu -> Playing -> Result.
            var context = new MiniGameContext { Services = services };
            _fsm = new AsyncStateMachine<MiniGameContext>(context, services.Logger);
            _ = _fsm.ChangeStateAsync(new MenuState(), StateTransitionPolicy.CancelAndReplace, _destroyCts.Token);
        }

        private void Update()
        {
            _fsm?.Tick(Time.unscaledDeltaTime);
        }

        public async void SaveHighScore(int score)
        {
            if (bootstrap == null || _protectedSave == null)
            {
                return;
            }

            FrameworkServices services = bootstrap.Services;
            var payload = new MiniGameSaveData { highScore = score, lastPlayerName = "Player" };
            bool saved = await _protectedSave.SaveAsync("slot_1", payload, schemaVersion: 1, cancellationToken: _destroyCts.Token);
            if (saved)
            {
                string msg = services.Localization.Format("game.saved", score);
                services.UI.Toasts.Enqueue(msg, durationSeconds: 2f);
                services.Analytics.Track("highscore_saved", new Dictionary<string, object> { { "score", score } });
            }
        }

        public async void RequestExitWithConfirmation()
        {
            if (bootstrap == null)
            {
                return;
            }

            FrameworkServices services = bootstrap.Services;
            using (services.Time.Scale.AcquirePauseLease("ExitDialog"))
            using (services.Audio.Music.AcquireDuckLease(duckScale: 0.25f, fadeSeconds: 0.2f))
            {
                DialogChoice choice = await services.UI.ConfirmAsync(
                    confirmDialogAddressableKey,
                    "Thoát màn chơi",
                    "Bạn có muốn lưu điểm cao trước khi quay về menu?",
                    lifetime: UIViewLifetime.Pooled,
                    cancellationToken: _destroyCts.Token);

                if (choice == DialogChoice.Confirm)
                {
                    SaveHighScore(1200);
                }
            }

            if (fadeOverlay != null)
            {
                await services.Tweens.FadeCanvasGroupAsync(fadeOverlay, 0f, 0.25f, cancellationToken: _destroyCts.Token);
            }
        }

        private async Task LoadAvatarAsync(FrameworkServices services, string url, CancellationToken ct)
        {
            try
            {
                TextureLease lease = _leases.Add(await services.Network.LoadTextureAsync(url, useCache: true, cancellationToken: ct));
                if (avatarImage != null)
                {
                    avatarImage.texture = lease.Texture;
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                services.Analytics.RecordException(ex, "AvatarLoad");
            }
        }

        private void OnDestroy()
        {
            _destroyCts?.Cancel();
            _destroyCts?.Dispose();
            _fsm?.Dispose();
            _leases.Dispose();
        }

        private sealed class MenuState : AsyncStateBase<MiniGameContext>
        {
            public override Task EnterAsync(MiniGameContext context, CancellationToken cancellationToken)
            {
                context.GameplayInputBlock = context.Services.Input.BlockGameplay("MenuState");
                context.Services.Analytics.AddBreadcrumb("FSM", "Entered MenuState");
                return Task.CompletedTask;
            }

            public override Task ExitAsync(MiniGameContext context, CancellationToken cancellationToken)
            {
                context.GameplayInputBlock?.Dispose();
                context.GameplayInputBlock = null;
                return Task.CompletedTask;
            }
        }
    }
}
