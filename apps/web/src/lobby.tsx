import { useEffect, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { lobby, validId } from './api'
import type { Session, VersionOption } from './api'
import { scope, useExpireOnUnauthorized } from './auth'
import { Button, Empty, ErrorNotice, Heading, Icon, Panel, Pending, Status, formatTime } from './ui'
import { FinalEntryPanel } from './final-entry-panel'
import { DossierInviteBanner } from './dossier-invite'
import { partyGet } from './party-api'
import { getFinalsAccess } from './finals-api'
import type { TrialsOverviewData } from './r4-modules-api'
import './r4-modules.css'
import './finals.css'

export function LobbyPage({ session }: { session: Session }) {
  const [query, setQuery] = useState('')
  const [settled, setSettled] = useState('')
  const [includeHidden, setIncludeHidden] = useState(false)
  const [page, setPage] = useState(1)
  const [selection, select] = useState<VersionOption | null>(null)
  useEffect(() => {
    const timer = window.setTimeout(() => setSettled(query.trim()), 170)
    return () => window.clearTimeout(timer)
  }, [query])
  const pendingSearch = settled !== query.trim()
  const versions = useQuery({
    queryKey: [...scope(session), 'lobby', settled, includeHidden, page],
    queryFn: ({ signal }) => lobby(settled, includeHidden, page, signal),
    enabled: session.teamId !== null && !pendingSearch,
  })
  const trialsNotice = useQuery({
    queryKey: [...scope(session), 'lobby-trials-notices'],
    queryFn: ({ signal }) => partyGet<TrialsOverviewData>('/api/trials/overview', signal),
    enabled: session.teamId !== null && !session.isJudge,
    retry: false,
  })
  const finalsAccess = useQuery({
    queryKey: [...scope(session), 'lobby-finals-access'],
    queryFn: ({ signal }) => getFinalsAccess(signal),
    enabled: session.teamId !== null && !session.isJudge,
    staleTime: 60_000,
    retry: false,
  })
  useExpireOnUnauthorized(versions.error)
  const pages = versions.data ? Math.max(1, Math.ceil(versions.data.total / versions.data.pageSize)) : 1
  const changeSearch = (value: string) => { setQuery(value); setPage(1) }
  const myResets = trialsNotice.data?.boardResetNotices ?? []
  return <>
    <Heading channel="比赛准备" title="对战大厅" detail="先选定本队的 AI 版本，再回看比赛中的表现。"
      right={<Link to="/matches" search={{}} className="button button-secondary"><Icon name="history"/>我的比赛</Link>} />
    {finalsAccess.data?.isFinalist && (
      <section className="fn-lobby-hero" aria-label="2026 总决赛专属入口">
        <div className="fn-lobby-hero-copy">
          <div className="fn-lobby-hero-top">
            <span className="fn-lobby-eyebrow">
              2026 GRAND FINALS · {finalsAccess.data.isTest ? '测试号' : `#${finalsAccess.data.seed} ${finalsAccess.data.pool}`}
            </span>
            <span className={`fn-lobby-tag ${finalsAccess.data.hotfixPhase === 'open' ? 'fn-lobby-tag-hot' : ''}`}>
              {finalsAccess.data.hotfixPhase === 'open'
                ? '四强 25 分钟热修开放中'
                : finalsAccess.data.hotfixPhase === 'grace'
                  ? '热修在途烟测宽限中'
                  : finalsAccess.data.initialFrozen
                    ? '初始版本已封版'
                    : '周日 19:00 截稿'}
            </span>
          </div>
          <h2>总决赛专属交稿与热修入口</h2>
          <p>
            {finalsAccess.data.hotfixPhase === 'open' && finalsAccess.data.hotfixEligible
              ? '四强中场热修已开启，请进入下载回放并提交热修版本。'
              : '请于 12 月 27 日（周日）19:00 前在此锁定决赛初始版本。'}
          </p>
        </div>
        <Link to="/finals" className="fn-lobby-cta">
          <Icon name="trophy" />
          <span>进入总决赛专区</span>
          <Icon name="arrow" />
        </Link>
      </section>
    )}
    <DossierInviteBanner session={session} />
    {myResets.length > 0 && (
      <div role="alert" className="notice notice-error">
        <strong>【总关主榜合规提醒】</strong>
        {myResets.map((n, i) => (
          <div key={i}>
            <strong>{n.bossLabel}</strong>：{n.reason} 请前往 <Link to="/trials">官方 AI 试炼场</Link> 使用系统随机种子重新完成至少 3 场不同种子有效对局以恢复上榜资格。
          </div>
        ))}
      </div>
    )}
    <div className="lobby-grid">
      <Panel title="本队参赛版本" caption="按名称、版本号或 ID 检索；已归档的版本不会出现在这里。"
        action={<span className="instrument-tag"><Icon name="chip"/>版本选择</span>}>
        {!session.teamId ? <Empty title="你还没有加入队伍">队伍绑定后才能选择队内版本。本阶段的建队入口尚未接入。</Empty> : <>
          <div className="filters">
            <label className="search-control" htmlFor="version-search">
              <span>搜索版本</span>
              <div className="input-with-icon"><Icon name="search"/>
                <input id="version-search" data-testid="version-search" type="search" maxLength={100}
                  placeholder="名称、版本号或 ID" value={query} onChange={e => changeSearch(e.target.value)} />
              </div>
            </label>
            <label className="check-control">
              <input type="checkbox" data-testid="version-include-hidden" checked={includeHidden}
                onChange={e => { setIncludeHidden(e.target.checked); setPage(1) }} />
              <span>包含我隐藏的版本</span>
            </label>
          </div>
          {pendingSearch || versions.isPending ? <Pending>正在查找本队版本…</Pending>
            : versions.isError ? <ErrorNotice error={versions.error} retry={() => void versions.refetch()}/>
            : !versions.data.versions.length ? <Empty title={settled ? '没有匹配的版本' : '没有可显示的版本'}>
                {settled ? '换个名称、版本号或完整 ID，再试一次。' : '可以包含个人隐藏项。旧比赛仍保留当时使用的版本。'}
              </Empty>
            : <>
              <fieldset className="version-picker"><legend className="sr-only">选择本队 AI 版本</legend>
                {versions.data.versions.map(item => (
                  <label key={item.id} className={'version-option' + (selection?.id === item.id ? ' picked' : '') + (!item.canSelect ? ' blocked' : '')}
                    data-testid="version-option" data-version-id={item.id}>
                    <input type="radio" name="own-ai-version" value={item.id} disabled={!item.canSelect}
                      checked={selection?.id === item.id} onChange={() => select(item)} />
                    <span className="version-identity"><strong title={item.name}>{item.name || '未命名版本'}</strong>
                      <small>{item.version || '未标注版本号'} · <span className="mono" title={item.id}>{item.id.slice(0, 8)}</span></small>
                    </span>
                    <span className="version-date">{formatTime(item.createdUtc)}</span>
                    <span className="version-tags"><Status value={item.status}/>{item.hidden && <span className="quiet-tag">个人隐藏</span>}</span>
                  </label>
                ))}
              </fieldset>
              <div className="pagination">
                <span role="status">共 {versions.data.total} 项 · 第 {versions.data.page} / {pages} 页</span>
                <Button disabled={page <= 1} onClick={() => setPage(p => p - 1)}>上一页</Button>
                <Button disabled={page >= pages} onClick={() => setPage(p => p + 1)}>下一页</Button>
              </div>
            </>}
        </>}
      </Panel>
      <aside className="lobby-aside">
        <Panel title="已选版本" caption="选择仅在当前页面生效，不会提交比赛。">
          {selection ? <>
            <div className="selection" data-testid="selected-version"><Icon name="chip"/>
              <div><strong>{selection.name}</strong><p className="mono">{selection.version} · {selection.id}</p></div>
              <Button variant="ghost" onClick={() => select(null)}>清除</Button>
            </div>
            {validId(selection.id) && <div className="inline-actions"><a className="button button-secondary" data-testid="download-selected-source" href={'/api/submissions/' + encodeURIComponent(selection.id) + '/source'} download="ai.cpp"><Icon name="download"/>下载源码</a></div>}
          </> : <p className="muted">还没有选择版本。</p>}
        </Panel>
        <FinalEntryPanel session={session} compact />
        <Panel title="官方 AI 试炼场" caption="六维三阶考官、常规与彩蛋对手，以及活体进化 poeT-Evo 与静止总关主 poeT / poeM 独立破关榜。">
          <div className="r4-dim-pills">
            <span className="r4-dim-pill">破阵</span>
            <span className="r4-dim-pill">星驿</span>
            <span className="r4-dim-pill">铁脊</span>
            <span className="r4-dim-pill">逆风</span>
            <span className="r4-dim-pill">奇正</span>
            <span className="r4-dim-pill">孤锋</span>
            <span className="r4-dim-pill is-boss">poeT-Evo 活体 / poeT / poeM</span>
          </div>
          <Link to="/trials" className="plain-link" data-testid="lobby-trials-link">进入 7 卡试炼场 <Icon name="arrow"/></Link>
        </Panel>
        <Panel title="历史复盘" caption="比赛绑定的是当时的版本。更新或归档版本不会改写历史。">
          <Link to="/matches" search={{}} className="plain-link">打开我的比赛 <Icon name="arrow"/></Link>
        </Panel>
      </aside>
    </div>
  </>
}
