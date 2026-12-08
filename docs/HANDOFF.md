# 인계 문서 (PC 사이 이어 하기)

마지막 갱신: 2026-11-25 밤, 집 PC. 다른 PC에서 시작할 때 이 문서부터 읽는다. 에이전트 메모리는 PC 사이에 옮겨지지 않는다.

## 1. 지금 상태 (main)
| 작업 | 상태 |
|---|---|
| TASK-001 엔진 뼈대, TASK-002 단일가·VI, TASK-003A 저널·재생 | 병합 (학교 PC) |
| TASK-006A 화면 시제품(목) | 병합 (학교 PC) |
| TASK-004 서버(REST, SignalR, crash 복구) | 병합 (집 PC) |
| TASK-005 봇 시장, VI 켜짐/꺼짐 비교 실험, 시드 1~100 요약 | 병합 (집 PC) |
| TASK-006B 화면을 실제 서버에 연결 | 병합 (집 PC) |
| REVIEW-5 (위 세 작업 두 단계 리뷰) | P0 1건 수정·병합. P1은 `docs/reviews/REVIEW-5.md` 표 |
| TASK-008S/W 서버 봇·시나리오·실험 조회·접속 이력, 화면 주문 상태 | 병합 (집 PC) |
| REVIEW-6 (TASK-008 두 단계 리뷰) | P0 0건. P1 3건 수정·병합(체결 목록 누락, 실험 계산 루프 분리, 간헐 실패 테스트). 나머지는 `docs/reviews/REVIEW-6.md` |
| TASK-009S/W 실험 화면 확장(시드 100개 분포, 시드 선택, 실제 극값 표식) | 병합·배포 |
| TASK-010 성능 측정(BenchmarkDotNet, REST 부하) | 병합. 결과는 docs/perf/PERF.md(참고용 짧은 측정) |
| REVIEW-7 (009·010·007 두 단계 리뷰) | P0 0건. 배포 전 수정 7건 병합(장 간 주문 ID, 초기화 실패 복구, 요청 제한, 자원 한도 등) |
| TASK-003B 스냅샷·헤더 엔진 옵션 | 안 함 |
| TASK-007 공개 배포 | **배포됨** 2026-11-25, 아래 6장 |

검증(집 PC, main): 빌드 경고 0, .NET 테스트 169개(Engine 103, Journal 34, Server 24, Bots 8), 화면 lint 0 / 테스트 48개 / build 통과. 서버(봇 켬, 10배속)와 화면을 함께 띄워 브라우저에서 봇 체결, 팻 핑거 → 동적 VI 단일가, 비교 화면(시드 16: VI 켬 최저 9,490원 / 끔 7,020원), 새로고침 후 이력 복구, 체결 완료 주문 취소 버튼 숨김을 확인했다.

## 2. 실행 방법
```powershell
git pull --ff-only
dotnet build HogaExchange.slnx -warnaserror
dotnet test HogaExchange.slnx

# 서버 (관리자 키는 셸에서만 정한다. 저장소·문서에 쓰지 않는다)
$env:Market__AdminKey = '<직접 정한 값>'
$env:Market__Speed = '10'          # 시연 배속
dotnet run --project src/Hoga.Server   # http://localhost:5280, 봇 기본 켜짐(Market:Bots)

# 화면 (다른 창)
cd web
npm ci
$env:VITE_USE_MOCK = 'false'       # 'true'면 서버 없이 목 데이터
npm run dev                         # http://localhost:5173, /api·/hubs는 5280으로 프록시
```
- 저널 기본 경로 `src/Hoga.Server/data/journal/market.jsonl`(gitignore). 깨끗한 시장으로 시작하려면 서버를 끄고 이 파일을 지운다.
- 비교 실험 직접 실행: `dotnet run --project src/Hoga.Experiments -- --seed 16 --scenario FatFinger --out exp.json`

### PC별 주의
- 집 PC: .NET SDK 10.0.404, Node 26.5.0. npm 스크립트 전에 `$env:npm_config_script_shell=(Get-Command pwsh).Source`와 `$env:NODE_OPTIONS='--no-experimental-webstorage'`가 필요하다(없으면 "The system cannot find the path specified", jsdom localStorage 충돌).
- 학교 PC: AGENTS.md 기준 SDK 10.0.401, 경로 `C:\Users\USER\dev\hoga-exchange`.

