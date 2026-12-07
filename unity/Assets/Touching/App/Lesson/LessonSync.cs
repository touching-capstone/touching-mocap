// 3D 무대의 수업 기록(LessonStage.Record)과 앱 서버를 잇는다 (결정 0023).
//
// 강사: Begin → 서버에 수업 시작 + 내 컴퓨터에 기록 시작. 체크포인트 · 핀이 생길 때마다 서버에 남긴다.
//       Finish → 기록을 끝내고 파일 두 개(강사 · 수강생 동작)를 올린 뒤 수업을 끝낸다
// 수강생: Begin → 그 방에서 지금 하는 수업을 찾고(수강생으로 남는다) 내 컴퓨터에 기록 시작.
//       체크포인트를 되풀이한 바퀴 수를 서버에 남긴다 (다른 곳 없이 돈 바퀴가 있으면 서버가 "통과"로 본다)
// 서버가 꺼져 있어도 수업은 된다: 기록 · 체크포인트 · 신호는 엔진과 LiveKit만으로 돌고, 여기서는 status에 이유만 남긴다.
//
// 쓰는 법: 무대와 같은 오브젝트(또는 아무 곳)에 붙이고
//   sync.stage = stage; sync.api = api(로그인한 것);
//   await sync.Begin("482913");   …수업…   await sync.Finish();
using System;
using System.Threading.Tasks;
using Touching.Core;
using Touching.View;
using UnityEngine;

namespace Touching.App.Lesson
{
    public class LessonSync : MonoBehaviour
    {
        public LessonStage stage;
        /// <summary>로그인한 API. 바깥에서 넣는다</summary>
        public LessonApi api;

        [Header("상태 (보기용)")]
        public string status = "수업 전";
        public long lessonId;
        [Tooltip("서버에 남긴 횟수 (체크포인트 · 핀 · 연습)")]
        public int saved;
        [Tooltip("서버에 남기지 못한 횟수")]
        public int failed;

        public bool IsActive => lessonId > 0;
        public LessonApi.LessonInfo Lesson { get; private set; }

        LessonRecord record;
        int sentLoops, sentClean, practiceNumber;
        float practiceFrom, practiceTo;
        bool sendingPractice;

        /// <summary>수업을 시작한다 (무대의 teacher에 따라 강사 · 수강생). 서버에 못 닿아도 내 컴퓨터 기록은 시작한다</summary>
        public async Task<bool> Begin(string roomCode, string title = null)
        {
            if (stage == null || api == null) { status = "무대 또는 서버 연결이 없어요"; return false; }
            record = stage.Record;
            if (!record.IsRecording && !record.Begin()) { status = "수업 기록을 시작하지 못했어요"; return false; }
            record.OnCheckpoint -= OnCheckpoint; record.OnCheckpoint += OnCheckpoint;
            record.OnPin -= OnPin; record.OnPin += OnPin;

            Lesson = stage.teacher ? await api.StartLesson(roomCode, title) : await api.CurrentLesson(roomCode);
            if (Lesson == null) { lessonId = 0; status = "서버 없이 진행 중 · " + api.LastError; return false; }
            lessonId = Lesson.id;
            status = (stage.teacher ? "수업 중 (강사) · " : "수업 중 (수강생) · ") + Lesson.title;
            return true;
        }

        /// <summary>수업을 끝낸다. 강사면 기록 파일 두 개를 올리고 서버의 수업도 끝낸다. 다 됐으면 true</summary>
        public async Task<bool> Finish()
        {
            if (record == null) return false;
            await FlushPractice();
            string mine = record.MyPath, peer = record.PeerPath;
            record.End();
            record.OnCheckpoint -= OnCheckpoint; record.OnPin -= OnPin;
            if (!IsActive) { status = "수업 끝 (서버에는 남기지 않음)"; return false; }
            long id = lessonId; lessonId = 0;
            if (!stage.teacher) { status = "수업 끝"; return true; }

            status = "수업 기록 올리는 중…";
            bool ok = await api.UploadRecording(id, "teacher", mine) != null;
            ok &= await api.UploadRecording(id, "student", peer) != null;
            if (!ok) { failed++; status = "수업 기록을 올리지 못했어요 · " + api.LastError + " (파일은 내 컴퓨터에 남아 있어요)"; return false; }
            if (await api.EndLesson(id) == null) { failed++; status = "수업을 끝내지 못했어요 · " + api.LastError; return false; }
            status = "수업 끝 · 기록을 올렸어요";
            return true;
        }

        async void OnCheckpoint(Checkpoint c)
        {
            if (!IsActive || !stage.teacher) return;
            Count(await api.PutCheckpoint(lessonId, c.Number, c.StartSec, c.EndSec) != null, "체크포인트 " + c.Number);
        }

        async void OnPin(Checkpoint c, Pin pin, bool removed)
        {
            if (!IsActive || !stage.teacher) return;
            if (removed) { Count(await api.DeletePin(lessonId, c.Number, pin.AtSec), "핀 지우기"); return; }
            int n = pin.Count, k = 0;
            var body = new LessonApi.PinBody { atSec = pin.AtSec, joints = new int[n], xyz = new float[n * 3] };
            for (int j = 0; j < Joints17.Count; j++)
            {
                if (!pin.Has(j)) continue;
                body.joints[k] = j;
                Array.Copy(pin.Xyz, j * 3, body.xyz, k * 3, 3);
                k++;
            }
            Count(await api.PutPin(lessonId, c.Number, body) != null, "핀");
        }

        void Count(bool ok, string what)
        {
            if (ok) saved++;
            else { failed++; status = what + "을(를) 서버에 남기지 못했어요 · " + api.LastError; }
        }

        // 수강생: 되풀이한 바퀴 수를 지켜보다가 늘어나면 서버에 남긴다 (체크포인트나 구간이 바뀌면 그 전 것을 먼저 보낸다)
        async void Update()
        {
            if (!IsActive || stage == null || stage.teacher || record == null || sendingPractice) return;
            bool viewing = record.IsViewing;
            bool changed = practiceNumber != 0 && (!viewing || record.Viewing.Number != practiceNumber
                           || !Mathf.Approximately(record.LoopFrom, practiceFrom) || !Mathf.Approximately(record.LoopTo, practiceTo) || record.Loops < sentLoops);
            if (changed) { practiceNumber = 0; sentLoops = 0; sentClean = 0; }
            if (!viewing) return;
            if (practiceNumber == 0) { practiceNumber = record.Viewing.Number; practiceFrom = record.LoopFrom; practiceTo = record.LoopTo; sentLoops = record.Loops; sentClean = record.CleanLoops; }
            if (record.Loops > sentLoops) await FlushPractice();
        }

        async Task FlushPractice()
        {
            if (!IsActive || stage.teacher || record == null || practiceNumber == 0 || sendingPractice) return;
            int loops = record.IsViewing && record.Viewing.Number == practiceNumber ? record.Loops : sentLoops;
            int clean = record.IsViewing && record.Viewing.Number == practiceNumber ? record.CleanLoops : sentClean;
            int dl = loops - sentLoops, dc = Mathf.Clamp(clean - sentClean, 0, dl);
            if (dl <= 0) return;
            sendingPractice = true;
            try
            {
                bool ok = await api.PutPractice(lessonId, practiceNumber, practiceFrom, practiceTo, dl, dc) != null;
                if (ok) { sentLoops = loops; sentClean = clean; }
                Count(ok, "연습 결과");
            }
            finally { sendingPractice = false; }
        }
    }
}
