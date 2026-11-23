// QR 글자 → 화면에 넣을 그림 (#172). QR 칸 계산은 Core/Capture/QrCode.cs.
// C의 연결 화면이 쓴다: element.style.backgroundImage = QrTexture.Make(LaptopQr.Text(주소, 확인 번호))
// 흰 바탕에 검은 칸 + 둘레 흰 여백 4칸(이게 없으면 어두운 화면에서 폰이 못 읽는다). 점 필터라 크게 늘려도 흐려지지 않는다.
using Touching.Core;
using UnityEngine;

namespace Touching.View
{
    public static class QrTexture
    {
        /// <summary>QR 그림을 새로 만든다. 다 쓰면 Object.Destroy 한다. 글자가 너무 길면 null</summary>
        public static Texture2D Make(string text, int quietZone = 4)
        {
            bool[,] m = QrCode.Encode(text);
            if (m == null) return null;
            int n = m.GetLength(0), size = n + quietZone * 2;
            var px = new Color32[size * size];
            var white = new Color32(255, 255, 255, 255);
            var black = new Color32(0, 0, 0, 255);
            for (int i = 0; i < px.Length; i++) px[i] = white;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                    if (m[y, x]) px[(size - 1 - (y + quietZone)) * size + x + quietZone] = black;   // 텍스처는 아래에서 위로
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                name = "QR",
                hideFlags = HideFlags.HideAndDontSave,
            };
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }
    }
}
