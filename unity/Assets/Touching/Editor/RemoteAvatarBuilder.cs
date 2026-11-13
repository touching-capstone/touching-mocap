// 메뉴 Touching > 엔진: 리모트 캐릭터 프리팹(#66)과 Sandbox_B 시험 장면을 코드로 만든다.
// 손으로 만들지 않는 이유: 캐릭터를 바꿀 때(11/20 D 캐릭터) 같은 순서로 다시 만들 수 있게.
using Touching.Remote;
using Touching.Retarget;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Touching.EditorTools
{
    public static class RemoteAvatarBuilder
    {
        const string PrefabPath = "Assets/Touching/Engine/Remote/RemoteAvatar.prefab";
        const string CharacterPath = "Assets/Touching/Engine/TestAssets/Test_Ybot.fbx";   // 시험용. D 캐릭터가 오면 바꾼다
        const string SandboxB = "Assets/Touching/Scenes/Sandbox_B.unity";

        [MenuItem("Touching/엔진/리모트 캐릭터 프리팹 다시 만들기", priority = 100)]
        public static void BuildPrefab()
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(CharacterPath);
            var root = new GameObject("RemoteAvatar");
            try
            {
                var avatar = root.AddComponent<RemoteAvatar>();
                if (model == null)
                {
                    Debug.LogWarning($"[Touching] {CharacterPath} 없음 → 막대 인형만 있는 프리팹을 만듭니다.");
                }
                else
                {
                    var ch = (GameObject)PrefabUtility.InstantiatePrefab(model, root.transform);
                    ch.name = "Test_Ybot";
                    var anim = ch.GetComponent<Animator>();
                    if (anim == null || anim.avatar == null || !anim.avatar.isHuman)
                        Debug.LogError($"[Touching] {CharacterPath}이 Humanoid가 아닙니다. Import Settings → Rig → Humanoid.");
                    else
                        anim.runtimeAnimatorController = null;
                    var rt = ch.AddComponent<BodycheckRetargeter>();
                    rt.clipJson = null;
                    avatar.character = rt;
                }
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath, out bool ok);
                if (ok) Debug.Log($"[Touching] 프리팹 저장: {PrefabPath}");
                else Debug.LogError($"[Touching] 프리팹 저장 실패: {PrefabPath}");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [MenuItem("Touching/엔진/Sandbox_B에 리모트 캐릭터 시험 장면 만들기", priority = 101)]
        public static void SetupSandboxB()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            BuildPrefab();
            var scene = EditorSceneManager.OpenScene(SandboxB);

            foreach (var old in Object.FindObjectsByType<RemoteAvatar>(FindObjectsSortMode.None)) Object.DestroyImmediate(old.gameObject);
            foreach (var old in Object.FindObjectsByType<FakePoseSource>(FindObjectsSortMode.None)) Object.DestroyImmediate(old.gameObject);

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            var avatar = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            avatar.transform.position = Vector3.zero;

            var src = new GameObject("FakePoseSource (가짜 상대)").AddComponent<FakePoseSource>();
            src.target = avatar.GetComponent<RemoteAvatar>();

            var cam = Camera.main;
            if (cam != null)
            {
                // 캐릭터는 -Z를 바라본다 → 카메라는 -Z 쪽에서 +Z를 본다
                cam.transform.SetPositionAndRotation(new Vector3(0f, 1.2f, -3.5f), Quaternion.Euler(5f, 0f, 0f));
            }
            EditorSceneManager.SaveScene(scene);
            Debug.Log("[Touching] Sandbox_B 준비 완료 → Play 하면 가짜 상대가 움직입니다.");
        }
    }
}
