# TASK-G03: 호가전쟁 화면 1단계 (브랜딩·시즌 탭·어제 결과 카드·남은 시간)

- 브랜치: `task/TASK-G03` (기준 `dev/game` `f605e73`), 작업 폴더 `C:\Users\my\dev\hoga-exchange-g03` (git worktree)
- 담당: 구현 에이전트 (Codex)
- 선행 문서: `AGENTS.md`, `REVIEW_GUIDE.md`, `docs/game/GAME_DESIGN.md`(1·2·5·8·9장), `docs/tasks/TASK-G02.md`(API 형식, **서버는 다른 에이전트가 동시에 구현 중**), `docs/api/CONTRACT.md`
- 배경: 사용자 지시(2026-12-09)로 웨이브 1(TASK-016W 화면) 병합 전에 진행. 충돌은 G00에서 메인이 정리한다.

## 수정 허용 경로
- `web/` 아래 전부 (`web/src/**`, `web/index.html`). 새 파일 권장: `web/src/Season.tsx`, `web/src/Season.css`, `web/src/LastRoundCard.tsx`, `web/src/tiers.ts`, `web/src/roundClock.ts`와 각 테스트
- `docs/tasks/TASK-G03-PROGRESS.md`

**수정 금지**: `src/`, `tests/`, `docs/api/CONTRACT.md`(메인이 G02와 맞춰 고친다). 서버 응답이 필요하면 `TASK-G02.md`의 형식을 그대로 따른다.

## 할 일 (GAME_DESIGN 8장 1단계)

1. **브랜딩**: 제목 "호가 거래소" → "호가전쟁", 윗줄 문구 "주식 투자 경쟁 게임 · …"(서버/목 데이터 표시는 유지), `index.html` `<title>`. 메뉴 순서: 시장 → 라운드 순위(기존 "랭킹") → 시즌 → 규칙 연구소(기존 "실험 화면", 맨 뒤) → 관리자 메뉴. 화면 내부 기능은 그대로.
2. **등급 배지**: 로그인하면 헤더 닉네임 옆에 내 등급(`/api/me/summary`의 `tier`). 등급 코드→이름은 `tiers.ts` 한곳: `coin` 동전주, `small` 소형주, `mid` 중형주, `large` 대형주, `blueChip` 우량주, `leader` 대장주. 모르는 코드는 코드 그대로 표시. 요약을 못 받으면 배지만 숨긴다(오류로 화면을 막지 않음).
3. **라운드 남은 시간**: 시장 화면 시세 요약에 "라운드 종료까지 HH:MM:SS". 다음 서울 시각 05:00 기준(서버 기본 `DailyResetLocalTime`, 임의 지정으로 05:00 고정). 서울은 UTC+9 고정이라 `Date.now()`와 +9시간 계산으로 충분(라이브러리 추가 금지). 1초마다 갱신, 언마운트 시 타이머 정리. 계산 함수는 `roundClock.ts` 순수 함수로 테스트.
4. **라운드 순위 예상 점수**: 기존 순위 표에 "라운드 점수" 열 = `roundPoints + rankBonus`(보너스가 있으면 `+15` 같이 표시). 현재 라운드는 "예상", 지난 라운드는 확정. 필드가 없으면(구 서버) 열을 숨긴다.
5. **시즌 탭** (`Season.tsx`): `GET /api/seasons/current` 순위표(순위·닉네임·시즌 점수·참가 라운드·등급) 상위 50, 내 시즌 점수·등급·다음 등급까지 남은 점수(`nextTierAt - points`, 최고 등급이면 "최고 등급"), 시즌 기간(`startsRound`~`endsRound`)과 시즌 종료까지 남은 날·시간(끝 라운드 다음 날 05:00). `GET /api/seasons`로 지난 시즌 선택 → `GET /api/seasons/{season}`. 빈 시즌이면 "아직 이번 시즌 기록이 없습니다 · 체결 1건 이상이면 라운드 점수를 받습니다". 404·오류는 기존 순위 패널과 같은 방식으로 표시. 등급 기준표(0~49 … 430+)를 접을 수 있게 아래에.
6. **어제 결과 카드** (`LastRoundCard.tsx`): 로그인 상태에서 `/api/me/summary.lastRound`가 있고 아직 안 본 라운드면 시장 화면 위에 한 번 띄운다: 라운드 날짜, 순위, 수익률, 라운드 점수(+보너스), 등급 변화(`tierBefore → tierAfter`, 같으면 유지). "닫기" 누르면 `localStorage` `hoga.lastRoundSeen.{닉네임 대신 user.id}` = round 저장, 다시 안 뜸. `localStorage` 접근 실패(사파리 사생활 모드 등)면 이번 세션 동안만 기억.
7. **데이터 계층**: `api/contract.ts`에 타입(`Season`, `SeasonEntry`, `MySummary`, `Tier`), `MemberSource`에 선택적 메서드 `getSeason?(season?)`, `getSeasons?()`, `getMySummary?()` (선택적이라 기존 목·테스트 깨지지 않게). `serverMarketSource.ts`에 구현(기존 fetch·오류 처리 재사용, 401이면 `getMySummary`는 null). `mockMemberSource.ts`에 그럴듯한 목 데이터(목 모드에서도 시즌 탭이 보이게). 랭킹 타입에 `roundPoints?`, `rankBonus?` 추가.
8. 접근성: 탭 버튼 `aria-pressed` 유지, 카드 `role="dialog"` 또는 `region` + 제목, 표는 `<table>` 헤더 셀. 기존 스타일 변수 재사용, 다크/라이트 기존 방식 따름.

## 테스트 (vitest, 기존 패턴)
- `roundClock`: 04:59:59 KST → 1초, 05:00:00 → 24시간, 자정 넘김, 시즌 종료 남은 시간
- `tiers`: 코드→이름, 모르는 코드
- 시즌 탭: 순위표 렌더, 내 정보·다음 등급까지 남은 점수, 최고 등급 문구, 지난 시즌 선택, 빈 시즌 문구, 오류 표시
- 어제 결과 카드: 처음엔 보이고 닫으면 저장돼 재마운트해도 안 보임, 다른 라운드면 다시 보임, 로그아웃이면 안 보임, `lastRound` null이면 안 보임
- 헤더: 제목 "호가전쟁", 메뉴 순서와 "규칙 연구소", 등급 배지
- 순위 표 라운드 점수 열(필드 있을 때/없을 때)
- 서버 소스: 새 메서드의 URL·401→null·404 처리
- 기존 화면 테스트 87개 전부 통과 유지(문구가 바뀌어 깨지는 기존 단언은 새 문구로 고치고 PROGRESS에 목록)

## 완료 조건 (`web/`에서, 먼저 `$env:npm_config_script_shell=(Get-Command pwsh).Source; $env:NODE_OPTIONS='--no-experimental-webstorage'`)
1. `npm run lint` 경고 0, `npm run build` 성공, `npx vitest run` 전부 통과(수 보고)
2. `git diff --stat dev/game...HEAD`가 허용 경로 안
3. 새 의존성 추가 0
4. 의미 단위 커밋(`feat:`/`test:`/`docs:` + 한국어), **push 안 함**
5. `docs/tasks/TASK-G03-PROGRESS.md`: 결정, 실행 명령과 실제 출력 요약, 바꾼 기존 단언 목록, 미검증 항목(실서버 연동은 G02 병합 뒤 메인이 확인), 제안
