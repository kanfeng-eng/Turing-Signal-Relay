import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import type { Session } from './api'
import { scope } from './auth'
import { apiGet } from './r4-modules-api'
import type { DossierData } from './r4-modules-api'
import { Icon } from './ui'

const DISMISS_KEY = 'tsr-dismiss-dossier-invite-v1'

export function DossierInviteBanner({ session }: { session: Session }) {
  const [dismissed, setDismissed] = useState<boolean>(() => {
    try {
      return window.localStorage.getItem(DISMISS_KEY) === '1'
    } catch {
      return false
    }
  })

  const enabled = !session.isJudge && session.teamId !== null && !dismissed
  const q = useQuery({
    queryKey: [...scope(session), 'dossier'],
    queryFn: ({ signal }) => apiGet<DossierData>('/api/dossier', signal),
    enabled,
    retry: false,
    staleTime: 60_000,
  })

  if (!enabled || !q.data) return null
  if (q.data.hasRegistration && !q.data.isExpired) return null

  const handleDismiss = () => {
    setDismissed(true)
    try {
      window.localStorage.setItem(DISMISS_KEY, '1')
    } catch {}
  }

  return (
    <div role="region" aria-label="结赛档案登记邀请" className="r4-dossier-invite" data-testid="dossier-invite-banner">
      <div className="r4-dossier-invite-copy">
        <div className="r4-dossier-invite-kicker">
          <Icon name="file" />
          <span>赛后专属纪念 · 结赛档案登记开放中</span>
        </div>
        <strong>领取本队专属《2026 图灵杯 · 赛季个人档案》（Season Dossier）</strong>
        <p>
          截赛后将为登记队伍免费生成专属复盘报告（含六维能力雷达图、96×96 战场足迹测绘、24 小时提交节律、版本演化编年与 9:16 高清纪念长图 + GitHub 徽章）。
          完全自愿，邮箱加密隔离存储，随时可一键彻底删除，绝不影响比赛与评奖。
          {!q.data.isCaptain && '（当前可点击预览，由本队队长完成提交即可。）'}
        </p>
      </div>
      <div className="r4-dossier-invite-actions">
        <Link to="/dossier" className="button button-primary">
          前往结赛登记 <Icon name="arrow" />
        </Link>
        <button type="button" className="r4-fold-btn" onClick={handleDismiss}>
          暂不提醒
        </button>
      </div>
    </div>
  )
}
