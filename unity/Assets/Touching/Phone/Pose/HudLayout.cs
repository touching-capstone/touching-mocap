using UnityEngine;

namespace Touching.Phone.Pose
{
    /// <summary>
    /// 폰 화면 위에 그리는 것들(OnGUI)의 자리를 한 곳에서 정한다 → 서로 겹치지 않게 위에서부터 차례로 쌓는다.
    /// 노치·다이내믹 아일랜드를 피해 안전 영역(Screen.safeArea) 아래부터 시작.
    ///   ① 계산 장치·카메라(#136)·초점 버튼 (RtmwCoreMLRunner)
    ///   ①-2 방향·프레이밍·센터 스테이지 버튼 (RtmwCoreMLRunner)
    ///   ② 전신 띠 (PoseOverlay)
    ///   ③ 노트북 전송 패널 (Net.PoseSender) · ③-2 영상 보내기 (#102, Net.VideoSender)
    ///   아래쪽: 측정 숫자 (RtmwCoreMLRunner)
    /// 가로 화면은 높이가 모자라서 두 칸으로 나눈다: 왼쪽 45% = 버튼·띠·전송 패널, 오른쪽 아래 = 측정 숫자.
    /// 가로일 때 노치는 왼쪽이나 오른쪽에 있으니 안전 영역의 좌우도 피한다.
    /// </summary>
    public static class HudLayout
    {
        public const float Margin = 30, Gap = 12;
        public const float UnitsButtonH = 100, BannerH = 90, SenderH = 380, VideoH = 80, StatusH = 350;

        static bool Landscape => Screen.width > Screen.height;
        // 안전 영역을 GUI 좌표(위가 0)로. Screen.safeArea는 아래가 0이라 뒤집는다
        static Rect Safe => new Rect(Screen.safeArea.x, Screen.height - Screen.safeArea.yMax, Screen.safeArea.width, Screen.safeArea.height);
        static float Left => Safe.x + Margin;
        static float Top => Safe.y + 10;
        /// <summary>왼쪽(세로면 전체) 칸의 너비</summary>
        public static float Width => Landscape ? Safe.width * 0.45f - Margin * 1.5f : Safe.width - Margin * 2;
        // 가로일 때 오른쪽 칸
        static float RightX => Left + Width + Margin;
        static float RightW => Safe.xMax - Margin - RightX;

        public static Rect UnitsButton => new Rect(Left, Top, Width * 0.3f - Gap * 0.5f, UnitsButtonH);
        /// <summary>#136 카메라 입력 고르기 (ARKit 1× / AV 1× / AV 0.5×)</summary>
        public static Rect CameraButton => new Rect(Left + Width * 0.3f + Gap * 0.5f, Top, Width * 0.3f - Gap, UnitsButtonH);
        /// <summary>계산 장치 버튼 오른쪽: 자동 초점 켬/끔 (#87)</summary>
        public static Rect FocusButton => new Rect(Left + Width * 0.6f + Gap * 0.5f, Top, Width * 0.4f - Gap * 0.5f, UnitsButtonH);
        /// <summary>두 번째 줄: 폰 방향(자동/고정) · 자동 프레이밍 켬/끔 · 센터 스테이지 보기</summary>
        public static Rect RotateButton => new Rect(Left, UnitsButton.yMax + Gap, Width * 0.4f - Gap * 0.5f, UnitsButtonH);
        public static Rect FramingButton => new Rect(Left + Width * 0.4f + Gap * 0.5f, UnitsButton.yMax + Gap, Width * 0.3f - Gap, UnitsButtonH);
        public static Rect CenterStageButton => new Rect(Left + Width * 0.7f + Gap * 0.5f, UnitsButton.yMax + Gap, Width * 0.3f - Gap * 0.5f, UnitsButtonH);
        public static Rect Banner => new Rect(Left, RotateButton.yMax + Gap, Width, BannerH);
        public static Rect Sender => new Rect(Left, Banner.yMax + Gap, Width, SenderH);
        /// <summary>#102 영상 보내기 버튼 + 숫자 (Net.VideoSender)</summary>
        public static Rect Video => new Rect(Left, Sender.yMax + Gap, Width, VideoH);
        /// <summary>측정 숫자: 세로는 맨 아래, 가로는 오른쪽 칸 맨 아래</summary>
        public static Rect Status => Landscape
            ? new Rect(RightX, Safe.yMax - StatusH, RightW, StatusH)
            : new Rect(Left, Safe.yMax - StatusH, Width, StatusH);
        /// <summary>남는 곳 (ANE 밖 연산 목록 등 진단용): 세로는 전송 패널과 아래 숫자 사이, 가로는 오른쪽 칸 위</summary>
        public static Rect Middle => Landscape
            ? new Rect(RightX, Top, RightW, Mathf.Max(100, Status.y - Top - Gap))
            : new Rect(Left, Video.yMax + Gap, Width, Mathf.Max(100, Status.y - Video.yMax - Gap * 2));
    }
}
