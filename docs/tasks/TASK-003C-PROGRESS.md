# TASK-003C 진행

- 1단계: 옵션을 명시하면 v2 헤더를 사용하고, 기존 호출은 MarketGeneration이 있는 v1도 계속 읽고 쓴다. 기존 골든 보존. 새 옵션·세대 골든 및 헤더 거부 검증 추가.
- 검증: `dotnet test tests/Hoga.Journal.Tests --nologo` 기존 34개, `--filter FullyQualifiedName~HeaderOptionsTests` 추가 5개 통과.
- 2단계: 엔진 상태 해시·전체 필드 왕복 및 불변식 검증. `dotnet test tests/Hoga.Engine.Tests --filter FullyQualifiedName~StateImportTests --nologo` 16개 통과.
- 3단계: 저널 flush 후 묶음·체크섬 포함 원자 저장, Windows 동일 순번 교체와 스냅샷 IO 격리. `dotnet test tests/Hoga.Journal.Tests --nologo --no-restore` 41개 통과.
- 4단계: 최신부터 체크섬·헤더·누적 접두부 및 설정/상태 검증, 엔진 꼬리 실패 시 후보 폐기. 저널 자체 손상 예외 유지. `dotnet test tests/Hoga.Journal.Tests --nologo --no-restore` 53개 통과.
- 5단계: 10,000명령 직접 처리·전체 재생·단일가 진행 중 seq 9864의 스냅샷+꼬리 136건 및 다음 명령 이벤트/해시 일치. `--filter FullyQualifiedName~SnapshotReplayCrossCheckTests --logger 'console;verbosity=detailed'` 실측 단일가 종료 911회. ADR 0004 갱신.
- 완료 조건: `dotnet build HogaExchange.slnx -warnaserror` 경고·오류 0; `dotnet test HogaExchange.slnx` 엔진 119, 저널 54, 봇 14, 서버 53 (총 240, 실패·건너뜀 0). 엔진 전체 금지 API 패턴 0, 엔진 변경 파일 `MatchingEngine.State.cs`뿐. 서버 미수정, 허용 경로 준수, 테스트 임시 폴더 정리, push 없음.
- 후속: TASK-017 서버 연결 시 스냅샷 보존·고아 임시 파일 정책과 큰 저널의 반복 스캔 비용을 운영 기준으로 검토한다.
