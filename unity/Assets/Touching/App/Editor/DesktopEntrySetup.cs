// Desktop.unity (노트북 앱 본 씬, 주인 C) 에 로그인(#48) + 입장 준비 화면(#142) + 레슨 룸(#41)을 코드로 놓는다 — 손으로 배치하지 않는다.
//   - UI: UIDocument + EntryScreens(① 연결 ② 미리보기) + LessonRoomScreen(③ 레슨 룸) + LessonLiveKit(방 연결)
//         (모양: App/UI/Entry/EntryScreens.uxml, Theme/WeivTheme.uss)
//   - PhoneConnect: B 수신기(PhoneReceiverView) + 연결 로직(PhoneConnectPanel, #116)
//   - 3D 무대: B의 LessonStage 프리팹 (#168) 하나. 화면 밖(x=+100)에 두고 그림을 미리보기 · 레슨 룸 칸에 넣는다
//     (예전의 "내 캐릭터 + 카메라 + FakePoseSource"는 지운다 — 무대 안에 내 캐릭터 · 상대 캐릭터 · 카메라가 있다)
// 메뉴를 다시 누르면 같은 이름의 오브젝트를 지우고 새로 만든다.

using Touching.App.Connect;
using Touching.App.Lesson;
using Touching.App.UI;
using Touching.Remote;
using Touching.Sources;
using Touching.View;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace Touching.App.Editor
{
    public static class DesktopEntrySetup
    {
        const string Scene = "Assets/Touching/Scenes/Desktop.unity";
        const string Uxml = "Assets/Touching/App/UI/Entry/EntryScreens.uxml";
        const string PanelSettingsPath = "Assets/Touching/App/UI/WeivPanelSettings.asset";
        const string AvatarPrefab = "Assets/Touching/Engine/Remote/RemoteAvatar.prefab";   // B (#66), 3D 무대가 없을 때만
        const string StagePrefab = "Assets/Touching/Engine/View/LessonStage.prefab";       // B (#168)

        const string NameUi = "UI (입장 준비 #142)";
        const string NameConnect = "PhoneConnect (#116)";
        const string NameChar = "내 캐릭터 (3D 칸)";
        const string NameCharCam = "내 캐릭터 카메라 (3D 칸)";
        const string NameFake = "FakePoseSource (임시 내 자세)";
        const string NameStage = "3D 무대 (LessonStage)";
        static readonly Vector3 CharPos = new Vector3(100f, 0f, 0f);   // 메인 화면에 안 보이게 멀리

        [MenuItem("Touching/개발 (C)/Desktop 씬에 로그인 · 입장 준비 · 레슨 룸 만들기 (#48 · #142 · #41)", priority = 230)]
        public static void Setup()
        {
            if (EditorApplication.isPlaying) { EditorUtility.DisplayDialog("#142", "Play 를 먼저 끄세요.", "확인"); return; }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            var uxml = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(Uxml);
            if (uxml == null) { EditorUtility.DisplayDialog("#142", $"화면 파일이 없습니다: {Uxml}", "확인"); return; }
            var panel = EnsurePanelSettings();

            var scene = EditorSceneManager.OpenScene(Scene);
            foreach (var n in new[] { NameUi, NameConnect, NameChar, NameCharCam, NameFake, NameStage })
            {
                var old = GameObject.Find(n);
                if (old != null) Object.DestroyImmediate(old);
            }

            // 연결 로직 (B 수신기 + #116)
            var conn = new GameObject(NameConnect);
            conn.AddComponent<PhoneReceiverView>();
            var panelLogic = conn.AddComponent<PhoneConnectPanel>();

            // 3D 무대 (B). 리타게터가 시작 위치를 기억하므로 Play 전에 자리를 정한다
            LessonStage stage = null;
            var stagePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(StagePrefab);
            if (stagePrefab != null)
            {
                var st = (GameObject)PrefabUtility.InstantiatePrefab(stagePrefab, scene);
                st.name = NameStage;
                st.transform.position = CharPos;
                stage = st.GetComponent<LessonStage>();
            }
            else Debug.LogWarning($"[Desktop] 3D 무대 프리팹이 없어 예전 방식(내 캐릭터 + 카메라)으로 만듭니다: {StagePrefab}");

            // 예전 방식: 내 캐릭터 + 3D 칸 카메라 (3D 무대가 없을 때만)
            Camera charCam = null;
            var prefab = stage == null ? AssetDatabase.LoadAssetAtPath<GameObject>(AvatarPrefab) : null;
            if (prefab != null)
            {
                var ch = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                ch.name = NameChar;
                ch.transform.position = CharPos;

                var fake = new GameObject(NameFake).AddComponent<FakePoseSource>();
                fake.target = ch.GetComponent<RemoteAvatar>();
                fake.dropRate = 0f; fake.lateRate = 0f; fake.heldRate = 0f;

                var camGo = new GameObject(NameCharCam);
                charCam = camGo.AddComponent<Camera>();
                charCam.clearFlags = CameraClearFlags.SolidColor;
                charCam.backgroundColor = new Color32(0x10, 0x15, 0x23, 0xFF);   // 디자인 3D 칸 바탕 #101523
                charCam.fieldOfView = 30f;
                // 캐릭터는 -Z 를 바라본다 → -Z 쪽에서 전신이 보이게
                camGo.transform.SetPositionAndRotation(CharPos + new Vector3(0f, 1.0f, -4.6f), Quaternion.Euler(2f, 0f, 0f));
            }
            else if (stage == null) Debug.LogWarning($"[Desktop] 캐릭터 프리팹이 없어 3D 칸은 비워 둡니다: {AvatarPrefab}");

            // 화면
            var ui = new GameObject(NameUi);
            var doc = ui.AddComponent<UIDocument>();
            // 속성으로 넣으면 저장이 안 되는 경우가 있어 저장되는 값(m_PanelSettings)에 직접 넣는다
            var docSo = new SerializedObject(doc);
            docSo.FindProperty("m_PanelSettings").objectReferenceValue = panel;
            docSo.FindProperty("sourceAsset").objectReferenceValue = uxml;
            docSo.ApplyModifiedPropertiesWithoutUndo();
            if (panel == null) Debug.LogError($"[Desktop] 화면 설정을 못 읽었습니다: {PanelSettingsPath}");
            var entry = ui.AddComponent<EntryScreens>();
            var so = new SerializedObject(entry);
            so.FindProperty("connect").objectReferenceValue = panelLogic;
            so.FindProperty("myCharacterCamera").objectReferenceValue = charCam;
            // 전시 설정 (12/3): 폰 3대가 모두 붙어야 "다음"이 눌린다. 폰 없는 노트북(원격 수강생)은 "폰 없이 레슨 룸으로"를 쓴다
            so.FindProperty("allowWithoutPhones").boolValue = false;
            var cso = new SerializedObject(panelLogic);
            cso.FindProperty("requireHello").boolValue = true;   // 확인 번호로 인사한 폰만 받는다 (#160 · #171)
            cso.ApplyModifiedPropertiesWithoutUndo();
            so.ApplyModifiedPropertiesWithoutUndo();

            // 레슨 룸 (#41)
            var link = ui.AddComponent<LessonLiveKit>();
            if (stage != null) { link.myAvatar = stage.myAvatar; link.peerAvatar = stage.peerAvatar; }
            // 로그인 · 가입 (#48): 화면 파일의 screen-login 을 맡는다
            var login = ui.AddComponent<LoginScreen>();
            var gso = new SerializedObject(login);
            gso.FindProperty("entry").objectReferenceValue = entry;
            gso.ApplyModifiedPropertiesWithoutUndo();

            var lesson = ui.AddComponent<LessonRoomScreen>();
            var lso = new SerializedObject(lesson);
            lso.FindProperty("entry").objectReferenceValue = entry;
            lso.FindProperty("stage").objectReferenceValue = stage;
            lso.FindProperty("link").objectReferenceValue = link;
            lso.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log("[Desktop] 입장 준비 · 레슨 룸 준비 완료 → Play. 폰 없이: python tools/fake_phone.py --cams 1,2,3");
        }

        /// <summary>노트북 앱 화면 크기 규칙: 디자인 1440×900 기준으로 늘리고 줄인다 (높이 맞춤)</summary>
        static PanelSettings EnsurePanelSettings()
        {
            var ps = AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelSettingsPath);
            if (ps != null) return ps;
            ps = ScriptableObject.CreateInstance<PanelSettings>();
            ps.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            ps.referenceResolution = new Vector2Int(1440, 900);
            ps.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            ps.match = 1f;   // 높이 맞춤: 16:9 화면(시연 PC 1920×1080)에서는 좌우가 조금 넓어진다
            ps.clearColor = false;
            AssetDatabase.CreateAsset(ps, PanelSettingsPath);
            AssetDatabase.SaveAssets();
            // 처음 만들 때 Unity 가 기본 테마를 같이 만들며 다시 불러오기 때문에, 저장된 것을 다시 읽어서 쓴다
            // (안 그러면 씬의 UIDocument 에 연결이 빈 값으로 저장돼 화면이 안 보인다)
            AssetDatabase.ImportAsset(PanelSettingsPath);
            return AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelSettingsPath);
        }
    }
}
