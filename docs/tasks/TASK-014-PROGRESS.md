# TASK-014 진행

- 완료 1: 접속별 FIFO. 시장 루프에서 초기 캔들→체결→스냅샷→계좌를 복사하고 같은 루프 경계에서 접속 등록. 루프 밖 단일 송신자가 초기 묶음을 전송한 다음 해당 접속 큐의 공개·개인 변경을 보내므로 그룹 가입 경합에서 생길 누락·중복·추월이 없다. 느린 접속은 다른 접속과 주문을 막지 않는다. 큐가 넘치거나 전송에 실패하면 해당 접속만 종료한다.
- 다음: 메인 에이전트 리뷰.
- 미완료: 없음.
- 검증: `dotnet build HogaExchange.slnx -warnaserror --no-restore` 경고/오류 0; `dotnet test HogaExchange.slnx --no-build --filter 'FullyQualifiedName~SlowInitialHistory|FullyQualifiedName~HistoryIsSentOnly'` 서버 이력 회귀 2개 통과. 앞선 서버 전체 실행에서 54개 통과.

- 완료 2: Place/Cancel이 큐 진입 전에 세대를 읽고 실행 직전 재검사한다. 불일치는 저널에 닿기 전에 기존 HTTP 503 `ServiceUnavailable` 경로로 거부한다. 제안: 장 변경을 별도로 안내하려면 계약 작업에서 503 사유를 구분한다.
- 검증 2: `dotnet build HogaExchange.slnx -warnaserror --no-restore -m:1 -nr:false` 경고/오류 0; `dotnet test HogaExchange.slnx --no-build -m:1 --filter 'FullyQualifiedName~DailyReset|FullyQualifiedName~AdminReset'` 서버 초기화 회귀 3개 통과. 병렬 빌드가 MSB4166으로 중단돼 단일 노드로 전환했다.

- 완료 3: 기본 저널의 기존 보관명은 유지하고, 사용자 지정 저널의 보관명에는 원본 파일명 전체를 붙인다. 정확한 접두사와 유효한 타임스탬프만 삭제 후보로 삼는다. 제안: 기본 경로 외 아카이브도 운영 ZIP에 넣으려면 범위 밖인 AccountMarket의 백업 탐색을 같은 규칙으로 후속 변경한다.
- 검증 3: `dotnet build HogaExchange.slnx -warnaserror --no-restore -m:1 -nr:false` 경고/오류 0; `dotnet test HogaExchange.slnx --no-build -m:1 --filter 'FullyQualifiedName~ResetPrunesOnly|FullyQualifiedName~AdminReset|FullyQualifiedName~FailedJournalMove'` 서버 3개 통과.

- 이어서 4: 저널에는 시나리오 선택, 만료·발동 여부, 주문 없는 봇 틱이 남지 않아 저널만으로는 동일한 진행을 복원할 수 없다. `Observe`로 재고·오픈 주문은 복구 가능하다. 세대·시퀀스로 식별하는 원자적 상태 파일을 설계하고, 저널 기록 중간에 프로세스가 끊겨도 시나리오 중복 발동/유실이 발생하지 않는 복구 경계를 검증한다. 난수 스트림과 PanicSeller의 직전 호가가 비공개여서 정확한 복원은 공개 동작 재생 또는 별도 접근자 승인 필요 여부를 먼저 검토한다. `AccountMarket` 수정은 범위 밖이므로 백업 ZIP에 상태 파일을 넣는 변경은 별도 제안으로 남긴다.
- 이어서 5: 저널에 실제 존재했던 만료 주문만 같은 소유자에 한해 `Expired`로 반환해야 한다(다른 소유자, 비주문 시퀀스, 이전 세대는 모두 NotFound 유지). 투영에서 eviction 시 소유자 색인을 만들고 replay에서 같은 방식으로 재구축한 뒤 스캔과 rotation semaphore를 제거하는 방법을 검토한다.

- 1~3 통합 확인: `dotnet build HogaExchange.slnx -warnaserror -m:1 -nr:false` 경고·오류 0. `git diff --stat dev/service...HEAD`와 `git diff --check dev/service...HEAD`로 수정 허용 경로만 변경 확인. `dotnet test HogaExchange.slnx -m:1 -nr:false` 전체 통과: Engine 103, Bots 14, Journal 34, Server 56(기존 53 + 회귀 3), 총 207개.

- 완료 4: 저널이 담지 않는 상태(시나리오·만료·발동 상태, 논리 틱, 기준가·하락 추세·난수 사용 횟수·패닉 직전 호가)를 전이 직전 `.bots`에 세대와 시퀀스를 붙여 저장한다. 같은 디렉터리 임시 파일을 디스크까지 플러시한 뒤 원자적으로 교체한다. 재시작 시 해당 시퀀스까지 저널을 재생하고 같은 틱/선택을 다시 계산해 일치하는 명령은 재생만, 빠진 명령만 추가한다. 저널 형식은 그대로이며 재고·오픈 주문은 저널에서만 재구축한다. 이전 세대 체크포인트는 무시한다. 같은 세대의 봇 시드/빈도 변경은 다른 명령을 생성할 수 있어 거부한다. 제안: 별도 운영 작업에서 백업 ZIP에 `.bots` 포함 및 봇 설정 변경 절차를 명시한다.
- 검증 4: `dotnet build HogaExchange.slnx -warnaserror -m:1 -nr:false` 경고·오류 0; `dotnet test HogaExchange.slnx --no-build -m:1 -nr:false --filter 'FullyQualifiedName~FatFingerContinues|FullyQualifiedName~PanicRestores|FullyQualifiedName~Crash|FullyQualifiedName~LiveScenario|FullyQualifiedName~FatFingerTriggers'` 서버 9개 통과. 팻핑거 실행 전/중간(찢어진 저널 꼬리 포함)/완료, 패닉셀 재선택 후 난수·직전 호가와 원래 만료 시각 검증.

- 완료 5: 터미널 상세가 퇴출될 때 현재 세대의 정규 주문 시퀀스만 1,024칸 단위 페이지(임의 지정)에 소유자 코드로 기록한다. 밀집 페이지에서 시퀀스당 4바이트이며, 저널 재생에서 재구축하고 장 초기화에서 버린다. ExplainOrder는 루프에서 평균 O(1)로 조회하며 디스크 읽기나 회전 세마포어가 없다. 타인 주문, 비주문 시퀀스, 비정규 ID, 이전 세대의 NotFound 의미를 유지한다.
- 검증 5: `dotnet build HogaExchange.slnx -warnaserror` 경고·오류 0; `dotnet test HogaExchange.slnx --no-build -m:1 -nr:false --filter 'FullyQualifiedName~ExpiredExplain|FullyQualifiedName~DistinguishesExpired|FullyQualifiedName~EvictsOldest|FullyQualifiedName~AdminReset|FullyQualifiedName~FailedJournalMove'` 서버 5개 통과. Windows에서 저널 읽기를 차단한 뒤에도 만료 조회 성공 확인.
- 최종 검증: `dotnet test HogaExchange.slnx` 전체 212개 통과(Engine 103, Bots 14, Journal 34, Server 61). `git diff --stat dev/service...HEAD`, `git diff --check dev/service...HEAD`, `git status --short --branch` 확인. push 하지 않음.
