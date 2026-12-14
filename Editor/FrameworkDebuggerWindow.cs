#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using ZeffStudio.Framework.Addressables;
using ZeffStudio.Framework.Audio;
using ZeffStudio.Framework.Bootstrap;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.Pooling;

namespace ZeffStudio.Framework.Editor
{
    /// <summary>
    /// Live Play Mode inspection window for Zeff Studio Framework.
    /// Open via: Window -> Zeff Studio -> Framework Debugger.
    /// </summary>
    public sealed class FrameworkDebuggerWindow : EditorWindow
    {
        private static readonly string[] TabLabels = { "Addressables", "Pooling", "Audio" };

        private int _selectedServiceIndex;
        private int _selectedTab;
        private Vector2 _scrollPosition;

        private readonly List<AddressablesLeaseDebugInfo> _leaseBuffer = new List<AddressablesLeaseDebugInfo>();
        private readonly List<PoolDebugSnapshot> _poolBuffer = new List<PoolDebugSnapshot>();
        private readonly List<ActiveSfxDebugInfo> _sfxBuffer = new List<ActiveSfxDebugInfo>();

        [MenuItem("Window/Zeff Studio/Framework Debugger")]
        public static void Open()
        {
            FrameworkDebuggerWindow window = GetWindow<FrameworkDebuggerWindow>("Zeff Framework");
            window.minSize = new Vector2(520f, 320f);
            window.Show();
        }

        private void OnInspectorUpdate()
        {
            if (Application.isPlaying)
            {
                Repaint();
            }
        }

        private void OnGUI()
        {
            DrawHeader();

            IReadOnlyList<FrameworkServices> instances = FrameworkDebugRegistry.Instances;
            if (instances.Count == 0)
            {
                EditorGUILayout.HelpBox(
                    Application.isPlaying
                        ? "No active FrameworkServices found. Add a FrameworkBootstrap component to your startup scene or construct FrameworkServices explicitly."
                        : "Enter Play Mode to inspect live Addressables leases, pools, and audio playback.",
                    MessageType.Info);
                return;
            }

            if (_selectedServiceIndex >= instances.Count)
            {
                _selectedServiceIndex = 0;
            }

            string[] names = new string[instances.Count];
            for (int i = 0; i < instances.Count; i++)
            {
                names[i] = $"{instances[i].InstanceName} (#{i + 1})";
            }

            _selectedServiceIndex = EditorGUILayout.Popup("Framework Instance", _selectedServiceIndex, names);
            FrameworkServices services = instances[_selectedServiceIndex];

            EditorGUILayout.Space(4f);
            _selectedTab = GUILayout.Toolbar(_selectedTab, TabLabels);
            EditorGUILayout.Space(6f);

            _scrollPosition = EditorGUILayout.BeginScrollView(_scrollPosition);
            switch (_selectedTab)
            {
                case 0:
                    DrawAddressablesTab(services.Addressables);
                    break;
                case 1:
                    DrawPoolingTab(services.Pools);
                    break;
                case 2:
                    DrawAudioTab(services.Audio);
                    break;
            }
            EditorGUILayout.EndScrollView();
        }

        private static void DrawHeader()
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("Zeff Studio Framework Debugger", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Async Backend", AsyncBackendInfo.Summary);
            EditorGUILayout.EndVertical();
        }

        private void DrawAddressablesTab(AddressablesAssetLoader loader)
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField($"Asset Leases: {loader.ActiveAssetLeaseCount}", EditorStyles.boldLabel);
            EditorGUILayout.LabelField($"Instance Leases: {loader.ActiveInstanceLeaseCount}", EditorStyles.boldLabel);
            EditorGUILayout.LabelField($"In-Flight: {loader.InFlightOperationCount}", EditorStyles.boldLabel);
            EditorGUILayout.EndHorizontal();

            loader.CopyActiveLeasesDebugInfo(_leaseBuffer);
            if (_leaseBuffer.Count == 0)
            {
                EditorGUILayout.HelpBox("No active Addressables leases.", MessageType.None);
                return;
            }

