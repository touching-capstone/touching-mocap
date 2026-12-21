// 캐릭터를 잡고 돌려 보기 (#69 3D 보기 1차)
//
// 카메라에 붙인다. 캐릭터의 골반을 따라가면서:
//   - 왼쪽 버튼 드래그: 좌우·위아래로 돌려 보기
//   - 휠 / 트랙패드 두 손가락 위아래 / 오른쪽 버튼 드래그 / ↑ ↓ 키: 가까이 · 멀리
//   - 더블 클릭 또는 R: 처음 각도로
//   - 터치 화면: 한 손가락 드래그 = 돌리기 · 두 손가락 벌리기/오므리기 = 가까이 · 멀리 · 두 번 톡톡 = 처음 각도
// 가까이 할 때는 화면 가운데가 아니라 **커서(또는 두 손가락 가운데)가 가리키는 곳**이 커진다 — 손·발을 크게 보려고.
//   멀리 하면 다시 캐릭터 가운데로 돌아온다 (처음 거리까지 가면 완전히 가운데). 화면 밖으로 캐릭터를 잃어버리지 않게 하려는 것.
// App(C)이 쓸 때: Rotate(dx, dy) · Zoom(d) · ZoomAt(d, 화면 좌표) · PinchAt(배율, 화면 좌표) · ResetView() 를 직접 불러도 되고,
//   inputEnabled를 끄면 마우스·터치를 읽지 않는다. 화면 좌표 = 픽셀, 왼쪽 아래가 (0,0) (Input System의 마우스·터치 위치 그대로).
// viewport(0~1 화면 비율)를 정하면 그 칸 안에서 시작한 드래그·휠만 받는다 (레슨 화면의 3D 칸).
using Touching.Remote;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Touching.View
{
    [RequireComponent(typeof(Camera))]
    public class OrbitView : MonoBehaviour
    {
        [Tooltip("따라갈 대상. 비우면 장면의 RemoteAvatar(캐릭터 골반)를 찾는다")]
        public Transform target;
        [Tooltip("대상에서 얼마나 위를 볼지 (m). 골반을 따라갈 때 0.1이면 배꼽쯤")]
        public float heightOffset = 0.1f;

        [Header("조작")]
        public bool inputEnabled = true;
        [Tooltip("마우스 1픽셀당 도는 각도")]
        public float rotateSpeed = 0.7f;
        [Tooltip("휠 한 칸당 거리 변화 비율")]
        public float zoomStep = 0.12f;
        public float minDistance = 1.2f;
        public float maxDistance = 8f;
        [Tooltip("커서 쪽으로 확대할 때 보는 곳이 캐릭터에서 벗어날 수 있는 한계 (m)")]
        public float maxPan = 1.2f;
        [Tooltip("위아래 각도 한계 (도). 바닥 아래로 내려가지 않게")]
        public float minPitch = -5f;
        public float maxPitch = 80f;
        [Tooltip("이 화면 칸 안에서 시작한 조작만 받는다 (0~1 비율, 왼쪽 아래가 0,0)")]
        public Rect viewport = new Rect(0f, 0f, 1f, 1f);

        [Header("움직임")]
        [Tooltip("캐릭터가 이동할 때 따라가는 빠르기 (클수록 바로 따라감)")]
        public float followSpeed = 6f;
        [Tooltip("돌리기·확대가 부드럽게 따라오는 빠르기")]
        public float smoothSpeed = 30f;

        /// <summary>지금 좌우 각도(도). 0 = 처음 보던 방향</summary>
        public float Yaw => yaw;
        public float Pitch => pitch;
        public float Distance => distance;

        float yaw, pitch, distance;            // 목표값
        float curYaw, curPitch, curDistance;   // 화면에 적용된 값 (부드럽게 따라감)
        float yaw0, pitch0, distance0;
        Vector3 focus;
        Vector3 pan, curPan;                   // 커서 쪽으로 확대하며 옮겨진 "보는 곳" (캐릭터 기준, 월드 방향)
        bool hasFocus, dragging, zooming;
        float lastClickTime = -1f;
        Vector2 zoomAnchor;                    // 오른쪽 버튼 드래그를 시작한 자리
        bool touchDragging, pinching;
        float lastPinch, lastTapTime = -1f;
        Camera cam;

        void OnEnable()
        {
            cam = GetComponent<Camera>();
            FindTarget();
            Recenter();
        }

        /// <summary>지금 카메라가 있는 위치를 "처음 각도"로 삼는다 (카메라를 직접 옮긴 뒤에 부른다)</summary>
        public void Recenter()
        {
            Vector3 f = FocusPoint();
            Vector3 off = transform.position - f;
            distance = Mathf.Clamp(off.magnitude, minDistance, maxDistance);
            yaw = Mathf.Atan2(off.x, off.z) * Mathf.Rad2Deg;
            pitch = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(off.y / Mathf.Max(off.magnitude, 1e-4f), -1f, 1f)) * Mathf.Rad2Deg, minPitch, maxPitch);
            yaw0 = curYaw = yaw; pitch0 = curPitch = pitch; distance0 = curDistance = distance;
            pan = curPan = Vector3.zero;
            focus = f; hasFocus = true;
        }

        void FindTarget()
        {
            if (target != null) return;
            Follow(FindFirstObjectByType<RemoteAvatar>());
        }

        /// <summary>이 캐릭터 앞(캐릭터가 바라보는 -Z 쪽) distance 미터에 카메라를 놓고, 거기를 처음 각도로 삼아 따라간다</summary>
        public void Frame(RemoteAvatar avatar, float distance = 4.5f, float height = 1.2f)
        {
            Follow(avatar);
            Vector3 p = target != null ? target.position : Vector3.zero;   // 골반 기준: 캐릭터 몸은 프리팹 위치에서 벗어나 있을 수 있다
            transform.SetPositionAndRotation(new Vector3(p.x, height, p.z - distance), Quaternion.Euler(5f, 0f, 0f));
            Recenter();
        }

        /// <summary>이 캐릭터를 따라간다 (골반이 있으면 골반). 캐릭터가 여럿인 화면에서 칸마다 따로 정할 때 쓴다</summary>
        public void Follow(RemoteAvatar avatar)
        {
            if (avatar == null) return;
            target = avatar.transform;
            if (avatar.character != null)
            {
                var anim = avatar.character.GetComponent<Animator>();
                var hips = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.Hips) : null;
                if (hips != null) target = hips;
            }
        }

        Vector3 FocusPoint()
        {
            if (target == null) return new Vector3(0f, 1f, 0f);
            return target.position + Vector3.up * heightOffset;
        }

        /// <summary>돌린다. dx·dy는 화면 픽셀 (오른쪽·위가 +)</summary>
        public void Rotate(float dx, float dy)
        {
            yaw += dx * rotateSpeed;
            pitch = Mathf.Clamp(pitch - dy * rotateSpeed, minPitch, maxPitch);
        }

        /// <summary>가까이(+) · 멀리(-). 1 = 휠 한 칸. 화면 가운데를 기준으로</summary>
        public void Zoom(float steps)
        {
            ZoomTo(distance * Mathf.Pow(1f - zoomStep, steps), null);
        }

        /// <summary>가까이(+) · 멀리(-). 가까이 할 때 이 화면 좌표(픽셀, 왼쪽 아래 0,0)가 가리키는 곳이 그 자리에 머문다</summary>
        public void ZoomAt(float steps, Vector2 screenPos)
        {
            ZoomTo(distance * Mathf.Pow(1f - zoomStep, steps), screenPos);
        }

        /// <summary>두 손가락 벌리기. scale = 지금 손가락 사이 거리 ÷ 직전 거리 (1보다 크면 가까이). screenPos = 두 손가락 가운데</summary>
        public void PinchAt(float scale, Vector2 screenPos)
        {
            if (scale <= 0.01f) return;
            ZoomTo(distance / scale, screenPos);
        }

        void ZoomTo(float newDistance, Vector2? screenPos)
        {
            float d0 = distance, d1 = Mathf.Clamp(newDistance, minDistance, maxDistance);
            if (Mathf.Approximately(d0, d1)) return;
            if (d1 < d0)
            {
                // 가까이: 커서가 가리키던 점이 화면의 같은 자리에 남도록 보는 곳을 그쪽으로 옮긴다.
                // 보는 곳을 지나는 화면과 나란한 면에서, 커서 자리 = 보는 곳 + (오른쪽·x + 위·y)·거리 → 거리가 줄어든 만큼 보는 곳이 따라간다
                if (screenPos.HasValue && cam != null && !cam.orthographic && TryNdc(screenPos.Value, out Vector2 ndc))
                {
                    Quaternion rot = Quaternion.Euler(pitch, yaw + 180f, 0f);
                    float t = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
                    pan += (rot * Vector3.right * (ndc.x * t * cam.aspect) + rot * Vector3.up * (ndc.y * t)) * (d0 - d1);
                }
            }
            else
            {
                // 멀리: 캐릭터 가운데로 되돌아온다. 처음 거리에 닿으면 완전히 가운데
                pan = d0 < distance0 ? pan * Mathf.Clamp01((distance0 - d1) / (distance0 - d0)) : Vector3.zero;
            }
            pan = Vector3.ClampMagnitude(pan, maxPan);
            distance = d1;
        }

        // 화면 좌표(픽셀) → 이 카메라 칸 안의 위치 (-1~1, 가운데 0). 칸 밖이면 가장자리로 자른다
        bool TryNdc(Vector2 screenPos, out Vector2 ndc)
        {
            ndc = Vector2.zero;
            if (viewport.width <= 0f || viewport.height <= 0f) return false;
            float sx = screenPos.x / Mathf.Max(Screen.width, 1), sy = screenPos.y / Mathf.Max(Screen.height, 1);
            ndc = new Vector2(Mathf.Clamp((sx - viewport.x) / viewport.width * 2f - 1f, -1f, 1f),
                              Mathf.Clamp((sy - viewport.y) / viewport.height * 2f - 1f, -1f, 1f));
            return true;
        }

        /// <summary>카메라 거리를 몇 배로 바꾼다 ("처음 각도"의 거리도 같이). 화면에 담을 것이 넓어질 때 (나란히 보기)</summary>
        public void ScaleDistance(float factor)
        {
            if (factor <= 0f) return;
            distance = Mathf.Clamp(distance * factor, minDistance, maxDistance);
            distance0 = Mathf.Clamp(distance0 * factor, minDistance, maxDistance);
        }

        /// <summary>처음 각도에서 돌린 각도 (도). 레슨 신호로 상대 화면에 보낼 때 (Version 4)</summary>
        public float YawFromStart => yaw - yaw0;
        /// <summary>카메라 거리 ÷ 처음 거리 (작을수록 확대)</summary>
        public float DistanceRatio => distance0 > 1e-4f ? distance / distance0 : 1f;
        /// <summary>확대하며 옮겨 간 "보는 곳" (월드 방향, 미터)</summary>
        public Vector3 Pan => pan;
        /// <summary>캐릭터를 따라가는 기준점 (보는 곳 = 이것 + Pan)</summary>
        public Vector3 Focus => FocusPoint();

        /// <summary>상대(강사)가 보는 시점으로 맞춘다. 부드럽게 따라간다 (smoothSpeed)</summary>
        public void SetView(float yawFromStart, float pitchDeg, float distanceRatio, Vector3 panWorld)
        {
            float want = yaw0 + yawFromStart;
            yaw = curYaw + Mathf.DeltaAngle(curYaw, want);     // 여러 바퀴 돌린 뒤에도 가까운 쪽으로
            pitch = Mathf.Clamp(pitchDeg, minPitch, maxPitch);
            distance = Mathf.Clamp(distance0 * Mathf.Max(0.01f, distanceRatio), minDistance, maxDistance);
            pan = Vector3.ClampMagnitude(panWorld, maxPan);
        }

        public void ResetView()
        {
            // 여러 바퀴 돌린 뒤에도 가까운 쪽으로 돌아가게
            yaw = curYaw + Mathf.DeltaAngle(curYaw, yaw0);
            pitch = pitch0;
            distance = distance0;
            pan = Vector3.zero;
        }

        bool InViewport(Vector2 p)
        {
            return viewport.Contains(new Vector2(p.x / Mathf.Max(Screen.width, 1), p.y / Mathf.Max(Screen.height, 1)));
        }

        void ReadInput()
        {
            var mouse = Mouse.current;
            if (mouse != null)
            {
                Vector2 pos = mouse.position.ReadValue();
                if (mouse.leftButton.wasPressedThisFrame && InViewport(pos))
                {
                    dragging = true;
                    if (Time.unscaledTime - lastClickTime < 0.3f) ResetView();
                    lastClickTime = Time.unscaledTime;
                }
                if (mouse.leftButton.wasReleasedThisFrame) dragging = false;
                if (dragging && mouse.leftButton.isPressed)
                {
                    Vector2 d = mouse.delta.ReadValue();
                    if (d.sqrMagnitude > 0f) Rotate(d.x, d.y);
                }
                // 휠 또는 트랙패드 두 손가락 위아래. 기기마다 값 크기가 달라서(휠 ±120, 트랙패드 ±1 안팎) 범위를 자른다
                float wheel = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(wheel) > 0.01f && InViewport(pos)) ZoomAt(Mathf.Clamp(wheel, -1f, 1f), pos);
                // 오른쪽 버튼 드래그 위아래 = 가까이 · 멀리 (휠이 없을 때). 누르기 시작한 자리가 커진다
                if (mouse.rightButton.wasPressedThisFrame && InViewport(pos)) { zooming = true; zoomAnchor = pos; }
                if (mouse.rightButton.wasReleasedThisFrame) zooming = false;
                if (zooming && mouse.rightButton.isPressed) ZoomAt(mouse.delta.ReadValue().y * 0.05f, zoomAnchor);
            }
            var touch = Touchscreen.current;
            if (touch != null) ReadTouch(touch);
            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.rKey.wasPressedThisFrame) ResetView();
                // ↑ ↓ 를 누르고 있는 동안 가까이 · 멀리
                float key = (kb.upArrowKey.isPressed ? 1f : 0f) - (kb.downArrowKey.isPressed ? 1f : 0f);
                if (key != 0f) Zoom(key * 6f * Time.unscaledDeltaTime);
            }
        }

        // 터치 화면: 한 손가락 드래그 = 돌리기, 두 손가락 = 벌리기/오므리기(가운데가 커진다), 두 번 톡톡 = 처음 각도.
        // 두 손가락을 쓰다가 하나를 떼도 남은 손가락으로 갑자기 돌아가지 않게, 돌리기는 "새로 댄 한 손가락"으로만 시작한다
        void ReadTouch(Touchscreen screen)
        {
            int n = 0;
            Vector2 p0 = default, p1 = default, d0 = default;
            bool began0 = false;
            foreach (var t in screen.touches)
            {
                if (!t.press.isPressed) continue;
                if (n == 0) { p0 = t.position.ReadValue(); d0 = t.delta.ReadValue(); began0 = t.press.wasPressedThisFrame; }
                else if (n == 1) p1 = t.position.ReadValue();
                n++;
            }
            if (n == 0) { touchDragging = false; pinching = false; return; }
            if (n == 1)
            {
                pinching = false;
                if (began0)
                {
                    touchDragging = InViewport(p0);
                    if (touchDragging)
                    {
                        if (Time.unscaledTime - lastTapTime < 0.3f) ResetView();
                        lastTapTime = Time.unscaledTime;
                    }
                }
                else if (touchDragging && d0.sqrMagnitude > 0f) Rotate(d0.x, d0.y);
                return;
            }
            touchDragging = false;
            Vector2 mid = (p0 + p1) * 0.5f;
            float gap = (p0 - p1).magnitude;
            if (!pinching) { pinching = InViewport(mid); lastPinch = gap; return; }
            if (lastPinch > 1f && gap > 1f) PinchAt(gap / lastPinch, mid);
            lastPinch = gap;
        }

        void LateUpdate()
        {
            if (target == null) FindTarget();
            if (inputEnabled) ReadInput();

            float dt = Time.unscaledDeltaTime;
            Vector3 want = FocusPoint();
            focus = hasFocus ? Vector3.Lerp(focus, want, 1f - Mathf.Exp(-followSpeed * dt)) : want;
            hasFocus = true;

            float k = 1f - Mathf.Exp(-smoothSpeed * dt);
            curYaw = Mathf.Lerp(curYaw, yaw, k);
            curPitch = Mathf.Lerp(curPitch, pitch, k);
            curDistance = Mathf.Lerp(curDistance, distance, k);
            curPan = Vector3.Lerp(curPan, pan, k);

            Quaternion rot = Quaternion.Euler(curPitch, curYaw + 180f, 0f);
            transform.SetPositionAndRotation(focus + curPan - rot * Vector3.forward * curDistance, rot);
        }
    }
}
