using System;
using System.Threading;
using System.Threading.Tasks;
using ZeffStudio.Framework.Timing;

namespace ZeffStudio.Framework.Sequencing
{
    public interface IAsyncStep
    {
        string Name { get; }
        Task ExecuteAsync(CancellationToken cancellationToken);
    }

    public interface ICompensatableStep : IAsyncStep
    {
        Task CompensateAsync(CancellationToken cancellationToken);
    }

    public enum SequenceFailurePolicy
    {
        Abort = 0,
        ContinueOnError = 1
    }

    public readonly struct SequenceExecutionResult
    {
        public readonly bool Succeeded;
        public readonly bool IsCanceled;
        public readonly int CompletedSteps;
        public readonly int TotalSteps;
        public readonly Exception FirstError;

        public SequenceExecutionResult(
            bool succeeded,
            bool isCanceled,
            int completedSteps,
            int totalSteps,
            Exception firstError)
        {
            Succeeded = succeeded;
            IsCanceled = isCanceled;
            CompletedSteps = completedSteps;
            TotalSteps = totalSteps;
            FirstError = firstError;
        }
    }

    public sealed class DelegateAsyncStep : ICompensatableStep
    {
        private readonly Func<CancellationToken, Task> _execute;
        private readonly Func<CancellationToken, Task> _compensate;

        public string Name { get; }

        public DelegateAsyncStep(
            string name,
            Func<CancellationToken, Task> execute,
            Func<CancellationToken, Task> compensate = null)
        {
            Name = string.IsNullOrEmpty(name) ? "Step" : name;
            _execute = execute ?? throw new ArgumentNullException(nameof(execute));
            _compensate = compensate;
        }

        public Task ExecuteAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return _execute(cancellationToken);
        }

        public Task CompensateAsync(CancellationToken cancellationToken)
        {
            return _compensate != null ? _compensate(cancellationToken) : Task.CompletedTask;
        }
    }

    internal static class SequenceTimeHelper
    {
        public static async Task DelayAsync(
            TimeService time,
            float seconds,
            bool useUnscaledTime,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (seconds <= 0f)
            {
                return;
            }

            if (time == null)
            {
                await Task.Delay(TimeSpan.FromSeconds(seconds), cancellationToken);
                return;
            }

            if (time.IsDisposed)
            {
                throw new ObjectDisposedException(nameof(TimeService));
            }

            var tcs = new TaskCompletionSource<bool>();
            TimerHandle handle = time.Timers.Schedule(seconds, () => tcs.TrySetResult(true), useUnscaledTime);
            if (!handle.IsValid)
            {
                throw new ObjectDisposedException(nameof(TimeService));
            }

            using (cancellationToken.Register(() =>
            {
                handle.Cancel();
                tcs.TrySetCanceled(cancellationToken);
            }))
            {
                await tcs.Task;
            }
        }
    }
}
