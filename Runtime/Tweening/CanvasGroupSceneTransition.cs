using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using ZeffStudio.Framework.SceneFlow;

namespace ZeffStudio.Framework.Tweening
{
    /// <summary>
    /// Ready-to-use <see cref="ISceneTransition"/> implementation fading a <see cref="CanvasGroup"/>
    /// overlay using <see cref="TweenService"/> with unscaled time so transitions animate even while paused.
    /// </summary>
    public sealed class CanvasGroupSceneTransition : ISceneTransition
    {
        private readonly TweenService _tweens;
        private readonly CanvasGroup _canvasGroup;
        private readonly float _fadeSeconds;
        private readonly Action<float> _onProgress;
        private readonly Ease _ease;

        public CanvasGroupSceneTransition(
            TweenService tweens,
            CanvasGroup canvasGroup,
            float fadeSeconds = 0.25f,
            Action<float> onProgress = null,
            Ease ease = Ease.OutQuad)
        {
            _tweens = tweens ?? throw new ArgumentNullException(nameof(tweens));
            _canvasGroup = canvasGroup;
            _fadeSeconds = fadeSeconds > 0f ? fadeSeconds : 0f;
            _onProgress = onProgress;
            _ease = ease;
        }

        public async Task BeginTransitionAsync(CancellationToken cancellationToken)
        {
            if (_canvasGroup == null)
            {
                return;
            }

            _canvasGroup.blocksRaycasts = true;
            _canvasGroup.interactable = true;
            _onProgress?.Invoke(0f);

            await _tweens.FadeCanvasGroupAsync(
                _canvasGroup,
                targetAlpha: 1f,
                durationSeconds: _fadeSeconds,
                ease: _ease,
                useUnscaledTime: true,
                cancellationToken: cancellationToken);
        }

        public void ReportProgress(float progress01)
        {
            _onProgress?.Invoke(Mathf.Clamp01(progress01));
        }

        public async Task EndTransitionAsync(CancellationToken cancellationToken)
        {
            if (_canvasGroup == null)
            {
                return;
            }

            try
            {
                await _tweens.FadeCanvasGroupAsync(
                    _canvasGroup,
                    targetAlpha: 0f,
                    durationSeconds: _fadeSeconds,
                    ease: _ease,
                    useUnscaledTime: true,
                    cancellationToken: cancellationToken);
            }
            finally
            {
                if (_canvasGroup != null)
                {
                    _canvasGroup.blocksRaycasts = false;
                    _canvasGroup.interactable = false;
                }
            }
        }
    }
}
