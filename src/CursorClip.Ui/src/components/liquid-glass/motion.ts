import { COHESION, GOOEY, LIGHT, PULL, SPRINGS, setGlassTempo } from './engine'
import { HOVER_X, HOVER_Y, PRESS } from './controls/glass/physics'

export type GlassMotionLevel = 'low' | 'medium' | 'high'

export const GLASS_MOTION = {
  pressScale: 1.08,
  hoverScale: 1.04,
  hoverGrow: 0.08,
  maxGrowPx: 6,
}

type MutableSpring = { omega: number; zeta: number }
type MutableSprings = {
  press: MutableSpring
  hoverX: MutableSpring
  hoverY: MutableSpring
  dropletOut: MutableSpring
  dropletIn: MutableSpring
  slide: MutableSpring
}

const presets: Record<GlassMotionLevel, {
  motion: typeof GLASS_MOTION
  springs: MutableSprings
  pull: Partial<typeof PULL>
  cohesion: Partial<typeof COHESION>
  light: Partial<typeof LIGHT>
  gooey: Partial<typeof GOOEY>
  tempo: 'default' | 'quick'
}> = {
  high: {
    motion: { pressScale: 1.08, hoverScale: 1.04, hoverGrow: 0.08, maxGrowPx: 6 },
    springs: {
      press: { omega: 16, zeta: 0.6 },
      hoverX: { omega: 17, zeta: 0.42 },
      hoverY: { omega: 12, zeta: 0.34 },
      dropletOut: { omega: 5, zeta: 0.72 },
      dropletIn: { omega: 13, zeta: 0.7 },
      slide: { omega: 14, zeta: 0.75 },
    },
    pull: {
      on: true,
      smallReach: 4,
      smallReachPerPx: 0.15,
      reach: 3,
      reachPerPx: 0.04,
      reachMax: 10,
      release: 0.5,
      releaseBounce: 0.42,
      stretch: 0.5,
      smallStretchMax: 0.2,
      stretchMax: 0.12,
    },
    cohesion: { on: true, reach: 1.2, reachMax: 6 },
    light: { on: true, strength: 0.3, strengthDark: 0.16, riseBounce: 0.2 },
    gooey: { neckSoftness: 50, neckPull: 11, kick: 6, triggerSag: 6, smallNeckSoftness: 14 },
    tempo: 'default',
  },
  medium: {
    motion: { pressScale: 1.035, hoverScale: 1.016, hoverGrow: 0.032, maxGrowPx: 3 },
    springs: {
      press: { omega: 20, zeta: 0.82 },
      hoverX: { omega: 20, zeta: 0.74 },
      hoverY: { omega: 18, zeta: 0.70 },
      dropletOut: { omega: 8, zeta: 0.86 },
      dropletIn: { omega: 18, zeta: 0.86 },
      slide: { omega: 18, zeta: 0.88 },
    },
    pull: {
      on: true,
      smallReach: 2,
      smallReachPerPx: 0.07,
      reach: 1.5,
      reachPerPx: 0.02,
      reachMax: 5,
      release: 0.32,
      releaseBounce: 0.14,
      stretch: 0.22,
      smallStretchMax: 0.08,
      stretchMax: 0.05,
    },
    cohesion: { on: true, reach: 0.7, reachMax: 3.5 },
    light: { on: true, strength: 0.18, strengthDark: 0.10, riseBounce: 0.08 },
    gooey: { neckSoftness: 24, neckPull: 5, kick: 2.2, triggerSag: 2.5, smallNeckSoftness: 7 },
    tempo: 'quick',
  },
  low: {
    motion: { pressScale: 1.012, hoverScale: 1.005, hoverGrow: 0.01, maxGrowPx: 1.5 },
    springs: {
      press: { omega: 28, zeta: 0.99 },
      hoverX: { omega: 28, zeta: 0.99 },
      hoverY: { omega: 28, zeta: 0.99 },
      dropletOut: { omega: 14, zeta: 0.99 },
      dropletIn: { omega: 26, zeta: 0.99 },
      slide: { omega: 26, zeta: 0.99 },
    },
    pull: {
      on: false,
      smallReach: 0,
      smallReachPerPx: 0,
      reach: 0,
      reachPerPx: 0,
      reachMax: 0,
      release: 0.16,
      releaseBounce: 0,
      stretch: 0,
      smallStretchMax: 0,
      stretchMax: 0,
    },
    cohesion: { on: false, reach: 0, reachMax: 0 },
    light: { on: true, strength: 0.10, strengthDark: 0.06, riseBounce: 0 },
    gooey: { neckSoftness: 6, neckPull: 1.5, kick: 0, triggerSag: 0, smallNeckSoftness: 2 },
    tempo: 'quick',
  },
}

let currentLevel: GlassMotionLevel = 'high'

export function getGlassMotionLevel(): GlassMotionLevel {
  return currentLevel
}

export function setGlassMotionLevel(level: GlassMotionLevel) {
  const next = presets[level] ? level : 'high'
  currentLevel = next
  const p = presets[next]

  Object.assign(GLASS_MOTION, p.motion)

  const springs = SPRINGS as unknown as MutableSprings
  Object.assign(springs.press, p.springs.press)
  Object.assign(springs.hoverX, p.springs.hoverX)
  Object.assign(springs.hoverY, p.springs.hoverY)
  Object.assign(springs.dropletOut, p.springs.dropletOut)
  Object.assign(springs.dropletIn, p.springs.dropletIn)
  Object.assign(springs.slide, p.springs.slide)

  Object.assign(PRESS, p.springs.press)
  Object.assign(HOVER_X, p.springs.hoverX)
  Object.assign(HOVER_Y, p.springs.hoverY)

  Object.assign(PULL, p.pull)
  Object.assign(COHESION, p.cohesion)
  Object.assign(LIGHT, p.light)
  Object.assign(GOOEY, p.gooey)

  setGlassTempo(p.tempo)

  if (typeof document !== 'undefined') {
    document.documentElement.dataset.glassMotion = next
  }
}
