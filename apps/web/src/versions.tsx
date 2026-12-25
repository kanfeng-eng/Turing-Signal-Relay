import { useEffect, useState } from 'react'
import { Link } from '@tanstack/react-router'
import { useQuery, useQueryClient, useMutation } from '@tanstack/react-query'
import type { FormEvent } from 'react'
import { validId } from './api'
import type { Session } from './api'
import { scope, useExpireOnUnauthorized } from './auth'
import { partyGet, partyPost, partyId, partyError } from './party-api'
import type { ManagedVersion } from './party-api'
import { getFinalsAccess } from './finals-api'
import { Heading, Panel, Button, Empty, Pending, ErrorNotice, Status, Icon, formatTime } from './ui'
import { ActivityHeatmap } from './heatmap'
import { FinalEntryPanel } from './final-entry-panel'
import { DossierInviteBanner } from './dossier-invite'
import './party.css'
import './finals.css'

type Page = { versions: ManagedVersion[]; page: number; more: boolean }
type Action = 'archive' | 'restore' | 'hide' | 'show'
const actionNames = { archive: '归档', restore: '恢复', hide: '仅对我隐藏', show: '取消个人隐藏' }

export function VersionsPage({ session }: { session: Session }) {
  const store = useQueryClient()
  const [search, setSearch] = useState(''), [settled, setSettled] = useState('')
  const [archived, setArchived] = useState(false), [page, setPage] = useState(1)
  const [notice, setNotice] = useState(''), [invalid, setInvalid] = useState('')
  const [confirm, select] = useState<{ id: string; label: string } | null>(null)
  const [selectedFile, setFile] = useState<File | null>(null)
  const usable = session.teamId !== null && !session.isJudge
  useEffect(() => {
    const t = window.setTimeout(() => { setSettled(search.trim()); setPage(1) }, 180)
    return () => window.clearTimeout(t)
  }, [search])
  const result = useQuery({
    queryKey: [...scope(session), 'manage-versions', archived, settled, page],
    queryFn: async ({ signal }) => {
      const query = new URLSearchParams({ q: settled, archived: String(archived), page: String(page) })
      return partyGet<Page>('/api/me/ai-versions?' + query.toString(), signal)
    },
    enabled: usable,
  })
  const hidden = useQuery({
    queryKey: [...scope(session), 'hidden-version-ids'],
    queryFn: ({ signal }) => partyGet<string[]>('/api/me/hidden-legacy-versions', signal),
    enabled: usable && !archived,
  })
  const finalsAccess = useQuery({
    queryKey: [...scope(session), 'finals-access'],
    queryFn: ({ signal }) => getFinalsAccess(signal),
    enabled: usable,
    staleTime: 60_000,
    retry: false,
  })
  const write = useMutation({
    mutationFn: ({ path, body }: { path: string; body?: Record<string, unknown> | FormData; success: string }) => partyPost(path, body),
    onSuccess: async (_, operation) => {
      select(null)
      setNotice(operation.success)
      await store.invalidateQueries({ queryKey: scope(session) })
    },
  })
  useExpireOnUnauthorized(result.error ?? hidden.error ?? write.error)
  function operate(v: ManagedVersion, operation: Action) {
    if (write.isPending) return
    setNotice('')
    write.mutate({ path: '/api/me/ai-versions/' + partyId(v.id) + '/' + operation, success: actionNames[operation] + '成功。' })
  }
  function upload(e: FormEvent<HTMLFormElement>) {
    e.preventDefault()
    if (write.isPending) return
    setNotice(''); setInvalid('')
    const target = e.currentTarget
    const file = selectedFile
    if (!file) return setInvalid('请选择一个 ai.cpp 或 ZIP 参赛包。')
    const zip = file.name.toLowerCase().endsWith('.zip')
    if (!zip && file.name !== 'ai.cpp') return setInvalid('C++ 源码名称必须是 ai.cpp。')
    if (file.size < 1 || file.size > 1024 * (zip ? 544 : 512)) return setInvalid(zip ? 'ZIP 压缩包需在 544 KiB 以内，源码解压后不超过 512 KiB。' : 'ai.cpp 不能为空，且最多 512 KiB。')
    const body = new FormData()
    body.set(zip ? 'package' : 'source', file)
    if (!zip) body.set('note', String(new FormData(target).get('note') ?? '').trim())
    write.mutate({ path: zip ? '/api/submission-packages' : '/api/submissions', body,
      success: '服务器已接收，等待编译。请以版本列表中的状态为准。' }, { onSuccess: () => {
      target.reset(); setFile(null); setArchived(false); setSearch(''); setSettled(''); setPage(1)
    } })
  }
  return <>
    <Heading channel="参赛准备" title="AI 版本管理" detail="上传程序，查找旧版本，并保留历史比赛所用版本。"/>
    <div className="r4-resource-bar" aria-label="参赛资料下载">
      <span className="r4-resource-label">必备资料下载：</span>
      <a className="r4-resource-link is-primary" href="/downloads/submission-template.zip" download>
        <Icon name="download" />参赛模板（点击下载）
      </a>
      <a className="r4-resource-link" href="/downloads/TuringSignalRelay-sdk.zip" download>
        <Icon name="download" />C++ SDK
      </a>
      <a className="r4-resource-link" href="/downloads/TuringSignalRelay-frontline-rules.md" target="_blank" rel="noreferrer">
        比赛规则说明
      </a>
    </div>
    <ActivityHeatmap session={session} />
    {usable && finalsAccess.data?.isFinalist && (
      <section className="fn-versions-banner" aria-label="线下八强总决赛专属交稿入口">
        <div className="fn-versions-banner-text">
          <strong>
            总决赛专区已开放（{finalsAccess.data.isTest ? '测试号' : `#${finalsAccess.data.seed} ${finalsAccess.data.pool}`}）
          </strong>
          <span>请于周日 19:00 前前往「总决赛专区」锁定决赛初始版本。</span>
        </div>
        <Link to="/finals" className="button button-primary">
          <Icon name="trophy" />前往总决赛专区
        </Link>
      </section>
    )}
    <DossierInviteBanner session={session} />
    {usable && <FinalEntryPanel session={session} />}
    {!usable ? <Empty title={session.isJudge ? '裁判账号不上传版本' : '你还没有加入队伍'}>请先确认参赛身份和队伍。</Empty> : <>
      {notice && <p role="status" className="notice">{notice}</p>}
      {write.error && <p role="alert" className="notice notice-error">{partyError(write.error)}</p>}
      <div className="party-grid">
        <Panel title="我能管理的版本" caption="按名称、版本号或完整 ID 查找。归档不删除历史比赛和文件；旧版个人隐藏也可在归档视图取消。">
          <div className="party-toolbar">
            <label>搜索版本<input type="search" aria-label="搜索管理版本" maxLength={80} value={search} onChange={e => setSearch(e.target.value)} /></label>
            <label><input type="checkbox" checked={archived} onChange={e => { setArchived(e.target.checked); setPage(1); select(null) }}/> 查看归档</label>
            <Button onClick={() => void result.refetch()}>刷新编译状态</Button>
          </div>
          {search.trim() !== settled || result.isPending ? <Pending/> : result.isError || !result.data ? <ErrorNotice error={result.error} retry={() => void result.refetch()}/> :
            <>
              {!result.data.versions.length && <Empty title="未找到版本">可以换个关键词，或返回上一页。</Empty>}
              <ul className="party-list">{result.data.versions.map(v => {
                const personalHidden = v.hidden ?? (archived && v.legacy ? true : hidden.data?.includes(v.id))
                return <li key={v.id}>
                  <strong>{v.name || '历史未命名版本'} {v.version}</strong>
                  <code>{v.id}</code>
                  <p className="muted">{formatTime(v.createdUtc)}{v.legacy ? ' · 上传者未记录' : ''}{personalHidden ? ' · 仅对我隐藏' : ''}</p>
                  {v.note && <p>{v.note}</p>}
                  <div className="party-actions"><Status value={v.status}/>
                    {validId(v.id) && <a className="button button-secondary" data-testid="download-source" href={'/api/submissions/' + encodeURIComponent(v.id) + '/source'} download="ai.cpp"><Icon name="download"/>下载源码</a>}
                    {v.canArchive && !v.archived && <Button disabled={write.isPending} onClick={() => select({ id: v.id, label: v.name || v.id })}>归档</Button>}
                    {v.canRestore && v.archived && <Button disabled={write.isPending} onClick={() => operate(v, 'restore')}>恢复</Button>}
                    {v.legacy && personalHidden !== undefined && (personalHidden ? (v.canShow ?? true) : (v.canHide ?? !v.archived)) &&
                      <Button disabled={write.isPending} onClick={() => operate(v, personalHidden ? 'show' : 'hide')}>{personalHidden ? '取消个人隐藏' : '仅对我隐藏'}</Button>}
                  </div>
                  {confirm?.id === v.id && <section className="notice" aria-label="确认归档">
                    <p>归档 {confirm.label}？本队不能再选择它参加新对局，既有记录不受影响。</p>
                    <div className="party-actions">
                      <Button disabled={write.isPending} onClick={() => operate(v, 'archive')}>确认归档</Button>
                      <Button disabled={write.isPending} onClick={() => select(null)}>取消</Button>
                    </div>
                  </section>}
                </li>
              })}</ul>
              <div className="party-actions">
                <Button disabled={page <= 1} onClick={() => setPage(n => Math.max(1, n - 1))}>上一页</Button>
                <span>第 {page} 页</span>
                <Button disabled={!result.data.more} onClick={() => setPage(n => n + 1)}>下一页</Button>
              </div>
            </>}
        </Panel>
        <Panel title="上传 AI" caption="ai.cpp 上限 512 KiB，ZIP 包上限 544 KiB；ZIP 中的源码仍受 512 KiB 限制。">
          <form className="party-form" onSubmit={upload}>
            <label>选择参赛文件<input type="file" name="file" accept=".cpp,.zip" required onChange={e => { setFile(e.target.files?.[0] ?? null); setInvalid('') }}/></label>
            {!selectedFile?.name.toLowerCase().endsWith('.zip') && <label>说明（可选）<input name="note" maxLength={512}/></label>}
            {selectedFile?.name.toLowerCase().endsWith('.zip') && <p className="muted">ZIP 中的版本名称、版本号和说明从包清单读取。</p>}
            {invalid && <p role="alert" className="notice notice-error">{invalid}</p>}
            <Button type="submit" variant="primary" disabled={write.isPending}>提交编译</Button>
          </form>
        </Panel>
      </div>
    </>}
  </>
}