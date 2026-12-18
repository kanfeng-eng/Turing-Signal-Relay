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
    const scales = [.55, .62, .58, .65]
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
      const sway=Math.sin(phase), lift=Math.cos(phase)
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

    const draw = (time: number) => {
      const pixelRatio = Math.min(window.devicePixelRatio || 1, 2)
      const width = Math.round(canvas.clientWidth * pixelRatio)
      const height = Math.round(canvas.clientHeight * pixelRatio)
      if (canvas.width !== width || canvas.height !== height) {
        canvas.width = width
        canvas.height = height
      }
      ctx.setTransform(width / 320, 0, 0, height / 132, 0, 0)
      ctx.clearRect(0, 0, 320, 132)
      shape([[0, 44], [48, 10], [92, 68], [142, 99], [221, 120], [320, 132], [0, 132]], '#e9f0f5')
      shape([[0, 77], [48, 10], [36, 57], [63, 72], [45, 87], [100, 119], [173, 132], [0, 132]], '#a9becf')
      shape([[0, 113], [61, 103], [132, 117], [225, 124], [320, 132], [0, 132]], '#f7faf9')

      const phase = motion.matches ? 0 : (time - started) / 140
      scales.forEach((scale, i) => walker(26 + i * 41, 118 + i * 2, scale, phase + i * 1.13))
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
