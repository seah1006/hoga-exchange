# TASK-003B 진행 기록

## 1단계 완료
- 헤더 v2 엔진 옵션, v1 기본 옵션 호환, 미지원 버전 명시 오류.
- AdvanceTime DTO와 변환기 등록. v1 골든 유지, v2 골든 바이트/직접 처리 교차 검증/고정 해시 추가.
- v2 골든 옵션 false/true/42는 임의 지정.
- 다음: 상태 API, 스냅샷 및 복구, 단일가 재생 회귀.

## 2단계 완료
- 엔진 상태 공개 API ExportState/ImportState 및 EngineState/EngineOrderState 전송 record 추가. 기존 엔진 파일과 매칭·VI·단일가 로직은 변경하지 않았다.
- SnapshotOptions(선택, 기본 비활성), N개마다 저널 강제 flush 후 임시 파일 디스크 flush 및 rename으로 저장.
- 최신 유효 스냅샷 + 이후 명령 복구, 상태 해시·설정·순번 확인, 잘못된 파일은 SnapshotWarnings로 이유를 남기고 이전 또는 전체 재생.
- 단일가 진행 중 저장/복원 후 같은 명령 이벤트, PRNG 연속성 및 접수 ID 이력 검증. 손상 폴백 2종, 잘린 저널/앞선 스냅샷/JSON 손상/저널 prefix 손상/분리 상태 검증 추가.
- 10,000개 시간 점프 혼합 재현 명령: 시드 20261125와 간격 137은 임의 지정. 단일가 종료 947회, 직접 이벤트·전체 해시·스냅샷 이후 해시·후속 이벤트 동일. ReplayVerifier 두 번 재생 일치.

## 최종 검증
- dotnet build HogaExchange.slnx -warnaserror: 경고 0, 오류 0.
- dotnet test HogaExchange.slnx --no-build: 엔진 103 + 저널 41 = 총 144 통과, 실패/건너뜀 0.
- git diff --check: 통과. 엔진 금지 API grep: 0건(매치 없음 종료코드 1).
- 엔진 변경은 새 MatchingEngine.State.cs 파일 1개(상태 전송과 내보내기/복원뿐). 기존 엔진 파일 변경 없음.
- 테스트 파일은 OS 임시 디렉터리에 만들고 Dispose에서 재귀 삭제. data/bin/obj 추적 없음.
- 첫 병렬 build 중 MSBuild 자식 노드 중단이 1회 있었음. -m:1로 검증 후 기본 병렬 명령 재실행도 경고/오류 0 통과. 프로젝트나 환경 설정 변경 없음.
- push/병합 없음. 자기 브랜치에 단계별 커밋만.

## 제약과 남은 일
- 구현 미완료 없음. 메인 독립 검토·병합 대기.
- 스냅샷 디렉터리는 해당 저널 전용으로 사용해야 함. 같은 설정의 서로 다른 저널 스냅샷을 섞는 운영은 지원하지 않음(ADR 명시).
- 전체 prefix 저널의 무결성은 검증하므로 복구 IO는 전체 길이에 비례하지만 prefix 엔진 실행은 생략한다.
