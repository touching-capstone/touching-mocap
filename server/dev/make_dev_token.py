"""로컬 LiveKit 개발 서버(`livekit-server --dev`)용 테스트 입장권(토큰) 만들기.

실제 서비스 토큰은 앱 서버(Spring Boot, #34)가 발급한다. 이 스크립트는 그 전까지 쓰는 개발용이다.
기본 키 devkey/secret 은 `--dev` 모드가 쓰는 공개된 자리표시 값이다 (비밀 아님).
LiveKit Cloud 등 진짜 키는 환경 변수로만 넘기고 커밋하지 않는다:
    LIVEKIT_API_KEY, LIVEKIT_API_SECRET

사용:
    python server/dev/make_dev_token.py                 # 참가자 2명(instructor, student) 토큰 출력
    python server/dev/make_dev_token.py --identity me   # 한 명만
    python server/dev/make_dev_token.py --room test --hours 24

추가 설치 없이 Python 표준 라이브러리만 쓴다.
"""
import argparse
import base64
import hashlib
import hmac
import json
import os
import time


def _b64(data: bytes) -> str:
    return base64.urlsafe_b64encode(data).rstrip(b"=").decode()


def make_token(api_key: str, api_secret: str, room: str, identity: str, hours: float) -> str:
    now = int(time.time())
    header = {"alg": "HS256", "typ": "JWT"}
    claims = {
        "iss": api_key,
        "sub": identity,
        "name": identity,
        "nbf": now - 10,
        "exp": now + int(hours * 3600),
        "video": {
            "room": room,
            "roomJoin": True,
            "canPublish": True,
            "canSubscribe": True,
            "canPublishData": True,
        },
    }
    signing_input = _b64(json.dumps(header, separators=(",", ":")).encode()) + "." + \
        _b64(json.dumps(claims, separators=(",", ":")).encode())
    sig = hmac.new(api_secret.encode(), signing_input.encode(), hashlib.sha256).digest()
    return signing_input + "." + _b64(sig)


def main() -> None:
    p = argparse.ArgumentParser(description="로컬 LiveKit 개발용 토큰")
    p.add_argument("--room", default="touching-dev")
    p.add_argument("--identity", action="append", help="참가자 이름 (여러 번 가능). 기본: instructor, student")
    p.add_argument("--hours", type=float, default=12)
    p.add_argument("--url", default="ws://127.0.0.1:7880")
    a = p.parse_args()

    key = os.environ.get("LIVEKIT_API_KEY", "devkey")
    secret = os.environ.get("LIVEKIT_API_SECRET", "secret")
    identities = a.identity or ["instructor", "student"]

    print(f"서버 주소: {a.url}")
    print(f"방 이름:   {a.room}   (유효 {a.hours:g}시간)")
    for ident in identities:
        print(f"\n[{ident}]")
        print(make_token(key, secret, a.room, ident, a.hours))


if __name__ == "__main__":
    main()
