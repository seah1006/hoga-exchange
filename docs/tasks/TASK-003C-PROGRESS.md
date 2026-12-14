# TASK-003C 진행

- 1단계: 옵션을 명시하면 v2 헤더를 사용하고, 기존 호출은 MarketGeneration이 있는 v1도 계속 읽고 쓴다. 기존 골든 보존. 새 옵션·세대 골든 및 헤더 거부 검증 추가.
- 검증: `dotnet test tests/Hoga.Journal.Tests --nologo` 기존 34개, `--filter FullyQualifiedName~HeaderOptionsTests` 추가 5개 통과.
- 2단계: 엔진 상태 해시·전체 필드 왕복 및 불변식 검증. `dotnet test tests/Hoga.Engine.Tests --filter FullyQualifiedName~StateImportTests --nologo` 16개 통과.
- 3단계: 저널 flush 후 묶음·체크섬 포함 원자 저장, Windows 동일 순번 교체와 스냅샷 IO 격리. `dotnet test tests/Hoga.Journal.Tests --nologo --no-restore` 41개 통과.
- 4단계: 최신부터 체크섬·헤더·누적 접두부 및 설정/상태 검증, 엔진 꼬리 실패 시 후보 폐기. 저널 자체 손상 예외 유지. `dotnet test tests/Hoga.Journal.Tests --nologo --no-restore` 53개 통과.
- 5단계: 10,000명령 직접 처리·전체 재생·단일가 진행 중 seq 9864의 스냅샷+꼬리 136건 및 다음 명령 이벤트/해시 일치. `--filter FullyQualifiedName~SnapshotReplayCrossCheckTests --logger 'console;verbosity=detailed'` 실측 단일가 종료 911회. ADR 0004 갱신.
- 완료 조건: `dotnet build HogaExchange.slnx -warnaserror` 경고·오류 0; `dotnet test HogaExchange.slnx` 엔진 119, 저널 54, 봇 14, 서버 53 (총 240, 실패·건너뜀 0). 엔진 전체 금지 API 패턴 0, 엔진 변경 파일 `MatchingEngine.State.cs`뿐. 서버 미수정, 허용 경로 준수, 테스트 임시 폴더 정리, push 없음.
- 후속: TASK-017 서버 연결 시 스냅샷 보존·고아 임시 파일 정책과 큰 저널의 반복 스캔 비용을 운영 기준으로 검토한다.

## REVIEW-11 테스트 보강
- 추가: `SnapshotTruncationTests.cs` 3건. 스냅샷 seq 3보다 짧은 seq 2 저널에서 앞선 후보 거부 후 이전 seq 2 또는 전체 재생 선택, 경고 1건·관찰 순번·전체 재생 해시 일치. 같은 헤더/접두부를 보존해 seq 3을 다른 명령으로 다시 쓰면 checkpoint mismatch 경고 1건으로 거부하고 처음부터 재생, 전체 재생 해시 일치 및 원래 스냅샷 해시와 다름 확인.
- 추가: `StateImportRejectionTests.cs` 23건. 규칙 ID, 이력 개수 초과, 공백/null 이력 ID, 주문 순번 0/최종 순번 초과, 가격 하한 미만/상한 초과, null 해시, 기준가 0, null 옵션/이력/주문 목록, 음수 최종 순번, 진단 카운터 초과, null 주문/주문 ID, 단일가 seq<2, VI 발동시각 넘침 경계, VI 규칙/표시가격/정적 참조 불일치, VI 참조가격 범위 위반을 각각 거부 확인. null 해시는 해시 거부, 나머지는 해당 유효성 검증의 오류 메시지를 확인해 최종 해시 불일치에 의한 우연한 통과 방지. 테스트의 샘플 ID·가격·순번·시드는 임의 지정.
- 검증: `dotnet build HogaExchange.slnx -warnaserror` 통과(경고 0, 오류 0). `dotnet test HogaExchange.slnx --no-build` 실행 결과 엔진 142/142, 저널 57/57, 봇 14/14, 서버 43/53(실패 10), 총 256 통과/10 실패/건너뜀 0. 추가 26건은 전부 통과.
- [blocked] 전체 테스트 통과 미달: 서버의 `NonCancellationBroadcastFailureDoesNotStopMarket`, `Review8BundleAloneRestoresStateAndLedgerHashesAndSession`, `Review8PartialAuctionFillSettlesOnlyExecutedQuantity`, `MemberOwnershipHoldsPriceImprovementReplayRankingsAndWithdrawal`, `FailedJournalMoveCancelsResetAndPreservesWritableMarket`, `MemberAndBotSettlementSurvivesActualHostRestartWithOriginalRoundAssets`, `Review8SqliteWriteLockTimesOutWithoutCorruptingRoundAndAuditsExpire`, `HistoryIsSentOnlyToNewClientInCandleTradeSnapshotOrder`, `AdminResetArchivesAndPublishesEmptyMarketInOrder`, `DailyResetUsesSeoulWallClockAndRunsOnlyOnce`가 예상 OK/403 대신 Unauthorized/401로 실패했다. 사용자 지시에 따라 코드 수정·추가 원인 조사·재실행 없이 중단. 메인 에이전트의 서버 검증 환경 확인 필요.
- 변경 범위: 새 테스트 파일 2개와 이 PROGRESS만 변경. 제품 코드 변경 및 push 없음. 다음 작업: 메인에서 서버 테스트 실패 확인 후 전체 검증 재개 여부 결정.
