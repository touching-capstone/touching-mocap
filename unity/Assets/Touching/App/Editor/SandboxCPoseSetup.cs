// C 개발용: Sandbox_C 에 #33 관절 전송 시험 장면을 코드로 만든다 (손으로 배치하지 않음).
//
//   왼쪽  "내 캐릭터 (보냄)"   ← FakePoseSource 가 춤추게 함 → 이 자세를 LiveKit 으로 보낸다
//   오른쪽 "상대 캐릭터 (받음)" ← 상대 노트북이 보낸 관절로 움직인다
//
// 노트북 A 의 왼쪽 캐릭터와 노트북 B 의 오른쪽 캐릭터가 같은 동작을 하면 #33 통과.
// 메뉴를 다시 누르면 이전에 만든 캐릭터를 지우고 새로 만든다.

using Touching.App.Dev;
using Touching.Remote;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Touching.App.Editor
{
    static class SandboxCPoseSetup
    {
        const string Scene = "Assets/Touching/Scenes/Sandbox_C.unity";
        const string PrefabPath = "Assets/Touching/Engine/Remote/RemoteAvatar.prefab";   // B 가 만든 프리팹 (#66)

        [MenuItem("Touching/개발 (C)/Sandbox_C에 #33 관절 시험 장면 만들기", priority = 210)]
        static void Setup()
        {
            if (EditorApplication.isPlaying) { EditorUtility.DisplayDialog("#33 장면", "Play 를 먼저 끄세요.", "확인"); return; }
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (prefab == null)
            {
                EditorUtility.DisplayDialog("#33 장면", $"프리팹이 없습니다: {PrefabPath}\n#66(PR #100)이 들어 있는 브랜치인지 확인하세요.", "확인");
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var scene = EditorSceneManager.OpenScene(Scene);

            // 이전에 만든 것 지우기
            foreach (var old in Object.FindObjectsByType<RemoteAvatar>(FindObjectsSortMode.None)) Object.DestroyImmediate(old.gameObject);
            foreach (var old in Object.FindObjectsByType<FakePoseSource>(FindObjectsSortMode.None)) Object.DestroyImmediate(old.gameObject);

            // 캐릭터 2개 (리타게터가 시작 위치를 기억하므로 위치는 여기서 정한다)
            var mine = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            mine.name = "내 캐릭터 (보냄)";
            mine.transform.position = new Vector3(-1.2f, 0f, 0f);
            var peer = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            peer.name = "상대 캐릭터 (받음)";
            peer.transform.position = new Vector3(1.2f, 0f, 0f);

            // 내 자세 = 가짜 춤. 네트워크 흉내(잃어버림·늦게 도착)는 끈다 — 진짜 네트워크가 대신 한다
            var src = new GameObject("FakePoseSource (내 가짜 자세)").AddComponent<FakePoseSource>();
            src.target = mine.GetComponent<RemoteAvatar>();
            src.dropRate = 0f;
            src.lateRate = 0f;
            src.heldRate = 0f;

            // 연결 테스트 컴포넌트에 두 캐릭터 연결
            var test = Object.FindFirstObjectByType<LiveKitConnectionTest>();
            if (test == null) test = new GameObject("LiveKitTest").AddComponent<LiveKitConnectionTest>();
            var so = new SerializedObject(test);
            so.FindProperty("myAvatar").objectReferenceValue = mine.GetComponent<RemoteAvatar>();
            so.FindProperty("peerAvatar").objectReferenceValue = peer.GetComponent<RemoteAvatar>();
            so.ApplyModifiedPropertiesWithoutUndo();

            // 카메라: 캐릭터는 -Z 를 바라본다 → -Z 쪽에서 둘 다 보이게
            var cam = Camera.main;
            if (cam != null) cam.transform.SetPositionAndRotation(new Vector3(0f, 1.2f, -5f), Quaternion.Euler(5f, 0f, 0f));

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log("[Sandbox_C] #33 장면 준비 완료 → Play 후 방에 들어가면 왼쪽 캐릭터 자세를 보내고, 상대 자세는 오른쪽 캐릭터로 받습니다.");
        }
    }
}
