import { useMemo, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import type { Session } from './api'
import { scope, useExpireOnUnauthorized } from './auth'
import { apiGet, featureErrorMessage } from './r4-modules-api'
import type { ActivityHeatmapData } from './r4-modules-api'
import { Button, Panel, Pending } from './ui'
import './r4-modules.css'

const WEEKDAYS = ['周一', '周二', '周三', '周四', '周五', '周六', '周日']
type TeamOption = { id: string; name: string }

export function ActivityHeatmap({ session }: { session: Session }) {
  const [view, setView] = useState<'calendar' | 'hourly'>('calendar')
  const [selectedTeam, setSelectedTeam] = useState('')
  const [calendarTip, setCalendarTip] = useState('悬停或聚焦任意日期方块查看当日提交与编译通过详情。')
  const [hourlyTip, setHourlyTip] = useState('悬停或聚焦任意时段柱条查看该小时累计提交与通过次数。')

  const teamsQuery = useQuery({
    queryKey: [...scope(session), 'heatmap-teams'],
    queryFn: ({ signal }) => apiGet<TeamOption[]>('/api/teams', signal),
    enabled: session.isJudge,
  })
  const activeTeamId = session.isJudge ? (selectedTeam || teamsQuery.data?.[0]?.id || '') : (session.teamId ?? '')

  const heatmap = useQuery({
    queryKey: [...scope(session), 'activity-heatmap', activeTeamId],
    queryFn: ({ signal }) => {
      const q = session.isJudge ? '?teamId=' + encodeURIComponent(activeTeamId) : ''
      return apiGet<ActivityHeatmapData>('/api/submissions/activity-heatmap' + q, signal)
    },
    enabled: Boolean(activeTeamId),
  })
  useExpireOnUnauthorized(teamsQuery.error ?? heatmap.error)

  const monthLabels = useMemo(() => {
    const cal = heatmap.data?.calendar ?? []
    const totalWeeks = Math.ceil(cal.length / 7)
    const nextEarlyNewMonth = cal.slice(7, 21).some(d => d.date.endsWith('-01'))
    const labels: string[] = []
    let lastMonth = ''
    for (let w = 0; w < totalWeeks; w++) {
      const slice = cal.slice(w * 7, w * 7 + 7)
      const firstOfMonth = slice.find(d => d.date.endsWith('-01'))
      const target = firstOfMonth || (w === 0 && !nextEarlyNewMonth ? slice[0] : undefined)
      const monthKey = target ? target.date.slice(0, 7) : ''
      if (target && monthKey !== lastMonth) {
        lastMonth = monthKey
        labels.push(`${Number(target.date.slice(5, 7))}月`)
      } else {
        labels.push('')
      }
    }
    return labels
  }, [heatmap.data])

  const maxHourCount = useMemo(
    () => Math.max(1, ...(heatmap.data?.hours ?? []).map(h => h.total)),
    [heatmap.data],
  )

  if (!session.isJudge && !session.teamId) return null

  return (
    <Panel
      title="提交活跃热力图"
      caption="北京时间 · 仅统计提交时间与编译通过状态，支持切换 26 周日历网格与 24 小时作息分布。"
      action={
        <div className="r4-hm-actions">
          {session.isJudge && (
            <select
              aria-label="选择查看热力图的队伍"
              className="r4-hm-team-select"
              value={activeTeamId}
              onChange={e => setSelectedTeam(e.target.value)}
            >
              {(teamsQuery.data ?? []).map(t => <option key={t.id} value={t.id}>{t.name}</option>)}
            </select>
          )}
          <div className="r4-segmented" role="group" aria-label="热力图视图切换">
            <button
              type="button"
              className="r4-seg-btn"
              data-testid="heatmap-tab-calendar"
              aria-pressed={view === 'calendar'}
              onClick={() => setView('calendar')}
            >
              日历网格
            </button>
            <button
              type="button"
              className="r4-seg-btn"
              data-testid="heatmap-tab-hourly"
              aria-pressed={view === 'hourly'}
              onClick={() => setView('hourly')}
            >
              24 小时分布
            </button>
          </div>
          <Button onClick={() => void heatmap.refetch()} disabled={heatmap.isFetching}>刷新</Button>
        </div>
      }
    >
      {heatmap.isPending ? (
        <Pending>正在读取提交活跃热力图…</Pending>
      ) : heatmap.isError || !heatmap.data ? (
        <p role="alert" className="notice notice-error">{featureErrorMessage(heatmap.error)}</p>
      ) : (
        <>
          <div className="r4-hm-kpis" data-testid="heatmap-kpis">
            <div className="r4-hm-kpi">
              <span>近 26 周提交</span>
              <strong>{heatmap.data.stats.totalSubmissions}</strong>
              <small>编译通过 {heatmap.data.stats.readySubmissions} · 近 14 天 {heatmap.data.total}</small>
            </div>
            <div className="r4-hm-kpi">
              <span>活跃天数</span>
              <strong>{heatmap.data.stats.activeDays} 天</strong>
              <small>{heatmap.data.stats.rangeStart.slice(5)} 至 {heatmap.data.stats.rangeEnd.slice(5)}</small>
            </div>
            <div className="r4-hm-kpi">
              <span>连续活跃</span>
              <strong>{heatmap.data.stats.currentStreak} 天</strong>
              <small>最长 {heatmap.data.stats.longestStreak} 天</small>
            </div>
            <div className="r4-hm-kpi">
              <span>峰值时段</span>
              <strong>{heatmap.data.stats.peakHourCount > 0 ? `${String(heatmap.data.stats.peakHour).padStart(2, '0')}:00` : '—'}</strong>
              <small>深夜 00–04 时 {heatmap.data.stats.lateNightPercent}%</small>
            </div>
          </div>

          {view === 'calendar' ? (
            <div data-testid="heatmap-calendar-panel">
              <div className="r4-hm-scroll">
                <div className="r4-hm-months" aria-hidden="true">
                  {monthLabels.map((lbl, i) => <span key={i} className="r4-hm-month-label">{lbl}</span>)}
                </div>
                <div className="r4-hm-matrix-row">
                  <div className="r4-hm-weekdays" aria-hidden="true">
                    <span>一</span><span /><span>三</span><span /><span>五</span><span /><span>日</span>
                  </div>
                  <div className="r4-hm-grid" role="region" aria-label="近 26 周每日提交活跃日历">
                    {heatmap.data.calendar.map(day => {
                      const tip = `${day.date}（${WEEKDAYS[day.weekday] ?? ''}）· 提交 ${day.total} 次 · 编译通过 ${day.ready} 次`
                      return (
                        <button
                          key={day.date}
                          type="button"
                          className={`r4-hm-cell r4-hm-l${day.level}`}
                          title={tip}
                          aria-label={tip}
                          onMouseEnter={() => setCalendarTip(tip)}
                          onFocus={() => setCalendarTip(tip)}
                          onClick={() => setCalendarTip(tip)}
                        />
                      )
                    })}
                  </div>
                </div>
              </div>
              <div className="r4-hm-footer">
                <div className="r4-hm-readout" data-testid="heatmap-readout" role="status" aria-live="polite">{calendarTip}</div>
                <div className="r4-hm-legend" aria-label="提交密度图例">
                  <span>少</span>
                  <i className="r4-hm-swatch r4-hm-l0" aria-hidden="true" />
                  <i className="r4-hm-swatch r4-hm-l1" aria-hidden="true" />
                  <i className="r4-hm-swatch r4-hm-l2" aria-hidden="true" />
                  <i className="r4-hm-swatch r4-hm-l3" aria-hidden="true" />
                  <i className="r4-hm-swatch r4-hm-l4" aria-hidden="true" />
                  <span>多</span>
                </div>
              </div>
            </div>
          ) : (
            <div data-testid="heatmap-hourly-panel">
              <div className="r4-hm-bars" role="region" aria-label="24 小时提交分布图">
                {heatmap.data.hours.map(h => {
                  const pct = h.total === 0 ? 0 : Math.max(5, Math.min(100, Math.round((h.total / maxHourCount) * 20) * 5))
                  const hh = String(h.hour).padStart(2, '0')
                  const isPeak = h.hour === heatmap.data.stats.peakHour && heatmap.data.stats.peakHourCount > 0
                  const cls = h.total === 0 ? 'is-zero' : isPeak ? 'is-peak' : h.hour <= 4 ? 'is-night' : ''
                  const tip = `${hh}:00–${hh}:59（北京时间）· 累计提交 ${h.total} 次 · 编译通过 ${h.ready} 次`
                  return (
                    <button
                      key={h.hour}
                      type="button"
                      className={`r4-hm-bar-col ${cls}`}
                      title={tip}
                      aria-label={tip}
                      onMouseEnter={() => setHourlyTip(tip)}
                      onFocus={() => setHourlyTip(tip)}
                      onClick={() => setHourlyTip(tip)}
                    >
                      <span className="r4-hm-bar-track">
                        <span className={`r4-hm-bar-fill r4-bar-h-${pct}`} />
                      </span>
                      <span className="r4-hm-bar-label">{hh}</span>
                    </button>
                  )
                })}
              </div>
              <div className="r4-hm-footer">
                <div className="r4-hm-readout" data-testid="heatmap-hourly-readout" role="status" aria-live="polite">{hourlyTip}</div>
                <div className="r4-hm-legend">
                  <span>浅色：常规时段</span>
                  <i className="r4-hm-swatch r4-hm-l4" aria-hidden="true" />
                  <span>深青绿：最高峰时段</span>
                </div>
              </div>
            </div>
          )}
        </>
      )}
    </Panel>
  )
}
