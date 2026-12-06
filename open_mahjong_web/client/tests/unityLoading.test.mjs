import test from 'node:test'
import assert from 'node:assert/strict'
import { unityDownloadPercent, unityEnginePercent, unityLoadingText, formatLoadingBytes, unityBundleProgress } from '../src/utils/unityLoading.js'
import { SUPPORTED_LOCALES } from '../src/i18n/locale-utils.js'

test('engine progress stays within the dedicated startup range until readiness is confirmed', () => {
  for (const [split, mid, end] of [[true, 40, 80], [false, 49, 98]]) {
    assert.equal(unityEnginePercent(0, 0, split), 0)
    assert.equal(unityEnginePercent(0, 0.5, split), mid)
    for (const value of [0, -1, NaN, null, undefined, Infinity]) {
      assert.equal(unityEnginePercent(mid, value, split), mid)
    }
    for (const value of [1, 4]) assert.equal(unityEnginePercent(mid, value, split), end)
  }
})

test('the same bar continues through mounting without counting completed bundles twice', () => {
  assert.equal(unityBundleProgress({ completed: 0, total: 5, progress: 0 }), 80)
  assert.equal(unityBundleProgress({ completed: 2, total: 5, progress: 1 }), 85)
  assert.equal(unityBundleProgress({ completed: 2, total: 5, progress: 0.5 }), 87)
  assert.equal(unityBundleProgress({ completed: 5, total: 5, progress: 1 }), 94)
  assert.equal(unityEnginePercent(94, 1, true), 94)
})

test('download uses the whole bar and waits for verification before claiming completion', () => {
  assert.equal(unityDownloadPercent(0, { loaded: 17, total: 68 }), 25)
  assert.equal(unityDownloadPercent(25, { loaded: 34, total: 68 }), 50)
  assert.equal(unityDownloadPercent(50, { loaded: 68, total: 68 }), 99)
  assert.equal(unityDownloadPercent(50, { loaded: 17, total: 68 }), 50)
  assert.equal(unityDownloadPercent(50, { loaded: 0, total: 0 }), 50)
})

test('download copy uses received bytes and the actual download total', () => {
  const text = unityLoadingText('zh-CN')
  assert.equal(text.artDownload + ' ' + formatLoadingBytes({ loaded: 17.6e6, total: 41.8e6 }), '正在下载资源 17.6 / 41.8 MB')
  assert.equal(formatLoadingBytes({ loaded: 50e6, total: 41.8e6 }), '41.8 / 41.8 MB')
  assert.equal(formatLoadingBytes({ loaded: 0, total: 0 }), '')
})

test('checking, cache hit, startup and ready states do not claim to be downloads', () => {
  const text = unityLoadingText('zh-CN')
  assert.equal(text.checking, '正在准备牌桌资源…')
  assert.equal(text.artReady, '牌桌资源已就绪，正在启动游戏。')
  assert.equal(text.starting, '正在启动游戏。')
  assert.equal(text.ready, '准备完成，即将进入游戏。')
})

test('all supported locales cover every loading phase, accessibility and retry action', () => {
  const keys = Object.keys(unityLoadingText('zh-CN')).sort()
  for (const locale of SUPPORTED_LOCALES) {
    const text = unityLoadingText(locale)
    assert.deepEqual(Object.keys(text).sort(), keys, locale)
    for (const value of Object.values(text)) assert.ok(value.trim(), locale)
    if (['ja', 'fr', 'de', 'ru', 'es'].includes(locale)) {
      assert.notEqual(text, unityLoadingText('en'), locale)
      assert.notEqual(text.error, unityLoadingText('en').error, locale)
    }
  }
  assert.equal(unityLoadingText('zh-HK'), unityLoadingText('zh-TW'))
  assert.equal(unityLoadingText('ja-JP'), unityLoadingText('ja'))
  assert.equal(unityLoadingText('es_MX'), unityLoadingText('es'))
  assert.equal(unityLoadingText('fr-CA'), unityLoadingText('fr'))
  assert.equal(unityLoadingText('unsupported'), unityLoadingText('en'))
})
