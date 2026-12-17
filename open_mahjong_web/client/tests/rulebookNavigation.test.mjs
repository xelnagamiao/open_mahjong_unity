import { readFileSync } from 'node:fs'
import publication from '../scripts/rule-publication.json' with { type: 'json' }
import display from '../../shared/ruleDisplayCatalog.json' with { type: 'json' }
import assert from 'node:assert/strict'
import test from 'node:test'
import { rulebookGroups } from '../src/constants/rulebookCatalog.js'
import { getRulebookContent } from '../src/constants/rulebookContent.js'

test('the rulebook index matches the complete Unity create-room menu in order', () => {
  assert.deepEqual(rulebookGroups.map(group => group.rule), [
    'guobiao', 'riichi', 'qingque', 'sichuan', 'changsha', 'taiwan', 'classical',
    'hongkong', 'shanghai', 'hongque', 'zhongyong', 'guizhou', 'yixing',
    'shanxi', 'hangzhou', 'hongzhong', 'guangdong', 'changchun', 'jiujiang', 'nanjing',
    'malaysia', 'shenyang', 'wenzhou', 'wuhan', 'nanchang', 'shangrao', 'duocai',
    'beijing', 'fuzhou', 'singapore', 'vietnamese', 'filipino', 'xiangshan', 'kawuxing', 'free', 'new_chinese',
  ])
})

test('every room variant has one primary file, with no HTML or inline rules', () => {
  const variants = rulebookGroups.flatMap(group => group.subRules.map(sub => sub.sub_rule))
  assert.deepEqual([...variants].sort(), display.rules.flatMap(g => g.subRules.map(s => s.sub_rule)).sort())
  assert.deepEqual(rulebookGroups.at(-1).subRules.map(sub => sub.label), ['新中式麻将', '散花天才麻将', '四海麻将'])
  for (const sub of variants) {
    const page = getRulebookContent(sub.split('/')[0], sub)
    assert.equal(page.docs.length, 1, sub)
    assert.ok(!page.description && !page.inlineText, sub)
    for (const doc of [...page.docs, ...page.supplements]) {
      assert.ok(doc.title, sub)
      if (sub === 'vietnamese/classic160') {
        assert.match(doc.url, /^https:\/\/drive\.google\.com\/file\/d\//)
        continue
      }
      assert.match(doc.url, /\.(pdf|docx)$/, sub)
      assert.ok(doc.filename.endsWith(doc.url.slice(doc.url.lastIndexOf('.'))), sub)
      const path = doc.url.slice(1)
      const original = publication.originals[path] ??
        (publication.research.includes(path.slice('rule-research/'.length)) ? path.replace('rule-research/', 'research/') : null)
      const file = new URL(original ? '../../../other/rule/' + original : '../public/' + path, import.meta.url)
      const signature = readFileSync(file).subarray(0, 4).toString('hex')
      assert.equal(signature, doc.url.endsWith('.pdf') ? '25504446' : '504b0304', sub)
    }
  }
})

test('variants use the right archive and only their own supplements', () => {
  const page = sub => getRulebookContent(sub.split('/')[0], sub)
  const primary = sub => page(sub).docs[0].url
  const additions = sub => page(sub).supplements.map(doc => doc.subRule)
  assert.equal(primary('guobiao/kshen'), '/rulebooks/K神麻雀规则说明书.pdf')
  assert.equal(primary('guobiao/huahun'), '/rulebooks/国标麻将花混癞子规则.pdf')
  assert.equal(primary('riichi/aotenjou'), primary('riichi/standard'))
  assert.ok(page('riichi/aotenjou').notes.some(note => note.includes('120000')))
  assert.equal(primary('riichi/washizu_realtime'), primary('riichi/washizu'))
  assert.equal(primary('classical/standard'), '/rulebooks/古典麻将规则.docx')
  assert.equal(primary('nanchang/standard'), primary('nanchang/mil2026'))
  assert.deepEqual(additions('nanchang/standard'), ['nanchang/standard', 'nanchang/options'])
  assert.deepEqual(additions('nanchang/new'), [])
  assert.deepEqual(additions('guangdong/mil2023-doubles'), ['guangdong/mil2023-doubles'])
  assert.ok(page('beijing/chipengti').notes.some(note => note.includes('混儿减半')))
  assert.equal(page('new_chinese/sanhua').notes.length, 0)
  assert.equal(primary('new_chinese/sanhua'), '/rulebooks/sanhua/散花天才麻将规则说明书.docx')
  assert.equal(primary('new_chinese/four_seas'), '/rulebooks/four_seas/四海麻将中文规则书.pdf')
  assert.equal(primary('xiangshan/standard'), '/rulebooks/象山麻将规则书.docx')
})
