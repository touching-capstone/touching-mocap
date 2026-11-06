// C 개발용 빌드: Sandbox_C 씬만 Windows .exe 로 만든다.
// 노트북 한 대로 LiveKit 참가자 2명을 시험할 때 (에디터 Play = 1명, 이 .exe = 1명) 쓴다.
// 팀 빌드 메뉴(Touching/빌드)는 B 담당이고 Desktop 씬을 빌드한다 — 이건 그와 별개.
// EditorBuildSettings(팀 공용 씬 목록)는 바꾸지 않는다. 결과물은 unity/Builds/ (git 제외).

using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Touching.App.Editor
{
    static class SandboxCBuild
    {
        const string Scene = "Assets/Touching/Scenes/Sandbox_C.unity";
        const string Output = "Builds/SandboxC-Windows/SandboxC.exe";

        [MenuItem("Touching/개발 (C)/Sandbox_C 빌드 - Windows", priority = 200)]
        static void BuildWindows()
        {
            if (EditorApplication.isPlaying)
            {
                EditorUtility.DisplayDialog("빌드", "Play 를 먼저 끄세요.", "확인");
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { Scene },
                target = BuildTarget.StandaloneWindows64,
                targetGroup = BuildTargetGroup.Standalone,
                locationPathName = Output,
                options = BuildOptions.Development,
            });

            var s = report.summary;
            if (s.result == BuildResult.Succeeded)
            {
                Debug.Log($"[Sandbox_C 빌드] 성공: unity/{Output} ({s.totalTime.TotalSeconds:F0}초)");
                EditorUtility.RevealInFinder(Output);
            }
            else
            {
                Debug.LogError($"[Sandbox_C 빌드] 실패: {s.result}, 에러 {s.totalErrors}개 — Console 확인");
            }
        }
    }
}
