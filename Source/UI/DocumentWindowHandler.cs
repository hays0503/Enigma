using UnityEngine;
using UnityEngine.EventSystems;

namespace EnigmaMod.UI
{
    /// <summary>
    /// Drag / resize surface for a floating document window. Added at runtime to
    /// the window root, its title bar, a full-page drag catcher and a small corner
    /// grip. <see cref="Target"/> is the window root that actually moves/resizes,
    /// so dragging a child never shifts it inside its own window.
    ///
    /// The parent rect is resolved from <see cref="Target"/> on demand (never
    /// cached in Awake) because the handler is added before Target is assigned;
    /// caching it early gave the title-bar handler the wrong coordinate space and
    /// made dragging jump or do nothing.
    ///
    /// <see cref="CursorKind"/> also drives the mouse cursor on hover: 1 = move,
    /// 2 = resize, 0 = leave the cursor alone (the window body, which scrolls).
    /// </summary>
    public sealed class DocumentWindowHandler : MonoBehaviour,
        IDragHandler, IPointerDownHandler, IEndDragHandler,
        IPointerEnterHandler, IPointerExitHandler
    {
        public BookPanelHandler Owner;
        public int Section = -1;
        public bool Resize;
        public RectTransform Target;

        /// <summary>0 = no cursor change, 1 = move cursor, 2 = resize cursor.</summary>
        public int CursorKind;

        private Vector2 grabOffset;
        private Vector2 pressPosition;
        private float startScale;
        private bool hovering;

        private void Awake()
        {
            if (Target == null)
                Target = transform as RectTransform;
        }

        /// <summary>The rect the window lives in; recomputed from Target each use.</summary>
        private RectTransform ParentRect()
        {
            if (Target == null)
                Target = transform as RectTransform;
            return Target != null ? Target.parent as RectTransform : null;
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            var parentRect = ParentRect();
            if (Target == null || parentRect == null)
                return;

            // Clicking anywhere on a window raises it and marks its button.
            if (Owner != null)
                Owner.FocusDocument(Section);

            pressPosition = eventData.position;
            startScale = Target.localScale.x;

            Vector2 local;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    parentRect, eventData.position, eventData.pressEventCamera, out local))
                grabOffset = Target.anchoredPosition - local;
        }

        public void OnDrag(PointerEventData eventData)
        {
            var parentRect = ParentRect();
            if (Target == null || parentRect == null)
                return;

            if (Resize)
            {
                // Corner grip: dragging out (right/down) grows the window.
                float total = (eventData.position.x - pressPosition.x)
                            - (eventData.position.y - pressPosition.y);
                float scale = Mathf.Clamp(
                    startScale * (1f + total * 0.002f),
                    BookPanelHandler.DocWindowMinScale,
                    BookPanelHandler.DocWindowMaxScale);
                Target.localScale = new Vector3(scale, scale, 1f);
                return;
            }

            Vector2 local;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    parentRect, eventData.position, eventData.pressEventCamera, out local))
                Target.anchoredPosition = local + grabOffset;
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            // Remember where the window was left so it reopens in place.
            if (Owner != null)
                Owner.SaveDocumentLayout(Section);
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            hovering = true;
            ApplyCursor();
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            hovering = false;
            UiCursors.Reset();
        }

        private void OnDisable()
        {
            hovering = false;
            if (CursorKind != 0)
                UiCursors.Reset();
        }

        private void LateUpdate()
        {
            // Re-assert while hovered so the cursor survives anything else that
            // touches it (another handler's exit, a UI rebuild).
            if (hovering)
                ApplyCursor();
        }

        private void ApplyCursor()
        {
            if (CursorKind == 1)
                UiCursors.SetMove();
            else if (CursorKind == 2)
                UiCursors.SetResize();
        }
    }
}
