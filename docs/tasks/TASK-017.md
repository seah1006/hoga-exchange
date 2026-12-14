# TASK-017: 스냅샷 서버 연결과 복구 시간 측정

- 브랜치: `task/TASK-017` (기준: TASK-003C와 TASK-014가 병합된 `dev/service`)
- 담당: 구현 에이전트 (Codex)
- 선행: **TASK-003C, TASK-014 병합 후 시작**
- 선행 문서: `AGENTS.md`, `REVIEW_GUIDE.md`, `docs/tasks/TASK-003C.md`와 PROGRESS, `docs/tasks/TASK-014.md`와 PROGRESS, `docs/adr/0004-journal-format.md`, `docs/HANDOFF.md` 5·6장(운영 측정, 공개 서버 192MiB 제한), `deploy/DEPLOY.md`
- 수정 허용 경로: `src/Hoga.Server/`(시장 루프 복구 경로, 설정), `tests/Hoga.Server.Tests/`, `scripts/`(측정 스크립트), `deploy/`(설정 예시만), `docs/perf/`, `docs/tasks/TASK-017-PROGRESS.md`

## 할 일
1. 서버 시작·크래시 복구가 TASK-003C의 "최신 유효 스냅샷 + 꼬리 재생"을 쓰게 연결한다. 스냅샷 주기(명령 수)는 설정값(기본값 임의 지정, 이유 기록). 일일 초기화 시 이전 세대 스냅샷은 보관 저널과 같은 규칙으로 정리.
2. 엔진의 접수 주문 ID 이력이 하루 종일 커지는 문제: 세대(장) 단위로 이미 초기화되는지 확인하고, 아니라면 세대 경계에서만 비우도록(엔진 규칙 변경이 필요하면 멈추고 제안). 스냅샷 크기에 미치는 영향 측정.
3. 측정(Release, 이 PC): 봇 켬 10배속으로 저널 약 40만 명령을 만든 뒤 (a) 처음부터 재생 (b) 스냅샷 + 꼬리 재생의 복구 시간·최대 메모리·스냅샷 크기를 비교해 `docs/perf/RECOVERY.md`에 표로. 측정 환경과 한계(1/8 OCPU 공개 서버와 다름)를 적는다.
4. 공개 서버 설정 예시(`deploy/`)에 스냅샷 경로·주기를 추가하되 실제 서버 반영은 하지 않는다(배포는 집 PC).

## 완료 조건
1. `dotnet build HogaExchange.slnx -warnaserror`, `dotnet test HogaExchange.slnx` 통과(수 보고)
2. `docs/perf/RECOVERY.md` 측정 표
3. 크래시 복구 테스트: 스냅샷 경로와 전체 재생 경로의 상태 해시·이후 이벤트 일치
4. 의미 단위 커밋, push 안 함
