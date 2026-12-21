// 체크포인트와 같이 트는 음악 (수정안 5, 12/9). LessonStage.Music이 처음 부를 때 무대에 붙는다.
//
// 곡 파일은 양쪽 노트북에 같은 것을 둔다: 에디터 = 저장소의 data/music (git 제외), 빌드한 앱 = 앱 데이터 폴더의 music.
// mp3 · wav · ogg. musicFile을 비우면 이름 순으로 첫 곡. F11(또는 Option/Alt + N) = 다음 곡.
//
// 음악은 따로 보내지 않는다. 수업 기록(LessonRecord)의 자리에 맞춰 각자 튼다:
//   - 체크포인트 녹화 중: 그 체크포인트의 MusicStart + 녹화한 시간
//   - 체크포인트 보기(따라 추기) 재생 중: MusicStart + 보는 자리. 준비 1초 동안은 조용하다
//   양쪽 자리는 레슨 신호로 맞춰지므로 음악도 같이 맞는다 (전송 지연만큼 수강생이 늦다)
// 멈추면 같이 멈추고, 0.5배처럼 속도를 바꾸면 소리를 끈다 (음 높이가 바뀌어서).
using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;

namespace Touching.View
{
    public class LessonMusic : MonoBehaviour
    {
        [Tooltip("곡 파일 이름 (music 폴더 안) 또는 전체 경로. 비우면 이름 순으로 첫 곡")]
        public string musicFile = "";
        [Range(0f, 1f)] public float volume = 0.8f;
        public bool mute;
        [Tooltip("음악 자리가 수업 자리와 이만큼(초) 넘게 어긋나면 맞춘다")]
        public float resyncSec = 0.12f;

        [Header("상태 (보기용)")]
        public string status = "음악 없음";

        public bool Loaded => clip != null;
        /// <summary>곡 이름 (없으면 빈 글)</summary>
        public string Name => clip != null ? clip.name : "";
        public bool IsPlaying => src != null && src.isPlaying;

        /// <summary>곡 파일이 있는 폴더</summary>
        public static string Folder => Application.isEditor
            ? Path.GetFullPath(Path.Combine(Application.dataPath, "../../data/music"))
            : Path.Combine(Application.persistentDataPath, "music");

        AudioSource src;
        AudioClip clip;
        LessonRecord record;
        string loadedPath;
        bool loading;

        void Start()
        {
            src = gameObject.AddComponent<AudioSource>();
            src.playOnAwake = false; src.loop = false; src.spatialBlend = 0f;
            if (FindAnyObjectByType<AudioListener>() == null) gameObject.AddComponent<AudioListener>();
            Load(musicFile);
        }

        /// <summary>곡을 읽는다 (이름 또는 경로, 비우면 첫 곡)</summary>
        public void Load(string file = null)
        {
            string path = Resolve(file);
            if (path == null)
            {
                status = "음악 없음 · " + Folder + "에 mp3 · wav · ogg를 넣어 주세요";
                try { Directory.CreateDirectory(Folder); } catch (Exception) { }
                return;
            }
            if (!loading) StartCoroutine(LoadRoutine(path));
        }

        /// <summary>곡 넣기 (12/14): 곡 폴더를 Finder · 탐색기로 연다. 거기에 곡을 끌어 넣으면 스스로 읽는다 (Update에서 새 파일을 본다)</summary>
        public void OpenFolder()
        {
            try { Directory.CreateDirectory(Folder); } catch (Exception) { }
            known = new System.Collections.Generic.HashSet<string>(Files());
            watchUntil = Time.unscaledTime + 300f;
            Application.OpenURL(new Uri(Folder + Path.DirectorySeparatorChar).AbsoluteUri);
            status = "곡 폴더를 열었어요 · 곡 파일을 끌어 넣어 주세요";
        }

        System.Collections.Generic.HashSet<string> known;
        float watchUntil, nextWatch;

