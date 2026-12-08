# TASK-G01 진행 기록

## 결정과 구현

- `AccountLedger.Apply`에서 시장 전체 `Trade`를 창에 한 번씩 공급한다. 연속매매는 명령 시각, 단일가는 `AuctionCompleted.AtMs`를 쓴다. 처리와 저널 재생이 같은 경로를 타고 라운드 교체 시 새 원장과 함께 창도 초기화된다. 단점은 계좌 원장이 봇끼리의 체결을 포함한 시장 전체 체결도 알게 된다는 점이다.
- 창은 최대 관측 시각을 기준으로 최근 10분(임의 지정)만 연결 리스트에 유지한다. 시각 순서대로 넣되 늦게 전달된 이전 시각 체결도 경계 안이면 정렬해 보관한다. 마감 VWAP는 양쪽 시각 경계를 포함하며 `Int128`으로 합산하고 정수 나눗셈한다. 해당 구간에 체결이 없으면 엔진의 최근 체결가 또는 초기 기준가를 쓴다(대체 규칙은 임의 지정).
- 회원별 체결 수는 200건 최근 내역과 별개로 `Settle`에서 세고 원장 해시에 포함한다. 고정 원장 해시 기대값은 찾지 못했고 기존 테스트 및 기대값을 변경하지 않았다.
- 저장 순위는 마감 VWAP로 재평가한다. 실시간 랭킹은 기존 최근 체결가 기준이다. 체결한 비시연 회원만 기본 점수와 순위 보너스의 대상이며, 보너스는 저장 순서를 유지하면서 비대상자를 건너뛴다. 시연 여부는 가상 참가자 접두사와 `Member.IsDemo`를 함께 확인하며 DB 값은 닉네임과 한 쿼리에서 가져온다. 0~100 기본 점수와 5명 이상일 때 15·10·5 보너스는 임의 지정값이다.
- SQLite `RoundEntry`에 체결 수·기본 점수·보너스를, `Rounds`에 평가 가격을 저장한다. 기존 랭킹 API 응답 JSON과 엔진·저널은 바꾸지 않았다.

## 실행 및 실제 결과

- `& 'C:\Program Files\dotnet\dotnet.exe' build HogaExchange.slnx -warnaserror`: 변경 전·구현 직후·최종 모두 성공. 최종 경고 0개, 오류 0개(12.93초).
- `& 'C:\Program Files\dotnet\dotnet.exe' test HogaExchange.slnx --filter 'FullyQualifiedName~RoundScoringTests|FullyQualifiedName~ClosingPriceWindowTests|FullyQualifiedName~RoundLedgerTests|FullyQualifiedName~DailyClosePersists|FullyQualifiedName~ServerMigratesExisting'`: 신규 서버 테스트 19개 통과. 나머지 3개 프로젝트에는 해당 필터와 일치하는 테스트가 없었다.
- `& 'C:\Program Files\dotnet\dotnet.exe' test HogaExchange.slnx`: 전체 237개 통과, 실패·건너뜀 0개. Engine 103, Bots 14, Journal 34, Server 86(기존 67 + 신규 19).
- 일일 마감 통합 테스트는 최근 체결가 10,400원에도 VWAP 10,133원으로 저장되는 것, 크래시 전후 해시 일치, 정상 회원 체결 2건·기본 20점, 두 시연 유형과 미체결 계정의 점수 0점을 확인했다. 숫자는 테스트용 임의 지정값이다. 이전 마이그레이션까지만 적용하고 기존 행을 추가한 DB로 서버가 기동했고, 새 필드 4개가 모두 0으로 읽혔으며 랭킹 응답 필드는 유지됐다.
- `git diff --stat dev/game...HEAD`, `git diff --check dev/game...HEAD`, `git diff --exit-code dev/game...HEAD -- src/Hoga.Engine src/Hoga.Journal web/`: 허용 경로만 수정, 공백 오류 없음, 엔진·저널·웹 변경 없음. 추가된 C#에서 `double`·`float`·`decimal` 및 점검 패턴과 일치하는 비밀값 형태는 없었다.
- 구현 `ae68822`, 테스트 `ec5101a`를 로컬에 커밋했다. 브랜치 전환·push·배포·공개 서버 접근은 하지 않았다.

## 미검증 및 제안

- `Down` SQL은 구현했으나 역마이그레이션은 실행하지 않았다. 공개 DB, 웹 화면, 웨이브 1 병합 뒤 조합은 이 작업에서 검증하지 않았다.
- 제안: 메인이 계약 문서와 후속 화면을 수정할 때 실시간 랭킹은 최근 체결가, 확정 순위는 마감 10분 VWAP라고 안내한다. 두 순위가 다를 수 있다는 점을 설명할 수 있지만 안내 문구가 추가된다.

- 리뷰 반영 (d98ffb5): 탈퇴 회원은 마감 점수·보너스·참가자 집계에서 제외하고, 성공한 저장 시도를 기준으로 잔고와 VWAP를 맞추는 이유를 주석에 기록했다. SQLite 일일 마감 신규 2개(자격자 4명은 보너스 없음, 5명은 15·10·5) 통과, 전체 build -warnaserror 경고·오류 0개 및 test 239개(Engine 103, Bots 14, Journal 34, Server 88) 통과, 실패·건너뜀 0개.
