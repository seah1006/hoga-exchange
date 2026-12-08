import { useState } from 'react'
import type { LastRound } from './api/contract'
import { formatReturn } from './Members'
import { achievementName } from './achievements'
import { tierName } from './tiers'
import './Season.css'

// 저장소가 막혀도 탭을 새로 열기 전까지 사용자별로 닫은 라운드를 기억한다.
const seenInSession = new Map<string, string>()

export function LastRoundCard({ userId, result }: { userId?: string; result?: LastRound | null }) {
  if (!userId || !result) return null
  return <RoundResult key={JSON.stringify([userId, result.round])} userId={userId} result={result} />
}

function RoundResult({ userId, result }: { userId: string; result: LastRound }) {
  const storageKey = `hoga.lastRoundSeen.${userId}`
  const [seen, setSeen] = useState(() => {
    if (seenInSession.get(userId) === result.round) return true
    try { return localStorage.getItem(storageKey) === result.round } catch { return false }
  })
  if (seen) return null
  function close() {
    try { localStorage.setItem(storageKey, result.round); seenInSession.delete(userId) }
    catch { seenInSession.set(userId, result.round) }
    setSeen(true)
  }
  const { round, rank, returnBp, roundPoints, rankBonus, tierBefore, tierAfter } = result
  return <section className="panel last-round" aria-labelledby="last-round-title">
    <div className="row last-round-heading"><h2 id="last-round-title">지난 라운드 결과</h2><button onClick={close}>닫기</button></div>
    <p>{round} · {rank}위 · 수익률 {formatReturn(returnBp)}</p>
    <p>라운드 점수 {roundPoints + rankBonus}점{rankBonus > 0 && ` (보너스 +${rankBonus})`}</p>
    <p>등급 {tierName(tierBefore)}{tierBefore === tierAfter ? ' 유지' : ` → ${tierName(tierAfter)}`}</p>
    {!!result.newAchievements?.length && <p>새 업적: {result.newAchievements.map(achievementName).join(', ')}</p>}
  </section>
}