            for (int i = 0; i < _leaseBuffer.Count; i++)
            {
                AddressablesLeaseDebugInfo item = _leaseBuffer[i];
                EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
                EditorGUILayout.LabelField($"#{item.LeaseId}", GUILayout.Width(45f));
                EditorGUILayout.LabelField(item.Kind.ToString(), GUILayout.Width(65f));
                EditorGUILayout.LabelField(item.AssetTypeName, GUILayout.Width(110f));
                EditorGUILayout.LabelField(item.KeyDescription);
                EditorGUILayout.LabelField(item.IsValid ? "Valid" : "Destroyed", GUILayout.Width(70f));
                EditorGUILayout.EndHorizontal();
            }
        }

        private void DrawPoolingTab(PoolRegistry registry)
        {
            EditorGUILayout.LabelField($"Registered Pools: {registry.PoolCount}", EditorStyles.boldLabel);
            registry.CopyDebugSnapshots(_poolBuffer);

            if (_poolBuffer.Count == 0)
            {
                EditorGUILayout.HelpBox("No pools registered in PoolRegistry.", MessageType.None);
                return;
            }

            for (int i = 0; i < _poolBuffer.Count; i++)
            {
                PoolDebugSnapshot pool = _poolBuffer[i];
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.LabelField($"{pool.PoolName} ({pool.ItemTypeName})", EditorStyles.boldLabel);
                EditorGUILayout.LabelField(
                    $"Active: {pool.ActiveCount} | Idle: {pool.IdleCount} | Created: {pool.TotalCreatedCount} | Max: {(pool.MaxSize == 0 ? "Unlimited" : pool.MaxSize.ToString())}");
                EditorGUILayout.LabelField(
                    $"Addressables Resource Held: {pool.HoldsAddressablesResource} | Disposed: {pool.IsDisposed}");
                EditorGUILayout.EndVertical();
            }
        }

        private void DrawAudioTab(AudioService audio)
        {
            AudioVolumeController vol = audio.Volume;
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("Volume & Mute", EditorStyles.boldLabel);

            float newMaster = EditorGUILayout.Slider("Master", vol.MasterVolume, 0f, 1f);
            if (!Mathf.Approximately(newMaster, vol.MasterVolume)) vol.SetMasterVolume(newMaster);
            vol.SetMasterMuted(EditorGUILayout.Toggle("Mute Master", vol.MasterMuted));

            float newMusic = EditorGUILayout.Slider("Music", vol.MusicVolume, 0f, 1f);
            if (!Mathf.Approximately(newMusic, vol.MusicVolume)) vol.SetMusicVolume(newMusic);
            vol.SetMusicMuted(EditorGUILayout.Toggle("Mute Music", vol.MusicMuted));

            float newSfx = EditorGUILayout.Slider("SFX", vol.SfxVolume, 0f, 1f);
            if (!Mathf.Approximately(newSfx, vol.SfxVolume)) vol.SetSfxVolume(newSfx);
            vol.SetSfxMuted(EditorGUILayout.Toggle("Mute SFX", vol.SfxMuted));
            EditorGUILayout.EndVertical();

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("Music Player", EditorStyles.boldLabel);
            EditorGUILayout.LabelField($"Current Track: {(string.IsNullOrEmpty(audio.Music.CurrentClipName) ? "<None>" : audio.Music.CurrentClipName)}");
            EditorGUILayout.LabelField($"Playing: {audio.Music.IsPlaying} | Paused: {audio.Music.IsPaused} | Crossfading: {audio.Music.IsCrossfading}");
            EditorGUILayout.LabelField($"Held Music Clip Leases: {audio.Music.ActiveClipLeaseCount}");
            EditorGUILayout.EndVertical();

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("SFX Player", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(
                $"Active Playbacks: {audio.Sfx.ActivePlaybackCount} | Active Clip Leases: {audio.Sfx.ActiveClipLeaseCount}");
            EditorGUILayout.LabelField(
                $"Source Pool Active: {audio.Sfx.PooledActiveSourceCount} | Idle: {audio.Sfx.PooledIdleSourceCount}");

            audio.Sfx.CopyActiveDebugInfo(_sfxBuffer);
            for (int i = 0; i < _sfxBuffer.Count; i++)
            {
                ActiveSfxDebugInfo pb = _sfxBuffer[i];
                EditorGUILayout.LabelField(
                    $"  #{pb.PlaybackId} '{pb.ClipName}' | Loop: {pb.IsLooping} | Paused: {pb.IsPaused} | AddressablesLease: {pb.OwnsAddressablesLease}");
            }
            EditorGUILayout.EndVertical();
        }
    }
}
#endif
