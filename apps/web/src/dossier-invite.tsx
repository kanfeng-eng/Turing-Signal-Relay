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
          <span>结赛档案登记 · 赛后邮箱发放</span>
        </div>
        <strong>顺手登记一下《2026 结赛档案》，给这几天写的代码留份纪念</strong>
        <p>
          报告里除了六维能力雷达、96×96 战场足迹和熬夜提交节律，还有你们队的战术人格（MBTI）、策略最像的“灵魂搭子”、死磕最多的宿敌、版本迭代编年、高光名局波次复盘，以及可挂主页的 GitHub SVG 徽章。
          现在可以先由队长登记收信邮箱；赛后开源仓开放后，按模板提交终版代码和复盘拿到 PR 编号再回来补填关联，汇总好会直接发到你留的邮箱里（完全自愿，加密存 30 天，随时可删）。
          {!q.data.isCaptain && '（队员可先看看，提交需要队长账号操作。）'}
        </p>
      </div>
      <div className="r4-dossier-invite-actions">
        <Link to="/dossier" className="button button-primary">
          去登记 <Icon name="arrow" />
        </Link>
        <button type="button" className="r4-fold-btn" onClick={handleDismiss}>
          先不用
        </button>
      </div>
    </div>
  )
}
