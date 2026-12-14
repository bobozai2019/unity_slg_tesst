#if UNITY_EDITOR || SANGUO_GM
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using TouchPhase = UnityEngine.InputSystem.TouchPhase;

namespace Sanguo.Presentation
{
    public sealed partial class GMManager
    {
        private readonly List<(Rect area, Action tap)> targets = new();
        private Rect clippedArea, tabsArea, rowsArea, sliderArea;
        private float rowsOffset, tabsOffset, maxRows, maxTabs;
        private float tabStep;
        private int tabIndex;
        private Vector2 pressPoint, previousPoint;
        private bool captured, multiple, swiped, fromTouch, opening;
        private int fingerId, consumeFrame = -1, observedRevision = -1;
        private (Rect area, Action tap) pressed;
        private TouchScreenKeyboard keyboard;
        private bool focusField;
        public bool Open { get; set; }
        internal bool BlocksRetry => !Suppressed && (Open || captured || consumeFrame == Time.frameCount);
        private static float PanelScale => Mathf.Max(.01f, WorldHudLayout.Current.Scale);
        private bool DraggingOrder => gmField && gmField.Dragging;

        // All public rectangles are in screen pixels, with an IMGUI top-left origin.
        public Rect EntryRect
        {
            get
            {
                float s = PanelScale;
                Rect safe = Screen.safeArea;
                float top = Screen.height - safe.yMax;
                float y = top + 12 * s;
                if (gmInput && gmInput.Battle && !gmInput.Battle.hidePanel)
                    y = top + 62 * Mathf.Min(Screen.width / 360f, Screen.height / 520f) + 8 * s;
                Rect notice = gmWorld ? gmWorld.MapNotice : default;
                float x = safe.x + 12 * s;
                if (notice.xMax > x && notice.xMin < x + 56 * s)
                    y = Mathf.Max(y, notice.yMax + 8 * s);
                return new Rect(x, y, 56 * s, 44 * s);
            }
        }

        public Rect DrawerRect
        {
            get
            {
                float s = PanelScale;
                Rect safe = Screen.safeArea;
                float top = Screen.height - safe.yMax;
                float bottom = Screen.height - safe.yMin;
                if (keyboard != null && TouchScreenKeyboard.visible)
                    bottom = Mathf.Min(bottom, Screen.height - TouchScreenKeyboard.area.yMax);
                float height = Mathf.Max(0, bottom - top);
                if (height >= 540 * s && keyboard == null) height *= .65f;
                float width = Mathf.Min(safe.width - 24 * s, 440 * s);
                return new Rect(safe.center.x - width / 2, bottom - height, width, height);
            }
        }

        private static Rect Logical(Rect r)
        {
            return new Rect(r.position / PanelScale, r.size / PanelScale);
        }

        private void Target(Rect rect, Action action)
        {
            if (action == null) return;
            if (clippedArea.width > 0)
            {
                rect.position += clippedArea.position;
                rect.yMin = Mathf.Max(rect.yMin, clippedArea.yMin);
                rect.yMax = Mathf.Min(rect.yMax, clippedArea.yMax);
                rect.xMin = Mathf.Max(rect.xMin, clippedArea.xMin);
                rect.xMax = Mathf.Min(rect.xMax, clippedArea.xMax);
            }
            // A sliver of the next control is a scroll affordance, not a safe tap target.
            if (rect.width >= 22 && rect.height >= 22) targets.Add((rect, action));
        }

        private void BeginPress(Vector2 point)
        {
            pressPoint = previousPoint = point;
            opening = !Open;
            captured = true;
            multiple = swiped = false;
            pressed = default;
            if (opening) return;
            // The last painted control wins. Never dispatch a release to a newly exposed row.
            for (int i = targets.Count - 1; i >= 0; --i)
            {
                if (!targets[i].area.Contains(point)) continue;
                pressed = targets[i];
                break;
            }
        }

        private void DragPanel(Vector2 point, float wheel)
        {
            var origin = captured ? pressPoint : point;
            Vector2 delta = previousPoint - point;
            if (sliderArea.Contains(origin) && captured) SetSlider(point.x);
            else if (tabsArea.Contains(origin))
            {
                tabsOffset = Mathf.Clamp(tabsOffset + (captured ? delta.x : Mathf.Sign(wheel) * tabStep), 0, maxTabs);
                tabIndex = Mathf.RoundToInt(tabsOffset / tabStep);
            }
            else if (rowsArea.Contains(origin))
                rowsOffset = Mathf.Clamp(rowsOffset + (captured ? delta.y : wheel), 0, maxRows);
        }

