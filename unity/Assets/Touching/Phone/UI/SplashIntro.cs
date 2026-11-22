using UnityEngine;
using UnityEngine.UIElements;

namespace Touching.Phone.UI
{
    /// <summary>
    /// 01 스플래시 등장 움직임 (Figma에는 정지 화면 · 11/21 범관 요청 "날아오게").
    /// (Stretch 2.07 기준) 0~1.55초 로고가 위에서 날아와 살짝 튕기며 앉고 → 후광이 번지고 → "weiv" 글자 → "시작하기" 버튼.
    /// 그 뒤에는 로고가 아주 살짝 떠다니고 후광이 숨 쉬듯 밝아졌다 어두워진다.
    /// USS의 translate(가운데 맞춤)를 건드리지 않게 위치는 margin으로만 움직인다
    /// </summary>
    public class SplashIntro
    {
        /// <summary>등장 전체를 이만큼 느리게 (1 = 1.45초, 2.07 = 3초 · 11/21 범관 "3초")</summary>
        const float Stretch = 2.07f;

        readonly VisualElement _symbol, _halo, _wordmark, _action;
        readonly float _start;

        public SplashIntro(VisualElement tree)
        {
            _symbol = tree.Q(className: "splash__symbol");
            _halo = tree.Q(className: "splash__halo");
            _wordmark = tree.Q(className: "splash__wordmark");
            _action = tree.Q(className: "splash__action");
            _start = Time.unscaledTime;
            Apply(0f);                                   // 첫 화면부터 시작 모습 (번쩍임 없게)
            tree.schedule.Execute(() => Apply(Time.unscaledTime - _start)).Every(16);
        }

        void Apply(float real)
        {
            float t = real / Stretch;                    // 등장 시간표 (아래 숫자는 Stretch = 1 기준)
            // 로고: 위 260pt에서, 0.55배 · -12° · 투명 → 제자리 (튕김 있는 감속)
            float s = Mathf.Clamp01(t / 0.75f);
            float back = EaseOutBack(s);
            float fade = Mathf.Clamp01(t / 0.35f);
            float idle = t > 0.9f ? Mathf.Sin((real - 0.9f * Stretch) * Mathf.PI * 2f / 3.2f) * 3f : 0f;   // 실제 3.2초에 한 번 ±3pt
            Set(_symbol, (1f - back) * -260f + idle, Mathf.LerpUnclamped(0.55f, 1f, back), Mathf.LerpUnclamped(-12f, 0f, back), fade);

            // 후광: 로고가 앉을 즈음 0.6배 → 1배로 번지고, 그 뒤 천천히 숨쉬기
            float h = Mathf.Clamp01((t - 0.45f) / 0.6f);
            float bloom = EaseOutCubic(h);
            float breathe = t > 1.1f ? 0.88f + 0.12f * Mathf.Cos((real - 1.1f * Stretch) * Mathf.PI * 2f / 4f) : 1f;   // 실제 4초에 한 번
            Set(_halo, 0f, Mathf.Lerp(0.6f, 1f, bloom), 0f, bloom * breathe);

            // "weiv" 글자: 아래 24pt에서 올라오며
            float w = EaseOutCubic(Mathf.Clamp01((t - 0.75f) / 0.5f));
            Set(_wordmark, (1f - w) * 24f, 1f, 0f, w);

            // 버튼: 아래 40pt에서 올라오며 (누르기는 처음부터 됨)
            float b = EaseOutCubic(Mathf.Clamp01((t - 1.0f) / 0.45f));
            if (_action != null)
            {
                _action.style.translate = new Translate(0, (1f - b) * 40f);
                _action.style.opacity = b;
            }
        }

        static void Set(VisualElement e, float dy, float scale, float rotate, float opacity)
        {
            if (e == null) return;
            e.style.marginTop = dy;
            e.style.scale = new Scale(new Vector3(scale, scale, 1f));
            e.style.rotate = new Rotate(Angle.Degrees(rotate));
            e.style.opacity = opacity;
        }

        static float EaseOutCubic(float x) { float u = 1f - x; return 1f - u * u * u; }

        static float EaseOutBack(float x)
        {
            const float c1 = 1.70158f, c3 = c1 + 1f;
            float u = x - 1f;
            return 1f + c3 * u * u * u + c1 * u * u;
        }
    }
}
