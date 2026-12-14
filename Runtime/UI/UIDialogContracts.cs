using System;

namespace ZeffStudio.Framework.UI
{
    public enum DialogChoice
    {
        Dismissed = 0,
        Confirm = 1,
        Cancel = 2,
        Alternate = 3
    }

    public sealed class ConfirmDialogPayload
    {
        public string Title { get; }
        public string Message { get; }
        public string ConfirmText { get; }
        public string CancelText { get; }
        public string AlternateText { get; }

        public ConfirmDialogPayload(
            string title,
            string message,
            string confirmText = "Đồng ý",
            string cancelText = "Hủy",
            string alternateText = null)
        {
            Title = title ?? string.Empty;
            Message = message ?? string.Empty;
            ConfirmText = confirmText ?? "Đồng ý";
            CancelText = cancelText ?? "Hủy";
            AlternateText = alternateText;
        }
    }

    public interface IUIDialogView<TResult> : IUIView
    {
        TResult DefaultDismissResult { get; }
        void BindDialogCompletion(Action<TResult> onComplete);
    }

    public abstract class UIDialogViewBase<TResult> : UIViewBase, IUIDialogView<TResult>
    {
        private Action<TResult> _onComplete;

        public virtual TResult DefaultDismissResult => default;

        public void BindDialogCompletion(Action<TResult> onComplete)
        {
            _onComplete = onComplete;
        }

        protected void CompleteDialog(TResult result)
        {
            Action<TResult> callback = _onComplete;
            _onComplete = null;
            callback?.Invoke(result);
        }
    }
}
