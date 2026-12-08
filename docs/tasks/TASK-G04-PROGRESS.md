# TASK-G04 진행 기록

- 작업 브랜치 `task/TASK-G04`. 브랜치 전환·push·배포·G05 작업 폴더 접근 없음.

## 결정

- 원장 `Apply`에서 회원별 플래그와 기존 체결 수를 모아 `Hash()`에 포함한다. 장중에는 업적을 확정하지 않고, 마감 때 VWAP 평가 결과로 판정한다. `contrarian`은 기준가의 90% 이하(임의 지정)와 정수 손익 양수로 판정한다. `returnBp`는 정수 절사되므로 손익이 실제로 양수이나 0bp로 보이는 경우도 포함한다.
- G01 참가 제외 규칙을 재사용하고, `priceLimit`만 체결 0건을 허용한다. `streak7`은 G02처럼 설정 시작일 이후 체결 1건 이상인 날짜만 보되, 연속 7일(임의 지정)이 ISO 주 경계를 넘는 것은 허용한다.
- 지정한 네 컬럼 스키마를 유지하면서, 같은 날짜의 수동 리셋을 구별하기 위해 `Round + EndedAtUtc`를 업적과 결과의 연결 키로 사용한다. 같은 날짜·시각이 이미 있으면 SQLite 정밀도에 맞춰 1틱씩(임의 지정) 보정한다. 전환 실패로 남은 생 세대의 임시 업적은 조회에서 숨기고, 재저장 때 기존 임시 결과와 함께 롤백 가능한 한 트랜잭션 안에서 교체한다. 최초 달성만 보존하고 탈퇴 시 같이 삭제한다.
- **지시서/기존 코드 차이**: 기존 `SeasonApiTests.cs`가 `/api/me/summary.lastRound`의 정확한 필드들을 고정해 두었다. 응답 추가 계약을 따라 기존 단언에 `newAchievements`만 추가했다. 화면의 로그인 관리자 메뉴 순서 단언도 `내 기록` 1개만 추가했고 다른 기대값은 바꾸지 않았다.
- 라운드 내 기록은 점수 합계가 같으면 마감 시각, 세대 ID 내림차순으로 선택한다(임의 지정). 30개의 고유 날짜를 최신순으로 표시한다. 그래프 치수·색과 목 기록 예시는 임의 지정이며 새 패키지는 사용하지 않았다.

## 검증

- `C:\Program Files\dotnet\dotnet.exe build HogaExchange.slnx -warnaserror`: 성공, 경고 0개·오류 0개.
- `C:\Program Files\dotnet\dotnet.exe test HogaExchange.slnx`: 최종 282개 통과, 실패·건너뜀 0 (Engine 103, Bots 14, Journal 34, Server 131). 첫 실행에서 기존 `RestartCancelsDormantDemoOrdersAndReplaysCancellationDeterministically` 1건 실패(열린 시연 주문 2건 기대, 0건 관측). 기존 코드를 바꾸지 않고 단독 및 전체 재실행에서 통과했다.
- `web/`에서 `$env:npm_config_script_shell=(Get-Command pwsh).Source; $env:NODE_OPTIONS='--no-experimental-webstorage'` 적용. `npm run lint` 경고 0, `npm run build` 성공(89 모듈, 기존 SignalR PURE 주석 경고 2건), `npx vitest run` 15파일 124개 통과.
- `git diff --check` 통과. REVIEW_GUIDE 기준 자체 점검: 비밀값 패턴, 신규 서버 `double`/`float`/`decimal`, 엔진·저널·G05 겹침 파일, 패키지/락파일 변경 0. 독립 2단계 리뷰는 병합 작업 범위로 남겼다.

- 리뷰 반영: 역발상 문구를 마감 평가 손익 기준으로 정정(서버 판정 변경 없음), 사용자 ID 변경·세션 만료 시 내 기록을 시장으로 초기화하고 회귀 테스트 1개 추가. 화면 lint 경고 0, build 성공(기존 SignalR 경고 2건), Vitest 15파일 125개 통과.

## 미검증 / 제안

- 실제 브라우저/실서버 연결, 운영 DB 마이그레이션·다운그레이드, 파일 시스템상의 실제 저널 이동 실패 재현, 부하 검증은 수행하지 않았다. 임시 SQLite에서 이전 시즌 스키마의 서버 시작·정방향 마이그레이션, 저장 실패·재시도와 생 세대의 업적 비노출은 테스트했다.
- 제안: 여러 번 수동 초기화하는 날에도 이미 닫은 결과 카드가 다시 표시되어야 한다면, 별도 계약에서 라운드 세대 식별자를 노출한 뒤 G03의 로컬 저장 키를 바꾸는 것을 검토한다. 이번 카드의 기존 날짜 단위 닫기 동작은 그대로 둔다.
