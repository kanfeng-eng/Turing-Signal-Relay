import { useEffect, useRef, useState } from 'react'
import type { FormEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import type { Session } from './api'
import { scope, useExpireOnUnauthorized } from './auth'
import { partyError } from './party-api'
import { describeBeijing } from './judge-api'
import { getSurveyStatus, submitSurvey } from './survey-api'
import type { SurveyResponsePayload } from './survey-api'
import { Button, Empty, ErrorNotice, Pending } from './ui'
import './survey.css'

const WORKFLOW_OPTIONS = [
  { code: 'L0_pure_human', title: 'L0 · 纯手写', desc: '仅查文档或搜索引擎，未使用任何大模型补全或生成代码' },
  { code: 'L1_inline', title: 'L1 · 行内补全 / 查错助手', desc: 'Tab 行内补全、语法/API 问答、报错解释' },
  { code: 'L2_chat_pair', title: 'L2 · 对话式结对编程', desc: '网页或侧边栏讨论思路、生成局部模块，由人工整合调试' },
  { code: 'L3_agentic_ide', title: 'L3 · Agentic 协同工程', desc: 'Cursor / Claude Code / Antigravity / Windsurf 等多文件编辑与本地测试循环' },
  { code: 'L4_autonomous_agent', title: 'L4 · 高度自主 Agent 驱动', desc: '主要由 Agent 规划架构、编写主体代码、跑实验并自修，人类定方向与验收' },
] as const

const SHARE_OPTIONS = [
  { code: '0%', label: '0%（纯手写）' },
  { code: '1-25%', label: '1–25%（少量工具函数或局部片段）' },
  { code: '26-50%', label: '26–50%（人机混合，人类主导核心逻辑）' },
  { code: '51-75%', label: '51–75%（人机混合，AI 承担主要实现，人类深度改写把关）' },
  { code: '76-95%', label: '76–95%（绝大多数由 AI 产出，人类做框架约束、调参与验收）' },
  { code: '96-100%', label: '96–100%（几乎全量由 AI 生成并迭代）' },
] as const

const REWRITE_OPTIONS = [
  { code: 'R0_minimal_edit', title: 'R0 · 基本直用', desc: 'AI 输出后仅修编译或小 Bug，极少手动改写核心逻辑' },
  { code: 'R1_tuned_thresholds', title: 'R1 · 参数与局部微调', desc: '核心逻辑由 AI 生成，人工根据回放调阈值、补少量特判' },
  { code: 'R2_heavy_rewrite', title: 'R2 · 深度重构 / 混合拼装', desc: 'AI 提供模块或思路，人工按回放反复手改重写主体代码' },
  { code: 'R3_pure_human_core', title: 'R3 · 纯手写骨架', desc: '核心架构与绝大部分逻辑均由人类手敲，AI 仅作零星参考或未使用' },
] as const

const MODEL_OPTIONS = [
  { code: 'Claude', label: 'Claude（Sonnet / Opus 等）' },
  { code: 'Gemini', label: 'Gemini（Pro / Flash 等）' },
  { code: 'GPT', label: 'GPT / Codex / o-series' },
  { code: 'DeepSeek', label: 'DeepSeek（V4 / V3 / R1 / Coder）' },
  { code: 'Qwen', label: 'Qwen（Qwen 4 / 3 / 2.5-Coder）' },
  { code: 'GLM', label: 'GLM（智谱清言）' },
  { code: 'Kimi', label: 'Kimi（Moonshot）' },
  { code: 'MiniMax', label: 'MiniMax' },
  { code: 'OtherDomestic', label: '豆包 / 其他国产模型' },
  { code: 'LocalOSS', label: '本地部署开源模型（Ollama / vLLM）' },
  { code: 'None', label: '未使用任何大模型' },
] as const

const MODULE_ROWS = [
  { key: 'protocol', title: '1. 协议解析、地图数据结构与寻路引擎', hint: 'JSON 读写、图搜索、距离场与基础底座' },
  { key: 'tactics', title: '2. 宏观战术、前线分配与抗雷暴/电战逻辑', hint: '波次抢点、桥网拓扑、3600 帧风暴与反压制' },
  { key: 'eval_tuning', title: '3. 本地评测脚本、回放分析与自动调参', hint: '本地 RelayRunner 对拍、网格/CMA-ES/遗传调参' },
  { key: 'nn_training', title: '4. 离线神经网络 / RL 训练与权重压缩', hint: '模型训练、模仿学习或量化权重导出' },
  { key: 'packing', title: '5. 多文件合编、去注释或压行打包进 512 KiB', hint: '合并头文件、删注释、压行卡体积上限' },
] as const

const MODULE_MODES = [
  { code: 'pure_human', label: '纯手写' },
  { code: 'human_logic_ai_code', label: '人定逻辑+AI写码' },
  { code: 'ai_led_human_filter', label: 'AI主导+人筛选' },
  { code: 'agent_auto_loop', label: 'Agent自动迭代' },
  { code: 'not_applicable', label: '未涉及' },
] as const

const HARNESS_OPTIONS = [
  { code: 'online_only', title: '纯线上迭代', desc: '主要靠线上提交天梯、打官方试炼与看回放手工调整' },
  { code: 'local_runner', title: '本地固定回归', desc: '搭建本地 RelayRunner 对战脚本，做固定对手回归测试' },
  { code: 'auto_search', title: '本地自动搜索', desc: '本地多对手轮盘 + 自动化参数搜索（网格 / CMA-ES / 遗传 / 退火等）' },
  { code: 'nn_embedded', title: '离线训练 + 权重嵌入', desc: '本地训练神经网络 / 模仿学习 / RL 并将权重嵌入单文件 ai.cpp' },
] as const

const PACKING_OPTIONS = [
  { code: 'standard', label: '常规版式（保持正常缩进、换行与注释）' },
  { code: 'amalgamated', label: '多文件合编（本地 .hpp/.cpp 通过脚本自动合并为单文件）' },
  { code: 'minified', label: '去注释或压行（为卡 512 KiB 上限做过体积压缩）' },
  { code: 'weights_embedded', label: '嵌入权重数组（Base85 / 量化整型权重或大型查表）' },
  { code: 'mixed', label: '混合处理（同时包含上述多项）' },
] as const

function formatCountdown(ms: number): string {
  const totalSec = Math.max(0, Math.floor(ms / 1000))
  const d = Math.floor(totalSec / 86400)
  const h = Math.floor((totalSec % 86400) / 3600)
  const m = Math.floor((totalSec % 3600) / 60)
  const s = totalSec % 60
  const pad = (n: number) => String(n).padStart(2, '0')
  return d > 0 ? `${d} 天 ${pad(h)}:${pad(m)}:${pad(s)}` : `${pad(h)}:${pad(m)}:${pad(s)}`
}

const DEFAULT_MODULES: Record<string, string> = {
  protocol: '',
  tactics: '',
  eval_tuning: '',
  nn_training: '',
  packing: '',
}

export function SurveyPage({ session }: { session: Session }) {
  const key = [...scope(session), 'ai-survey-status']
  const cache = useQueryClient()
  const q = useQuery({
    queryKey: key,
    queryFn: ({ signal }) => getSurveyStatus(signal),
    refetchOnWindowFocus: false,
  })
  useExpireOnUnauthorized(q.error)

  const [workflowLevel, setWorkflowLevel] = useState('')
  const [aiCodeShare, setAiCodeShare] = useState('')
  const [rewriteDepth, setRewriteDepth] = useState('')
  const [primaryModels, setPrimaryModels] = useState<string[]>([])
  const [moduleDivision, setModuleDivision] = useState<Record<string, string>>(DEFAULT_MODULES)
  const [localHarness, setLocalHarness] = useState('')
  const [codePacking, setCodePacking] = useState('')
  const [bestHelpVsPitfall, setBestHelpVsPitfall] = useState('')
  const [trueDifferentiator, setTrueDifferentiator] = useState('')
  const [calibrationOptIn, setCalibrationOptIn] = useState(true)
  const [hydratedKey, setHydratedKey] = useState('')
  const [clientError, setClientError] = useState('')
  const [savedNotice, setSavedNotice] = useState('')

  // Server-calibrated countdown for `upcoming` state
  const [remainMs, setRemainMs] = useState<number | null>(null)
  const retryCountRef = useRef(0)

  const d = q.data

  useEffect(() => {
    if (!d) return
    const sig = d.myResponse ? d.myResponse.updatedUtc : 'empty'
    if (sig === hydratedKey) return
    setHydratedKey(sig)
    if (d.myResponse) {
      setWorkflowLevel(d.myResponse.workflowLevel)
      setAiCodeShare(d.myResponse.aiCodeShare)
      setRewriteDepth(d.myResponse.rewriteDepth)
      setPrimaryModels(d.myResponse.primaryModels ?? [])
      setModuleDivision({ ...DEFAULT_MODULES, ...(d.myResponse.moduleDivision ?? {}) })
      setLocalHarness(d.myResponse.localHarness)
      setCodePacking(d.myResponse.codePacking)
      setBestHelpVsPitfall(d.myResponse.bestHelpVsPitfall ?? '')
      setTrueDifferentiator(d.myResponse.trueDifferentiator ?? '')
      setCalibrationOptIn(Boolean(d.myResponse.calibrationOptIn))
    }
  }, [d, hydratedKey])

  useEffect(() => {
    if (!d || d.effectiveState !== 'upcoming' || !d.openAtUtc) {
      setRemainMs(null)
      retryCountRef.current = 0
      return
    }
    const serverOffset = new Date(d.serverNowUtc).getTime() - Date.now()
    const targetMs = new Date(d.openAtUtc).getTime()
    const tick = () => {
      const left = targetMs - (Date.now() + serverOffset)
      setRemainMs(Math.max(0, left))
      if (left <= 0 && retryCountRef.current < 3) {
        retryCountRef.current += 1
        void q.refetch()
      }
    }
    tick()
    const id = window.setInterval(tick, 1000)
    return () => window.clearInterval(id)
  }, [d, q])

  const saveMut = useMutation({
    mutationFn: (payload: SurveyResponsePayload) => submitSurvey(payload),
    onSuccess: async res => {
      setClientError('')
      setSavedNotice(`已保存本队问卷（最近更新：${res.updatedByUsername} · ${describeBeijing(res.updatedUtc)}）。截止前可随时修改。`)
      await cache.invalidateQueries({ queryKey: key })
    },
  })
  useExpireOnUnauthorized(saveMut.error)

  const toggleModel = (code: string) => {
    setPrimaryModels(prev => {
      if (code === 'None') {
        return prev.includes('None') ? [] : ['None']
      }
      const withoutNone = prev.filter(x => x !== 'None')
      return withoutNone.includes(code)
        ? withoutNone.filter(x => x !== code)
        : [...withoutNone, code]
    })
  }

  const setModuleMode = (modKey: string, modeCode: string) => {
    setModuleDivision(prev => ({ ...prev, [modKey]: modeCode }))
  }

  const handleSubmit = (e: FormEvent<HTMLFormElement>) => {
    e.preventDefault()
    setClientError('')
    setSavedNotice('')
    saveMut.reset()

    if (!workflowLevel) return setClientError('请先选择第 1 题（主力开发工作流）。')
    if (!aiCodeShare) return setClientError('请先选择第 2 题（AI 生成行占比）。')
    if (!rewriteDepth) return setClientError('请先选择第 2b 题（人工改写与精修程度）。')
    if (primaryModels.length === 0) return setClientError('请至少选择一项第 3 题（主力大模型家族，或勾选「未使用任何大模型」）。')
    const missingMod = MODULE_ROWS.find(m => !moduleDivision[m.key])
    if (missingMod) return setClientError(`请完成第 4 题中「${missingMod.title}」的分工选择。`)
    if (!localHarness) return setClientError('请先选择第 5 题（本地评测与调参闭环）。')
    if (!codePacking) return setClientError('请先选择第 6 题（终版代码打包方式）。')

    saveMut.mutate({
      workflowLevel,
      aiCodeShare,
      rewriteDepth,
      primaryModels,
      moduleDivision,
      localHarness,
      codePacking,
      bestHelpVsPitfall: bestHelpVsPitfall.trim(),
      trueDifferentiator: trueDifferentiator.trim(),
      calibrationOptIn,
    })
  }

  if (q.isPending) return <div className="sv-page"><Pending>正在读取协作调研状态…</Pending></div>
  if (q.isError || !d) return <div className="sv-page"><ErrorNotice error={q.error} retry={() => void q.refetch()} /></div>

  const stateLabel: Record<string, string> = {
    closed: '暂未开放',
    upcoming: '即将开放',
    open: '开放填写中',
    ended: '已截止',
  }

  const showForm = d.effectiveState === 'open' || d.isJudge
  const readOnlyPreview = d.isJudge

  return (
    <div className="sv-page">
      <header className="sv-hero">
        <div className="sv-hero-top">
          <span className="sv-eyebrow sv-mono">TURING CUP 2026 // HUMAN-AI WORKFLOW SURVEY</span>
          <span className={`sv-pill sv-pill-${d.effectiveState}`}>{stateLabel[d.effectiveState] ?? '暂未开放'}</span>
        </div>
        <h1>2026 图灵杯 · 人机协作与开发方式调研</h1>
        <p className="sv-lead">
          一份 2 分钟结构化复盘，用于沉淀《2026 图灵杯：人机协同竞技编程实证白皮书》。本问卷自动关联本队参赛账号，截止前可随时回来修改；对外公开报告仅展示 k≥3 匿名聚合统计。
        </p>
      </header>

      {readOnlyPreview && (
        <div className="sv-banner sv-banner-preview" role="status">
          <strong>裁判只读预览模式</strong>：当前对外状态为「{stateLabel[d.effectiveState]}」。你可以直接检查下方全部题干与排版；如需开启、定时或导出数据，请前往{' '}
          <Link to="/judge" className="plain-link">裁判工作台 → 协作调研管理</Link>。
        </div>
      )}

      {!showForm && (
        <section className="sv-teaser-box" aria-label="调研开放预告">
          {d.effectiveState === 'upcoming' && d.openAtUtc && (
            <div className="sv-countdown-bar">
              <div>
                <div className="sv-countdown-label">距离正式开放（北京时间 {describeBeijing(d.openAtUtc)}）</div>
              </div>
              <div className="sv-countdown-val sv-mono">
                {remainMs !== null ? formatCountdown(remainMs) : '计算中…'}
              </div>
            </div>
          )}

          <div className="sv-banner">
            {d.effectiveState === 'ended'
              ? '本次协作调研已截止，感谢所有参赛队伍的真实反馈。宏观白皮书将随赛后开源档案馆统一发布。'
              : d.teaserNote}
          </div>

          <div className="sv-promises">
            <article className="sv-promise-card">
              <span className="sv-promise-num sv-mono">01 / FAIR PLAY</span>
              <strong>完全合规 · 零成绩影响</strong>
              <p>本届赛事明确允许使用任意大模型、Agent 与本地训练管线。填报任意选项绝不影响初赛、决赛成绩或评奖资格。</p>
            </article>
            <article className="sv-promise-card">
              <span className="sv-promise-num sv-mono">02 / 2 MIN</span>
              <strong>按模块拆解 · 2 分钟填完</strong>
              <p>无需手填队名或排名，7 组结构化选择涵盖工作流、模型栈、5 模块分工与迭代闭环，截止前随时可修改。</p>
            </article>
            <article className="sv-promise-card">
              <span className="sv-promise-num sv-mono">03 / PRIVACY</span>
              <strong>对外严格 k≥3 匿名聚合</strong>
              <p>所有公开统计与开源白皮书仅呈现宏观分布与误差分析，绝不公开任何单支队伍的个人作答或检测数值。</p>
            </article>
          </div>
        </section>
      )}

      {showForm && !readOnlyPreview && !d.eligible && (
        <Empty title="当前账号暂不支持填写调研">
          本调研仅面向已绑定参赛队伍的有效选手账号开放。
        </Empty>
      )}

      {showForm && (readOnlyPreview || d.eligible) && (
        <>
          {d.myResponse && !savedNotice && (
            <div className="sv-banner sv-banner-saved" role="status">
              本队（<strong>{d.teamName}</strong>）已完成填写——最近由 <span className="sv-mono">{d.myResponse.updatedByUsername}</span> 于{' '}
              <span className="sv-mono">{describeBeijing(d.myResponse.updatedUtc)}</span> 保存。在调研截止前，任意队员均可随时修改并重新保存。
            </div>
          )}
          {savedNotice && <div className="sv-banner sv-banner-saved" role="status">{savedNotice}</div>}
          {clientError && <div className="sv-banner sv-banner-error" role="alert">{clientError}</div>}
          {saveMut.error && <div className="sv-banner sv-banner-error" role="alert">{partyError(saveMut.error)}</div>}

          <form className="sv-form" onSubmit={handleSubmit}>
            {/* Q1 */}
            <section className="sv-qcard">
              <div className="sv-qhead">
                <div className="sv-qtitle">Q1. 本赛季主力开发工作流处于哪一档？<span className="sv-req">*</span></div>
                <p className="sv-qdesc">按冲刺主力版本时最常采用的 AI 介入深度选择（单选）。</p>
              </div>
              <div className="sv-options">
                {WORKFLOW_OPTIONS.map(opt => (
                  <label key={opt.code} className={'sv-opt ' + (workflowLevel === opt.code ? 'sv-opt-selected' : '')}>
                    <input
                      type="radio"
                      name="workflowLevel"
                      value={opt.code}
                      checked={workflowLevel === opt.code}
                      disabled={readOnlyPreview}
                      onChange={() => setWorkflowLevel(opt.code)}
                    />
                    <span className="sv-opt-body">
                      <strong>{opt.title}</strong>
                      <span>{opt.desc}</span>
                    </span>
                  </label>
                ))}
              </div>
            </section>

            {/* Q2 */}
            <section className="sv-qcard">
              <div className="sv-qhead">
                <div className="sv-qtitle">Q2. 终版参赛 ai.cpp 中，由 AI 生成（含生成后经人工修改）的代码行占比大约是？<span className="sv-req">*</span></div>
                <p className="sv-qdesc">按体感粗略估算即可（单选）。</p>
              </div>
              <div className="sv-options-grid">
                {SHARE_OPTIONS.map(opt => (
                  <label key={opt.code} className={'sv-opt ' + (aiCodeShare === opt.code ? 'sv-opt-selected' : '')}>
                    <input
                      type="radio"
                      name="aiCodeShare"
                      value={opt.code}
                      checked={aiCodeShare === opt.code}
                      disabled={readOnlyPreview}
                      onChange={() => setAiCodeShare(opt.code)}
                    />
                    <span>{opt.label}</span>
                  </label>
                ))}
              </div>
            </section>

            {/* Q2b */}
            <section className="sv-qcard">
              <div className="sv-qhead">
                <div className="sv-qtitle">Q2b. 终版代码相对初稿或 AI 初始输出的人工改写与精修程度？<span className="sv-req">*</span></div>
                <p className="sv-qdesc">用于观察多轮人工调参、补特判与重写对最终代码形态的影响（单选）。</p>
              </div>
              <div className="sv-options">
                {REWRITE_OPTIONS.map(opt => (
                  <label key={opt.code} className={'sv-opt ' + (rewriteDepth === opt.code ? 'sv-opt-selected' : '')}>
                    <input
                      type="radio"
                      name="rewriteDepth"
                      value={opt.code}
                      checked={rewriteDepth === opt.code}
                      disabled={readOnlyPreview}
                      onChange={() => setRewriteDepth(opt.code)}
                    />
                    <span className="sv-opt-body">
                      <strong>{opt.title}</strong>
                      <span>{opt.desc}</span>
                    </span>
                  </label>
                ))}
              </div>
            </section>

            {/* Q3 */}
            <section className="sv-qcard">
              <div className="sv-qhead">
                <div className="sv-qtitle">Q3. 备赛过程中实际用于写码或调参的主力大模型家族<span className="sv-req">*</span></div>
                <p className="sv-qdesc">可多选；若全程纯手写请直接勾选最后一项「未使用任何大模型」。</p>
              </div>
              <div className="sv-options-grid">
                {MODEL_OPTIONS.map(opt => {
                  const checked = primaryModels.includes(opt.code)
                  return (
                    <label key={opt.code} className={'sv-opt ' + (checked ? 'sv-opt-selected' : '')}>
                      <input
                        type="checkbox"
                        checked={checked}
                        disabled={readOnlyPreview}
                        onChange={() => toggleModel(opt.code)}
                      />
                      <span>{opt.label}</span>
                    </label>
                  )
                })}
              </div>
            </section>

            {/* Q4: 5-Module Division Matrix */}
            <section className="sv-qcard">
              <div className="sv-qhead">
                <div className="sv-qtitle">Q4. 按 5 大核心工程模块拆解你队的人机分工<span className="sv-req">*</span></div>
                <p className="sv-qdesc">每一行点选 1 项最贴近实际情况的分工模式（若本队未做神经网络或未压行，选「未涉及」即可）。</p>
              </div>
              <div className="sv-matrix">
                {MODULE_ROWS.map(row => (
                  <div key={row.key} className="sv-matrix-row">
                    <div className="sv-matrix-label">
                      <strong>{row.title}</strong>
                      <span>{row.hint}</span>
                    </div>
                    <div className="sv-matrix-choices" role="radiogroup" aria-label={row.title}>
                      {MODULE_MODES.map(m => {
                        const active = moduleDivision[row.key] === m.code
                        return (
                          <button
                            key={m.code}
                            type="button"
                            role="radio"
                            aria-checked={active}
                            disabled={readOnlyPreview}
                            className={'sv-chip-btn ' + (active ? 'sv-chip-btn-active' : '')}
                            onClick={() => setModuleMode(row.key, m.code)}
                          >
                            {m.label}
                          </button>
                        )
                      })}
                    </div>
                  </div>
                ))}
              </div>
            </section>

            {/* Q5 */}
            <section className="sv-qcard">
              <div className="sv-qhead">
                <div className="sv-qtitle">Q5. 你队的评测与调参闭环属于哪种方式？<span className="sv-req">*</span></div>
                <p className="sv-qdesc">单选，按最深的一档选择。</p>
              </div>
              <div className="sv-options">
                {HARNESS_OPTIONS.map(opt => (
                  <label key={opt.code} className={'sv-opt ' + (localHarness === opt.code ? 'sv-opt-selected' : '')}>
                    <input
                      type="radio"
                      name="localHarness"
                      value={opt.code}
                      checked={localHarness === opt.code}
                      disabled={readOnlyPreview}
                      onChange={() => setLocalHarness(opt.code)}
                    />
                    <span className="sv-opt-body">
                      <strong>{opt.title}</strong>
                      <span>{opt.desc}</span>
                    </span>
                  </label>
                ))}
              </div>
            </section>

            {/* Q6 */}
            <section className="sv-qcard">
              <div className="sv-qhead">
                <div className="sv-qtitle">Q6. 终版提交的 ai.cpp 是否做过合编、压行、去注释或权重编码？<span className="sv-req">*</span></div>
                <p className="sv-qdesc">单选，用于校准代码体积压缩对统计特征的影响。</p>
              </div>
              <div className="sv-options">
                {PACKING_OPTIONS.map(opt => (
                  <label key={opt.code} className={'sv-opt ' + (codePacking === opt.code ? 'sv-opt-selected' : '')}>
                    <input
                      type="radio"
                      name="codePacking"
                      value={opt.code}
                      checked={codePacking === opt.code}
                      disabled={readOnlyPreview}
                      onChange={() => setCodePacking(opt.code)}
                    />
                    <span>{opt.label}</span>
                  </label>
                ))}
              </div>
            </section>

            {/* Q7 */}
            <section className="sv-qcard">
              <div className="sv-qhead">
                <div className="sv-qtitle">Q7. 两句实战复盘（选填）</div>
                <p className="sv-qdesc">欢迎直说真实经历，无需填写个人邮箱、手机号或真实姓名。</p>
              </div>
              <label className="jsv-field">
                <span>AI 在「电波接力」里最帮你提分的一次 vs. 最狠坑了你的一次（最多 600 字）</span>
                <textarea
                  className="sv-textarea"
                  maxLength={600}
                  disabled={readOnlyPreview}
                  value={bestHelpVsPitfall}
                  onChange={e => setBestHelpVsPitfall(e.target.value)}
                  placeholder="例如：最大助力是一晚搭出本地多对手回放分析器；最离谱翻车是蓝方镜像坐标写反或编造了不存在的 SDK 字段。"
                />
                <span className="sv-counter sv-mono">{bestHelpVsPitfall.length} / 600</span>
              </label>
              <label className="jsv-field">
                <span>在人人可用 AI 的 2026 年，你觉得这类算法博弈赛真正拉开差距的分水岭是什么？（最多 400 字）</span>
                <textarea
                  className="sv-textarea"
                  maxLength={400}
                  disabled={readOnlyPreview}
                  value={trueDifferentiator}
                  onChange={e => setTrueDifferentiator(e.target.value)}
                  placeholder="例如：本地评测闭环速度、问题抽象能力、从回放中抓关键失分点的直觉等。"
                />
                <span className="sv-counter sv-mono">{trueDifferentiator.length} / 400</span>
              </label>
            </section>

            {/* Q8 */}
            <section className="sv-qcard">
              <div className="sv-qhead">
                <div className="sv-qtitle">Q8. 离线方法学校准授权（选填）</div>
              </div>
              <label className={'sv-opt ' + (calibrationOptIn ? 'sv-opt-selected' : '')}>
                <input
                  type="checkbox"
                  checked={calibrationOptIn}
                  disabled={readOnlyPreview}
                  onChange={e => setCalibrationOptIn(e.target.checked)}
                />
                <span className="sv-opt-body">
                  <strong>同意组委会在离线隔离环境中将本问卷与本队终版代码做宏观交叉校准</strong>
                  <span>公开白皮书仅展示 k≥3 匿名聚合统计与误差边界，绝不公开任何单支队伍的作答或检测数值。</span>
                </span>
              </label>
            </section>

            <div className="sv-submit-bar">
              <p className="sv-submit-note">
                {readOnlyPreview
                  ? '裁判预览模式不会写入任何数据。'
                  : `将以「${d.teamName}」提交（每队 1 份，截止前随时可修改）。`}
              </p>
              {!readOnlyPreview && (
                <Button variant="primary" type="submit" disabled={saveMut.isPending} data-testid="survey-submit-btn">
                  {saveMut.isPending ? '正在保存…' : d.myResponse ? '更新本队问卷' : '提交问卷'}
                </Button>
              )}
            </div>
          </form>
        </>
      )}
    </div>
  )
}
