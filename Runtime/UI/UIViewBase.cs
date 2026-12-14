using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace ZeffStudio.Framework.UI
{
    /// <summary>
    /// Base MonoBehaviour for layered UI views controlled by <see cref="UIManager"/>.
    /// Wire a <see cref="CanvasGroup"/> to automatically block input during transitions.
    /// </summary>
    public abstract class UIViewBase : MonoBehaviour, IUIView
    {
        [Header("UI View")]
        [SerializeField] private UILayer defaultLayer = UILayer.Screen;
        [SerializeField] private bool closeOnBackButton = true;
        [SerializeField] private CanvasGroup canvasGroup;

        public virtual string ViewId => GetType().Name;
        public virtual UILayer Layer => defaultLayer;
        public virtual bool CloseOnBackButton => closeOnBackButton;
        public GameObject RootObject => gameObject;

        public virtual void OnViewCreated()
        {
        }

        public virtual Task OnShowAsync(object payload, CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        public virtual void OnFocus()
        {
        }

        public virtual void OnBlur()
        {
        }

        public virtual Task OnHideAsync(CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        public virtual void SetInteractable(bool interactable)
        {
            if (canvasGroup != null)
            {
                canvasGroup.interactable = interactable;
                canvasGroup.blocksRaycasts = interactable;
            }
        }
    }
}
