using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.Timing;

namespace ZeffStudio.Framework.Sequencing
{
    /// <summary>
    /// Strict FIFO async command queue isolating failures per command, skipping pre-canceled
    /// items cleanly, supporting pause/resume without dropping pending work, and canceling safely on disposal.
    /// </summary>
    public sealed class AsyncCommandQueue : IDisposable
    {
        private const string LogModule = "Sequencing";

        private readonly TimeService _time;
        private readonly FrameworkLogger _logger;
        private readonly Queue<QueuedCommand> _queue = new Queue<QueuedCommand>();
        private readonly object _syncRoot = new object();

        private CancellationTokenSource _activeItemCts;
        private TaskCompletionSource<bool> _pauseWaiter;
        private bool _isDraining;
        private bool _isPaused;
        private bool _isDisposed;
        private string _currentStepName;

        public int PendingCount
        {
            get
            {
                lock (_syncRoot)
                {
                    return _queue.Count;
                }
            }
        }

        public bool IsRunning
        {
            get
            {
                lock (_syncRoot)
                {
                    return _isDraining;
                }
            }
        }

        public string CurrentStepName
        {
            get
            {
                lock (_syncRoot)
                {
                    return _currentStepName;
                }
            }
        }

        public bool IsPaused
        {
            get
            {
                lock (_syncRoot)
                {
                    return _isPaused;
                }
            }
            set
            {
                TaskCompletionSource<bool> toWake = null;
                lock (_syncRoot)
                {
                    if (_isDisposed || _isPaused == value)
                    {
                        return;
                    }

                    _isPaused = value;
                    if (!value && _pauseWaiter != null)
                    {
                        toWake = _pauseWaiter;
                        _pauseWaiter = null;
                    }
                }

                toWake?.TrySetResult(true);
            }
        }

        public bool IsDisposed
        {
            get
            {
                lock (_syncRoot)
                {
                    return _isDisposed;
                }
            }
        }

        public AsyncCommandQueue(TimeService time = null, FrameworkLogger logger = null)
        {
            _time = time;
            _logger = logger ?? new FrameworkLogger();
        }

        public Task EnqueueAsync(IAsyncStep step, CancellationToken cancellationToken = default)
        {
            if (step == null)
            {
                throw new ArgumentNullException(nameof(step));
            }

            return EnqueueAsync(step.Name, step.ExecuteAsync, cancellationToken);
        }

        public Task EnqueueDelayAsync(
            float seconds,
            bool useUnscaledTime = false,
            CancellationToken cancellationToken = default)
        {
            float clamped = seconds < 0f ? 0f : seconds;
            return EnqueueAsync(
                $"Delay({clamped:0.##}s)",
                ct => SequenceTimeHelper.DelayAsync(_time, clamped, useUnscaledTime, ct),
                cancellationToken);
        }

        public Task EnqueueAsync(
            string name,
            Func<CancellationToken, Task> action,
            CancellationToken cancellationToken = default)
        {
            if (action == null)
            {
                throw new ArgumentNullException(nameof(action));
            }

            return EnqueueAsync<bool>(
                name,
                async ct =>
                {
                    await action(ct);
                    return true;
                },
                cancellationToken);
        }

