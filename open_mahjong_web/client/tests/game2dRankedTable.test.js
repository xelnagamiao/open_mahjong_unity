import test from 'node:test'
import assert from 'node:assert/strict'
import { rankedPools } from '../src/game2d/salasasa/rankedQueues.js'
import { RankedTable } from '../src/game2d/salasasa/rankedTable.js'

function start(rule, hand, count = 4) {
  const board = new RankedTable(27)
  board.apply({type: 'gamestate/' + rule + '/game_start', game_info: {
    gamestate_id: 'match', room_type: 'match', current_round: 1, action_tick: 1, current_player_index: 0,
    players_info: Array.from({length: count}, (_,i) => ({ user_id: 27+i, player_index: i, score: 0,
      hand_tiles_count: hand.length, hand_tiles: i === 0 ? hand : undefined })),
  }})
  return board
}
test('ranked lobby lists only published queues, including two distinct Sichuan half-game pools', () => {
  const ids = ['sichuan_doubles_elo_banzhuang','sichuan_xueliu_exchange_elo_banzhuang','qingque_elo_unlimited',
    'hongque_elo_banzhuang','hongque_elo_quanzhuang','riichi_sanma_advanced_banzhuang','advanced_dongfeng']
  const pools = rankedPools(Object.fromEntries(ids.map(id => [id,{waiting: 2,playing: 4}])))
  assert.deepEqual(pools.flatMap(p => p.queues.map(q => q.queueKey)).sort(), [...ids].sort())
  assert.deepEqual(pools.find(p => p.key === 'hongque').queues.map(q => q.title), ['8 局战','16 局战'])
  assert.equal(pools.find(p => p.key === 'riichi_sanma').queues[0].rounds, '三人')
})
test('Sichuan exchange and missing-suit decisions bind to the current server window', () => {
  const board = start('sichuan',[11,11,12,24,36])
  const ask = {player_index:0, action_tick:3, action_list:['xueliu_exchange_three']}
  board.apply({type:'gamestate/sichuan/broadcast_hand_action', ask_hand_action_info:ask})
  assert.deepEqual(board.command('xueliu_exchange_three',{selectedTiles:[11,11,12]}), {
    type:'gamestate/GB/send_action',gamestate_id:'match',action_tick:3,action:'xueliu_exchange_three',selectedTiles:[11,11,12],
  })
  board.apply({type:'gamestate/sichuan/ask_dingque',ask_hand_action_info:{...ask,action_list:['dingque']}})
  assert.deepEqual(board.choices().map(c=>c.targetTile),[1,2,3])
  board.apply({type:'gamestate/sichuan/dingque_done',show_result_info:{player_to_dingque:{0:1}}})
  board.apply({type:'gamestate/sichuan/broadcast_hand_action',ask_hand_action_info:{...ask,action_list:['cut']}})
  assert.deepEqual(board.hand.map((_,i)=>board.canDiscard(i)),[true,true,true,false,false])
})
test('sanma preserves physical red tiles and three seats through a riichi choice and a meld', () => {
  const board = start('riichi',[105,15,13,14,44],3)
  assert.equal(board.seats.length,3)
  board.apply({type:'gamestate/riichi/broadcast_hand_action',ask_hand_action_info:{
    action_tick:6, player_index:0, action_list:['cut','riichi_cut'],riichi_candidate_cuts:{105:[21]},
  }})
  assert.equal(board.canDiscard(0,true),true)
  assert.equal(board.canDiscard(1,true),false)
  assert.equal(board.command('riichi_cut',{TileId:105}).type,'gamestate/riichi/riichi_cut')
  board.apply({type:'gamestate/riichi/do_action',do_action_info:{action_list:['cut'],action_tick:7,cut_tile:12,action_player:2}})
  const meld = {action_list:['chi_right'],action_player:0,action_tick:8,combination_target:'s13',
    cut_from_player:2,combination_mask:[1,12,0,13,0,14]}
  board.apply({type:'gamestate/riichi/do_action',do_action_info:{...meld,is_claim:true}})
  assert.equal(board.seats[2].river.length,1)
  board.apply({type:'gamestate/riichi/do_action',do_action_info:meld})
  assert.deepEqual(board.hand,[105,15,44])
  assert.deepEqual(board.seats[2].river,[])
})
test('Hongque reconnect restores the private hand, deduplicates event batches, and submits candidate IDs', () => {
  const board = new RankedTable(27)
  const state = {round:1,room_type:'match',you:0,action_tick:1,hand:['AX1','GY2'],legal_actions:['discard'],events:[],
    players:[{index:0,user_id:27,hand_count:2,discards:[],melds:[],score:0}]}
  board.apply({type:'gamestate/hongque/reconnect',gamestate_id:'rainbow',hongque_state:state})
  const update = {type:'gamestate/hongque/update',gamestate_id:'rainbow',hongque_state:{
    action_tick:2,events:[{type:'discard',id:7,player:0,tile:'GY2'}],legal_actions:['claim'],
    candidates:[{id:'shape-1',kind:'sequence',tiles:['AX1','AX2','AX3']}]}}
  board.apply(update)
  board.apply(update)
  assert.deepEqual(board.hand,['AX1'])
  assert.deepEqual(board.me.river,['GY2'])
  const [choice] = board.choices()
  assert.deepEqual(board.command(choice.action,{candidate_id:choice.candidate_id}),{
    type:'gamestate/hongque/action',action:'claim',action_tick:2,gamestate_id:'rainbow',candidate_id:'shape-1',
  })
  board.apply({type:'gamestate/hongque/game_end',gamestate_id:'other',game_end_info:{player_final_data:{}}})
  assert.equal(board.final,null)
})

