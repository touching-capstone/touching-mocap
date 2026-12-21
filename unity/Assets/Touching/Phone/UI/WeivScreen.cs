using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using static Touching.Phone.UI.UiKit;

namespace Touching.Phone.UI
{
    /// <summary>
    /// 시나리오 버전 화면(Figma weiv-app 903:1534 "모바일")의 공통 바탕. 화면 하나 = 이 클래스를 이어받은 것 하나.
    ///
    /// Figma 좌표(393×808, 상태 표시줄 아래부터)를 그대로 쓰되, 화면 크기가 달라도 맞게 <b>붙는 쪽</b>을 정한다:
    ///   가로 L(왼쪽) · C(가운데) · R(오른쪽) / 세로 T(위) · M(가운데) · B(아래).
    ///   위·왼쪽·오른쪽은 아이폰 안전 영역(다이내믹 아일랜드)만큼 비켜 두고, 아래는 Figma처럼 화면 끝 기준(홈 막대 자리 포함).
    /// 폰을 가로로 돌려도(촬영 화면) 같은 규칙으로 다시 놓는다 (Arrange).
    /// 색은 Figma 그대로 밝은 색 한 벌 (이 시안에는 다크 모드가 없다)
    /// </summary>
    public abstract class WeivScreen
    {
        public const float DesignW = 393f, DesignH = 808f;
        static StyleSheet _theme, _images;

        /// <summary>화면 전체 (PhoneScreens가 붙인다)</summary>
        public VisualElement Root { get; }
        /// <summary>뒤의 AR 카메라 화면이 비치게 바탕을 비우는 화면 (QR 스캔 · 후면 카메라)</summary>
        public virtual bool SeeThrough => false;
        /// <summary>카메라·관절 계산을 쓰는 화면</summary>
        public virtual bool UsesCamera => false;
        /// <summary>폰을 돌리면 화면도 돌아가는가. false면 세로로 고정 (카메라를 안 쓰는 화면)</summary>
        public virtual bool Rotates => false;

        protected float W = DesignW, H = DesignH;
        /// <summary>안전 영역 (위 · 아래 · 왼쪽 · 오른쪽, 화면 단위)</summary>
        protected float SafeT, SafeB, SafeL, SafeR;

        struct Spot { public VisualElement E; public float X, Y, W, H; public char Ax, Ay; }
        readonly List<Spot> _spots = new List<Spot>();

        protected WeivScreen()
        {
            if (_theme == null) _theme = Resources.Load<StyleSheet>("WeivUI/Theme");
            if (_images == null) _images = Resources.Load<StyleSheet>("WeivUI/Scenario");
            Root = new VisualElement { pickingMode = PickingMode.Position };
            if (_theme != null) Root.styleSheets.Add(_theme);
            if (_images != null) Root.styleSheets.Add(_images);
            Root.AddToClassList("weiv-sc");
            Root.style.position = Position.Absolute;
            Root.style.left = 0; Root.style.top = 0; Root.style.right = 0; Root.style.bottom = 0;
            Root.style.overflow = Overflow.Hidden;
            Root.RegisterCallback<GeometryChangedEvent>(_ => Relayout());
        }

        /// <summary>화면에 붙은 뒤 한 번 (PhoneScreens)</summary>
        public virtual void Enter() { }
        /// <summary>다른 화면으로 갈 때 (켜 둔 것 끄기)</summary>
        public virtual void Leave() { }
        /// <summary>매 프레임 (PhoneScreens.Update)</summary>
        public virtual void Tick() { }

        /// <summary>크기·안전 영역이 바뀌면 모든 것을 다시 놓는다</summary>
        public void Relayout()
        {
            var r = Root.layout;
            if (float.IsNaN(r.width) || r.width < 1) return;
            W = r.width; H = r.height;
            var ins = PhoneScreens.SafeInsets;     // 화면 단위 (위, 아래, 왼쪽, 오른쪽)
            SafeT = ins.x; SafeB = ins.y; SafeL = ins.z; SafeR = ins.w;
            foreach (var s in _spots) Place(s);
            Arrange();
        }

        /// <summary>붙는 쪽 규칙으로 못 놓는 것 (스크롤 목록 등)은 여기서 직접</summary>
        protected virtual void Arrange() { }

