// 글 칸 커서 깜박이기 (12/3). Unity 글 칸(TextField)은 커서가 깜박이지 않아서, 다른 프로그램처럼 깜박이게 한다.
//
// 하는 일: 지금 누른(포커스된) 글 칸에 0.45초마다 "caret-off" 클래스를 붙였다 뗀다 → WeivTheme.uss가 그동안 커서 색을 투명으로.
//          글자를 치거나 칸을 누르는 동안은 켜 둔다 (다른 프로그램처럼 치는 중에는 커서가 계속 보인다).
// 쓰는 곳: EntryScreens가 화면 전체(UIDocument 뿌리)에 한 번 붙인다 → 로그인 · 방 코드 · 이름 · 채팅 등 모든 글 칸에 적용.

using UnityEngine;
using UnityEngine.UIElements;

namespace Touching.App.UI
{
    public static class CaretBlink
    {
        const string OffClass = "caret-off";
        const long PeriodMs = 450;          // Windows 기본(530ms)보다 조금 빠르게 (12/3 민채 요청)
        const float HoldAfterInput = 0.45f; // 치거나 누른 뒤 이만큼은 켜 둔다

        public static void Attach(VisualElement root)
        {
            if (root == null) return;
            TextField current = null;
            bool visible = true;
            float lastInput = 0f;

            void Wake()
            {
                lastInput = Time.realtimeSinceStartup;
                visible = true;
                current?.RemoveFromClassList(OffClass);
            }

            root.RegisterCallback<KeyDownEvent>(_ => Wake(), TrickleDown.TrickleDown);
            root.RegisterCallback<PointerDownEvent>(_ => Wake(), TrickleDown.TrickleDown);

            root.schedule.Execute(() =>
            {
                var focused = root.panel?.focusController?.focusedElement as VisualElement;
                var field = focused as TextField ?? focused?.GetFirstAncestorOfType<TextField>();
                if (field != current)
                {
                    current?.RemoveFromClassList(OffClass);   // 다른 칸으로 옮기면 예전 칸은 원래대로
                    current = field;
                    Wake();
                }
                if (current == null || Time.realtimeSinceStartup - lastInput < HoldAfterInput) return;
                visible = !visible;
                current.EnableInClassList(OffClass, !visible);
            }).Every(PeriodMs);
        }
    }
}
