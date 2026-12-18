class Snowfall extends HTMLElement {
  static observedAttributes = ['density']

  connectedCallback() {
    const canvas = document.createElement('canvas')
    const ctx = canvas.getContext('2d')
    if (!ctx) return
    this.replaceChildren(canvas)
    const motion = matchMedia('(prefers-reduced-motion: reduce)')
    const storm = this.hasAttribute('storm')
    const particles = []
    let width, height, frame, previous, pointer
    let time = 0

    function resize() {
      width = canvas.clientWidth
      height = canvas.clientHeight
      const ratio = Math.min(devicePixelRatio, 2)
      canvas.width = Math.round(width * ratio)
      canvas.height = Math.round(height * ratio)
      ctx.setTransform(ratio, 0, 0, ratio, 0, 0)
      particles.length = 0
      const count = Math.min(1600, Math.ceil(width * height / (storm ? 4100 : 1300)))
      for (let i = 0; i < count; i++) {
        particles.push({
          x: Math.random() * width, y: Math.random() * height,
          depth: .25 + Math.random() * .75, threshold: Math.random() * 100,
          phase: Math.random() * Math.PI * 2, frequency: .7 + Math.random() * 1.7,
          vx: 0, vy: 0, opacity: 0,
        })
      }
      pointer = null
      refresh()
    }

    // Push across the whole pointer segment so fast swipes leave a continuous wake.
    function disturb(event) {
      if (motion.matches || event.pointerType === 'touch') return
      const last = pointer
      pointer = event
      if (!last || event.timeStamp - last.timeStamp > 120) return
      const dx = event.clientX - last.clientX
      const dy = event.clientY - last.clientY
      const length = Math.hypot(dx, dy)
      if (length < 1) return
      const nx = -dy / length
      const ny = dx / length
      for (const p of particles) {
        if (!p.opacity) continue
        const x = p.x - last.clientX
        const y = p.y - last.clientY
        const along = Math.max(0, Math.min(1, (x * dx + y * dy) / (length * length)))
        const distance = Math.hypot(x - along * dx, y - along * dy)
        if (distance >= 88) continue
        const side = x * nx + y * ny >= 0 ? 1 : -1
        const impulse = side * Math.min(140, length * 2.5) * (1 - distance / 88) ** 2
        p.vx = Math.max(-240, Math.min(240, p.vx + nx * impulse))
        p.vy = Math.max(-240, Math.min(240, p.vy + ny * impulse))
      }
    }

    function draw(now) {
      const dt = previous === undefined ? 0 : Math.min(.05, (now - previous) / 1000)
      previous = now
      time += dt
      ctx.clearRect(0, 0, width, height)
      const density = Number(canvas.parentElement.getAttribute('density') ?? 50)
      const wind = (storm ? -110 : -30) + Math.sin(time * .68) * 24
      const decay = Math.exp(-dt * 3.6)
      let visible = false
      ctx.lineCap = 'round'
      for (const p of particles) {
        const target = p.threshold < density ? 1 : 0
        p.opacity += Math.sign(target - p.opacity) * Math.min(Math.abs(target - p.opacity), dt ? dt * 5 : 1)
        if (!p.opacity) continue
        visible = true
        const sway = Math.sin(p.phase + time * p.frequency)
        const drift = (wind + 48 * sway + 16 * Math.sin(p.y * .018 + time)) * p.depth
        const fall = (storm ? 66 : 44) * p.depth + 10 * Math.cos(p.phase + time)
        p.x += (drift + p.vx) * dt
        p.y += (fall + p.vy) * dt
        p.vx *= decay
        p.vy *= decay
        if (p.x < -12) p.x = width + 12
        if (p.x > width + 12) p.x = -12
        if (p.y > height + 12 || p.y < -12) {
          p.y = p.y < 0 ? height + 12 : -12
          p.x = Math.random() * width
        }
        const trail = storm ? .115 : .038
        ctx.beginPath()
        ctx.moveTo(p.x, p.y)
        ctx.lineTo(p.x - (drift + p.vx) * trail, p.y - (fall + p.vy) * trail)
        ctx.globalAlpha = (.34 + .6 * p.depth) * p.opacity
        if (!storm) {
          ctx.lineWidth = 2 + 3.2 * p.depth
          ctx.strokeStyle = '#395e803d'
          ctx.stroke()
        }
        ctx.lineWidth = 1 + 3 * p.depth
        ctx.strokeStyle = '#fff'
        ctx.stroke()
      }
      if (visible && !motion.matches) frame = requestAnimationFrame(draw)
      else frame = undefined
    }

    function refresh() {
      cancelAnimationFrame(frame)
      previous = undefined
      draw(performance.now())
    }
    this.updateDensity = () => {
      if (frame === undefined || motion.matches) refresh()
    }
    window.addEventListener('resize', resize)
    window.addEventListener('pointermove', disturb, { passive: true })
    motion.addEventListener('change', refresh)
    resize()
    this.cleanup = () => {
      cancelAnimationFrame(frame)
      window.removeEventListener('resize', resize)
      window.removeEventListener('pointermove', disturb)
      motion.removeEventListener('change', refresh)
    }
  }

  attributeChangedCallback() { this.updateDensity?.() }
  disconnectedCallback() { this.cleanup?.() }
}

if (!customElements.get('relay-snow')) customElements.define('relay-snow', Snowfall)
