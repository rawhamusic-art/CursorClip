import type { ImageAnnotationDto, ImageEditRequestDto, ProcessedImagePreviewDto } from './types'

function canvas(width: number, height: number) {
  const el = document.createElement('canvas')
  el.width = width
  el.height = height
  return el.getContext('2d')!
}

export const ocrText = '月間アクティブユーザー\n48,216  ↑ 24.8%\n2026年 7月 – 12月\n今期  48,216    前期  31,824'
// Retain only the generated sample, never a user's clipboard image.
let sample: { canvas: HTMLCanvasElement; preview: ProcessedImagePreviewDto } | undefined
export function chartSource(url?: string | null) {
  return sample && url === sample.preview.dataUrl ? sample : undefined
}
export function chart() {
  const c = canvas(1280, 800)
  const sky = c.createLinearGradient(0, 0, 1260, 800)
  sky.addColorStop(0, '#172951')
  sky.addColorStop(.6, '#101932')
  sky.addColorStop(1, '#1b1642')
  c.fillStyle = sky
  c.fillRect(0,0,1280,800)
  const label = (str: string, x: number, y: number, size = 24, color = '#a4b4dc', weight = 500) => {
    c.fillStyle = color
    c.font = weight + ' ' + size + 'px "Segoe UI", "Yu Gothic UI", sans-serif'
    c.fillText(str,x,y)
  }
  label('月間アクティブユーザー', 66, 92, 34, '#e4ecff', 600)
  label('2026年 7月 – 12月', 982, 90)
  label('48,216', 61, 210, 92, '#ffffff', 600)
  c.fillStyle = '#174654'
  c.beginPath()
  c.roundRect(373,151,157,60,30)
  c.fill()
  label('↑ 24.8%', 398, 192, 30, '#66f6c8', 600)
  const series = [
    { name: '前期  31,824', color: '#ab91ff', values: [9,12,17,15,18,14,17,24,21,26,23,27,25,29,27,31.824] },
    { name: '今期  48,216', color: '#44dcff', values: [14,19,18,26,23,28,27,33,31,37,35,41,36,43,41,48.216] },
  ]
  for (let i = 0; i <= 5; i++) {
    const y = 680 - i * 80
    c.fillStyle = '#a5c6ff26'
    c.fillRect(142, y, 1040, 2)
    label(i ? i * 10 + 'k' : '0', 62, y + 7)
    label(i + 7 + '月', 126 + i * 206, 738)
  }
  series.forEach(({ name, values, color }, j) => {
    c.fillStyle = color
    c.beginPath()
    c.arc(989 - j * 202, 186, 10, 0, 7)
    c.fill()
    label(name, 1011 - j * 202, 194, 24, '#e4ecff')
    const path = new Path2D()
    let previous = 0
    values.forEach((value, i) => {
      const x = 144 + 68 * i, y = 680 - 8 * value
      if (!i) path.moveTo(x, y)
      else path.bezierCurveTo(x - 36, previous, x - 30, y, x, y)
      previous = y
      if (i === values.length - 1) {
        c.beginPath()
        c.arc(x,y,11,0,7)
        c.fillStyle = '#fff'
        c.fill()
        c.lineWidth = 6
        c.strokeStyle = color
        c.stroke()
      }
    })
    c.shadowColor = color
    c.shadowBlur = 17
    c.stroke(path)
    c.shadowBlur = 0
    path.lineTo(1164,680)
    path.lineTo(144,680)
    const fade = c.createLinearGradient(0, 320, 0, 690)
    fade.addColorStop(0, color + '64')
    fade.addColorStop(1, color + '00')
    c.fillStyle = fade
    c.fill(path)
  })
  const dataUrl = c.canvas.toDataURL()
  const { width, height } = c.canvas
  sample = { canvas:c.canvas, preview:{ dataUrl, width, height, format:'Png', byteLength:atob(dataUrl.split(',')[1]).length } }
  return dataUrl
}

