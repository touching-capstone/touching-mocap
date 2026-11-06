#if UNITY_IOS
using System.IO;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEditor.iOS.Xcode;

namespace Touching.Phone.Editor
{
    /// <summary>
    /// iOS 빌드 후 Xcode 프로젝트 설정을 고친다 (Xcode 26 + Unity 6.3에서 빌드 실패 방지).
    /// - User Script Sandboxing: Unity IL2CPP 스크립트가 폴더를 만들다 "Sandbox: mkdir deny"로 실패
    /// - Module Verifier: UnityFramework 헤더 검사(VerifyModule)에서 실패
    /// 근거: docs/decisions/0003-phone-inference-sentis.md
    /// </summary>
    public static class IosBuildFix
    {
        /// <summary>내 Apple 개발자 Team ID (EditorPrefs, 이 컴퓨터에만 저장)</summary>
        const string TeamKey = ProbeSetup.TeamKey;

        [PostProcessBuild(100)]
        public static void OnPostprocessBuild(BuildTarget target, string path)
        {
            if (target != BuildTarget.iOS) return;

            string projPath = PBXProject.GetPBXProjectPath(path);
            var proj = new PBXProject();
            proj.ReadFromFile(projPath);

            foreach (var guid in new[] { proj.ProjectGuid(), proj.GetUnityMainTargetGuid(), proj.GetUnityFrameworkTargetGuid() })
            {
                proj.SetBuildProperty(guid, "ENABLE_USER_SCRIPT_SANDBOXING", "NO");
                proj.SetBuildProperty(guid, "ENABLE_MODULE_VERIFIER", "NO");
            }

            // 서명 Team: 각자 컴퓨터의 EditorPrefs에만 저장 (ProjectSettings에 개인 Team ID를 넣지 않기 위해)
            string team = EditorPrefs.GetString(TeamKey, "");
            if (!string.IsNullOrEmpty(team))
                foreach (var guid in new[] { proj.GetUnityMainTargetGuid(), proj.GetUnityFrameworkTargetGuid() })
                {
                    proj.SetBuildProperty(guid, "DEVELOPMENT_TEAM", team);
                    proj.SetBuildProperty(guid, "CODE_SIGN_STYLE", "Automatic");
                }

            File.WriteAllText(projPath, proj.WriteToString());
        }
    }
}
#endif
