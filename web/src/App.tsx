import { useCallback, useEffect, useRef, useState } from 'react'
import type { BookSnapshot, Candle, DemoState, MarketMood, MarketNews, MySummary, Trade, User } from './api/contract'
import { MarketMoodBadge, MarketNewsList, MarketNewsNotice } from './MarketNews'
import type { MarketConnection, MemberSource } from './api/marketSource'
import { CandleChart } from './CandleChart'
import { OrderBook, TradeList, ViBanner } from './MarketPanels'
import { Admin } from './DemoPanels'
import { Experiments } from './Experiments'
import { OpsDashboard } from './OpsDashboard'
import { DemoShowcase, type DemoDestination } from './DemoShowcase'
import { MemberOrders } from './MemberOrders'
import { AuthDialog, Privacy, RankingPanel, authError, roundNotice } from './Members'
import type { AuthMode } from './Members'
import { formatPrice, formatTime } from './format'
import { Season } from './Season'
import { MyRecord } from './MyRecord'
import { LastRoundCard } from './LastRoundCard'
import { formatRoundRemaining, roundRemainingMs } from './roundClock'
import { Icon, Logo, PriceChange, TierBadge } from './GameVisuals'
import { StockList } from './StockList'
import { useGameClock } from './useGameClock'
import { Onboarding, initialOnboarding, onboardingCopy, saveOnboarding, type OnboardingState } from './Onboarding'

function RoundCountdown() {
  const now = useGameClock(1000)
  return <div className="round-countdown" role="timer" aria-label="라운드 종료까지" title="서울 05:00 기준"><span>라운드 종료까지</span><b>{formatRoundRemaining(roundRemainingMs(now))}</b></div>
}

const connectionLabels: Record<MarketConnection, string> = {
  connecting: '시세 서버 연결 중', syncing: '시세 동기화 중', connected: '시세 서버 연결됨', reconnecting: '시세 서버 재연결 중', disconnected: '시세 서버 연결 끊김',
}

