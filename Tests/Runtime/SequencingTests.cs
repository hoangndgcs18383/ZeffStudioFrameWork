using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.Sequencing;
using ZeffStudio.Framework.Timing;

namespace ZeffStudio.Framework.Tests
{
    public sealed class SequencingTests
    {
        private sealed class FakeTimeScaleSink : ITimeScaleSink
        {
            public float TimeScale { get; set; } = 1f;
        }

        private sealed class FakeProgress : IProgress<float>
        {
            public readonly List<float> Values = new List<float>();
            public void Report(float value) => Values.Add(value);
        }

        [Test]
        public async Task AsyncSequenceBuilder_SequentialParallelRetryTimeoutAndLifoCompensation_RespectTimeService()
        {
            var logger = new FrameworkLogger(FrameworkLogLevel.None);
            using var time = new TimeService(new FakeTimeScaleSink(), logger);

            // 1. Pause-aware Delay + Retry + Progress.
            int attempts = 0;
            var trace = new List<string>();
            var progress = new FakeProgress();

            AsyncSequence seq = new AsyncSequenceBuilder(time, logger)
                .Do("Init", () => trace.Add("init"))
                .Delay(1.0f, useUnscaledTime: false)
                .Retry("FlakyNet", ct =>
                {
                    attempts++;
                    if (attempts < 3)
                    {
                        throw new InvalidOperationException($"Attempt {attempts} failed");
                    }

                    trace.Add("retried-ok");
                    return Task.CompletedTask;
                }, maxRetries: 2)
                .Build("Main");

            PauseLease pause = time.Scale.AcquirePauseLease("CutscenePause");
            Task seqTask = seq.ExecuteAsync(CancellationToken.None, progress);

            // While paused, scaled delay does NOT advance.
            time.Tick(1.0f);
            await Task.Yield();
            Assert.IsFalse(seqTask.IsCompleted);

            pause.Dispose();
            time.Tick(0.5f);
            await Task.Yield();
            Assert.IsFalse(seqTask.IsCompleted);

            time.Tick(0.5f);
            await seqTask;

            CollectionAssert.AreEqual(new[] { "init", "retried-ok" }, trace);
            Assert.AreEqual(3, attempts);
            Assert.AreEqual(1f, progress.Values[progress.Values.Count - 1], 0.001f);

            // 2. Parallel branch fault cancels sibling token immediately.
            bool siblingCanceled = false;
            var siblingBlocker = new TaskCompletionSource<bool>();
            var parBuilder = new AsyncSequenceBuilder(time, logger)
                .Parallel(
                    "FanOut",
                    ct =>
                    {
                        ct.Register(() =>
                        {
                            siblingCanceled = true;
                            siblingBlocker.TrySetCanceled(ct);
                        });
                        return siblingBlocker.Task;
                    },
                    _ => Task.FromException(new InvalidOperationException("Branch B blew up")));

            bool caughtBranchError = false;
            try
            {
                await parBuilder.ExecuteAsync();
            }
            catch (InvalidOperationException ex)
            {
                caughtBranchError = ex.Message == "Branch B blew up";
            }

            Assert.IsTrue(caughtBranchError);
            Assert.IsTrue(siblingCanceled);

            // 3. WithTimeout cancels hung work and throws TimeoutException on TimeService tick.
            bool hungCanceled = false;
            var hungTcs = new TaskCompletionSource<bool>();
            Task timeoutRun = new AsyncSequenceBuilder(time, logger)
                .WithTimeout("HungOp", ct =>
                {
                    ct.Register(() => hungCanceled = true);
                    return hungTcs.Task;
                }, timeoutSeconds: 0.5f, useUnscaledTime: true)
                .ExecuteAsync();

            time.Tick(0.6f);
            bool caughtTimeout = false;
            try
            {
                await timeoutRun;
            }
            catch (TimeoutException)
            {
                caughtTimeout = true;
            }

            Assert.IsTrue(caughtTimeout);
            Assert.IsTrue(hungCanceled);

            // 4. LIFO compensation runs in reverse order when a later step aborts.
            var undoLog = new List<string>();
            SequenceExecutionResult compResult = await new AsyncSequenceBuilder(time, logger)
                .Then("S1", _ => Task.CompletedTask, _ => { undoLog.Add("undo:S1"); return Task.CompletedTask; })
                .Then("S2", _ => Task.CompletedTask, _ => { undoLog.Add("undo:S2"); return Task.CompletedTask; })
                .Then("S3", _ => throw new InvalidOperationException("Boom"), _ => { undoLog.Add("undo:S3"); return Task.CompletedTask; })
                .TryExecuteAsync(SequenceFailurePolicy.Abort, compensateOnFailure: true);

            Assert.IsFalse(compResult.Succeeded);
            Assert.AreEqual(2, compResult.CompletedSteps);
            CollectionAssert.AreEqual(new[] { "undo:S2", "undo:S1" }, undoLog);
        }

