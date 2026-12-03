# TASK-003C: 스냅샷과 저널 헤더 엔진 옵션 (dev/service 기준 재구현)

- 브랜치: `task/TASK-003C` (기준 `dev/service`)
- 담당: 구현 에이전트 (Codex)
- 선행 문서: `AGENTS.md`(엔진 규칙), `REVIEW_GUIDE.md`, `docs/tasks/TASK-003.md`(3·4·5장), `docs/adr/0004-journal-format.md`, `docs/reviews/REVIEW-4.md` 5번
- **참고 자료(읽기만)**: 학교 PC의 옛 구현 `task/TASK-003B` 브랜치(로컬, 커밋 `7bbcfc1`, worktree `C:\Users\USER\dev\hoga-003b`)와 그 리뷰 두 개 `C:\Users\USER\dev\hoga-notes\lab-pc-2026-11-25\REVIEW-003B-stage1-sonnet.md`, `REVIEW-003B-stage2-astra.md`. 옛 구현은 옛 main 기준이라 그대로 병합하지 말고, 설계와 테스트 아이디어를 가져와 현재 저널(헤더에 `MarketGeneration` 등 추가됨) 위에 다시 만든다.
- **수정 허용 경로**: `src/Hoga.Journal/`, `src/Hoga.Engine/MatchingEngine.State.cs`(새 파일, 상태 내보내기·불러오기 API만), `tests/Hoga.Journal.Tests/`, `tests/Hoga.Engine.Tests/`(새 파일), `docs/adr/0004-journal-format.md`, `docs/tasks/TASK-003C-PROGRESS.md`. **서버(`src/Hoga.Server`)는 수정 금지**(서버 연결은 TASK-017). 엔진의 매칭·단일가·VI 로직은 바꾸지 않는다.

## 할 일
1. 저널 헤더에 엔진 옵션(`ViEnabled`, `IsKospi200`, `RandomSeed`)을 넣는다. 현재 헤더 형식(버전·`MarketGeneration` 포함)과의 하위 호환: 옵션이 없는 기존 저널은 기본 옵션으로 읽는다. 모르는 상위 버전은 명확한 예외. 기존 골든 파일은 유지하고 새 골든을 추가(정확한 바이트 + 엔진 직접 처리와 교차 검증 + 고정 해시).
2. 엔진 `ExportState()` / `ImportState()`: 엔진의 모든 private 상태(접속·단일가 호가창과 FIFO 순번, 단계, 동적·정적 참조가격, VI 정보와 실제 종료 시각, 난수 상태, 접수 ID 이력, 마지막 순번, 설정). 옛 리뷰 P1 반영: **ImportState는 불변식을 깨는 상태를 거부**(접속 단계 교차 호가창, 중복 순번·ID, 음수·0 수량, 단계와 VI 정보 불일치, 정의되지 않은 enum), 불러온 뒤 상태 해시가 저장된 해시와 같아야 한다.
3. 스냅샷 파일(옵션: N개 명령마다): 임시 파일에 쓰고 flush 후 원자적 교체(Windows 기존 파일 덮어쓰기 포함). 옛 리뷰 P1 반영: **스냅샷을 특정 저널에 묶는다**(저널 헤더 해시와 해당 seq 줄 체크섬을 스냅샷에 기록하고 복구 때 대조. 다른 저널·다른 세대의 스냅샷은 채택하지 않음). 스냅샷 저장 IO 실패는 저널 기록·엔진 처리를 실패로 만들지 않는다(경고로 보고).
4. 복구: 최신 유효 스냅샷 + 이후 저널 재생. 스냅샷 손상·불일치·**꼬리 재생 중 예외**면 이전 스냅샷 또는 처음부터 재생으로 폴백하고 이유를 결과에 남긴다. 조용히 틀린 상태로 복구하는 경로가 없어야 한다.
5. ADR 0004에 헤더 옵션, 스냅샷 형식, 묶음 규칙, 폴백 순서를 기록.

## 테스트
- 옛 리뷰가 빠졌다고 지적한 경로 전부: ImportState 거부 사례, 같은 seq 스냅샷 덮어쓰기, 옵션 없는 기존 저널에서의 스냅샷 복구, 다른 저널 스냅샷 거부, 꼬리 재생 예외 폴백, 스냅샷 저장 IO 실패
- 무작위 명령(시각 점프로 단일가 종료 포함) 1만 개: 처음부터 재생 = 스냅샷 + 꼬리 재생(해시와 이후 이벤트), 단일가 진행 중 스냅샷 포함. 단일가 종료 횟수 보고
- 기존 저널·엔진 테스트 전부 통과

## 완료 조건
1. `dotnet build HogaExchange.slnx -warnaserror`, `dotnet test HogaExchange.slnx` 통과(프로젝트별 수)
2. 엔진 금지 API 0건, 엔진 변경은 `MatchingEngine.State.cs`뿐
3. 수정 허용 경로 밖 변경 없음, 테스트 임시 파일 정리, 의미 단위 커밋, push 안 함
