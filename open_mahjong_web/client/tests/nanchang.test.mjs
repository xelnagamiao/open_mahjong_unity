import test from 'node:test'
import assert from 'node:assert/strict'
import {build} from 'esbuild'
import {fileURLToPath} from 'node:url'
import roomSettings from '../../server/utils/nanchangRoomSettings.js'
import {loadNanchangForm,buildNanchangRoomPayload} from '../src/utils/nanchangRoomConfig.js'
import {parseNanchangFan,nanchangInfoAt,nanchangWaitsAt,nanchangWaitData,nanchangHint,nanchangLedgerRows} from '../src/utils/nanchangReplay.js'
const compiled=await build({entryPoints:[fileURLToPath(new URL('../src/game2d/replay/recordReplay.ts',import.meta.url))],bundle:true,platform:'node',format:'esm',write:false,logLevel:'silent'})
const {RecordReplay,isRecordSilentTick}=await import('data:text/javascript;base64,'+Buffer.from(compiled.outputFiles[0].text).toString('base64'))
const localCompiled=await build({entryPoints:[fileURLToPath(new URL('../src/game2d/calc/nanchangLocal.ts',import.meta.url))],bundle:true,platform:'node',format:'esm',write:false,logLevel:'silent'})
const {NanchangLocal}=await import('data:text/javascript;base64,'+Buffer.from(localCompiled.outputFiles[0].text).toString('base64'))

test('declared jingdiao quotes for the four video examples and the dealer screenshot',()=>{
  for(const [before,melds,indicator,win,index,points] of [
    [[39,39,39,31,31,14,17,41,42,43,45,47,46],[],39,11,1,31],
    [[47,47,16,16,16,21,23],['k43','k34'],47,23,1,31],
    [[47,47,16,16,16,21,23],['k43','k34'],47,22,1,62],
    [[41,41,42,31,31,33,12,12,12,23,23,47,47],[],41,31,1,47],
    [[34,34,11,12,13,18,18,24,25,26,45,47,46],[],33,18,0,78],
  ]){
    const solver=new NanchangLocal(melds,{indicator,index,declared_jingdiao:true})
    assert.equal(solver.describe([...before,win],win).self_draw_points,points)
  }
})

