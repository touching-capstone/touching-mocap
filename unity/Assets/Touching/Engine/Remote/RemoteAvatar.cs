// 상대(원격) 캐릭터: PoseFrame을 넣으면 움직인다. (B → C, #66)
//
// 사용법 (C)
//   1) RemoteAvatar.prefab을 씬에 놓는다 (안에 시험용 캐릭터 Test_Ybot이 들어 있음)
//   2) LiveKit 데이터를 받으면
//        avatar.TryPush(bytes, length);   // PoseCodec 222바이트 그대로 (터칭 패킷이 아니면 false, 무시됨)
//      또는 이미 풀어 둔 PoseFrame이면
//        avatar.Push(frame);
//   3) 끝. 순서가 뒤집힌 프레임은 버리고, 한 화면 프레임에 여러 개가 오면 마지막 것만 쓴다.
//
// - 다른 스레드에서 불러도 된다 (최신 값만 보관하고 Update에서 적용)
// - character(Humanoid 리타게터)가 없으면 막대 인형으로 그린다
// - 캐릭터 교체: Test_Ybot 자리에 다른 Humanoid 캐릭터 + BodycheckRetargeter를 넣고 character에 연결
using Touching.Core;
using Touching.Retarget;
using UnityEngine;

namespace Touching.Remote
{
    public class RemoteAvatar : MonoBehaviour
    {
        [Header("캐릭터")]
        [Tooltip("Humanoid 캐릭터의 리타게터. 비우면 막대 인형만 그린다")]
        public BodycheckRetargeter character;
        [Tooltip("캐릭터가 있어도 막대 인형을 같이 그린다 (비교·디버그용)")]
        public bool alwaysShowStick = false;
        [Tooltip("거울처럼 좌우를 뒤집는다 (내 오른손 = 화면 오른쪽)")]
        public bool mirror = false;

        [Header("연결")]
        [Tooltip("이 시간(초) 동안 프레임이 안 오면 '끊김'으로 본다. 다시 오면 순서 번호를 새로 시작한다")]
        public float timeoutSec = 1f;

        [Header("막대 인형")]
        public Color stickColor = new Color(0.25f, 0.8f, 1f, 1f);
        [Tooltip("못 잡아서 이전 값을 유지 중인 관절")]
        public Color heldColor = new Color(1f, 0.3f, 0.3f, 1f);
        public float jointSize = 0.06f;
        public float boneWidth = 0.035f;

        [Header("상태 (보기용)")]
        [SerializeField] bool connected;
        [SerializeField] int received;
        [Tooltip("순서가 뒤집혀 버린 프레임 수")]
        [SerializeField] int droppedLate;
        [Tooltip("못 잡아 이전 값을 유지 중인 관절 수 (17개 중)")]
        [SerializeField] int heldJoints;

        /// <summary>마지막 프레임이 timeoutSec 안에 왔는가</summary>
        public bool IsConnected => connected;
        /// <summary>받은(적용 대기 포함) 프레임 수</summary>
        public int Received => received;
        /// <summary>마지막으로 적용한 자세 (읽기 전용으로 쓸 것)</summary>
        public PoseFrame Current => current;

        const int N = Joints17.Count;

        // 받는 쪽(다른 스레드 가능) → Update 사이에 최신 1개만 보관
        readonly object gate = new object();
        readonly PoseFrame pending = new PoseFrame();
        readonly PoseFrame decodeBuf = new PoseFrame();
        bool hasPending, hasSeq;
        ushort lastSeq;
        float lastRecvTime = -999f;   // Update에서만 읽고 쓴다
        volatile bool gotSinceUpdate;

        readonly PoseFrame current = new PoseFrame();
        readonly float[] joints51 = new float[N * 3];
        readonly bool[] held = new bool[N];
        bool hasCurrent;

        // 막대 인형
        Transform stickRoot;
        Transform[] jointObjs, boneObjs;
        Renderer[] jointRs, boneRs;
        MaterialPropertyBlock mpb;
        Vector3 root0;
        bool hasRoot0;

        /// <summary>LiveKit 데이터 패킷을 그대로 넣는다. PoseCodec 형식이 아니면 false (무시).</summary>
        public bool TryPush(byte[] data, int length)
        {
            lock (gate)
            {
                if (!PoseCodec.TryDecode(data, length, decodeBuf)) return false;
                PushLocked(decodeBuf);
                return true;
            }
        }

        /// <summary>자세 한 프레임을 넣는다. 늦게 온(순서가 뒤집힌) 프레임은 버린다.</summary>
        public void Push(PoseFrame f)
        {
            if (f == null) return;
            lock (gate) PushLocked(f);
        }

        void PushLocked(PoseFrame f)
        {
            // 끊겼다 다시 오면(상대 앱 재시작 등) 순서 번호를 새로 받는다
            if (hasSeq && connected && !PoseCodec.IsNewer(f.Seq, lastSeq))
            {
                droppedLate++;
                return;
            }
            hasSeq = true;
            lastSeq = f.Seq;
            pending.CopyFrom(f);
            hasPending = true;
            gotSinceUpdate = true;
            received++;
        }

