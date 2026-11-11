"""로컬 LiveKit 개발 서버 켜기 (한 줄로).

하는 일
  1. 이 컴퓨터의 Wi-Fi 주소(IP)를 찾는다
  2. 그 주소로 접속할 서버 주소와 테스트 토큰(instructor, student)을 먼저 보여 준다
  3. livekit-server 를 개발 모드로 켠다 (같은 Wi-Fi 의 다른 노트북도 접속 가능)
  끄려면 이 창에서 Ctrl+C.

사용 (저장소 맨 위 폴더에서)
    python server/dev/start_livekit.py            # 다른 노트북도 접속 가능
    python server/dev/start_livekit.py --local    # 이 컴퓨터 안에서만

livekit-server 위치
  - Windows: 기본 %USERPROFILE%\\tools\\livekit\\livekit-server.exe (server/README.md 대로 받은 곳)
  - Mac: brew install livekit 했으면 그냥 livekit-server
  - 다른 곳에 두었으면 환경 변수 LIVEKIT_SERVER 에 전체 경로를 넣는다

표준 라이브러리만 쓴다.
"""
import argparse
import os
import shutil
import socket
import subprocess
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from make_dev_token import make_token  # noqa: E402


def find_server() -> str:
    env = os.environ.get("LIVEKIT_SERVER")
    if env and os.path.isfile(env):
        return env
    default = os.path.join(os.path.expanduser("~"), "tools", "livekit",
                           "livekit-server.exe" if os.name == "nt" else "livekit-server")
    if os.path.isfile(default):
        return default
    found = shutil.which("livekit-server")
    if found:
        return found
    sys.exit("livekit-server 를 찾지 못했습니다. server/README.md '로컬 LiveKit 서버' 1번대로 받거나, "
             "환경 변수 LIVEKIT_SERVER 에 경로를 넣으세요.")


def find_lan_ip() -> str:
    # 실제로 보내지는 않는다. 바깥으로 나가는 길에 쓰이는 내 주소만 알아낸다.
    s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    try:
        s.connect(("8.8.8.8", 80))
        return s.getsockname()[0]
    except OSError:
        return "127.0.0.1"
    finally:
        s.close()


def main() -> None:
    p = argparse.ArgumentParser(description="로컬 LiveKit 개발 서버 켜기")
    p.add_argument("--local", action="store_true", help="이 컴퓨터 안에서만 접속 (127.0.0.1)")
    p.add_argument("--room", default="touching-dev")
    p.add_argument("--hours", type=float, default=12)
    a = p.parse_args()

    exe = find_server()
    ip = "127.0.0.1" if a.local else find_lan_ip()
    url = f"ws://{ip}:7880"

    print("=" * 60)
    print(f" 서버 주소 (Unity 화면의 '서버 주소' 칸에 넣기): {url}")
    if not a.local:
        print(f" 이 컴퓨터에서는 ws://127.0.0.1:7880 도 됩니다")
        print(" 다른 노트북은 같은 Wi-Fi 에 연결해야 합니다")
    print(f" 방 이름: {a.room}  · 토큰 유효 {a.hours:g}시간")
    for ident in ("instructor", "student"):
        print(f"\n [{ident}] 토큰")
        print(make_token("devkey", "secret", a.room, ident, a.hours))
    print("=" * 60)
    print(" 서버를 켭니다. 끄려면 Ctrl+C\n", flush=True)

    cmd = [exe, "--dev"]
    if not a.local:
        cmd += ["--bind", "0.0.0.0", "--node-ip", ip]
    try:
        subprocess.run(cmd)
    except KeyboardInterrupt:
        pass
    print("\n서버를 껐습니다.")


if __name__ == "__main__":
    main()
