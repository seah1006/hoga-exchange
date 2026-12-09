import type { ReactNode } from 'react'
import type { Tier } from './api/contract'
import { tierName, tiers } from './tiers'

// 화면 장식용 아이콘과 시각 요소. 모두 aria-hidden이라 화면 읽기 프로그램의 이름·순서는 바뀌지 않는다.
const paths: Record<string, ReactNode> = {
  market: <><path d="M6 4v16M12 3v18M18 6v12" /><rect x="4" y="8" width="4" height="7" rx="1" /><rect x="10" y="6" width="4" height="9" rx="1" /><rect x="16" y="9" width="4" height="5" rx="1" /></>,
  ranking: <><path d="M8 21h8M12 17v4M7 4h10v5a5 5 0 0 1-10 0z" /><path d="M7 6H4a3 3 0 0 0 3 4M17 6h3a3 3 0 0 1-3 4" /></>,
  season: <><rect x="3" y="5" width="18" height="16" rx="2" /><path d="M3 10h18M8 3v4M16 3v4" /><path d="m9.5 15 2 2 3.5-4" /></>,
  record: <><circle cx="12" cy="9" r="6" /><path d="m8.5 14-1.5 7 5-3 5 3-1.5-7" /></>,
  lab: <><path d="M9 3h6M10 3v6L4.5 19a1.5 1.5 0 0 0 1.3 2h12.4a1.5 1.5 0 0 0 1.3-2L14 9V3" /><path d="M7 15h10" /></>,
  ops: <><path d="M4 18a8 8 0 1 1 16 0" /><path d="m12 18 4-6" /></>,
  demo: <><circle cx="12" cy="12" r="9" /><path d="m10 8 6 4-6 4z" /></>,
  lock: <><rect x="5" y="11" width="14" height="10" rx="2" /><path d="M8 11V8a4 4 0 0 1 8 0v3" /></>,
  bolt: <path d="M13 2 4 14h7l-1 8 9-12h-7z" />,
  // 업적
  firstFill: <><circle cx="12" cy="12" r="9" /><path d="m8 12 3 3 5-6" /></>,
  auctionFill: <><path d="M6 3h12M6 21h12M7 3c0 5 10 5 10 9s-10 4-10 9M17 3c0 5-10 5-10 9s10 4 10 9" /></>,
  priceLimit: <><path d="M12 3 4 6v6c0 5 3.5 8 8 9 4.5-1 8-4 8-9V6z" /><path d="M9 12h6" /></>,
  queueFill: <><circle cx="5" cy="12" r="2" /><circle cx="12" cy="12" r="2" /><circle cx="19" cy="12" r="2" /><path d="M3 18h18" /></>,
  contrarian: <><path d="M3 7l6 6 4-4 8 8" /><path d="M15 17h6v-6" /></>,
  streak7: <path d="M12 3c1 4 5 5 5 10a5 5 0 0 1-10 0c0-3 2-4 2-6 1 1 2 2 2 4 1-2 1-5 1-8z" />,
  // 등급
  coin: <><circle cx="12" cy="12" r="8" /><path d="M8.5 9l1.5 6 2-5 2 5 1.5-6M8 12h8" /></>,
  small: <><path d="M12 21v-9" /><path d="M12 12c0-4-3-6-7-6 0 4 3 6 7 6zM12 14c0-4 3-6 7-6 0 4-3 6-7 6z" /></>,
  mid: <><path d="M4 20h16" /><rect x="5" y="12" width="3" height="8" /><rect x="10.5" y="8" width="3" height="12" /><rect x="16" y="4" width="3" height="16" /></>,
  large: <><path d="M3 21h18M5 21V8l7-5 7 5v13" /><path d="M9 21v-6h6v6M9 10h.01M15 10h.01" /></>,
  blueChip: <><path d="M6 3h12l3 6-9 12L3 9z" /><path d="M3 9h18M9 3l3 6 3-6M12 9v12" /></>,
  leader: <><path d="M3 8l4 4 5-7 5 7 4-4-2 11H5z" /><path d="M5 21h14" /></>,
}

export function Icon({ name, className = 'icon' }: { name: string; className?: string }) {
  return <svg className={className} viewBox="0 0 24 24" aria-hidden="true" focusable="false" fill="none" stroke="currentColor" strokeWidth={1.8} strokeLinecap="round" strokeLinejoin="round">{paths[name]}</svg>
}

