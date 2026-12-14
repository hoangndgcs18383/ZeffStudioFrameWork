using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using ZeffStudio.Framework.Common;

namespace ZeffStudio.Framework.Audio
{
    public enum MusicPlaylistOrder
    {
        Sequential = 0,
        Shuffle = 1
    }

    /// <summary>
    /// Single playlist item supporting a direct <see cref="AudioClip"/>, an <see cref="AudioCue"/>,
    /// or an Addressables key. Ownership of loaded clip leases remains strictly inside <see cref="MusicPlayer"/>.
    /// </summary>
    public readonly struct MusicPlaylistEntry
    {
        public string DisplayName { get; }
        public AudioClip DirectClip { get; }
        public AudioCue Cue { get; }
        public object AddressablesKey { get; }
        public MusicPlayOptions? OptionsOverride { get; }

        public bool IsValid => DirectClip != null || Cue != null || AddressablesKey != null;

        private MusicPlaylistEntry(
            string displayName,
            AudioClip directClip,
            AudioCue cue,
            object addressablesKey,
            MusicPlayOptions? optionsOverride)
        {
            DisplayName = displayName ?? string.Empty;
            DirectClip = directClip;
            Cue = cue;
            AddressablesKey = addressablesKey;
            OptionsOverride = optionsOverride;
        }

        public static MusicPlaylistEntry FromClip(AudioClip clip, MusicPlayOptions? optionsOverride = null) =>
            new MusicPlaylistEntry(clip != null ? clip.name : string.Empty, clip, null, null, optionsOverride);

        public static MusicPlaylistEntry FromCue(AudioCue cue, MusicPlayOptions? optionsOverride = null) =>
            new MusicPlaylistEntry(cue != null ? cue.name : string.Empty, null, cue, null, optionsOverride);

        public static MusicPlaylistEntry FromAddressables(object key, string displayName = null, MusicPlayOptions? optionsOverride = null) =>
            new MusicPlaylistEntry(displayName ?? (key != null ? key.ToString() : string.Empty), null, null, key, optionsOverride);
    }

    /// <summary>
    /// Playlist coordinator layered over <see cref="MusicPlayer"/> supporting sequential/shuffle playback,
    /// looping, previous/next navigation, and automatic advance when non-looping tracks end naturally.
    /// </summary>
    public sealed class MusicPlaylistPlayer
    {
        private const string LogModule = "Audio.Playlist";

        private readonly MusicPlayer _music;
        private readonly FrameworkLogger _logger;
        private readonly List<MusicPlaylistEntry> _entries = new List<MusicPlaylistEntry>();
        private readonly List<int> _playOrder = new List<int>();
        private readonly System.Random _random;

        private MusicPlaylistOrder _order = MusicPlaylistOrder.Sequential;
        private int _orderPosition = -1;
        private int _playVersion;
        private bool _isActive;
        private bool _trackStarted;
        private bool _isLoading;

        public bool LoopPlaylist { get; set; } = true;
        public MusicPlaylistOrder Order
        {
            get => _order;
            set
            {
                if (_order == value)
                {
                    return;
                }

                _order = value;
                RebuildOrder(keepCurrentEntryFirst: _isActive);
            }
        }

        public int EntryCount => _entries.Count;
        public bool IsActive => _isActive;
        public int CurrentIndex => (_orderPosition >= 0 && _orderPosition < _playOrder.Count) ? _playOrder[_orderPosition] : -1;
        public string CurrentTrackName => CurrentIndex >= 0 ? _entries[CurrentIndex].DisplayName : string.Empty;

        public MusicPlaylistPlayer(MusicPlayer music, FrameworkLogger logger = null, int? randomSeed = null)
        {
            _music = music ?? throw new ArgumentNullException(nameof(music));
            _logger = logger ?? new FrameworkLogger();
            _random = randomSeed.HasValue ? new System.Random(randomSeed.Value) : new System.Random();
        }

        public void SetEntries(IEnumerable<MusicPlaylistEntry> entries)
        {
            Stop(fadeOutSeconds: 0f);
            _entries.Clear();
            if (entries != null)
            {
                foreach (MusicPlaylistEntry entry in entries)
                {
                    if (entry.IsValid)
                    {
                        _entries.Add(entry);
                    }
                }
            }

            RebuildOrder(keepCurrentEntryFirst: false);
        }

        public void AddEntry(MusicPlaylistEntry entry)
        {
            if (!entry.IsValid)
            {
                return;
            }

            int newIndex = _entries.Count;
            _entries.Add(entry);
            _playOrder.Add(newIndex);
        }

        public Task StartAsync(int startIndex = 0, CancellationToken cancellationToken = default)
        {
            if (_entries.Count == 0)
            {
                return Task.CompletedTask;
            }

            RebuildOrder(keepCurrentEntryFirst: false);
            int targetPos = 0;
            if (startIndex >= 0 && startIndex < _entries.Count)
            {
                int found = _playOrder.IndexOf(startIndex);
                if (found >= 0)
                {
                    targetPos = found;
                }
            }

            return PlayOrderPositionAsync(targetPos, cancellationToken);
        }

