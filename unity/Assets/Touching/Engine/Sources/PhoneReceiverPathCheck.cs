// 통로 확인 빌드에서만 폰 수신기 화면을 자동으로 켠다 (#125)
//
// 메뉴 Touching > 빌드 > 시험용 (통로 확인) 으로 만든 앱에만 들어간다 (빌드 때 TOUCHING_PATHCHECK 정의).
// 씬을 고치지 않고 Sandbox_C(LiveKit 연결 화면) 위에 폰 수신 상태를 같이 띄워서,
// 시연 PC에서 "폰 → 이 컴퓨터(UDP 9870)"와 "이 컴퓨터 ↔ 상대(LiveKit)"를 한 화면으로 확인한다.
// 주간 빌드·에디터 Play에는 영향이 없다.
#if TOUCHING_PATHCHECK
using UnityEngine;

namespace Touching.Sources
{
    static class PhoneReceiverPathCheck
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Add()
        {
            if (Object.FindFirstObjectByType<PhoneReceiverView>() != null) return;
            var go = new GameObject("PhoneReceiverView (통로 확인)");
            Object.DontDestroyOnLoad(go);
            var view = go.AddComponent<PhoneReceiverView>();
            view.anchorBottom = true;   // 위쪽은 LiveKit 연결 화면이 쓴다
            view.fontSize = 13;
        }
    }
}
#endif