        /// <summary>Figma 안의 (x, y) 자리 → 지금 화면의 왼쪽 위</summary>
        protected Vector2 At(float x, float y, float w, float h, char ax, char ay)
        {
            float top = Mathf.Max(SafeT, 0f);
            float left = ax == 'L' ? SafeL + x
                : ax == 'R' ? W - SafeR - (DesignW - x - w) - w
                : (W - w) / 2f + (x + w / 2f - DesignW / 2f) + (SafeL - SafeR) / 2f;
            float tp = ay == 'T' ? top + y
                : ay == 'B' ? H - (DesignH - y)
                : top + (H - top) / 2f + (y + h / 2f - DesignH / 2f) - h / 2f;
            return new Vector2(left, tp);
        }

        void Place(Spot s)
        {
            var p = At(s.X, s.Y, s.W, s.H, s.Ax, s.Ay);
            s.E.style.left = p.x; s.E.style.top = p.y;
        }

        /// <summary>e를 Figma (x, y, w, h)에 놓고, 화면이 바뀌면 같은 규칙으로 다시 놓는다</summary>
        protected T Put<T>(T e, float x, float y, float w, float h, char ax = 'L', char ay = 'T') where T : VisualElement
        {
            e.style.position = Position.Absolute;
            e.style.width = w; e.style.height = h;
            var s = new Spot { E = e, X = x, Y = y, W = w, H = h, Ax = ax, Ay = ay };
            _spots.Add(s);
            if (e.parent == null) Root.Add(e);
            Place(s);
            return e;
        }

        /// <summary>이미 놓은 것을 새 자리로 (예: 상태에 따라 버튼이 움직일 때)</summary>
        protected void Move(VisualElement e, float x, float y, float w, float h, char ax, char ay)
        {
            for (int i = 0; i < _spots.Count; i++)
                if (_spots[i].E == e)
                {
                    var s = new Spot { E = e, X = x, Y = y, W = w, H = h, Ax = ax, Ay = ay };
                    _spots[i] = s;
                    e.style.width = w; e.style.height = h;
                    Place(s);
                    return;
                }
        }

        // ───────────── 만들기 도우미 (Figma 색·크기 그대로) ─────────────

        public static readonly Color Ink = C(0x1E1F22);          // 검은 버튼
        public static readonly Color Text1 = C(0x202124);        // 큰 글자
        public static readonly Color Text2 = C(0x575A56);        // 설명 글자
        public static readonly Color Paper = C(0xF7F8F1);        // 바탕
        public static readonly Color LineC = C(0xCBD5E2, 0.86f); // 흰 동그라미 버튼 테두리
        public static readonly Color Live = C(0x208062);         // 연결됨 점
        public static readonly Color Wrong = C(0xE5484D);        // 다른 곳 (빨강)

        /// <summary>빈 상자 (누르기 없음)</summary>
        protected static VisualElement Box(Color? bg = null, float radius = 0, float border = 0, Color? borderColor = null)
        {
            var e = new VisualElement { pickingMode = PickingMode.Ignore };
            if (bg.HasValue) e.style.backgroundColor = bg.Value;
            if (radius > 0) Radius(e, radius);
            if (border > 0) UiKit.Border(e, border, borderColor ?? Color.white);
            return e;
        }

        /// <summary>그림 (Images/sc_{name}.png)</summary>
        protected static VisualElement Pic(string name)
        {
            var e = new VisualElement { pickingMode = PickingMode.Ignore };
            e.AddToClassList("img");
            e.AddToClassList("i-sc-" + name.Replace('_', '-'));
            return e;
        }

        /// <summary>상자 안 (x, y)에 그림</summary>
        protected static VisualElement PicIn(VisualElement parent, string name, float x, float y, float w, float h)
        {
            var e = Pic(name);
            UiKit.Pos(e, x, y, w, h);
            parent.Add(e);
            return e;
        }

        /// <summary>누르는 것. a가 null이면 누르기 없음</summary>
        protected static VisualElement Button(Color bg, float radius, Action a, float border = 0, Color? borderColor = null)
        {
            var e = Box(bg, radius, border, borderColor);
            e.pickingMode = PickingMode.Position;
            if (a != null) UiKit.Click(e, a);
            return e;
        }

        /// <summary>흰 동그라미 아이콘 버튼 (뒤로 · 복습 열기 등)</summary>
        protected static VisualElement RoundIcon(float size, string icon, float iconSize, Action a, float alpha = 0.95f, bool line = true)
        {
            var b = Button(new Color(1, 1, 1, alpha), size / 2f, a, line ? 1 : 0, LineC);
            float o = (size - iconSize) / 2f - (line ? 1 : 0);
            PicIn(b, icon, o, o, iconSize, iconSize);
            return b;
        }

