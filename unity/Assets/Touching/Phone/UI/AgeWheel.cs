using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Touching.Phone.UI
{
    /// <summary>
    /// 03 프로필의 나이 고르기 휠 (Figma 191:834 "Age wheel scroll"). 위아래로 끌면 돌고, 놓으면 미끄러지다가 칸에 맞춰 멈춘다.
    /// 좌표는 Figma 세로 휠(361×262) 기준: 한 칸 44px, 가운데 띠 중심 y 131, 숫자 Outfit SemiBold 26.
    /// 가로 화면에서는 USS가 휠 전체를 0.84배로 줄인다 (끄는 거리는 휠 안쪽 좌표로 읽어서 그대로 맞음).
    /// </summary>
    public class AgeWheel : VisualElement
    {
        // Figma 목록은 18~80. 만 14세 미만은 개인정보 수집에 보호자 동의가 필요해서(개인정보보호법) 14세부터 (11/20 범관 결정)
        public const int Min = 14, Max = 80;
        const float Item = 44f, CenterY = 131f, LabelH = 34f;

        /// <summary>가운데 띠에 있는 나이</summary>
        public int Value { get; private set; }
        public event Action<int> Changed;

        readonly List<Label> _labels = new List<Label>();
        float _pos;                 // 가운데에 있는 칸 번호 (소수 = 지나가는 중)
        float _vel;                 // 칸/초
        bool _dragging;
        float _lastY, _lastTime;

        public AgeWheel(int initial)
        {
            style.position = Position.Absolute;
            style.left = 0; style.top = 0; style.right = 0; style.bottom = 0;
            style.overflow = Overflow.Hidden;
            pickingMode = PickingMode.Position;
            for (int v = Min; v <= Max; v++)
            {
                var l = new Label(v.ToString()) { pickingMode = PickingMode.Ignore };
                l.AddToClassList("wheel__item");
                l.AddToClassList("f-outfit-sb");
                l.AddToClassList("c-text");
                _labels.Add(l);
                Add(l);
            }
            Value = Mathf.Clamp(initial, Min, Max);
            _pos = Value - Min;
            Place();

            RegisterCallback<PointerDownEvent>(e =>
            {
                _dragging = true; _vel = 0;
                _lastY = this.WorldToLocal(e.position).y; _lastTime = Time.realtimeSinceStartup;
                this.CapturePointer(e.pointerId);
            });
            RegisterCallback<PointerMoveEvent>(e =>
            {
                if (!_dragging) return;
                float y = this.WorldToLocal(e.position).y, now = Time.realtimeSinceStartup;
                float d = (y - _lastY) / Item;
                _pos = Mathf.Clamp(_pos - d, -0.4f, _labels.Count - 0.6f);
                float dt = Mathf.Max(now - _lastTime, 1e-3f);
                _vel = Mathf.Lerp(_vel, -d / dt, 0.5f);
                _lastY = y; _lastTime = now;
                Place();
            });
            RegisterCallback<PointerUpEvent>(e => { _dragging = false; this.ReleasePointer(e.pointerId); });
            schedule.Execute(Tick).Every(16);
        }

        void Tick()
        {
            if (_dragging) return;
            const float dt = 0.016f;
            if (Mathf.Abs(_vel) > 1.5f)
            {
                _pos = Mathf.Clamp(_pos + _vel * dt, 0, _labels.Count - 1);
                _vel *= 0.92f;                         // 미끄러지다 느려짐
            }
            else
            {
                _vel = 0;
                float target = Mathf.Clamp(Mathf.Round(_pos), 0, _labels.Count - 1);
                if (Mathf.Abs(target - _pos) < 0.002f) _pos = target;
                else _pos = Mathf.Lerp(_pos, target, 0.25f);   // 칸에 맞춰 멈춤
            }
            Place();
            int v = Min + Mathf.Clamp(Mathf.RoundToInt(_pos), 0, _labels.Count - 1);
            if (v != Value) { Value = v; Changed?.Invoke(v); }
        }

        void Place()
        {
            for (int i = 0; i < _labels.Count; i++)
            {
                float d = i - _pos;
                var l = _labels[i];
                bool near = Mathf.Abs(d) < 4f;
                l.style.display = near ? DisplayStyle.Flex : DisplayStyle.None;
                if (!near) continue;
                l.style.top = CenterY - LabelH / 2 + d * Item;
            }
        }
    }
}