        internal bool CaptureInput(LocalBattleBootstrap battle, bool worldBusy)
        {
            if (Suppressed || !isActiveAndEnabled || (battle && battle.hidePanel))
            {
                if (Open || captured)
                {
                    CancelDialog();
                    captured = Open = false;
                }
                return false;
            }
            SyncTarget();
            if (observedRevision != Revision)
            {
                observedRevision = Revision;
                if (captured) multiple = true;
                CancelDialog();
                targets.Clear();
            }
            if (Open) UpdateTextInput();
            if (!captured && consumeFrame == Time.frameCount) return true;
            var screen = Touchscreen.current;
            var mouse = Mouse.current;
            var touch = screen?.primaryTouch;
            bool touchDown = touch != null && touch.press.isPressed;
            bool mouseDown = mouse != null && mouse.leftButton.isPressed;
            bool held = touchDown || mouseDown;
            if (!Open && !captured && (worldBusy || DraggingOrder || !held && mouse == null)) return false;
            bool useTouch = captured ? fromTouch : touchDown;
            Vector2 pixel = (useTouch ? touch?.position.ReadValue() : mouse?.position.ReadValue()) ?? default;
            pixel.y = Screen.height - pixel.y;
            Vector2 point = pixel / PanelScale;
            if (!captured && !held)
            {
                if (mouse != null && Mathf.Abs(mouse.scroll.ReadValue().y) > .01f)
                {
                    if (!Open) return EntryRect.Contains(pixel);
                    DragPanel(point, -Mathf.Sign(mouse.scroll.ReadValue().y) * 36);
                }
                return Open || consumeFrame == Time.frameCount;
            }
            int count = 0;
            if (touchDown)
                foreach (var contact in screen.touches)
                    if (contact.press.isPressed) count++;
            if (!captured)
            {
                bool began = touchDown ? touch.phase.ReadValue() == TouchPhase.Began ||
                    touch.press.wasPressedThisFrame : mouse.leftButton.wasPressedThisFrame;
                if (!Open && (!began || !EntryRect.Contains(pixel))) return false;
                fromTouch = useTouch;
                fingerId = useTouch ? touch.touchId.ReadValue() : 0;
                BeginPress(point);
                if (!began) multiple = true;
            }
            consumeFrame = Time.frameCount;
            if (count > 1 || (held && (fromTouch != touchDown ||
                (fromTouch && touch.touchId.ReadValue() != fingerId)))) multiple = true;
            if (fromTouch && (touch == null || touch.phase.ReadValue() == TouchPhase.Canceled)) multiple = true;
            swiped |= Vector2.Distance(pressPoint, point) > 6;
            if (!multiple && !opening && (swiped || sliderArea.Contains(pressPoint))) DragPanel(point, 0);
            previousPoint = point;
            if (held) return true;
            captured = false;
            if (!multiple && !opening && sliderArea.Contains(pressPoint) && edited?.applyMode == "Immediate")
            {
                SubmitInput();
                return true;
            }
            if (multiple || swiped) return true;
            if (opening)
            {
                if (EntryRect.Contains(pixel) && !DraggingOrder) Open = true;
            }
            else if (pressed.area.Contains(point)) pressed.tap?.Invoke();
            return true;
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!focused && captured) multiple = true;
        }

        private void HideKeyboard()
        {
            if (keyboard != null) keyboard.active = false;
            keyboard = null;
            focusField = false;
        }

        private void ShowKeyboard()
        {
            if (!TouchScreenKeyboard.isSupported)
            {
                focusField = true;
                return;
            }
            bool number = edited != null && (edited.type == "Number" || edited.type == "Slider");
            keyboard = TouchScreenKeyboard.Open(editValue, number ? TouchScreenKeyboardType.NumbersAndPunctuation :
                TouchScreenKeyboardType.Default, false, false, false, false, edited?.name ?? "搜索");
        }

        private void UpdateTextInput()
        {
            var keys = Keyboard.current;
            bool back = keys != null && keys.escapeKey.wasPressedThisFrame;
            if (keyboard != null)
            {
                editValue = keyboard.text;
                if (back || keyboard.status != TouchScreenKeyboard.Status.Visible)
                {
                    HideKeyboard();
                    return;
                }
            }
            if (!back) return;
            if (captured) multiple = true;
            consumeFrame = Time.frameCount;
            Back();
        }
    }
}
#endif
