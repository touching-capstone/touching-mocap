# tools — Python 도구

| 파일 | 하는 일 |
|---|---|
| `fake_mocap_server.py` | 가짜 mocap.py: 폰 없이 Unity 실시간 연결 시험 (`--drop 0.15`로 관절 빠짐 흉내) |
| `fake_phone.py` | 가짜 폰: 폰 없이 노트북 UDP 수신기 시험 (`--cams 1,2,3`, `--drop 0.1`). 설치할 것 없음 |
| `recording.py` | 폰 수신 녹화 파일(`.tmr`, #117) 읽기: `info`(요약) · `csv` · `npz`(numpy 필요) · `send`(UDP로 다시 보내기). 나머지는 설치할 것 없음 |
| `bodycheck_to_unity.py` | bodycheck 앱 JSON → Unity 클립 변환 |

필요: `pip install websockets numpy` (`fake_phone.py`는 필요 없음)
