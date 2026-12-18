import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import type { Session } from './api'
import { scope, useExpireOnUnauthorized } from './auth'
import { apiGet } from './r4-modules-api'
import type { JudgeServerStatusData } from './r4-modules-api'
import { Button, ErrorNotice, Panel, Pending, formatTime } from './ui'
import './r4-modules.css'

function formatBytes(bytes: number | null | undefined): string {
  if (bytes === null || bytes === undefined || !Number.isFinite(bytes)) return '—'
  const units = ['B', 'KiB', 'MiB', 'GiB', 'TiB']
  let v = bytes
  let idx = 0
  while (v >= 1024 && idx < units.length - 1) {
    v /= 1024
    idx++
  }
  return `${v >= 100 ? v.toFixed(0) : v >= 10 ? v.toFixed(1) : v.toFixed(2)} ${units[idx]}`
}

function formatDuration(seconds: number | null | undefined): string {
  if (seconds === null || seconds === undefined || !Number.isFinite(seconds)) return '—'
  const s = Math.max(0, Math.floor(seconds))
  const d = Math.floor(s / 86400)
  const h = Math.floor((s % 86400) / 3600)
  const m = Math.floor((s % 3600) / 60)
  if (d > 0) return `${d}天 ${h}时 ${m}分`
  if (h > 0) return `${h}时 ${m}分`
  return `${m}分 ${s % 60}秒`
}

const LEVEL_META: Record<JudgeServerStatusData['level'], { label: string; cls: string }> = {
  idle: { label: '空闲', cls: 'status-ready' },
  normal: { label: '平稳', cls: 'status-ready' },
  busy: { label: '繁忙', cls: 'status-default' },
  high: { label: '高负载', cls: 'status-failed' },
}

function MeterBar({ percent }: { percent: number | null | undefined }) {
  const p = percent === null || percent === undefined ? 0 : Math.max(0, Math.min(100, percent))
  const tone = p >= 88 ? 'is-danger' : p >= 70 ? 'is-warn' : 'is-ok'
  return (
    <div className="r4-srv-meter" aria-hidden="true">
      <div className={`r4-srv-meter-fill ${tone}`} style={{ width: `${p}%` }} />
    </div>
  )
}

