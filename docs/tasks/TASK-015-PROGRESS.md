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