export function App({ source, speed }: { source: MemberSource; speed?: number }) {
  const server = source.subscribeConnection !== undefined
  const [connection, setConnection] = useState<MarketConnection>('connecting')
  const [book, setBook] = useState<BookSnapshot>()
  const [candles, setCandles] = useState<Candle[]>([])
  const [trades, setTrades] = useState<(Trade & { receipt: number })[]>([])
  const nextTradeReceipt = useRef(0)
  const [resetCount, setResetCount] = useState(0)
  const [price, setPrice] = useState('')
  const [selectedView, setView] = useState<'market' | 'comparison' | 'ranking' | 'season' | 'record' | 'privacy' | 'ops' | 'demo'>('market')
  const [demo, setDemo] = useState<DemoState>()
  const [moodState, setMoodState] = useState<{ source: MemberSource; mood: MarketMood }>()
  const [newsNotice, setNewsNotice] = useState<{ source: MemberSource; news: MarketNews }>()
  const mood = moodState?.source === source ? moodState.mood : undefined
  const notice = newsNotice?.source === source && newsNotice.news.round === mood?.round ? newsNotice.news : undefined
  const [demoOpened, setDemoOpened] = useState(false)
  const [demoUnavailable, setDemoUnavailable] = useState(false)
  const [orderExample, setOrderExample] = useState(0)
  const closeDemo = useCallback(() => { setDemoUnavailable(true); setDemoOpened(false) }, [])
  const [user, setUser] = useState<User | null>()
  const [onboarding, setOnboarding] = useState<OnboardingState>()
  const marketScreen = useRef<HTMLDivElement>(null)
  const marketSummary = useRef<HTMLElement>(null)
  const onboardingHeading = useRef<HTMLHeadingElement>(null)
  const onboardingFocus = useRef<'guide' | 'market'>(undefined)
  const view = selectedView === 'record' && !user ? 'market' : selectedView
  const [summaryState, setSummaryState] = useState<{ user: User; source: MemberSource; data: MySummary | null }>()
  const summary = user && summaryState?.user === user && summaryState.source === source ? summaryState.data : null
  const [roundChange, setRoundChange] = useState(0)
  useEffect(() => {
    if (!user || !source.getMySummary) return
    let boundaryTimer: ReturnType<typeof setTimeout>
    function scheduleBoundary() {
      boundaryTimer = setTimeout(() => {
        setRoundChange((count) => count + 1)
        scheduleBoundary()
      }, roundRemainingMs(Date.now()))
    }
    scheduleBoundary()
    return () => clearTimeout(boundaryTimer)
  }, [source, user])
  useEffect(() => {
    if (!user || !source.getMySummary) return
    const summaryUser = user
    const readSummary = source.getMySummary.bind(source)
    let live = true
    let retryTimer: ReturnType<typeof setTimeout> | undefined
    async function load(retriesLeft: number) {
      try {
        const data = await readSummary()
        if (live) setSummaryState({ user: summaryUser, source, data })
      } catch {
        if (!live) return
        setSummaryState({ user: summaryUser, source, data: null })
        if (retriesLeft > 0) retryTimer = setTimeout(() => void load(retriesLeft - 1), 30_000)
      }
    }
    void load(3)
    return () => { live = false; clearTimeout(retryTimer) }
  }, [source, user, resetCount, roundChange])
  const [sessionError, setSessionError] = useState('')
  const [sessionRetry, retrySession] = useState(0)
  const [auth, setAuth] = useState<AuthMode>()
  const [logoutBusy, setLogoutBusy] = useState(false)
  const profileMenu = useRef<HTMLDetailsElement>(null)
  const sessionVersion = useRef(0)
  const activeUserId = useRef<string>(undefined)
  const updateUser = useCallback((next: User | null) => {
    if (activeUserId.current !== next?.id) {
      activeUserId.current = next?.id
      setOnboarding(next ? initialOnboarding(next.id) : undefined)
      setView((current) => current === 'record' ? 'market' : current)
    }
    setUser(next)
  }, [])
  useEffect(() => {
    let live = true
    const version = sessionVersion.current
    const isCurrent = () => live && version === sessionVersion.current
    void source.refreshCsrf().catch(() => { /* 다음 변경 요청에서 재시도한다. */ })
    void source.getMe().then((profile) => { if (isCurrent()) { updateUser(profile); setSessionError('') } }, (error) => { if (isCurrent()) { updateUser(null); setSessionError(authError(error)) } })
    return () => { live = false }
  }, [source, sessionRetry, updateUser])
  function changed(next: User | null) {
    sessionVersion.current++
    if (profileMenu.current) profileMenu.current.open = false
    if (!next?.isAdmin) {
      setView((current) => current === 'ops' || current === 'demo' ? 'market' : current)
      setDemoOpened(false); setDemoUnavailable(false)
    }
    updateUser(next); setSessionError(''); setPrice(''); setOrderExample(0)
  }
  async function logout() {
    if (logoutBusy) return
    setLogoutBusy(true); setSessionError('')
    try { await source.logout(); changed(null) } catch (error) { setSessionError(authError(error)) }
    finally { setLogoutBusy(false) }
  }
  const requestLogin = () => setAuth('login')
  const step = onboarding?.step !== 'done' ? onboarding?.step : undefined
  const onboardingUserId = onboarding?.userId
  const markFilled = useCallback(() => {
    setOnboarding((current) => current && current.userId === onboardingUserId && current.step !== 'done' && !current.filled
      ? { ...current, filled: true } : current)
  }, [onboardingUserId])
  useEffect(() => {
    const target = onboardingFocus.current
    if (!target || view !== 'market') return
    onboardingFocus.current = undefined
    const node = target === 'guide' ? onboardingHeading.current : marketSummary.current ?? marketScreen.current
    node?.focus()
  }, [onboarding, view])
  function advance(from: 'book' | 'order', orderId?: string) {
    setOnboarding((current) => current?.userId === onboarding?.userId && current?.step === from
      ? { ...current, step: from === 'book' ? 'order' : 'fill', orderId }
      : current)
  }
  function finish() {
    if (!onboarding || activeUserId.current !== onboarding.userId) return
    saveOnboarding(onboarding.userId)
    onboardingFocus.current = 'market'
    setOnboarding({ userId: onboarding.userId, step: 'done' })
  }
  function replay() {
    if (!user) return
    if (profileMenu.current) profileMenu.current.open = false
    setView('market')
    onboardingFocus.current = 'guide'
    setOnboarding({ userId: user.id, step: 'book' })
  }

  useEffect(() => {
    let lastBookSeq: number | undefined
    let awaitingFirstSnapshot = false
    const clearHistory = () => { setCandles([]); setTrades([]) }
    const clearMarket = () => {
      clearHistory(); setPrice(''); setOrderExample(0); setResetCount((count) => count + 1)
    }
    let noticeTimer: ReturnType<typeof setTimeout> | undefined
    let moodState: MarketMood | undefined
    const clearNotice = () => { clearTimeout(noticeTimer); setNewsNotice(undefined) }
    const clearMood = () => { moodState = undefined; setMoodState(undefined); clearNotice() }
    const unsubscribeConnection = source.subscribeConnection?.((status) => {
      if (status === 'syncing') { clearHistory(); clearMood(); awaitingFirstSnapshot = true }
      setConnection(status)
    })
    const unsubscribe = source.subscribe((message) => {
      if (message.type === 'demoState') setDemo(message.data)
      if (message.type === 'marketMood') {
        moodState = message.data
        setMoodState({ source, mood: moodState })
        clearNotice()
      }
      if (message.type === 'marketNews') {
        const news = message.data
        if (news.round === moodState?.round && !moodState.news.some((item) => item.atLogicalMs === news.atLogicalMs)) {
          moodState = { ...moodState, news: [...moodState.news, news] }
          setMoodState({ source, mood: moodState })
          clearTimeout(noticeTimer)
          setNewsNotice({ source, news })
          noticeTimer = setTimeout(() => setNewsNotice(undefined), 5_000)
        }
      }
      if (message.type === 'marketReset') {
        lastBookSeq = undefined
        setBook(undefined); clearMarket(); clearMood()
      }
      if (message.type === 'bookSnapshot') {
        if (awaitingFirstSnapshot && lastBookSeq !== undefined && message.data.seq < lastBookSeq) clearMarket()
        awaitingFirstSnapshot = false
        lastBookSeq = message.data.seq
        setBook(message.data)
      }
      if (message.type === 'trade') {
        const trade = { ...message.data, receipt: nextTradeReceipt.current++ }
        // 서버의 연결별 이력과 라이브는 겹치지 않고, 한 명령의 seq에 여러 체결이 있을 수 있다.
        setTrades((old) => [trade, ...(server ? old : old.filter(({ seq }) => seq !== trade.seq))].slice(0, server ? 50 : 6))
      }
      if (message.type === 'candle') setCandles((old) => {
        const next = [...old.filter((bar) => bar.startMs !== message.data.startMs), message.data].sort((a, b) => a.startMs - b.startMs)
        return server ? next : next.slice(-60)
      })
    })
    return () => { unsubscribeConnection?.(); unsubscribe(); clearTimeout(noticeTimer) }
  }, [source, server])
  function goDemo(destination: DemoDestination) {
    if (destination === 'comparison' || destination === 'ranking') { setView(destination); return }
    setView('market')
    if (destination === 'invalidOrder') { setPrice('13050'); setOrderExample((count) => count + 1) }
    if (destination === 'account' || destination === 'invalidOrder') requestAnimationFrame(() =>
      document.querySelector(destination === 'account' ? '[aria-label="내 계좌"]' : '.order-entry')?.scrollIntoView?.({ block: 'nearest' }))
  }
  return <main>
    <header><div className="brand"><Logo /><div><span className="eyebrow">주식 투자 경쟁 게임 · {server ? '서버 데이터' : '목 데이터'}</span><h1>호가전쟁</h1></div></div>
      <nav className="row" aria-label="화면 선택"><button aria-pressed={view === 'market'} onClick={() => setView('market')}><Icon name="market" />시장 화면</button><button aria-pressed={view === 'ranking'} onClick={() => setView('ranking')}><Icon name="ranking" />라운드 순위</button><button aria-pressed={view === 'season'} onClick={() => setView('season')}><Icon name="season" />시즌</button>{user && <button aria-pressed={view === 'record'} onClick={() => setView('record')}><Icon name="record" />내 기록</button>}<button aria-pressed={view === 'comparison'} onClick={() => setView('comparison')}><Icon name="lab" />규칙 연구소</button>{server && user?.isAdmin && <button aria-pressed={view === 'ops'} onClick={() => setView('ops')}><Icon name="ops" />운영</button>}{server && user?.isAdmin && source.getDemo && <button aria-pressed={view === 'demo'} onClick={() => { setDemoOpened(true); setDemoUnavailable(false); setView('demo') }}><Icon name="demo" />시연</button>}</nav>
      <div className="row header-member">{server ? <span className="badge" role="status">{connectionLabels[connection]}</span> : <span className="badge">{speed}배속</span>}{server && demo && <span className="badge">{demo.speed}배속</span>}
      {user ? <details className="member-menu" ref={profileMenu}><summary>{user.nickname}{summary && <> <TierBadge tier={summary.tier} /></>}</summary><div className="panel member-menu-items">
        <button onClick={() => { setView('market'); if (profileMenu.current) profileMenu.current.open = false; requestAnimationFrame(() => document.querySelector('[aria-label="내 계좌"]')?.scrollIntoView?.({ block: 'nearest' })) }}>내 계좌</button>
        <button onClick={replay}>{onboardingCopy.restart}</button>
        <button disabled={logoutBusy} onClick={() => void logout()}>{logoutBusy ? '처리 중' : '로그아웃'}</button><button disabled={logoutBusy} onClick={() => setAuth('delete')}>탈퇴</button>
      </div></details> : user === undefined ? <span role="status">로그인 확인 중</span> : <button onClick={requestLogin}>로그인/가입</button>}</div>
    </header>
    {sessionError && <p role="alert" className="error">{sessionError} <button onClick={() => retrySession((n) => n + 1)}>로그인 상태 다시 확인</button></p>}
    {user?.isAdmin && view !== 'demo' && <Admin server={server} source={source} bookSeq={book?.seq} onReturn={() => setView('market')} />}
    {auth && <AuthDialog initial={auth} source={source} close={() => setAuth(undefined)} changed={changed} />}
    {resetCount > 0 && <p key={resetCount} role="status">시장이 초기화되었습니다</p>}
    <div className="market-screen" ref={marketScreen} role="region" aria-label="시장 화면" tabIndex={-1} hidden={view !== 'market'}>
    {notice && <MarketNewsNotice news={notice} />}
    <LastRoundCard userId={user?.id} result={summary?.lastRound} />
    {view === 'market' && step && <Onboarding step={step} market={marketScreen} ready={!!book} filled={onboarding?.filled} heading={onboardingHeading} next={() => { if (step !== 'fill') advance(step) }} finish={finish} />}
    {server && book && connection !== 'connected' && connection !== 'syncing' && <p className="muted">연결이 복구될 때까지 마지막으로 받은 시세를 표시합니다.</p>}
    {book ? <>
      <StockList lastPrice={book.lastPrice} basePrice={book.basePrice} />
      <section className="summary panel" ref={marketSummary} tabIndex={-1} aria-label="시세 요약"><div className="summary-price"><span>HOGA · 현재가</span><strong className={book.lastPrice > book.basePrice ? 'up' : book.lastPrice < book.basePrice ? 'down' : undefined}>{formatPrice(book.lastPrice)}</strong><PriceChange last={book.lastPrice} base={book.basePrice} /></div><div><span>기준가</span><b>{formatPrice(book.basePrice)}</b></div><div><span>상한가</span><b className="buy">{formatPrice(book.upperLimit)}</b></div><div><span>하한가</span><b className="sell">{formatPrice(book.lowerLimit)}</b></div><div><span>{book.phase === 'Continuous' ? '접속매매' : '단일가매매'}</span><b>{formatTime(book.logicalTimeMs)}</b></div>{mood && <MarketMoodBadge mood={mood.mood} />}{view === 'market' && <RoundCountdown />}</section>
      <ViBanner book={book} server={server} />
      <div className="market">
        <OrderBook book={book} highlight={step === 'book'} onPrice={(value) => { setPrice(String(value)); advance('book') }} />
        <div className="stack market-stack">
          <section className="panel market-chart"><h2>1분봉 차트</h2><CandleChart candles={candles} /></section>
          <TradeList trades={trades} />
          {mood && <MarketNewsList news={mood.news} />}
        </div>
        {user ? <MemberOrders key={`${user.id}/${resetCount}`} book={book} price={price} onPrice={setPrice}
          example={orderExample} source={source} online={!server || connection === 'connected'} showAccount
          onAccepted={(orderId) => advance('order', orderId)} onboardingStep={step} onboardingOrderId={onboarding?.orderId} onFill={onboarding?.filled ? undefined : markFilled} /> :
          <section className="panel order-entry"><h2>주문창</h2><p className="muted round-help">{roundNotice}</p>{user === undefined ? <p role="status">로그인 확인 중</p> : <><p>로그인하면 주문할 수 있습니다</p><p>{onboardingCopy.guest}</p><button onClick={requestLogin}>로그인</button></>}</section>}
      </div>
    </> : <p>시세 불러오는 중</p>}
    </div>
    {view === 'comparison' && <Experiments source={source} mock={!server} />}
    {view === 'ranking' && <RankingPanel key={user?.id ?? 'guest'} source={source} reset={resetCount} />}
    {view === 'season' && <Season key={user?.id ?? 'guest'} source={source} reset={resetCount} />}
    {view === 'record' && user && <MyRecord key={user.id} source={source} reset={resetCount} />}
    {view === 'privacy' && <Privacy mock={!server} />}
    {demoOpened && server && user?.isAdmin && <div hidden={view !== 'demo'}><DemoShowcase source={source} state={demo} closeTools={closeDemo} update={setDemo} go={goDemo} /></div>}
    {view === 'demo' && demoUnavailable && <p className="panel">이 서버에서는 시연 도구가 꺼져 있습니다.</p>}
    {view === 'ops' && server && user?.isAdmin && <OpsDashboard source={source} />}
    <footer><a href="#privacy" onClick={(event) => { event.preventDefault(); setView('privacy') }}>개인정보 안내</a> · 교육용 모의투자 · TradingView Lightweight Charts™ · Copyright (с) 2025 TradingView, Inc. <a href="https://www.tradingview.com/">TradingView</a> · <a href={`${import.meta.env.BASE_URL}licenses/lightweight-charts.LICENSE.txt`}>Apache-2.0 라이선스</a></footer>
  </main>
}
