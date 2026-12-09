import { useEffect, useId, useState } from 'react'
import type { MyAchievement, MyRound, MySeason } from './api/contract'
import type { MemberSource } from './api/marketSource'
import { achievements } from './achievements'
import { authError } from './Members'
import { tierName } from './tiers'
import './MyRecord.css'
import { Icon } from './GameVisuals'

type Records = { rounds: MyRound[]; seasons: MySeason[]; earned: MyAchievement[] }

export function MyRecord({ source, reset = 0 }: { source: MemberSource; reset?: number }) {
  const [retries, retry] = useState(0)
  const [state, setState] = useState<{ source: MemberSource; key: string; data?: Records; error?: string }>()
  const key = `${reset}/${retries}`
  const supported = Boolean(source.getMyRounds && source.getMySeasons && source.getMyAchievements)
  useEffect(() => {
    if (!source.getMyRounds || !source.getMySeasons || !source.getMyAchievements) return
    let live = true
    void Promise.all([source.getMyRounds(), source.getMySeasons(), source.getMyAchievements()]).then(
      ([rounds, seasons, earned]) => { if (live) setState({ source, key, data: { rounds, seasons, earned } }) },
      (error) => { if (live) setState({ source, key, error: authError(error) }) },
    )
    return () => { live = false }
  }, [source, key])
  const active = state?.source === source && state.key === key ? state : undefined
  const data = active?.data
  const earned = new Map(data?.earned.map((item) => [item.code, item]))
  return <section className="panel my-record"><h2>내 기록</h2>
    {!supported && <p>이 서버에서는 내 기록을 볼 수 없습니다.</p>}
    {supported && !active && <p role="status">내 기록 불러오는 중</p>}
    {active?.error && <p className="error" role="alert">{active.error} <button onClick={() => retry((count) => count + 1)}>다시 시도</button></p>}
    {data && <>
      <h3>라운드별 점수</h3>
      {data.rounds.length ? <ScoreChart rounds={data.rounds} /> : <p>아직 라운드 기록이 없습니다.</p>}
      <h3>지난 시즌</h3>
      {data.seasons.length ? <ul className="record-list season-badges">{data.seasons.map(({ season, rank, tier, points }) =>
        <li key={season} className="badge">{season} · {tierName(tier)} · {rank}위 · {points}점</li>,
      )}</ul> : <p>아직 확정 시즌 기록이 없습니다.</p>}
      <h3>업적</h3>
      <ul className="record-list achievement-list">{achievements.map(({ code, name, condition, lesson }) => {
        const item = earned.get(code)
        return <li key={code} className={item ? 'achievement earned' : 'achievement muted'}>
          <span className="achievement-icon"><Icon name={code} /></span>
          <strong>{name}</strong>
          <p>{item ? <>달성 · <time dateTime={item.round}>{item.round}</time></> : '미달성'}</p>
          <p>{condition}</p><p>배우는 것: {lesson}</p>
        </li>
      })}</ul>
    </>}
  </section>
}

function ScoreChart({ rounds }: { rounds: MyRound[] }) {
  const description = useId()
  // 임의 지정: 가로 막대 치수. 날짜/점수가 모바일에서도 잘리지 않도록 최소 너비를 둔다.
  const x = 100, width = 250, rowHeight = 28, top = 32
  const max = Math.max(1, ...rounds.map((r) => r.roundPoints + r.rankBonus))
  const height = top + rounds.length * rowHeight
  return <figure className="record-chart">
    <figcaption><span className="score-key">기본 점수</span> <span className="bonus-key">순위 보너스</span></figcaption>
    <div className="record-chart-scroll"><svg role="img" aria-label="라운드 점수 막대 그래프" aria-describedby={description} viewBox={`0 0 455 ${height}`}>
      <desc id={description}>{rounds.map((r) => `${r.round}: 기본 ${r.roundPoints}점, 보너스 ${r.rankBonus}점`).join('. ')}</desc>
      <text x={0} y={16}>라운드 날짜</text><text x={x} y={16}>0</text><text x={x + width} y={16} textAnchor="end">{max}점</text>
      <line x1={x} x2={x + width} y1={21} y2={21} /><line x1={x} x2={x} y1={21} y2={height - 8} />
      {rounds.map(({ round, roundPoints, rankBonus }, index) => {
        const y = top + index * rowHeight, base = roundPoints * width / max, bonus = rankBonus * width / max
        return <g key={round}>
          <text x={0} y={y + 13}>{round}</text>
          <rect className="record-score" x={x} y={y} width={base} height={16} />
          {bonus > 0 && <rect className="record-bonus" x={x + base} y={y} width={bonus} height={16} />}
          <text x={x + base + bonus + 7} y={y + 13}>{roundPoints + rankBonus}점{rankBonus > 0 && ` (+${rankBonus})`}</text>
        </g>
      })}
    </svg></div>
  </figure>
}
