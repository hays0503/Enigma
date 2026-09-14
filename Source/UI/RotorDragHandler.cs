using UnityEngine;
using UnityEngine.EventSystems;

namespace EnigmaMod.UI
{
    /// <summary>
    /// Drag handle for one wheel on the rotor rack. The wheel's GameObject never
    /// changes slot: dropping only asks the owner to exchange the two slots'
    /// rotors (BookPanelHandler.EndRotorDrag), after which RenderRack() re-clips
    /// the sprites.
    ///
    /// While dragging the wheel is re-parented to <see cref="Overlay"/> — the panel
    /// root, so the ghost is hidden together with the panel — and stops casting
    /// raycasts so the drop target underneath stays reachable.
    ///
    /// The drag is also terminated when the mouse button goes up without a normal
    /// OnEndDrag (released outside the game window) and when the object is disabled
    /// mid-drag. Without those two guards the wheel would stay stranded as a child
    /// of the overlay, no longer following its slot — the "stuck wheel" bug.
    /// </summary>
    public sealed class RotorDragHandler : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        public BookPanelHandler Owner;
        public int SlotIndex;

        /// <summary>Panel root the ghost is parented to while dragging.</summary>
        public Transform Overlay;

        private RectTransform rect;
        private Transform homeParent;
        private Vector2 homePosition;
        private CanvasGroup canvasGroup;
        private Canvas rootCanvas;

        public void OnBeginDrag(PointerEventData eventData)
        {
            // The F2 key setup owns the machine; do not start a rack drag then.
            if (Owner == null || !Owner.CanStartRotorDrag)
                return;

            rect = transform as RectTransform;
            if (rect == null)
                return;

            homeParent = rect.parent;
            homePosition = rect.anchoredPosition;

            canvasGroup = GetComponent<CanvasGroup>();
            if (canvasGroup == null)
                canvasGroup = gameObject.AddComponent<CanvasGroup>();
            canvasGroup.blocksRaycasts = false;

            rootCanvas = GetComponentInParent<Canvas>();
            var overlay = Overlay != null
                ? Overlay
                : rootCanvas != null ? rootCanvas.transform : null;
            if (overlay != null)
            {
                rect.SetParent(overlay, true);
                rect.SetAsLastSibling();
            }

            Owner.BeginRotorDrag(SlotIndex);
            MoveTo(eventData.position, eventData.pressEventCamera);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (Owner == null || rect == null)
                return;

            MoveTo(eventData.position, eventData.pressEventCamera);
            Owner.UpdateRotorDrag(eventData.position, rootCanvas);
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            if (Owner == null || rect == null)
                return;

            Owner.EndRotorDrag(SlotIndex, eventData.position, rootCanvas);
            RestoreHome();
        }

        private void Update()
        {
            // Releasing the mouse outside the game window never reaches
            // OnEndDrag, so end the drag here instead of leaving the wheel floating.
            if (rect == null || Owner == null)
                return;
            if (Input.GetMouseButton(0))
                return;

            Owner.EndRotorDrag(SlotIndex, Input.mousePosition, rootCanvas);
            RestoreHome();
        }

        private void OnDisable()
        {
            // The panel can be closed mid-drag: put the wheel back without treating
            // it as a drop, so nothing is swapped by accident.
            if (rect != null && Owner != null)
                Owner.CancelRotorDrag();
            RestoreHome();
        }

        private void RestoreHome()
        {
            if (rect == null)
                return;

            rect.SetParent(homeParent, false);
            rect.anchoredPosition = homePosition;
            if (canvasGroup != null)
                canvasGroup.blocksRaycasts = true;
            rect = null;
        }

        private void MoveTo(Vector2 screenPosition, Camera eventCamera)
        {
            var parentRect = rect != null ? rect.parent as RectTransform : null;
            if (parentRect == null)
                return;

            Vector2 local;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    parentRect, screenPosition, eventCamera, out local))
            {
                rect.anchoredPosition = local;
            }
        }
    }
}
