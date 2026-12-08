import type { MarketNews, Mood } from './api/contract'
import { formatTime } from './format'

const labels: Record<Mood, string> = { Calm: '평온', Bullish: '강세', Bearish: '약세', Volatile: '출렁임' }

export function MarketMoodBadge({ mood }: { mood: Mood }) {
  return <div><b className="badge">오늘의 장세: {labels[mood]}</b></div>
}

export function MarketNewsNotice({ news }: { news: MarketNews }) {
  return <aside className="panel market-news-notice" role="status" aria-label="새 장중 뉴스"><strong>장중 뉴스</strong> · {news.headline}</aside>
}

export function MarketNewsList({ news }: { news: MarketNews[] }) {
  const sorted = [...news].sort((a, b) => b.atLogicalMs - a.atLogicalMs)
  return <section className="panel market-news" aria-labelledby="market-news-heading">
    <h2 id="market-news-heading">장중 뉴스</h2>
    {sorted.length ? <ul>{sorted.map((item) => <li key={item.atLogicalMs}>
      <time className="muted" title="논리 시각">{formatTime(item.atLogicalMs)}</time> {item.headline}
    </li>)}</ul> : <p className="muted">아직 발표된 뉴스가 없습니다.</p>}
  </section>
}
