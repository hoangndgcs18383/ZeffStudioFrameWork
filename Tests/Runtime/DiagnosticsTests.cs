using System.Collections.Generic;
using NUnit.Framework;
using ZeffStudio.Framework.Addressables;
using ZeffStudio.Framework.Audio;
using ZeffStudio.Framework.Bootstrap;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.Diagnostics;
using ZeffStudio.Framework.Pooling;

namespace ZeffStudio.Framework.Tests
{
    public sealed class DiagnosticsTests
    {
        [Test]
        public void DiagnosticsOverlayService_TracksFpsLogBufferSectionsAndCommands()
        {
            var forwarded = new List<string>();
            var forwardSink = new CaptureSink(forwarded);
            var logBuffer = new DiagnosticsLogBuffer(capacity: 8, forwardSink: forwardSink);
            using var diag = new DiagnosticsOverlayService(frameSampleWindow: 10, logBuffer: logBuffer);
            var logger = new FrameworkLogger(FrameworkLogLevel.Info, logBuffer);

            // Rolling FPS & frame time.
            for (int i = 0; i < 4; i++)
            {
                diag.Tick(0.02f); // 50 FPS
            }

            Assert.AreEqual(50f, diag.AverageFps, 0.5f);
            Assert.AreEqual(20f, diag.AverageFrameMs, 0.5f);

            // Ring buffer caps at capacity=8 while forwarding every log downstream.
            for (int i = 1; i <= 10; i++)
            {
                logger.Info("Test", $"Msg_{i}");
            }

            Assert.AreEqual(10, forwarded.Count);
            Assert.AreEqual(8, logBuffer.Count);

            var logs = new List<DiagnosticsLogEntry>();
            logBuffer.CopyLogs(logs);
            Assert.AreEqual("Msg_3", logs[0].Message);
            Assert.AreEqual("Msg_10", logs[7].Message);

            // Custom sections & commands register and unregister cleanly via IDisposable.
            bool cmdRan = false;
            var secHandle = diag.RegisterMetricSection("Perf", list => list.Add(new KeyValuePair<string, string>("k", "v")));
            var cmdHandle = diag.RegisterCommand("Ping", () => cmdRan = true);
            Assert.AreEqual(1, diag.SectionCount);
            Assert.AreEqual(1, diag.CommandCount);

            var cmds = new List<DiagnosticsCommand>();
            diag.CopyCommands(cmds);
            cmds[0].Execute();
            Assert.IsTrue(cmdRan);

            secHandle.Dispose();
            cmdHandle.Dispose();
            Assert.AreEqual(0, diag.SectionCount);
            Assert.AreEqual(0, diag.CommandCount);
        }

        [Test]
        public void FrameworkDiagnosticsBridge_AndFrameworkServices17ServicesDisposeCleanly()
        {
            var logger = new FrameworkLogger(FrameworkLogLevel.None);
            var addrBackend = new FakeAddressablesBackend();
            var loader = new AddressablesAssetLoader(addrBackend, logger);
            var pools = new PoolRegistry(loader, null, logger);
            var sfxPool = new ObjectPool<IAudioSourceAdapter>(() => new FakeAudioSourceAdapter());
            var volume = new AudioVolumeController();
            var audio = new AudioService(
                volume,
                new MusicPlayer(loader, volume, new FakeAudioSourceAdapter(), null, 0f, logger),
                new SfxPlayer(loader, volume, sfxPool, true, () => false, logger));

            var services = new FrameworkServices(logger, loader, pools, audio, instanceName: "Batch6Test");
            using var bridge = FrameworkDiagnosticsBridge.Attach(services);

            Assert.AreEqual(3, services.Diagnostics.SectionCount);
            Assert.IsTrue(services.Diagnostics.CommandCount >= 5);

            services.Dispose();
            Assert.IsTrue(services.IsDisposed);
            Assert.IsTrue(services.Network.IsDisposed);
            Assert.IsTrue(services.Analytics.IsDisposed);
            Assert.IsTrue(services.Diagnostics.IsDisposed);
            Assert.IsTrue(services.Events.IsDisposed);
        }

        private sealed class CaptureSink : IFrameworkLogSink
        {
            private readonly List<string> _target;
            public CaptureSink(List<string> target) => _target = target;
            public void Log(FrameworkLogLevel level, string module, string message, UnityEngine.Object context) => _target.Add(message);
        }
    }
}