## 3. 다음 할 일 (추천 순서)
1. 4장 봇 운영 방식 결정 후 그에 맞춘 서버 수정(봇 주문 빈도, 초기화 명령)
2. REVIEW-5·REVIEW-6 P1 남은 것: 504 뒤 주문 ID(멱등 키), 재시작 시 시나리오·봇 상태 복원, 접속 이력 전송이 루프를 잡는 문제, 오래된 주문 설명 조회의 저널 재탐색, 날짜가 바뀔 때 화면 1분봉 초기화, 봇·전송 예외가 루프를 죽이는 경로
3. TASK-003B 스냅샷과 헤더 엔진 옵션(재시작 복구 시간 단축, 4장과 연결)
4. TASK-007 배포(4장 결정 후)
5. 비교 화면 그래프는 1초 시계열이라 VI 꺼짐 쪽 순간 최저가(7,020원)가 선에 안 보인다. 카드 숫자와 그래프 최저점이 달라 보이므로 "1초 종가 기준" 표기나 최저점 표시가 필요하다(TASK-005 제안)

## 4. 결정이 필요한 것 (사용자)
- **공개 서버 봇 운영 방식**: 봇이 10배속에서 실제 초당 약 256건 주문한다. 측정 결과는 5장. 엔진은 접수한 주문 ID를 계속 보관하고 저널도 계속 커져서, 1GB 서버에서 봇을 계속 돌리면 메모리·디스크·재시작 시간이 함께 늘어난다. 선택지: (가) 공개 서버는 1배속 + 봇 주문 빈도 낮춤, (나) 시연할 때만 봇 켬, (다) 매일 정해진 시각에 시장 초기화(저널 비우기). 추천은 (가)+(다)이고, 단점은 초기화 때 이전 체결 기록이 사라진다는 것이다.
- 발표일과 발표 시간(PLAN 9장)

## 5. 운영 측정 (봇 켬, 10배속, 집 PC, Release)
측정 스크립트 `scripts/Measure-Market.ps1`. 30분 목표였으나 측정을 띄운 서브에이전트 세션이 끝나면서 서버도 약 18분(21:44~22:02)에 종료됐다.

| 실제 경과 | 작업 집합(메모리) | 저널 |
|---|---:|---:|
| 4분 | 137.5MB | 20.4MB |
| 6분 | 148.0MB | 30.8MB |
| 13분 | 181.7MB | 59.5MB |
| 17분 | 183.7MB | 70.6MB (명령 402,423줄, 논리 약 3시간) |

- 재시작 복구: 위 70.7MB 저널을 복사해 봇 끄고 띄우면 집 PC에서 7초 만에 응답(seq 402,422, 해시 일치), 복구 직후 메모리 152MB.
- 단순 환산(추정): 1배속 하루(논리 24시간)면 명령 약 320만, 저널 약 560MB, 메모리는 명령당 약 0.15KB씩 늘어 약 600MB, 복구는 집 PC 기준 1분 안팎. 공개 서버(1GB, 1/8 OCPU, 골목장부가 약 443MB 사용)에서는 메모리가 모자라고 복구도 훨씬 느릴 것이다. 그래서 4장의 봇 운영 방식 결정이 배포(TASK-007) 전에 필요하다.

