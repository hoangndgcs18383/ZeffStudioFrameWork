using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.Timing;

namespace ZeffStudio.Framework.Sequencing
{
    /// <summary>
    /// Compiled immutable pipeline produced by <see cref="AsyncSequenceBuilder.Build"/>.
    /// Reusable across multiple runs; executes steps sequentially with progress reporting
    /// and LIFO rollback on failure when steps implement <see cref="ICompensatableStep"/>.
    /// </summary>
    public sealed class AsyncSequence : IAsyncStep
    {
        private const string LogModule = "Sequencing";

        private readonly IAsyncStep[] _steps;
        private readonly FrameworkLogger _logger;

        public string Name { get; }
        public int StepCount => _steps.Length;

        internal AsyncSequence(string name, IAsyncStep[] steps, FrameworkLogger logger)
        {
            Name = string.IsNullOrEmpty(name) ? "Sequence" : name;
            _steps = steps ?? Array.Empty<IAsyncStep>();
            _logger = logger ?? new FrameworkLogger();
        }

        public Task ExecuteAsync(CancellationToken cancellationToken = default)
        {
            return ExecuteAsync(cancellationToken, progress: null);
        }

        public async Task ExecuteAsync(CancellationToken cancellationToken, IProgress<float> progress)
        {
            SequenceExecutionResult result = await TryExecuteAsync(
                SequenceFailurePolicy.Abort,
                compensateOnFailure: true,
                progress: progress,
                cancellationToken: cancellationToken);

            if (result.Succeeded)
            {
                return;
            }

            if (result.IsCanceled)
            {
                if (result.FirstError is OperationCanceledException oce)
                {
                    ExceptionDispatchInfo.Capture(oce).Throw();
                }

                throw new OperationCanceledException(cancellationToken);
            }

            if (result.FirstError != null)
            {
                ExceptionDispatchInfo.Capture(result.FirstError).Throw();
            }
        }

        public async Task<SequenceExecutionResult> TryExecuteAsync(
            SequenceFailurePolicy policy = SequenceFailurePolicy.Abort,
            bool compensateOnFailure = true,
            IProgress<float> progress = null,
            CancellationToken cancellationToken = default)
        {
            int total = _steps.Length;
            progress?.Report(0f);

            if (total == 0)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    return new SequenceExecutionResult(
                        succeeded: false,
                        isCanceled: true,
                        completedSteps: 0,
                        totalSteps: 0,
                        firstError: new OperationCanceledException(cancellationToken));
                }

                progress?.Report(1f);
                return new SequenceExecutionResult(true, false, 0, 0, null);
            }

            var completedCompensatables = new List<ICompensatableStep>();
            int completedSteps = 0;
            Exception firstError = null;
            bool isCanceled = false;

            for (int i = 0; i < total; i++)
            {
                IAsyncStep step = _steps[i];
                if (cancellationToken.IsCancellationRequested)
                {
                    isCanceled = true;
                    firstError = firstError ?? new OperationCanceledException(cancellationToken);
                    if (compensateOnFailure)
                    {
                        await CompensateReverseAsync(completedCompensatables);
                    }

                    return new SequenceExecutionResult(false, true, completedSteps, total, firstError);
                }

                try
                {
                    await step.ExecuteAsync(cancellationToken);
                    completedSteps++;

                    if (step is ICompensatableStep compensatable)
                    {
                        completedCompensatables.Add(compensatable);
                    }

                    progress?.Report((i + 1f) / total);
                }
                catch (OperationCanceledException oce)
                {
                    if (firstError == null)
                    {
                        firstError = oce;
                    }

                    if (cancellationToken.IsCancellationRequested || policy == SequenceFailurePolicy.Abort)
                    {
                        isCanceled = cancellationToken.IsCancellationRequested || policy == SequenceFailurePolicy.Abort;
                        _logger.Warning(LogModule, $"Sequence '{Name}' canceled at step '{step.Name}'.");
                        if (compensateOnFailure)
                        {
                            await CompensateReverseAsync(completedCompensatables);
                        }

                        return new SequenceExecutionResult(false, true, completedSteps, total, firstError);
                    }

                    _logger.Warning(LogModule, $"Sequence step '{step.Name}' canceled and skipped (ContinueOnError).");
                    progress?.Report((i + 1f) / total);
                }
                catch (Exception ex)
                {
                    if (firstError == null)
                    {
                        firstError = ex;
                    }

                    _logger.Error(LogModule, $"Sequence '{Name}' step '{step.Name}' failed: {ex.Message}");

                    if (policy == SequenceFailurePolicy.Abort)
                    {
                        if (compensateOnFailure)
                        {
                            await CompensateReverseAsync(completedCompensatables);
                        }

                        return new SequenceExecutionResult(false, false, completedSteps, total, firstError);
                    }

                    progress?.Report((i + 1f) / total);
                }
            }

