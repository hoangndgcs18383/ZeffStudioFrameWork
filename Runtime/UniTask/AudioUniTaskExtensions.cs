#if ZEFF_UNITASK && !ZEFF_DISABLE_UNITASK
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using ZeffStudio.Framework.Audio;

namespace ZeffStudio.Framework.UniTaskIntegration
{
    /// <summary>
    /// UniTask extensions for <see cref="MusicPlayer"/> and <see cref="SfxPlayer"/>.
    /// Enabled only when <c>ZEFF_UNITASK</c> is active and <c>ZEFF_DISABLE_UNITASK</c> is unset.
    /// </summary>
    public static class AudioUniTaskExtensions
    {
        public static UniTask PlayUniTaskAsync(
            this MusicPlayer player,
            object addressablesKey,
            MusicPlayOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            if (player == null)
            {
                throw new ArgumentNullException(nameof(player));
            }

            var utcs = new UniTaskCompletionSource();
            player.BeginPlayAddressable(
                addressablesKey,
                options ?? MusicPlayOptions.Default,
                cancellationToken,
                onStarted: () => utcs.TrySetResult(),
                onFailed: ex => utcs.TrySetException(ex),
                onCanceled: () => utcs.TrySetCanceled(cancellationToken));
            return utcs.Task;
        }

        public static UniTask PlayCueUniTaskAsync(
            this MusicPlayer player,
            AudioCue cue,
            MusicPlayOptions? optionsOverride = null,
            CancellationToken cancellationToken = default)
        {
            if (player == null)
            {
                throw new ArgumentNullException(nameof(player));
            }

            if (cue == null)
            {
                throw new ArgumentNullException(nameof(cue));
            }

            MusicPlayOptions resolved = optionsOverride ?? new MusicPlayOptions
            {
                Volume = cue.volume,
                Loop = cue.loop,
                FadeSeconds = -1f,
                MixerGroupOverride = cue.mixerGroupOverride
            };

            if (cue.HasDirectClip)
            {
                player.Play(cue.directClip, resolved);
                return UniTask.CompletedTask;
            }

            if (cue.HasAddressableClip)
            {
                return player.PlayUniTaskAsync(cue.addressableClip, resolved, cancellationToken);
            }

            return UniTask.CompletedTask;
        }

        public static UniTask<AudioPlaybackHandle> PlayUniTaskAsync(
            this SfxPlayer player,
            object addressablesKey,
            SfxPlayOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            if (player == null)
            {
                throw new ArgumentNullException(nameof(player));
            }

            var utcs = new UniTaskCompletionSource<AudioPlaybackHandle>();
            player.BeginPlayAddressable(
                addressablesKey,
                options ?? SfxPlayOptions.Default,
                cancellationToken,
                onStarted: handle => utcs.TrySetResult(handle),
                onFailed: ex => utcs.TrySetException(ex),
                onCanceled: () => utcs.TrySetCanceled(cancellationToken));
            return utcs.Task;
        }

        public static UniTask<AudioPlaybackHandle> PlayCueUniTaskAsync(
            this SfxPlayer player,
            AudioCue cue,
            Vector3? worldPosition = null,
            CancellationToken cancellationToken = default)
        {
            if (player == null)
            {
                throw new ArgumentNullException(nameof(player));
            }

            if (cue == null)
            {
                throw new ArgumentNullException(nameof(cue));
            }

            SfxPlayOptions options = SfxPlayOptions.FromCue(cue, worldPosition);
            if (cue.HasDirectClip)
            {
                return UniTask.FromResult(player.Play(cue.directClip, options));
            }

            if (cue.HasAddressableClip)
            {
                return player.PlayUniTaskAsync(cue.addressableClip, options, cancellationToken);
            }

            return UniTask.FromResult(AudioPlaybackHandle.Invalid);
        }

        public static UniTask<AudioPlaybackHandle> PlayCueAttachedUniTaskAsync(
            this SfxPlayer player,
            AudioCue cue,
            Transform followTarget,
            CancellationToken cancellationToken = default)
        {
            if (player == null)
            {
                throw new ArgumentNullException(nameof(player));
            }

            if (cue == null)
            {
                throw new ArgumentNullException(nameof(cue));
            }

            SfxPlayOptions options = SfxPlayOptions.FromCueAttached(cue, followTarget);
            if (cue.HasDirectClip)
            {
                return UniTask.FromResult(player.Play(cue.directClip, options));
            }

            if (cue.HasAddressableClip)
            {
                return player.PlayUniTaskAsync(cue.addressableClip, options, cancellationToken);
            }

            return UniTask.FromResult(AudioPlaybackHandle.Invalid);
        }

        public static UniTask StartUniTaskAsync(
            this MusicPlaylistPlayer playlist,
            int startIndex = 0,
            CancellationToken cancellationToken = default)
        {
            if (playlist == null)
            {
                throw new ArgumentNullException(nameof(playlist));
            }

            return ToUniTask(playlist.StartAsync(startIndex, cancellationToken), cancellationToken);
        }

        public static UniTask NextUniTaskAsync(
            this MusicPlaylistPlayer playlist,
            CancellationToken cancellationToken = default)
        {
            if (playlist == null)
            {
                throw new ArgumentNullException(nameof(playlist));
            }

            return ToUniTask(playlist.NextAsync(cancellationToken), cancellationToken);
        }

        private static UniTask ToUniTask(System.Threading.Tasks.Task task, CancellationToken cancellationToken)
        {
            var utcs = new UniTaskCompletionSource();
            if (task.IsCompleted)
            {
                Resolve(task, utcs, cancellationToken);
                return utcs.Task;
            }

            task.GetAwaiter().OnCompleted(() => Resolve(task, utcs, cancellationToken));
            return utcs.Task;
        }

        private static void Resolve(System.Threading.Tasks.Task task, UniTaskCompletionSource utcs, CancellationToken cancellationToken)
        {
            if (task.IsCanceled)
            {
                utcs.TrySetCanceled(cancellationToken);
            }
            else if (task.IsFaulted)
            {
                utcs.TrySetException(task.Exception != null ? task.Exception.GetBaseException() : new InvalidOperationException("Playlist operation failed."));
            }
            else
            {
                utcs.TrySetResult();
            }
        }
    }
}
#endif