## 6. 공개 서버 (2026-11-25 배포)
- 주소: https://hoga-158-180-72-47.sslip.io (골목장부와 같은 Oracle 서버, 컨테이너 `hoga-hoga-1`, 192MiB 제한)
- 설정: 1배속, 봇 빈도 0.10(평균 초당 약 2.6건), 매일 05:00(서울) 시장 초기화, 이전 저널 2개 보관. 모두 임의 지정.
- 관리자 키: Aside Vault "호가 거래소 관리자 키 (공개 서버)"와 서버 `~/hoga/.env`에만 있다. 저장소에 없다.
- 배포·되돌리기: `deploy/DEPLOY.md`. 업데이트는 `pwsh ./deploy/deploy_hoga.ps1 -Server ubuntu@158.180.72.47 -Key <키> -HealthUrl https://hoga-158-180-72-47.sslip.io/healthz -Dotnet 'C:\Program Files\dotnet\dotnet.exe'` (작업 트리가 깨끗해야 한다).
- 배포 직후 실측: 호스트 사용 335MB/952MB(여유 616MB), hoga 82MiB/192MiB, 골목장부 헬스 200.
- 발표 주의: 공개 서버는 1배속이라 VI 단일가가 실제로 2분 걸린다. 5분 발표에서는 로컬 10배속(`Market__Speed=10`)이 낫고, 공개 주소는 백업과 질의응답용으로 쓴다.
## 7. 서비스화 작업 (dev/service 브랜치, 발표 뒤 배포)
- 사용자 결정(2026-11-25): 모의투자 서비스, 이메일+비밀번호, 매일 새 라운드(현금 1,000만 원 + 1,000주, 임의 지정), SQLite, 우선순위는 계정·주문 소유권 / 가상 계좌·손익·랭킹 / 운영 체계. 설계는 `docs/adr/0005-accounts-and-rounds.md`, 계약 v0.5 3장, 지시서 TASK-011(서버)·012(화면)·013(운영).
- 발표 버전은 태그 `presentation-v1`, `main`과 공개 서버는 발표가 끝날 때까지 그대로 둔다.
- **상태(2026-11-26)**: TASK-011·012·013 완료·통합, REVIEW-8(보안) 수정까지 dev/service에 병합. 빌드 경고 0, .NET 204개·화면 81개 통과, 브라우저로 가입·주문·정산·계좌·랭킹·390px 확인. **배포는 발표 뒤**(main 병합 → deploy_hoga.ps1). 배포 시 서버 ~/hoga/.env는 그대로, Compose에 /data 볼륨과 키 경로가 추가됐으니 deploy/DEPLOY.md의 백업·복원 절차를 먼저 읽는다.
- (이전 기록) 2026-11-25 밤: 세 작업 모두 Codex 사용량 한도로 중간에 멈췄다. 진행분은 각 작업 브랜치에 `wip:` 커밋으로 보존(검증 전, 빌드·테스트 미확인). 사용자 결정으로 Codex 한도가 풀리면 같은 브랜치에서 이어서 한다.
  - task/TASK-011 `75fc7fe`: Accounts/, Auth/, Ranking/ 초안, MarketLoop·Program 수정
  - task/TASK-012 `e854b57`: Members.tsx, MemberOrders.tsx, mockMemberSource.ts, Orders.tsx 대체 중
  - task/TASK-013 `f10897b`: .github/workflows(ci, uptime), Operations/(메트릭·백업), pull_backup.ps1

