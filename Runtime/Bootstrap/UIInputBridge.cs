using System;
using ZeffStudio.Framework.InputRouting;
using ZeffStudio.Framework.UI;

namespace ZeffStudio.Framework.Bootstrap
{
    /// <summary>
    /// Bridges <see cref="UIManager.InputLockChanged"/> to <see cref="InputContextService"/>
    /// via an <see cref="InputBlockLease"/> so active UI transitions automatically block chosen
    /// input channels without introducing a circular assembly dependency between UI and Input.
    /// </summary>
    public static class UIInputBridge
    {
        public static IDisposable AttachTransitionBlocker(
            UIManager ui,
            InputContextService input,
            InputChannelMask blockedChannels = InputChannelMask.UI)
        {
            if (ui == null)
            {
                throw new ArgumentNullException(nameof(ui));
            }

            if (input == null)
            {
                throw new ArgumentNullException(nameof(input));
            }

            return new TransitionBlockerSubscription(ui, input, blockedChannels);
        }

        private sealed class TransitionBlockerSubscription : IDisposable
        {
            private readonly UIManager _ui;
            private readonly InputContextService _input;
            private readonly InputChannelMask _blockedChannels;
            private InputBlockLease _activeLease;
            private bool _isDisposed;

            public TransitionBlockerSubscription(
                UIManager ui,
                InputContextService input,
                InputChannelMask blockedChannels)
            {
                _ui = ui;
                _input = input;
                _blockedChannels = blockedChannels;

                _ui.InputLockChanged += HandleInputLockChanged;
                HandleInputLockChanged(_ui.IsInputLocked);
            }

            public void Dispose()
            {
                if (_isDisposed)
                {
                    return;
                }

                _isDisposed = true;
                _ui.InputLockChanged -= HandleInputLockChanged;
                ReleaseActiveLease();
            }

            private void HandleInputLockChanged(bool locked)
            {
                if (_isDisposed)
                {
                    return;
                }

                if (locked)
                {
                    if ((_activeLease == null || _activeLease.IsReleased) && !_input.IsDisposed)
                    {
                        _activeLease = _input.AcquireBlock(_blockedChannels, "UIManager.Transition");
                    }
                }
                else
                {
                    ReleaseActiveLease();
                }
            }

            private void ReleaseActiveLease()
            {
                if (_activeLease != null)
                {
                    _activeLease.Release();
                    _activeLease = null;
                }
            }
        }
    }
}
