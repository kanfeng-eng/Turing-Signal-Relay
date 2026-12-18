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
    const flakes = Array.from({ length: 100 }, () => ({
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

    function walker(x: number, y: number, size: number, phase: number){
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
      line([[5,-45],[sway*11,-35],[sway*16+3,-29]],'#899789',7)
      oval(sway*16+4,-29,3,3,'#dba784')
      ctx.restore()
      leg(sway,'#758579')
      ctx.restore()
    }

    function drawMountain(width: number, height: number){
      ctx.save()
      ctx.scale(width/1000,height/900)
      const sky=ctx.createLinearGradient(0,0,170,900)
      sky.addColorStop(0,'#203849')
      sky.addColorStop(.51,'#657d8d')
      sky.addColorStop(1,'#d8e3e6')
      ctx.fillStyle=sky
      ctx.fillRect(0,0,1000,900)
      const light=ctx.createRadialGradient(738,274,30,738,274,550)
      light.addColorStop(0,'#edf2ee90')
      light.addColorStop(1,'#edf2ee00')
      ctx.fillStyle=light
      ctx.fillRect(0,0,1000,900)
      shape([[0,568],[130,477],[215,522],[359,384],[432,443],[484,388],[555,436],[705,261],[799,381],[838,351],[1000,533],[1000,900],[0,900]],'#879ba9')
      shape([[440,573],[555,436],[705,261],[763,364],[792,377],[829,428],[761,393],[733,414],[715,353],[688,393],[659,386],[624,452],[595,438],[534,520]],'#e2e9e8')
      shape([[705,261],[799,381],[838,351],[1000,533],[1000,722],[787,533],[741,452],[769,474],[728,363]],'#697f92')
      shape([[503,528],[484,388],[432,443],[359,384],[215,522],[343,466],[358,440],[379,471],[420,458]],'#b4c4ce')
      shape([[0,653],[159,600],[218,637],[362,564],[507,618],[687,510],[816,570],[1000,503],[1000,900],[0,900]],'#607b8d')
      shape([[362,564],[507,618],[687,510],[816,570],[1000,503],[895,601],[822,613],[731,575],[627,624],[606,600],[523,663]],'#acbec7')
      const mist=ctx.createLinearGradient(0,535,0,772)
      mist.addColorStop(0,'#e3edf000');mist.addColorStop(.62,'#e3edf086');mist.addColorStop(1,'#e3edf000')
      ctx.fillStyle=mist;ctx.fillRect(0,535,1000,240)
      shape([[0,681],[70,638],[139,584],[190,657],[246,685],[301,767],[367,814],[534,852],[707,877],[1000,882],[1000,900],[0,900]],'#edf2f0')
      shape([[0,774],[79,671],[139,584],[117,659],[157,699],[121,716],[208,798],[313,860],[409,900],[0,900]],'#a3bac7')
      shape([[0,843],[79,777],[125,784],[178,809],[241,820],[320,853],[480,881],[668,900],[0,900]],'#d7e3e6')
      shape([[0,866],[87,839],[173,843],[260,859],[330,879],[521,900],[0,900]],'#f3f5f1')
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
      const ridge = route.map(({ x, y }, i): [number, number] => [
        x, y - climb * (.4 + Math.sin(i / 40 * Math.PI) * .13),
      ])
      const slope = ctx.createLinearGradient(0, height, distance, height - climb)
      slope.addColorStop(0, '#d7e3e6')
      slope.addColorStop(.48, '#adbfca')
      slope.addColorStop(.77, '#8ca3b1')
      slope.addColorStop(1, '#8ca3b100')
      shape([...ridge, [width, height * .91], [width, height], [0, height]], slope)

      const lowerBank = route.map(({ x, y, bank }): [number, number] => [x, y + bank * .6])
      const upperBank = route.map(({ x, y, bank }): [number, number] => [x, y - bank * .55])
      const packedSnow = ctx.createLinearGradient(0, 0, distance, 0)
      packedSnow.addColorStop(0, '#607b8d42')
      packedSnow.addColorStop(.55, '#607b8d37')
      packedSnow.addColorStop(1, '#607b8d00')
      shape([...lowerBank, ...upperBank.reverse()], packedSnow)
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
        walker(x, y, scales[i]! * squadScale * depth, stride)
      }
      ctx.globalAlpha = 1
      for (const flake of flakes) {
        const wind = elapsed * flake.depth * .095
        const x = ((flake.x * width - wind) % width + width) % width
        const y = (flake.y * height + wind * .37) % height
        ctx.globalAlpha = .14 + flake.depth * .44
        line([[x, y], [x + flake.depth * 7, y - flake.depth * 2.6]], '#f2f8ff', flake.depth * 1.7)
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