## 8. 학교 PC 진행 중 (2026-12-03, 다른 PC는 이 작업과 겹치지 않게)
- 발표 12/10. main(presentation-v1 + MIT 라이선스 d496864)과 공개 서버는 발표까지 그대로. 새 작업은 모두 dev/service에서 갈라진다.
- 웨이브 1 (학교 PC worktree, 진행 중): TASK-014 서버 루프 안정화(hoga-014), TASK-015 주문 멱등 키(hoga-015), TASK-003C 스냅샷 재구현(hoga-003c), TASK-016W 화면 날짜 경계(hoga-016w). 지시서는 docs/tasks/.
- 다음 리뷰 번호는 REVIEW-9부터. 배포는 집 PC(서버 SSH 키는 학교 PC에 없음).
- 3장 "다음 할 일"은 11/25 기준이라 일부 끝났다: 봇 운영 방식(1배속·빈도 0.10·05:00 초기화)과 비교 그래프 "1초 종가" 표기는 해결됨. 남은 P1 대조표는 학교 PC ~/dev/hoga-notes/P1_STATUS_2026-12.md(웨이브 1이 대부분 다룸).
## 9. 집 PC 계획 (2026-12-04, 웨이브 1 다음)
- 사용자 결정(12/04): 발표 시연은 **공개 서버에서만**, 10분 안팎, 기능 전부를 보여 준다. 따라서 8장의 "공개 서버는 발표까지 그대로"는 바뀐다. 발표 전에 dev/service(서비스 버전)를 main에 합쳐 공개 서버에 배포한다(배포는 집 PC, 되돌리기는 deploy/DEPLOY.md).
- 시연용으로 TASK-018 시연 모드(배속 1·10·30 전환, 가상 참가자, 단계별 시연 패널, 즉시 백업)와 TASK-019 운영 대시보드(관리자 "운영" 탭)를 만든다. 계약 v0.7(4장). **웨이브 1이 dev/service에 병합된 뒤 시작**(같은 파일을 고치므로).
- 일정 제안(임의 지정): 12/05까지 웨이브 1 push → 12/06~07 TASK-018·019 → 12/08 리뷰·배포 → 12/09 공개 서버 리허설.
- 12/04 집 PC 진행: TASK-019 운영 대시보드 완료·병합(5d8fc10, .NET 209·화면 84 통과, 브라우저 확인). 알려진 문제: 운영 탭 "접속 수"가 브라우저로 접속해 있어도 0으로 표시됨(TASK-018 때 함께 수정). 웨이브 1 소유 파일은 App.tsx 몇 줄 외 변경 없음. TASK-018 시연 모드는 웨이브 1 push 뒤 시작.
- GitHub Actions CI는 dev/service push마다 실제로 실행되어 성공 중(12/04 확인). 장애 알림(uptime) 워크플로는 예약 실행이라 main에 들어가야 활성화된다.
- 12/07 집 PC 진행(사용자: 웨이브 1은 12/10에야 가능 → 발표에는 웨이브 1 없이 간다):
  - 배포 리허설 완료(docs/deploy/REHEARSAL-2026-12-07.md). **옛 저널 위에 서비스 버전을 그대로 올리면 `.round` 없음으로 시작 실패** → 옛 저널 보관 후 빈 시장으로 시작하는 이전 절차와 되돌리기 절차를 deploy/DEPLOY.md 체크리스트로 만들고 로컬에서 성공. 메모리 최대 89MiB/192MiB.
  - TASK-018 시연 모드 완료·병합(시연 탭 8단계, 배속 1·10·30, 가상 참가자 8명, 즉시 백업). 운영 탭 접속 수 0 버그 원인은 허브 필터 등록 누락 → 수정.
  - 시연 단계 6이 거래 중 "비교 불가"로 나오던 문제 수정(계약 v0.7.1, 강제 종료 응답에 같은 순번 전후 해시). 브라우저 확인: 30배속·참가자 8명에서 순번 41475 해시 일치.
  - 시연 대본 docs/demo/DEMO_SCRIPT.md.
  - 웨이브 1과 겹치는 파일(MarketLoop.cs, LiveBots.cs, MarketHub.cs, web/src 일부)을 고쳤다. 웨이브 1 병합(12/10 이후) 때 충돌은 집 PC에서 푼다.
  - REVIEW-9(12/07): P0·HIGH 0건. 배포 전 수정 5건 병합(51a9b99): 시연 기능 기본 끔(서버 .env HOGA_DEMO_TOOLS=true로 켬), 시연 60분 뒤 자동 해제, 배속 전환 시 봇 백로그 제거, 재시작 시 꺼진 참가자 주문 취소, 이전 스크립트 중간 실패 재개. .NET 218·화면 87 통과. **dev/service는 main 병합·배포 준비 완료.**