        public Task PlayAtAsync(int entryIndex, CancellationToken cancellationToken = default)
        {
            if (entryIndex < 0 || entryIndex >= _entries.Count)
            {
                return Task.CompletedTask;
            }

            if (_playOrder.Count != _entries.Count)
            {
                RebuildOrder(keepCurrentEntryFirst: false);
            }

            int pos = _playOrder.IndexOf(entryIndex);
            if (pos < 0)
            {
                pos = 0;
            }

            return PlayOrderPositionAsync(pos, cancellationToken);
        }

        public Task NextAsync(CancellationToken cancellationToken = default)
        {
            if (_entries.Count == 0)
            {
                return Task.CompletedTask;
            }

            int nextPos = _orderPosition + 1;
            if (nextPos >= _playOrder.Count)
            {
                if (!LoopPlaylist)
                {
                    Stop(fadeOutSeconds: 0f);
                    return Task.CompletedTask;
                }

                if (_order == MusicPlaylistOrder.Shuffle)
                {
                    RebuildOrder(keepCurrentEntryFirst: false);
                }

                nextPos = 0;
            }

            return PlayOrderPositionAsync(nextPos, cancellationToken);
        }

        public Task PreviousAsync(CancellationToken cancellationToken = default)
        {
            if (_entries.Count == 0)
            {
                return Task.CompletedTask;
            }

            int prevPos = _orderPosition - 1;
            if (prevPos < 0)
            {
                prevPos = LoopPlaylist ? _playOrder.Count - 1 : 0;
            }

            return PlayOrderPositionAsync(prevPos, cancellationToken);
        }

        public void Stop(float fadeOutSeconds = 0f)
        {
            _playVersion++;
            _isActive = false;
            _trackStarted = false;
            _isLoading = false;
            _orderPosition = -1;
            _music.Stop(fadeOutSeconds);
        }

        /// <summary>
        /// Checks whether the current non-looping playlist track has finished naturally and advances to the next entry.
        /// Called each frame from <see cref="AudioService.Tick"/>.
        /// </summary>
        public void Tick(float unscaledDeltaTime)
        {
            if (!_isActive || !_trackStarted || _isLoading || _entries.Count == 0)
            {
                return;
            }

            if (_music.IsPaused || _music.IsCrossfading || _music.IsPlaying || !_music.HasActiveClip)
            {
                return;
            }

            // Natural completion of a non-looping clip: advance automatically.
            _trackStarted = false;
            _ = AdvanceSilentlyAsync();
        }

        private async Task AdvanceSilentlyAsync()
        {
            try
            {
                await NextAsync();
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                _logger.Error(LogModule, $"Playlist auto-advance failed: {ex.Message}");
            }
        }

        private async Task PlayOrderPositionAsync(int orderPosition, CancellationToken cancellationToken)
        {
            int version = ++_playVersion;
            _isActive = true;
            _trackStarted = false;
            _isLoading = true;
            _orderPosition = orderPosition;

            MusicPlaylistEntry entry = _entries[_playOrder[orderPosition]];
            MusicPlayOptions resolved = entry.OptionsOverride ?? new MusicPlayOptions
            {
                Volume = entry.Cue != null ? entry.Cue.volume : 1f,
                Loop = false, // Playlist tracks disable single-track loop so auto-advance triggers cleanly.
                FadeSeconds = -1f,
                MixerGroupOverride = entry.Cue != null ? entry.Cue.mixerGroupOverride : null
            };

            try
            {
                if (entry.DirectClip != null)
                {
                    _music.Play(entry.DirectClip, resolved);
                }
                else if (entry.Cue != null)
                {
                    await _music.PlayCueAsync(entry.Cue, resolved, cancellationToken);
                }
                else if (entry.AddressablesKey != null)
                {
                    await _music.PlayAsync(entry.AddressablesKey, resolved, cancellationToken);
                }

                if (version == _playVersion && _isActive)
                {
                    _trackStarted = true;
                }
            }
            finally
            {
                if (version == _playVersion)
                {
                    _isLoading = false;
                }
            }
        }

        private void RebuildOrder(bool keepCurrentEntryFirst)
        {
            int currentEntry = CurrentIndex;
            _playOrder.Clear();
            for (int i = 0; i < _entries.Count; i++)
            {
                _playOrder.Add(i);
            }

            if (_order == MusicPlaylistOrder.Shuffle && _playOrder.Count > 1)
            {
                for (int i = _playOrder.Count - 1; i > 0; i--)
                {
                    int swap = _random.Next(i + 1);
                    int tmp = _playOrder[i];
                    _playOrder[i] = _playOrder[swap];
                    _playOrder[swap] = tmp;
                }
            }

            if (keepCurrentEntryFirst && currentEntry >= 0)
            {
                int idx = _playOrder.IndexOf(currentEntry);
                if (idx > 0)
                {
                    _playOrder.RemoveAt(idx);
                    _playOrder.Insert(0, currentEntry);
                }

                _orderPosition = 0;
            }
            else
            {
                _orderPosition = -1;
            }
        }
    }
}
