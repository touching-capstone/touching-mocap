"""비상용 녹화 묶음 만들기 (#54): 녹화(.tmr)와 그 녹화를 찍을 때의 보정 파일을 짝지어 한 폴더에 복사한다

전시 중 폰 · 와이파이가 죽으면 노트북 앱이 녹화를 다시 틀어 같은 3D 계산을 돌린다 (LessonStage.UseReplay).
이때 보정은 "지금 폰 배치"가 아니라 "녹화를 찍을 때"의 것이어야 한다 → 녹화 옆에 같은 이름의 .cameras.json을 둔다 (엔진이 이것을 먼저 찾는다).

  .venv/bin/python tools/replay_pack.py data/recordings/rec_20261127_013714_08_D_dance.tmr          # → data/replay_pack/
  .venv/bin/python tools/replay_pack.py <녹화> --cameras <보정.cameras.json> -o <폴더>

만든 폴더의 파일 2개를 시연 PC의 녹화 폴더에 넣는다:
  에디터: 저장소의 data/recordings/        빌드한 앱: <앱 데이터 폴더>/recordings/  (Windows: %USERPROFILE%\\AppData\\LocalLow\\<회사>\\<앱 이름>\\recordings)
녹화는 참가자(팀원) 자료다 → git에 올리지 않고 USB · 팀 드라이브로만 옮긴다.
"""
import argparse
import glob
import os
import shutil
import sys


def cameras_for(recording):
    """엔진(PhoneMocap.CamerasFor)과 같은 규칙: 같은 폴더에서 이름의 시각이 녹화보다 앞선 보정 중 가장 늦은 것"""
    name = os.path.basename(recording)
    if not name.startswith("rec_") or len(name) < 19:
        return None
    stamp, best = name[:19], None
    for f in glob.glob(os.path.join(os.path.dirname(recording) or ".", "rec_*.cameras.json")):
        s = os.path.basename(f)[:19]
        if s <= stamp and (best is None or s > os.path.basename(best)[:19]):
            best = f
    return best


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("recording", help="녹화 파일 (.tmr)")
    ap.add_argument("--cameras", help="보정 파일. 안 주면 같은 폴더에서 녹화 직전 것을 찾는다")
    ap.add_argument("-o", "--out", default="data/replay_pack", help="묶음 폴더")
    a = ap.parse_args()
    if not os.path.exists(a.recording):
        sys.exit(f"오류: 녹화가 없습니다: {a.recording}")
    cal = a.cameras or cameras_for(a.recording)
    if not cal or not os.path.exists(cal):
        sys.exit("오류: 보정 파일을 못 찾았습니다. --cameras 로 직접 주세요")
    os.makedirs(a.out, exist_ok=True)
    stem = os.path.basename(a.recording)[: -len(".tmr")]
    rec_to = os.path.join(a.out, stem + ".tmr")
    cal_to = os.path.join(a.out, stem + ".cameras.json")
    shutil.copyfile(a.recording, rec_to)
    shutil.copyfile(cal, cal_to)
    print(f"녹화  {os.path.basename(a.recording)}  ({os.path.getsize(rec_to) / 1e6:.1f}MB)")
    print(f"보정  {os.path.basename(cal)}  →  {os.path.basename(cal_to)}")
    print(f"→ {a.out}/ 의 파일 2개를 시연 PC의 녹화 폴더에 넣는다 (git에 올리지 않는다)")


if __name__ == "__main__":
    main()