export function JudgeServerStatusPanel({ session, defaultCollapsed = false }: { session: Session; defaultCollapsed?: boolean }) {
  const [autoRefresh, setAutoRefresh] = useState(true)
  const [collapsed, setCollapsed] = useState(defaultCollapsed)

  const q = useQuery({
    queryKey: [...scope(session), 'judge-server-status'],
    queryFn: ({ signal }) => apiGet<JudgeServerStatusData>('/api/judge/server-status', signal),
    enabled: session.isJudge && !collapsed,
    refetchInterval: autoRefresh && !collapsed ? 5000 : false,
  })
  useExpireOnUnauthorized(q.error)

  const d = q.data
  const levelInfo = d ? LEVEL_META[d.level] : null
  const cpuPct = d?.cpu.usagePercent ?? (d?.cpu.load1 !== null && d?.cpu.load1 !== undefined && d.cpu.logicalCores > 0
    ? Math.min(100, Math.round((d.cpu.load1 / d.cpu.logicalCores) * 1000) / 10)
    : null)

  return (
    <Panel
      title="服务器实时状态"
      caption={
        d
          ? `${d.recommendation} · 采样于 ${formatTime(d.sampledUtc)}${autoRefresh ? '（每 5 秒自动刷新）' : '（已暂停自动刷新）'}`
          : '实时查看 CPU 负载、内存、磁盘、评测队列与近 10/30/60 分钟比赛吞吐。'
      }
      action={
        <div className="r4-jt-btn-row">
          {levelInfo && <span className={`status ${levelInfo.cls}`}>{levelInfo.label}</span>}
          {!collapsed && (
            <>
              <Button className="r4-jt-btn-sm" onClick={() => setAutoRefresh(v => !v)}>
                {autoRefresh ? '暂停自动刷新' : '开启 5s 刷新'}
              </Button>
              <Button className="r4-jt-btn-sm" disabled={q.isFetching} onClick={() => void q.refetch()}>
                立即刷新
              </Button>
            </>
          )}
          <Button className="r4-jt-btn-sm" onClick={() => setCollapsed(v => !v)}>
            {collapsed ? '展开监控' : '收起'}
          </Button>
        </div>
      }
    >
      {collapsed ? (
        <p className="muted" style={{ margin: 0 }}>服务器实时监控已收起，点击「展开监控」查看实时 CPU / 内存 / 磁盘 / 队列状态。</p>
      ) : q.isPending ? (
        <Pending>正在采集服务器实时状态…</Pending>
      ) : q.isError || !d ? (
        <ErrorNotice error={q.error ?? new Error('无法采集服务器状态')} retry={() => void q.refetch()} />
      ) : (
        <div className="r4-srv-wrap">
          <div className="r4-hm-kpis">
            <div className="r4-hm-kpi">
              <span>CPU 使用率 / Load ({d.cpu.logicalCores} vCPU)</span>
              <strong>{d.cpu.usagePercent !== null ? `${d.cpu.usagePercent.toFixed(1)}%` : '—'}</strong>
              <MeterBar percent={cpuPct} />
              <small>
                Load: {d.cpu.load1?.toFixed(2) ?? '—'} / {d.cpu.load5?.toFixed(2) ?? '—'} / {d.cpu.load15?.toFixed(2) ?? '—'}
                {d.cpu.runningProcesses !== null ? ` · 活跃进程 ${d.cpu.runningProcesses}/${d.cpu.totalProcesses}` : ''}
              </small>
            </div>

            <div className="r4-hm-kpi">
              <span>内存使用</span>
              <strong>
                {formatBytes(d.memory.usedBytes)} / {formatBytes(d.memory.totalBytes)}
              </strong>
              <MeterBar percent={d.memory.usedPercent} />
              <small>
                已用 {d.memory.usedPercent !== null ? `${d.memory.usedPercent.toFixed(1)}%` : '—'} · 可用 {formatBytes(d.memory.availableBytes)} · API 占用 {formatBytes(d.uptime.processWorkingSetBytes)}
              </small>
            </div>

            <div className="r4-hm-kpi">
              <span>磁盘空间 ({d.disk.mountPath})</span>
              <strong>
                剩余 {formatBytes(d.disk.freeBytes)}
              </strong>
              <MeterBar percent={d.disk.usedPercent} />
              <small>
                已用 {formatBytes(d.disk.usedBytes)} / {formatBytes(d.disk.totalBytes)} ({d.disk.usedPercent !== null ? `${d.disk.usedPercent.toFixed(1)}%` : '—'})
              </small>
            </div>

            <div className="r4-hm-kpi">
              <span>评测队列与活跃吞吐</span>
              <strong>
                {d.contest.runningMatches} 运行 / {d.contest.queuedMatches} 排队
              </strong>
              <small>
                近 10m / 30m / 60m：{d.contest.matchesLast10m} / {d.contest.matchesLast30m} / {d.contest.matchesLast60m} 场
                {d.contest.oldestQueuedMatchSeconds !== null ? ` · 最久排队 ${d.contest.oldestQueuedMatchSeconds}s` : ''}
              </small>
            </div>
          </div>

          <div className="r4-srv-meta-strip">
            <span><strong>主机运行时长：</strong>{formatDuration(d.uptime.hostUptimeSeconds)}</span>
            <span><strong>API 进程运行：</strong>{formatDuration(d.uptime.processUptimeSeconds)}</span>
            <span><strong>编译队列：</strong>{d.contest.compilingSubmissions} 编译中 / {d.contest.queuedSubmissions} 待编译</span>
            <span><strong>累计完赛：</strong>{d.contest.completedMatchesTotal} 场（24h 失败 {d.contest.failedMatches24h}）</span>
            <span><strong>活跃 / 归档队：</strong>{d.contest.activeTeams} / {d.contest.archivedTeams}</span>
            <span>
              <strong>报名库同步：</strong>
              {d.contest.registrationSyncOk
                ? `正常（${d.contest.registrationCount ?? '—'} 队）`
                : '异常'}
            </span>
          </div>
        </div>
      )}
    </Panel>
  )
}
