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

export function ActivityHeatmap({ session, forcedTeamId }: { session: Session; forcedTeamId?: string }) {
  const [view, setView] = useState<'calendar' | 'hourly'>('calendar')
  const [selectedTeam, setSelectedTeam] = useState('')
  const [calendarTip, setCalendarTip] = useState('')
  const [hourlyTip, setHourlyTip] = useState('')

  const teamsQuery = useQuery({
    queryKey: [...scope(session), 'heatmap-teams'],
    queryFn: ({ signal }) => apiGet<TeamOption[]>('/api/teams', signal),
    enabled: session.isJudge && !forcedTeamId,
  })
  const activeTeamId = forcedTeamId || (session.isJudge ? (selectedTeam || teamsQuery.data?.[0]?.id || '') : (session.teamId ?? ''))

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
      caption="北京时间 · 近 26 周"
      action={
        <div className="r4-hm-actions">
          {session.isJudge && !forcedTeamId && (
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
                  <div
                    className={`r4-hm-grid${heatmap.data.freeze?.isFrozen ? ' is-grid-frozen' : ''}`}
                    role="region"
                    aria-label="近 26 周每日提交活跃日历"
                    onMouseLeave={() => setCalendarTip('')}
                  >
                    {heatmap.data.calendar.map(day => {
                      const fState = day.freezeState
                      const stateNote = fState === 'frozen'
                        ? ' · 覆霜'
                        : fState === 'frosted'
                          ? ' · 薄霜'
                          : fState === 'warm-thawed'
                            ? ' · 已随今日活跃融冰'
                            : ''
                      const tip = `${day.date} ${WEEKDAYS[day.weekday] ?? ''} · ${day.total} 次提交，${day.ready} 次通过${stateNote}`
                      const frostCls = fState === 'frozen'
                        ? ' is-frost-heavy'
                        : fState === 'frosted'
                          ? ' is-frost-light'
                          : fState === 'warm-thawed'
                            ? ' is-warm-thawed'
                            : ''
                      const cellCls = `r4-hm-cell r4-hm-l${day.level}${frostCls}`
                      return (
                        <button
                          key={day.date}
                          type="button"
                          className={cellCls}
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
                <div className="r4-hm-readout" data-testid="heatmap-readout" role="status" aria-live="polite">
                  {calendarTip || `${heatmap.data.stats.rangeStart} 至 ${heatmap.data.stats.rangeEnd}`}
                </div>
                <div className="r4-hm-legend" aria-label="提交密度图例">
                  <span>少</span>
                  <i className="r4-hm-swatch r4-hm-l0" aria-hidden="true" />
                  <i className="r4-hm-swatch r4-hm-l1" aria-hidden="true" />
                  <i className="r4-hm-swatch r4-hm-l2" aria-hidden="true" />
                  <i className="r4-hm-swatch r4-hm-l3" aria-hidden="true" />
                  <i className="r4-hm-swatch r4-hm-l4" aria-hidden="true" />
                  <span>多</span>
                  {heatmap.data.freeze && (
                    <span className="r4-hm-help" data-testid="heatmap-freeze-help">
                      <button type="button" className="r4-hm-help-btn" aria-label="霜冻与解冻说明">?</button>
                      <span className="r4-hm-help-pop" role="tooltip">
                        <span className="r4-hm-help-head">
                          <strong>
                            {heatmap.data.freeze.isFrozen
                              ? '覆霜中'
                              : (heatmap.data.freeze.warmThawedDaysCount ?? 0) > 0
                                ? `已解冻 · 融冰 ${heatmap.data.freeze.warmThawedDaysCount} 日`
                                : '已解冻'}
                          </strong>
                          <em>{heatmap.data.freeze.reason}</em>
                        </span>
                        <span className="r4-hm-help-rules">
                          <span>当日不足 {heatmap.data.freeze.dailyThreshold} 次或连续 {heatmap.data.freeze.emptyRunThreshold} 小时无提交时，对应格子覆一层薄霜</span>
                          <span>当日达 {heatmap.data.freeze.warmThawThreshold ?? 4} 次起，每多 {heatmap.data.freeze.warmThawStep ?? 2} 次回溯融化近 {heatmap.data.freeze.warmThawLookbackDays ?? 7} 天内 1 日</span>
                        </span>
                      </span>
                    </span>
                  )}
                </div>
              </div>
            </div>
          ) : (
            <div data-testid="heatmap-hourly-panel">
              <div
                className="r4-hm-bars"
                role="region"
                aria-label="24 小时提交分布图"
                onMouseLeave={() => setHourlyTip('')}
              >
                {heatmap.data.hours.map(h => {
                  const pct = h.total === 0 ? 0 : Math.max(5, Math.min(100, Math.round((h.total / maxHourCount) * 20) * 5))
                  const hh = String(h.hour).padStart(2, '0')
                  const isPeak = h.hour === heatmap.data.stats.peakHour && heatmap.data.stats.peakHourCount > 0
                  const isFrozenSlot = h.total === 0 || Boolean(h.frozen)
                  const cls = isFrozenSlot ? 'is-zero is-frozen-slot' : isPeak ? 'is-peak' : h.hour <= 4 ? 'is-night' : ''
                  const tip = `${hh}:00–${hh}:59 · ${h.total} 次提交，${h.ready} 次通过${isFrozenSlot ? ' · 覆霜' : ''}`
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
                <div className="r4-hm-readout" data-testid="heatmap-hourly-readout" role="status" aria-live="polite">
                  {hourlyTip || '北京时间 · 00:00–23:59'}
                </div>
                <div className="r4-hm-legend">
                  <i className="r4-hm-swatch r4-hm-l0 is-frost-heavy" aria-hidden="true" />
                  <span>无提交</span>
                  <i className="r4-hm-swatch r4-hm-l2" aria-hidden="true" />
                  <span>常规</span>
                  <i className="r4-hm-swatch r4-hm-l4" aria-hidden="true" />
                  <span>高峰</span>
                  {heatmap.data.freeze && (
                    <span className="r4-hm-help" data-testid="heatmap-hourly-freeze-help">
                      <button type="button" className="r4-hm-help-btn" aria-label="霜冻与解冻说明">?</button>
                      <span className="r4-hm-help-pop" role="tooltip">
                        <span className="r4-hm-help-head">
                          <strong>
                            {heatmap.data.freeze.isFrozen
                              ? '覆霜中'
                              : (heatmap.data.freeze.warmThawedDaysCount ?? 0) > 0
                                ? `已解冻 · 融冰 ${heatmap.data.freeze.warmThawedDaysCount} 日`
                                : '已解冻'}
                          </strong>
                          <em>{heatmap.data.freeze.reason}</em>
                        </span>
                        <span className="r4-hm-help-rules">
                          <span>无提交时段自动覆上一层薄霜，有新提交后恢复</span>
                        </span>
                      </span>
                    </span>
                  )}
                </div>
              </div>
            </div>
          )}
        </>
      )}
    </Panel>
  )
}
