using System;
using System.Collections.Generic;
using ZeffStudio.Framework.Common;

namespace ZeffStudio.Framework.Diagnostics
{
    public readonly struct DiagnosticsLogEntry
    {
        public FrameworkLogLevel Level { get; }
        public string Module { get; }
        public string Message { get; }
        public DateTime TimestampUtc { get; }

        public DiagnosticsLogEntry(FrameworkLogLevel level, string module, string message, DateTime timestampUtc)
        {
            Level = level;
            Module = module ?? "Framework";
            Message = message ?? string.Empty;
            TimestampUtc = timestampUtc;
        }
    }

    /// <summary>
    /// Thread-safe ring-buffer log sink capturing framework logs for the in-game debug overlay
    /// while optionally forwarding every entry to a downstream <see cref="IFrameworkLogSink"/>.
    /// </summary>
    public sealed class DiagnosticsLogBuffer : IFrameworkLogSink
    {
        private readonly DiagnosticsLogEntry[] _ring;
        private readonly IFrameworkLogSink _forwardSink;
        private readonly object _sync = new object();

        private int _writeIndex;
        private int _count;

        public int Capacity => _ring.Length;

        public int Count
        {
            get
            {
                lock (_sync)
                {
                    return _count;
                }
            }
        }

        public DiagnosticsLogBuffer(int capacity = 128, IFrameworkLogSink forwardSink = null)
        {
            _ring = new DiagnosticsLogEntry[Math.Max(8, capacity)];
            _forwardSink = forwardSink;
        }

        public void Log(FrameworkLogLevel level, string module, string message, UnityEngine.Object context)
        {
            lock (_sync)
            {
                _ring[_writeIndex] = new DiagnosticsLogEntry(level, module, message, DateTime.UtcNow);
                _writeIndex = (_writeIndex + 1) % _ring.Length;
                if (_count < _ring.Length)
                {
                    _count++;
                }
            }

            _forwardSink?.Log(level, module, message, context);
        }

        public void CopyLogs(List<DiagnosticsLogEntry> destination)
        {
            if (destination == null)
            {
                return;
            }

            destination.Clear();
            lock (_sync)
            {
                if (_count == 0)
                {
                    return;
                }

                int start = (_writeIndex - _count + _ring.Length) % _ring.Length;
                for (int i = 0; i < _count; i++)
                {
                    destination.Add(_ring[(start + i) % _ring.Length]);
                }
            }
        }

        public void Clear()
        {
            lock (_sync)
            {
                Array.Clear(_ring, 0, _ring.Length);
                _writeIndex = 0;
                _count = 0;
            }
        }
    }

    public sealed class DiagnosticsMetricSection
    {
        public string Title { get; }
        public Action<List<KeyValuePair<string, string>>> Populate { get; }

        public DiagnosticsMetricSection(string title, Action<List<KeyValuePair<string, string>>> populate)
        {
            Title = title ?? "Metrics";
            Populate = populate ?? throw new ArgumentNullException(nameof(populate));
        }
    }

    public sealed class DiagnosticsCommand
    {
        public string Label { get; }
        public Action Execute { get; }

        public DiagnosticsCommand(string label, Action execute)
        {
            Label = label ?? "Action";
            Execute = execute ?? throw new ArgumentNullException(nameof(execute));
        }
    }

    /// <summary>
    /// Runtime telemetry store powering <see cref="InGameDebugOverlay"/> with zero Singleton state.
    /// Tracks rolling FPS / frame-time, managed heap allocation, ring-buffered framework logs,
    /// custom metric sections, and quick diagnostic actions.
    /// </summary>
    public sealed class DiagnosticsOverlayService : IDisposable
    {
        private readonly float[] _frameTimeRing;
        private readonly List<DiagnosticsMetricSection> _sections = new List<DiagnosticsMetricSection>();
        private readonly List<DiagnosticsCommand> _commands = new List<DiagnosticsCommand>();

        private int _frameWriteIndex;
        private int _frameSampleCount;
        private bool _isDisposed;

        public DiagnosticsLogBuffer LogBuffer { get; }
        public bool IsVisible { get; set; }
        public bool IsDisposed => _isDisposed;
        public float AverageFps { get; private set; }
        public float AverageFrameMs { get; private set; }
        public float MaxFrameMs { get; private set; }
        public float ManagedMemoryMb => GC.GetTotalMemory(forceFullCollection: false) / (1024f * 1024f);

        public int SectionCount => _sections.Count;
        public int CommandCount => _commands.Count;

        public DiagnosticsOverlayService(
            int frameSampleWindow = 60,
            DiagnosticsLogBuffer logBuffer = null)
        {
            _frameTimeRing = new float[Math.Max(8, frameSampleWindow)];
            LogBuffer = logBuffer ?? new DiagnosticsLogBuffer(128);
        }

        public void Toggle()
        {
            if (!_isDisposed)
            {
                IsVisible = !IsVisible;
            }
        }

        public void Tick(float unscaledDeltaTime)
        {
            if (_isDisposed || unscaledDeltaTime <= 0f)
            {
                return;
            }

            _frameTimeRing[_frameWriteIndex] = unscaledDeltaTime;
            _frameWriteIndex = (_frameWriteIndex + 1) % _frameTimeRing.Length;
            if (_frameSampleCount < _frameTimeRing.Length)
            {
                _frameSampleCount++;
            }

            float sum = 0f;
            float max = 0f;
            for (int i = 0; i < _frameSampleCount; i++)
            {
                float dt = _frameTimeRing[i];
                sum += dt;
                if (dt > max)
                {
                    max = dt;
                }
            }

            float avgDt = sum / _frameSampleCount;
            AverageFrameMs = avgDt * 1000f;
            MaxFrameMs = max * 1000f;
            AverageFps = avgDt > 0.00001f ? 1f / avgDt : 0f;
        }

        public IDisposable RegisterMetricSection(string title, Action<List<KeyValuePair<string, string>>> populate)
        {
            if (_isDisposed || populate == null)
            {
                return NoopDisposable.Instance;
            }

            var section = new DiagnosticsMetricSection(title, populate);
            _sections.Add(section);
            return new RemoveDisposable(() => _sections.Remove(section));
        }

        public IDisposable RegisterCommand(string label, Action execute)
        {
            if (_isDisposed || execute == null)
            {
                return NoopDisposable.Instance;
            }

            var command = new DiagnosticsCommand(label, execute);
            _commands.Add(command);
            return new RemoveDisposable(() => _commands.Remove(command));
        }

        public void CopySections(List<DiagnosticsMetricSection> destination)
        {
            if (destination == null)
            {
                return;
            }

            destination.Clear();
            destination.AddRange(_sections);
        }

        public void CopyCommands(List<DiagnosticsCommand> destination)
        {
            if (destination == null)
            {
                return;
            }

            destination.Clear();
            destination.AddRange(_commands);
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            IsVisible = false;
            _sections.Clear();
            _commands.Clear();
            LogBuffer.Clear();
        }

        private sealed class NoopDisposable : IDisposable
        {
            public static readonly NoopDisposable Instance = new NoopDisposable();
            public void Dispose() { }
        }

        private sealed class RemoveDisposable : IDisposable
        {
            private Action _onDispose;

            public RemoveDisposable(Action onDispose)
            {
                _onDispose = onDispose;
            }

            public void Dispose()
            {
                Action action = _onDispose;
                _onDispose = null;
                action?.Invoke();
            }
        }
    }
}
