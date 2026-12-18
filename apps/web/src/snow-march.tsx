import { useEffect, useRef } from 'react'

export function SnowMarch() {
  const canvasRef = useRef<HTMLCanvasElement>(null)

  useEffect(() => {
    const canvas = canvasRef.current
    const context = canvas?.getContext('2d')
    if (!canvas || !context) return
    const ctx = context

    const motion = window.matchMedia('(prefers-reduced-motion: reduce)')
    const started = performance.now()
    const scales = [.55, .62, .58, .65, .57, .61, .54, .6]
    const flakes = Array.from({ length: 300 }, () => ({
      x: Math.random(), y: Math.random(), depth: .25 + Math.random() * .75,
    }))
    let frame = 0

    function shape(points: Array<[number, number]>, fill: string){
      ctx.fillStyle=fill
      ctx.beginPath()
      points.forEach(([x,y],i)=>i?ctx.lineTo(x,y):ctx.moveTo(x,y))
      ctx.closePath()
      ctx.fill()
    }
    function line(points: Array<[number, number]>, color: string, size: number){
      ctx.strokeStyle=color
      ctx.lineCap='round'
      ctx.lineJoin='round'
      ctx.lineWidth=size
      ctx.beginPath()
      points.forEach(([x,y],i)=>i?ctx.lineTo(x,y):ctx.moveTo(x,y))
      ctx.stroke()
    }
    function oval(x: number, y: number, rx: number, ry: number, color: string){
      ctx.fillStyle=color
      ctx.beginPath()
      ctx.ellipse(x,y,rx,ry,0,0,2*Math.PI)
      ctx.fill()
    }

    function drawFlag(phase: number) {
      const poleX = 21
      const top = -112
      const flutter = (u: number) => u * Math.sin(phase * 2.2 - u * 5) * 6
      const cloth = Array.from({ length: 13 }, (_, i) => {
        const u = i / 12
        return { x: poleX - 48 * u, y: top + flutter(u) }
      })
      const upper = cloth.map(({ x, y }): [number, number] => [x, y])
      const lower = [...cloth].reverse().map(({ x, y }): [number, number] => [x, y + 35])
      shape([...upper, ...lower], '#bf302e')

      const gold = '#ffda67'
      const starX = poleX - 8
      const starY = top + 7 + flutter(8 / 48)
      shape(Array.from({ length: 10 }, (_, i): [number, number] => {
        const angle = Math.PI * (i / 5 - .5)
        const radius = i % 2 ? 1.65 : 4
        return [starX + Math.cos(angle) * radius, starY + Math.sin(angle) * radius]
      }), gold)
      ctx.save()
      ctx.translate(poleX - 25, top + 17 + flutter(25 / 48))
      line([[-5, -5], [6, 7]], gold, 1.9)
      line([[-7, -2], [-2, -7]], gold, 3)
      ctx.beginPath()
      ctx.arc(0, 0, 5.7, -1.3, 2.15)
      ctx.strokeStyle = gold
      ctx.lineWidth = 1.9
      ctx.stroke()
      line([[-3, 5], [-6, 8]], gold, 1.8)
      ctx.restore()
      line([[poleX, top - 2], [poleX, -15]], '#634633', 2.4)
      line([[poleX, top], [poleX, top + 35]], '#e8dbcb', 2.1)
    }

    function walker(x: number, y: number, size: number, phase: number, carriesFlag: boolean){
      const sway=Math.sin(phase) * .68, lift=Math.cos(phase)
      oval(x,y+2,21*size,4*size,'#45616e44')
      ctx.save()
      ctx.translate(x,y)
      ctx.scale(size,size)
      function leg(s: number, color: string){
        const knee=s*11,foot=s*17
        const sole=-Math.max(0,-s*lift)*5
        line([[0,-24],[knee,-12],[foot,sole-4]],color,8)
        line([[foot-2,sole-3],[foot+6,sole-3]],'#2b3436',6)
      }
      leg(-sway,'#505d51')
      ctx.save()
      ctx.translate(0,-Math.abs(lift)*3)
      ctx.transform(1, 0, -.18, 1, -4, 0)
      line([[4,-43],[-sway*13,-33],[-sway*18,-27]],'#43574d',7)
      oval(-10,-40,10,15,'#4b544a')
      oval(-13,-48,8,6,'#a6a68a')
      shape([[-8,-50],[7,-51],[12,-37],[10,-24],[-7,-25],[-11,-37]],'#758579')
      line([[-3,-49],[7,-33]],'#d2c29d',3)
      line([[-7,-29],[10,-29]],'#47564e',3)
      oval(7,-58,11,10,'#dba784')
      oval(17,-58,3,3,'#dba784')
      shape([[-4,-62],[-1,-71],[10,-73],[17,-68],[18,-62],[24,-61],[23,-58],[9,-59],[-4,-58]],'#778b83')
      oval(11,-65,2.8,2.8,'#a8342c')
      oval(13,-57,1.15,1.15,'#282a27')
      if (carriesFlag) {
        drawFlag(phase)
        line([[5, -45], [12, -36], [21, -41]], '#899789', 7)
        oval(21, -41, 3, 3, '#dba784')
      } else {
        line([[5,-45],[sway*11,-35],[sway*16+3,-29]],'#899789',7)
        oval(sway*16+4,-29,3,3,'#dba784')
      }
      ctx.restore()
      leg(sway,'#758579')
      ctx.restore()
    }

    function drawMountain(width: number, height: number) {
      ctx.save()
      ctx.scale(width / 1000, height / 900)
      const sky = ctx.createLinearGradient(0, 0, 0, 900)
      sky.addColorStop(0, '#243d50')
      sky.addColorStop(.55, '#8298a7')
      sky.addColorStop(1, '#d5e0e5')
      ctx.fillStyle = sky
      ctx.fillRect(0, 0, 1000, 900)

      // Distant ridge, then the pass framed by two overlapping mountain faces.
      shape([[0, 463], [95, 398], [159, 433], [225, 350], [314, 468], [407, 430], [523, 546], [0, 625]], '#839aa9')
      shape([[95, 398], [123, 415], [140, 460], [108, 439], [81, 455], [45, 457]], '#aebfc8')
      shape([[0, 704], [229, 619], [344, 562], [429, 444], [484, 429], [573, 254], [606, 290], [667, 378], [723, 415], [841, 557], [1000, 604], [1000, 900], [0, 900]], '#657f92')
      shape([[344, 562], [429, 444], [484, 429], [573, 254], [606, 290], [643, 348], [600, 323], [583, 345], [559, 320], [547, 389], [515, 373], [490, 466], [458, 451], [420, 493], [400, 487]], '#d5e1e7')
      shape([[573, 254], [606, 290], [667, 378], [723, 415], [841, 557], [748, 542], [671, 499], [632, 428], [598, 399], [583, 345], [600, 323], [619, 338]], '#879eae')
      shape([[0, 669], [106, 580], [192, 606], [284, 550], [355, 598], [438, 626], [507, 670], [0, 815]], '#8099a9')
      shape([[0, 669], [106, 580], [192, 606], [284, 550], [355, 598], [298, 589], [269, 599], [226, 610], [181, 645], [155, 621], [106, 626], [53, 663]], '#b8cbd4')
      shape([[640, 661], [725, 598], [781, 582], [875, 462], [924, 493], [1000, 521], [1000, 900], [680, 900]], '#6f889b')
      shape([[725, 598], [781, 582], [875, 462], [924, 493], [1000, 521], [950, 534], [910, 517], [878, 523], [859, 507], [823, 566], [798, 561]], '#b7cad5')

      const mist = ctx.createLinearGradient(0, 480, 0, 780)
      mist.addColorStop(0, '#cfdee600')
      mist.addColorStop(.59, '#cfdee698')
      mist.addColorStop(1, '#cfdee600')
      ctx.fillStyle = mist
      ctx.fillRect(0, 480, 1000, 300)
      ctx.restore()
    }

    const draw = (time: number) => {
      const pixelRatio = Math.min(window.devicePixelRatio || 1, 2)
      const width = canvas.clientWidth
      const height = canvas.clientHeight
      const pixelWidth = Math.round(width * pixelRatio)
      const pixelHeight = Math.round(height * pixelRatio)
      if (canvas.width !== pixelWidth || canvas.height !== pixelHeight) {
        canvas.width = pixelWidth
        canvas.height = pixelHeight
      }
      ctx.setTransform(pixelRatio, 0, 0, pixelRatio, 0, 0)
      drawMountain(width, height)

      const elapsed = motion.matches ? 0 : time - started
      const squadScale = Math.min(3, width / 220, height / 290)
      const distance = width * (width < 700 ? .93 : .63)
      const climb = Math.min(height * .23, distance * .33)
      const route = Array.from({ length: 41 }, (_, i) => {
        const progress = i / 40
        return {
          x: -48 * squadScale + (distance + 48 * squadScale) * progress,
          y: height - 14 * squadScale - climb * (.78 * progress ** 1.55 + .22 * progress)
            + Math.sin(progress * Math.PI * 2) * climb * .055,
          bank: (1 - progress) ** 1.5 * 11 * squadScale + 1,
        }
      })
      const ridge = route.map(({ x, y }, i): [number, number] => {
        const rise = 27 * squadScale * (1 - i / 40)
        return [x, y - rise - climb * .19]
      })
      const slope = ctx.createLinearGradient(width * .12, height, distance, height - climb)
      slope.addColorStop(0, '#cfdee5')
      slope.addColorStop(.44, '#aec3ce')
      slope.addColorStop(1, '#8fa8b9')
      const [ridgeEndX, ridgeEndY] = ridge.at(-1)!
      ctx.beginPath()
      ridge.forEach(([x, y], index) => index === 0 ? ctx.moveTo(x, y) : ctx.lineTo(x, y))
      ctx.bezierCurveTo(ridgeEndX + width * .04, ridgeEndY - climb * .13,
        width * .80, height * .85, width, height * .78)
      ctx.lineTo(width, height)
      ctx.lineTo(0, height)
      ctx.closePath()
      ctx.fillStyle = slope
      ctx.fill()

      // Wind-packed snow rounds off into the slope with diffuse light and shade.
      ctx.save()
      ctx.clip()
      ctx.scale(width, height)
      const snowLight = ctx.createRadialGradient(.18, .98, 0, .18, .98, .32)
      snowLight.addColorStop(0, '#eff6f945')
      snowLight.addColorStop(.58, '#e7f1f523')
      snowLight.addColorStop(1, '#e7f1f500')
      ctx.fillStyle = snowLight
      ctx.fillRect(0, 0, 1, 1)

      const snowShade = ctx.createRadialGradient(.76, 1.07, 0, .76, 1.07, .37)
      snowShade.addColorStop(0, '#58798f3b')
      snowShade.addColorStop(1, '#58798f00')
      ctx.fillStyle = snowShade
      ctx.fillRect(0, 0, 1, 1)
      ctx.restore()
      for (let i = 2; i < route.length - 4; i += 2) {
        const { x, y, bank } = route[i]!
        oval(x, y + (i % 4 === 0 ? 1 : -1) * bank * .24,
          bank * .15, bank * .055, '#526d7f32')
      }
      for (let i = scales.length - 1; i >= 0; i--) {
        // The leaders disappear into the haze before returning off the left edge.
        const progress = (elapsed / 42000 + .14 + i * .102) % 1
        const depth = 1 - progress * .78
        const segment = progress * (route.length - 1)
        const start = route[Math.floor(segment)]!
        const end = route[Math.ceil(segment)]!
        const fraction = segment % 1
        const x = start.x + (end.x - start.x) * fraction
        const y = start.y + (end.y - start.y) * fraction
        const stride = elapsed / 300 + i * 1.37
        ctx.globalAlpha = Math.min(1, (1 - progress) * 9)
        walker(x, y, scales[i]! * squadScale * depth, stride, i === scales.length - 1)
      }
      ctx.globalAlpha = 1
      const gust = elapsed * .126 + Math.sin(elapsed / 1200) * 30
      for (const flake of flakes) {
        const wind = gust * flake.depth
        const x = ((flake.x * width - wind) % width + width) % width
        const y = (flake.y * height + wind * .37) % height
        ctx.globalAlpha = .18 + flake.depth * .54
        line([[x, y], [x + flake.depth * 18, y - flake.depth * 6.7]], '#f2f8ff', .75 + flake.depth * 2.6)
      }
      ctx.globalAlpha = 1
      if (!motion.matches) frame = requestAnimationFrame(draw)
    }

    const refresh = () => {
      cancelAnimationFrame(frame)
      draw(performance.now())
    }
    const observer = new ResizeObserver(refresh)
    observer.observe(canvas)
    motion.addEventListener('change', refresh)
    refresh()
    return () => {
      observer.disconnect()
      motion.removeEventListener('change', refresh)
      cancelAnimationFrame(frame)
    }
  }, [])

  return <canvas className="login-snow-march" aria-hidden="true" ref={canvasRef}/>
}