        void Update()
        {
            if (gotSinceUpdate) { gotSinceUpdate = false; lastRecvTime = Time.unscaledTime; }
            bool was = connected;
            connected = Time.unscaledTime - lastRecvTime <= timeoutSec;
            // 끊겼다 다시 오면 좌표 원점이 다를 수 있다(상대 앱 재시작 · 입력 바꿈) → 놓인 자리에서 다시 시작
            if (connected && !was && character != null) character.Recenter();

            bool apply;
            lock (gate)
            {
                apply = hasPending;
                if (apply) { current.CopyFrom(pending); hasPending = false; }
            }
            if (apply)
            {
                hasCurrent = true;
                System.Array.Copy(current.Xyz, joints51, joints51.Length);
                heldJoints = 0;
                for (int j = 0; j < N; j++) { held[j] = current.IsHeld(j); if (held[j]) heldJoints++; }
                if (character != null)
                {
                    character.mirror = mirror;
                    character.PushLive(joints51, held);
                }
            }
            UpdateStick();
        }

        // ───────────────────────── 막대 인형 ─────────────────────────
        // 데이터 좌표(오른손, 카메라 앞쪽이 -z) → Unity: z 부호를 뒤집는다 (BodycheckRetargeter와 같은 규칙)
        // 첫 프레임의 골반 위치를 이 오브젝트 위치에 맞추고, 발목이 바닥(y=0) 근처에 오게 한다.

        void UpdateStick()
        {
            bool show = hasCurrent && (character == null || !character.isActiveAndEnabled || alwaysShowStick);
            if (!show) { if (stickRoot != null) stickRoot.gameObject.SetActive(false); return; }
            if (stickRoot == null) BuildStick();
            stickRoot.gameObject.SetActive(true);

            var p = current.Xyz;
            if (!hasRoot0) { root0 = Data(p, Joints17.Root); hasRoot0 = true; }
            float floorY = Mathf.Min(Data(p, Joints17.LAnkle).y, Data(p, Joints17.RAnkle).y) - 0.08f;
            Vector3 shift = new Vector3(-root0.x, -floorY, -root0.z);

            for (int j = 0; j < N; j++)
            {
                jointObjs[j].localPosition = Data(p, j) + shift;
                Paint(jointRs[j], held[Src(j)] ? heldColor : stickColor);
            }
            for (int j = 1; j < N; j++)
            {
                var a = jointObjs[Joints17.Parent[j]].localPosition;
                var b = jointObjs[j].localPosition;
                var d = b - a;
                var t = boneObjs[j];
                float len = d.magnitude;
                t.gameObject.SetActive(len > 1e-4f);
                if (len <= 1e-4f) continue;
                t.localPosition = (a + b) * 0.5f;
                t.localRotation = Quaternion.FromToRotation(Vector3.up, d / len);
                t.localScale = new Vector3(boneWidth, len * 0.5f, boneWidth);   // 실린더 기본 높이 2
                Paint(boneRs[j], held[Src(j)] ? heldColor : stickColor);
            }
        }

        int Src(int j) => mirror ? Joints17.MirrorOf[j] : j;

        Vector3 Data(float[] p, int j)
        {
            int s = Src(j) * 3;
            var v = new Vector3(p[s], p[s + 1], -p[s + 2]);
            if (mirror) v.x = -v.x;
            return v;
        }

        void BuildStick()
        {
            stickRoot = new GameObject("Stick (막대 인형)").transform;
            stickRoot.SetParent(transform, false);
            mpb = new MaterialPropertyBlock();
            jointObjs = new Transform[N]; jointRs = new Renderer[N];
            boneObjs = new Transform[N]; boneRs = new Renderer[N];
            for (int j = 0; j < N; j++)
            {
                var g = Prim(PrimitiveType.Sphere, Joints17.Names[j]);
                g.transform.localScale = Vector3.one * jointSize;
                jointObjs[j] = g.transform; jointRs[j] = g.GetComponent<Renderer>();
                if (j == 0) continue;   // 뼈 = 부모 → j
                var c = Prim(PrimitiveType.Cylinder, "bone_" + Joints17.Names[j]);
                boneObjs[j] = c.transform; boneRs[j] = c.GetComponent<Renderer>();
            }
        }

        GameObject Prim(PrimitiveType type, string name)
        {
            var g = GameObject.CreatePrimitive(type);
            g.name = name;
            Destroy(g.GetComponent<Collider>());
            g.transform.SetParent(stickRoot, false);
            return g;
        }

        void Paint(Renderer r, Color c)
        {
            mpb.SetColor("_BaseColor", c);   // URP Lit
            mpb.SetColor("_Color", c);       // Built-in (혹시 몰라)
            r.SetPropertyBlock(mpb);
        }
    }
}
