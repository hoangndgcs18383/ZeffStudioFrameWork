using System;

namespace ZeffStudio.Framework.InputRouting
{
    /// <summary>
    /// Logical input channels controlled by <see cref="InputContextService"/>.
    /// Map each bit to your Unity Input System ActionMaps or legacy input handlers via <see cref="IInputChannelSink"/>.
    /// </summary>
    [Flags]
    public enum InputChannelMask
    {
        None = 0,
        Gameplay = 1 << 0,
        UI = 1 << 1,
        Cutscene = 1 << 2,
        Tutorial = 1 << 3,
        System = 1 << 4,
        All = Gameplay | UI | Cutscene | Tutorial | System
    }

    /// <summary>
    /// Bridge implemented by game input controllers (e.g. Unity Input System ActionMaps)
    /// to react whenever <see cref="InputContextService"/> updates active channels.
    /// </summary>
    public interface IInputChannelSink
    {
        void ApplyEnabledChannels(InputChannelMask enabledChannels);
    }

    /// <summary>
    /// Idempotent lease blocking one or more <see cref="InputChannelMask"/> bits while held.
    /// Safe to store inside a <c>LeaseBag</c> so destroying a popup or cutscene controller releases its lock.
    /// </summary>
    public sealed class InputBlockLease : IDisposable
    {
        private Action _release;
        private bool _isReleased;

        public int LeaseId { get; }
        public InputChannelMask BlockedChannels { get; }
        public string Reason { get; }
        public bool IsReleased => _isReleased;

        internal InputBlockLease(int leaseId, InputChannelMask blockedChannels, string reason, Action release)
        {
            LeaseId = leaseId;
            BlockedChannels = blockedChannels;
            Reason = reason ?? string.Empty;
            _release = release;
            _isReleased = release == null;
        }

        public void Release()
        {
            if (_isReleased)
            {
                return;
            }

            _isReleased = true;
            Action release = _release;
            _release = null;
            release?.Invoke();
        }

        public void Dispose() => Release();
    }

    /// <summary>
    /// Idempotent lease overriding the allowed <see cref="InputChannelMask"/> by priority.
    /// Highest <see cref="Priority"/> active context wins; equal priorities resolve by latest acquisition (LIFO).
    /// </summary>
    public sealed class InputContextLease : IDisposable
    {
        private Action _release;
        private bool _isReleased;

        public int LeaseId { get; }
        public InputChannelMask AllowedChannels { get; }
        public int Priority { get; }
        public string Reason { get; }
        public bool IsReleased => _isReleased;

        internal InputContextLease(
            int leaseId,
            InputChannelMask allowedChannels,
            int priority,
            string reason,
            Action release)
        {
            LeaseId = leaseId;
            AllowedChannels = allowedChannels;
            Priority = priority;
            Reason = reason ?? string.Empty;
            _release = release;
            _isReleased = release == null;
        }

        public void Release()
        {
            if (_isReleased)
            {
                return;
            }

            _isReleased = true;
            Action release = _release;
            _release = null;
            release?.Invoke();
        }

        public void Dispose() => Release();
    }
}
