import { useState } from 'react'
import { Link } from '@tanstack/react-router'
import { useQuery } from '@tanstack/react-query'
import type { Session } from './api'
import { scope, useExpireOnUnauthorized } from './auth'
import { apiGet } from './r4-modules-api'
import { describeBeijing } from './judge-api'
import { Button, ErrorNotice, Panel, Pending } from './ui'

type JudgeDossierRow = {
  teamId: string
  teamName: string
  teamDisqualified: boolean
  captainUsername: string
  maskedEmail: string | null
  allowEmailDelivery: boolean
  allowPublishedName: boolean
  pr: string
  isExpired: boolean
  updatedUtc: string
  expiresUtc: string
}

type JudgeDossierOverview = {
  summary: {
    totalActiveTeams: number
    totalRegistered: number
    activeValidCount: number
    expiredCount: number
    allowEmailCount: number
    allowNameCount: number
    withPrCount: number
  }
  entries: JudgeDossierRow[]
}

export function JudgeDossiersPanel({ session }: { session: Session }) {
  const [collapsed, setCollapsed] = useState<boolean>(() => {
    try {
      const saved = window.localStorage.getItem('tsr-fold-judge-dossiers')
      return saved === '0' ? false : true
    } catch {
      return true
    }
  })

  const toggle = () => {
    setCollapsed(prev => {
      const next = !prev
      try {
        window.localStorage.setItem('tsr-fold-judge-dossiers', next ? '1' : '0')
      } catch {}
      return next
    })
  }

  const q = useQuery({
    queryKey: [...scope(session), 'judge-dossiers'],
    queryFn: ({ signal }) => apiGet<JudgeDossierOverview>('/api/judge/dossiers', signal),
    enabled: session.isJudge,
    refetchInterval: collapsed ? false : 30000,
  })
  useExpireOnUnauthorized(q.error)

  if (!session.isJudge) return null
  const d = q.data

  return (
    <div id="judge-dossiers-panel">
      <Panel
        title="结赛档案登记名单（赛后报告接收与公开授权）"
        caption="实时查看已自愿登记《2026 结赛档案》的队伍清单、邮箱脱敏状态、公开队名授权与开源 PR 关联情况。"
        action={
          <div className="r4-jt-btn-row">
            {d && (
              <span className="status status-ready">
                已登记 {d.summary.activeValidCount} / {d.summary.totalActiveTeams} 队
              </span>
            )}
            {!collapsed && (
              <Button className="r4-jt-btn-sm" disabled={q.isFetching} onClick={() => void q.refetch()}>
                刷新
              </Button>
            )}
            <Button className="r4-jt-btn-sm" onClick={toggle}>
              {collapsed ? '展开名单' : '收起'}
            </Button>
          </div>
        }
      >
        {collapsed ? (
          <p className="muted" style={{ margin: 0 }}>
            结赛档案登记名单已收起
            {d
              ? `（有效登记 ${d.summary.activeValidCount} 队 · 同意发信 ${d.summary.allowEmailCount} 队 · 同意公开队名 ${d.summary.allowNameCount} 队 · 已填 PR ${d.summary.withPrCount} 队）`
              : ''}
            ，点击「展开名单」查看全部已登记队伍。
          </p>
        ) : q.isPending ? (
          <Pending>正在读取结赛档案登记列表…</Pending>
        ) : q.isError || !d ? (
          <ErrorNotice error={q.error ?? new Error('无法读取结赛档案登记数据')} retry={() => void q.refetch()} />
        ) : (
          <>
            <div className="r4-final-kpis">
              <div><small className="muted">有效登记队数</small><strong className="r4-kpi-ok">{d.summary.activeValidCount}</strong></div>
              <div><small className="muted">同意邮件送达</small><strong>{d.summary.allowEmailCount}</strong></div>
              <div><small className="muted">同意公开队名</small><strong>{d.summary.allowNameCount}</strong></div>
              <div><small className="muted">已填开源 PR</small><strong>{d.summary.withPrCount}</strong></div>
              <div><small className="muted">活跃参赛总队</small><strong>{d.summary.totalActiveTeams}</strong></div>
            </div>

            {d.entries.length === 0 ? (
              <p className="muted" style={{ margin: 0 }}>目前尚无队伍提交结赛档案登记。</p>
            ) : (
              <div className="table-wrap">
                <table className="match-table">
                  <thead>
                    <tr>
                      <th scope="col">队伍名</th>
                      <th scope="col">队长</th>
                      <th scope="col">邮件接收（脱敏）</th>
                      <th scope="col">公开队名</th>
                      <th scope="col">PR 编号</th>
                      <th scope="col">登记时间（北京）</th>
                      <th scope="col">状态</th>
                      <th scope="col">操作</th>
                    </tr>
                  </thead>
                  <tbody>
                    {d.entries.map(row => (
                      <tr key={row.teamId}>
                        <td>
                          <strong>{row.teamName}</strong>
                          {row.teamDisqualified && <> <span className="status status-default">已归档</span></>}
                        </td>
                        <td className="mono">{row.captainUsername}</td>
                        <td className="mono">
                          {row.allowEmailDelivery ? (row.maskedEmail ?? '已加密留存') : <span className="muted">未授权</span>}
                        </td>
                        <td>
                          <span className={`status ${row.allowPublishedName ? 'status-ready' : 'status-default'}`}>
                            {row.allowPublishedName ? '同意公开' : '保持匿名'}
                          </span>
                        </td>
                        <td className="mono">{row.pr ? `#${row.pr}` : <span className="muted">—</span>}</td>
                        <td className="mono">{describeBeijing(row.updatedUtc)}</td>
                        <td>
                          <span className={`status ${row.isExpired ? 'status-default' : 'status-completed'}`}>
                            {row.isExpired ? '已过期' : '生效中'}
                          </span>
                        </td>
                        <td>
                          <Link
                            to="/judge/teams"
                            search={{ teamId: row.teamId }}
                            className="plain-link"
                          >
                            队伍档案 →
                          </Link>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </>
        )}
      </Panel>
    </div>
  )
}
