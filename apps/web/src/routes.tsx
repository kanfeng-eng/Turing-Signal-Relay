import { createElement, useEffect, useState } from 'react'
import type { FormEvent, ReactNode } from 'react'
import { createRootRoute, createRoute, createRouter, Link, Navigate, Outlet, useLocation } from '@tanstack/react-router'
import { ApiError, failure, gameNumber, login, validId } from './api'
import type { Game, Session } from './api'
import { SessionProvider, scope, useSession } from './auth'
import { LobbyPage } from './lobby'
import { TeamPage } from './team'
import { VersionsPage } from './versions'
import { ChallengesPage } from './challenges'
import { PracticePage } from './practice'
import { TrialsPage } from './trials'
import { PlaygroundPage } from './playground'
import { SurveyPage } from './survey'
import { FinalsPage } from './finals'
import { DossierPage } from './dossier'
import { JudgePage } from './judge'
import { JudgeTeamPage } from './judge-team'
import { asKind, MatchList } from './history'
import type { Kind } from './history'
import { ResultsPage } from './results'
import { PreliminaryPage } from './preliminary'
import { PublicBoardPage } from './public-board'
import { SnowMarch } from './snow-march'
import { Button, Empty, ErrorNotice, Icon, Pending, Shell } from './ui'

type ListSearch = { kind?: Kind }
type ViewSearch = { game: Game; from?: Kind }
type LoginSearch = { next?: string }
type JudgeTeamSearch = { teamId?: string }
function safeReturn(raw: unknown): string | undefined {
  if (typeof raw !== 'string' || raw.includes('#') || raw.includes('\\')) return undefined
  const path = raw.split('?')[0] ?? ''
  if (!/^\/(?:lobby|team|versions|finals|challenges|practice|trials|playground|survey|dossier|preliminary|desk(?:\/[A-Za-z0-9_/-]{0,80})?|judge(?:\/teams)?|matches(?:\/[A-Za-z0-9_-]{1,80})?)$/.test(path) || raw.length > 200) return undefined
  return raw
}
function listSearch(raw: Record<string, unknown>): ListSearch {
  const k = asKind(raw.kind)
  return k ? { kind:k } : {}
}
function viewSearch(raw: Record<string, unknown>): ViewSearch {
  const from = asKind(raw.from), game = gameNumber(raw.game)
  return from ? {game,from} : {game}
}
function loginSearch(raw: Record<string, unknown>): LoginSearch {
  const next = safeReturn(raw.next) ?? safeReturn(raw.returnUrl)
  return next ? { next } : {}
}
function Protected({ render }: { render: (session: Session) => ReactNode }) {
  const a = useSession()
  const location = useLocation()
  const next = safeReturn(location.href)
  useEffect(() => {
    document.getElementById('main-content')?.focus({preventScroll:true})
  },[location.pathname])
  useEffect(() => {
    if (a.data === null && !a.pending && !a.error) {
      const args = next ? '?' + new URLSearchParams({next}).toString() : ''
      window.location.replace('/login' + args)
    }
  }, [a.data,a.pending,a.error,next])
  if (a.pending) return <div className="center-state"><Pending/></div>
  if (a.error && !a.data) return <div className="center-state"><ErrorNotice error={a.error} retry={a.retry}/></div>
  if (!a.data) return <div className="center-state"><Pending>正在返回登录页…</Pending></div>
  if (a.data.isScreen && !a.data.isJudge) {
    window.location.replace('/desk/screen')
    return <div className="center-state"><Pending>正在进入大屏输出…</Pending></div>
  }
  return <Shell key={JSON.stringify(scope(a.data))} session={a.data} onLogout={a.signOut}>{render(a.data)}</Shell>
}
function LoginPage() {
  const a = useSession()
  const {next} = loginRoute.useSearch()
  const [busy,setBusy] = useState(false)
  const [error,setError] = useState('')
  useEffect(() => {
    if (a.data) window.location.replace(a.data.isScreen && !a.data.isJudge ? '/desk/screen' : (next ?? '/lobby'))
  },[a.data,next])
  if (a.data) return <div className="center-state"><Pending>正在进入赛事工作台…</Pending></div>
  const send = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    if (busy) return
    const form = event.currentTarget
    const fields = new FormData(form)
    const username = String(fields.get('username') ?? '')
    const password = String(fields.get('password') ?? '')
    setError(''); setBusy(true)
    try { const s = await login(username,password); form.reset(); window.location.replace(s.isScreen && !s.isJudge ? '/desk/screen' : (next ?? '/lobby')) }
    catch (e) {
      const input = form.elements.namedItem('password')
      if (input instanceof HTMLInputElement) input.value = ''
      setError(e instanceof ApiError && e.status === 401 ? '用户名或密码不正确。请使用原比赛账号。' : failure(e))
    }
    finally { setBusy(false) }
  }
  return <main className="login">
    <SnowMarch/>
    <section className="login-cover" aria-labelledby="welcome-title">
      <div className="login-product"><img alt="" src="/relay-mark.svg" width="40" height="40"/><span>图灵杯人工智能程序设计大赛</span></div>
      <div className="login-field"><p className="channel">比赛入口</p><h1 id="welcome-title">电波接力</h1>
        <p>选定 AI 版本，用每一局的结果检验你的策略。</p>
        <svg className="cover-signal" viewBox="0 0 1200 176" width="1200" height="176" aria-hidden="true">
          <path d="M0 114H141L170 84L194 114H268L306 38L327 152L366 64L391 114H1200" fill="none" stroke="currentColor" strokeWidth="3" strokeLinecap="round" strokeLinejoin="round"/>
          <circle cx="306" cy="38" r="6" fill="#5b7cfa"/>
          <circle cx="391" cy="114" r="5" fill="currentColor"/>
        </svg>
      </div>
      <p className="cover-footer">双局换边 · AI 策略 · 历史复盘</p>
    </section>
    <section className="login-form-panel" aria-labelledby="login-title">
      <div className="login-form-card">
        <p className="channel"><Icon name="radio"/>参赛账号</p><h2 id="login-title">登录赛事工作台</h2>
        <p className="muted">沿用原比赛用户名和密码，无需重新注册。</p>
        <form className="login-form" onSubmit={event => void send(event)}>
          <label htmlFor="username">用户名</label>
          <input id="username" name="username" data-testid="login-username" autoComplete="username" maxLength={64} required />
          <label htmlFor="password">密码</label>
          <input id="password" name="password" data-testid="login-password" type="password" autoComplete="current-password" maxLength={256} required />
          {error && <p role="alert" className="notice notice-error" data-testid="login-error">{error}</p>}
          <Button variant="primary" type="submit" disabled={busy} data-testid="login-submit">
            {busy ? '正在登录…':'登录'}<Icon name="arrow"/>
          </Button>
        </form>
        <p className="muted">还没有账号？<a href="/Register">前往赛事注册</a></p>
        <div className="login-public-board">
          <span className="muted">想直接围观初赛排名或分享战绩？</span>
          <Link to="/board" search={{}} className="plain-link">
            <Icon name="trophy" />免登录实时滚榜 →
          </Link>
        </div>
      </div>
    </section>
  </main>
}
const rootRoute = createRootRoute({
  component: () => <SessionProvider><Outlet/></SessionProvider>,
  notFoundComponent: () => <div className="center-state">
    {createElement('relay-snow', { 'aria-hidden': true })}
    <Empty title="这个地址不可用"><Link to="/lobby">返回对战大厅</Link></Empty>
  </div>,
})
const home = createRoute({ getParentRoute: () => rootRoute, path: '/', component: () => <Navigate to="/lobby" replace/> })
const loginRoute = createRoute({ getParentRoute: () => rootRoute, path:'/login', validateSearch: loginSearch, component: LoginPage })
const lobbyRoute = createRoute({ getParentRoute: () => rootRoute, path:'/lobby',
  component: () => <Protected render={session => <LobbyPage session={session}/>}/>,
})
const teamRoute = createRoute({getParentRoute:() => rootRoute,path:'/team',
  component:() => <Protected render={session => <TeamPage session={session}/>}/>})
