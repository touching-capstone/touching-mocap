// 터칭 표준 17관절 — 엔진 출력, 네트워크 전송(LiveKit), 리타게팅이 모두 이 순서를 쓴다.
// 순서·개수를 바꾸면 보내는 쪽과 받는 쪽이 동시에 바뀌어야 하므로 PoseCodec.Version을 올린다.
// 좌표: 미터, y 위, 오른손 좌표계 (mocap.py to_viewer / Apple bodycheck와 같은 규칙)
namespace Touching.Core
{
    public static class Joints17
    {
        public const int Count = 17;

        public const int Root = 0, Spine = 1, CenterShoulder = 2, CenterHead = 3, TopHead = 4;
        public const int LShoulder = 5, LElbow = 6, LWrist = 7;
        public const int RShoulder = 8, RElbow = 9, RWrist = 10;
        public const int LHip = 11, LKnee = 12, LAnkle = 13;
        public const int RHip = 14, RKnee = 15, RAnkle = 16;

        public static readonly string[] Names =
        {
            "root", "spine", "center_shoulder", "center_head", "top_head",
            "left_shoulder", "left_elbow", "left_wrist",
            "right_shoulder", "right_elbow", "right_wrist",
            "left_hip", "left_knee", "left_ankle",
            "right_hip", "right_knee", "right_ankle",
        };

        /// <summary>부모 관절 번호 (부모 번호가 항상 자식보다 작다 → 앞에서부터 처리하면 부모가 먼저)</summary>
        public static readonly int[] Parent = { 0, 0, 1, 2, 3, 2, 5, 6, 2, 8, 9, 0, 11, 12, 0, 14, 15 };

        /// <summary>좌우 대칭 관절 (거울 모드)</summary>
        public static readonly int[] MirrorOf = { 0, 1, 2, 3, 4, 8, 9, 10, 5, 6, 7, 14, 15, 16, 11, 12, 13 };
    }
}