        // 곡 폴더를 연 뒤 5분 동안 새로 들어온 곡을 찾아 읽는다 (복사가 끝날 때까지 크기가 그대로인지 한 번 더 본다)
        void Watch()
        {
            if (known == null || Time.unscaledTime > watchUntil || Time.unscaledTime < nextWatch || loading) return;
            nextWatch = Time.unscaledTime + 1f;
            foreach (var f in Files())
            {
                if (known.Contains(f)) continue;
                long size;
                try { size = new FileInfo(f).Length; } catch (Exception) { continue; }
                if (size <= 0 || size != lastSize || f != lastNew) { lastNew = f; lastSize = size; return; }
                known.Add(f);
                Load(f);
                return;
            }
        }
        string lastNew; long lastSize = -1;

        /// <summary>폴더의 다음 곡</summary>
        public void Next()
        {
            var files = Files();
            if (files.Length == 0) { Load(); return; }
            int i = Array.IndexOf(files, loadedPath);
            Load(files[(i + 1) % files.Length]);
        }

        static string[] Files()
        {
            try
            {
                if (!Directory.Exists(Folder)) return new string[0];
                var list = new System.Collections.Generic.List<string>();
                foreach (var f in Directory.GetFiles(Folder))
                {
                    string e = Path.GetExtension(f).ToLowerInvariant();
                    if (e == ".mp3" || e == ".wav" || e == ".ogg") list.Add(f);
                }
                list.Sort(StringComparer.OrdinalIgnoreCase);
                return list.ToArray();
            }
            catch (Exception) { return new string[0]; }
        }

        static string Resolve(string file)
        {
            if (!string.IsNullOrEmpty(file))
            {
                if (File.Exists(file)) return Path.GetFullPath(file);
                string p = Path.Combine(Folder, file);
                if (File.Exists(p)) return p;
            }
            var files = Files();
            return files.Length > 0 ? files[0] : null;
        }

        IEnumerator LoadRoutine(string path)
        {
            loading = true;
            status = "음악 읽는 중 · " + Path.GetFileName(path);
            string ext = Path.GetExtension(path).ToLowerInvariant();
            var type = ext == ".mp3" ? AudioType.MPEG : ext == ".ogg" ? AudioType.OGGVORBIS : AudioType.WAV;
            using (var req = UnityWebRequestMultimedia.GetAudioClip(new Uri(path).AbsoluteUri, type))
            {
                yield return req.SendWebRequest();
                if (req.result != UnityWebRequest.Result.Success) { status = "음악을 읽지 못했어요 · " + req.error; loading = false; yield break; }
                var c = DownloadHandlerAudioClip.GetContent(req);
                if (c == null || c.length <= 0f) { status = "음악을 읽지 못했어요 · " + Path.GetFileName(path); loading = false; yield break; }
                c.name = Path.GetFileNameWithoutExtension(path);
                if (src != null) src.Stop();
                clip = c; loadedPath = path;
                status = "음악 · " + c.name + $" ({c.length / 60f:0}:{c.length % 60f:00})";
            }
            loading = false;
        }

        void Update()
        {
            if (src == null) return;
            Watch();
            if (record == null) record = GetComponent<LessonRecord>();
            float want = -1f;
            if (record != null && clip != null && !mute)
            {
                if (record.IsViewing && record.Playing && !record.InPreRoll && Mathf.Abs(record.Speed - 1f) < 0.01f) want = record.Viewing.MusicStart + record.Position;
                else if (record.IsMarking && record.Marking != null) want = record.Marking.MusicStart + record.MarkingSeconds;
            }
            if (want < 0f || clip == null || want >= clip.length - 0.05f) { if (src.isPlaying) src.Pause(); return; }
            src.volume = volume;
            if (src.clip != clip) src.clip = clip;
            if (!src.isPlaying) { src.time = want; src.Play(); }
            else if (Mathf.Abs(src.time - want) > resyncSec) src.time = want;
        }
    }
}