            return new SequenceExecutionResult(
                succeeded: !isCanceled && firstError == null,
                isCanceled: isCanceled,
                completedSteps: completedSteps,
                totalSteps: total,
                firstError: firstError);
        }

        private async Task CompensateReverseAsync(List<ICompensatableStep> completedCompensatables)
        {
            for (int i = completedCompensatables.Count - 1; i >= 0; i--)
            {
                ICompensatableStep step = completedCompensatables[i];
                try
                {
                    await step.CompensateAsync(CancellationToken.None);
                }
                catch (Exception ex)
                {
                    _logger.Error(
                        LogModule,
                        $"Compensation for step '{step.Name}' in sequence '{Name}' threw: {ex.Message}");
                }
            }
        }
    }

    /// <summary>
    /// Fluent builder for composing pause-aware (<see cref="TimeService"/>) sequential steps,
    /// fan-out parallel branches, retries, timeouts, and LIFO compensating transactions.
    /// </summary>
    public sealed class AsyncSequenceBuilder
    {
        private readonly TimeService _time;
        private readonly FrameworkLogger _logger;
        private readonly List<IAsyncStep> _steps = new List<IAsyncStep>();

        public int StepCount => _steps.Count;

        public AsyncSequenceBuilder(TimeService time = null, FrameworkLogger logger = null)
        {
            _time = time;
            _logger = logger ?? new FrameworkLogger();
        }

        public AsyncSequenceBuilder Do(string name, Action action)
        {
            if (action == null)
            {
                throw new ArgumentNullException(nameof(action));
            }

            _steps.Add(new DelegateAsyncStep(
                string.IsNullOrEmpty(name) ? "Do" : name,
                ct =>
                {
                    ct.ThrowIfCancellationRequested();
                    action();
                    return Task.CompletedTask;
                }));
            return this;
        }

        public AsyncSequenceBuilder Then(IAsyncStep step)
        {
            if (step == null)
            {
                throw new ArgumentNullException(nameof(step));
            }

            _steps.Add(step);
            return this;
        }

        public AsyncSequenceBuilder Then(
            string name,
            Func<CancellationToken, Task> action,
            Func<CancellationToken, Task> compensate = null)
        {
            if (action == null)
            {
                throw new ArgumentNullException(nameof(action));
            }

            _steps.Add(new DelegateAsyncStep(name, action, compensate));
            return this;
        }

        public AsyncSequenceBuilder Delay(float seconds, bool useUnscaledTime = false)
        {
            float clamped = seconds < 0f ? 0f : seconds;
            _steps.Add(new DelegateAsyncStep(
                $"Delay({clamped:0.##}s)",
                ct => SequenceTimeHelper.DelayAsync(_time, clamped, useUnscaledTime, ct)));
            return this;
        }

        public AsyncSequenceBuilder Parallel(string name, params IAsyncStep[] steps)
        {
            if (steps == null)
            {
                throw new ArgumentNullException(nameof(steps));
            }

            var snapshot = new List<IAsyncStep>(steps.Length);
            for (int i = 0; i < steps.Length; i++)
            {
                if (steps[i] == null)
                {
                    throw new ArgumentException($"Parallel step at index {i} is null.", nameof(steps));
                }

                snapshot.Add(steps[i]);
            }

            string stepName = string.IsNullOrEmpty(name) ? "Parallel" : name;
            _steps.Add(new DelegateAsyncStep(stepName, ct => ExecuteParallelAsync(snapshot, ct)));
            return this;
        }

        public AsyncSequenceBuilder Parallel(string name, params Func<CancellationToken, Task>[] actions)
        {
            if (actions == null)
            {
                throw new ArgumentNullException(nameof(actions));
            }

            var steps = new IAsyncStep[actions.Length];
            for (int i = 0; i < actions.Length; i++)
            {
                if (actions[i] == null)
                {
                    throw new ArgumentException($"Parallel action at index {i} is null.", nameof(actions));
                }

                steps[i] = new DelegateAsyncStep($"{(string.IsNullOrEmpty(name) ? "Parallel" : name)}[{i}]", actions[i]);
            }

            return Parallel(name, steps);
        }

        public AsyncSequenceBuilder Retry(
            string name,
            Func<CancellationToken, Task> action,
            int maxRetries,
            float retryDelaySeconds = 0f,
            bool useUnscaledTime = true)
        {
            if (action == null)
            {
                throw new ArgumentNullException(nameof(action));
            }

            int clampedRetries = maxRetries < 0 ? 0 : maxRetries;
            float clampedDelay = retryDelaySeconds < 0f ? 0f : retryDelaySeconds;
            string stepName = string.IsNullOrEmpty(name) ? "Retry" : name;

            _steps.Add(new DelegateAsyncStep(stepName, async ct =>
            {
                int attempt = 0;
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        await action(ct);
                        return;
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception)
                    {
                        if (attempt >= clampedRetries)
                        {
                            throw;
                        }

                        attempt++;
                        if (clampedDelay > 0f)
                        {
                            await SequenceTimeHelper.DelayAsync(_time, clampedDelay, useUnscaledTime, ct);
                        }
                    }
                }
            }));

            return this;
        }

        public AsyncSequenceBuilder WithTimeout(
            string name,
            Func<CancellationToken, Task> action,
            float timeoutSeconds,
            bool useUnscaledTime = true)
        {
            if (action == null)
            {
                throw new ArgumentNullException(nameof(action));
            }

            if (timeoutSeconds <= 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(timeoutSeconds), "Timeout must be greater than zero.");
            }

            string stepName = string.IsNullOrEmpty(name) ? "WithTimeout" : name;
            _steps.Add(new DelegateAsyncStep(stepName, ct => ExecuteWithTimeoutAsync(stepName, action, timeoutSeconds, useUnscaledTime, ct)));
            return this;
        }

        public AsyncSequence Build(string name = "Sequence")
        {
            return new AsyncSequence(name, _steps.ToArray(), _logger);
        }

        public Task ExecuteAsync(CancellationToken cancellationToken = default, IProgress<float> progress = null)
        {
            return Build().ExecuteAsync(cancellationToken, progress);
        }

        public Task<SequenceExecutionResult> TryExecuteAsync(
            SequenceFailurePolicy policy = SequenceFailurePolicy.Abort,
            bool compensateOnFailure = true,
            IProgress<float> progress = null,
            CancellationToken cancellationToken = default)
        {
            return Build().TryExecuteAsync(policy, compensateOnFailure, progress, cancellationToken);
        }

        private static async Task ExecuteParallelAsync(List<IAsyncStep> branches, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (branches.Count == 0)
            {
                return;
            }

            using CancellationTokenSource linkedCts = ct.CanBeCanceled
                ? CancellationTokenSource.CreateLinkedTokenSource(ct)
                : new CancellationTokenSource();

            Exception firstError = null;
            object faultLock = new object();
            var tasks = new Task[branches.Count];

            for (int i = 0; i < branches.Count; i++)
            {
                IAsyncStep branch = branches[i];
                tasks[i] = RunBranchAsync(branch, linkedCts, ex =>
                {
                    lock (faultLock)
                    {
                        if (firstError == null || (firstError is OperationCanceledException && !(ex is OperationCanceledException)))
                        {
                            firstError = ex;
                        }
                    }

                    try
                    {
                        linkedCts.Cancel();
                    }
                    catch (ObjectDisposedException)
                    {
                    }
                });
            }

            await Task.WhenAll(tasks);

            if (ct.IsCancellationRequested)
            {
                throw new OperationCanceledException(ct);
            }

            if (firstError != null)
            {
                ExceptionDispatchInfo.Capture(firstError).Throw();
            }
        }

        private static async Task RunBranchAsync(
            IAsyncStep branch,
            CancellationTokenSource linkedCts,
            Action<Exception> onFailure)
        {
            try
            {
                await branch.ExecuteAsync(linkedCts.Token);
            }
            catch (Exception ex)
            {
                onFailure(ex);
            }
        }

        private async Task ExecuteWithTimeoutAsync(
            string stepName,
            Func<CancellationToken, Task> action,
            float timeoutSeconds,
            bool useUnscaledTime,
            CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();

            using CancellationTokenSource actionCts = ct.CanBeCanceled
                ? CancellationTokenSource.CreateLinkedTokenSource(ct)
                : new CancellationTokenSource();

            Task actionTask = action(actionCts.Token);
            if (actionTask.IsCompleted)
            {
                await actionTask;
                return;
            }

            using CancellationTokenSource timeoutCts = ct.CanBeCanceled
                ? CancellationTokenSource.CreateLinkedTokenSource(ct)
                : new CancellationTokenSource();

            Task timeoutTask = SequenceTimeHelper.DelayAsync(_time, timeoutSeconds, useUnscaledTime, timeoutCts.Token);
            Task winner = await Task.WhenAny(actionTask, timeoutTask);

            if (winner == actionTask)
            {
                timeoutCts.Cancel();
                ObserveTask(timeoutTask);
                await actionTask;
                return;
            }

            actionCts.Cancel();
            ObserveTask(actionTask);

            if (ct.IsCancellationRequested)
            {
                throw new OperationCanceledException(ct);
            }

            throw new TimeoutException($"Step '{stepName}' timed out after {timeoutSeconds:0.###}s.");
        }

        private static void ObserveTask(Task task)
        {
            if (task == null)
            {
                return;
            }

            _ = task.ContinueWith(
                t =>
                {
                    Exception _ = t.Exception;
                },
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }
}
