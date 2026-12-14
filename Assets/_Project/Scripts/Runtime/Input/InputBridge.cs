using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
#if TAXI_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.EnhancedTouch;
using ETouch = UnityEngine.InputSystem.EnhancedTouch.Touch;
#endif

namespace TaxiEmpire
{
    public enum PointerPhase { Began, Moved, Stationary, Ended }

    public struct PointerSample
    {
        public int Id;
        public Vector2 Position;
        public Vector2 Delta;
        public PointerPhase Phase;
        public bool StartedOverUI;
    }

    /// <summary>
    /// Dokunma / fare girdisini tek tip örneklere çevirir. Input System paketi etkinse onu, değilse eski
    /// Input Manager'ı kullanır (ProjectSetup ikisini birden açar). Fare: sol sürükle = kaydır, tekerlek = yakınlaş,
    /// sağ sürükle = döndür (editör/PC için).
    /// </summary>
    public static class InputBridge
    {
        private static readonly List<PointerSample> Samples = new List<PointerSample>(8);
        private static readonly Dictionary<int, bool> OverUiAtStart = new Dictionary<int, bool>();
        private static readonly List<RaycastResult> RaycastBuffer = new List<RaycastResult>(16);
        private static PointerEventData _ped;
        private static EventSystem _pedEs;
        private static int _frame = -1;
        private static bool _enabled;

        public static float ScrollDelta { get; private set; }
        public static Vector2 RotateDrag { get; private set; }
        public static bool MouseMode { get; private set; }

        public static IReadOnlyList<PointerSample> Pointers
        {
            get { Refresh(); return Samples; }
        }

        public static void Enable()
        {
            if (_enabled) return;
            _enabled = true;
#if TAXI_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
            EnhancedTouchSupport.Enable();
#endif
        }

        public static bool IsOverUI(Vector2 screenPos)
        {
            var es = EventSystem.current;
            if (es == null) return false;
            if (_ped == null || _pedEs != es) { _ped = new PointerEventData(es); _pedEs = es; }
            _ped.position = screenPos;
            RaycastBuffer.Clear();
            es.RaycastAll(_ped, RaycastBuffer);
            return RaycastBuffer.Count > 0;
        }

        private static void Add(int id, Vector2 pos, Vector2 delta, PointerPhase phase)
        {
            bool over;
            if (phase == PointerPhase.Began || !OverUiAtStart.TryGetValue(id, out over))
            {
                over = IsOverUI(pos);
                OverUiAtStart[id] = over;
            }
            Samples.Add(new PointerSample { Id = id, Position = pos, Delta = delta, Phase = phase, StartedOverUI = over });
            if (phase == PointerPhase.Ended) OverUiAtStart.Remove(id);
        }

        private static void Refresh()
        {
            if (_frame == Time.frameCount) return;
            _frame = Time.frameCount;
            Samples.Clear();
            ScrollDelta = 0f;
            RotateDrag = Vector2.zero;
            MouseMode = false;
            if (!_enabled) Enable();
#if TAXI_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
            var touches = ETouch.activeTouches;
            for (int i = 0; i < touches.Count; i++)
            {
                var t = touches[i];
                PointerPhase ph;
                switch (t.phase)
                {
                    case UnityEngine.InputSystem.TouchPhase.Began: ph = PointerPhase.Began; break;
                    case UnityEngine.InputSystem.TouchPhase.Moved: ph = PointerPhase.Moved; break;
                    case UnityEngine.InputSystem.TouchPhase.Ended:
                    case UnityEngine.InputSystem.TouchPhase.Canceled: ph = PointerPhase.Ended; break;
                    default: ph = PointerPhase.Stationary; break;
                }
                Add(t.touchId, t.screenPosition, t.delta, ph);
            }
            if (touches.Count == 0)
            {
                var m = Mouse.current;
                if (m != null)
                {
                    MouseMode = true;
                    Vector2 pos = m.position.ReadValue();
                    Vector2 d = m.delta.ReadValue();
                    if (m.leftButton.wasPressedThisFrame) Add(-1, pos, Vector2.zero, PointerPhase.Began);
                    else if (m.leftButton.isPressed) Add(-1, pos, d, d.sqrMagnitude > 0f ? PointerPhase.Moved : PointerPhase.Stationary);
                    else if (m.leftButton.wasReleasedThisFrame) Add(-1, pos, d, PointerPhase.Ended);
                    float sc = m.scroll.ReadValue().y;
                    if (Mathf.Abs(sc) > 0.01f && !IsOverUI(pos)) ScrollDelta = Mathf.Sign(sc);
                    if (m.rightButton.isPressed && !IsOverUI(pos)) RotateDrag = d;
                }
            }
#elif ENABLE_LEGACY_INPUT_MANAGER
            if (Input.touchCount > 0)
            {
                for (int i = 0; i < Input.touchCount; i++)
                {
                    var t = Input.GetTouch(i);
                    PointerPhase ph;
                    switch (t.phase)
                    {
                        case UnityEngine.TouchPhase.Began: ph = PointerPhase.Began; break;
                        case UnityEngine.TouchPhase.Moved: ph = PointerPhase.Moved; break;
                        case UnityEngine.TouchPhase.Ended:
                        case UnityEngine.TouchPhase.Canceled: ph = PointerPhase.Ended; break;
                        default: ph = PointerPhase.Stationary; break;
                    }
                    Add(t.fingerId, t.position, t.deltaPosition, ph);
                }
            }
            else if (Input.mousePresent)
            {
                MouseMode = true;
                Vector2 pos = Input.mousePosition;
                Vector2 d = new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")) * 10f;
                if (Input.GetMouseButtonDown(0)) Add(-1, pos, Vector2.zero, PointerPhase.Began);
                else if (Input.GetMouseButton(0)) Add(-1, pos, d, d.sqrMagnitude > 0f ? PointerPhase.Moved : PointerPhase.Stationary);
                else if (Input.GetMouseButtonUp(0)) Add(-1, pos, d, PointerPhase.Ended);
                float sc = Input.mouseScrollDelta.y;
                if (Mathf.Abs(sc) > 0.01f && !IsOverUI(pos)) ScrollDelta = Mathf.Sign(sc);
                if (Input.GetMouseButton(1) && !IsOverUI(pos)) RotateDrag = d;
            }
#endif
        }

        /// <summary>uGUI için doğru giriş modülünü olan bir EventSystem kurar.</summary>
        public static EventSystem CreateEventSystem(Transform parent)
        {
            var go = new GameObject("EventSystem");
            go.transform.SetParent(parent, false);
            var es = go.AddComponent<EventSystem>();
#if TAXI_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
            go.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
#else
            go.AddComponent<StandaloneInputModule>();
#endif
            return es;
        }
    }
}