export function Logo() {
  return <svg className="logo" viewBox="0 0 48 48" aria-hidden="true" focusable="false">
    <defs><linearGradient id="logo-fill" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stopColor="#ffd34d" /><stop offset="1" stopColor="#ff7a45" /></linearGradient></defs>
    <rect x="2" y="2" width="44" height="44" rx="12" fill="url(#logo-fill)" />
    <path d="M14 12v24M24 9v30M34 14v20" stroke="#1a1030" strokeWidth="2.4" strokeLinecap="round" />
    <rect x="10.5" y="18" width="7" height="12" rx="2" fill="#1a1030" />
    <rect x="20.5" y="14" width="7" height="14" rx="2" fill="#fff4d6" stroke="#1a1030" strokeWidth="2" />
    <rect x="30.5" y="19" width="7" height="9" rx="2" fill="#1a1030" />
  </svg>
}

/** 등급 배지: 아이콘 + 등급 이름. 이름 텍스트는 그대로 남긴다. */
export function TierBadge({ tier, size }: { tier: Tier; size?: 'lg' }) {
  return <span className={`tier-badge tier-${tier}${size ? ` tier-${size}` : ''}`}><Icon name={tier} />{tierName(tier)}</span>
}

/** 등급 사다리: 현재 등급을 강조하고 다음 등급까지 진행 막대를 보여 준다. */
export function TierLadder({ tier, points, nextAt }: { tier?: Tier; points?: number; nextAt?: number | null }) {
  const index = tiers.findIndex((item) => item.code === tier)
  const floor = index >= 0 ? Number(tiers[index].range.split(/[~+]/)[0]) : 0
  const progress = nextAt == null || points == null ? 1 : Math.max(0, Math.min(1, (points - floor) / Math.max(1, nextAt - floor)))
  return <div className="tier-ladder" aria-hidden="true">
    <ol>{tiers.map((item, i) => <li key={item.code} className={`tier-${item.code}${i === index ? ' current' : ''}${index >= 0 && i < index ? ' passed' : ''}`}>
      <span className="tier-orb"><Icon name={item.code} /></span><b>{item.name}</b><small>{item.range}</small>
    </li>)}</ol>
    {index >= 0 && <div className="tier-progress"><span style={{ width: `${Math.round(progress * 100)}%` }} /></div>}
  </div>
}

export function RankMedal({ rank, decorative }: { rank: number; decorative?: boolean }) {
  return <span className={`rank-medal${rank <= 3 ? ` medal-${rank}` : ''}`} aria-hidden={decorative || undefined}>{rank}</span>
}

type PodiumEntry = { rank: number; nickname: string; detail: string }
/** 상위 3명 시상대. 표에 같은 정보가 있어 장식으로만 둔다. */
export function Podium({ entries }: { entries: PodiumEntry[] }) {
  const top = entries.filter((entry) => entry.rank <= 3).slice(0, 3)
  if (top.length < 2) return null
  const order = [top[1], top[0], top[2]].filter(Boolean)
  return <div className="podium" aria-hidden="true">{order.map((entry) =>
    <div key={entry.rank} className={`podium-step step-${entry.rank}`}>
      <span className="podium-avatar">{entry.nickname.slice(0, 1)}</span>
      <span className="podium-name">{entry.nickname}</span>
      <span className={`podium-detail${entry.detail.startsWith('-') ? ' down' : ''}`}>{entry.detail}</span>
      <span className="podium-block">{entry.rank}</span>
    </div>)}
  </div>
}

/** 기준가 대비 등락. */
export function PriceChange({ last, base }: { last: number; base: number }) {
  if (!base) return null
  const diff = last - base
  const bp = Math.trunc(diff * 10_000 / base)
  const dir = diff > 0 ? 'up' : diff < 0 ? 'down' : 'flat'
  const pct = (Math.abs(bp) / 100).toFixed(2)
  return <span className={`price-change ${dir}`} aria-hidden="true">{dir === 'up' ? '▲' : dir === 'down' ? '▼' : '−'} {Math.abs(diff).toLocaleString('ko-KR')} ({dir === 'down' ? '-' : dir === 'up' ? '+' : ''}{pct}%)</span>
}
