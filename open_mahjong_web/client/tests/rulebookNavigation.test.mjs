import assert from 'node:assert/strict'
import test from 'node:test'
import { rulebookGroups } from '../src/constants/rulebookCatalog.js'
import { getRulebookContent } from '../src/constants/rulebookContent.js'

test('the rulebook index matches the complete Unity create-room menu in order', () => {
  assert.deepEqual(rulebookGroups.map(group => group.rule), [
    'guobiao', 'riichi', 'qingque', 'sichuan', 'changsha', 'taiwan', 'classical',
    'hongkong', 'shanghai', 'hongque', 'zhongyong', 'free', 'guizhou', 'yixing',
    'shanxi', 'hangzhou', 'hongzhong', 'guangdong', 'changchun', 'jiujiang', 'nanjing',
    'malaysia', 'shenyang', 'wenzhou', 'wuhan', 'nanchang', 'shangrao', 'duocai',
    'beijing', 'fuzhou', 'singapore', 'vietnamese', 'filipino', 'new_chinese',
  ])
})

test('each selectable variant provides reading material inside its parent', () => {
  for (const { rule, subRules } of rulebookGroups) {
    assert.ok(subRules.length, rule)
    for (const { sub_rule } of subRules) {
      const page = getRulebookContent(rule, sub_rule)
      assert.ok(page.description || page.inlineText?.length || page.docs?.length, sub_rule)
      for (const doc of page.docs ?? []) assert.ok(doc.title && doc.url, sub_rule)
    }
  }
})

test('variant selection isolates original documents and keeps supplements with their base rules', () => {
  const docs = sub => getRulebookContent(sub.split('/')[0], sub).docs
  assert.deepEqual(docs('guobiao/kshen').map(doc => doc.url), ['/rulebooks/K神麻雀规则说明书.pdf'])
  assert.ok(getRulebookContent('guobiao', 'guobiao/huahun').inlineText.length)
  assert.match(docs('riichi/washizu_realtime')[0].url, /#realtime$/)
  assert.deepEqual(docs('nanchang/standard').map(doc => doc.subRule), ['nanchang/standard', 'nanchang/mil2026'])
  assert.deepEqual(docs('guangdong/mil2023-doubles').map(doc => doc.subRule), ['guangdong/mil2023-doubles', 'guangdong/mil2023'])
  assert.ok(docs('new_chinese/sanhua').every(doc => doc.url.startsWith('/rulebooks/sanhua/')))
})
