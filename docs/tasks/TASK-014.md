# TASK-014: 서버 시장 루프 안정화 (리뷰 P1 묶음)

- 브랜치: `task/TASK-014` (기준 `dev/service`)
- 담당: 구현 에이전트 (Codex)
- 선행 문서: `AGENTS.md`, `REVIEW_GUIDE.md`, `docs/HANDOFF.md`, `docs/api/CONTRACT.md`(v0.5), `docs/reviews/REVIEW-5.md`, `REVIEW-6.md`, `REVIEW-7A.md`, `REVIEW-7B.md`
- **수정 허용 경로**: `src/Hoga.Server/MarketLoop.cs`, `src/Hoga.Server/LiveBots.cs`, `src/Hoga.Server/MarketProjection.cs`, `src/Hoga.Server/MarketHub.cs`, `tests/Hoga.Server.Tests/`(새 파일 권장), `docs/tasks/TASK-014-PROGRESS.md`. 그 밖은 수정 금지(특히 `Program.cs`, `Accounts/MarketEndpoints.cs`는 TASK-015 소유, `src/Hoga.Journal`·엔진은 TASK-003C 소유). 꼭 필요하면 멈추고 보고에 "제안"으로.

## 목표
리뷰가 미뤄 둔 서버 루프 문제 다섯 가지를 고친다. 동작 계약(CONTRACT v0.5)은 바꾸지 않는다.

## 할 일
1. **접속 이력 전송이 루프를 잡는 문제** (`MarketLoop.Subscribe`, 현재 루프 안에서 접속당 최대 1초 동안 캔들·체결·스냅샷을 순서대로 전송): 루프 안에서는 보낼 데이터(캔들·체결·스냅샷·계좌 보기)를 **복사만** 하고, 실제 전송은 루프 밖에서 한다. 단, 기존 보장("초기 상태가 이후 변경 방송에 추월당하지 않음")은 유지해야 한다. 방법(예: 접속별 순서 보장 큐, 그룹 가입 시점과 시퀀스 번호로 중복·누락 제거)을 고르고 이유를 PROGRESS에 쓴다. 느린 접속자 하나가 다른 접속자와 주문 처리를 지연시키지 않음을 테스트로 보인다.
2. **정기 초기화 경계의 큐 주문** (REVIEW-7B M2): 초기화 전에 큐에 들어온 주문이 새 장(세대)에 적용되지 않게 한다. 세대가 바뀐 뒤 처리되는 이전 세대 명령은 명확한 거부로 돌려준다(계약의 기존 실패 형식 안에서. 새 사유가 필요하면 제안).
3. **보관 저널 정리 범위** (REVIEW-7B L1): 이전 저널 보관 개수 정리가 디렉터리 전체가 아니라 이 시장이 만든 보관 파일 이름 패턴만 대상으로 하게 한다.
4. **재시작 시 시나리오·봇 상태 복원**: 재시작(크래시 복구 포함) 뒤 진행 중이던 시나리오와 봇 내부 상태(`LiveBots`의 발동 여부·만료 시각 등)가 사라지는 문제. 저널 재생만으로 복원할 수 있으면 그 방법을, 아니면 최소한의 상태 파일(원자적 쓰기)을 쓰되 저널 형식은 바꾸지 않는다. 복원 전후 같은 시나리오 진행을 테스트로 보인다.
5. **오래된 주문 설명 조회의 저널 재탐색** (`ExplainOrder`가 만료 주문 판정을 위해 저널을 처음부터 다시 읽음): 루프가 이미 아는 정보(현재 세대의 접수 ID 목록 등)나 작은 색인으로 대체해, 큰 저널에서도 조회가 저널 크기에 비례하지 않게 한다. 결과 의미는 그대로.

## 테스트
- 위 1~5 각각 회귀 테스트(가짜 시계·가짜 허브 활용, 기존 테스트 패턴 따르기)
- 기존 서버 테스트 53개 전부 통과 유지

## 완료 조건
1. `dotnet build HogaExchange.slnx -warnaserror` 성공
2. `dotnet test HogaExchange.slnx` 통과(프로젝트별 수 보고)
3. 수정 허용 경로 밖 변경 없음(`git diff --stat dev/service...HEAD`)
4. 의미 단위 커밋, push 안 함
