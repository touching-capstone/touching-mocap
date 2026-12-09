// Sandbox_B에 시나리오 리허설(View/ScenarioRehearsal)을 놓는다 (12/9). 이미 있으면 프리팹 연결만 다시 한다.
// 실행 (Unity를 닫고): Unity -batchmode -projectPath unity -executeMethod Touching.EditorTools.ScenarioRehearsalSetup.Run -logFile -
using Touching.View;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Touching.EditorTools
{
    public static class ScenarioRehearsalSetup
    {
        const string ScenePath = "Assets/Touching/Scenes/Sandbox_B.unity";
        const string StagePath = "Assets/Touching/Engine/View/LessonStage.prefab";
        const string Name = "시나리오 리허설 (Play → 강사 · 수강생 화면)";

        [MenuItem("Touching/엔진/Sandbox_B에 시나리오 리허설 놓기", priority = 121)]
        public static void Run()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath);
            ScenarioRehearsal sr = null;
            foreach (var root in scene.GetRootGameObjects()) { sr = root.GetComponentInChildren<ScenarioRehearsal>(true); if (sr != null) break; }
            if (sr == null) sr = new GameObject(Name).AddComponent<ScenarioRehearsal>();
            sr.gameObject.name = Name;
            sr.stagePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(StagePath);
            sr.teacherMover = ScenarioRehearsal.Mover.Fake;
            sr.studentMover = ScenarioRehearsal.Mover.Fake;
            sr.startCharacter = 0;
            EditorUtility.SetDirty(sr);
            bool ok = sr.stagePrefab != null && EditorSceneManager.SaveScene(scene);
            Debug.Log(ok ? "[리허설] Sandbox_B에 놓음" : "[리허설] 실패 (무대 프리팹이 없거나 장면 저장 실패)");
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }
    }
}
