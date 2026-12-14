using System;
using UnityEngine;

namespace ZeffStudio.Framework.Localization
{
    /// <summary>
    /// Optional MonoBehaviour component binding a localization key to a UI text callback
    /// and automatically unbinding in <see cref="OnDestroy"/>.
    /// Override <see cref="ApplyLocalizedText"/> in subclasses to update TMP_Text or Unity UI Text cleanly.
    /// </summary>
    public class LocalizedTextBinder : MonoBehaviour
    {
        [SerializeField] private string localizationKey = string.Empty;

        private LocalizationService _service;
        private Action<string> _applyText;
        private IDisposable _subscription;

        public string LocalizationKey => localizationKey;

        public void Bind(LocalizationService service, Action<string> applyText = null)
        {
            _service = service ?? throw new ArgumentNullException(nameof(service));
            _applyText = applyText;
            Rebind();
        }

        public void SetKey(string key)
        {
            localizationKey = key ?? string.Empty;
            if (_service != null)
            {
                Rebind();
            }
        }

        public void Unbind()
        {
            if (_subscription != null)
            {
                _subscription.Dispose();
                _subscription = null;
            }
        }

        protected virtual void ApplyLocalizedText(string resolvedText)
        {
        }

        protected virtual void OnDestroy()
        {
            Unbind();
            _service = null;
            _applyText = null;
        }

        private void Rebind()
        {
            Unbind();
            if (_service == null || _service.IsDisposed || string.IsNullOrEmpty(localizationKey))
            {
                return;
            }

            _subscription = _service.BindKey(localizationKey, resolved =>
            {
                _applyText?.Invoke(resolved);
                ApplyLocalizedText(resolved);
            }, invokeImmediately: true);
        }
    }
}
