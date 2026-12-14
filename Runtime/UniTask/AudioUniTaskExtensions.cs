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
    }
}
#endif
