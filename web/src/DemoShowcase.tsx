import { useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import type { DemoState, StateHash } from './api/contract'
import type { MemberSource } from './api/marketSource'
import { marketErrorMessage } from './api/serverMarketSource'
import './DemoShowcase.css'

export type DemoDestination = 'market' | 'comparison' | 'account' | 'ranking' | 'invalidOrder'

function Step({ number, title, detail, children, result }: { number: number; title: string; detail: string; children: ReactNode; result?: string }) {
  return <article className="panel demo-step"><div className="demo-step-id">{String(number).padStart(2, '0')}</div><div>
    <h3>{title}</h3><p>{detail}</p><div className="row">{children}</div>{result && <p role="status">{result}</p>}
  </div></article>
}

export function DemoShowcase({ source, state, closeTools, update, go }: {
  source: MemberSource; state?: DemoState; closeTools: () => void; update: (state: DemoState) => void; go: (destination: DemoDestination) => void
}) {
  const [ready, setReady] = useState(false)
  const [busy, setBusy] = useState(false)
  const running = useRef(false)
  const [error, setError] = useState('')
  const [notes, setNotes] = useState<Record<number, string>>({})
  const [hashes, setHashes] = useState<{ before: Pick<StateHash, 'seq' | 'stateHash' | 'ledgerHash'>; after: Pick<StateHash, 'seq' | 'stateHash' | 'ledgerHash'> }>()
  const [backup, setBackup] = useState<{ name: string; bytes: number }[]>([])
  const dialog = useRef<HTMLDialogElement>(null)
  useEffect(() => {
    let live = true
    void source.getDemo?.().then((next) => {
      if (!live) return
      if (next) { update(next); setReady(true) }
      else closeTools()
    }, (cause) => { if (live) setError(marketErrorMessage(cause)) })
    return () => { live = false }
  }, [source, update, closeTools])
  function note(step: number, message: string) { setNotes((old) => ({ ...old, [step]: message })) }
  async function action(work: () => Promise<void>, step = 0) {
    if (running.current) return
    running.current = true; setBusy(true); setError(''); note(step, '')
    try { await work() } catch (cause) { setError(marketErrorMessage(cause)) }
    finally { running.current = false; setBusy(false) }
  }
  function button(label: string, work: () => Promise<void>, step = 0) {
    return <button disabled={busy} onClick={() => void action(work, step)}>{label}</button>
  }
  async function scenario(step: number, name: 'Calm' | 'FatFinger') {
    const result = await source.runScenario(name)
    note(step, result.ok ? '시나리오를 시작했습니다. 시장 화면에서 확인하세요.' : '시나리오를 시작하지 못했습니다.')
  }
  const comparable = hashes?.before.seq === hashes?.after.seq
  const same = Boolean(hashes && comparable && hashes.before.stateHash === hashes.after.stateHash && hashes.before.ledgerHash === hashes.after.ledgerHash)
  return <section className="demo-showcase" aria-label="시연 단계">
    <div className="panel demo-toolbar"><h2>발표 시연</h2>
    {ready && state ? <><div className="row"><strong>현재 {state.speed}배속</strong>{state.allowedSpeeds.map((speed) =>
      <button key={speed} disabled={busy} aria-pressed={state.speed === speed} onClick={() => void action(async () => update(await source.setDemoSpeed!(speed)))}>{speed}배속</button>)}
      {state.autoRevertAtUtc && <small>자동 해제 {new Intl.DateTimeFormat('ko-KR', { hour: '2-digit', minute: '2-digit', hourCycle: 'h23', timeZone: 'Asia/Seoul' }).format(new Date(state.autoRevertAtUtc))}</small>}</div>
      <div className="row"><strong>가상 참가자 {state.participants.count}명</strong>
        {button(state.participants.enabled ? '가상 참가자 끄기' : '가상 참가자 켜기', async () => update(await source.setDemoParticipants!(!state.participants.enabled)))}</div></>
      : !error && <p role="status">시연 설정 확인 중</p>}
    {error && <p className="error" role="alert">{error}</p>}{busy && <p role="status">요청 처리 중</p>}</div>
    {ready && <>
      <Step number={1} title="시장 보기" detail="평온 시나리오에서 호가와 체결을 확인합니다." result={notes[1]}>
        {button('평온 시작', () => scenario(1, 'Calm'), 1)}<button onClick={() => go('market')}>시장 열기</button>
      </Step>
      <Step number={2} title="팻 핑거와 동적 VI" detail="대량 오주문으로 VI를 확인합니다. 단일가 대기 시간이 짧아지도록 30배속을 권장합니다." result={notes[2]}>
        {button('팻 핑거 시작', () => scenario(2, 'FatFinger'), 2)}<button onClick={() => go('market')}>VI 확인</button>
      </Step>
      <Step number={3} title="VI 비교 실험" detail="같은 주문에서 VI를 켰을 때와 껐을 때를 비교합니다." result={notes[3]}>
        <button onClick={() => { note(3, '비교 실험으로 이동했습니다.'); go('comparison') }}>비교 실험 열기</button>
      </Step>
      <Step number={4} title="상한가 초과 주문" detail="매수 13,050원·10주만 채웁니다. 주문은 시장 화면에서 직접 제출하세요." result={notes[4]}>
        <button onClick={() => { note(4, '주문창을 채웠습니다. 자동 제출하지 않았습니다.'); go('invalidOrder') }}>주문창에 채우기</button>
      </Step>
      <Step number={5} title="내 계좌와 랭킹" detail="체결이 잔고와 라운드 순위에 반영된 결과를 확인합니다." result={notes[5]}>
        <button onClick={() => { note(5, '내 계좌로 이동했습니다.'); go('account') }}>내 계좌 보기</button>
        <button onClick={() => { note(5, '랭킹으로 이동했습니다.'); go('ranking') }}>라운드 랭킹 보기</button>
      </Step>
      <Step number={6} title="강제 종료와 복구" detail="프로세스를 종료하지 않고 시장 상태를 버린 뒤 저널로 복원합니다. 같은 저널 순번에서 잰 복구 전후 상태·원장 해시를 비교합니다." result={notes[6]}>
        {button('강제 종료 모의 실행', async () => {
          setHashes(undefined)
          const before = await source.getStateHash()
          const result = await source.crash()
          if (!result.ok) { note(6, '복구에 실패했습니다.'); return }
          // 서버가 처리 루프 안 같은 순번에서 잰 전후 해시를 주면 그것을 쓴다(거래 중에도 비교 가능).
          if (result.before && result.after) {
            setHashes({ before: result.before, after: result.after })
            return
          }
          const after = await source.getStateHash()
          setHashes({ before, after })
        }, 6)}
        {hashes && <div className="demo-hashes"><p role="status">{comparable ? same ? '상태·원장 해시 모두 일치' : '해시 불일치' : '순번이 달라 비교할 수 없습니다. 복구 시점의 동일성은 서버가 검증했습니다.'}</p>
          <table><caption>복구 전후 비교</caption><thead><tr><th scope="col">항목</th><th scope="col">복구 전</th><th scope="col">복구 후</th></tr></thead>
            <tbody><tr><th scope="row">저널 순번</th><td>{hashes.before.seq}</td><td>{hashes.after.seq}</td></tr>
              <tr><th scope="row">상태 해시</th><td><code>{hashes.before.stateHash}</code></td><td><code>{hashes.after.stateHash}</code></td></tr>
              <tr><th scope="row">원장 해시</th><td><code>{hashes.before.ledgerHash}</code></td><td><code>{hashes.after.ledgerHash}</code></td></tr></tbody></table></div>}
      </Step>
      <Step number={7} title="즉시 백업" detail="저널과 SQLite를 복구 묶음으로 보존합니다." result={notes[7]}>
        {button('즉시 백업 실행', async () => { setBackup([]); const result = await source.backupDemo!(); setBackup(result.files); note(7, `백업 완료: ${result.files.length}개`) }, 7)}
        {backup.length > 0 && <ul>{backup.map((file) => <li key={file.name}>{file.name} ({file.bytes.toLocaleString('ko-KR')} B)</li>)}</ul>}
      </Step>
      <Step number={8} title="시장 초기화" detail="현재 라운드를 종료하고 새 시장을 엽니다. 발표 마지막에만 실행하세요." result={notes[8]}>
        <button className="demo-danger" disabled={busy} onClick={() => dialog.current?.showModal()}>시장 초기화 검토</button>
        <dialog ref={dialog} aria-labelledby="demo-reset-title" className="panel demo-confirm"><h3 id="demo-reset-title">현재 라운드를 종료할까요?</h3>
          <p>진행 중인 주문이 새 라운드로 넘어가지 않습니다. 이 동작을 되돌릴 수 없습니다.</p>
          <form method="dialog" className="row"><button autoFocus>취소</button><button type="button" className="demo-danger" onClick={() => {
            dialog.current?.close()
            void action(async () => { const result = await source.resetDemo!(); note(8, result.ok ? '새 라운드를 열었습니다.' : '초기화하지 못했습니다.') }, 8)
          }}>라운드 종료 및 초기화</button></form>
        </dialog>
      </Step>
    </>}
  </section>
}
