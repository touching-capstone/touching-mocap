using UnityEngine;

namespace Touching.Phone.Pose
{
    /// <summary>
    /// 폰 화면 위에 그리는 것들(OnGUI)의 자리를 한 곳에서 정한다 → 서로 겹치지 않게 위에서부터 차례로 쌓는다.
    /// 노치·다이내믹 아일랜드를 피해 안전 영역(Screen.safeArea) 아래부터 시작.
    ///   ① 계산 장치 버튼 (RtmwCoreMLRunner)
    ///   ② 전신 띠 (PoseOverlay)
    ///   ③ 노트북 전송 패널 (Net.PoseSender)
    ///   아래쪽: 측정 숫자 (RtmwCoreMLRunner)
    /// </summary>
    public static class HudLayout
    {
        public const float Margin = 30, Gap = 12;
        public const float UnitsButtonH = 100, BannerH = 90, SenderH = 300, StatusH = 350;

        static float Top => Screen.height - Screen.safeArea.yMax + 10;
        public static float Width => Screen.width - Margin * 2;

        public static Rect UnitsButton => new Rect(Margin, Top, Width * 0.6f - Gap * 0.5f, UnitsButtonH);
        /// <summary>계산 장치 버튼 오른쪽: 자동 초점 켬/끔 (#87)</summary>
        public static Rect FocusButton => new Rect(Margin + Width * 0.6f + Gap * 0.5f, Top, Width * 0.4f - Gap * 0.5f, UnitsButtonH);
        public static Rect Banner => new Rect(Margin, UnitsButton.yMax + Gap, Width, BannerH);
        public static Rect Sender => new Rect(Margin, Banner.yMax + Gap, Width, SenderH);
        // safeArea.y = 아래쪽 안전 여백 (홈 막대). GUI 좌표는 위가 0이라 화면 높이에서 뺀다
        public static Rect Status => new Rect(Margin, Screen.height - Screen.safeArea.y - StatusH, Width, StatusH);
        /// <summary>전송 패널과 아래 숫자 사이 (ANE 밖 연산 목록 등 진단용)</summary>
        public static Rect Middle => new Rect(Margin, Sender.yMax + Gap, Width, Mathf.Max(100, Status.y - Sender.yMax - Gap * 2));
    }
}
