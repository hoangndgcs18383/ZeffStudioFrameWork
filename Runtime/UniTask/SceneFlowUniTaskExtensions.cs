#if ZEFF_UNITASK && !ZEFF_DISABLE_UNITASK
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using ZeffStudio.Framework.SceneFlow;

namespace ZeffStudio.Framework.UniTaskIntegration
{
    /// <summary>
    /// Zero-Task-allocation UniTask extensions for <see cref="SceneFlowService"/> and <see cref="SceneLease"/>.
    /// Enabled only when <c>ZEFF_UNITASK</c> is active and <c>ZEFF_DISABLE_UNITASK</c> is not set.
    /// </summary>
    public static class SceneFlowUniTaskExtensions
    {
        public static UniTask<SceneLease> LoadSceneUniTaskAsync(
            this SceneFlowService sceneFlow,
            SceneLoadRequest request,
            IProgress<float> progress = null,
            ISceneTransition transition = null,
            CancellationToken cancellationToken = default)
        {
            if (sceneFlow == null)
            {
                throw new ArgumentNullException(nameof(sceneFlow));
            }

            PendingSceneOperation<SceneLease> pending =
                sceneFlow.BeginLoadScene(request, progress, transition, cancellationToken);
            return ToUniTask(pending, progress, transition, cancellationToken);
        }

        public static UniTask<bool> UnloadSceneUniTaskAsync(
            this SceneFlowService sceneFlow,
            SceneLease lease,
            CancellationToken cancellationToken = default)
        {
            if (sceneFlow == null)
            {
                throw new ArgumentNullException(nameof(sceneFlow));
            }

            if (lease == null)
            {
                var empty = new UniTaskCompletionSource<bool>();
                empty.TrySetResult(false);
                return empty.Task;
            }

            PendingSceneOperation<bool> pending = sceneFlow.BeginUnloadLease(lease, cancellationToken);
            return ToUniTask(pending, null, null, cancellationToken);
        }

        public static UniTask<bool> UnloadUniTaskAsync(
            this SceneLease lease,
            CancellationToken cancellationToken = default)
        {
            if (lease == null)
            {
                var empty = new UniTaskCompletionSource<bool>();
                empty.TrySetResult(false);
                return empty.Task;
            }

            PendingSceneOperation<bool> pending = lease.BeginUnload(cancellationToken);
            return ToUniTask(pending, null, null, cancellationToken);
        }

        private static UniTask<TResult> ToUniTask<TResult>(
            PendingSceneOperation<TResult> pending,
            IProgress<float> progress,
            ISceneTransition transition,
            CancellationToken cancellationToken)
        {
            var utcs = new UniTaskCompletionSource<TResult>();
            pending.Subscribe(
                result =>
                {
                    progress?.Report(1f);
                    transition?.ReportProgress(1f);
                    utcs.TrySetResult(result);
                },
                error => utcs.TrySetException(error),
                () => utcs.TrySetCanceled(cancellationToken));
            return utcs.Task;
        }
    }
}
#endif
