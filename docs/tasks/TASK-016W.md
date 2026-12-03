# TASK-016W: 화면 소규모 P1 (날짜 경계 1분봉, 시장 초기화 표시)

- 브랜치: `task/TASK-016W` (기준 `dev/service`)
- 담당: 구현 에이전트 (Codex)
- 선행 문서: `AGENTS.md`, `REVIEW_GUIDE.md`, `docs/api/CONTRACT.md`(v0.5, 특히 `marketReset` 메시지와 `logicalTimeMs`), `docs/reviews/REVIEW-6.md`, `REVIEW-7A.md`, `REVIEW-7B.md`, `C:\Users\USER\dev\TEAM_HOGA.md`(npm 환경 함정)
- **수정 허용 경로**: `web/src/` 안에서 **`web/src/api/` 제외** 전부(컴포넌트, 화면 테스트), `docs/tasks/TASK-016W-PROGRESS.md`. `web/src/api/`는 TASK-015 소유라 수정 금지. 데이터가 더 필요하면 멈추고 제안.

## 할 일
1. **날짜가 바뀌거나 시장이 초기화될 때 1분봉이 이어 붙는 문제**: `marketReset`을 받거나 장 세대·날짜가 바뀌면 차트·체결 목록·내 주문 표시를 새 장 기준으로 초기화하고, 이전 장 데이터가 새 장 차트에 섞이지 않게 한다. 사용자에게 "시장이 초기화되었습니다(시각)" 같은 짧은 안내를 보여 준다.
2. 1분봉 시각축이 논리 시각 기준임을 차트에 작게 표시(배속 환경에서 혼동 방지). 문구는 한국어.
3. 리뷰 6·7의 화면 쪽 P2 중 이 범위에서 작게 고칠 수 있는 것이 있으면 목록으로 적고, 한두 개만 고친다(나머지는 기록).

## 테스트
- `marketReset` 수신 → 차트·체결·내 주문 초기화와 안내 표시
- 날짜 경계를 넘는 캔들 입력 → 이전 장 캔들이 섞이지 않음
- 기존 화면 테스트 81개 유지

## 완료 조건
1. `npm run lint`, `npm run test -- --run`, `npm run build` 통과(수 보고)
2. 수정 허용 경로 밖 변경 없음, git status 깨끗(node_modules/dist/.env 없음)
3. 의미 단위 커밋, push 안 함