        [Test]
        public async Task AsyncCommandQueue_DrainsFifoSkipsPreCanceledContinuesAfterFaultAndSupportsPause()
        {
            var logger = new FrameworkLogger(FrameworkLogLevel.None);
            using var time = new TimeService(new FakeTimeScaleSink(), logger);
            using var queue = new AsyncCommandQueue(time, logger);

            var order = new List<string>();
            queue.IsPaused = true;

            Task t1 = queue.EnqueueAsync("Cmd1", _ =>
            {
                order.Add("Cmd1");
                return Task.CompletedTask;
            });

            using var canceledCts = new CancellationTokenSource();
            canceledCts.Cancel();
            bool ranCanceledBody = false;
            Task tCanceled = queue.EnqueueAsync("CanceledCmd", _ =>
            {
                ranCanceledBody = true;
                return Task.CompletedTask;
            }, canceledCts.Token);

            Task tFault = queue.EnqueueAsync("FaultCmd", _ =>
            {
                order.Add("FaultCmd");
                return Task.FromException(new InvalidOperationException("Simulated fault"));
            });

            Task<int> tAfterFault = queue.EnqueueAsync("CmdAfterFault", _ =>
            {
                order.Add("CmdAfterFault");
                return Task.FromResult(42);
            });

            // While paused, queued items remain pending without starting (Wait: CanceledCmd was already Task.FromCanceled at EnqueueAsync).
            Assert.AreEqual(3, queue.PendingCount);
            Assert.AreEqual(0, order.Count);
            Assert.IsTrue(tCanceled.IsCanceled);

            // Unpause and verify FIFO draining + fault isolation.
            queue.IsPaused = false;
            await t1;

            bool caughtFault = false;
            try
            {
                await tFault;
            }
            catch (InvalidOperationException)
            {
                caughtFault = true;
            }

            Assert.IsTrue(caughtFault);
            Assert.AreEqual(42, await tAfterFault);
            Assert.IsFalse(ranCanceledBody);
            CollectionAssert.AreEqual(new[] { "Cmd1", "FaultCmd", "CmdAfterFault" }, order);
            Assert.AreEqual(0, queue.PendingCount);
            Assert.IsFalse(queue.IsRunning);

            // CancelAll cancels active running command and drops waiting queued commands cleanly.
            bool activeCanceled = false;
            var blocker = new TaskCompletionSource<bool>();
            Task activeCmd = queue.EnqueueAsync("LongCmd", ct =>
            {
                ct.Register(() =>
                {
                    activeCanceled = true;
                    blocker.TrySetCanceled(ct);
                });
                return blocker.Task;
            });
            Task droppedCmd = queue.EnqueueAsync("DroppedCmd", _ => Task.CompletedTask);

            queue.CancelAll();

            bool caughtActiveCancel = false;
            try
            {
                await activeCmd;
            }
            catch (OperationCanceledException)
            {
                caughtActiveCancel = true;
            }

            Assert.IsTrue(activeCanceled);
            Assert.IsTrue(caughtActiveCancel);
            Assert.IsTrue(droppedCmd.IsCanceled);
            Assert.AreEqual(0, queue.PendingCount);
        }
    }
}
