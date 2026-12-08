export type Side = 'Buy' | 'Sell'
export type Scenario = 'Calm' | 'FatFinger' | 'PanicSell'
export type Phase = 'Continuous' | 'CallAuction'
export type ViKind = 'Dynamic' | 'Static'
export interface Vi {
  kind: ViKind
  referencePrice: number
  triggerPrice: number
  startMs: number
  scheduledEndMs: number
  ruleId: string
}
export interface Level { price: number; quantity: number; orderCount: number }
export interface BookSnapshot {
  symbol: 'HOGA'; seq: number; logicalTimeMs: number; phase: Phase
  basePrice: number; upperLimit: number; lowerLimit: number; lastPrice: number
  asks: Level[]; bids: Level[]; vi: Vi | null
  expectedPrice?: number | null; expectedQuantity?: number | null
}
export interface Trade {
  symbol: 'HOGA'; seq: number; logicalTimeMs: number; price: number; quantity: number; aggressorSide: Side | null
}
export interface Candle { symbol: 'HOGA'; startMs: number; open: number; high: number; low: number; close: number; volume: number }
interface ViEventFields { kind: ViKind; referencePrice: number; triggerPrice: number; atMs: number; ruleId: string }
export type ViEvent = ViEventFields & ({ type: 'Triggered' } | { type: 'Released'; auctionPrice: number })
export interface MarketReset { symbol: 'HOGA'; atUtc: string; reason: 'Daily' | 'Admin' }
export interface DemoState { speed: number; allowedSpeeds: number[]; participants: { enabled: boolean; count: number }; autoRevertAtUtc: string | null }
export interface DemoBackup { ok: true; completedAtUtc: string; files: { name: string; bytes: number }[] }
export type Mood = 'Calm' | 'Bullish' | 'Bearish' | 'Volatile'
export interface MarketNews { round: string; atLogicalMs: number; kind: 'FatFinger' | 'PanicSell' | 'Headline'; headline: string }
export interface MarketMood { round: string; mood: Mood; news: MarketNews[] }
export interface Messages { marketMood: MarketMood; marketNews: MarketNews; demoState: DemoState; accountUpdate: Account; marketReset: MarketReset; bookSnapshot: BookSnapshot; trade: Trade; candle: Candle; viEvent: ViEvent }
export type MarketMessage = { [K in keyof Messages]: { type: K; data: Messages[K] } }[keyof Messages]
export interface OrderRequest { side: Side; price: number; quantity: number }
export type OrderResponse =
  | { orderId: string; accepted: true; reason: null; ruleId: null }
  | { orderId: null; accepted: false; reason: string; ruleId: string | null }
export interface CancelResponse { orderId: string; cancelled: boolean; reason: string | null }
export interface Explanation {
  orderId: string
  status: 'Resting' | 'WaitingAuction' | 'Filled' | 'PartiallyFilled' | 'Rejected' | 'Cancelled'
  side: Side; price: number; remainingQuantity: number
  queueAhead: { orders: number; quantity: number } | null
  reason: string | null; ruleId: string | null; message: string
}
export interface ExperimentRun {
  viEnabled: boolean; series: { timeMs: number; price: number }[]; viEvents: ViEvent[]; minPrice: number; maxPrice: number; minAtMs: number; maxAtMs: number
}
export interface Experiment { id: string; seed: number; scenario: Scenario; runs: ExperimentRun[] }
export interface ExperimentSeed { seed: number; minOn: number; minOff: number; delta: number; viTriggers: number }
export interface ExperimentScenarioSummary {
  scenario: Scenario
  deltaQuantiles: { min: number; p25: number; median: number; p75: number; max: number }
  counts: { viWorse: number; tie: number; viBetter: number }
  runsEndingInVi: { viOn: number; viOff: number }
  seeds: ExperimentSeed[]
}
export interface ExperimentSummary {
  generatedBy: string
  seeds: { from: number; to: number }
  durationMs: number
  demo: { scenario: Scenario; seed: number; rule: string }
  scenarios: ExperimentScenarioSummary[]
  caveat: string
}
export interface StateHash { seq: number; stateHash: string; ledgerHash: string; restoredFromJournal: boolean }
/** v0.7.1: 강제 종료 응답. 처리 루프 안 같은 순번에서 잰 복구 전후 해시(서버 모드만). */
export interface CrashHashes { seq: number; stateHash: string; ledgerHash: string }
export interface CrashResult { ok: boolean; seq?: number; before?: CrashHashes; after?: CrashHashes }

export interface User { id: string; nickname: string; isAdmin: boolean }
export interface Profile extends User { email: string }
export interface Login { email: string; password: string }
export interface Registration extends Login { nickname: string }
export interface Account { isDemo?: boolean;
  round: string; cash: number; cashOnHold: number; shares: number; sharesOnHold: number
  initialValuation: number; lastPrice: number; valuation: number; pnl: number; returnBp: number
}
export interface AccountOrder extends OrderRequest {
  orderId: string; filledQuantity: number; remainingQuantity: number; status: Explanation['status']; createdAtMs: number
}
export interface AccountTrade extends OrderRequest { orderId: string; logicalTimeMs: number }
export interface RankingPosition { isDemo?: boolean; rank: number; returnBp: number; valuation: number; roundPoints?: number; rankBonus?: number }
export interface Ranking { round: string; updatedAtUtc: string; entries: (RankingPosition & { nickname: string })[]; me: RankingPosition | null }

export type Tier = 'coin' | 'small' | 'mid' | 'large' | 'blueChip' | 'leader' | (string & Record<never, never>)
export interface SeasonPosition { rank: number; points: number; rounds: number; bestRound: number; tier: Tier }
export interface SeasonEntry extends SeasonPosition { nickname: string }
export interface Season {
  season: string; startsRound: string; endsRound: string; updatedAtUtc: string
  entries: SeasonEntry[]; me: (SeasonPosition & { nextTierAt: number | null }) | null
}
export interface MyAchievement { code: string; round: string; achievedAtUtc: string }
export interface MyRound { round: string; rank: number; returnBp: number; roundPoints: number; rankBonus: number; tradeCount: number }
export interface MySeason { season: string; rank: number; points: number; tier: Tier }
export interface LastRound {
  newAchievements?: string[]
  round: string; rank: number; returnBp: number; roundPoints: number; rankBonus: number; tierBefore: Tier; tierAfter: Tier
}
export interface MySummary {
  season: string; tier: Tier; seasonPoints: number; seasonRank: number | null; nextTierAt: number | null; lastRound: LastRound | null
}
