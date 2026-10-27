---
description: 변경 사항을 점검(check + smoke)하고 결과를 요약
---
저장소 루트에서 `npm run check`와 `npm run smoke`를 순서대로 실행해.
실패하면 원인을 찾아 고치고 다시 실행해서 둘 다 통과시켜.
`shared/schema`가 바뀌었다면 보내는 쪽(apps/web)과 받는 쪽(server/hub, server/engine)이 같이 맞춰졌는지도 확인해.
마지막에 무엇을 확인했고 무엇을 고쳤는지 3줄 이내로 요약해.
