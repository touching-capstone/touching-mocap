// 카메라 칸에 폰이 보낸 2D 관절(몸 17점)을 막대 인형으로 그리는 UI Toolkit 요소 (#142).
// 영상은 아직 보내지 않으므로(결정 0009 시험 중) 그 자리에 "폰이 보는 사람"을 관절로 보여 준다.
// 디자인의 막대 인형(흰 선 + 흰 점)과 같은 모양.

using Touching.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Touching.App.UI
{
    public class SkeletonView : VisualElement
    {
        // COCO-WholeBody 앞 17점 (몸): 0 코 1,2 눈 3,4 귀 5,6 어깨 7,8 팔꿈치 9,10 손목 11,12 골반 13,14 무릎 15,16 발목
        static readonly int[] Bones =
        {
            5, 6,  5, 7,  7, 9,  6, 8,  8, 10,     // 어깨·팔
            5, 11, 6, 12, 11, 12,                  // 몸통
            11, 13, 13, 15, 12, 14, 14, 16,        // 다리
            0, 5,  0, 6,                           // 머리 → 어깨 (목 대신)
        };
        const int Body = 17;

        public float MinScore = 0.3f;
        public Color LineColor = new Color(0.16f, 0.21f, 0.24f, 0.9f);   // 밝은 바탕 (12/10 디자인)

        readonly float[] _kp = new float[Body * 3];
        int _w, _h;
        bool _has;

        public SkeletonView()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        /// <summary>새 프레임을 넣는다 (몸 17점만 복사). 그 다음 화면을 다시 그린다</summary>
        public void Set(Frame2D f)
        {
            if (f == null || f.Width <= 0 || f.Height <= 0) { ClearPose(); return; }
            System.Array.Copy(f.Kp, _kp, _kp.Length);
            _w = f.Width; _h = f.Height; _has = true;
            MarkDirtyRepaint();
        }

        public void ClearPose()
        {
            if (!_has) return;
            _has = false;
            MarkDirtyRepaint();
        }

        public bool HasPose => _has;

        void Draw(MeshGenerationContext ctx)
        {
            if (!_has) return;
            var r = contentRect;
            if (r.width < 4 || r.height < 4) return;

            // 폰 이미지(가로 w × 세로 h)를 칸 안에 비율 유지로 맞춘다
            float s = Mathf.Min(r.width / _w, r.height / _h) * 0.92f;
            float ox = r.x + (r.width - _w * s) * 0.5f, oy = r.y + (r.height - _h * s) * 0.5f;
            Vector2 P(int j) => new Vector2(ox + _kp[j * 3] * s, oy + _kp[j * 3 + 1] * s);
            bool Ok(int j) => _kp[j * 3 + 2] >= MinScore;

            var p = ctx.painter2D;
            p.strokeColor = LineColor;
            p.lineWidth = 2.2f;
            p.lineCap = LineCap.Round;
            p.lineJoin = LineJoin.Round;
            p.BeginPath();
            for (int i = 0; i < Bones.Length; i += 2)
            {
                int a = Bones[i], b = Bones[i + 1];
                if (!Ok(a) || !Ok(b)) continue;
                p.MoveTo(P(a));
                p.LineTo(P(b));
            }
            p.Stroke();

            p.fillColor = LineColor;
            for (int j = 0; j < Body; j++)
            {
                if (!Ok(j) || (j >= 1 && j <= 4)) continue;   // 눈·귀는 점을 안 찍는다 (디자인처럼 머리 하나)
                p.BeginPath();
                p.Arc(P(j), j == 0 ? 5f : 1.8f, Angle.Degrees(0f), Angle.Degrees(360f));
                p.Fill();
            }
        }
    }
}
