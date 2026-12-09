import { formatPrice } from './format'
import { Icon } from './GameVisuals'

// 종목 목록 (G08 화면만). 실제 거래는 HOGA 한 종목이고, 나머지는 여러 종목 구현(G07, 발표 뒤) 전까지 '상장 예정'으로만 보인다.
// 종목 이름·코드는 임의 지정.
export const upcomingStocks = [
  { code: 'BITE', name: '한입푸드', sector: '식품' },
  { code: 'VOLT', name: '번개에너지', sector: '에너지' },
  { code: 'NURI', name: '누리바이오', sector: '바이오' },
  { code: 'WAVE', name: '파도게임즈', sector: '게임' },
] as const

export function StockList({ lastPrice, basePrice }: { lastPrice: number; basePrice: number }) {
  const diff = lastPrice - basePrice
  const bp = basePrice ? Math.trunc(diff * 10_000 / basePrice) : 0
  const dir = diff > 0 ? 'up' : diff < 0 ? 'down' : 'flat'
  return <nav className="stock-list" aria-label="종목 목록">
    <button type="button" className="stock-card active" aria-current="true">
      <span className="stock-code">HOGA</span>
      <span className="stock-name">호가전자 <small>대표 종목</small></span>
      <span className={`stock-price ${dir}`}>{formatPrice(lastPrice)} <small>{dir === 'up' ? '▲' : dir === 'down' ? '▼' : ''}{(Math.abs(bp) / 100).toFixed(2)}%</small></span>
    </button>
    {upcomingStocks.map(({ code, name, sector }) => <button type="button" key={code} className="stock-card upcoming" disabled title="여러 종목 거래는 준비 중입니다">
      <span className="stock-code">{code}</span>
      <span className="stock-name">{name} <small>{sector}</small></span>
      <span className="stock-soon"><Icon name="lock" />상장 예정</span>
    </button>)}
  </nav>
}
