<template>
  <div :class="['custom-room', { 'custom-room--expanded': expanded }]">
    <div class="section-title">
      <h2>{{ tr('自定义房间') }}</h2>
      <el-space wrap>
        <el-button data-room-create :disabled="!canEnterRoom" @click="openCreate">{{ tr('创建房间') }}</el-button>
        <el-button data-room-join-id :disabled="!canEnterRoom" @click="numberOpen = true">{{ tr('按房号加入') }}</el-button>
        <el-button :icon="Refresh" :disabled="!online" :loading="listBusy" @click="refreshRoomList">{{ tr('刷新列表') }}</el-button>
      </el-space>
    </div>

    <el-card v-if="currentRoom" class="room-panel" shadow="never">
      <div class="room-panel__head">
        <div>
          <strong data-no-translate>{{ currentRoom.room_name || tr(`房间 ${currentRoom.room_id}`) }}</strong>
          <el-tag size="small" type="info">#{{ currentRoom.room_id }}</el-tag>
          <el-tag size="small">{{ tr(ruleLabel(currentRoom)) }}</el-tag>
          <el-tag v-if="hasClaimProtection && !isHost" size="small" type="info">
            {{ tr('鸣牌保护：{state}', { state: tr(claimProtection ? '开' : '关') }) }}
          </el-tag>
          <el-tag v-if="currentRoom.is_duplicate || currentRoom.duplicate_wall_type" size="small" type="warning">{{ tr(duplicateRoomLabel(currentRoom)) }} · {{ tr('{count} 局', { count: currentRoom.duplicate_round_count || 1 }) }}</el-tag>
        </div>
        <el-button type="danger" plain @click="leaveRoom">{{ tr('离开房间') }}</el-button>
      </div>

      <div class="seat-grid">
        <div v-for="(seat, idx) in seats" :key="`${seat.userId}-${idx}`" class="seat-card">
          <div class="seat-card__head">
            <span class="seat-idx">{{ tr(seat.isHost ? '座位 {seat} · 房主' : '座位 {seat}', { seat: idx + 1 }) }}</span>
            <el-button
              v-if="isHost && !currentRoom.is_game_running && seat.userId !== null && Number(seat.userId) !== Number(myUserId)"
              class="seat-kick"
              size="small"
              text
              type="danger"
              @click="kickPlayer(seat.userId, idx)"
            >{{ tr('移出') }}</el-button>
          </div>
          <strong data-no-translate>{{ seat.username || tr('空位') }}</strong>
          <small v-if="seat.userId !== null">
            {{ tr(seat.isBot ? '机器人' : (seat.ready || seat.isHost ? '已准备' : '未准备')) }}
          </small>
          <label v-if="currentRoom.sub_rule === 'sichuan/doubles' && seat.userId !== null" class="seat-team">
            {{ tr('队伍') }}
            <select :data-room-team="idx" :value="currentRoom.team_by_seat?.[idx] ?? -1"
              :disabled="currentRoom.is_game_running || (!isHost && Number(seat.userId) !== Number(myUserId))"
              @change="setTeam(idx, $event)">
              <option :value="-1">{{ tr('未分队') }}</option>
              <option v-for="team in [0, 1]" :key="team" :value="team"
                :disabled="currentRoom.team_by_seat?.[idx] !== team && currentRoom.team_by_seat?.filter(value => value === team).length >= 2">
                {{ tr(team === 0 ? 'A 队' : 'B 队') }}
              </option>
            </select>
          </label>
          <div v-if="seat.userId === null && isHost && !currentRoom.is_game_running" class="seat-bot-actions">
            <el-button data-room-bot="discard" :disabled="!canAddBot" @click="addBot(false, idx)">{{ tr('添加摸切机器人') }}</el-button>
            <el-button data-room-bot="smart" :disabled="!canAddBot" @click="addBot(true, idx)">{{ tr('添加牌效机器人') }}</el-button>
            <el-button v-if="isSupportedRoom(currentRoom)" data-room-bot="heuristic" :disabled="!canAddBot" @click="addHeuristicBot(idx)">{{ tr('添加高性能机器人') }}</el-button>
          </div>
        </div>
      </div>

      <el-space wrap class="room-actions">
        <label v-if="isHost && hasClaimProtection" class="room-bot-speed">
          {{ tr('鸣牌保护') }}
          <el-switch :model-value="claimProtection" :aria-label="tr('鸣牌保护')" :disabled="currentRoom.is_game_running" @change="setClaimProtection" />
        </label>
        <div v-if="seats.some(seat => seat.isBot)" class="room-bot-speed">
          <span>{{ tr('机器人速度') }}</span>
          <el-select
            :model-value="currentRoom.bot_speed === 'standard' ? 'fast' : (currentRoom.bot_speed || 'fast')"
            :disabled="!isHost || currentRoom.is_game_running"
            :aria-label="tr('机器人速度')"
            @change="setBotSpeed"
          >
            <el-option value="instant" :label="tr('极快（0 秒）')" />
            <el-option value="fast" :label="tr('快速（0.5 秒）')" />
            <el-option value="medium" :label="tr('中等（1 秒）')" />
            <el-option value="slow" :label="tr('慢速（1.5 秒）')" />
          </el-select>
        </div>
        <template v-if="isHost">
          <el-button type="primary" data-room-start :disabled="!canStart" @click="startGame">{{ tr('开始对局') }}</el-button>
        </template>
        <el-button v-else type="primary" data-room-ready :disabled="currentRoom.is_game_running" @click="toggleReady">
          {{ tr(selfReady ? '取消准备' : '准备') }}
        </el-button>
      </el-space>
    </el-card>

    <el-card v-else class="room-list-card" shadow="never">
      <el-table v-loading="listBusy" :data="visibleRooms" size="small" :empty-text="tr('暂无公开自定义房间')">
        <el-table-column prop="room_id" :label="tr('房号')" :width="['fr', 'de', 'ru', 'es'].includes(locale) ? 130 : 72" />
        <el-table-column prop="room_name" :label="tr('房间名')" min-width="120" show-overflow-tooltip>
          <template #default="{ row }"><span data-no-translate>{{ row.room_name }}</span></template>
        </el-table-column>
        <el-table-column :label="tr('人数')" :width="['fr', 'de', 'ru', 'es'].includes(locale) ? 132 : 72">
          <template #default="{ row }">{{ (row.player_list || []).length }}/{{ roomCapacity(row) }}</template>
        </el-table-column>
        <el-table-column :label="tr('规则')" min-width="100">
          <template #default="{ row }">
            <el-tag :type="isSupportedRoom(row) ? 'success' : 'info'" size="small">
              {{ tr(ruleLabel(row)) }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column v-if="expanded" :label="tr('配置')" min-width="180">
          <template #default="{ row }">
            <span class="room-config-summary">{{ roomConfigSummary(row) }}</span>
          </template>
        </el-table-column>
        <el-table-column :label="tr('牌山')" min-width="125"><template #default="{ row }">{{ tr(duplicateRoomLabel(row)) }}<span v-if="row.is_duplicate"> · {{ tr('{count} 局', { count: row.duplicate_round_count || 1 }) }}</span></template></el-table-column>
        <el-table-column :label="tr('密码')" :width="['fr', 'de', 'ru', 'es'].includes(locale) ? 120 : 64">
          <template #default="{ row }">{{ tr(row.has_password ? '有' : '无') }}</template>
        </el-table-column>
        <el-table-column label="" width="88" align="right">
          <template #default="{ row }">
            <el-button
              size="small"
              type="primary"
              :data-room-join="row.room_id"
              :disabled="!canJoinRoom(row)"
              @click="joinRoom(row)"
            >{{ tr(isSupportedRoom(row) ? '加入' : '仅展示') }}</el-button>
          </template>
        </el-table-column>
      </el-table>
    </el-card>

    <el-dialog v-model="numberOpen" :title="tr('按房号加入')" width="min(92vw, 420px)" @closed="clearNumber">
      <el-form label-position="top" @submit.prevent="findRoom">
        <el-form-item :label="tr('房号')"><el-input v-model.trim="numberId" data-room-id inputmode="numeric" autocomplete="off" /></el-form-item>
        <el-form-item :label="tr('房间密码')"><el-input v-model="numberPassword" data-join-password type="password" show-password autocomplete="off" /></el-form-item>
        <el-button type="primary" data-room-number-submit :disabled="!numberId || !canEnterRoom" :loading="numberBusy" @click="findRoom">{{ tr('加入房间') }}</el-button>
      </el-form>
    </el-dialog>
    <el-dialog v-model="createOpen" :title="tr('创建房间')" :width="expanded ? 'min(96vw, 1040px)' : 'min(96vw, 720px)'" destroy-on-close>
      <el-form label-position="top" @submit.prevent="submitCreate">
        <el-form-item :label="tr('规则')">
          <div class="room-mode-picker" role="group" :aria-label="tr('规则')">
            <button v-for="mode in customRoomModes" :key="mode.key" type="button" :data-room-mode="mode.key"
              :aria-pressed="modeKey === mode.key" @click="selectMode(mode.key)">{{ tr(mode.title) }}</button>
          </div>
        </el-form-item>
        <el-form-item :label="tr('房间名')" required>
          <el-input v-model="createForm.room_name" data-room-name maxlength="24" />
        </el-form-item>
        <GuobiaoEmptyRoomConfig v-if="modeKey === 'guobiao'" v-model="createForm" :sub-rule-options="SUPPORTED_SUB_RULES" />
        <RankedRoomFields v-else :form="createForm" :mode="modeKey" />
        <el-button type="primary" class="full-btn" data-room-submit :disabled="!canEnterRoom" :loading="createBusy" @click="submitCreate">{{ tr('创建并进入') }}</el-button>
      </el-form>
    </el-dialog>
  </div>
</template>

<script setup>
import { computed, onBeforeUnmount, ref, watch } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import { Refresh } from '@element-plus/icons-vue'
import GuobiaoEmptyRoomConfig from '@/components/GuobiaoEmptyRoomConfig.vue'
import RankedRoomFields from './RankedRoomFields.vue'
import { customRoomModes, customRoomMode, customRoomDefaults, customRoomRequest } from '@/game2d/salasasa/customRooms.js'
import { roomCapacity, canStartCustomRoom, roomRosterRequest } from '@/game2d/salasasa/customRoomRoster.js'
import { salasasaClient } from '@/game2d/salasasa/client'
import { duplicateRoomLabel } from '@/utils/duplicateWalls'
import { locale, tr } from '@/i18n'

const props = defineProps({
  initialModeKey: { type: String, default: 'guobiao' },
  online: { type: Boolean, default: false },
  myUserId: { type: [Number, String], default: null },
  joinedQueue: { type: [String, Object], default: null },
  expanded: { type: Boolean, default: false },
})

const emit = defineEmits(['occupy-changed'])

const SUB_RULE_LABELS = {
  'zhongyong/standard': '标准中庸',
  'zhongyong/nanque': '南雀',
  'guobiao/standard': '国标标准',
  'guobiao/xiaolin': '小林',
  'guobiao/kshen': 'K神',
  'guobiao/lanshi': '蓝十',
  'guobiao/transparent': '透明国标',
  'guobiao/transparent_realtime': '国标透明（实时手牌）',
  'guobiao/huahun': '国标（花混癞子）',
  'guobiao/sixteen': '国标麻将（十六张）',
  'guobiao/four_jokers': '国标麻将(四癞子)',
}

const RULE_LABELS = {
  guobiao: '国标',
  riichi: '立直',
  qingque: '青雀',
  changsha: '长沙',
  sichuan: '四川',
  zhongyong: '中庸麻将',
  classical: '古典麻将',
}

const SUPPORTED_SUB_RULES = [
  { value: 'guobiao/standard', label: '国标标准' },
  { value: 'guobiao/huahun', label: '国标（花混癞子）' },
  { value: 'guobiao/four_jokers', label: '国标麻将(四癞子)' },
  { value: 'guobiao/sixteen', label: '国标麻将（十六张）' },
]

const roomList = ref([])
const listBusy = ref(false)
const currentRoom = ref(null)
const createOpen = ref(false)
const createBusy = ref(false)
const modeKey = ref('guobiao')
const createForm = ref(customRoomDefaults(modeKey.value))
const canEnterRoom = computed(() => props.online && !props.joinedQueue && !currentRoom.value)
const numberOpen = ref(false)
const numberId = ref('')
const numberPassword = ref('')
const numberStep = ref('')
const numberBusy = computed(() => Boolean(numberStep.value))
let suggestedRoomName = ''
const defaultRoomName = () => tr('{name}的房间', { name: props.myUserId || tr('玩家') })

watch(locale, () => {
  if (createOpen.value && createForm.value.room_name === suggestedRoomName) {
    suggestedRoomName = defaultRoomName()
    createForm.value.room_name = suggestedRoomName
  }
})

const visibleRooms = computed(() =>
  (roomList.value || []).filter((room) => !room.is_game_running),
)
let refreshTimer = null

const seats = computed(() => {
  const room = currentRoom.value
  if (!room) return []
  const list = room.seat_list || room.player_list || []
  const settings = room.player_settings || {}
  const readyList = room.ready_list || []
  const max = roomCapacity(room)
  return Array.from({ length: max }, (_, idx) => {
    const userId = list[idx]
    if (userId == null || userId < 0) return { userId: null, username: '', ready: false, isBot: false, isHost: false }
    const meta = settings[userId] || settings[String(userId)] || {}
    return {
      userId,
      username: meta.username || tr(`玩家 ${userId}`),
      ready: readyList.includes(userId) || userId <= 10,
      isBot: userId <= 10,
      isHost: Number(userId) === Number(room.host_user_id ?? room.player_list?.[0]),
    }
  })
})

const isHost = computed(() => {
  const room = currentRoom.value
  if (!room || props.myUserId == null) return false
  return Number(room.host_user_id ?? room.player_list?.[0]) === Number(props.myUserId)
})

const selfReady = computed(() => {
  const room = currentRoom.value
  if (!room || props.myUserId == null) return false
  return (room.ready_list || []).includes(Number(props.myUserId))
})

const canAddBot = computed(() => {
  const room = currentRoom.value
  if (!room) return false
  return (room.player_list || []).length < roomCapacity(room)
})

const canStart = computed(() => canStartCustomRoom(currentRoom.value, props.myUserId))
const hasClaimProtection = computed(() => ['guobiao', 'qingque', 'sichuan', 'riichi'].includes(currentRoom.value?.room_rule))
const claimProtection = computed(() => currentRoom.value?.claim_protection ?? (currentRoom.value?.room_rule !== 'riichi'))

function setClaimProtection(enabled) {
  if (!isHost.value || currentRoom.value.is_game_running || !hasClaimProtection.value) return
  if (!salasasaClient.send({ type: 'room/set_claim_protection', room_id: String(currentRoom.value.room_id), claim_protection: enabled })) {
    ElMessage.error(tr('游戏连接尚未就绪'))
  }
}

function setTeam(index, event) {
  const room = currentRoom.value
  const team = Number(event.target.value)
  event.target.value = String(room.team_by_seat?.[index] ?? -1)
  if (!salasasaClient.send(roomRosterRequest('room/set_team', room, { seat_index: index, team_id: team }))) {
    ElMessage.error(tr('游戏连接尚未就绪'))
  }
}

function subRuleLabel(rule) {
  return SUB_RULE_LABELS[rule] || rule || '国标'
}

function isSupportedRoom(room) {
  return Boolean(room && customRoomMode(room))
}

function ruleLabel(room) {
  const mode = room && customRoomMode(room)
  if (mode && mode.key !== 'guobiao') return mode.title
  if (room?.sub_rule) return subRuleLabel(room.sub_rule)
  return RULE_LABELS[room?.room_rule] || room?.room_rule || '未知规则'
}

function roomConfigSummary(room) {
  const round = Number(room?.game_round || room?.gameround)
  const roundLabel = room?.unlimited_rounds ? tr('无固定时限')
    : room?.room_rule === 'hongque' ? tr('{count} 局', { count: round })
    : room?.room_rule === 'changsha'
    ? tr('{count} 局', {
        count: room?.sub_rule === 'changsha/exchange_six' && Number.isInteger(room?.exchange_round_count) && room.exchange_round_count > 0
          ? room.exchange_round_count
          : round * 4,
      })
    : room?.is_duplicate || room?.duplicate_wall_type
    ? tr('复式 {count} 局', { count: room.duplicate_round_count || 1 })
    : room?.room_rule === 'sichuan' ? tr('{count} 副', { count: round * 4 })
    : round === 1 ? '东风' : round === 2 ? '半庄' : round === 3 ? '三圈' : round === 4 ? '全庄' : '标准局数'
  const parts = [roundLabel]
  if (room?.round_timer != null) parts.push(tr('局时 {seconds} 秒', { seconds: room.round_timer }))
  if (room?.step_timer != null) parts.push(tr('步时 {seconds} 秒', { seconds: room.step_timer }))
  if (room?.hepai_limit != null) parts.push(`${room.hepai_limit} 番起和`)
  if (room?.tactical_call) parts.push('战术鸣牌')
  return parts.map((part) => tr(part)).join(' · ')
}

function canJoinRoom(room) {
  if (!canEnterRoom.value || room.is_game_running || !isSupportedRoom(room)) return false
  return (room.player_list || []).length < roomCapacity(room)
}

function setCurrentRoom(room) {
  currentRoom.value = room
  emit('occupy-changed', Boolean(room))
}

function handleResponse(response) {
  if (response.type === 'room/get_room_list') {
    listBusy.value = false
    roomList.value = Array.isArray(response.room_list) ? response.room_list : []
    if (numberOpen.value && numberStep.value === 'lookup') joinNumberFromList()
  }
  if (response.type === 'room/create_room_done' && response.success && response.room_info) {
    createBusy.value = false
    createOpen.value = false
    setCurrentRoom(response.room_info)
    ElMessage.success(tr(response.message || '房间创建成功'))
  }
  if (response.type === 'room/join_room_done' && response.success) {
    numberOpen.value = false
    ElMessage.success(tr(response.message || '已加入房间'))
    // 完整房间信息由随后的 room/refresh_room_info 推送
  }
  if (response.success === false) {
    numberStep.value = ''
    createBusy.value = false
    listBusy.value = false
  }
  if (response.type === 'room/refresh_room_info' && response.room_info) {
    const info = response.room_info
    const mine = Number(props.myUserId)
    if (mine && (info.player_list || []).some((id) => Number(id) === mine)) {
      numberOpen.value = false
      setCurrentRoom(info)
    } else if (currentRoom.value && String(currentRoom.value.room_id) === String(info.room_id)) {
      setCurrentRoom(null)
    }
  }
  if (response.type === 'room/sync_not_in_room') {
    setCurrentRoom(null)
  }
  if (response.type === 'room/leave_room_done') {
    if (response.success) {
      if (response.room_id && currentRoom.value && String(response.room_id) !== String(currentRoom.value.room_id)) return
      if (response.room_instance_id && currentRoom.value?.instance_id && response.room_instance_id !== currentRoom.value.instance_id) return
      setCurrentRoom(null)
      refreshRoomList()
    }
  }
  if (response.type === 'tips' && response.message && response.success === false) {
    createBusy.value = false
  }
}

function refreshRoomList(showLoading = true) {
  if (!props.online) return
  if (showLoading) listBusy.value = true
  if (!salasasaClient.send({ type: 'room/get_room_list', show_tip: false })) {
    listBusy.value = false
    ElMessage.error(tr('游戏连接尚未就绪'))
  }
}

function selectMode(key) {
  const roomName = createForm.value.room_name
  const password = createForm.value.password
  modeKey.value = key
  createForm.value = { ...customRoomDefaults(key), room_name: roomName, password }
}

function openCreate() {
  if (!canEnterRoom.value) return
  suggestedRoomName = defaultRoomName()
  modeKey.value = customRoomModes.find(mode => mode.key === props.initialModeKey)?.key ?? 'guobiao'
  createForm.value = { ...customRoomDefaults(modeKey.value), room_name: suggestedRoomName }
  createOpen.value = true
}

function submitCreate() {
  if (!canEnterRoom.value || createBusy.value) return
  if (!String(createForm.value.room_name || '').trim()) {
    ElMessage.warning(tr('请填写房间名'))
    return
  }
  try {
    const request = customRoomRequest(modeKey.value, createForm.value)
    createBusy.value = salasasaClient.send(request)
    if (!createBusy.value) ElMessage.error(tr('游戏连接尚未就绪'))
  } catch (error) {
    ElMessage.warning(tr(error.message))
  }
}

function clearNumber() {
  numberId.value = ''
  numberPassword.value = ''
  numberStep.value = ''
}

function findRoom() {
  if (!canEnterRoom.value || !numberId.value || numberBusy.value) return
  numberStep.value = salasasaClient.send({ type: 'room/get_room_list', show_tip: false }) ? 'lookup' : ''
  if (!numberBusy.value) ElMessage.error(tr('游戏连接尚未就绪'))
}

function joinNumberFromList() {
  numberStep.value = ''
  const room = roomList.value.find(item => String(item.room_id) === numberId.value)
  if (!room) { ElMessage.warning(tr('房间不存在')); return }
  if (!isSupportedRoom(room)) { ElMessage.warning(tr('此规则暂不支持 2D 对局')); return }
  if (!canJoinRoom(room)) { ElMessage.warning(tr('当前无法加入此房间')); return }
  numberStep.value = salasasaClient.send({ type: 'room/join_room', room_id: String(room.room_id), password: numberPassword.value }) ? 'joining' : ''
  if (!numberStep.value) ElMessage.error(tr('游戏连接尚未就绪'))
}

async function joinRoom(row) {
  if (!props.online) return
  if (!isSupportedRoom(row)) {
    ElMessage.info(tr('此规则暂不支持 2D 对局'))
    return
  }
  if (props.joinedQueue) {
    ElMessage.warning(tr('请先取消匹配再加入房间'))
    return
  }
  let password = ''
  if (row.has_password) {
    try {
      const { value } = await ElMessageBox.prompt(tr('请输入房间密码'), tr('加入房间 #{id}', { id: row.room_id }), {
        inputType: 'password',
        confirmButtonText: tr('加入'),
        cancelButtonText: tr('取消'),
      })
      password = value || ''
    } catch {
      return
    }
  }
  if (!salasasaClient.send({ type: 'room/join_room', room_id: String(row.room_id), password })) {
    ElMessage.error(tr('游戏连接尚未就绪'))
  }
}

function leaveRoom() {
  const room = currentRoom.value
  if (!room) return
  if (!salasasaClient.send({ type: 'room/leave_room', room_id: String(room.room_id) })) {
    ElMessage.error(tr('游戏连接尚未就绪'))
  }
}

function setBotSpeed(speed) {
  const room = currentRoom.value
  if (!room || !isHost.value || room.is_game_running) return
  if (!salasasaClient.send({ type: 'room/set_bot_speed', room_id: String(room.room_id), bot_speed: speed })) {
    ElMessage.error(tr('连接已断开，请重连后再试'))
  }
}

function addBot(smart, seatIndex) {
  const room = currentRoom.value
  if (!room) return
  const type = smart ? 'room/add_smart_bot' : 'room/add_bot'
  if (!salasasaClient.send({ type, room_id: String(room.room_id), seat_index: seatIndex })) {
    ElMessage.error(tr('游戏连接尚未就绪'))
  }
}

function addHeuristicBot(seatIndex) {
  const room = currentRoom.value
  if (!room) return
  if (!isSupportedRoom(room)) {
    ElMessage.info(tr('此规则不支持高性能机器人'))
    return
  }
  if (!salasasaClient.send({
    type: 'room/add_guobiao_heuristic_bot',
    room_id: String(room.room_id),
    seat_index: seatIndex,
  })) {
    ElMessage.error(tr('游戏连接尚未就绪'))
  }
}

function toggleReady() {
  const room = currentRoom.value
  if (!room) return
  if (!salasasaClient.send(roomRosterRequest('room/set_ready', room, { ready: !selfReady.value }))) {
    ElMessage.error(tr('游戏连接尚未就绪'))
  }
}

function startGame() {
  const room = currentRoom.value
  if (!room) return
  if (!salasasaClient.send(roomRosterRequest('room/start_game', room))) {
    ElMessage.error(tr('游戏连接尚未就绪'))
  }
}

function kickPlayer(targetUserId, seatIndex) {
  const room = currentRoom.value
  if (!room) return
  if (!salasasaClient.send({
    type: 'room/kick_player',
    room_id: String(room.room_id),
    target_user_id: Number(targetUserId),
    seat_index: seatIndex,
  })) {
    ElMessage.error(tr('游戏连接尚未就绪'))
  }
}

function syncMyRoom() {
  salasasaClient.send({ type: 'room/sync_my_room' })
}

watch([() => props.online, () => props.myUserId], ([online]) => {
  if (refreshTimer) window.clearInterval(refreshTimer)
  refreshTimer = null
  if (online) {
    refreshRoomList()
    syncMyRoom()
    refreshTimer = window.setInterval(() => refreshRoomList(false), 5_000)
  } else {
    setCurrentRoom(null)
    clearNumber()
    numberOpen.value = false
    createBusy.value = false
    roomList.value = []
  }
}, { immediate: true })

onBeforeUnmount(() => {
  if (refreshTimer) window.clearInterval(refreshTimer)
})

defineExpose({ handleResponse, refreshRoomList, hasRoom: () => Boolean(currentRoom.value) })
</script>

<style scoped>
.custom-room { width: 100%; }
.section-title { min-height: 52px; display: flex; align-items: flex-start; justify-content: space-between; gap: 18px; margin-bottom: 14px; }
.section-title h2 { margin: 0; color: #262626; font-size: 21px; font-weight: 400; }
.room-panel, .room-list-card { background: #fff; border-color: #e8e8e8; }
.room-config-summary { color: #66758a; font-size: 12px; white-space: nowrap; }
.custom-room--expanded :deep(.el-dialog__body) { padding-top: 12px; }
.custom-room--expanded :deep(.gb-room-config) { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 0 18px; }
.custom-room--expanded :deep(.gb-room-config .el-form-item) { min-width: 0; }
.room-panel__head { display: flex; align-items: center; justify-content: space-between; gap: 12px; margin-bottom: 16px; }
.room-mode-picker { display: flex; flex-wrap: wrap; gap: 6px; }
.room-mode-picker button, .seat-team select { padding: 4px 8px; border: 1px solid #cdd4da; border-radius: 5px; background: white; font: inherit; font-weight: 400; color: inherit; cursor: pointer; }
.room-mode-picker button[aria-pressed="true"] { border-color: #1677ff; color: #0956b5; background: #eef6ff; }
.seat-team { display: flex; align-items: center; gap: 6px; font-size: 13px; }
.room-panel__head > div { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; }
.seat-grid { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 10px; margin-bottom: 16px; }
.seat-card { min-height: 92px; padding: 12px; display: flex; flex-direction: column; gap: 4px; border: 1px solid #e8e8e8; border-radius: 8px; background: #fafafa; }
.seat-card__head { min-height: 24px; display: flex; align-items: center; justify-content: space-between; gap: 6px; }
.seat-idx { font-size: 12px; color: #8c8c8c; }
.seat-kick { flex: none; margin: -5px -6px -5px 0; }
.seat-card strong { font-size: 15px; font-weight: 400; }
.room-panel__head strong { font-weight: 400; }
.seat-card small { color: #595959; }
.room-actions { width: 100%; }
.room-bot-speed { display: flex; align-items: center; gap: 12px; }
.room-bot-speed .el-select { width: 180px; }
.custom-room :deep(.el-dialog .el-select) { width: 100% !important; max-width: 100%; }
.custom-room:is(:lang(fr), :lang(de), :lang(ru), :lang(es)) :deep(.duplicate-room-help a) { margin-inline-start: 0.25em; }
.seat-bot-actions { display: flex; flex-direction: column; gap: 8px; margin-top: 24px; }
.seat-bot-actions .el-button + .el-button { margin-left: 0; }
.seat-bot-actions .el-button { height: auto; min-height: 32px; padding: 8px 10px; white-space: normal; }
.seat-bot-actions :deep(.el-button > span) { white-space: normal; line-height: 1.4; }
.full-btn { width: 100%; margin-top: 8px; }
@media (max-width: 860px) {
  .seat-grid { grid-template-columns: repeat(2, minmax(0, 1fr)); }
  .section-title { flex-direction: column; }
  .custom-room--expanded :deep(.gb-room-config) { grid-template-columns: repeat(2, minmax(0, 1fr)); }
}
@media (max-width: 560px) { .custom-room--expanded :deep(.gb-room-config) { grid-template-columns: 1fr; } }
</style>
