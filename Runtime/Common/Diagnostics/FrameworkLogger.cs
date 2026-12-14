using System;
using UnityEngine;

namespace ZeffStudio.Framework.Common
{
    /// <summary>
    /// Controls verbosity for framework diagnostic messages.
    /// </summary>
    public enum FrameworkLogLevel
    {
        None = 0,
        Error = 1,
        Warning = 2,
        Info = 3,
        Verbose = 4
    }

    /// <summary>
    /// Sink interface for routing framework logs. Exists primarily so automated tests
    /// can capture warnings/errors without coupling to UnityEngine.Debug.
    /// </summary>
    public interface IFrameworkLogSink
    {
        void Log(FrameworkLogLevel level, string module, string message, UnityEngine.Object context);
    }

    /// <summary>
    /// Scoped diagnostic logger shared across framework modules.
    /// Instantiated per composition root (with a safe default instance for standalone usage).
    /// </summary>
    public sealed class FrameworkLogger
    {
        private readonly IFrameworkLogSink _sink;

        public FrameworkLogLevel Level { get; set; }

        public FrameworkLogger(FrameworkLogLevel level = FrameworkLogLevel.Warning, IFrameworkLogSink sink = null)
        {
            Level = level;
            _sink = sink ?? UnityDebugLogSink.Instance;
        }

        public void Verbose(string module, string message, UnityEngine.Object context = null)
        {
            Write(FrameworkLogLevel.Verbose, module, message, context);
        }

        public void Info(string module, string message, UnityEngine.Object context = null)
        {
            Write(FrameworkLogLevel.Info, module, message, context);
        }

        public void Warning(string module, string message, UnityEngine.Object context = null)
        {
            Write(FrameworkLogLevel.Warning, module, message, context);
        }

        public void Error(string module, string message, UnityEngine.Object context = null)
        {
            Write(FrameworkLogLevel.Error, module, message, context);
        }

        private void Write(FrameworkLogLevel messageLevel, string module, string message, UnityEngine.Object context)
        {
            if (Level == FrameworkLogLevel.None || messageLevel > Level)
            {
                return;
            }

            _sink.Log(messageLevel, module ?? "Framework", message ?? string.Empty, context);
        }

        private sealed class UnityDebugLogSink : IFrameworkLogSink
        {
            public static readonly UnityDebugLogSink Instance = new UnityDebugLogSink();

            public void Log(FrameworkLogLevel level, string module, string message, UnityEngine.Object context)
            {
                string formatted = $"[Zeff.{module}] {message}";
                switch (level)
                {
                    case FrameworkLogLevel.Error:
                        Debug.LogError(formatted, context);
                        break;
                    case FrameworkLogLevel.Warning:
                        Debug.LogWarning(formatted, context);
                        break;
                    case FrameworkLogLevel.Info:
                    case FrameworkLogLevel.Verbose:
                        Debug.Log(formatted, context);
                        break;
                }
            }
        }
    }
}