function annotate(c: CanvasRenderingContext2D, a: ImageAnnotationDto) {
  const { startX: x, startY: y, endX: ex, endY: ey } = a
  const left = Math.min(x,ex), top = Math.min(y,ey), w = Math.abs(ex-x), h = Math.abs(ey-y)
  c.save()
  c.strokeStyle = c.fillStyle = a.colorHex
  c.lineWidth = a.strokeWidth
  c.beginPath()
  switch (a.kind) {
    case 'Arrow':
      c.moveTo(x,y)
      c.lineTo(ex,ey)
      c.stroke()
      c.translate(ex,ey)
      c.rotate(Math.atan2(ey-y, ex-x))
      c.beginPath()
      c.moveTo(0,0)
      c.lineTo(-4*a.strokeWidth, -2*a.strokeWidth)
      c.lineTo(-4*a.strokeWidth, 2*a.strokeWidth)
      c.fill()
      break
    case 'Text':
      c.font = a.fontSize + 'px "Yu Gothic UI", sans-serif'
      c.lineWidth = Math.max(1, a.fontSize/14)
      c.strokeStyle = '#0009'
      c.strokeText(a.text ?? '',x,y)
      c.fillText(a.text ?? '',x,y)
      break
    case 'Highlight':
      c.globalAlpha = 100/255
      c.fillRect(left,top,w,h)
      break
    case 'Mosaic': {
      const small = canvas(Math.max(1, Math.ceil(w/a.blockSize)), Math.max(1, Math.ceil(h/a.blockSize)))
      small.drawImage(c.canvas, left, top, w, h, 0, 0, small.canvas.width, small.canvas.height)
      c.imageSmoothingEnabled = false
      c.drawImage(small.canvas, left, top, w, h)
      break
    }
    case 'Blur':
      c.rect(left,top,w,h)
      c.clip()
      c.filter = 'blur(' + a.blurSigma + 'px)'
      c.drawImage(c.canvas,0,0)
      break
    case 'Pen': {
      c.lineCap = 'round'
      c.lineJoin = 'round'
      const pts = a.points
      if (pts && pts.length >= 2) {
        c.moveTo(pts[0].x, pts[0].y)
        for (let i = 1; i < pts.length - 1; i++) {
          c.quadraticCurveTo(pts[i].x, pts[i].y, (pts[i].x + pts[i + 1].x) / 2, (pts[i].y + pts[i + 1].y) / 2)
        }
        c.lineTo(pts[pts.length - 1].x, pts[pts.length - 1].y)
        c.stroke()
      } else if (pts && pts.length === 1) {
        c.arc(pts[0].x, pts[0].y, Math.max(1, a.strokeWidth / 2), 0, Math.PI * 2)
        c.fill()
      } else {
        c.moveTo(x, y); c.lineTo(ex, ey); c.stroke()
      }
      break
    }
  }
  c.restore()
}

export async function processImage(url: string, request: ImageEditRequestDto): Promise<ProcessedImagePreviewDto> {
  const img = new Image()
  img.src = url
  await img.decode()
  const c = canvas(img.naturalWidth, img.naturalHeight)
  c.drawImage(img, 0, 0)
  request.annotations.forEach(a => annotate(c, a))
  const rect = request.cropRect ?? { x: 0, y: 0, width: img.width, height: img.height }
  let width = request.targetWidth ?? rect.width, height = request.targetHeight ?? rect.height
  if (request.maintainAspectRatio && (request.targetWidth || request.targetHeight)) {
    const scale = Math.min(request.targetWidth ? width / rect.width : Infinity, request.targetHeight ? height / rect.height : Infinity)
    width = Math.max(1, Math.round(rect.width * scale))
    height = Math.max(1, Math.round(rect.height * scale))
  }
  const output = canvas(width, height)
  output.imageSmoothingQuality = 'high'
  output.drawImage(c.canvas, rect.x, rect.y, rect.width, rect.height, 0, 0, width, height)
  const dataUrl = output.canvas.toDataURL('image/' + request.format.toLowerCase(), request.quality / 100)
  if (!dataUrl.startsWith('data:image/')) throw new Error('画像サイズを小さくしてください')
  return { width, height, format: request.format, byteLength: atob(dataUrl.split(',')[1]).length, dataUrl }
}
