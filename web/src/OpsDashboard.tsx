import { useEffect, useState } from 'react'
import type { MemberSource } from './api/marketSource'
import './OpsDashboard.css'

type Percentiles = { p50: number; p95: number; p99: number }
type History = { atUtc: string; ordersPerSec: number; tradesPerSec: number; journalP99Ms: number; memoryBytes: number; connections: number }
export type OpsSummary = {
  atUtc: string; uptimeSeconds: number; speed: number
  market: { seq: number; stateHash: string; ledgerHash: string; round: string; journalBytes: number; restoredFromJournal: boolean }
  rates: { ordersPerSec: number; tradesPerSec: number; rejectsPerSec: number }
  rejects: Record<string, number>
  latencyMs: { journal: Percentiles; engine: Percentiles }
  queueLength: number; connections: number; members: number; demoParticipants: number; memoryBytes: number
  backup: { lastCompletedAtUtc: string | null; files: number; lastBytes: number }
  history: History[]
}

const count = new Intl.NumberFormat('ko-KR')
const decimal = new Intl.NumberFormat('ko-KR', { minimumFractionDigits: 2, maximumFractionDigits: 2 })
const time = new Intl.DateTimeFormat('ko-KR', { dateStyle: 'short', timeStyle: 'medium', timeZone: 'Asia/Seoul' })
const mib = 1024 ** 2
export const formatOpsMb = (bytes: number) => `${decimal.format(bytes / mib)} MB`
export const formatOpsMs = (ms: number) => `${decimal.format(ms)} ms`
const timestamp = (at: string) => time.format(new Date(at))
function uptime(seconds: number) {
  const days = Math.floor(seconds / 86400)
  const h = Math.floor(seconds / 3600) % 24
  const m = Math.floor(seconds / 60) % 60
  return `${days ? `${days}일 ` : ''}${h ? `${h}시간 ` : ''}${m ? `${m}분 ` : ''}${seconds % 60}초`
}

type Series = { label: string; get: (point: History) => number; color: string }
const blue = '#8cc9ff', green = '#78e6bc', gold = '#ffd583'
function Trend({ title, history, series, format, floor }: { title: string; history: History[]; series: Series[]; format: (value: number) => string; floor: number }) {
  const peak = Math.max(floor, ...series.flatMap(({ get }) => history.map(get)))
  const end = Date.parse(history.at(-1)?.atUtc ?? '')
  const x = (point: History) => 8 + 304 * Math.max(0, 1 - (end - Date.parse(point.atUtc)) / 600_000)
  const y = (value: number) => 88 - 80 * value / peak
  return <section className="panel ops-trend">
    <h3>{title}</h3>
    {history.length === 0 ? <p className="muted">아직 표본이 없습니다.</p> : <>
      <div className="ops-legend">{series.map(({ label, get, color }) => <span key={label}><i style={{ background: color }} />{label} <strong>{format(get(history[history.length - 1]))}</strong></span>)}</div>
      <div className="ops-axis"><span>{format(peak)}</span><span>{format(0)}</span></div>
      <svg viewBox="0 0 320 94" role="img" aria-label={`${title} 최근 10분 그래프`}>
        {[8, 48, 88].map((line) => <line key={line} x1="8" x2="312" y1={line} y2={line} stroke="var(--line)" />)}
        {series.map(({ label, get, color }) => <g key={label}>
          <polyline points={history.map((point) => `${x(point)},${y(get(point))}`).join(' ')} fill="none" stroke={color} strokeWidth="2.5" strokeLinejoin="round" />
          <circle cx={x(history[history.length - 1])} cy={y(get(history[history.length - 1]))} r="3" fill={color} />
        </g>)}
      </svg>
      <div className="ops-ticks muted"><span>10분 전</span><span>최신</span></div>
    </>}
  </section>
}

