// 전시 모드 (12/16): exhibit.json이 있고 enabled가 true일 때만 켜진다. 없으면 앱은 예전과 똑같다.
//   - 로그인을 건너뛰고 늘 수강생. 처음 화면 = start ("code" 방 입장 · "review" 복습 목록 · "home")
//   - 앱 서버 = 이 컴퓨터 안의 전시용 서버 (tools/exhibit_teacher.py: LiveKit + 가상 강사). 인터넷을 쓰지 않는다
//   - 이 컴퓨터에 저장된 진짜 로그인 · 설정(PlayerPrefs)은 읽지도 고치지도 않고, 관람객의 동작은 남기지 않는다
//     (체크포인트를 쓰려면 방 안에 있는 동안 기록이 필요하다 → 임시 폴더 TempLesson에 쓰고 나가면 지운다)
// 자리: 에디터 = 저장소 data/exhibit.json · 빌드한 앱 = 앱 데이터 폴더 exhibit.json
//   {"enabled": true, "server": "http://127.0.0.1:8090", "start": "code", "name": "수강생"}
using System;
using System.IO;
using UnityEngine;

namespace Touching.App.Server
{
    public static class ExhibitMode
    {
        [Serializable]
        class Config
        {
            public bool enabled = true;
            public string server = "http://127.0.0.1:8090";
            public string start = "code";
            public string name = "수강생";
        }

        /// <summary>자동 확인용: 설정 파일 자리를 바꾼다</summary>
        public static string ConfigOverride;
        static Config _cfg;
        static bool _read;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset() { _cfg = null; _read = false; }

        static Config Cfg
        {
            get
            {
                if (_read) return _cfg;
                _read = true;
                string path = ConfigOverride ?? (Application.isEditor
                    ? Path.GetFullPath(Path.Combine(Application.dataPath, "../../data/exhibit.json"))
                    : Path.Combine(Application.persistentDataPath, "exhibit.json"));
                try
                {
                    if (Application.isPlaying && File.Exists(path)) _cfg = JsonUtility.FromJson<Config>(File.ReadAllText(path));
                    if (_cfg != null && !_cfg.enabled) _cfg = null;
                    if (_cfg != null) Debug.Log($"[전시 모드] 켜짐 · 처음 화면 {_cfg.start} · 서버 {_cfg.server}");
                }
                catch (Exception e) { Debug.LogWarning("[전시 모드] exhibit.json을 못 읽음: " + e.Message); }
                return _cfg;
            }
        }

        public static bool On => Cfg != null;
        public static string Server => Cfg.server.Trim().TrimEnd('/');
        public static string Name => Cfg.name;
        public static string TempLesson => Path.Combine(Application.temporaryCachePath, "exhibit_lesson");
        /// <summary>방 안에 있는 동안 쓴 임시 기록(관람객 동작)을 지운다</summary>
        public static void DeleteTempLesson()
        {
            try { if (Directory.Exists(TempLesson)) Directory.Delete(TempLesson, true); }
            catch (Exception e) { Debug.LogWarning("[전시 모드] 임시 기록을 못 지움: " + e.Message); }
        }
        /// <summary>처음 화면: "code" · "review" · "home"</summary>
        public static string Start => Cfg.start == "review" || Cfg.start == "home" ? Cfg.start : "code";
    }
}
