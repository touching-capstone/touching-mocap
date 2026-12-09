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
    /// - Info.plist: 로컬 네트워크 권한 문구 (#32 UDP 전송), 마이크 권한 문구 (06·07 입력 레벨)
    /// - 서명 Team·번들 ID: 이 컴퓨터 EditorPrefs에 있으면 넣는다 (ProbeSetup)
    /// 근거: docs/decisions/0005-phone-inference-sentis.md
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

            // 번들 ID: 이 컴퓨터에서 쓰는 것 (ProbeSetup.BundleKey). 무료 계정 Mac끼리 같은 ID를 빼앗지 않게
            string bundle = EditorPrefs.GetString(ProbeSetup.BundleKey, "");
            if (!string.IsNullOrEmpty(bundle))
                proj.SetBuildProperty(proj.GetUnityMainTargetGuid(), "PRODUCT_BUNDLE_IDENTIFIER", bundle);

            File.WriteAllText(projPath, proj.WriteToString());

            // #32: 같은 와이파이의 노트북으로 UDP를 보내려면 "로컬 네트워크" 권한 문구가 있어야 한다 (없으면 조용히 안 보내짐)
            string plistPath = Path.Combine(path, "Info.plist");
            var plist = new PlistDocument();
            plist.ReadFromFile(plistPath);
            plist.root.SetString("NSLocalNetworkUsageDescription", "같은 와이파이의 노트북으로 관절 좌표를 보내기 위해 필요합니다.");
            // 06·07 화면의 마이크 입력 레벨 표시용 (ProjectSettings를 건드리지 않으려고 여기서 넣음). 레슨 음성은 노트북 마이크 (결정 0015 보류)
            plist.root.SetString("NSMicrophoneUsageDescription", "장비 확인 화면에서 마이크 소리가 잘 들어오는지 보여 주기 위해 필요합니다. 저장하거나 보내지 않습니다.");
            plist.WriteToFile(plistPath);

            // 12/9 소셜 로그인: Sign in with Apple 기능 (Plugins/iOS/RtmwLogin.swift). 자동 서명 + -allowProvisioningUpdates면
            // Xcode가 App ID에도 이 기능을 켜 준다. 카카오 · 구글은 웹 로그인 창이라 Info.plist URL 등록이 필요 없다
            var caps = new ProjectCapabilityManager(projPath, "Unity-iPhone/WEIV.entitlements", null, proj.GetUnityMainTargetGuid());
            caps.AddSignInWithApple();
            caps.WriteToFile();
        }
    }
}
#endif
