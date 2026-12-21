import { useCallback } from 'react'
import type { PointerEvent } from 'react'

export type ShortwaveSfxKind = 'click' | 'tune' | 'reveal-common' | 'reveal-rare' | 'reveal-ssr'

let sharedAudioCtx: AudioContext | null = null

function getAudioCtx(): AudioContext | null {
  if (typeof window === 'undefined') return null
  const Ctor = window.AudioContext || (window as unknown as { webkitAudioContext?: typeof AudioContext }).webkitAudioContext
  if (!Ctor) return null
  if (!sharedAudioCtx) {
    try {
      sharedAudioCtx = new Ctor()
    } catch {
      return null
    }
  }
  if (sharedAudioCtx.state === 'suspended') {
    void sharedAudioCtx.resume().catch(() => {})
  }
  return sharedAudioCtx
}

function tone(
  ctx: AudioContext,
  freqStart: number,
  freqEnd: number,
  startOffset: number,
  duration: number,
  peakGain: number,
  type: OscillatorType = 'sine',
) {
  const now = ctx.currentTime + startOffset
  const osc = ctx.createOscillator()
  const gain = ctx.createGain()
  osc.type = type
  osc.frequency.setValueAtTime(freqStart, now)
  if (freqEnd !== freqStart) {
    osc.frequency.exponentialRampToValueAtTime(freqEnd, now + duration)
  }
  gain.gain.setValueAtTime(0.0001, now)
  gain.gain.linearRampToValueAtTime(peakGain, now + Math.min(0.015, duration * 0.25))
  gain.gain.exponentialRampToValueAtTime(0.0001, now + duration)
  osc.connect(gain)
  gain.connect(ctx.destination)
  osc.start(now)
  osc.stop(now + duration + 0.02)
}

export function playShortwaveSfx(kind: ShortwaveSfxKind, enabled: boolean) {
  if (!enabled) return
  const ctx = getAudioCtx()
  if (!ctx) return
  if (kind === 'click') {
    tone(ctx, 680, 520, 0, 0.055, 0.025, 'triangle')
    return
  }
  if (kind === 'tune') {
    tone(ctx, 420, 980, 0, 0.16, 0.024, 'sine')
    tone(ctx, 1180, 1180, 0.17, 0.05, 0.028, 'sine')
    tone(ctx, 1480, 1480, 0.25, 0.06, 0.028, 'sine')
    return
  }
  if (kind === 'reveal-ssr') {
    tone(ctx, 523.25, 523.25, 0.0, 0.28, 0.032, 'sine')
    tone(ctx, 659.25, 659.25, 0.07, 0.30, 0.032, 'sine')
    tone(ctx, 783.99, 783.99, 0.14, 0.34, 0.034, 'triangle')
    tone(ctx, 1046.5, 1046.5, 0.22, 0.52, 0.036, 'sine')
    return
  }
  if (kind === 'reveal-rare') {
    tone(ctx, 587.33, 587.33, 0.0, 0.20, 0.028, 'sine')
    tone(ctx, 880.0, 880.0, 0.09, 0.34, 0.030, 'triangle')
    return
  }
  tone(ctx, 493.88, 587.33, 0.0, 0.16, 0.024, 'sine')
}

export function useCardTilt(maxDeg = 7) {
  const onPointerMove = useCallback(
    (e: PointerEvent<HTMLElement>) => {
      if (e.pointerType === 'touch') return
      const el = e.currentTarget
      const rect = el.getBoundingClientRect()
      if (rect.width <= 0 || rect.height <= 0) return
      const px = Math.min(1, Math.max(0, (e.clientX - rect.left) / rect.width))
      const py = Math.min(1, Math.max(0, (e.clientY - rect.top) / rect.height))
      const rx = ((0.5 - py) * 2 * maxDeg).toFixed(2)
      const ry = ((px - 0.5) * 2 * maxDeg).toFixed(2)
      el.style.setProperty('--mx', `${(px * 100).toFixed(1)}%`)
      el.style.setProperty('--my', `${(py * 100).toFixed(1)}%`)
      el.style.setProperty('--rx', `${rx}deg`)
      el.style.setProperty('--ry', `${ry}deg`)
      el.style.setProperty('--glare', '1')
    },
    [maxDeg],
  )

  const onPointerLeave = useCallback((e: PointerEvent<HTMLElement>) => {
    const el = e.currentTarget
    el.style.setProperty('--rx', '0deg')
    el.style.setProperty('--ry', '0deg')
    el.style.setProperty('--glare', '0')
  }, [])

  return { onPointerMove, onPointerLeave }
}