test('declared jingdiao quotes score eligible hand types',()=>{
  const cases=[
    [[11,11,11,11,12,12,12,41,42,43,44,45,46],47,11,47],
    [[11,11,11,13,13,22,23,31,31,45,47,47,47],13,45,47],
    [[11,11,11,21,21,21,31,31,31,41,41,41,45],22,45,79],
    [[11,11,12,12,21,21,22,22,31,31,32,32,45],45,45,158],
    [[11,12,13,21,22,23,31,32,33,45,45,45,47],47,45,62],
  ]
  for(const [before,win,indicator,points] of cases){
    const solver=new NanchangLocal([],{indicator,index:1,declared_jingdiao:true})
    assert.equal(solver.describe([...before,win],win).self_draw_points,points)
  }
})
const mm=t=>t>=11&&t<=19?0x40+t%10:t>=21&&t<=29?0x60+t%10:t>=31&&t<=39?0xc0+t%10:(0xa0+t%10)
function replay(ticks,hands,extra={}) {
  const round={seats:[0,1,2,3],tiles_list:[11,12,13,14,15,16],start_player_index:0,nanchang:{indicator:45,secondary:47,start_scores:[0,0,0,0]},...Object.fromEntries(hands.map((h,i)=>['p'+i+'_tiles',h])),action_ticks:ticks,...extra}
  const scores=ticks.findLast(t=>t[0]==='nanchang'&&t[1]==='state')?.[3] || [0,0,0,0]
  return new RecordReplay({game_id:'nanchang-fixture',rule:'nanchang',players:[0,1,2,3].map(i=>({user_id:101+i,username:String(i),score:scores[round.seats[i]],rank:1,original_player_index:i})),record:{game_title:{rule:'nanchang'},game_round:{round_index_1:round}}})
}
test('Nanchang subrules default to tactical claims and keep an explicit opt-out',()=>{
  for(const sub_rule of ['nanchang/mil2026','nanchang/standard','nanchang/new']) {
    for(const config of [{sub_rule},{sub_rule,tactical_call:false}]) {
      const form=loadNanchangForm({room_rule:'nanchang'},config)
      const payload=buildNanchangRoomPayload(form).room_config
      const expected=config.tactical_call??true
      assert.equal(payload.tactical_call,expected)
      assert.equal(roomSettings.normalizeNanchangRoomConfig(payload,Error).tactical_call,expected)
    }
    assert.equal(roomSettings.normalizeNanchangRoomConfig({sub_rule},Error).tactical_call,true)
  }
})
test('new Nanchang rooms inherit MIL round selection and use their own version',()=>{
  const form=loadNanchangForm({room_rule:'nanchang',game_round:2},{sub_rule:'nanchang/new',game_round:2})
  const payload=buildNanchangRoomPayload(form).room_config
  assert.equal(payload.game_round,2)
  assert.deepEqual(payload.detailed_config,{rule_version:'nanchang-new'})
  assert.equal(roomSettings.normalizeNanchangRoomConfig(payload,Error).detailed_config.rule_version,'nanchang-new')
  assert.throws(()=>roomSettings.normalizeNanchangRoomConfig({...payload,detailed_config:{rule_version:'nanchang-new',upper_lower_jing:true}},Error))
})
test('existing subrules round-trip the optional jing settings through event presets',()=>{
  for(const sub_rule of ['nanchang/mil2026','nanchang/standard']) {
    const options={upper_lower_jing:true,buried_mine:true,same_song:true}
    const form=loadNanchangForm({}, {sub_rule,detailed_config:options})
    const payload=buildNanchangRoomPayload(form).room_config
    const normalized=roomSettings.normalizeNanchangRoomConfig(payload,Error)
    assert.deepEqual(normalized.detailed_config,{rule_version:payload.detailed_config.rule_version,...options})
    assert.throws(()=>roomSettings.normalizeNanchangRoomConfig({...payload,detailed_config:{buried_mine:true}},Error))
  }
})
test('singles room contract keeps one supported version',()=>{
  const form=loadNanchangForm({room_rule:'nanchang',room_name:'南昌测试'})
  const payload=buildNanchangRoomPayload(form)
  assert.equal(payload.room_config.sub_rule,'nanchang/mil2026')
  assert.deepEqual(payload.room_config.detailed_config,{rule_version:'mil-nanchang-2026'})
  form.sub_rule='nanchang/doubles';assert.throws(()=>buildNanchangRoomPayload(form))
})
test('standard room, declared shape and payment quotes',()=>{
  for (const label of ['平和', '平胡'])
    assert.deepEqual(parseNanchangFan(`NC|0|番|${label}`), {name:'平和', value:'0番'})
  const form=loadNanchangForm({room_rule:'nanchang'}, {sub_rule:'nanchang/standard'})
  const config=buildNanchangRoomPayload(form).room_config
  const {normalizeNanchangRoomConfig}=roomSettings
  assert.equal(normalizeNanchangRoomConfig(config,Error).detailed_config.rule_version,'nanchang-standard')
  assert.throws(()=>normalizeNanchangRoomConfig({...config,game_round:1},Error))
  assert.throws(()=>normalizeNanchangRoomConfig({...config,detailed_config:{rule_version:'mil-nanchang-2026'}},Error))
  const context={indicator:45,index:1,rule_version:'nanchang-standard',declared_jingdiao:true,declared_shape:'seven_pairs'}
  const solver=new NanchangLocal([],context)
  const hint=solver.describe([11,11,12,12,21,21,22,22,31,31,32,32,45,45],45)
  assert.equal(hint.self_draw_points,143)
  assert.equal(hint.status,'self_draw_only')
  const flat=new NanchangLocal([],{...context,indicator:47,declared_jingdiao:false,declared_shape:''})
  const row=flat.describe([11,12,13,14,15,16,22,23,24,31,32,47,41,41],41)
  assert.equal(row.self_draw_points,8)
  assert.equal(row.status,'allowed')
})
test('hint labels prioritize restrictions over numeric quotes',()=>{
  for(const [status,label,kind] of [['unmet','未满足','wuyi'],['below_minimum','未起和','wuyi'],['self_draw_only','仅自摸','zimo'],['allowed','12分','dianhe']])
    assert.deepEqual(nanchangHint({status,points:12,self_draw:true,self_draw_points:24}),{label,kind})
  assert.equal(nanchangHint({status:'allowed',points:16,ron_points:{0:16,1:12,2:0}}).label,'12～16分')
  assert.equal(nanchangHint({status:'allowed',points:15,points_min:15,points_max:46}).label,'15～46分')
  assert.equal(nanchangHint({status:'allowed',points:16,unit:'子'}).label,'16子')
})
test('new Nanchang local hints use child points and return self-draw-only when ron is missed',()=>{
  const hand=[11,12,13,14,15,16,22,23,24,31,32,33,41,41]
  const normal=new NanchangLocal([],{rule_version:'nanchang-new',index:1})
  const row=normal.describe(hand,41)
  assert.equal(row.status,'allowed')
  assert.equal(row.unit,'子')
  assert.equal(row.points,16)
  assert.equal(row.self_draw_points,32)
  const passed=new NanchangLocal([],{rule_version:'nanchang-new',index:1,missed_fan:8})
  assert.equal(passed.describe(hand,41).status,'self_draw_only')
})
test('wait cache does not look ahead or count the indicator twice',()=>{
  const hand=[11,12,13,21,22,23,31,32,33,41,41,41,45],key=hand.join(',')
  const row={tile:45,status:'allowed',points:12,self_draw:true,self_draw_points:24}
  const round={nanchang:{indicator:45},nanchang_hints:{0:{[key]:[row]}},action_ticks:[['nanchang','waits',0,{}]]}
  assert.equal(nanchangWaitsAt(round,0,0,[...hand].reverse()).length,1)
  assert.equal(nanchangWaitsAt(round,1,0,hand).length,0)
  const out=nanchangWaitData(round,0,0,hand,{seats:[]},v=>v)
  assert.equal(out.details[0].remaining_count,3)
  assert.equal(out.details[0].label,'12分')
})
test('jingdiao replay declaration does not mutate the round header',()=>{
  const initial={declared_jingdiao:[false,false,false,false]}
  const round={nanchang:initial,action_ticks:[['nanchang','jingdiao',1]]}
  assert.equal(nanchangInfoAt(round,1).declared_jingdiao[1],true)
  assert.equal(initial.declared_jingdiao[1],false)
})
test('buried lower jing is revealed only at the recorded settlement step',()=>{
  const start={indicator:16,secondary:17,lower_indicator:null,buried_mine:true}
  const settled={...start,lower_indicator:29,ledger:{changes:[-4,12,-4,-4]}}
  const round={nanchang:start,action_ticks:[['c',13,'F'],['nanchang','state',settled]]}
  assert.equal(nanchangInfoAt(round,1).lower_indicator,null)
  assert.equal(nanchangInfoAt(round,2).lower_indicator,29)
  assert.equal(nanchangInfoAt(round,0).lower_indicator,null)
})
test('tactical chow and pung applications leave the discard live for the original player to win',()=>{
  const ticks=[['c',13,'F'],['ca',1,'cr',13],['ca',2,'p',13],
    ['nanchang','win_source',1,0,'discard',13,{}],['hu_first',1,4,['NC|1|番|德国'],[-4,4,0,0],13]]
  const r=replay(ticks,[[13],[14,15],[13,13],[]])
  for(const [i,seat,kind] of [[1,1,'chow'],[2,2,'pung']]) {
    assert.equal(isRecordSilentTick(ticks[i],'nanchang'),false)
    const event=r.eventForStep(0,i)
    assert.equal(event.category,'claim');assert.equal(event.event.kind,kind);assert.equal(event.event.actor_seat,seat)
    const s=r.build(0,i+1).snapshot
    assert.deepEqual(s.seats[0].discard_pile,[mm(13)])
    assert.ok(s.seats.every(s=>!s.melds.length))
  }
  assert.equal(r.eventForStep(0,4).event.actor_seat,1)
})
test('replaying jingdiao keeps one physical reserved tile and a separate new draw',()=>{
  const ticks=[['nanchang','jingdiao',1,'',45],['d',45]]
  const r=replay(ticks,[[],[45,45],[],[]],{start_player_index:1})
  assert.equal(isRecordSilentTick(ticks[0],'nanchang'),false)
  assert.equal(r.build(0,0).snapshot.seats[1].reserved_hand_tile,undefined)
  const declared=r.build(0,1)
  assert.equal(declared.actionLabel,'精吊')
  assert.equal(declared.snapshot.seats[1].reserved_hand_tile,mm(45))
  const drawn=r.build(0,2).snapshot.seats[1]
  assert.deepEqual(drawn.hand_tiles,[mm(45),mm(45)])
  assert.equal(drawn.drawn_tile,mm(45))
})
test('honor chow keeps exact physical tiles and can seek repeatedly',()=>{
  const ticks=[['c',41,'F'],['cm',41,1,42,44],['nanchang','meld',1,[1,41,0,42,0,44],'s414244']]
  const r=replay(ticks,[[41],[42,44,11,12],[],[]])
  for(const n of [3,0,3,2,3]) {
    const p=r.build(0,n).snapshot.seats[1]
    if(n===3){assert.deepEqual(p.hand_tiles,[mm(11),mm(12)]);assert.deepEqual(p.melds[0].physical_mask,[1,mm(41),0,mm(42),0,mm(44)])}
  }
})
test('settlement records include jing and kong scores after seat rotation',()=>{
  const r=replay([['hu_self',2,12,['NC|1|番|德国'],[-4,-4,12,-4],41],['nanchang','extras','gs',3,-1,-1,-1],['nanchang','state',{},[-1,-5,11,-5]],['end']],[[11],[22],[41],[33]],{seats:[2,3,0,1]})
  const full=r.build(0,4).snapshot
  assert.deepEqual(full.seats.map(p=>p.score),[-1,-5,11,-5])
  assert.deepEqual(r.build(0,0).snapshot.seats.map(p=>p.score),[0,0,0,0])
})
test('all remaining wall tiles are live, kong takes upper then lower',()=>{
  const r=replay([['gd',15],['gd',16]],[[11],[22],[33],[44]])
  assert.equal(r.build(0,0).snapshot.state.remaining_tile_count,6)
  const wall=r.wallViewAt(0,2)
  assert.equal(wall.at(-1).consumed,true);assert.equal(wall.at(-2).consumed,true)
})
test('fixed points and three-ledger breakdown retain units',()=>{
  assert.deepEqual(parseNanchangFan('NC|40|分|天和精吊'),{name:'天和精吊',value:'40分'})
  const rows=nanchangLedgerRows({seat_to_original:[2,3,0,1],ledger:{jing_changes:[3,-1,-1,-1],kong_changes:[-2,6,-2,-2],win_changes:[-4,-4,12,-4],changes:[-3,1,9,-7]}})
  assert.deepEqual(rows[0],{seat:0,original:2,jing:3,kong:-2,win:-4,total:-3})
})

test('a declared seven-pairs wait cannot change to a flat win', () => {
  const solver = new NanchangLocal([], {rule_version:'nanchang-standard', indicator:45,
    index:1, declared_jingdiao:true, declared_shape:'seven_pairs'})
  const hand = [11,12,13,14,15,16,22,23,24,31,32,47,41,41]
  assert.equal(solver.describe(hand,41).self_draw_points, 0)
})

test('generic jingdiao takes the higher eligible score on the same draw', () => {
  const solver = new NanchangLocal([], {rule_version:'nanchang-standard', indicator:45, index:1, declared_jingdiao:true})
  const hand = [11,11,12,12,13,13,24,24,25,25,26,26,45,41]
  assert.equal(solver.describe(hand,41).self_draw_points, 47)
})
