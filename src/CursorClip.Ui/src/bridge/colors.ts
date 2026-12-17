import type { ColorInput } from './hostBridge'
import type { ColorConversionsDto } from './types'

const degrees = (n: number) => (n % 360 + 360) % 360
const linear = (x: number) => x <= .04045 ? x / 12.92 : ((x + .055) / 1.055) ** 2.4
const round = (value: number, places = 4) => Number(value.toFixed(places))

// Match the host's sRGB → OKLab D65 conversion and fractional HSL channels.
export function convert(input: ColorInput): ColorConversionsDto {
  let { r = 0, g = 0, b = 0, a = 255 } = input
  if (input.hex) {
    let digits = input.hex.trim().replace(/^#/, '')
    if (digits.length <= 4) digits = digits.replace(/./g, '$&$&')
    if (!/^[\da-f]{6}([\da-f]{2})?$/i.test(digits)) throw new Error('HEX の値を確認してください')
    ;[r, g, b, a = 255] = digits.match(/../g)!.map(v => parseInt(v, 16))
  } else if (input.h != null) {
    const light = input.l ?? 0
    const amp = (input.s ?? 0) * Math.min(light, 1 - light)
    const channel = (n: number) => {
      const k = (n + degrees(input.h!) / 30) % 12
      return Math.round(255 * (light - amp * Math.max(-1, Math.min(k - 3, 9 - k, 1))))
    }
    r = channel(0)
    g = channel(8)
    b = channel(4)
  }
  const [red, green, blue] = [r / 255, g / 255, b / 255]
  const max = Math.max(red, green, blue), min = Math.min(red, green, blue)
  const delta = max - min, l = (max + min) / 2
  const s = delta ? Math.min(1, delta / (1 - Math.abs(2 * l - 1))) : 0
  const h = delta ? degrees(60 * (max === red ? (green - blue) / delta :
    max === green ? 2 + (blue - red) / delta : 4 + (red - green) / delta)) : 0
  const [R, G, B] = [red, green, blue].map(linear)
  const u = Math.cbrt(.4122214708 * R + .5363325363 * G + .0514459929 * B)
  const v = Math.cbrt(.2119034982 * R + .6806995451 * G + .1073969566 * B)
  const w = Math.cbrt(.0883024619 * R + .2817188376 * G + .6299787005 * B)
  const L = .2104542553 * u + .793617785 * v - .0040720468 * w
  const x = 1.9779984951 * u - 2.428592205 * v + .4505937099 * w
  const y = .0259040371 * u + .7827717662 * v - .808675766 * w
  const C = delta ? Math.hypot(x, y) : 0
  const H = delta ? degrees(Math.atan2(y, x) * 180 / Math.PI) : 0
  const alpha = a < 255 ? round(a / 255) : null
  const css = (name: string, body: string) => alpha == null ? `${name}(${body})` : `${name}a(${body}, ${alpha})`
  return {
    r, g, b, a, h, s, l,
    hex: '#' + (alpha == null ? [r,g,b] : [r,g,b,a]).map(n => n.toString(16).padStart(2,'0')).join('').toUpperCase(),
    rgb: css('rgb', `${r}, ${g}, ${b}`),
    hsl: css('hsl', `${round(h)}, ${round(s*100)}%, ${round(l*100)}%`),
    oklch: `oklch(${round(L*100,5)}% ${round(C,7)} ${round(H,5)}${alpha == null ? '' : ' / ' + alpha})`,
  }
}
