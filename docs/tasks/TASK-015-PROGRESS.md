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