export function OpsDashboard({ source }: { source: Pick<MemberSource, 'refreshCsrf'> }) {
  const [sample, setSample] = useState<OpsSummary>()
  const [failed, setFailed] = useState(false)
  const [lastSuccess, setLastSuccess] = useState<string>()
  useEffect(() => {
    const controller = new AbortController()
    let inFlight = false
    let csrf: string | undefined
    async function refresh() {
      if (inFlight) return
      inFlight = true
      const signal = AbortSignal.any([controller.signal, AbortSignal.timeout(5000)])
      try {
        csrf ??= await source.refreshCsrf()
        const base = (import.meta.env.VITE_API_BASE ?? '').trim().replace(/\/+$/, '')
        const response = await fetch(`${base}/api/admin/ops`, { signal, cache: 'no-store', credentials: 'include', headers: { 'X-CSRF-TOKEN': csrf } })
        if (response.status === 400) csrf = undefined
        if (!response.ok) throw new Error('Ops request failed')
        const next = await response.json() as OpsSummary
        if (!controller.signal.aborted) {
          setSample(next)
          setLastSuccess(new Date().toISOString())
          setFailed(false)
        }
      } catch {
        if (!controller.signal.aborted) setFailed(true)
      } finally { inFlight = false }
    }
    void refresh()
    const timer = window.setInterval(() => void refresh(), 5000)
    return () => { window.clearInterval(timer); controller.abort() }
  }, [source])
  const cards = sample ? [
    ['가동 시간', uptime(sample.uptimeSeconds)], ['시장 배속', `${sample.speed}배`],
    ['접속 수', `${count.format(sample.connections)}개`], ['회원 수', `${count.format(sample.members)}명`],
    ['큐 길이', `${count.format(sample.queueLength)}건`], ['메모리', formatOpsMb(sample.memoryBytes)],
    ['라운드', sample.market.round], ['저널 크기', formatOpsMb(sample.market.journalBytes)],
  ] : []
  const rejects = sample ? Object.entries(sample.rejects).sort((a, b) => b[1] - a[1] || a[0].localeCompare(b[0])) : []
  return <section className="ops-dashboard" aria-labelledby="ops-heading">
    <div className="ops-heading"><div><h2 id="ops-heading">운영 대시보드</h2><p className="muted">실시간 운영 지표 · 5초마다 갱신</p></div>
      {sample && <p className="muted">서버 표본 <time dateTime={sample.atUtc}>{timestamp(sample.atUtc)}</time> (KST)</p>}</div>
    {failed && <p role="alert" className="panel error">운영 정보를 불러오지 못했습니다 · 마지막 성공: {lastSuccess ? <time dateTime={lastSuccess}>{timestamp(lastSuccess)} (KST)</time> : '없음'}</p>}
    {!sample && !failed && <p role="status">운영 정보를 불러오는 중입니다.</p>}
    {sample && <>
      <dl className="ops-cards">{cards.map(([label, value]) => <div className="panel" key={label}><dt>{label}</dt><dd>{value}</dd></div>)}</dl>
      <div className="ops-charts">
        <Trend title="초당 주문·체결" history={sample.history} floor={1} format={(n) => `${decimal.format(n)}건/초`} series={[
          { label: '접수', get: (p) => p.ordersPerSec, color: blue }, { label: '체결', get: (p) => p.tradesPerSec, color: green },
        ]} />
        <Trend title="저널 기록 p99 지연" history={sample.history} floor={0.1} format={formatOpsMs} series={[{ label: 'p99', get: (p) => p.journalP99Ms, color: gold }]} />
        <Trend title="메모리" history={sample.history} floor={mib} format={formatOpsMb} series={[{ label: '작업 집합', get: (p) => p.memoryBytes, color: blue }]} />
        <Trend title="접속 수" history={sample.history} floor={1} format={(n) => `${count.format(n)}개`} series={[{ label: '접속', get: (p) => p.connections, color: green }]} />
      </div>
      <div className="ops-details">
        <section className="panel"><h3>주문 거부 사유</h3><p className="muted">최근 {decimal.format(sample.rates.rejectsPerSec)}건/초 · 막대는 가동 후 누계</p>
          {rejects.length === 0 ? <p>거부 기록 없음</p> : <ul className="ops-bars">{rejects.map(([reason, value]) => <li key={reason}>
            <span>{reason}</span><strong>{count.format(value)}건</strong><div aria-hidden="true"><i style={{ width: `${value / rejects[0][1] * 100}%` }} /></div>
          </li>)}</ul>}</section>
        <section className="panel"><h3>처리 지연 백분위</h3><table aria-label="저널 및 엔진의 처리 지연"><thead><tr><th scope="col">단계</th><th scope="col">p50</th><th scope="col">p95</th><th scope="col">p99</th></tr></thead>
          <tbody>{([['저널', sample.latencyMs.journal], ['엔진', sample.latencyMs.engine]] as const).map(([name, lag]) => <tr key={name}><th scope="row">{name}</th><td>{formatOpsMs(lag.p50)}</td><td>{formatOpsMs(lag.p95)}</td><td>{formatOpsMs(lag.p99)}</td></tr>)}</tbody></table></section>
        <section className="panel"><h3>무결성·백업</h3><dl className="ops-integrity">
          <dt>상태 해시</dt><dd><code>{sample.market.stateHash.slice(0, 12)}</code></dd>
          <dt>원장 해시</dt><dd><code>{sample.market.ledgerHash.slice(0, 12)}</code></dd>
          <dt>시장 순번</dt><dd>{count.format(sample.market.seq)}{sample.market.restoredFromJournal && ' · 저널 복구'}</dd>
          <dt>마지막 백업</dt><dd>{sample.backup.lastCompletedAtUtc ? <time dateTime={sample.backup.lastCompletedAtUtc}>{timestamp(sample.backup.lastCompletedAtUtc)} (KST)</time> : '없음'}</dd>
          <dt>백업 파일</dt><dd>{count.format(sample.backup.files)}개 · 최신 {formatOpsMb(sample.backup.lastBytes)}</dd>
        </dl></section>
      </div>
    </>}
  </section>
}
