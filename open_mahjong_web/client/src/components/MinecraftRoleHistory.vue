<template>
  <span v-if="!roles.length" class="muted">未绑定正版角色</span>
  <el-popover v-else trigger="click" placement="bottom-start" :width="width" :teleported="true">
    <template #reference>
      <button type="button" class="roles" :aria-label="'查看 UID ' + row.user_id + ' 的正版角色记录'">
        {{ row.game_name || '历史角色' }} · {{ roles.length }} 条 ▾
      </button>
    </template>
    <div class="history" role="list" aria-label="正版角色记录">
      <div v-for="r in roles" :key="r.java_uuid + '/' + r.game_name" class="record" role="listitem" :class="{hit: matched(r)}">
        <div class="line">
          <strong>{{ r.game_name || '未知角色名' }}</strong>
          <span :class="{current:r.current}">{{ r.current ? '当前' : r.java_uuid === row.java_uuid ? '曾用名' : '历史' }}</span>
        </div>
        <code>{{ r.java_uuid }}</code>
        <time v-if="r.first_seen">{{ new Date(r.first_seen).toLocaleString('zh-CN', {hour12:false}) }}</time>
      </div>
    </div>
  </el-popover>
  <div v-if="oldHit" class="muted">匹配历史角色　{{ oldHit.game_name }}</div>
</template>

<script setup>
import {computed} from 'vue'
const props = defineProps({row:{type:Object,required:true}, field:String, query:String})
const roles = computed(() => props.row.roles || [])
const width = Math.min(354, window.innerWidth - 32)
function matched(role) {
  if (!props.query) return false
  const q = props.query.toLowerCase()
  if (props.field === 'name') return role.game_name?.toLowerCase().includes(q)
  return props.field === 'uuid' && role.java_uuid.replaceAll('-', '') === q.replaceAll('-', '')
}
const oldHit = computed(() => roles.value.some(r => r.current && matched(r)) ? null
  : roles.value.find(r => !r.current && matched(r)))
</script>

<style scoped>
.roles { background:none; border:0; padding:3px 0; cursor:pointer; font:inherit; text-align:left; color:var(--el-color-primary); overflow-wrap:anywhere; }
.roles:hover { text-decoration:underline; }
.muted,time { color:#606978; font-size:12px; }
.history { max-height:min(320px,60vh); overflow-y:auto; }
.record { padding:8px; }
.record + .record { border-top:1px solid #e5e8ed; }
.line { display:flex; justify-content:space-between; gap:8px; font-size:13px; }
.line span { color:#697587; }
.line .current { color:#147842; }
code { display:block; font:12px/1.7 monospace; overflow-wrap:anywhere; user-select:all; }
.hit { background:#fff4e6; }
</style>
