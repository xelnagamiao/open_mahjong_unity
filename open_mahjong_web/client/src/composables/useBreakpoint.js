import { computed, onBeforeUnmount, onMounted, ref } from 'vue'

const QUERIES = {
  phone: '(max-width: 767.98px)',
  tablet: '(min-width: 768px) and (max-width: 991.98px)',
  desktop: '(min-width: 992px) and (max-width: 1199.98px)',
  large: '(min-width: 1200px)',
}

/**
 * 档位判断：phone / tablet / desktop / large。
 *
 * 只用于“交互形态”切换（抽屉、弹窗是否全屏、图表配置），
 * 不要用它计算布局宽高；布局尺寸交给 CSS。
 *
 * 首屏默认 desktop，避免静态壳/桌面端先渲染成手机再跳动。
 */
export function useBreakpoint() {
  const matches = ref({ phone: false, tablet: false, desktop: true, large: false })
  const mqls = {}
  const handlers = new Map()

  function sync() {
    const next = {}
    for (const [name, mql] of Object.entries(mqls)) {
      next[name] = mql.matches
    }
    matches.value = next
  }

  onMounted(() => {
    if (typeof window === 'undefined' || !window.matchMedia) return

    for (const [name, query] of Object.entries(QUERIES)) {
      const mql = window.matchMedia(query)
      const handler = () => sync()
      if (mql.addEventListener) mql.addEventListener('change', handler)
      else if (mql.addListener) mql.addListener(handler)
      mqls[name] = mql
      handlers.set(name, handler)
    }

    sync()
  })

  onBeforeUnmount(() => {
    for (const [name, mql] of Object.entries(mqls)) {
      const handler = handlers.get(name)
      if (!handler) continue
      if (mql.removeEventListener) mql.removeEventListener('change', handler)
      else if (mql.removeListener) mql.removeListener(handler)
    }
    handlers.clear()
  })

  return {
    matches,
    isPhone: computed(() => matches.value.phone),
    isTablet: computed(() => matches.value.tablet),
    isDesktop: computed(() => matches.value.desktop),
    isLarge: computed(() => matches.value.large),
  }
}
