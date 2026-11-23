// 노트북 앱(에디터 · Mac · Windows)의 화면 속도를 60fps로 묶는다.
//
// 왜: 아무 제한이 없으면 Unity가 그릴 수 있는 만큼(수백 fps) 그려서 그래픽 장치를 계속 100% 가까이 쓴다
//     → 노트북 팬이 최고로 돌고 뜨거워진다 (11/23 촬영 날 현수 맥). 폰이 60fps로 보내므로 그보다 빨리 그릴 이유가 없다.
// 폰 앱(iOS · Android)은 건드리지 않는다: 폰은 자기 화면 속도를 따로 정한다 (거치 모드 10fps 등, Phone/UI/MountScreen).
// 다른 코드가 이미 속도를 정했으면(targetFrameRate가 -1이 아니면) 그대로 둔다.
#if !UNITY_IOS && !UNITY_ANDROID
using UnityEngine;

namespace Touching.View
{
    static class FrameRateCap
    {
        public const int Fps = 60;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Apply()
        {
            if (Application.targetFrameRate > 0) return;
            QualitySettings.vSyncCount = 0;          // 켜 두면 targetFrameRate가 무시된다. 모니터 주사율(120Hz 등)을 따라가지 않게 끈다
            Application.targetFrameRate = Fps;
        }
    }
}
#endif
