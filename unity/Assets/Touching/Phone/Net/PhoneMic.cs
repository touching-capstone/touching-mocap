using System.Runtime.InteropServices;
using UnityEngine;

namespace Touching.Phone.Net
{
    /// <summary>
    /// 폰 마이크 — 06·07 화면의 입력 레벨 표시용. 12/4까지 레슨 음성은 노트북 마이크 (결정 0015 보류, 12/4 뒤 선택). 녹음은 Swift(RtmwAudio.swift)가 하고 여기는 켜고 끄기·읽기만.
    /// - 마이크가 필요한 화면(06 카메라·마이크 준비 · 07 장비 확인)이 <see cref="Use"/>로 알린다.
    ///   그 화면에 있고 + 스위치가 On일 때만 녹음 (홈 등에서는 iOS 마이크 표시(주황 점)가 안 켜지게)
    /// - 처음 켤 때 iOS가 마이크 권한을 묻는다
    /// - 노트북으로 보내지 않는다. 0015를 고르면 쓸 수 있게 Swift가 20ms씩 잘라 두는 것은 <see cref="Next"/>로 읽는다
    /// </summary>
    public static class PhoneMic
    {
        /// <summary>06·07 마이크 스위치 (앱을 켤 때마다 On)</summary>
        public static bool Enabled { get; private set; } = true;
        /// <summary>0 꺼짐 · 1 권한 묻는 중 · 2 녹음 중 · -1 권한 없음 · -2 오류</summary>
        public static int State { get; private set; }
        /// <summary>입력 레벨 dBFS (-120 ~ 0)</summary>
        public static float LevelDb { get; private set; } = -120f;

        static int _users;
        static bool _running;
        static readonly float[] _level = new float[1];

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern void Rtmw_MicStart();
        [DllImport("__Internal")] static extern void Rtmw_MicStop();
        [DllImport("__Internal")] static extern int Rtmw_MicState(float[] level);
        [DllImport("__Internal")] static extern long Rtmw_MicNext(long afterSeq, short[] samples, double[] time);
#endif

        /// <summary>마이크 스위치</summary>
        public static void SetEnabled(bool on) { Enabled = on; Apply(); }

        /// <summary>마이크가 필요한 화면에 들어올 때 true, 나갈 때 false (짝을 맞춰 부른다)</summary>
        public static void Use(bool on)
        {
            _users = Mathf.Max(0, _users + (on ? 1 : -1));
            Apply();
        }

        static void Apply()
        {
            bool want = Enabled && _users > 0;
            if (want == _running) return;
            _running = want;
#if UNITY_IOS && !UNITY_EDITOR
            if (want) Rtmw_MicStart(); else Rtmw_MicStop();
#endif
        }

        /// <summary>상태·레벨 새로 읽기 (화면이 그릴 때마다)</summary>
        public static void Poll()
        {
#if UNITY_IOS && !UNITY_EDITOR
            State = Rtmw_MicState(_level);
            LevelDb = _level[0];
#else
            State = 0; LevelDb = -120f;
#endif
        }

        /// <summary>레벨 → 점 20개 중 켤 개수 (-60dB = 0개, 0dB = 20개)</summary>
        public static int LitDots(int total = 20)
        {
            if (State != 2) return 0;
            return Mathf.Clamp(Mathf.RoundToInt((LevelDb + 60f) / 60f * total), 0, total);
        }

        /// <summary>afterSeq 다음 20ms 소리(960샘플, 16비트 48kHz 모노)와 녹음 시각(폰 시계, 초). 반환 = 덩어리 번호, 없으면 0. 다른 스레드에서 불러도 됨</summary>
        public static long Next(long afterSeq, short[] samples960, double[] time1)
        {
#if UNITY_IOS && !UNITY_EDITOR
            return Rtmw_MicNext(afterSeq, samples960, time1);
#else
            return 0;
#endif
        }
    }
}
