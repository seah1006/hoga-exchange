# TASK-015 진행
## 완료
- 계약 v0.6 확정: 처리 중에는 첫 결과 대기, 10분/10,000키, 화면 2회 재시도(임의 지정).
## 다음
- 허용된 Accounts 새 파일에서 partial MarketLoop 확장으로 waitForCompletion 경로 사용. 원본 MarketLoop.cs 수정 없음.
- 서버/화면 테스트와 전체 완료 조건 실행.
## 제안·막힌 것
- 없음. 영속 저장은 범위 밖이며 계약에 한계 명시.
## 검증
- 문서 변경만. 코드 검증은 다음 단계.

## 서버 구현
- Accounts/OrderIdempotency.cs에 상한·만료·소유자 분리·동시 실행 공유·예외 결과 보관 구현.
- 같은 파일의 partial MarketLoop 확장에서 waitForCompletion 경로 사용. HTTP 취소와 무관하게 결과를 끝까지 보관. 시장 세대 확인과 주문은 같은 루프에서 실행.
- MarketLoop.cs 수정 없음. 기존 Place 본문을 partial 확장에 복제한 점은 병합 후 공통화 제안(다른 작업 소유 파일이라 이번에 변경하지 않음).
- dotnet build HogaExchange.slnx -warnaserror: 경고 0, 오류 0. 전체 테스트 실행 중.
- 화면 의존성 없음으로 첫 검증 실패 후 npm ci --offline --ignore-scripts로 로컬 캐시 복원. 패키지/lock 변경 없음.

## 화면 구현·검증
- 주문마다 UUID 발급, 네트워크 오류/504만 같은 키·본문으로 2회 재시도. CSRF 재발급에도 같은 키 유지.
- npm run lint: 통과.
- npm run test -- --run: 9개 파일, 89개 테스트 통과(추가 8개).
- npm run build: 통과. SignalR 기존 PURE 주석 경고 2건(기능 무관).
## 서버 검증 중 발견 및 수정
- 첫 전체 테스트: Journal 34/Bots 14/Engine 103 통과, Server 56 통과/1 실패.
- 원인: 키 충돌 예외가 Request.Run의 실패 안전 장치를 작동시켜 503으로 변환됨. 정상 멱등 충돌·상한을 루프 내부에서 값으로 전달하고 외부에서 HTTP 오류로 변환하도록 수정. 실제 주문 처리 예외는 기존 실패 안전 유지.
- 수정 후 전체 재검증 중.

## 최종 완료 결과
- dotnet build HogaExchange.slnx -warnaserror: 통과, 경고 0/오류 0.
- dotnet test HogaExchange.slnx --no-build: 208개 통과(Engine 103, Journal 34, Bots 14, Server 57), 실패/건너뜀 0. 앞선 일반 dotnet test의 충돌 실패를 수정한 뒤 같은 전체 대상을 재검증한 결과.
- 멱등 관련 필터 테스트 4개 통과. 연결 취소 후 공유 결과 보존은 저장소 단위 테스트로 검증했으며 실제 HTTP 연결 강제 종료 통합 시나리오는 추가 검증 권장.
- web lint 통과, 테스트 89개 통과, build 통과.
- 수정 파일 8개 전부 허용 경로. Program.cs 서비스 등록 1줄만, MarketLoop.cs 및 web 컴포넌트 변경 없음. 패키지·lock 변경 없음. 비밀값 없음. push 없음, 별도 서버 프로세스 실행 없음.
- 제안/남은 일: 병합 담당의 2단계 리뷰, Place/PlaceIdempotent의 주문 본문 공통화 검토(이번에는 TASK-014 소유 파일이라 수정하지 않음). 영속 멱등 저장소는 계약상 제외.
