// 시험용 가짜 상대: 춤 비슷한 자세를 만들어 PoseCodec 222바이트로 바꾼 뒤 RemoteAvatar.TryPush로 넣는다.
// 네트워크(LiveKit)와 같은 경로(바이트 → 풀기 → 캐릭터)를 폰·상대 노트북 없이 시험한다.
//
// - dropRate:  패킷을 잃어버리는 비율 (손실 허용 전송 흉내)
// - lateRate:  예전 패킷이 늦게 도착하는 비율 → RemoteAvatar가 버려야 정상 (droppedLate 증가)
// - heldRate:  관절 하나를 "못 잡음"으로 표시하는 비율 → 빨갛게 보여야 정상
// 좌표 규칙은 Joints17과 같다: 미터, y 위, 오른손 좌표계, 사람은 카메라(+z 쪽)를 바라본다.
using Touching.Core;
using UnityEngine;

namespace Touching.Remote
{
    public class FakePoseSource : MonoBehaviour
    {
        public RemoteAvatar target;
        [Range(10, 60)] public int fps = 30;
        [Tooltip("몸 전체가 도는 속도 (도/초). 0이면 정면 고정")]
        public float turnSpeed = 20f;
        [Range(0f, 0.5f)] public float dropRate = 0.05f;
        [Range(0f, 0.5f)] public float lateRate = 0.03f;
        [Range(0f, 0.5f)] public float heldRate = 0.05f;

        [Header("상태 (보기용)")]
        [SerializeField] int sent;

        readonly PoseFrame frame = new PoseFrame();
        readonly byte[] buf = new byte[PoseCodec.Size];
        readonly byte[] oldBuf = new byte[PoseCodec.Size];
        bool hasOld;
        ushort seq;
        float acc, t;

        void Update()
        {
            if (target == null) return;
            acc += Time.deltaTime;
            float step = 1f / fps;
            if (acc < step) return;
            acc %= step;   // 밀리면 쌓지 않고 최신 1개만
            t += step;

            MakePose(t, frame);
            frame.Seq = seq++;
            frame.Time = t;
            frame.HeldMask = 0;
            if (Random.value < heldRate) frame.SetHeld(Random.Range(5, Joints17.Count), true);

            PoseCodec.Encode(frame, buf);
            if (hasOld && Random.value < lateRate) target.TryPush(oldBuf, oldBuf.Length);   // 늦게 온 옛 패킷
            System.Array.Copy(buf, oldBuf, buf.Length);
            hasOld = true;
            if (Random.value < dropRate) return;   // 잃어버림
            target.TryPush(buf, buf.Length);
            sent++;
        }

        // 제자리에서 무릎 반동 + 양팔 번갈아 올리기 + 천천히 돌기
        void MakePose(float time, PoseFrame f)
        {
            float bounce = 0.04f * Mathf.Sin(time * Mathf.PI * 4f);       // 2Hz 반동
            float armL = 0.3f + 2.2f * (0.5f + 0.5f * Mathf.Sin(time * 2.4f));
            float armR = 0.3f + 2.2f * (0.5f + 0.5f * Mathf.Sin(time * 2.4f + Mathf.PI));
            float kneeFwd = 0.06f + 0.6f * -bounce;
            float rootY = 0.95f + bounce;

            // 사람 기준 좌표: 왼쪽 = +x, 앞(카메라 쪽) = +z
            Set(f, Joints17.Root, 0, rootY, 0);
            Set(f, Joints17.Spine, 0, rootY + 0.2f, 0);
            Set(f, Joints17.CenterShoulder, 0, rootY + 0.47f, 0);
            Set(f, Joints17.CenterHead, 0, rootY + 0.65f, 0.02f);
            Set(f, Joints17.TopHead, 0, rootY + 0.77f, 0.02f);
            Arm(f, Joints17.LShoulder, +1f, rootY, armL);
            Arm(f, Joints17.RShoulder, -1f, rootY, armR);
            Leg(f, Joints17.LHip, +1f, rootY, kneeFwd);
            Leg(f, Joints17.RHip, -1f, rootY, kneeFwd);

            // 전체를 골반 기준으로 돌리고 카메라 앞 3m에 둔다
            float yaw = time * turnSpeed * Mathf.Deg2Rad;
            float c = Mathf.Cos(yaw), s = Mathf.Sin(yaw);
            var p = f.Xyz;
            for (int j = 0; j < Joints17.Count; j++)
            {
                float x = p[j * 3], z = p[j * 3 + 2];
                p[j * 3] = c * x + s * z;
                p[j * 3 + 2] = -s * x + c * z - 3f;
            }
        }

        static void Arm(PoseFrame f, int sh, float side, float rootY, float raise)
        {
            float shY = rootY + 0.45f, sx = side * 0.18f;
            float ex = sx + side * 0.28f * Mathf.Sin(raise), ey = shY - 0.28f * Mathf.Cos(raise);
            float bend = raise + 0.4f;   // 팔꿈치 살짝 굽힘
            float wx = ex + side * 0.26f * Mathf.Sin(bend), wy = ey - 0.26f * Mathf.Cos(bend);
            Set(f, sh, sx, shY, 0);
            Set(f, sh + 1, ex, ey, 0.05f);
            Set(f, sh + 2, wx, wy, 0.1f);
        }

        static void Leg(PoseFrame f, int hip, float side, float rootY, float kneeFwd)
        {
            float hx = side * 0.1f;
            Set(f, hip, hx, rootY, 0);
            Set(f, hip + 1, hx + side * 0.02f, 0.52f, kneeFwd);
            Set(f, hip + 2, hx + side * 0.02f, 0.1f, 0);
        }

        static void Set(PoseFrame f, int j, float x, float y, float z)
        {
            f.Xyz[j * 3] = x; f.Xyz[j * 3 + 1] = y; f.Xyz[j * 3 + 2] = z;
        }
    }
}
