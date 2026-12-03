# TASK-003C 진행

- 1단계: 옵션을 명시하면 v2 헤더를 사용하고, 기존 호출은 MarketGeneration이 있는 v1도 계속 읽고 쓴다. 기존 골든 보존. 새 옵션·세대 골든 및 헤더 거부 검증 추가.
- 검증: `dotnet test tests/Hoga.Journal.Tests --nologo` 기존 34개, `--filter FullyQualifiedName~HeaderOptionsTests` 추가 5개 통과.
- 다음: 상태 API, 저널에 묶인 스냅샷, 복구·폴백, 전체 검증.
- 2단계: 엔진 상태 해시·전체 필드 왕복 및 불변식 검증. `dotnet test tests/Hoga.Engine.Tests --filter FullyQualifiedName~StateImportTests --nologo` 16개 통과.
- 3단계: 저널 flush 후 묶음·체크섬 포함 원자 저장, Windows 동일 순번 교체와 스냅샷 IO 격리. `dotnet test tests/Hoga.Journal.Tests --nologo --no-restore` 41개 통과.
- 4단계: 최신부터 체크섬·헤더·누적 접두부 및 설정/상태 검증, 엔진 꼬리 실패 시 후보 폐기. 저널 자체 손상 예외 유지. `dotnet test tests/Hoga.Journal.Tests --nologo --no-restore` 53개 통과.
