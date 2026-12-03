# TASK-014 진행

- 완료 1: 접속별 FIFO. 시장 루프에서 초기 캔들→체결→스냅샷→계좌를 복사하고 같은 루프 경계에서 접속 등록. 루프 밖 단일 송신자가 초기 묶음을 전송한 다음 해당 접속 큐의 공개·개인 변경을 보내므로 그룹 가입 경합에서 생길 누락·중복·추월이 없다. 느린 접속은 다른 접속과 주문을 막지 않는다. 큐가 넘치거나 전송에 실패하면 해당 접속만 종료한다.
- 다음: 2(초기화 세대 경계), 3(저널 보관), 4(봇 상태), 5(설명 인덱스).
- 막힌 것: 없음.
- 검증: `dotnet build HogaExchange.slnx -warnaserror --no-restore` 경고/오류 0; `dotnet test HogaExchange.slnx --no-build --filter 'FullyQualifiedName~SlowInitialHistory|FullyQualifiedName~HistoryIsSentOnly'` 서버 이력 회귀 2개 통과. 앞선 서버 전체 실행에서 54개 통과.
