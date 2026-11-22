// 캐릭터를 잡고 돌려 보기 (#69 3D 보기 1차)
//
// 카메라에 붙인다. 캐릭터의 골반을 따라가면서:
//   - 왼쪽 버튼 드래그: 좌우·위아래로 돌려 보기
//   - 휠 / 트랙패드 두 손가락 위아래 / 오른쪽 버튼 드래그 / ↑ ↓ 키: 가까이 · 멀리
//   - 더블 클릭 또는 R: 처음 각도로
// App(C)이 쓸 때: Rotate(dx, dy) · Zoom(d) · ResetView() 를 직접 불러도 되고, inputEnabled를 끄면 마우스를 읽지 않는다.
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
        bool hasFocus, dragging, zooming;
        float lastClickTime = -1f;

        void OnEnable()
        {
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

        /// <summary>가까이(+) · 멀리(-). 1 = 휠 한 칸</summary>
        public void Zoom(float steps)
        {
            distance = Mathf.Clamp(distance * Mathf.Pow(1f - zoomStep, steps), minDistance, maxDistance);
        }

        /// <summary>카메라 거리를 몇 배로 바꾼다 ("처음 각도"의 거리도 같이). 화면에 담을 것이 넓어질 때 (나란히 보기)</summary>
        public void ScaleDistance(float factor)
        {
            if (factor <= 0f) return;
            distance = Mathf.Clamp(distance * factor, minDistance, maxDistance);
            distance0 = Mathf.Clamp(distance0 * factor, minDistance, maxDistance);
        }

        /// <summary>처음 각도·거리로 돌아간다</summary>
        public void ResetView()
        {
            // 여러 바퀴 돌린 뒤에도 가까운 쪽으로 돌아가게
            yaw = curYaw + Mathf.DeltaAngle(curYaw, yaw0);
            pitch = pitch0;
            distance = distance0;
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
                if (Mathf.Abs(wheel) > 0.01f && InViewport(pos)) Zoom(Mathf.Clamp(wheel, -1f, 1f));
                // 오른쪽 버튼 드래그 위아래 = 가까이 · 멀리 (휠이 없을 때)
                if (mouse.rightButton.wasPressedThisFrame && InViewport(pos)) zooming = true;
                if (mouse.rightButton.wasReleasedThisFrame) zooming = false;
                if (zooming && mouse.rightButton.isPressed) Zoom(mouse.delta.ReadValue().y * 0.05f);
            }
            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.rKey.wasPressedThisFrame) ResetView();
                // ↑ ↓ 를 누르고 있는 동안 가까이 · 멀리
                float key = (kb.upArrowKey.isPressed ? 1f : 0f) - (kb.downArrowKey.isPressed ? 1f : 0f);
                if (key != 0f) Zoom(key * 6f * Time.unscaledDeltaTime);
            }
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

            Quaternion rot = Quaternion.Euler(curPitch, curYaw + 180f, 0f);
            transform.SetPositionAndRotation(focus - rot * Vector3.forward * curDistance, rot);
        }
    }
}
