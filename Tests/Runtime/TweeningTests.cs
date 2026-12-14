using System;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.SceneFlow;
using ZeffStudio.Framework.Timing;
using ZeffStudio.Framework.Tweening;

namespace ZeffStudio.Framework.Tests
{
    public sealed class TweeningTests
    {
        private sealed class FakeTimeScaleSink : ITimeScaleSink
        {
            public float TimeScale { get; set; } = 1f;
        }

        [Test]
        public async Task TweenService_RespectsPausedScaledVsUnscaledTime_SupportsAwaitCancelCompleteAndSceneTransition()
        {
            var logger = new FrameworkLogger(FrameworkLogLevel.None);
            using var time = new TimeService(new FakeTimeScaleSink(), logger);
            using var tweens = new TweenService(time, logger);

            // 1. Paused TimeService freezes scaled tweens while unscaled tweens still run & await.
            float scaledVal = 0f;
            bool scaledDone = false;
            TweenHandle scaledTween = tweens.TweenFloat(
                0f,
                10f,
                1.0f,
                v => scaledVal = v,
                Ease.Linear,
                useUnscaledTime: false,
                onComplete: () => scaledDone = true);

            float unscaledVal = 0f;
            TweenHandle unscaledTween = tweens.TweenFloat(
                0f,
                100f,
                1.0f,
                v => unscaledVal = v,
                Ease.Linear,
                useUnscaledTime: true);
            Task unscaledAwait = unscaledTween.AwaitAsync();

            using (time.Scale.AcquirePauseLease("PauseMenu"))
            {
                tweens.Tick(0.5f);
                Assert.AreEqual(0f, scaledVal, 0.001f);
                Assert.AreEqual(50f, unscaledVal, 0.001f);

                tweens.Tick(0.5f);
                await unscaledAwait;
                Assert.AreEqual(100f, unscaledVal, 0.001f);
                Assert.AreEqual(0f, scaledVal, 0.001f);
                Assert.IsFalse(unscaledTween.IsValid);
            }

            // Now unpaused: scaled tween advances and finishes.
            tweens.Tick(0.4f);
            Assert.AreEqual(4f, scaledVal, 0.001f);
            tweens.Tick(0.6f);
            await scaledTween.AwaitAsync();
            Assert.IsTrue(scaledDone);
            Assert.AreEqual(10f, scaledVal, 0.001f);

            // 2. Pause, Resume, Cancel, and Complete.
            float pVal = 0f;
            TweenHandle pausedHandle = tweens.TweenFloat(0f, 1f, 1.0f, v => pVal = v, Ease.Linear, useUnscaledTime: true);
            pausedHandle.Pause();
            Assert.IsTrue(pausedHandle.IsPaused);
            tweens.Tick(0.5f);
            Assert.AreEqual(0f, pVal, 0.001f);

            pausedHandle.Resume();
            Assert.IsFalse(pausedHandle.IsPaused);
            tweens.Tick(0.5f);
            Assert.AreEqual(0.5f, pVal, 0.001f);

            Assert.IsTrue(pausedHandle.Complete(invokeUpdateAtEnd: true));
            Assert.AreEqual(1f, pVal, 0.001f);
            Assert.AreEqual(0, tweens.ActiveTweenCount);

            TweenHandle cancelHandle = tweens.TweenFloat(0f, 1f, 1.0f, _ => { }, Ease.Linear, useUnscaledTime: true);
            Task cancelAwait = cancelHandle.AwaitAsync();
            Assert.IsTrue(cancelHandle.Cancel());

            bool caughtCancel = false;
            try
            {
                await cancelAwait;
            }
            catch (OperationCanceledException)
            {
                caughtCancel = true;
            }
            Assert.IsTrue(caughtCancel);

            // 3. CanvasGroupSceneTransition fades in/out and toggles raycast blocking.
            var overlayGo = new GameObject("FadeOverlay");
            CanvasGroup cg = overlayGo.AddComponent<CanvasGroup>();
            cg.alpha = 0f;
            cg.blocksRaycasts = false;
            cg.interactable = false;

            float lastProgress = -1f;
            ISceneTransition transition = new CanvasGroupSceneTransition(tweens, cg, fadeSeconds: 0.5f, onProgress: p => lastProgress = p, ease: Ease.Linear);

            Task beginTask = transition.BeginTransitionAsync(CancellationToken.None);
            Assert.IsTrue(cg.blocksRaycasts);
            tweens.Tick(0.25f);
            Assert.AreEqual(0.5f, cg.alpha, 0.01f);
            tweens.Tick(0.25f);
            await beginTask;
            Assert.AreEqual(1f, cg.alpha, 0.01f);

            transition.ReportProgress(0.75f);
            Assert.AreEqual(0.75f, lastProgress, 0.001f);

            Task endTask = transition.EndTransitionAsync(CancellationToken.None);
            tweens.Tick(0.5f);
            await endTask;
            Assert.AreEqual(0f, cg.alpha, 0.01f);
            Assert.IsFalse(cg.blocksRaycasts);
            Assert.IsFalse(cg.interactable);
        }
    }
}
