// 3D 무대(LessonStage) 시험 화면: 3D 칸 하나를 화면에 그리고, 위에 단추를 둔다.
// C의 레슨 화면이 생기기 전에 B가 무대를 확인하는 용도이고, C가 무대를 어떻게 쓰는지 보여 주는 예시이기도 하다.
// 메뉴 Touching > 엔진 > 3D 무대 시험 (Play 시작) 이 붙인다. 진짜 화면은 App(C)의 UI가 대신한다 (단추 모양은 디자인 대상이 아니다).
using Touching.Core;
using Touching.Remote;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Touching.View
{
    public class LessonStagePreview : MonoBehaviour
    {
        public LessonStage stage;
        [Tooltip("상대가 없을 때 상대 캐릭터를 가짜 동작으로 움직인다 (화면 확인용)")]
        public bool fakePeer = true;

        const float Bar = 44f;   // 위 단추 줄 높이(픽셀)
        static readonly Color Back = new Color32(0x06, 0x08, 0x0E, 0xFF);
        static readonly Color Line = new Color(1f, 1f, 1f, 0.12f);
        int lastW, lastH;
        GUIStyle button, label;

        void Start()
        {
            if (stage == null) stage = FindFirstObjectByType<LessonStage>();
            if (stage == null) { enabled = false; return; }
            if (fakePeer && stage.peerAvatar != null)
            {
                var fake = new GameObject("가짜 상대 (LessonStagePreview)").AddComponent<FakePoseSource>();
                fake.transform.SetParent(transform, false);
                fake.dropRate = 0f; fake.lateRate = 0f; fake.heldRate = 0f;
                fake.target = stage.peerAvatar;
            }
        }

        Vector2 pressAt;
        bool pressed;

        // 가리키기 (#46): 3D 칸을 누른 자리에서 거의 안 움직이고 떼면 그 관절을 가리킨다 (움직였으면 돌려 보기). 빈 곳을 누르면 지운다
        void ReadClick()
        {
            var mouse = Mouse.current;
            if (mouse == null) return;
            Vector2 pos = mouse.position.ReadValue();
            if (mouse.leftButton.wasPressedThisFrame) { pressAt = pos; pressed = pos.y < Screen.height - Bar; }
            if (!mouse.leftButton.wasReleasedThisFrame || !pressed) return;
            pressed = false;
            if ((pos - pressAt).sqrMagnitude > 25f) return;
            if (stage.PickJoint(pos, out bool onPeer, out int joint)) stage.Point(onPeer, joint);
            else stage.ClearPoint();
        }

        void Update()
        {
            if (stage != null) ReadClick();
            if (stage == null || (Screen.width == lastW && Screen.height == lastH)) return;
            lastW = Screen.width; lastH = Screen.height;
            stage.Resize(Screen.width, Mathf.Max(16, Screen.height - (int)Bar));
            stage.SetViewport(new Rect(0f, 0f, 1f, 1f - Bar / Mathf.Max(Screen.height, 1)));   // 왼쪽 아래가 (0,0)
        }

        void OnGUI()
        {
            if (stage == null) return;
            if (button == null)
            {
                button = new GUIStyle(GUI.skin.button) { fontSize = 13 };
                label = new GUIStyle(GUI.skin.label) { fontSize = 13, alignment = TextAnchor.MiddleRight };
            }
            float w = Screen.width, h = Screen.height;
            Fill(new Rect(0, 0, w, h), Back);
            if (stage.Texture != null) GUI.DrawTexture(new Rect(0, Bar, w, h - Bar), stage.Texture, ScaleMode.StretchToFill, false);
            Fill(new Rect(0, Bar - 1f, w, 1f), Line);

            float x = 10f;
            if (Button(ref x, 124, "진짜 3D (폰 3대)", stage.Current == LessonStage.Source.Mocap)) stage.UseMocap();
            if (Button(ref x, 70, "영상 춤", stage.Current == LessonStage.Source.Dance)) stage.UseDance();
            x += 12f;
            if (Button(ref x, 56, "겹쳐", stage.view == LessonStage.View.Overlay)) stage.SetView(LessonStage.View.Overlay);
            if (Button(ref x, 64, "나란히", stage.view == LessonStage.View.SideBySide)) stage.SetView(LessonStage.View.SideBySide);
            if (Button(ref x, 92, "내 동작만", stage.view == LessonStage.View.MineOnly)) stage.SetView(LessonStage.View.MineOnly);
            x += 12f;
            if (Button(ref x, 96, stage.teacher ? "역할: 강사" : "역할: 수강생", false)) stage.SetRole(!stage.teacher);
            if (Button(ref x, 80, "처음 각도", false)) stage.Orbit.ResetView();
            if (stage.characters.Length > 1 && Button(ref x, 120, "캐릭터: " + stage.CharacterName, false)) stage.NextCharacter();
            x += 12f;
            // 멈춤 · 되감기 · 느리게 (#166). C의 조작 막대가 부를 함수 그대로
            if (Button(ref x, 50, "◀ 2초", false)) stage.Rewind(2f);
            if (Button(ref x, 56, stage.IsPaused ? "▶ 재생" : "❚❚ 멈춤", stage.IsPaused)) { if (stage.IsPaused) stage.Play(1f); else stage.Pause(); }
            if (Button(ref x, 50, "2초 ▶", false)) stage.Forward(2f);
            if (Button(ref x, 60, "느리게", !stage.IsLive && !stage.IsPaused && stage.PlaySpeed < 0.99f)) stage.Play(0.5f);
            if (Button(ref x, 60, "실시간", stage.IsLive)) stage.GoLive();
            if (!stage.IsLive)
            {
                float back = GUI.HorizontalSlider(new Rect(x, 16, 150, 16), stage.Behind, stage.HistorySeconds, 0f);
                if (Mathf.Abs(back - stage.Behind) > 0.05f) stage.SeekBehind(back);
                x += 158f;
                GUI.Label(new Rect(x, 6, 110, Bar - 12), string.Format("{0:0.0}초 전 / {1:0}초", stage.Behind, stage.HistorySeconds), label);
                x += 116f;
            }
            string point = stage.IsPointing ? (stage.PointOnPeer ? "상대 " : "나 ") + Joints17.Names[stage.PointJoint] + " 가리키는 중 · " : "";
            GUI.Label(new Rect(x, 6, w - x - 12, Bar - 12), point + stage.status, label);
        }

        bool Button(ref float x, float width, string text, bool on)
        {
            var old = GUI.color;
            if (on) GUI.color = new Color(0.79f, 0.89f, 0.54f);
            bool hit = GUI.Button(new Rect(x, 7, width, Bar - 14), text, button);
            GUI.color = old;
            x += width + 6f;
            return hit;
        }

        static void Fill(Rect r, Color c)
        {
            var old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = old;
        }
    }
}
