// 막대 사람 그림 (Figma 카메라 칸의 자리 표시). 폰의 관절이 오기 전에 "여기에 사람이 보인다"는 뜻으로 보여 준다.
// 그림 파일 없이 선으로 직접 그린다. 진짜 관절이 오면 EntryScreens가 숨기고 SkeletonView가 대신 그린다.
using UnityEngine;
using UnityEngine.UIElements;

namespace Touching.App.UI
{
    public class StickIcon : VisualElement
    {
        // 0~1 칸 안의 점들 (x 오른쪽, y 아래). 팔을 벌리고 다리를 조금 벌린 자세
        static readonly Vector2 Head = new Vector2(0.50f, 0.09f), Neck = new Vector2(0.50f, 0.20f), Hip = new Vector2(0.52f, 0.50f);
        static readonly Vector2[] ArmL = { new Vector2(0.50f, 0.22f), new Vector2(0.25f, 0.25f), new Vector2(0.04f, 0.28f) };
        static readonly Vector2[] ArmR = { new Vector2(0.50f, 0.22f), new Vector2(0.75f, 0.24f), new Vector2(0.96f, 0.28f) };
        static readonly Vector2[] LegL = { new Vector2(0.52f, 0.50f), new Vector2(0.36f, 0.72f), new Vector2(0.24f, 0.96f) };
        static readonly Vector2[] LegR = { new Vector2(0.52f, 0.50f), new Vector2(0.62f, 0.72f), new Vector2(0.72f, 0.96f) };

        public Color color = new Color(0.96f, 0.96f, 0.97f, 1f);

        public StickIcon()
        {
            AddToClassList("stick-icon");
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        void Draw(MeshGenerationContext ctx)
        {
            var r = contentRect;
            if (r.width < 4f || r.height < 4f) return;
            var p = ctx.painter2D;
            p.strokeColor = color;
            p.fillColor = color;
            p.lineWidth = 2f;
            p.lineCap = LineCap.Round;
            p.lineJoin = LineJoin.Round;
            Vector2 At(Vector2 v) => new Vector2(r.x + v.x * r.width, r.y + v.y * r.height);
            void Line(params Vector2[] pts)
            {
                p.BeginPath();
                p.MoveTo(At(pts[0]));
                for (int i = 1; i < pts.Length; i++) p.LineTo(At(pts[i]));
                p.Stroke();
            }
            void Dot(Vector2 v, float radius)
            {
                p.BeginPath();
                p.Arc(At(v), radius, 0f, 360f);
                p.Fill();
            }
            Line(Neck, Hip);
            Line(ArmL); Line(ArmR); Line(LegL); Line(LegR);
            Dot(Head, 5f);
            foreach (var arm in new[] { ArmL, ArmR, LegL, LegR })
                for (int i = 1; i < arm.Length; i++) Dot(arm[i], 2f);
        }
    }
}
