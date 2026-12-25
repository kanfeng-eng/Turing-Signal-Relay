import { useEffect, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { apiMatch, matchDetail, readLog } from './api'
import type { Game, MatchRow, Round, Session } from './api'
import { scope, useExpireOnUnauthorized } from './auth'
import { teamFor } from './history'
import type { Kind } from './history'
import { Viewer } from './replay'
import { apiGet } from './r4-modules-api'
import type { FeatureEligibility } from './r4-modules-api'
import { RematchDialog } from './rematch'
import { Button, Empty, ErrorNotice, Heading, Icon, Panel, Pending, Status, formatScore, kindName, versionLabel } from './ui'

const gameLabel = (n: Game) => n===1?'第一局':n===2?'第二局':'攻防决胜'
const decisionLabel: Record<string,string> = {
  'total-score':'常规双局总分', 'best-game-score':'最高单局得分', 'frontline-captures':'前线争夺',
  'urgent-deliveries':'紧急电报', 'participant-fault':'选手故障',
  'decisive-attack':'决胜进攻成功', 'decisive-defense':'决胜防守成功', draw:'历史判定',
}
function RoundLog({ session, id, match, round }: { session: Session; id: string; match: MatchRow; round: Round }) {
  const [show,setShow] = useState(false)
  const [fullSide, setFullSide] = useState<0 | 1 | null>(null)
  const isSelfTest = match.kind === 'self-test' && match.teamAId.length > 0 && match.teamAId === match.teamBId && session.teamId === match.teamAId
  const canReadFull = match.status === 'completed' && (session.isJudge || isSelfTest)
  const root = apiMatch(id)
  const redLogUrl = root + '/logs/' + round.game + '/0'
  const blueLogUrl = root + '/logs/' + round.game + '/1'
  const fullReplayUrl = root + '/artifacts/replay-' + round.game
  const activeLogUrl = round.ownSide !== null ? round.ownLogUrl
    : fullSide === 0 ? redLogUrl : fullSide === 1 ? blueLogUrl : null
  const log = useQuery({
    queryKey: [...scope(session), 'round-log', id, round.game, round.ownSide ?? fullSide, round.ownSide !== null ? 'own' : 'full'],
    enabled: (round.ownSide !== null ? show : fullSide !== null) && activeLogUrl !== null,
    queryFn: ({signal}) => readLog(activeLogUrl!, signal),
  })
  useExpireOnUnauthorized(log.error)
  const caption = canReadFull
    ? (isSelfTest ? '队内自测可查看并下载红蓝双方日志与完整回放。' : '裁判可查看并下载红蓝双方日志与完整回放。')
    : '本队下载按本局阵营授权，不包含对手私有记录。'
  return <Panel title="本局日志与下载" caption={caption}>
    {round.ownSide === null ? (canReadFull ? <>
      <div className="log-actions">
        <Button data-testid="load-red-log" variant={fullSide === 0 ? 'primary' : 'secondary'} onClick={() => { if (fullSide === 0) void log.refetch(); else setFullSide(0) }}>
          <Icon name="radio"/>读取红方日志（{round.redSeat} 方）
        </Button>
        <a data-testid="download-red-log" className="button button-secondary" href={redLogUrl}
          download={'game-' + round.game + '-red-' + round.redSeat + '.stderr.txt'}><Icon name="download"/>下载红方日志</a>
        <Button data-testid="load-blue-log" variant={fullSide === 1 ? 'primary' : 'secondary'} onClick={() => { if (fullSide === 1) void log.refetch(); else setFullSide(1) }}>
          <Icon name="radio"/>读取蓝方日志（{round.blueSeat} 方）
        </Button>
        <a data-testid="download-blue-log" className="button button-secondary" href={blueLogUrl}
          download={'game-' + round.game + '-blue-' + round.blueSeat + '.stderr.txt'}><Icon name="download"/>下载蓝方日志</a>
        <a data-testid="download-full-replay" className="button button-secondary" href={fullReplayUrl}
          download={'replay-' + round.game + '.json'}><Icon name="download"/>下载本局完整回放 JSON</a>
      </div>
      {fullSide !== null && (log.isPending ? <Pending>正在读取本局日志…</Pending>
        : log.isError ? <ErrorNotice error={log.error} retry={() => void log.refetch()}/>
        : <pre data-testid="side-log" tabIndex={0} aria-label={fullSide === 0 ? '红方日志' : '蓝方日志'}>{log.data || '本局日志为空。'}</pre>)}
    </> : (session.isJudge || isSelfTest) && match.status !== 'completed'
      ? <p className="muted">比赛完成后可读取双方日志与完整回放。</p>
      : match.kind === 'official'
        ? <p className="muted">公开观战模式仅展示双方比分与战局回放，不公开参赛队伍日志与私有文件。</p>
        : <p className="muted">本局没有单一的本队阵营，未显示本方下载入口。</p>)
      : <>
        <p data-testid="own-side" className={'own-side ' + (round.ownSide === 0 ? 'red' : 'blue')}>
          <span className="side-shape" aria-hidden="true"/>{'本队：' + (round.ownSide === 0 ? '红方' : '蓝方')}
        </p>
        <div className="log-actions">
          {round.ownLogUrl && <>
            <Button data-testid="load-own-log" onClick={() => { if(show) void log.refetch(); else setShow(true) }}>
              <Icon name="radio"/>读取本队日志
            </Button>
            <a data-testid="download-own-log" className="button button-secondary" href={round.ownLogUrl}
              download={'game-' + round.game + '-own-ai.stderr.txt'}><Icon name="download"/>下载本队日志</a>
          </>}
          {round.ownReplayUrl && <a data-testid="download-own-replay" className="button button-secondary"
            href={round.ownReplayUrl} download={'game-' + round.game + '-own-replay.json'}><Icon name="download"/>下载本队回放 JSON</a>}
        </div>
        {!(round.ownReplayUrl || round.ownLogUrl) && <p className="muted">本局暂无可下载文件。</p>}
        {show && (log.isPending ? <Pending>正在读取本局日志…</Pending>
          : log.isError ? <ErrorNotice error={log.error} retry={() => void log.refetch()}/>
          : <pre data-testid="own-log" tabIndex={0} aria-label="本队日志">{log.data || '本局日志为空。'}</pre>)}
      </>}
  </Panel>
}
export function ResultsPage({ id, game, from, select, session }: { id: string; game: Game; from: Kind | undefined; select: (g: Game, replace?: boolean) => void; session: Session }) {
  const [rematchOpen, setRematchOpen] = useState(false)
  const detail = useQuery({ queryKey: [...scope(session), 'match', id], queryFn: ({signal}) => matchDetail(id,signal) })
  const eligibility = useQuery({
    queryKey: [...scope(session), 'practice-eligibility'],
    queryFn: ({ signal }) => apiGet<FeatureEligibility>('/api/lobby/eligibility', signal),
    enabled: !session.isJudge && session.teamId !== null,
  })
  const prelimCfg = useQuery({
    queryKey: ['preliminary-config', session.username, session.isJudge],
    queryFn: ({ signal }) => apiGet<{ publicEnabled: boolean; canAccess: boolean }>('/api/preliminary/config', signal),
    staleTime: 60_000,
    retry: false,
  })
  useExpireOnUnauthorized(detail.error)
  const rounds = detail.data?.rounds
  const round = rounds?.find(x => x.game === game) ?? rounds?.[0]
  useEffect(() => { if (round && round.game !== game) select(round.game,true) }, [game,round,select])
  const back = <Link to="/matches" search={from ? {kind:from} : {}} resetScroll={false} className="plain-link"><Icon name="back"/>返回比赛列表</Link>
  if (detail.isPending) return <>{back}<Pending>正在读取比赛详情…</Pending></>
  if (detail.isError) return <>{back}<ErrorNotice error={detail.error} retry={() => void detail.refetch()}/></>
  const {match, totals, decision, winnerTeam, bestGame, frontlineCaptures, conditions, mysteryCommentary} = detail.data
  const isMysteryMatch = match.kind === 'mystery-box'
  const isMysteryPlayerView = isMysteryMatch && !session.isJudge
  const isSelfTest = match.kind === 'self-test' && match.teamAId.length > 0 && match.teamAId === match.teamBId && session.teamId === match.teamAId
  const canFull3d = match.status === 'completed' && !isMysteryMatch && (session.isJudge || isSelfTest)
  const tieDetail = decision === 'best-game-score' && bestGame
    ? `单局最高 ${formatScore(bestGame[0])} : ${formatScore(bestGame[1])}`
    : decision === 'frontline-captures' && frontlineCaptures
      ? `前线夺取 ${frontlineCaptures[0]} : ${frontlineCaptures[1]}`
      : ''
  const decidingRound = rounds?.find(g => g.game === 3)
  const usesRandomPracticeSeed = match.kind === 'practice' || match.kind === 'self-test' || match.kind === 'official-ai'
  const canRematch = Boolean(eligibility.data?.rematchEnabled) && !session.isJudge && session.teamId !== null
    && match.status === 'completed' && (match.teamAId === session.teamId || match.teamBId === session.teamId)
    && (match.kind === 'self-test' || match.kind === 'practice'
      || (match.kind === 'official-ai' && Boolean(eligibility.data?.officialAiEnabled)))
  return <>
    <nav className="breadcrumb" aria-label="面包屑">{back}<span aria-hidden="true">/</span><span>比赛详情</span></nav>
    <Heading channel={match.eventName === 'evo-hunt' ? '关主主动巡猎 · 不计榜' : kindName(match.kind)} title="比赛详情" detail={'比赛编号 ' + id}
      right={<div className="inline-actions">
        {match.kind === 'official' && prelimCfg.data?.publicEnabled === true && <Link to="/preliminary" className="button button-secondary"><Icon name="trophy"/>初赛观战与积分</Link>}
        {canRematch && <Button variant="primary" data-testid="detail-rematch-btn" onClick={() => setRematchOpen(true)}>再次对战 / 复测</Button>}
        <Status value={match.status}/>
      </div>}/>
    <section className="scorebar" aria-label="双方版本与总分">
      <div className="score-side"><span className="seat-token">A</span><div><strong>{teamFor(match,'A',session)}{winnerTeam === 0 && <> <span className="status status-completed">胜方</span></>}</strong>
        <p data-testid="seat-a-version">{versionLabel(match.teamAVersionLabel)}</p></div><output>{isMysteryPlayerView ? '—' : formatScore(totals?.[0])}</output></div>
      <div className="score-middle">
        <span>{winnerTeam === 0 ? 'A 方胜' : winnerTeam === 1 ? 'B 方胜' : match.status === 'completed' ? '平局' : '系列赛总分'}</span>
        <Icon name="radio"/>
        <span>{isMysteryPlayerView ? '信号盲盒 · 加密结算' : `${decisionLabel[decision] ?? '原始记录'}${tieDetail ? `（${tieDetail}）` : ''}`}</span>
      </div>
      <div className="score-side"><span className="seat-token">B</span><div><strong>{teamFor(match,'B',session)}{winnerTeam === 1 && <> <span className="status status-completed">胜方</span></>}</strong>
        <p data-testid="seat-b-version">{versionLabel(match.teamBVersionLabel)}</p></div><output>{isMysteryPlayerView ? '—' : formatScore(totals?.[1])}</output></div>
    </section>
    {!isMysteryPlayerView && conditions && <section className="notice" aria-label="本场复盘条件" data-testid="match-conditions">
      <p><strong>本场条件</strong> · 随机种子 <code data-testid="match-seed">{conditions.seed ?? '未记录'}</code>
        {conditions.rules && <> · 规则 <code>{conditions.rules}</code></>}
        {decidingRound && <> · 决胜局 {decidingRound.redSeat} 方进攻、{decidingRound.blueSeat} 方防守</>}</p>
      {usesRandomPracticeSeed && <p>原版本重赛会保留双方的 AI 版本，但会重新抽取种子。种子会改变电报出现的位置；比较分差时，请先核对种子和每局阵营。</p>}
    </section>}
    {isMysteryMatch ? (
      <Panel
        title="加密短波战报"
        caption="信号盲盒仅留存胜负、频段稀有度、4 维定性体检与 6 段短波战报；采用回放阅后即焚机制，不保存 2D/3D 回放文件。"
        action={<Link to="/playground" className="button button-secondary">返回信号盲盒</Link>}
      >
        {mysteryCommentary && mysteryCommentary.beats.length > 0 ? (
          <div className="mystery-report-stack">
            {mysteryCommentary.metrics.length > 0 && (
              <div className="mystery-metrics-grid">
                {mysteryCommentary.metrics.map(mt => (
                  <div key={mt.key} className="mystery-metric-card">
                    <div className="mystery-metric-head">
                      <span>{mt.label}</span>
                      <span className="mystery-metric-level">{mt.levelLabel}</span>
                    </div>
                    <div className="muted mystery-metric-hint">{mt.hint}</div>
                  </div>
                ))}
              </div>
            )}
            <ol className="mystery-beats-list">
              {mysteryCommentary.beats.map(b => (
                <li key={b.phase}><strong>{b.label}：</strong>{b.text}</li>
              ))}
            </ol>
          </div>
        ) : (
          <Empty title={session.isJudge ? '信号盲盒零回放归档' : '正在等待短波战报'}>
            {session.isJudge
              ? '本场为信号盲盒对局，回放文件已按隐私规则阅后即焚，上方已展示裁判可见的双方总分与结算结果。'
              : '对局结算完成后，此处将显示 4 维体检与 6 段盲盒短波战报。'}
          </Empty>
        )}
      </Panel>
    ) : !round ? <Panel title="单局记录"><Empty title="暂无单局记录">未完成或处理失败的比赛不会显示回放或下载。</Empty></Panel> : <>
      <div className="round-nav" role="group" aria-label="选择回放局次">
        {rounds?.map(r => <Button variant={round.game===r.game?'primary':'secondary'} data-testid={'round-'+r.game}
          type="button" aria-pressed={round.game===r.game} key={r.game} onClick={() => select(r.game)}>{gameLabel(r.game)}</Button>)}
        <span data-testid="round-side-summary" className="side-summary">
          <span className="red">红方：{round.redSeat} 方</span>
          <span className="blue">蓝方：{round.blueSeat} 方</span>
        </span>
      </div>
      <div className="result-grid" key={id + ':' + round.game + ':' + round.ownSide}>
        <Viewer matchId={id} round={round} session={session} canFull3d={canFull3d} canPublic3d={match.kind === 'official'}/>
        <div className="result-aside">
          <Panel title={gameLabel(round.game) + ' · 阵营与比分'}>
            <div className="round-scores">
              {([
                ['red', '红方', round.redSeat, round.redVersionLabel, round.scores?.[0]],
                ['blue', '蓝方', round.blueSeat, round.blueVersionLabel, round.scores?.[1]],
              ] as const).map(([tone,label,seat,version,total]) =>
                <div className={'round-side '+tone} key={tone}><span className="side-shape" aria-hidden="true"/>
                  <div><strong>{label} · {seat} 方</strong><small>{versionLabel(version)}</small></div>
                  <output>{formatScore(total)}</output></div>)}
            </div>
          </Panel>
          <RoundLog session={session} id={id} match={match} round={round}/>
        </div>
      </div>
    </>}
    <RematchDialog session={session} match={rematchOpen ? match : null} onClose={() => setRematchOpen(false)} />
  </>
}
