// 개발용 테스트 화면(IMGUI) 공용 모양: 글씨 뒤 반투명 검은 판.
// 배경(밝은 하늘 · 어두운 바닥)이 무엇이든 흰 글씨가 보이게 한다.
// 실제 앱 화면은 W3에 D 와이어프레임대로 새로 만든다 — 이건 테스트 화면 전용.

using UnityEngine;

namespace Touching.App.Dev
{
    public static class DevGui
    {
        static Texture2D _bg;
        static GUIStyle _panel, _tag;

        static Texture2D Bg
        {
            get
            {
                if (_bg == null)   // 처음 한 번만 만든다 (매 프레임 만들면 메모리가 계속 늘어남)
                {
                    _bg = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
                    _bg.SetPixel(0, 0, new Color(0f, 0f, 0f, 0.65f));
                    _bg.Apply();
                }
                return _bg;
            }
        }

        /// <summary>글씨 묶음 뒤 판. GUILayout.BeginVertical(DevGui.Panel) … EndVertical()</summary>
        public static GUIStyle Panel
        {
            get
            {
                if (_panel == null || _panel.normal.background == null)
                {
                    _panel = new GUIStyle { padding = new RectOffset(12, 12, 10, 10) };
                    _panel.normal.background = Bg;
                }
                return _panel;
            }
        }

        /// <summary>영상 위 이름표처럼 한 줄짜리 글씨 (흰 글씨 + 판)</summary>
        public static GUIStyle Tag
        {
            get
            {
                if (_tag == null || _tag.normal.background == null)
                {
                    _tag = new GUIStyle(GUI.skin.label) { padding = new RectOffset(6, 6, 2, 2) };
                    _tag.normal.background = Bg;
                    _tag.normal.textColor = Color.white;
                }
                return _tag;
            }
        }

        /// <summary>판 위에 한 줄 글씨. 글씨 길이에 맞춰 판 너비를 줄인다</summary>
        public static void Label(Vector2 pos, string text)
        {
            var size = Tag.CalcSize(new GUIContent(text));
            GUI.Label(new Rect(pos.x, pos.y, size.x, size.y), text, Tag);
        }
    }
}
