using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Touching.Phone.UI
{
    /// <summary>
    /// 점으로 찍은 숫자 (Figma "Dot matrix" · 05 홈의 LEVEL 07, 19:00, 34.5h 등).
    /// 글자 하나 = 가로 5 × 세로 7 점 (':' '.'는 가로 1), 글자 사이 빈 줄 1.
    /// 켜진 점은 진한 색, 꺼진 점은 같은 색을 옅게(Figma 0.1~0.16) 깔아 전광판처럼 보이게 한다.
    /// 점 간격 = 높이 / 7, 점 반지름 = 간격 × 0.36 (Figma 값). 너비는 <see cref="WidthFor"/>로 맞춘다.
    /// 그림 파일 없이 숫자만 바꾸면 되도록 코드로 그린다 (나중에 실제 값이 들어올 자리).
    /// </summary>
    public class DotMatrix : VisualElement
    {
        // Figma 점 무늬에서 그대로 옮긴 모양 (0은 빗금 있는 0)
        static readonly Dictionary<char, string[]> Glyphs = new Dictionary<char, string[]>
        {
            ['0'] = new[] { ".###.", "#...#", "#..##", "#.#.#", "##..#", "#...#", ".###." },
            ['1'] = new[] { "..#..", ".##..", "..#..", "..#..", "..#..", "..#..", ".###." },
            ['2'] = new[] { ".###.", "#...#", "....#", "...#.", "..#..", ".#...", "#####" },
            ['3'] = new[] { "####.", "....#", "....#", ".###.", "....#", "....#", "####." },
            ['4'] = new[] { "...#.", "..##.", ".#.#.", "#..#.", "#####", "...#.", "...#." },
            ['5'] = new[] { "#####", "#....", "####.", "....#", "....#", "#...#", ".###." },
            ['6'] = new[] { "..##.", ".#...", "#....", "####.", "#...#", "#...#", ".###." },
            ['7'] = new[] { "#####", "....#", "...#.", "..#..", ".#...", ".#...", ".#..." },
            ['8'] = new[] { ".###.", "#...#", "#...#", ".###.", "#...#", "#...#", ".###." },
            ['9'] = new[] { ".###.", "#...#", "#...#", ".####", "....#", "...#.", ".##.." },
            ['%'] = new[] { "##..#", "##.#.", "...#.", "..#..", ".#...", ".#.##", "#..##" },
            ['h'] = new[] { "#....", "#....", "#.##.", "##..#", "#...#", "#...#", "#...#" },
            ['P'] = new[] { "####.", "#...#", "#...#", "####.", "#....", "#....", "#...." },
            [':'] = new[] { ".", "#", "#", ".", "#", "#", "." },
            ['.'] = new[] { ".", ".", ".", ".", ".", ".", "#" },
            [' '] = new[] { "...", "...", "...", "...", "...", "...", "..." },
        };

        string _text;
        Color _on, _off;

        /// <param name="on">켜진 점 색</param>
        /// <param name="dimAlpha">꺼진 점 불투명도 (Figma 0.1~0.16)</param>
        public DotMatrix(string text, Color on, float dimAlpha)
        {
            _text = text ?? "";
            _on = on;
            _off = new Color(on.r, on.g, on.b, on.a * dimAlpha);
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        public string Text
        {
            get => _text;
            set { _text = value ?? ""; MarkDirtyRepaint(); }
        }

        /// <summary>글자 수만큼의 칸 수 (글자 사이 빈 줄 포함)</summary>
        public static int Columns(string text)
        {
            int cols = 0, n = 0;
            foreach (char c in text ?? "")
            {
                if (!Glyphs.TryGetValue(c, out var g)) continue;
                cols += g[0].Length; n++;
            }
            return n > 0 ? cols + n - 1 : 0;
        }

        /// <summary>높이 h일 때 너비 (Figma: "07" 높이 36.4 → 57.2)</summary>
        public static float WidthFor(string text, float h) => Columns(text) * h / 7f;

        void Draw(MeshGenerationContext mgc)
        {
            float pitch = contentRect.height / 7f;
            if (pitch <= 0 || string.IsNullOrEmpty(_text)) return;
            float r = pitch * 0.36f;
            var p = mgc.painter2D;
            for (int pass = 0; pass < 2; pass++)          // 0 = 꺼진 점(옅게), 1 = 켜진 점
            {
                p.fillColor = pass == 0 ? _off : _on;
                p.BeginPath();
                int col = 0;
                foreach (char c in _text)
                {
                    if (!Glyphs.TryGetValue(c, out var g)) continue;
                    int w = g[0].Length;
                    if (c != ' ')
                        for (int y = 0; y < 7; y++)
                            for (int x = 0; x < w; x++)
                            {
                                bool lit = g[y][x] == '#';
                                if (lit != (pass == 1)) continue;
                                var center = new Vector2((col + x + 0.5f) * pitch, (y + 0.5f) * pitch);
                                p.MoveTo(center + new Vector2(r, 0));
                                p.Arc(center, r, Angle.Degrees(0), Angle.Degrees(360));
                                p.ClosePath();
                            }
                    col += w + 1;
                }
                p.Fill();
            }
        }
    }
}
