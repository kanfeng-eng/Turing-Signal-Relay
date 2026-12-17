import { useEffect, useRef, useState } from 'react'
import type { FormEvent } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { ApiError } from './api'
import type { Session } from './api'
import { scope, useExpireOnUnauthorized } from './auth'
import { apiDelete, apiGet, apiPost, featureErrorMessage } from './r4-modules-api'
import type { DossierData } from './r4-modules-api'
import { Button, Empty, ErrorNotice, Heading, Icon, Panel, Pending, formatTime } from './ui'
import './r4-modules.css'

export function DossierPage({ session }: { session: Session }) {
  const client = useQueryClient()
  const eraseDialogRef = useRef<HTMLDialogElement>(null)
  const [pr, setPr] = useState('')
  const [email, setEmail] = useState('')
  const [allowEmail, setAllowEmail] = useState(false)
  const [allowName, setAllowName] = useState(false)
  const [busy, setBusy] = useState(false)
  const [notice, setNotice] = useState('')
  const [formError, setFormError] = useState('')

  const enabled = !session.isJudge && session.teamId !== null
  const query = useQuery({
    queryKey: [...scope(session), 'dossier'],
    queryFn: ({ signal }) => apiGet<DossierData>('/api/dossier', signal),
    enabled,
    retry: false,
  })
  useExpireOnUnauthorized(query.error)

  useEffect(() => {
    if (!query.data) return
    setPr(query.data.pr)
    setEmail(query.data.email)
    setAllowEmail(query.data.allowEmailDelivery)
    setAllowName(query.data.allowPublishedName)
  }, [query.data])

  const disabled = query.error instanceof ApiError && query.error.status === 404

  const handleSave = async (e: FormEvent<HTMLFormElement>) => {
    e.preventDefault()
    if (busy) return
    setBusy(true); setNotice(''); setFormError('')
    try {
      await apiPost('/api/dossier', {
        pr: pr.trim(),
        email: allowEmail ? email.trim() : '',
        allowEmailDelivery: allowEmail,
        allowPublishedName: allowName,
      })
      setNotice('本队结赛档案登记已保存（加密隔离存储，赛后发信完成保留 30 天，可随时撤回删除）。')
      await client.invalidateQueries({ queryKey: [...scope(session), 'dossier'] })
    } catch (err) {
      setFormError(featureErrorMessage(err))
    } finally {
      setBusy(false)
    }
  }

  const handleErase = async () => {
    if (busy) return
    setBusy(true); setNotice(''); setFormError('')
    try {
      await apiDelete('/api/dossier')
      eraseDialogRef.current?.close()
      setPr(''); setEmail(''); setAllowEmail(false); setAllowName(false)
      setNotice('已撤回登记并物理删除本队邮箱与全部授权记录，不影响任何历史比赛数据。')
      await client.invalidateQueries({ queryKey: [...scope(session), 'dossier'] })
    } catch (err) {
      setFormError(featureErrorMessage(err))
    } finally {
      setBusy(false)
    }
  }

  const statusTag = !query.data
    ? null
    : query.data.isExpired
      ? <span className="status status-default">登记已过期</span>
      : query.data.hasRegistration
        ? <span className="status status-completed">已登记 · 生效中</span>
        : <span className="status status-queued">尚未登记</span>

  return (
    <>
      <Heading
        channel="赛后归档"
        title="结赛档案登记"
        detail="自愿登记赛后《2026 结赛档案》接收方式与公开授权。全队可查看状态，仅现任队长可修改或彻底删除。"
        right={statusTag}
      />

      {session.isJudge ? (
        <Empty title="裁判账号无需登记">结赛档案登记面向参赛队伍开放，裁判账号不参与登记。</Empty>
      ) : !session.teamId ? (
        <Empty title="你还没有加入队伍">加入参赛队伍后，即可查看本队结赛档案登记状态。</Empty>
      ) : query.isPending ? (
        <Pending>正在读取本队登记状态…</Pending>
      ) : disabled ? (
        <Empty title="当前环境未开启结赛档案登记">该功能由赛事运维按开关控制开放。</Empty>
      ) : query.isError || !query.data ? (
        <ErrorNotice error={query.error} retry={() => void query.refetch()} />
      ) : (
        <div className="r4-dossier-grid">
          <Panel
            title={`${query.data.teamName} · 接收与公开授权`}
            caption="两项授权彼此独立且默认关闭，不填写或随时撤回均不影响比赛与评奖。"
          >
            {notice && <p role="status" className="notice">{notice}</p>}
            {query.data.warning && <p role="status" className="notice">{query.data.warning}</p>}
            {formError && <p role="alert" className="notice notice-error">{formError}</p>}

            {query.data.hasRegistration && query.data.updatedUtc && (
              <div className="r4-dossier-meta">
                <span>最近保存：<strong>{formatTime(query.data.updatedUtc)}</strong>（北京）</span>
                {query.data.expiresUtc && (
                  <span>自动失效：<strong>{formatTime(query.data.expiresUtc)}</strong>（{query.data.retentionDays} 天留存期）</span>
                )}
              </div>
            )}

            {query.data.isCaptain ? (
              <>
                <form className="r4-dossier-form" onSubmit={e => void handleSave(e)} data-testid="dossier-form">
                  <div className="r4-dossier-fields">
                    <div className="r4-field">
                      <label htmlFor="r4-dossier-pr">GitHub PR 编号（选填）</label>
                      <input
                        id="r4-dossier-pr"
                        value={pr}
                        maxLength={10}
                        placeholder="例如 #42，可赛后补充"
                        onChange={e => setPr(e.target.value)}
                      />
                      <small className="muted">用于将归档仓的代码 PR 与本队个人战报关联。</small>
                    </div>
                    <div className="r4-field">
                      <label htmlFor="r4-dossier-email">本队接收战报邮箱</label>
                      <input
                        id="r4-dossier-email"
                        type="email"
                        value={email}
                        maxLength={160}
                        autoComplete="off"
                        placeholder="team@example.com"
                        onChange={e => setEmail(e.target.value)}
                      />
                      <small className="muted">仅勾选收信时加密保存，绝不对外公开。</small>
                    </div>
                  </div>

                  <div className="r4-consent-list" role="group" aria-label="独立隐私授权选项">
                    <label className="r4-consent-tile">
                      <input
                        type="checkbox"
                        checked={allowEmail}
                        onChange={e => setAllowEmail(e.target.checked)}
                      />
                      <span>
                        <strong>同意赛后通过上述邮箱接收本队《2026 结赛档案》</strong>
                        <small>仅发送本队专属复盘长图与六维雷达战报；赛后发信完成按 30 天留存期物理清除。</small>
                      </span>
                    </label>
                    <label className="r4-consent-tile">
                      <input
                        type="checkbox"
                        checked={allowName}
                        onChange={e => setAllowName(e.target.checked)}
                      />
                      <span>
                        <strong>同意在赛后公开赛季总览中展示本队队名（绝不公开邮箱）</strong>
                        <small>若不勾选，公开总览中将以脱敏代号呈现本队统计结果。</small>
                      </span>
                    </label>
                  </div>

                  <div className="r4-dossier-footer">
                    <Button type="submit" variant="primary" disabled={busy} data-testid="dossier-save">
                      {busy ? '正在保存…' : '保存本队登记'}
                    </Button>
                    {query.data.hasRegistration && (
                      <Button
                        className="button-danger-outline"
                        disabled={busy}
                        data-testid="dossier-erase-open"
                        onClick={() => eraseDialogRef.current?.showModal()}
                      >
                        撤回并彻底删除本队登记
                      </Button>
                    )}
                  </div>
                </form>

                <dialog
                  ref={eraseDialogRef}
                  className="r4-dialog"
                  data-testid="dossier-erase-dialog"
                  onCancel={e => { e.preventDefault(); eraseDialogRef.current?.close() }}
                >
                  <div className="r4-dialog-form">
                    <div className="r4-dialog-head">
                      <div>
                        <p className="channel">数据撤回确认</p>
                        <h2>彻底删除本队结赛登记？</h2>
                      </div>
                      <Button variant="ghost" aria-label="关闭" onClick={() => eraseDialogRef.current?.close()}>
                        <Icon name="close" />
                      </Button>
                    </div>
                    <p className="muted">此操作将立即从数据库中物理删除本队的加密邮箱、PR 编号及全部授权记录，不影响任何历史提交与比赛成绩。</p>
                    <div className="r4-dialog-actions">
                      <Button onClick={() => eraseDialogRef.current?.close()} disabled={busy}>取消</Button>
                      <Button className="button-danger" disabled={busy} data-testid="dossier-erase-confirm" onClick={() => void handleErase()}>
                        {busy ? '正在删除…' : '确认彻底删除'}
                      </Button>
                    </div>
                  </div>
                </dialog>
              </>
            ) : (
              <div>
                <p className="muted">你当前身份为本队队员，仅可查看登记状态（邮箱已脱敏掩码）；如需修改或撤回，请联系现任队长操作。</p>
                <dl className="r4-readonly-dl" data-testid="dossier-readonly">
                  <div><dt>登记状态</dt><dd>{query.data.isExpired ? '已过期' : query.data.hasRegistration ? '已登记' : '尚未登记'}</dd></div>
                  <div><dt>GitHub PR 编号</dt><dd className="mono">{query.data.pr ? `#${query.data.pr}` : '未填写'}</dd></div>
                  <div><dt>战报收信授权</dt><dd>{query.data.allowEmailDelivery ? `已授权（${query.data.maskedEmail ?? '已加密保存'}）` : '未授权'}</dd></div>
                  <div><dt>公开队名授权</dt><dd>{query.data.allowPublishedName ? '已授权' : '未授权（保持匿名）'}</dd></div>
                </dl>
              </div>
            )}
          </Panel>

          <Panel title="隐私与数据治理说明" caption="遵循最小收集、独立留存与随时对等撤回原则。">
            <ul className="r4-gov-list">
              <li>
                <strong>密钥环加密存储</strong>
                <p>邮箱使用平台 DataProtection（<code>TSR.DossierContact.v1</code>）加密入库，取消勾选收信时不会保存邮箱。</p>
              </li>
              <li>
                <strong>30 天留存与物理清除</strong>
                <p>自最近一次保存或赛后发信完成起保留 30 天，到期后不再用于发信或公开，并在归档流程中物理清除。</p>
              </li>
              <li>
                <strong>独立备份与公开隔离</strong>
                <p>联系邮箱不进入公开仓库、排行榜或常规导出包，赛后发信完毕连同导出文件一并销毁。</p>
              </li>
              <li>
                <strong>随时一键撤回</strong>
                <p>现任队长可随时调用自助删除接口物理擦除本队记录，无需人工介入，也不影响比赛成绩。</p>
              </li>
            </ul>
          </Panel>
        </div>
      )}
    </>
  )
}
