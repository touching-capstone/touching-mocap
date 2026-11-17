// C 개발용: Sandbox_C 에 #116 폰 연결 화면 시험 오브젝트를 코드로 만든다 (손으로 배치하지 않음).
// 폰 없이 시험: python tools/fake_phone.py --cams 1,2,3  → 카메라 3개가 "연결됨"으로 바뀌면 정상.
// 메뉴를 다시 누르면 이전 것을 지우고 새로 만든다. LiveKit 테스트(#33) 오브젝트는 건드리지 않는다.

using Touching.App.Connect;
using Touching.Sources;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Touching.App.Editor
{
    static class SandboxCConnectSetup
    {
        const string Scene = "Assets/Touching/Scenes/Sandbox_C.unity";

        [MenuItem("Touching/개발 (C)/Sandbox_C에 #116 폰 연결 화면 만들기", priority = 220)]
        static void Setup()
        {
            if (EditorApplication.isPlaying) { EditorUtility.DisplayDialog("#116 장면", "Play 를 먼저 끄세요.", "확인"); return; }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var scene = EditorSceneManager.OpenScene(Scene);

            foreach (var old in Object.FindObjectsByType<PhoneConnectPanel>(FindObjectsSortMode.None)) Object.DestroyImmediate(old.gameObject);

            var go = new GameObject("PhoneConnect (#116 폰 연결)");
            go.AddComponent<PhoneReceiverView>();   // B 수신기 (포트 9870)
            go.AddComponent<PhoneConnectPanel>();

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log("[Sandbox_C] #116 폰 연결 화면 준비 완료 → Play 하면 화면 아래 가운데에 주소·확인 번호·카메라 상태가 나옵니다. 폰 없이: python tools/fake_phone.py --cams 1,2,3");
        }
    }
}
