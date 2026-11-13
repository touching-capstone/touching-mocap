using UnityEngine;

namespace Touching.Phone.Pose
{
    /// <summary>
    /// #31 4단계: RTMW 133점을 카메라 화면 위에 점·뼈대로 그리고, 전신이 들어왔는지 표시한다.
    /// RtmwCoreMLRunner가 같은 오브젝트에 자동으로 붙인다 (씬에서 따로 붙일 필요 없음).
    /// 좌표: 결과는 세로 1440×1920 기준. AR 배경은 화면을 꽉 채우고 넘치는 쪽을 잘라내므로(가운데 맞춤) 같은 방식으로 옮긴다.
    /// </summary>
    public class PoseOverlay : MonoBehaviour
    {
        /// <summary>이 신뢰도 이상이면 "보임" (모델 점수 그대로, 0~1 아님. 사람 있을 때 몸 평균 약 5)</summary>
        public float visibleConf = 4f;
        const float SrcW = 1440f, SrcH = 1920f;

        // COCO-WholeBody 133점: 0~16 몸, 17~22 발, 23~90 얼굴, 91~111 왼손, 112~132 오른손
        static readonly int[] BodyBones =
        {
            15,13, 13,11, 16,14, 14,12, 11,12, 5,11, 6,12, 5,6, 5,7, 7,9, 6,8, 8,10,
            0,1, 0,2, 1,3, 2,4,
            15,17, 15,18, 15,19, 16,20, 16,21, 16,22,   // 발목 → 엄지발가락·새끼발가락·뒤꿈치
        };
        // 손 21점: 0 손목, 엄지 1~4, 검지 5~8, 중지 9~12, 약지 13~16, 새끼 17~20
        static readonly int[] HandBones =
        {
            0,1, 1,2, 2,3, 3,4,  0,5, 5,6, 6,7, 7,8,  0,9, 9,10, 10,11, 11,12,
            0,13, 13,14, 14,15, 15,16,  0,17, 17,18, 18,19, 19,20,
        };
        // 전신 판단에 쓰는 점: 코, 양 어깨, 양 엉덩이, 양 발목
        static readonly int[] FullBodyJoints = { 0, 5, 6, 11, 12, 15, 16 };
        static readonly string[] FullBodyNames = { "코", "왼어깨", "오른어깨", "왼엉덩이", "오른엉덩이", "왼발목", "오른발목" };

        RtmwCoreMLRunner _runner;
        float _scale, _offX, _offY;

        void Awake() => _runner = GetComponent<RtmwCoreMLRunner>();

        void OnGUI()
        {
            if (_runner == null || _runner.Seq == 0 || Event.current.type != EventType.Repaint) return;
            var p = _runner.Points;

            // 화면 꽉 채우기(넘치는 쪽 자르기), 가운데 맞춤
            _scale = Mathf.Max(Screen.width / SrcW, Screen.height / SrcH);
            _offX = (Screen.width - SrcW * _scale) * 0.5f;
            _offY = (Screen.height - SrcH * _scale) * 0.5f;

            float t = Mathf.Max(3f, Screen.width / 250f);   // 선 굵기
            DrawBones(p, BodyBones, 0, Color.cyan, t);
            DrawBones(p, HandBones, 91, Color.yellow, t * 0.6f);
            DrawBones(p, HandBones, 112, new Color(1f, 0.5f, 0f), t * 0.6f);
            for (int i = 0; i < 23; i++) DrawDot(p, i, Color.cyan, t * 2.2f);
            for (int i = 23; i < 91; i++) DrawDot(p, i, Color.white, t * 0.9f);
            for (int i = 91; i < 133; i++) DrawDot(p, i, i < 112 ? Color.yellow : new Color(1f, 0.5f, 0f), t * 1.3f);

            DrawFullBodyBanner(p);
        }

        void DrawFullBodyBanner(float[] p)
        {
            string missing = "";
            for (int k = 0; k < FullBodyJoints.Length; k++)
                if (p[FullBodyJoints[k] * 3 + 2] < visibleConf)
                    missing += (missing.Length > 0 ? ", " : "") + FullBodyNames[k];

            bool full = missing.Length == 0;
            var rect = new Rect(30, 280, Screen.width - 60, 110);
            GUI.color = full ? new Color(0f, 0.6f, 0.2f, 0.85f) : new Color(0.75f, 0.1f, 0.1f, 0.85f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = Color.white;
            var style = new GUIStyle(GUI.skin.label) { fontSize = 38, alignment = TextAnchor.MiddleCenter };
            style.normal.textColor = Color.white;
            GUI.Label(rect, full ? "전신 들어옴" : $"전신 안 됨 · 안 보임: {missing}", style);
        }

        Vector2 ToScreen(float[] p, int i) =>
            new Vector2(p[i * 3] * _scale + _offX, p[i * 3 + 1] * _scale + _offY);

        bool Visible(float[] p, int i) => p[i * 3 + 2] >= visibleConf;

        void DrawDot(float[] p, int i, Color c, float size)
        {
            if (!Visible(p, i)) return;
            var s = ToScreen(p, i);
            GUI.color = c;
            GUI.DrawTexture(new Rect(s.x - size * 0.5f, s.y - size * 0.5f, size, size), Texture2D.whiteTexture);
            GUI.color = Color.white;
        }

        void DrawBones(float[] p, int[] bones, int baseIndex, Color c, float thickness)
        {
            for (int b = 0; b < bones.Length; b += 2)
            {
                int i = baseIndex + bones[b], j = baseIndex + bones[b + 1];
                if (!Visible(p, i) || !Visible(p, j)) continue;
                DrawLine(ToScreen(p, i), ToScreen(p, j), c, thickness);
            }
        }

        // OnGUI에는 선 그리기가 없어서, 얇은 사각형을 두 점 방향으로 돌려 그린다 (셰이더 필요 없음)
        static void DrawLine(Vector2 a, Vector2 b, Color c, float thickness)
        {
            Vector2 d = b - a;
            float len = d.magnitude;
            if (len < 0.5f) return;
            float angle = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg;
            var saved = GUI.matrix;
            GUIUtility.RotateAroundPivot(angle, a);
            GUI.color = c;
            GUI.DrawTexture(new Rect(a.x, a.y - thickness * 0.5f, len, thickness), Texture2D.whiteTexture);
            GUI.matrix = saved;
            GUI.color = Color.white;
        }
    }
}
