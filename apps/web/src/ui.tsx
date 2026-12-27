import { createElement, useEffect, useRef, useState } from 'react'
import type { ComponentProps, ReactNode } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { ApiError, failure } from './api'
import type { Session } from './api'
import { apiGet } from './r4-modules-api'
import { ContestantMessagesBanner } from './contestant-messages'
import './finals.css'

export type IconName = 'menu' | 'close' | 'search' | 'grid' | 'history' | 'arrow' | 'chip' | 'download' | 'logout' | 'external' | 'back' | 'radio' | 'expand' | 'users' | 'trophy' | 'mail' | 'flame' | 'file' | 'shield' | 'play' | 'sidebar'
const lines: Record<IconName, string> = {
  menu: 'M3 5h18M3 12h18M3 19h18', close: 'm6 6 12 12M18 6 6 18', search: 'M10 18a7 7 0 1 0 0-14 7 7 0 0 0 0 14Zm5-2 5 5',
  grid: 'M3 4h7v6H3zM14 4h7v6h-7zM3 14h7v6H3zM14 14h7v6h-7z',
  history: 'M4 10a8 8 0 1 1 2 8M4 4v6h6M12 7v5l3 2', arrow: 'M4 12h15m-6-6 6 6-6 6',
  chip: 'M6 6h12v12H6zM9 3v3m6-3v3m-6 12v3m6-3v3M3 9h3m-3 6h3m12-6h3m-3 6h3M9 9h6v6H9z',
  download: 'M12 3v12m-4-4 4 4 4-4M4 16v5h16v-5', logout: 'M12 3H5v18h7m-1-9h10m-3-4 4 4-4 4',
  external: 'M13 4h7v7m0-7-9 9M10 5H4v15h15v-6', back: 'M20 12H4m6-6-6 6 6 6',
  radio: 'M2 14h4l3-7 3 12 4-15 3 10h3', expand: 'M14 5h5v5M19 14v5h-5M10 19H5v-5M5 10V5h5',
  users: 'M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2M9 11a4 4 0 1 0 0-8 4 4 0 0 0 0 8Zm13 10v-2a4 4 0 0 0-3-3.87M16 3.13a4 4 0 0 1 0 7.75',
  trophy: 'M8 21h8M12 17v4M7 4h10v5a5 5 0 0 1-10 0V4ZM7 6H4v2a3 3 0 0 0 3 3m10-5h3v2a3 3 0 0 1-3 3',
  mail: 'M3 6h18v12H3zM3 7l9 6 9-6',
  flame: 'M12 3c2.5 3.2 5 5.4 5 9a5 5 0 1 1-10 0c0-2 .8-3.8 2-5 .3 1.4 1.2 2.2 2.2 2.2.2-2.2.2-4.2.8-6.2Z',
  file: 'M14 3H6a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V9l-6-6Zm0 0v6h6M8 13h8M8 17h5',
  shield: 'M12 3 4 6v6c0 5 3.4 8.7 8 10 4.6-1.3 8-5 8-10V6l-8-3Z',
  play: 'm7 4 13 8-13 8V4Z',
  sidebar: 'M3 4h18v16H3zM9 4v16',
}
export function Icon({ name }: { name: IconName }) {
  return <svg viewBox="0 0 24 24" width="19" height="19" fill="none" stroke="currentColor" strokeWidth="1.65" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><path d={lines[name]} /></svg>
}
export function Button({ variant = 'secondary', className = '', ...props }: ComponentProps<'button'> & { variant?: 'primary' | 'secondary' | 'ghost' }) {
  return <button type="button" {...props} data-slot="button" className={'button button-' + variant + ' ' + className} />
}
export function Panel({ title, caption, action, children }: { title: string; caption?: string; action?: ReactNode; children: ReactNode }) {
  return <section className="panel" data-slot="card">
    <div className="panel-head"><div><h2>{title}</h2>{caption && <p>{caption}</p>}</div>{action}</div>
    <div className="panel-body">{children}</div>
  </section>
}
export function Pending({ children = '正在连接赛事平台…' }: { children?: ReactNode }) {
  return <p className="notice" role="status">{children}</p>
}
export function ErrorNotice({ error, retry }: { error: unknown; retry?: () => void }) {
  return <div className="notice notice-error" role="alert"><p>{failure(error)}</p>
    {(error instanceof ApiError && error.status === 401) ? <Link className="plain-link" to="/login" search={{}}>重新登录</Link>
      : retry && <Button onClick={retry}>重试</Button>}
  </div>
}
export function Empty({ title, children }: { title: string; children: ReactNode }) {
  return <div className="empty"><span className="empty-icon"><Icon name="radio"/></span><strong>{title}</strong><p>{children}</p></div>
}
export const kindName = (kind: string) => ({
  'self-test': '队内自测', practice: '跨队约战', 'official-ai': '挑战官方 AI', official: '正式赛',
  'open-challenge': '自动约战', 'player-npc': '初赛影子', 'mystery-box': '信号盲盒',
} as Record<string, string>)[kind] ?? '历史比赛'
export const statusName = (status: string) => ({
  completed: '已完成', failed: '处理失败', running: '进行中', queued: '排队中',
  disqualified: '资格取消', cancelled: '已取消', ready: '编译通过', compiling: '编译中',
  archived: '已归档',
} as Record<string, string>)[status] ?? '未标注'
export function Status({ value }: { value: string }) {
  return <span className={'status status-' + (['completed','ready','queued','running','failed'].includes(value) ? value : 'default')}>{statusName(value)}</span>
}
const dateFmt = new Intl.DateTimeFormat('zh-CN', { timeZone: 'Asia/Shanghai', year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', hourCycle: 'h23' })
export function formatTime(value: string) {
  const d = new Date(/(?:Z|[+-]\d{2}:\d{2})$/i.test(value) ? value : value + 'Z')
  return Number.isNaN(d.getTime()) ? '时间未记录' : dateFmt.format(d)
}
export function formatScore(value: number | undefined) {
  return typeof value === 'number' ? String(value / 2) : '—'
}
export const versionLabel = (value: string) => value || '历史版本未记录'

function Brand() {
  return (
    <div className="brand">
      <svg aria-hidden="true" width="36" height="36" viewBox="0 0 48 48" style={{ flex: 'none' }}>
        <defs>
          <linearGradient id="tsr-brand-mist-bg" x1="0" y1="0" x2="1" y2="1">
            <stop offset="0%" stopColor="#6484fa" />
            <stop offset="100%" stopColor="#9b82f5" />
          </linearGradient>
        </defs>
        <rect width="48" height="48" rx="12" fill="url(#tsr-brand-mist-bg)" />
        <path d="M5 30h8l4-9 5 14 6-22 4 17h11" fill="none" stroke="#ffffff" strokeWidth="2.6" strokeLinecap="round" strokeLinejoin="round" />
        <circle cx="28" cy="12" r="3" fill="#d8f8e7" />
      </svg>
      <div className="brand-text">
        <strong>电波接力</strong>
        <small>图灵杯 · 赛事工作台</small>
      </div>
    </div>
  )
}
function Nav({
  close,
  judge = false,
  showPreliminary = false,
  showFinals = false,
  finalsHotfixOpen = false,
  finalsInitialFrozen = false,
}: {
  close?: () => void
  judge?: boolean
  showPreliminary?: boolean
  showFinals?: boolean
  finalsHotfixOpen?: boolean
  finalsInitialFrozen?: boolean
}) {
  return <nav className="side-nav" aria-label="赛事导航">
    {(showFinals || judge) && <>
      <span className="group-label fn-nav-group">2026 总决赛</span>
      {showFinals && <Link to="/finals" className="side-link side-link-finals" activeProps={{'aria-current':'page'}} title="总决赛专区"
        data-testid={close ? 'mobile-nav-finals' : 'nav-finals'} onClick={close}>
        <Icon name="trophy"/>
        <span className="fn-nav-label">总决赛专区</span>
        <span className={`fn-nav-badge ${finalsHotfixOpen ? 'fn-nav-badge-hot' : ''}`}>
          {finalsHotfixOpen ? '热修中' : finalsInitialFrozen ? '已封版' : '交稿'}
        </span>
      </Link>}
      {judge && <a className="side-link side-link-finals" href="/desk/" title="总决赛解说导播与裁判值机台"
        data-testid={close ? 'mobile-nav-desk' : 'nav-desk'} onClick={close}>
        <Icon name="radio"/><span>总决赛导播台</span>
      </a>}
    </>}
    <a className="side-link" href="/broadcast" data-testid={close ? 'mobile-nav-broadcast' : 'nav-broadcast'} onClick={close}>
      <Icon name="radio"/><span>决赛现场</span>
    </a>
    <span className="group-label">工作台</span>
    <Link to="/lobby" className="side-link" activeProps={{ 'aria-current': 'page' }}
      data-testid={close ? "mobile-nav-lobby" : "nav-lobby"} title="对战大厅" onClick={close}><Icon name="grid"/><span>对战大厅</span></Link>
    <Link to="/matches" search={{}} className="side-link" activeProps={{ 'aria-current': 'page' }}
      data-testid={close ? "mobile-nav-matches" : "nav-matches"} title="我的比赛" onClick={close}><Icon name="trophy"/><span>我的比赛</span></Link>
    {showPreliminary && <Link to="/preliminary" className="side-link" activeProps={{ 'aria-current': 'page' }}
      data-testid={close ? "mobile-nav-preliminary" : "nav-preliminary"} title="初赛观战" onClick={close}><Icon name="radio"/><span>初赛观战</span></Link>}
    <Link to="/team" className="side-link" activeProps={{'aria-current':'page'}} title="我的队伍"
      data-testid={close ? 'mobile-nav-team' : 'nav-team'} onClick={close}><Icon name="users"/><span>我的队伍</span></Link>
    <Link to="/versions" className="side-link" activeProps={{'aria-current':'page'}} title="AI 版本"
      data-testid={close ? 'mobile-nav-versions' : 'nav-versions'} onClick={close}><Icon name="chip"/><span>AI 版本</span></Link>
    <Link to="/practice" className="side-link" activeProps={{'aria-current':'page'}} title="练习"
      data-testid={close ? 'mobile-nav-practice' : 'nav-practice'} onClick={close}><Icon name="play"/><span>练习</span></Link>
    <span className="group-label">试炼与约战</span>
    <Link to="/trials" className="side-link" activeProps={{'aria-current':'page'}} title="官方试炼"
      data-testid={close ? 'mobile-nav-trials' : 'nav-trials'} onClick={close}><Icon name="flame"/><span>官方试炼</span></Link>
    <Link to="/challenges" className="side-link" activeProps={{'aria-current':'page'}} title="约战信箱"
      data-testid={close ? 'mobile-nav-challenges' : 'nav-challenges'} onClick={close}><Icon name="mail"/><span>约战信箱</span></Link>
    <Link to="/playground" className="side-link" activeProps={{'aria-current':'page'}} title="赛后游乐场"
      data-testid={close ? 'mobile-nav-playground' : 'nav-playground'} onClick={close}><Icon name="radio"/><span>赛后游乐场</span></Link>
    <Link to="/survey" className="side-link" activeProps={{'aria-current':'page'}} title="协作调研"
      data-testid={close ? 'mobile-nav-survey' : 'nav-survey'} onClick={close}><Icon name="file"/><span>协作调研</span></Link>
    {!judge && <Link to="/dossier" className="side-link" activeProps={{'aria-current':'page'}} title="结赛登记"
      data-testid={close ? 'mobile-nav-dossier' : 'nav-dossier'} onClick={close}><Icon name="file"/><span>结赛登记</span></Link>}
    {judge && <Link to="/judge" activeOptions={{ exact: true }} className="side-link" activeProps={{'aria-current':'page'}} title="裁判工作台"
      data-testid={close ? 'mobile-nav-judge' : 'nav-judge'} onClick={close}><Icon name="shield"/><span>裁判工作台</span></Link>}
    {judge && <Link to="/judge/teams" search={{}} className="side-link" activeProps={{'aria-current':'page'}} title="队伍档案"
      data-testid={close ? 'mobile-nav-judge-teams' : 'nav-judge-teams'} onClick={close}><Icon name="search"/><span>队伍档案</span></Link>}
  </nav>
}

function SnowDensity() {
  const [density, setDensity] = useState(() => {
    try {
      const saved = localStorage.getItem('tsr-snow-density')
      const value = saved === null ? 50 : Number(saved)
      return Number.isInteger(value) && value >= 0 && value <= 100 ? value : 50
    } catch {
      return 50
    }
  })

  useEffect(() => {
    try { localStorage.setItem('tsr-snow-density', String(density)) } catch { /* Storage is optional. */ }
  }, [density])

  return <>
    {createElement('relay-snow', { density, 'aria-hidden': true })}
    <label className="snow-density">
      <span>雪量</span>
      <input type="range" min={0} max={100} value={density}
        aria-valuetext={density === 0 ? '关闭' : `${density}%`}
        onChange={event => setDensity(event.currentTarget.valueAsNumber)}/>
      <span aria-hidden="true">{density === 0 ? '关闭' : `${density}%`}</span>
    </label>
  </>
}

export function Shell({ session, children, onLogout }: { session: Session; children: ReactNode; onLogout: () => Promise<void> }) {
  const [rail, setRail] = useState(false)
  const [drawer, setDrawer] = useState(false)
  const [signingOut, setSigningOut] = useState(false)
  const [logoutError, setLogoutError] = useState<unknown>(null)
  const dialog = useRef<HTMLDialogElement>(null)
  const menu = useRef<HTMLButtonElement>(null)
  const prelimCfg = useQuery({
    queryKey: ['preliminary-config', session.username, session.isJudge],
    queryFn: ({ signal }) => apiGet<{ publicEnabled: boolean; canAccess: boolean }>('/api/preliminary/config', signal),
    staleTime: 60_000,
    retry: false,
  })
  const finalsAccess = useQuery({
    queryKey: ['finals-access', session.username, session.isJudge],
    queryFn: ({ signal }) => apiGet<{ canAccess: boolean; hotfixPhase?: string; initialFrozen?: boolean }>('/api/finals/access', signal),
    staleTime: 60_000,
    retry: false,
  })
  const showPreliminary = prelimCfg.data?.publicEnabled === true
  const showFinals = finalsAccess.data?.canAccess === true
  const finalsHotfixOpen = finalsAccess.data?.hotfixPhase === 'open' || finalsAccess.data?.hotfixPhase === 'grace'
  const finalsInitialFrozen = finalsAccess.data?.initialFrozen === true
  useEffect(() => {
    if (drawer && dialog.current && !dialog.current.open) dialog.current.showModal()
    if (!drawer && dialog.current?.open) dialog.current.close()
  }, [drawer])
  const quit = async () => {
    if (signingOut) return
    setSigningOut(true); setLogoutError(null)
    try { await onLogout() }
    catch (error) { setLogoutError(error); setSigningOut(false) }
  }
  return <div className={'workspace' + (rail ? ' rail-small' : '')}>
    <a href="#main-content" className="skip-link">跳到主要内容</a>
    <aside className="desktop-rail">
      <Brand/><Nav judge={session.isJudge} showPreliminary={showPreliminary} showFinals={showFinals} finalsHotfixOpen={finalsHotfixOpen} finalsInitialFrozen={finalsInitialFrozen}/>
      <Button variant="ghost" className="rail-toggle" onClick={() => setRail(v => !v)} aria-label={rail ? '展开导航' : '收起导航'}>
        <Icon name="sidebar"/><span>{rail ? '展开' : '收起导航'}</span>
      </Button>
    </aside>
    <dialog ref={dialog} className="drawer" aria-label="赛事菜单"
      onClose={() => { setDrawer(false); menu.current?.focus() }}
      onCancel={() => setDrawer(false)}>
      <div className="drawer-head"><Brand/>
        {drawer && <Button variant="ghost" aria-label="关闭导航" onClick={() => setDrawer(false)}><Icon name="close"/></Button>}
      </div>{drawer && <Nav judge={session.isJudge} showPreliminary={showPreliminary} showFinals={showFinals} finalsHotfixOpen={finalsHotfixOpen} finalsInitialFrozen={finalsInitialFrozen} close={() => setDrawer(false)} />}
    </dialog>
    <div className="workspace-body">
      <header className="utility">
        <button className="button mobile-menu" ref={menu} type="button" aria-label="打开导航" aria-expanded={drawer} onClick={() => setDrawer(true)}><Icon name="menu"/></button>
        <span className="utility-label"><Icon name="radio"/>赛事工作台</span>
        <div className="identity"><span className="role-tag">{session.isJudge ? '裁判' : '参赛选手'}</span>
          <span className="user-avatar" aria-hidden="true">{session.username.slice(0, 1).toUpperCase() || 'T'}</span>
          <span className="account-name" title={session.username}>{session.username}</span>
          <Button variant="ghost" onClick={() => void quit()} data-testid="logout" disabled={signingOut}>
            <Icon name="logout"/><span>{signingOut ? '正在退出' : '退出'}</span>
          </Button>
        </div>
      </header>
      <main id="main-content" tabIndex={-1} className="main">
        {logoutError !== null && <ErrorNotice error={logoutError} retry={() => void quit()} />}
        {!session.isJudge && <ContestantMessagesBanner session={session} />}
        {children}
      </main>
    </div>
    <SnowDensity/>
  </div>
}

export function Heading({ channel, title, detail, right }: { channel: string; title: string; detail: string; right?: ReactNode }) {
  return <div className="heading"><div><p className="channel">{channel}</p><h1>{title}</h1><p className="heading-detail">{detail}</p></div>{right}</div>
}
