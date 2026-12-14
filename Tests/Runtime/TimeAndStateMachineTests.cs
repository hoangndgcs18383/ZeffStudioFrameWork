using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.StateMachine;
using ZeffStudio.Framework.Timing;

namespace ZeffStudio.Framework.Tests
{
    public sealed class TimeAndStateMachineTests
    {
        private sealed class FakeTimeScaleSink : ITimeScaleSink
        {
            public float TimeScale { get; set; } = 1f;
        }

        public sealed class RecordingState : AsyncStateBase<List<string>>
        {
            private readonly string _name;
            public TaskCompletionSource<bool> PendingEnter;
            public bool EnteredTokenCanceled { get; private set; }

            public RecordingState(string name) => _name = name;

            public override async Task EnterAsync(List<string> context, CancellationToken cancellationToken)
            {
                context.Add($"enter:{_name}");
                if (PendingEnter != null)
                {
                    using (cancellationToken.Register(() => EnteredTokenCanceled = true))
                    {
                        await PendingEnter.Task;
                    }
                }
            }

            public override void Tick(List<string> context, float deltaTime) => context.Add($"tick:{_name}:{deltaTime:0.0}");

            public override Task ExitAsync(List<string> context, CancellationToken cancellationToken)
            {
                context.Add($"exit:{_name}");
                return Task.CompletedTask;
            }
        }

        [Test]
        public void TimeService_PauseLeasesAndPriorityOverrides_NeverClobber()
        {
            var sink = new FakeTimeScaleSink();
            using var time = new TimeService(sink, new FrameworkLogger(FrameworkLogLevel.None));
            var pauseEvents = new List<bool>();
            time.Scale.PauseChanged += pauseEvents.Add;

            TimeScaleOverrideLease slowMo = time.Scale.AcquireTimeScaleOverride(0.5f, priority: 1, "slowmo");
            Assert.AreEqual(0.5f, sink.TimeScale, 0.001f);

            TimeScaleOverrideLease hitStop = time.Scale.AcquireTimeScaleOverride(0.05f, priority: 10, "hitstop");
            Assert.AreEqual(0.05f, sink.TimeScale, 0.001f);

            // Pause always wins over overrides and stays paused until BOTH pause leases release.
            PauseLease p1 = time.Scale.AcquirePauseLease("popup");
            PauseLease p2 = time.Scale.AcquirePauseLease("tutorial");
            Assert.AreEqual(0f, sink.TimeScale, 0.001f);
            Assert.IsTrue(time.Scale.IsPaused);

            p1.Dispose();
            p1.Dispose(); // idempotent
            Assert.AreEqual(0f, sink.TimeScale, 0.001f);
            Assert.AreEqual(1, time.Scale.ActivePauseCount);

            p2.Dispose();
            Assert.IsFalse(time.Scale.IsPaused);
            Assert.AreEqual(0.05f, sink.TimeScale, 0.001f);

            hitStop.Dispose();
            Assert.AreEqual(0.5f, sink.TimeScale, 0.001f);

            slowMo.Dispose();
            Assert.AreEqual(1f, sink.TimeScale, 0.001f);
            CollectionAssert.AreEqual(new[] { true, false }, pauseEvents);
        }

        [Test]
        public void TimerService_ScaledVsUnscaledRepeatingAndSafeMutation()
        {
            var sink = new FakeTimeScaleSink();
            using var time = new TimeService(sink, new FrameworkLogger(FrameworkLogLevel.None));

            int scaledHits = 0;
            int unscaledHits = 0;
            int spawnedHits = 0;

            TimerHandle scaled = time.Timers.Schedule(1.0f, () =>
            {
                scaledHits++;
                time.Timers.Schedule(0.5f, () => spawnedHits++, useUnscaledTime: true);
            }, useUnscaledTime: false);

            TimerHandle unscaled = time.Timers.ScheduleRepeating(0.5f, () => unscaledHits++, repeatCount: 2, useUnscaledTime: true);

            // While paused (timeScale = 0), only unscaled timers advance.
            using (time.Scale.AcquirePauseLease("pause"))
            {
                time.Tick(0.5f);
                Assert.AreEqual(0, scaledHits);
                Assert.AreEqual(1, unscaledHits);

                time.Tick(0.5f);
                Assert.AreEqual(0, scaledHits);
                Assert.AreEqual(2, unscaledHits);
                Assert.IsFalse(unscaled.IsValid);
            }

            // Now scaled timer runs and spawns a nested timer safely during Tick.
            time.Tick(1.0f);
            Assert.AreEqual(1, scaledHits);
            Assert.IsFalse(scaled.IsValid);
            Assert.AreEqual(1, time.Timers.ActiveTimerCount);

            time.Tick(0.5f);
            Assert.AreEqual(1, spawnedHits);
            Assert.AreEqual(0, time.Timers.ActiveTimerCount);
        }

        [Test]
        public async Task AsyncStateMachine_TransitionPoliciesAndActiveStateToken()
        {
            var log = new List<string>();
            using var fsm = new AsyncStateMachine<List<string>>(log, new FrameworkLogger(FrameworkLogLevel.None));

            var stateA = new RecordingState("A");
            var stateB = new RecordingState("B") { PendingEnter = new TaskCompletionSource<bool>() };
            var stateC = new RecordingState("C");

            Assert.IsTrue(await fsm.ChangeStateAsync(stateA));
            CancellationToken stateAToken = fsm.ActiveStateToken;
            Assert.IsFalse(stateAToken.IsCancellationRequested);

            fsm.Tick(0.5f);
            Assert.IsTrue(log.Contains("tick:A:0.5"));

            // Start transition to B (suspended mid-EnterAsync).
            Task<bool> transitionB = fsm.ChangeStateAsync(stateB);
            Assert.IsTrue(stateAToken.IsCancellationRequested);
            Assert.IsTrue(fsm.IsTransitioning);

            // Reject policy blocks overlapping transition.
            Assert.IsFalse(await fsm.ChangeStateAsync(stateC, StateTransitionPolicy.RejectIfTransitioning));

            // CancelAndReplace cancels B's token and enters C cleanly.
            Task<bool> transitionC = fsm.ChangeStateAsync(stateC, StateTransitionPolicy.CancelAndReplace);
            Assert.IsTrue(stateB.EnteredTokenCanceled);
            stateB.PendingEnter.SetResult(true);

            Assert.IsFalse(await transitionB);
            Assert.IsTrue(await transitionC);
            Assert.AreSame(stateC, fsm.CurrentState);
        }
    }
}
