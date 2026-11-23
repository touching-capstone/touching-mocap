// 디자인 배경 (#142): 흐린 색 빛 3개 + 점 무늬.
// Figma 는 흐림 효과(feGaussianBlur stdDeviation 65)로 그렸는데 UI Toolkit 은 흐림을 못 그린다 →
// 같은 모양의 "가운데가 진하고 바깥으로 흐려지는 원" 그림을 코드로 한 번 만들어 쓴다. 값은 Figma 그대로.

using UnityEngine;
using UnityEngine.UIElements;

namespace Touching.App.UI
{
    public static class EntryBackground
    {
        // (왼쪽, 위, 원 지름, 색, 투명도) — Figma 1440×900 기준. 흐림만큼 바깥으로 넓힌 크기로 그린다
        static readonly (float x, float y, float size, Color c, float a)[] Glows =
        {
            // 투명도: Figma 값은 0.40 · 0.34 · 0.26인데 그대로 쓰면 2배쯤 밝게 나온다 (이 프로젝트는 색을 선형으로 섞는다).
            // Figma 그림과 같은 밝기가 되도록 맞춘 값이다 (≈ Figma 값의 2.2제곱). 11/23 UiShot으로 Figma와 픽셀 비교
            (-150, -100, 340, Hex("#BCD77A"), 0.125f),  // 왼쪽 위 초록 (Green glow)
            ( 890,  120, 320, Hex("#3A63FF"), 0.095f),  // 오른쪽 위 파랑 (Blue glow)
            ( -80,  620, 360, Hex("#F46AAC"), 0.055f),  // 왼쪽 아래 분홍 (Pink glow)
        };
        const float BlurPx = 65f;   // stdDeviation

        static Texture2D _glow, _dot;

        /// <summary>glow-layer 안에 빛 3개와 점 무늬를 깐다</summary>
        public static void Build(VisualElement layer)
        {
            layer.Clear();

            var dots = new VisualElement { pickingMode = PickingMode.Ignore };
            dots.style.position = Position.Absolute;
            dots.style.left = 0; dots.style.top = 26; dots.style.right = 0; dots.style.bottom = 27;
            dots.style.backgroundImage = new StyleBackground(DotTile());
            dots.style.backgroundRepeat = new BackgroundRepeat(Repeat.Repeat, Repeat.Repeat);
            dots.style.backgroundSize = new BackgroundSize(13, 13);
            layer.Add(dots);

            foreach (var g in Glows)
            {
                // 흐림 때문에 원 바깥으로 3σ 정도 퍼진다
                float pad = BlurPx * 2.2f;
                var e = new VisualElement { pickingMode = PickingMode.Ignore };
                e.style.position = Position.Absolute;
                e.style.left = g.x - pad; e.style.top = g.y - pad;
                e.style.width = g.size + pad * 2; e.style.height = g.size + pad * 2;
                e.style.backgroundImage = new StyleBackground(GlowTexture());
                e.style.unityBackgroundImageTintColor = new Color(g.c.r, g.c.g, g.c.b, g.a);
                layer.Add(e);
            }
        }

        /// <summary>흰색 원을 흐리게 한 그림 (색은 tint 로 입힌다). 원 반지름 : 흐림 = 디자인 비율</summary>
        static Texture2D GlowTexture()
        {
            if (_glow != null) return _glow;
            const int n = 128;
            _glow = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            // 디자인: 반지름 ~170, 흐림 65, 그림 한 변 = 2r + 2·2.2σ
            float r = 170f, sigma = BlurPx, half = r + BlurPx * 2.2f;
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                float d = Mathf.Sqrt(dx * dx + dy * dy) * half;          // 가운데서 거리 (디자인 px)
                // 원(반지름 r)을 가우스로 흐린 값 ≈ 가장자리에서 0.5, 바깥으로 erf 처럼 줄어듦
                float a = 0.5f * (1f - Erf((d - r) / (sigma * 1.41421356f)));
                px[y * n + x] = new Color32(255, 255, 255, (byte)Mathf.Clamp(a * 255f, 0, 255));
            }
            _glow.SetPixels32(px);
            _glow.Apply();
            return _glow;
        }

        /// <summary>13px 칸 가운데에 반지름 1px 흰 점 (Figma Dot grid, 투명도 약 0.14×0.075 → 아주 옅게)</summary>
        static Texture2D DotTile()
        {
            if (_dot != null) return _dot;
            const int n = 13;
            _dot = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Point, hideFlags = HideFlags.HideAndDontSave };
            var px = new Color32[n * n];
            px[0] = px[1] = px[n] = px[n + 1] = new Color32(150, 150, 150, 1);   // 2×2 점, 칸 왼쪽 위. Figma에서는 바탕보다 아주 조금 밝을 뿐이다 (선형 섞기라 흰색 16/255면 너무 밝았다)
            _dot.SetPixels32(px);
            _dot.Apply();
            return _dot;
        }

        static float Erf(float x)
        {
            // Abramowitz-Stegun 근사 (그림 한 번 만들 때만 씀)
            float s = Mathf.Sign(x); x = Mathf.Abs(x);
            float t = 1f / (1f + 0.3275911f * x);
            float y = 1f - (((((1.061405429f * t - 1.453152027f) * t) + 1.421413741f) * t - 0.284496736f) * t + 0.254829592f) * t * Mathf.Exp(-x * x);
            return s * y;
        }

        static Color Hex(string h) => ColorUtility.TryParseHtmlString(h, out var c) ? c : Color.white;
    }
}