        /// <summary>WEIV 로고 (상징 + 글자). w = 로고 전체 너비 (Figma 212 / 85 / 52)</summary>
        protected static VisualElement Logo(float w)
        {
            float k = w / 212f;
            var e = new VisualElement { pickingMode = PickingMode.Ignore };
            PicIn(e, "logo_symbol", 0, 0, 212.48f * k, 100.65f * k);
            PicIn(e, "logo_word", 20.88f * k, 121.58f * k, 155.82f * k, 26.37f * k);
            return e;
        }

        /// <summary>왼쪽 위 작은 로고 (Figma "브랜드" 67×57 안 52×36)</summary>
        /// <param name="onCamera">카메라 화면 위(QR 스캔·후면 카메라): 검은 로고가 어두운 화면에 묻혀서(12/9 폰 확인) 흰 판을 깐다</param>
        protected VisualElement Brand(bool onCamera = false)
        {
            var box = new VisualElement { pickingMode = PickingMode.Ignore };
            if (onCamera)
            {
                box.style.backgroundColor = new Color(1, 1, 1, 0.88f);
                UiKit.Radius(box, 18);
            }
            var l = Logo(52f);
            UiKit.Pos(l, 7.5f, 10.5f, 52, 36);
            box.Add(l);
            return Put(box, 306, 18, 67, 57, 'R', 'T');      // 12/10 Figma: 로고는 오른쪽 위 (뒤로는 왼쪽 위)
        }

        /// <summary>왼쪽 위 뒤로 단추 (12/10 Figma: 모든 화면 왼쪽 위 20,24). size · 그림 크기 · 바탕 투명도 · 테두리 색은 화면마다 Figma 값</summary>
        protected VisualElement Back(Action a, float size = 44, float icon = 19, float alpha = 0.8f, Color? line = null, float x = 20, float y = 24)
        {
            var b = Button(new Color(1, 1, 1, alpha), size / 2f, a, line.HasValue ? 1 : 0, line ?? Color.clear);
            float o = (size - icon) / 2f - (line.HasValue ? 1 : 0);
            PicIn(b, "arrow_left", o, o, icon, icon);
            return Put(b, x, y, size, size, 'L', 'T');
        }

        /// <summary>글자 (Noto Sans KR). weight = r · m · b</summary>
        protected static Label Text(string s, float size, Color c, string weight = "m", TextAnchor align = TextAnchor.UpperLeft)
        {
            var l = UiKit.Lbl(s, weight, size, c, 0);
            l.style.unityTextAlign = align;
            l.style.whiteSpace = WhiteSpace.Normal;
            l.style.marginLeft = 0; l.style.marginRight = 0; l.style.marginTop = 0; l.style.marginBottom = 0;
            l.style.paddingLeft = 0; l.style.paddingRight = 0; l.style.paddingTop = 0; l.style.paddingBottom = 0;
            return l;
        }

        /// <summary>화면 전체 바탕 그림 (Figma 공통 흐린 배경)</summary>
        protected VisualElement Background(Color? tint = null)
        {
            var bg = Pic("bg");
            bg.style.position = Position.Absolute;
            bg.style.left = 0; bg.style.top = 0; bg.style.right = 0; bg.style.bottom = 0;
            Root.Add(bg);
            if (tint.HasValue)
            {
                var t = Box(tint.Value);
                t.style.position = Position.Absolute;
                t.style.left = 0; t.style.top = 0; t.style.right = 0; t.style.bottom = 0;
                Root.Add(t);
            }
            return bg;
        }

        /// <summary>아래쪽 알림 띠 (Figma "웹캠 연결 알림" 자리 336×72). 빈 글자면 숨김</summary>
        protected Label Toast()
        {
            var box = Box(new Color(0.12f, 0.12f, 0.13f, 0.82f), 22);
            box.style.justifyContent = Justify.Center;
            box.style.paddingLeft = 18; box.style.paddingRight = 18;
            var l = Text("", 14, Color.white, "m", TextAnchor.MiddleCenter);
            box.Add(l);
            Put(box, 29, 586, 336, 72, 'C', 'B');
            box.style.display = DisplayStyle.None;
            l.userData = box;
            return l;
        }

        protected static void SetToast(Label t, string s)
        {
            var box = (VisualElement)t.userData;
            bool on = !string.IsNullOrEmpty(s);
            box.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            if (on && t.text != s) t.text = s;
        }
    }
}
