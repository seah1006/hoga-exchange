import { useEffect, useState } from 'react'
import type { Season as SeasonData } from './api/contract'
import type { MemberSource } from './api/marketSource'
import { authError } from './Members'
import { formatSeasonRemaining, seasonRemainingMs } from './roundClock'
import { tierName, tiers } from './tiers'
import { useGameClock } from './useGameClock'
import { Podium, RankMedal, TierBadge, TierLadder } from './GameVisuals'
import './Season.css'

function SeasonCountdown({ endsRound }: { endsRound: string }) {
  const now = useGameClock(60_000)
  return <p className="muted">{formatSeasonRemaining(seasonRemainingMs(endsRound, now))}</p>
}

export function Season({ source, reset = 0 }: { source: MemberSource; reset?: number }) {
  const [selected, select] = useState('')
  const [seasons, setSeasons] = useState<string[]>([])
  const [listError, setListError] = useState('')
  const [retries, retry] = useState(0)
  const [state, setState] = useState<{ source: MemberSource; key: string; data?: SeasonData | null; error?: string }>()
  const key = `${selected}/${reset}/${retries}`
  useEffect(() => {
    let live = true
    void source.getSeasons?.().then((list) => { if (live) { setSeasons(list); setListError('') } }, (error) => { if (live) setListError(authError(error)) })
    return () => { live = false }
  }, [source, reset, retries])
  useEffect(() => {
    let live = true
    void source.getSeason?.(selected || undefined).then((data) => { if (live) setState({ source, key, data }) }, (error) => { if (live) setState({ source, key, error: authError(error) }) })
    return () => { live = false }
  }, [source, selected, key])
  const active = state?.key === key && state.source === source ? state : undefined
  const data = active?.data
  const retryButton = <button onClick={() => retry((count) => count + 1)}>다시 시도</button>
  return <section className="panel ranking season"><h2>시즌</h2>
    {source.getSeason ? <>
      <label>조회할 시즌<select value={selected} onChange={(event) => select(event.target.value)}><option value="">현재 시즌</option>{seasons.map((season) => <option key={season}>{season}</option>)}</select></label>
      {listError && <p className="error" role="alert">지난 시즌 조회: {listError} {retryButton}</p>}
      {!active && <p role="status">시즌 불러오는 중</p>}
      {active?.error && <p className="error" role="alert">{active.error} {retryButton}</p>}
      {data === null && <p>해당 시즌이 없습니다.</p>}
      {data && <>
        <p className="muted">{data.season} · {data.startsRound} ~ {data.endsRound}</p>
        {!selected && <SeasonCountdown endsRound={data.endsRound} />}
        {data.me && <p className="ranking-me">{selected ? '최종 점수' : '내 시즌 점수'} {data.me.points}점 · {tierName(data.me.tier)}
          {!selected && ` · ${data.me.nextTierAt === null ? '최고 등급' : `다음 등급까지 ${data.me.nextTierAt - data.me.points}점`}`}
        </p>}
        {!selected && <TierLadder tier={data.me?.tier} points={data.me?.points} nextAt={data.me?.nextTierAt} />}
        <Podium entries={data.entries.map((entry) => ({ rank: entry.rank, nickname: entry.nickname, detail: `${entry.points}점` }))} />
        {data.entries.length === 0 ? <p>아직 이번 시즌 기록이 없습니다 · 체결 1건 이상이면 라운드 점수를 받습니다</p> : <div className="season-table"><table><caption>상위 50명</caption>
          <thead><tr><th scope="col">순위</th><th scope="col">닉네임</th><th scope="col">시즌 점수</th><th scope="col">참가 라운드</th><th scope="col">등급</th></tr></thead>
          <tbody>{data.entries.slice(0, 50).map((entry) => <tr key={entry.rank} className={entry.rank === data.me?.rank ? 'ranking-me' : undefined}><td><RankMedal rank={entry.rank} /></td><td>{entry.nickname}{entry.rank === data.me?.rank && <small> (나)</small>}</td><td>{entry.points}</td><td>{entry.rounds}</td><td><TierBadge tier={entry.tier} /></td></tr>)}</tbody>
        </table></div>}
      </>}
    </> : <p>이 서버에서는 시즌 순위를 볼 수 없습니다.</p>}
    <details className="season-tiers"><summary>등급 기준표</summary><table><thead><tr><th scope="col">등급</th><th scope="col">시즌 점수</th></tr></thead><tbody>{tiers.map(({ code, name, range }) => <tr key={code}><td>{name}</td><td>{range}</td></tr>)}</tbody></table></details>
  </section>
}
