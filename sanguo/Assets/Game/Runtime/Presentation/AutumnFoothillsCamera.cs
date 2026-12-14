using UnityEngine;
using UnityEngine.InputSystem;

namespace Sanguo.Presentation
{
    [RequireComponent(typeof(Camera))]
    public sealed class AutumnFoothillsCamera : MonoBehaviour
    {
        private Camera view;
        private Sanguo.Streaming.BiomeWorldStreaming world;
        private Vector3 startPosition;
        private Vector3 groundAnchor;
        private bool dragging;
        private bool touchDrag;
        private PlayerCity city;
        private WorldTroops troops;
        private Vector2 press, midpoint;
        private float span;
        private bool ignore, moved, blocked, panning;
        private int firstId, secondId;
        private float planeHeight;

        private void Awake()
        {
            view = GetComponent<Camera>();
            world = GetComponent<Sanguo.Streaming.BiomeWorldStreaming>();
            startPosition = transform.position;
            city = GetComponent<PlayerCity>();
            troops = GetComponent<WorldTroops>();
        }

        public LocalBattleBootstrap Battle { get; set; }
        private void Update()
        {
            if (world)
                world.PauseIdleDownloads = Battle || (troops && troops.Session != null && troops.Session.Attacking > 0)
                    || (this.city && (this.city.Inside || this.city.Editing));
#if UNITY_EDITOR || SANGUO_GM
            // Claim a gesture before wheel zoom, battle, pinch or world actions see its first press.
            var gm = GMManager.Instance;
            if (gm && gm.gameObject == gameObject && gm.CaptureInput(Battle,
                ignore || dragging || (troops && troops.Dragging) || (this.city && this.city.HasPendingDrag)))
            {
                if (world) world.HoldingMap = false;
                return;
            }
#endif
            var city = Battle ? null : this.city;
            var touch = Touchscreen.current?.primaryTouch;
            var mouse = Mouse.current;
            if (world && mouse!=null)
            {
                float scroll = mouse.scroll.ReadValue().y;
                Vector2 pointer = mouse.position.ReadValue();
                if (Mathf.Abs(scroll)>.01f && view.pixelRect.Contains(pointer) && !(city && city.OverButton(pointer)))
                {
                    CancelPointer();
                    Vector3 viewport = view.ScreenToViewportPoint(pointer);
                    world.RequestZoom(scroll, viewport, city ? city.AnchorHeight(pointer) : 0);
                    dragging = false;
                }
            }
            bool touchDown = touch != null && touch.press.isPressed;
            bool mouseDown = mouse != null && mouse.leftButton.isPressed;
            if (world) world.HoldingMap = touchDown || mouseDown;
            if (Battle && !ignore && !dragging && (touchDown || mouseDown) &&
                Battle.Consume(touchDown ? touch.position.ReadValue() : mouse.position.ReadValue()))
            {
                blocked = ignore = true;
                dragging = false;
                span = 0;
                return;
            }
            if (world && world.HasOverview && touchDown)
            {
                Vector2 first = default, second = default;
                int count = 0, id1 = 0, id2 = 0;
                foreach (var finger in Touchscreen.current.touches)
                {
                    if (!finger.press.isPressed) continue;
                    Vector2 p = finger.position.ReadValue();
                    if (++count == 1)
                    {
                        first = p;
                        id1 = finger.touchId.ReadValue();
                    }
                    else
                    {
                        second = p;
                        id2 = finger.touchId.ReadValue();
                    }
                    if (finger.phase.ReadValue() == UnityEngine.InputSystem.TouchPhase.Began &&
                        (!view.pixelRect.Contains(p) || (city && city.OverButton(p))))
                        blocked = true;
                }
                if (count >= 2)
                {
                    if (troops) troops.CancelOrder();
                    if (city && (dragging || city.HasPendingDrag)) city.Cancel();
                    dragging = false;
                    ignore = true;
                    if (count != 2 || blocked)
                    {
                        span = 0;
                        return;
                    }
                    Vector2 center = (first + second) * .5f;
                    float distance = Mathf.Max(1, Vector2.Distance(first, second));
                    if (span > 0 && firstId == id1 && secondId == id2)
                    {
                        bool zoom = Mathf.Abs(distance - span) > 1;
                        if (!zoom && center == midpoint) return;
                        float height = city ? city.AnchorHeight(midpoint) : 0;
                        var surface = new Plane(Vector3.up, -height);
                        TryPoint(surface, midpoint, out var before);
                        if (zoom) world.Pinch(span / distance, view.ScreenToViewportPoint(center), height);
                        else distance = span;
                        TryPoint(surface, center, out var after);
                        transform.position = world.LimitMotion(transform.position + before - after);
                    }
                    else world.BeginPinch(view.ScreenToViewportPoint(center));
                    firstId = id1;
                    secondId = id2;
                    span = distance;
                    midpoint = center;
                    return;
                }
            }
            span = 0;
            if (troops && troops.Dragging)
            {
                if (touchDrag ? touch == null : mouse == null)
                {
                    troops.CancelOrder();
                    ignore = true;
                    return;
                }
                bool down = touchDrag ? touchDown : mouseDown;
                Vector2 screen = touchDrag ? touch.position.ReadValue() : mouse.position.ReadValue();
                if (touchDrag && touch.phase.ReadValue() == UnityEngine.InputSystem.TouchPhase.Canceled)
                    troops.CancelOrder();
                else if (down) troops.DragOrder(screen);
                else troops.EndOrder(screen);
                if (down) return;
            }
            if (dragging && touchDrag && (touch == null ||
                touch.phase.ReadValue() == UnityEngine.InputSystem.TouchPhase.Canceled))
                CancelPointer();
            if (!touchDown && !mouseDown)
            {
                if (dragging && !moved && city) city.Tap(press);
                if (city) city.EndDrag();
                blocked = ignore = dragging = false;
                return;
            }
            if (ignore) return;
            if (!dragging)
            {
                touchDrag = touchDown;
                press = touchDrag ? touch.position.ReadValue() : mouse.position.ReadValue();
                if (!view.pixelRect.Contains(press)) { blocked = ignore = true; return; }
                if (city && city.PressButton(press)) { blocked = ignore = true; return; }
                if (world && world.InFlight) world.Interrupt();
                if (troops && troops.BeginOrder(press)) return;
                planeHeight = city ? city.AnchorHeight(press) : 0;
                if (!TryPoint(new Plane(Vector3.up, -planeHeight), press, out groundAnchor)) return;
                dragging = true;
                moved = panning = false;
            }
            Vector2 position = touchDrag ? touch.position.ReadValue() : mouse.position.ReadValue();
            moved |= Vector2.Distance(position, press) > Mathf.Max(5, view.pixelHeight * .008f);
            if (!moved || !TryPoint(new Plane(Vector3.up, -planeHeight), position, out Vector3 groundPoint))
                return;
            if (!panning && city && city.Drag(press, position)) return;
            // A pan started on empty ground must never pick up a building as the camera moves.
            panning = true;
            Vector3 next = transform.position + groundAnchor - groundPoint;
            if (world)
            {
                world.ResumeMapFocus();
                transform.position = world.LimitMotion(next);
                return;
            }
            next.x = Mathf.Clamp(next.x, startPosition.x - 44f, startPosition.x + 44f);
            next.z = Mathf.Clamp(next.z, startPosition.z - 53f, startPosition.z + 55f);
            transform.position = next;
        }

        private bool TryPoint(Plane plane, Vector2 screen, out Vector3 point)
        {
            Ray ray = view.ScreenPointToRay(screen);
            bool hit = plane.Raycast(ray, out float distance);
            point = ray.GetPoint(distance);
            return hit;
        }

        internal void CancelPointer()
        {
            if (troops) troops.CancelOrder();
            if (city && (dragging || city.HasPendingDrag)) city.Cancel();
            dragging = false;
            ignore = true;
            span = 0;
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!focused)
            {
                CancelPointer();
                blocked = true;
            }
        }
    }
}
