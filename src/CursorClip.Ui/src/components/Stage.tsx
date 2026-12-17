import { createContext, useContext, useLayoutEffect, useState, type ReactNode } from 'react'
import { GlassLayer, setGlassMotionLevel, type GlassMotionLevel } from './liquid-glass'
import { demo } from '@/bridge/hostBridge'
import type { GlassAnimationIntensity } from '@/bridge/types'

type Theme = 'light' | 'dark'
const key = 'cursorclip.theme'
const motionKey = 'cursorclip.glassMotion'
const ThemeContext = createContext<{ theme: Theme; setTheme: (theme: Theme) => void } | null>(null)
export const useTheme = () => useContext(ThemeContext)!

export function toGlassMotionLevel(intensity?: GlassAnimationIntensity | null): GlassMotionLevel {
  if (intensity === 'Low') return 'low'
  if (intensity === 'Medium') return 'medium'
  return 'high'
}

export function applyGlassMotion(intensity?: GlassAnimationIntensity | null, persist = true) {
  const level = toGlassMotionLevel(intensity)
  setGlassMotionLevel(level)
  if (persist) {
    try { localStorage.setItem(motionKey, level) } catch { /* ignore */ }
  }
}

function initialMotion(): GlassMotionLevel {
  const override = new URLSearchParams(location.search).get('motion')
  if (override === 'low' || override === 'medium' || override === 'high') return override
  try {
    const saved = localStorage.getItem(motionKey)
    if (saved === 'low' || saved === 'medium' || saved === 'high') return saved
  } catch { /* ignore */ }
  return 'high'
}

setGlassMotionLevel(initialMotion())

function initialTheme(): Theme {
  const override = new URLSearchParams(location.search).get('theme')
  if (override === 'dark' || override === 'light') return override
  try { return localStorage.getItem(key) === 'dark' ? 'dark' : 'light' }
  catch { return 'light' }
}

// Keep each pane's glass independent so the gap and unused preview area stay transparent.
export function GlassPane() {
  const dark = useTheme().theme === 'dark'
  return <div className="shell" data-glass-host="" aria-hidden>
    <GlassLayer swell={false} tint={dark ? .38 : .22} blur={dark ? .45 : .32}
      optics={{
        bendMode:'bezel', bendDepth:.048, refraction:1.48, shadow:0, light:.54, inner:.22, bevel:.46,
        tintColor: dark ? '#18212e' : '#ffffff', borderColor:'#ffffff',
        borderAlpha: dark ? .2 : .75, rimShine: dark ? .44 : .7, dispersion:.18,
      }}/>
  </div>
}

export function Stage({ width, height, children }: { width: number; height: number; children: ReactNode }) {
  const [theme, update] = useState(initialTheme)
  useLayoutEffect(() => { document.documentElement.dataset.theme = theme },[theme])
  function setTheme(next: Theme) {
    update(next)
    try { localStorage.setItem(key,next) } catch { /* Session-only when storage is unavailable. */ }
  }
  return <ThemeContext.Provider value={{ theme, setTheme }}>
    <div className={demo ? 'viewport demo' : 'viewport'}>
      <main className="stage" data-glass-skip="" style={{ width, height }}>{children}</main>
    </div>
  </ThemeContext.Provider>
}
