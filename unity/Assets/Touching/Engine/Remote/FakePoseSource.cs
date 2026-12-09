// 시험용 가짜 상대: 춤 비슷한 자세를 만들어 PoseCodec 280바이트로 바꾼 뒤 RemoteAvatar.TryPush로 넣는다.
// 네트워크(LiveKit)와 같은 경로(바이트 → 풀기 → 캐릭터)를 폰·상대 노트북 없이 시험한다.
//
// - dropRate:  패킷을 잃어버리는 비율 (손실 허용 전송 흉내)
// - lateRate:  예전 패킷이 늦게 도착하는 비율 → RemoteAvatar가 버려야 정상 (droppedLate 증가)
// - heldRate:  관절 하나를 "못 잡음"으로 표시하는 비율 → 빨갛게 보여야 정상
//
// LiveKit으로 실제로 보내 보려면 (#33): OnPacket에 연결하면 프레임마다 280바이트를 받는다.
//   source.OnPacket += (data, length) => room.LocalParticipant.PublishData(...);
// OnPacket은 잃어버림·늦게 도착 흉내를 거치지 않은 깨끗한 패킷이다 (진짜 네트워크가 그 일을 하므로).
// target은 비워 둬도 된다 (그러면 화면에 그리지 않고 OnPacket만 낸다).
// 좌표 규칙은 Joints17과 같다: 미터, y 위, 오른손 좌표계, 사람은 카메라(+z 쪽)를 바라본다.
using Touching.Core;
using UnityEngine;

namespace Touching.Remote
{
    public class FakePoseSource : MonoBehaviour
    {
        [Tooltip("같은 컴퓨터에서 바로 움직일 캐릭터. 비워 두면 OnPacket만 낸다")]
        public RemoteAvatar target;
        [Range(10, 60)] public int fps = 30;
        [Tooltip("몸 전체가 도는 속도 (도/초). 0이면 정면 고정")]
        public float turnSpeed = 20f;
        [Range(0f, 0.5f)] public float dropRate = 0.05f;
        [Range(0f, 0.5f)] public float lateRate = 0.03f;
        [Range(0f, 0.5f)] public float heldRate = 0.05f;
        [Tooltip("손 값도 만든다: 왼손은 손바닥을 뒤집고, 오른손은 주먹을 쥐었다 편다 (결정 0021)")]
        public bool hands = true;
        [Tooltip("손 동작 한 번에 걸리는 시간(초)")]
        public float handPeriod = 4f;
        [Tooltip("동작 시각을 이만큼 앞당겨 시작 (가짜 2개가 서로 어긋나게 — 시나리오 리허설의 가짜 수강생)")]
        public float timeOffset = 0f;

        [Header("상태 (보기용)")]
        [SerializeField] int sent;

        /// <summary>
        /// 프레임마다 만든 PoseCodec 패킷 (data, length = 280). 잃어버림·늦게 도착 흉내 전의 깨끗한 패킷이다.
        /// data는 매번 같은 배열을 다시 쓴다 → 이 호출 안에서 바로 보내거나 복사한다 (나중에 쓰려고 들고 있지 않는다).
        /// </summary>
        public event System.Action<byte[], int> OnPacket;

        readonly PoseFrame frame = new PoseFrame();
        readonly byte[] buf = new byte[PoseCodec.Size];
        readonly byte[] oldBuf = new byte[PoseCodec.Size];
        bool hasOld;
        ushort seq;
        float acc, t;

        void Start() { t = timeOffset; }

        void Update()
        {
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
            var handler = OnPacket;
            if (handler != null) handler(buf, buf.Length);
            if (target == null) { sent++; return; }

            // 아래는 같은 컴퓨터의 캐릭터에 넣을 때만: 네트워크처럼 가끔 잃어버리고 늦게 도착하게 한다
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

            // 손: 손가락은 아래팔이 뻗은 쪽. 왼손은 손바닥을 앞 ↔ 뒤로 뒤집고, 오른손은 주먹을 쥐었다 편다
            f.HandMask = 0;
            if (hands)
            {
                float u = 0.5f - 0.5f * Mathf.Cos(time * 2f * Mathf.PI / Mathf.Max(0.5f, handPeriod));   // 0 → 1 → 0
                FakeHand(f, PoseFrame.LeftHand, Joints17.LElbow, u * Mathf.PI, 0f);
                FakeHand(f, PoseFrame.RightHand, Joints17.RElbow, 0f, u);
            }

            // 전체를 골반 기준으로 돌리고 카메라 앞 3m에 둔다
            float yaw = time * turnSpeed * Mathf.Deg2Rad;
            float c = Mathf.Cos(yaw), s = Mathf.Sin(yaw);
            var p = f.Xyz;
            for (int i = 0; i < 4 && hands; i++)   // 손의 방향 벡터 4개도 같이 돌린다 (위치가 아니라 방향이라 옮기지는 않는다)
            {
                int o = (i / 2) * PoseFrame.HandFloats + (i % 2) * 3;
                float x = f.Hands[o], z = f.Hands[o + 2];
                f.Hands[o] = c * x + s * z;
                f.Hands[o + 2] = -s * x + c * z;
            }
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

        // turn = 손바닥을 손가락 방향 둘레로 돌린 각도 (0 = 손바닥이 앞, 사람 기준 +z)
        static void FakeHand(PoseFrame f, int side, int elbow, float turn, float fist)
        {
            var p = f.Xyz;
            var dir = new Vector3(p[(elbow + 1) * 3] - p[elbow * 3], p[(elbow + 1) * 3 + 1] - p[elbow * 3 + 1], p[(elbow + 1) * 3 + 2] - p[elbow * 3 + 2]).normalized;
            Vector3 front = Vector3.forward - dir * Vector3.Dot(Vector3.forward, dir);
            front = front.sqrMagnitude > 1e-6f ? front.normalized : Vector3.right;
            Vector3 n = Quaternion.AngleAxis(turn * Mathf.Rad2Deg, dir) * front;
            int o = side * PoseFrame.HandFloats;
            f.Hands[o] = dir.x; f.Hands[o + 1] = dir.y; f.Hands[o + 2] = dir.z;
            f.Hands[o + 3] = n.x; f.Hands[o + 4] = n.y; f.Hands[o + 5] = n.z;
            f.Hands[o + 6] = fist;
            f.SetHand(side, true, false);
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