        public Task<TResult> EnqueueAsync<TResult>(
            string name,
            Func<CancellationToken, Task<TResult>> func,
            CancellationToken cancellationToken = default)
        {
            if (func == null)
            {
                throw new ArgumentNullException(nameof(func));
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return Task.FromCanceled<TResult>(cancellationToken);
            }

            var tcs = new TaskCompletionSource<TResult>();
            string resolvedName = string.IsNullOrEmpty(name) ? "Command" : name;
            var command = new QueuedCommand(
                resolvedName,
                cancellationToken,
                async ct =>
                {
                    try
                    {
                        TResult result = await func(ct);
                        tcs.TrySetResult(result);
                    }
                    catch (OperationCanceledException oce)
                    {
                        tcs.TrySetCanceled(oce.CancellationToken.CanBeCanceled ? oce.CancellationToken : ct);
                    }
                    catch (Exception ex)
                    {
                        _logger.Error(LogModule, $"Queued command '{resolvedName}' failed: {ex.Message}");
                        tcs.TrySetException(ex);
                    }
                },
                () => tcs.TrySetCanceled(cancellationToken.CanBeCanceled ? cancellationToken : CancellationToken.None));

            bool shouldStartDrain = false;
            lock (_syncRoot)
            {
                if (_isDisposed)
                {
                    return Task.FromException<TResult>(new ObjectDisposedException(nameof(AsyncCommandQueue)));
                }

                _queue.Enqueue(command);
                if (!_isDraining)
                {
                    _isDraining = true;
                    shouldStartDrain = true;
                }
            }

            if (shouldStartDrain)
            {
                _ = DrainQueueAsync();
            }

            return tcs.Task;
        }

        public void CancelAll()
        {
            List<QueuedCommand> dropped = null;
            CancellationTokenSource activeCts;
            TaskCompletionSource<bool> pauseToWake;

            lock (_syncRoot)
            {
                if (_queue.Count > 0)
                {
                    dropped = new List<QueuedCommand>(_queue);
                    _queue.Clear();
                }

                activeCts = _activeItemCts;
                pauseToWake = _pauseWaiter;
                _pauseWaiter = null;
            }

            if (activeCts != null)
            {
                try
                {
                    activeCts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }
            }

            if (dropped != null)
            {
                for (int i = 0; i < dropped.Count; i++)
                {
                    dropped[i].Cancel();
                }
            }

            pauseToWake?.TrySetResult(true);
        }

        public void Dispose()
        {
            lock (_syncRoot)
            {
                if (_isDisposed)
                {
                    return;
                }

                _isDisposed = true;
                _isPaused = false;
            }

            CancelAll();
        }

        private async Task DrainQueueAsync()
        {
            while (true)
            {
                QueuedCommand next = null;
                Task waitForResume = null;
                CancellationTokenSource linkedCts = null;

                lock (_syncRoot)
                {
                    if (_isDisposed || _queue.Count == 0)
                    {
                        _currentStepName = null;
                        _isDraining = false;
                        return;
                    }

                    if (_isPaused)
                    {
                        if (_pauseWaiter == null)
                        {
                            _pauseWaiter = new TaskCompletionSource<bool>();
                        }

                        waitForResume = _pauseWaiter.Task;
                    }
                    else
                    {
                        next = _queue.Dequeue();
                        if (!next.CallerToken.IsCancellationRequested)
                        {
                            _currentStepName = next.Name;
                            linkedCts = next.CallerToken.CanBeCanceled
                                ? CancellationTokenSource.CreateLinkedTokenSource(next.CallerToken)
                                : new CancellationTokenSource();
                            _activeItemCts = linkedCts;
                        }
                    }
                }

                if (waitForResume != null)
                {
                    await waitForResume;
                    continue;
                }

                if (next.CallerToken.IsCancellationRequested)
                {
                    next.Cancel();
                    continue;
                }

                try
                {
                    await next.ExecuteAsync(linkedCts.Token);
                }
                finally
                {
                    lock (_syncRoot)
                    {
                        if (ReferenceEquals(_activeItemCts, linkedCts))
                        {
                            _activeItemCts = null;
                        }

                        _currentStepName = null;
                    }

                    linkedCts.Dispose();
                }
            }
        }

        private sealed class QueuedCommand
        {
            public readonly string Name;
            public readonly CancellationToken CallerToken;
            public readonly Func<CancellationToken, Task> ExecuteAsync;
            public readonly Action Cancel;

            public QueuedCommand(
                string name,
                CancellationToken callerToken,
                Func<CancellationToken, Task> executeAsync,
                Action cancel)
            {
                Name = name;
                CallerToken = callerToken;
                ExecuteAsync = executeAsync;
                Cancel = cancel;
            }
        }
    }
}