## 10. 서비스 버전 공개 배포 (2026-12-07 14:05 KST, 집 PC)
- main `be6ba2d`(= dev/service 918e023 병합) → 이미지 `hoga-exchange:be6ba2d-20261207050406670`. DEPLOY.md "발표 버전 → 서비스 버전" 절차대로 진행(사용자 결정: 확인 없이 체크리스트대로).
- 옛 저널 보관: `hoga_journal` 안 `.v1-archive-20261207-service/`(활성 1개 + 이전 2개, 약 215MB, 삭제 없음). 되돌리기는 같은 ID로 `restore`.
- 서버 `~/hoga/.env`: `HOGA_DEMO_TOOLS=true`(발표용). **발표 뒤 false로 바꾸고 재기동**(DEPLOY.md "발표 후 시연 끄기").
- 확인: 공개 /healthz 200, 컨테이너 healthy·OOM 없음, /metrics 외부 404, 시연 API 비로그인 401, HTTPS 가입·로그인·주문·정산(지정가 10,500원 → 10,120원 체결, 차액 해제), 운영 탭(접속 수 1, 회원 2, 백업 1), 시연 탭 열림, 골목장부 헬스 200, GitHub "Public uptime" 수동 실행 성공.
- 메모리: 앱(anon) 약 46MiB, 나머지 약 135MiB는 파일 캐시(회수 가능). docker stats 표시는 80% 안팎이지만 OOM 위험 아님.
- 계정: 관리자 `admin@hoga-exchange.example`(닉네임 운영자), 시연용 일반 `demo@hoga-exchange.example`(닉네임 시연용). 비밀번호는 Aside Vault 'Personal'의 "호가 거래소 관리자 계정 (공개 서버)", "호가 거래소 시연용 일반 계정 (공개 서버)"(12/07 옮김, 임시 파일 삭제). 관리자 키는 "호가 거래소 관리자 키 (공개 서버)".
- **발견한 문제**: 골목장부 배포(`seoul-startup-sim/deploy/deploy_server.ps1`)가 서버 Caddyfile을 저장소 파일로 통째로 덮어써서 호가 사이트 블록이 사라졌다(12/05 무렵부터 약 35시간 호가 공개 주소 HTTPS 실패). 이번 배포에서 블록을 다시 넣었다(`/metrics` 차단 포함, 백업 `~/sss/Caddyfile.bak-*`). → 12/07 사용자 승인으로 골목장부 저장소 `deploy/Caddyfile`에 호가 블록을 넣었다(seoul-startup-sim main). 이제 골목장부를 배포해도 유지된다. 그래도 골목장부 배포 뒤 `grep hoga ~/sss/Caddyfile`로 한 번 확인한다.

## 11. 메모리 응급 조치 (2026-12-08 15:55 KST, 집 PC)
- 12/08 01:17 KST 호가 컨테이너가 cgroup OOM(한도 192MiB)으로 종료 후 자동 재시작, 저널 복구까지 약 50초 중단. 앱 메모리(anon)가 라운드 거래량에 비례해 증가(새 라운드 약 46MiB → 종료 직전 약 136MiB) + .NET W^X 이중 매핑 공유 메모리 약 48MiB.
- 조치(사용자 승인): `mem_limit`/`memswap_limit` 256m, `DOTNET_GCHeapHardLimit` 0xB000000(176MiB, 처음 144MiB로 올렸다가 30배속 시험 뒤 재조정), `DOTNET_EnableWriteXorExecute=0`(모두 임의 지정). 서버 릴리스 폴더의 compose만 교체(원본 `docker-compose.hoga.yml.bak-20261208`)하고 같은 이미지로 hoga만 재생성. 공유 메모리 48→0MiB 확인.
- 남은 일: 거래량에 비례해 늘어나는 메모리의 근본 원인 수정(발표 뒤). 저널 20만 건 복구에 약 50초가 걸려 헬스체크 유예(20초+3회)보다 길다 → 재기동 직후 잠깐 unhealthy로 보이고 `up --wait`가 실패로 끝날 수 있다.
- 30배속+가상 참가자 8명 시험(12/08 15:58~16:02, 약 4분): 앱 메모리 132→약 170MiB(최고 184), 1배속으로 되돌려도 내려가지 않음. 메모리는 현재 라운드에 쌓인 체결·주문 양에 비례하고 재시작(저널 재생)으로도 거의 줄지 않는다. 30배속은 분당 약 9MiB 증가(측정값). OOM·재시작·오류 로그 없음.
- 발표 당일: 30배속은 팻 핑거 단계에서만 짧게, 나머지는 10배속. 시연 직전 "시장 초기화"(저널 보관 후 빈 시장)로 메모리를 비우는 안은 사용자 결정 대기(라운드가 모두에게 끝남).
## 12. 호가전쟁 기획 (2026-12-08, dev/game 브랜치)

- 게임 확장 결정과 기획은 docs/adr/0006-hoga-war-game.md, docs/game/GAME_DESIGN.md. 새 세션은 docs/game/START_HERE.md부터 읽는다.
- 구현은 아직 시작하지 않았다. 12/10 발표와 웨이브 1 병합(TASK-G00) 뒤에 시작한다.

