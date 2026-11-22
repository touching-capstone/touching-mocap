using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace Touching.Phone.UI
{
    /// <summary>
    /// 코드로 쌓는 화면(05 홈 · 06 카메라·마이크 준비 …)이 같이 쓰는 그리기 도우미.
    /// 좌표·크기는 Figma pt 그대로, 색은 아래 색 이름표(다크/라이트 두 벌). <c>using static Touching.Phone.UI.UiKit;</c>로 쓴다.
    /// </summary>
    public static class UiKit
    {
        /// <summary>라이트 모드 (PhoneScreens가 아이폰 설정을 읽어 넣음). 색 이름표가 이 값을 보고 두 벌 중 하나를 고른다</summary>
        public static bool IsLight;

        public static bool HasHangul(string s)
        {
            foreach (char c in s) if (c >= 0xAC00 && c <= 0xD7A3 || c >= 0x3131 && c <= 0x318E) return true;
            return false;
        }


        // ── 색 이름표 ──
        // 늘 같은 색: Ink(검정, 초록 칸 위 글자 등) · Green · Pink · Leaf(초록 카드 위 진한 글자) · White(a) · Black(a)
        // 모드 따라 바뀌는 색 (다크 → 라이트, Figma "· Light" 프레임 값):
        //   Ink2 = 바탕 위 글자(#F4F4F1 → #0A0A0A). 다크에서 밝은 칸(위 메뉴 선택·일정 막대·월요일 원)도 Ink2라 라이트에선 검정 칸이 됨
        //   Dim = 흐린 글자(흰 55% → 검정 52%), Faint = 더 흐린 글자(흰 30% → 검정 28%)
        //   OnInk2 = Ink2 칸 위 글자·원(검정 → 흰색), Card = 흰 카드(#F4F4F1 → #FFFFFF)
        //   ChipBg / ChipLine = 작은 칩·요일 원(흰 5%·10% → 흰 75%·검정 6%), Line = 구분선(흰 12% → 검정 7%), Track = 막대 바탕(흰 10% → 검정 8%)
        //   Bg = 화면 바탕(#050505 → #F1EDEF)
        public static readonly Color Ink = C(0x0A0A0A), Green = C(0xBCD77A), Pink = C(0xF46AAC);
        public static readonly Color Leaf = C(0x0B1200);                // 초록 카드 위 진한 글자
        public static Color Ink2 => IsLight ? C(0x0A0A0A) : C(0xF4F4F1);
        public static Color Dim => IsLight ? C(0x0A0A0A, 0.52f) : C(0xF4F4F1, 0.55f);
        public static Color Faint => IsLight ? C(0x0A0A0A, 0.28f) : C(0xF4F4F1, 0.3f);
        public static Color OnInk2 => IsLight ? Color.white : C(0x0A0A0A);
        public static Color Card => IsLight ? Color.white : C(0xF4F4F1);
        public static Color ChipBg => IsLight ? White(0.75f) : White(0.05f);
        public static Color ChipLine => IsLight ? C(0x0A0A0A, 0.06f) : White(0.1f);
        public static Color Line => IsLight ? C(0x0A0A0A, 0.07f) : White(0.12f);
        public static Color Track => IsLight ? C(0x0A0A0A, 0.08f) : White(0.1f);
        public static Color Bg => IsLight ? C(0xF1EDEF) : C(0x050505);
        /// <summary>06·07 유리 칸 (흰 6% → 흰 62%) · 테두리 (흰 12% → 검정 8%)</summary>
        public static Color GlassBg => IsLight ? White(0.62f) : White(0.06f);
        public static Color GlassLine => IsLight ? new Color(0, 0, 0, 0.08f) : White(0.12f);
        /// <summary>바탕 위 글자를 a만큼 흐리게 (다크 #F4F4F1, 라이트 #0A0A0A)</summary>
        public static Color Ink2Alpha(float a) => IsLight ? C(0x0A0A0A, a) : C(0xF4F4F1, a);
        /// <summary>늘 밝은 글자 (어두운 카드 위: 라이트 모드 "연속 연습" 칸 등)</summary>
        public static Color Paper(float a = 1f) => C(0xF4F4F1, a);
        /// <summary>모드 따라 그림 이름 고르기: 라이트면 lightName</summary>
        public static string Pick(string dark, string lightName) => IsLight ? lightName : dark;
        public static Color LeafA(float a) => C(0x0B1200, a);
        public static Color White(float a) => new Color(1, 1, 1, a);
        public static Color Black(float a) => new Color(0.04f, 0.04f, 0.04f, a);
        public static Color C(uint rgb, float a = 1f) => new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, a);

        public static void Pos(VisualElement e, float x, float y, float w = -1, float h = -1)
        {
            e.style.position = Position.Absolute;
            e.style.left = x; e.style.top = y;
            if (w >= 0) e.style.width = w;
            if (h >= 0) e.style.height = h;
        }

        public static VisualElement Box(VisualElement p, float x, float y, float w, float h, string cls = null)
        {
            var e = new VisualElement { pickingMode = PickingMode.Ignore };
            Pos(e, x, y, w, h);
            if (cls != null) e.AddToClassList(cls);
            p.Add(e);
            return e;
        }

        public static VisualElement Img(VisualElement p, float x, float y, float w, float h, string image)
        {
            var e = Box(p, x, y, w, h, "img");
            e.AddToClassList("i-" + image.Replace('_', '-'));
            return e;
        }

        public static VisualElement Circle(VisualElement p, float x, float y, float d, Color fill)
        {
            var e = Box(p, x, y, d, d);
            Radius(e, d / 2);
            e.style.backgroundColor = fill;
            return e;
        }

        public static void Radius(VisualElement e, float r)
        {
            e.style.borderTopLeftRadius = r; e.style.borderTopRightRadius = r;
            e.style.borderBottomLeftRadius = r; e.style.borderBottomRightRadius = r;
        }

        public static void Border(VisualElement e, float w, Color c)
        {
            e.style.borderTopWidth = w; e.style.borderBottomWidth = w; e.style.borderLeftWidth = w; e.style.borderRightWidth = w;
            e.style.borderTopColor = c; e.style.borderBottomColor = c; e.style.borderLeftColor = c; e.style.borderRightColor = c;
        }

        public static VisualElement Row(VisualElement p, float x, float y, float gap)
        {
            var r = Box(p, x, y, -1, -1);
            r.style.flexDirection = FlexDirection.Row;
            if (gap > 0) r.userData = gap;
            return r;
        }

        /// <summary>둥근 칩 (글자 양옆 12, 칩 사이 6)</summary>
        public static void Chip(VisualElement row, string text, string weight, float size, Color fg, Color bg, Color? border, float h)
        {
            var c = new VisualElement { pickingMode = PickingMode.Ignore };
            c.style.height = h;
            c.style.paddingLeft = 12; c.style.paddingRight = 12;
            c.style.justifyContent = Justify.Center;
            if (row.childCount > 0 && row.userData is float gap) c.style.marginLeft = gap;
            Radius(c, h / 2);
            c.style.backgroundColor = bg;
            if (border.HasValue) Border(c, 1, border.Value);
            c.Add(Lbl(text, weight, size, fg, -size / 100f));
            row.Add(c);
        }

        /// <summary>글자. Figma가 한글에 Outfit을 써도 Outfit에는 한글이 없어 Noto로 (SemiBold → Bold)</summary>
        public static Label Lbl(string text, string weight, float size, Color color, float ls, bool outfit = false)
        {
            var l = new Label(text) { pickingMode = PickingMode.Ignore };
            bool useOutfit = outfit && !HasHangul(text);
            l.AddToClassList(useOutfit ? "f-outfit-" + weight : "f-noto-" + (weight == "sb" ? "b" : weight));
            l.style.fontSize = size;
            l.style.color = color;
            if (ls != 0) l.style.letterSpacing = ls;
            return l;
        }

        public static Label T(VisualElement p, float x, float y, string text, string weight, float size, Color color, float ls = 0, bool outfit = false)
        {
            var l = Lbl(text, weight, size, color, ls, outfit);
            Pos(l, x, y);
            p.Add(l);
            return l;
        }

        /// <summary>상자 가운데 글자</summary>
        public static Label CT(VisualElement p, float x, float y, float w, float h, string text, string weight, float size, Color color, float ls = 0, bool outfit = false)
        {
            var l = T(p, x, y, text, weight, size, color, ls, outfit);
            l.style.width = w; l.style.height = h;
            l.style.unityTextAlign = TextAnchor.MiddleCenter;
            return l;
        }

        public static DotMatrix Dots(VisualElement p, float x, float y, float h, string text, Color on, float dim)
        {
            var d = new DotMatrix(text, on, dim);
            Pos(d, x, y, DotMatrix.WidthFor(text, h), h);
            p.Add(d);
            return d;
        }

        /// <summary>화면 조각: 왼쪽 위 기준으로 줄이고 늘리는 빈 상자 (Put으로 위치·배율)</summary>
        public static VisualElement Section(VisualElement parent, float w, float h)
        {
            var s = new VisualElement { pickingMode = PickingMode.Ignore };
            s.style.position = Position.Absolute;
            s.style.width = w; s.style.height = h;
            s.style.transformOrigin = new TransformOrigin(new Length(0), new Length(0), 0);
            parent?.Add(s);
            return s;
        }

        /// <summary>조각을 parent의 (x, y)에 scale배로 (parent가 다르면 옮겨 붙임)</summary>
        public static void Put(VisualElement s, float x, float y, float scale, VisualElement parent = null)
        {
            if (parent != null && s.parent != parent) parent.Add(s);
            s.style.left = x; s.style.top = y;
            s.style.scale = new Scale(new Vector3(scale, scale, 1));
        }

        /// <summary>Painter2D로 직접 그리는 작은 그림 (아이콘·눈금 등)</summary>
        public static VisualElement Vec(VisualElement p, float x, float y, float w, float h, Action<Painter2D, Rect> draw)
        {
            var e = new VisualElement { pickingMode = PickingMode.Ignore };
            Pos(e, x, y, w, h);
            e.generateVisualContent += m => draw(m.painter2D, e.contentRect);
            p.Add(e);
            return e;
        }

        /// <summary>
        /// 누르면 a. Unity Clickable은 손가락을 대는 순간 그 터치를 붙잡아 스크롤 안의 카드 위에서 스크롤이 안 됐다 (11/21 폰 확인).
        /// 그래서 <see cref="Tap"/>을 쓴다: 붙잡지 않고, 손을 뗄 때 거의 안 움직였으면 누른 것
        /// </summary>
        public static void Click(VisualElement e, Action a) { if (e != null) e.AddManipulator(new Tap(a)); }
    }

    /// <summary>
    /// 스크롤을 막지 않는 누르기. 손가락을 댄 뒤 12px 넘게 움직이거나 밖으로 나가면 취소 (스크롤로 봄).
    /// 누르는 동안 .pressed 클래스 (Theme.uss에서 살짝 어둡게)
    /// </summary>
    public class Tap : Manipulator
    {
        const float MoveLimit = 12f;
        readonly Action _action;
        int _pointer = -1;
        Vector2 _start;

        public Tap(Action action) { _action = action; }

        protected override void RegisterCallbacksOnTarget()
        {
            target.RegisterCallback<PointerDownEvent>(Down);
            target.RegisterCallback<PointerMoveEvent>(Move);
            target.RegisterCallback<PointerUpEvent>(Up);
            target.RegisterCallback<PointerLeaveEvent>(Cancel);
            target.RegisterCallback<PointerCancelEvent>(Cancel);
            target.RegisterCallback<PointerCaptureOutEvent>(Cancel);
        }

        protected override void UnregisterCallbacksFromTarget()
        {
            target.UnregisterCallback<PointerDownEvent>(Down);
            target.UnregisterCallback<PointerMoveEvent>(Move);
            target.UnregisterCallback<PointerUpEvent>(Up);
            target.UnregisterCallback<PointerLeaveEvent>(Cancel);
            target.UnregisterCallback<PointerCancelEvent>(Cancel);
            target.UnregisterCallback<PointerCaptureOutEvent>(Cancel);
        }

        void Down(PointerDownEvent e)
        {
            if (e.button != 0) return;
            _pointer = e.pointerId;
            _start = e.position;
            target.AddToClassList("pressed");
        }

        void Move(PointerMoveEvent e)
        {
            if (e.pointerId != _pointer) return;
            if (((Vector2)e.position - _start).sqrMagnitude > MoveLimit * MoveLimit) Reset();
        }

        void Up(PointerUpEvent e)
        {
            if (e.pointerId != _pointer) return;
            bool still = ((Vector2)e.position - _start).sqrMagnitude <= MoveLimit * MoveLimit;
            Reset();
            if (still) _action?.Invoke();
        }

        void Cancel(EventBase e) => Reset();

        void Reset()
        {
            _pointer = -1;
            target.RemoveFromClassList("pressed");
        }
    }
}
