# TASK-014 진행

- 완료 1: 접속별 FIFO. 시장 루프에서 초기 캔들→체결→스냅샷→계좌를 복사하고 같은 루프 경계에서 접속 등록. 루프 밖 단일 송신자가 초기 묶음을 전송한 다음 해당 접속 큐의 공개·개인 변경을 보내므로 그룹 가입 경합에서 생길 누락·중복·추월이 없다. 느린 접속은 다른 접속과 주문을 막지 않는다. 큐가 넘치거나 전송에 실패하면 해당 접속만 종료한다.
- 다음: 4(봇 상태), 5(설명 인덱스).
- 막힌 것: 없음.
- 검증: `dotnet build HogaExchange.slnx -warnaserror --no-restore` 경고/오류 0; `dotnet test HogaExchange.slnx --no-build --filter 'FullyQualifiedName~SlowInitialHistory|FullyQualifiedName~HistoryIsSentOnly'` 서버 이력 회귀 2개 통과. 앞선 서버 전체 실행에서 54개 통과.

- 완료 2: Place/Cancel이 큐 진입 전에 세대를 읽고 실행 직전 재검사한다. 불일치는 저널에 닿기 전에 기존 HTTP 503 `ServiceUnavailable` 경로로 거부한다. 제안: 장 변경을 별도로 안내하려면 계약 작업에서 503 사유를 구분한다.
- 검증 2: `dotnet build HogaExchange.slnx -warnaserror --no-restore -m:1 -nr:false` 경고/오류 0; `dotnet test HogaExchange.slnx --no-build -m:1 --filter 'FullyQualifiedName~DailyReset|FullyQualifiedName~AdminReset'` 서버 초기화 회귀 3개 통과. 병렬 빌드가 MSB4166으로 중단돼 단일 노드로 전환했다.

- 완료 3: 기본 저널의 기존 보관명은 유지하고, 사용자 지정 저널의 보관명에는 원본 파일명 전체를 붙인다. 정확한 접두사와 유효한 타임스탬프만 삭제 후보로 삼는다. 제안: 기본 경로 외 아카이브도 운영 ZIP에 넣으려면 범위 밖인 AccountMarket의 백업 탐색을 같은 규칙으로 후속 변경한다.
- 검증 3: `dotnet build HogaExchange.slnx -warnaserror --no-restore -m:1 -nr:false` 경고/오류 0; `dotnet test HogaExchange.slnx --no-build -m:1 --filter 'FullyQualifiedName~ResetPrunesOnly|FullyQualifiedName~AdminReset|FullyQualifiedName~FailedJournalMove'` 서버 3개 통과.
