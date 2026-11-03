// mocap.py 실시간 출력을 받아 BodycheckRetargeter에 넣는 컴포넌트
//
// 사용법
//   1) 맥에서 mocap.py 실행 (웹소켓 8765 포트가 자동으로 열림)
//   2) 캐릭터(BodycheckRetargeter가 붙은 오브젝트)에 이 컴포넌트 추가
//   3) Host: Unity와 mocap.py가 같은 맥이면 127.0.0.1, 다른 컴퓨터면 mocap.py가 출력하는 맥 IP
//   4) Play → 연결되면 클립 재생 대신 실시간으로 움직인다
// 상태(Status)와 받은 프레임 수는 Inspector에서 실시간으로 보인다.
using UnityEngine;

namespace Touching.Retarget
{
    [RequireComponent(typeof(BodycheckRetargeter))]
    public class MocapStreamClient : MonoBehaviour
    {
        [Header("mocap.py 연결")]
        [Tooltip("mocap.py를 실행 중인 맥 주소. Unity와 같은 맥이면 127.0.0.1")]
        public string host = "127.0.0.1";
        [Tooltip("mocap.py의 --ws 값 (기본 8765)")]
        public int port = 8765;
        public bool connectOnStart = true;

        [Header("상태 (보기용)")]
        public string status = "대기";
        public int framesReceived;
        [Tooltip("이번 프레임에 쓰인 카메라 수")]
        public int cameras;
        [Tooltip("mocap.py 처리 지연 (촬영 → 3D), ms")]
        public float latencyMs;
        [Tooltip("못 잡아서 이전 값을 유지 중인 관절 수 (17개 중)")]
        public int heldJoints;

        BodycheckRetargeter rt;
        MocapStream stream;
        float[] prev;
        readonly bool[] held = new bool[MocapJoints.Out];

        void Start()
        {
            rt = GetComponent<BodycheckRetargeter>();
            if (connectOnStart) Connect();
        }

        public void Connect()
        {
            if (stream != null) stream.Dispose();
            prev = null;
            stream = new MocapStream();
            stream.Start("ws://" + host.Trim() + ":" + port);
        }

        void Update()
        {
            if (stream == null) return;
            status = stream.Status;
            framesReceived = stream.Received;
            cameras = stream.Cams;
            latencyMs = stream.LatencyMs;

            float[] xyz;
            double t;
            if (!stream.TryTake(out xyz, out t) || stream.Layout == null) return;
            var o = new float[MocapJoints.Out * 3];
            if (!MocapJoints.To17(stream.Layout, xyz, prev, o, held)) return;   // 아직 몸이 안 잡힘
            prev = o;
            heldJoints = 0;
            for (int j = 0; j < held.Length; j++) if (held[j]) heldJoints++;
            rt.PushLive(o, held);
        }

        void OnDisable()
        {
            if (stream != null) stream.Dispose();
            stream = null;
        }
    }
}