test('ranked decisions use the server clock after reconnect and respect tactical rechecks', () => {
  const board = start('riichi',[11])
  const type = 'gamestate/riichi/broadcast_hand_action'
  const ask = {action_tick:2,action_list:['cut'],remaining_time_ms:8500,step_remaining_ms:1400}
  board.apply({type,ask_hand_action_info:ask,received_monotonic_ms:100})
  assert.equal(board.deadline,10000)
  board.apply({type,ask_hand_action_info:{...ask,is_tactical_recheck:true},received_monotonic_ms:100})
  assert.equal(board.deadline,8600)
})

test('riichi kuikae forbids a red five alongside its ordinary five', () => {
  const board = start('riichi', [105,15,16])
  board.apply({type:'gamestate/riichi/broadcast_hand_action', ask_hand_action_info:{
    player_index:0, action_tick:2, action_list:['cut'], forbidden_cut_tiles:[15],
  }})
  assert.deepEqual(board.hand.map((_,i) => board.canDiscard(i)), [false,false,true])
})

test('Sichuan only offers a concealed kong outside the missing suit', () => {
  const board = start('sichuan', [11,11,11,11,23,23,23,23,32])
  board.apply({type:'gamestate/sichuan/dingque_done', show_result_info:{player_to_dingque:{0:1}}})
  board.apply({type:'gamestate/sichuan/broadcast_hand_action', ask_hand_action_info:{
    player_index:0, action_tick:2, action_list:['angang','cut'],
  }})
  assert.deepEqual(board.choices().map(choice => choice.targetTile), [23])
})

test('Sichuan doubles uses the individual and team settlement for the completed board and its reconnect', () => {
  const board = start('sichuan', [11])
  const changes = {0:8,1:-12,2:10,3:-6}
  const details = {reason:'team_finished',changes,team_changes:[18,-18],team_totals:[34,-34]}
  const result = {hu_class:'liuju',liuju_step:'board_summary',score_changes:{0:0,1:0,2:0,3:0},sichuan_settlement:details}
  const packet = {type:'gamestate/sichuan/show_result',show_result_info:result}
  board.apply(packet)
  assert.deepEqual(board.scoreChanges, changes)
  const teams = [{team:0,score:34,change:18},{team:1,score:-34,change:-18}]
  assert.deepEqual(board.teamResults, teams)
  board.apply({type:'gamestate/sichuan/game_start',game_info:{
    gamestate_id:'match',room_type:'match',players_info:[],
  },settlement_restore:[packet]})
  assert.deepEqual(board.scoreChanges, changes)
  assert.deepEqual(board.teamResults, teams)
})

test('Hongque applies an accepted meld and a kong only once, including after reconnect', () => {
  const board = new RankedTable(27)
  const packet = {type:'gamestate/hongque/reconnect',gamestate_id:'hq'}
  const state = {room_type:'match',you:0,hand:['AX2','AX3','AX4'],events:[],players:[
    {index:0,user_id:27,hand_count:3,discards:[],melds:[],score:0},
    {index:1,user_id:28,hand_count:5,discards:['AX1'],melds:[],score:0},
  ]}
  board.apply({...packet,hongque_state:state})
  const action = {from_player:1,player:0,tiles:['AX1','AX2','AX3'],hand_tiles:['AX2','AX3']}
  const update = events => board.apply({type:'gamestate/hongque/update',gamestate_id:'hq',hongque_state:{events}})
  update([{...action,id:1,type:'claim_apply'}])
  assert.deepEqual(board.hand,state.hand)
  const claim = {...action,id:2,type:'sequence'}
  const kong = {id:3,type:'kong',player:0,meld_index:0,hand_tiles:['AX4'],tiles:[...action.tiles,'AX4']}
  update([claim,kong])
  update([kong])
  assert.deepEqual(board.hand,[])
  assert.deepEqual(board.seats[1].river,[])
  assert.deepEqual(board.me.melds[0].slots.map(s => s.tile),kong.tiles)
  const players = [{...state.players[0],hand_count:0,melds:[{tiles:kong.tiles}]},{...state.players[1],discards:[]}]
  board.apply({...packet,hongque_state:{...state,players,hand:[],events:[kong]}})
  update([kong])
  assert.equal(board.me.melds.length,1)
  assert.equal(board.me.count,0)
})
