using System;
using System.Collections.Generic;
using UnityEngine;
using ZeffStudio.Framework.Common;

namespace ZeffStudio.Framework.Diagnostics
{
    /// <summary>
    /// Lightweight zero-dependency IMGUI runtime overlay displaying FPS, managed memory,
    /// live framework metrics, recent logs, and quick commands on Desktop and Mobile builds.
    /// Wire explicitly via <see cref="Initialize"/> (no global Singleton).
    /// </summary>
    public sealed class InGameDebugOverlay : MonoBehaviour
    {
        [SerializeField] private KeyCode toggleKey = KeyCode.BackQuote;
        [SerializeField] private bool startVisible;
        [SerializeField] private bool enableCornerTapToggle = true;

        private readonly List<DiagnosticsMetricSection> _sections = new List<DiagnosticsMetricSection>();
        private readonly List<KeyValuePair<string, string>> _kvBuffer = new List<KeyValuePair<string, string>>();
        private readonly List<DiagnosticsCommand> _commands = new List<DiagnosticsCommand>();
        private readonly List<DiagnosticsLogEntry> _logs = new List<DiagnosticsLogEntry>();

        private DiagnosticsOverlayService _service;
        private Vector2 _scroll;
        private int _tab;
        private int _cornerTapCount;
        private float _lastCornerTapTime;

        public KeyCode ToggleKey
        {
            get => toggleKey;
            set => toggleKey = value;
        }

        public void Initialize(DiagnosticsOverlayService service, bool? initialVisibility = null)
        {
            _service = service;
            if (_service != null)
            {
                _service.IsVisible = initialVisibility ?? startVisible;
            }
        }

        private void Update()
        {
            if (_service == null || _service.IsDisposed)
            {
                return;
            }

#if ENABLE_LEGACY_INPUT_MANAGER || !ENABLE_INPUT_SYSTEM
            if (toggleKey != KeyCode.None && Input.GetKeyDown(toggleKey))
            {
                _service.Toggle();
            }

            if (enableCornerTapToggle && Input.GetMouseButtonDown(0))
            {
                Vector3 pos = Input.mousePosition;
                bool inTopLeft = pos.x <= 80f && pos.y >= Screen.height - 80f;
                if (inTopLeft)
                {
                    if (Time.unscaledTime - _lastCornerTapTime > 1.0f)
                    {
                        _cornerTapCount = 0;
                    }

                    _lastCornerTapTime = Time.unscaledTime;
                    if (++_cornerTapCount >= 3)
                    {
                        _cornerTapCount = 0;
                        _service.Toggle();
                    }
                }
            }
#endif
        }

        private void OnGUI()
        {
            if (_service == null || _service.IsDisposed || !_service.IsVisible)
            {
                return;
            }

            float width = Mathf.Min(460f, Screen.width - 20f);
            float height = Mathf.Min(560f, Screen.height - 20f);
            var area = new Rect(10f, 10f, width, height);

            GUILayout.BeginArea(area, GUI.skin.box);
            GUILayout.BeginHorizontal();
            GUILayout.Label($"Zeff Debug  |  {_service.AverageFps:0.0} FPS ({_service.AverageFrameMs:0.0} ms, max {_service.MaxFrameMs:0.0})  |  {_service.ManagedMemoryMb:0.0} MB");
            if (GUILayout.Button("X", GUILayout.Width(28f)))
            {
                _service.IsVisible = false;
            }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Toggle(_tab == 0, "Overview", GUI.skin.button)) _tab = 0;
            if (GUILayout.Toggle(_tab == 1, "Logs", GUI.skin.button)) _tab = 1;
            if (GUILayout.Toggle(_tab == 2, "Actions", GUI.skin.button)) _tab = 2;
            GUILayout.EndHorizontal();

            _scroll = GUILayout.BeginScrollView(_scroll);
            switch (_tab)
            {
                case 0:
                    DrawOverview();
                    break;
                case 1:
                    DrawLogs();
                    break;
                case 2:
                    DrawCommands();
                    break;
            }
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private void DrawOverview()
        {
            _service.CopySections(_sections);
            for (int i = 0; i < _sections.Count; i++)
            {
                DiagnosticsMetricSection section = _sections[i];
                GUILayout.Label($"<b>{section.Title}</b>");
                _kvBuffer.Clear();
                try
                {
                    section.Populate(_kvBuffer);
                }
                catch (Exception ex)
                {
                    GUILayout.Label($"  Error: {ex.Message}");
                    continue;
                }

                for (int k = 0; k < _kvBuffer.Count; k++)
                {
                    GUILayout.Label($"  {_kvBuffer[k].Key}: {_kvBuffer[k].Value}");
                }
            }
        }

        private void DrawLogs()
        {
            if (GUILayout.Button("Clear Logs"))
            {
                _service.LogBuffer.Clear();
            }

            _service.LogBuffer.CopyLogs(_logs);
            for (int i = _logs.Count - 1; i >= 0; i--)
            {
                DiagnosticsLogEntry entry = _logs[i];
                string prefix = entry.Level switch
                {
                    FrameworkLogLevel.Error => "[ERR]",
                    FrameworkLogLevel.Warning => "[WRN]",
                    FrameworkLogLevel.Info => "[INF]",
                    _ => "[VRB]"
                };
                GUILayout.Label($"{prefix} [{entry.Module}] {entry.Message}");
            }
        }

        private void DrawCommands()
        {
            _service.CopyCommands(_commands);
            for (int i = 0; i < _commands.Count; i++)
            {
                DiagnosticsCommand cmd = _commands[i];
                if (GUILayout.Button(cmd.Label))
                {
                    try
                    {
                        cmd.Execute();
                    }
                    catch (Exception ex)
                    {
                        Debug.LogError($"[Zeff.Diagnostics] Command '{cmd.Label}' failed: {ex.Message}");
                    }
                }
            }
        }
    }
}