const versionsRoute = createRoute({getParentRoute:() => rootRoute,path:'/versions',
  component:() => <Protected render={session => <VersionsPage session={session}/>}/>})
const challengeRoute = createRoute({getParentRoute:() => rootRoute,path:'/challenges',
  component:() => <Protected render={session => <ChallengesPage session={session}/>}/>})
const practiceRoute = createRoute({getParentRoute:() => rootRoute,path:'/practice',
  component:() => <Protected render={session => <PracticePage session={session}/>}/>})
const trialsRoute = createRoute({getParentRoute:() => rootRoute,path:'/trials',
  component:() => <Protected render={session => <TrialsPage session={session}/>}/>})
const dossierRoute = createRoute({getParentRoute:() => rootRoute,path:'/dossier',
  component:() => <Protected render={session => <DossierPage session={session}/>}/>})
const preliminaryRoute = createRoute({getParentRoute:() => rootRoute,path:'/preliminary',
  component:() => <Protected render={session => <PreliminaryPage session={session}/>}/>})
const boardRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: '/board',
  validateSearch: (raw: Record<string, unknown>): { team?: string } =>
    typeof raw.team === 'string' && raw.team.trim().length > 0 && raw.team.length <= 80
      ? { team: raw.team.trim() }
      : {},
  component: function PublicBoardRouteView() {
    const { team } = boardRoute.useSearch()
    return <PublicBoardPage focusTeam={team} />
  },
})
const playgroundRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: '/playground',
  component: () => <Protected render={session => <PlaygroundPage session={session} />} />,
})
const surveyRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: '/survey',
  component: () => <Protected render={session => <SurveyPage session={session} />} />,
})
const finalsRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: '/finals',
  component: () => <Protected render={session => <FinalsPage session={session} />} />,
})
const judgeRoute = createRoute({getParentRoute:() => rootRoute,path:'/judge',
  component:() => <Protected render={session => session.isJudge ? <JudgePage session={session}/> :
    <Empty title="无裁判权限"><Link to="/lobby">返回对战大厅</Link></Empty>}/>})
const judgeTeamsRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: '/judge/teams',
  validateSearch: (raw: Record<string, unknown>): JudgeTeamSearch =>
    validId(raw.teamId) ? { teamId: String(raw.teamId) } : {},
  component: function JudgeTeamsView() {
    const { teamId } = judgeTeamsRoute.useSearch()
    const nav = judgeTeamsRoute.useNavigate()
    return (
      <Protected
        render={session =>
          session.isJudge ? (
            <JudgeTeamPage
              session={session}
              teamId={teamId}
              onSelectTeam={id => void nav({ search: id ? { teamId: id } : {}, replace: true })}
            />
          ) : (
            <Empty title="无裁判权限"><Link to="/lobby">返回对战大厅</Link></Empty>
          )
        }
      />
    )
  },
})
const matchesRoute = createRoute({ getParentRoute: () => rootRoute, path:'/matches', validateSearch:listSearch,
  component: function MatchHistory() {
    const {kind} = matchesRoute.useSearch()
    const nav = matchesRoute.useNavigate()
    return <Protected render={session => <MatchList session={session} kind={kind} setKind={k => void nav({search:k ? {kind:k}: {}})}/>}/>
  },
})
const detailRoute = createRoute({ getParentRoute: () => rootRoute, path:'/matches/$matchId', validateSearch:viewSearch,
  component: function MatchDetails() {
    const {matchId} = detailRoute.useParams()
    const {game,from} = detailRoute.useSearch()
    const nav = detailRoute.useNavigate()
    return <Protected render={session => <ResultsPage id={matchId} game={game} from={from} session={session}
      select={(g,replace=false) => void nav({search:from ? {game:g,from} : {game:g},replace})}/>}/>
  },
})
const legacy = createRoute({
  getParentRoute: () => rootRoute, path:'/Results',
  validateSearch: (raw:Record<string,unknown>) => validId(raw.id) ? {id:raw.id,...viewSearch(raw)} : {id:null,...viewSearch(raw)},
  component: function Legacy() {
    const {id,game,from} = legacy.useSearch()
    return id ? <Navigate to="/matches/$matchId" params={{matchId:id}} search={from ? {game,from}:{game}} replace/>
      : <Navigate to="/matches" search={{}} replace/>
  },
})
export const routes = createRouter({
  routeTree: rootRoute.addChildren([home,loginRoute,boardRoute,lobbyRoute,teamRoute,versionsRoute,finalsRoute,challengeRoute,practiceRoute,trialsRoute,playgroundRoute,surveyRoute,dossierRoute,preliminaryRoute,judgeRoute,judgeTeamsRoute,matchesRoute,detailRoute,legacy]),
  // Reuse the same primitive URL encoding for links, bookmark redirects, and login returns.
  parseSearch: s => Object.fromEntries(new URLSearchParams(s)),
  stringifySearch: values => {
    const query = new URLSearchParams()
    for (const [key,value] of Object.entries(values)) {
      if (typeof value === 'string' || typeof value === 'number' || typeof value === 'boolean') query.set(key,String(value))
    }
    return query.size ? '?' + query.toString() : ''
  },
  scrollRestoration: true,
  defaultPreload: false,
})
declare module '@tanstack/react-router' {
  interface Register { router: typeof routes }
}
