<template>
  <div v-if="!demo && !session.player && !session.restoring" class="game-blocked">
    <div class="game-blocked-card">
      <h1>需要先登录</h1>
    <p>登录后才能恢复或进入 2D 对局。</p>
      <div class="game-blocked-actions">
        <button type="button" @click="router.push('/2d')">返回大厅</button>
        <button type="button" @click="session.init()">重新检查</button>
      </div>
    </div>
  </div>

  <div
    v-else
    class="mahjongGame"
    :class="{
      'is-black-tile-face': appearance.tileFaceTheme === 'black',
      'is-dark-interface': appearance.interfaceTheme === 'dark',
    }"
    :style="{ background: appearance.backgroundColorOutside }"
  >
    <div class="game-page__layout" :style="{ background: appearance.backgroundColorOutside }">
      <section class="game-page__board-panel">
        <div class="game-page__stage-shell" :style="{ background: appearance.backgroundColorTable }">
          <div class="game-felt-layout">
            <div class="game-felt-playfield">
              <div ref="stageElement" class="game-stage" />
              <div class="game-stage-controls">
                <div class="game-stage-toolbar">
                  <GameAssistPanel
                    :settings="assistSettings"
                    :expanded="assistExpandOpen"
                    show-tile-settings
                    :tile-settings-expanded="tileSkipOpen"
                    @update="patchAssistSettings"
                    @toggle-expand="toggleAssistExpand"
                    @toggle-tile-settings="toggleTileSkipPanel"
                  >
                    <template v-if="tileSkipOpen" #tile-panel>
                      <div class="scene-appearance-toggle__card">
                        <GameTileSkipPanel
                          :settings="assistSettings"
                          :tile-src="mmcrTileAsset"
                          @update="patchAssistSettings"
                          @clear-tiles="patchAssistSettings({ silentTiles: [] })"
                        />
                      </div>
                    </template>
                  </GameAssistPanel>
                </div>
                <div v-if="assistExpandOpen" class="game-stage-panel">
                  <div class="scene-appearance-toggle__card">
                    <GameAssistPanel
                      detail-only
                      :settings="assistSettings"
                      :expanded="true"
                      @update="patchAssistSettings"
                    />
                  </div>
                </div>
              </div>
              <div v-if="!sceneReady || !hasSnapshot" class="game-loading">
                {{ sceneReady ? '等待服务端恢复牌局…' : '正在加载中…' }}
              </div>
              <div v-if="exchangeSelectionActive" class="game-exchange-selection">
                <span>已选 {{ exchangeSelection.length }} 张</span>
                <button type="button" :disabled="exchangeSelection.length !== 3" @click="scene?.confirmExchangeSelection()">{{ discardThree ? '确认弃三张' : '确认换三张' }}</button>
                <button type="button" @click="scene?.cancelExchangeSelection()">重新选择</button>
              </div>

              <GameScoreboardPanel
                v-if="scoreboardOpen"
                :players="sidebarPlayers"
                :settlements="scoreboardSettlements"
                :round-label-format="appearance.roundLabelFormat"
                @close="scoreboardOpen = false"
              />
              <GameVotePanel
                :info="voteInfo"
                :players="sidebarPlayers"
                :self-seat="voteSeat"
                :interactive="voteAvailable"
                :pending="votePending"
                :countdown="voteCountdown"
                @respond="sendVoteResponse"
                @resume="sendVoteResume"
              />

              <div v-if="roundResult && !finalResult" class="end-result-layer">
                <!-- 流局：立刻出框，无按键 -->
                <section
                  v-if="isDrawResult"
                  class="end-result-panel end-result-panel--draw"
                  aria-label="本局流局"
                >
                  <div
                    v-for="seat in drawSeatDeltas"
                    :key="`draw-delta-${seat.relative}`"
                    class="end-result-draw-delta"
                    :class="`is-rel-${seat.relative}`"
                  >
                    <span class="end-result-draw-delta__name" data-no-translate>{{ seat.username }}</span>
                    <span
                      v-if="seat.change"
                      class="end-result-draw-delta__change"
                      :class="seat.change > 0 ? 'is-plus' : 'is-minus'"
                    >
                      {{ seat.change > 0 ? '+' : '' }}{{ seat.change }}
                    </span>
                    <span v-else class="end-result-draw-delta__change is-zero">0</span>
                  </div>
                  <div class="end-result-draw-title">流局</div>
                </section>

                <!-- 和牌：2D 牌面 + 两排番表 + 棱形座位 + 右下角确定倒计时 -->
                <template v-else>
                  <button
                    type="button"
                    class="end-result-visibility"
                    @click="resultContentVisible = !resultContentVisible"
                  >
                    {{ resultContentVisible ? '隐藏面板' : '显示面板' }}
                  </button>
                  <section
                    v-show="resultContentVisible"
                    class="end-result-panel end-result-panel--win"
                    aria-label="本局和牌结算"
                  >
                    <div
                      v-if="resultClosedTiles.length || resultWinTile"
                      class="end-result-hand"
                      @wheel="scrollSettlementHand"
                    >
                      <span
                        v-for="(tile, index) in resultClosedTiles"
                        :key="`closed-${index}`"
                        class="end-result-tile"
                      >
                        <TileFaceImage :src="tileAsset(tile)" :face-id="salasasaFaceId(tile)" />
                      </span>
                      <span v-if="resultMeldGroups.length" class="end-result-hand__split" />
                      <span v-if="resultMeldGroups.length" class="end-result-melds">
                        <span
                          v-for="(meld, meldIndex) in resultMeldGroups"
                          :key="`meld-${meldIndex}`"
                          class="end-result-meld"
                        >
                          <span
                            v-for="(tile, tileIndex) in meld.tiles"
                            :key="`meld-${meldIndex}-${tileIndex}`"
                            class="end-result-meld__slot"
                            :class="{
                              'is-sideways': tile.sideways,
                              'has-stacked-tile': tile.stackedTile,
                            }"
                          >
                            <span
                              v-for="(stack, stackIndex) in [...(tile.stackedTiles ?? [])].filter(stack => stack.onAddedKong).reverse()"
                              :key="`stack-${stackIndex}`"
                              class="end-result-meld__tile-frame"
                            >
                              <span
                                class="end-result-tile end-result-meld__tile"
                                :class="{ 'is-face-down': stack.faceDown }"
                                :style="stack.faceDown ? { backgroundColor: resultTileCoverColor } : null"
                              >
                                <TileFaceImage v-if="!stack.faceDown" :src="tileAsset(stack.tile)" :face-id="salasasaFaceId(stack.tile)" />
                              </span>
                            </span>
                            <span v-if="tile.stackedTile" class="end-result-meld__tile-frame">
                              <span class="end-result-tile end-result-meld__tile">
                                <TileFaceImage :src="tileAsset(tile.stackedTile)" :face-id="salasasaFaceId(tile.stackedTile)" />
                              </span>
                            </span>
                            <span
                              v-for="(stack, stackIndex) in [...(tile.stackedTiles ?? [])].filter(stack => !stack.onAddedKong).reverse()"
                              :key="`base-stack-${stackIndex}`"
                              class="end-result-meld__tile-frame"
                            >
                              <span
                                class="end-result-tile end-result-meld__tile"
                                :class="{ 'is-face-down': stack.faceDown }"
                                :style="stack.faceDown ? { backgroundColor: resultTileCoverColor } : null"
                              >
                                <TileFaceImage v-if="!stack.faceDown" :src="tileAsset(stack.tile)" :face-id="salasasaFaceId(stack.tile)" />
                              </span>
                            </span>
                            <span class="end-result-meld__tile-frame">
                              <span
                                class="end-result-tile end-result-meld__tile"
                                :class="{ 'is-face-down': tile.faceDown }"
                                :style="tile.faceDown ? { backgroundColor: resultTileCoverColor } : null"
                              >
                                <TileFaceImage v-if="!tile.faceDown" :src="tileAsset(tile.tile)" :face-id="salasasaFaceId(tile.tile)" />
                              </span>
                            </span>
                          </span>
                        </span>
                      </span>
                      <span class="end-result-hand__split" />
                      <span v-if="resultWinTile" class="end-result-tile is-winning">
                        <TileFaceImage :src="tileAsset(resultWinTile)" :face-id="salasasaFaceId(resultWinTile)" alt="和牌张" />
                      </span>
                    </div>
                    <div v-if="resultFlowerTiles.length" class="end-result-flowers">
                      <span class="end-result-flowers__label">花</span>
                      <span
                        v-for="(tile, index) in resultFlowerTiles"
                        :key="`flower-${index}`"
                        class="end-result-tile end-result-tile--flower"
                      >
                        <TileFaceImage :src="tileAsset(tile)" :face-id="salasasaFaceId(tile)" />
                      </span>
                    </div>

                    <div
                      class="end-result-fan-grid"
                      aria-label="番种"
                      :style="{ minHeight: fanGridMinHeight }"
                    >
                      <div
                        v-for="(fan, index) in resultFans"
                        :key="`${fan.name}-${index}`"
                        class="end-result-fan"
                        :class="{ 'is-visible': index < revealedFanCount }"
                        :style="{ '--fan-name-size': `${fanNameFontSize(fan.name)}px` }"
                      >
                        <span>{{ fan.name }}</span>
                        <strong>{{ fan.value }}</strong>
                      </div>
                    </div>

                    <div
                      class="end-result-total"
                      :aria-label="translateRuleText('总番数', locale, resultRule)"
                      :class="{ 'is-visible': showResultTotal }"
                    >
                      <div class="end-result-total__line">
                        <span class="end-result-total__method">{{ winMethodLabel }}</span>
                        <strong>{{ roundResult.hu_score ?? 0 }}</strong><span>{{ formatFanUnit(roundResult.hu_score ?? 0, locale, resultRule) }}</span>
                      </div>
                      <div v-if="roundResult.variant_winners?.length > 1" class="end-result-additional-winners">
                        <div v-for="winner in roundResult.variant_winners.slice(1)" :key="winner.player">
                          <strong data-no-translate>{{ playerName(winner.player) }}</strong>
                          <span>{{ winner.points }} 分</span>
                          <span>{{ winner.fan_entries.map(fan => fan.name).join(' · ') }}</span>
                        </div>
                      </div>
                    </div>

                    <div class="end-result-diamond" aria-label="分数">
                      <article
                        v-for="slot in diamondSlots"
                        :key="`seat-rel-${slot.relative}`"
                        class="end-result-seat"
                        :class="[
                          `is-rel-${slot.relative}`,
                          {
                            'is-ready': !isMatchEndRoundResult && slot.player?.ready,
                            'is-winner': slot.player
                              && (slot.player.player_index === roundResult.hepai_player_index
                                || roundResult.variant_winners?.some(winner => winner.player === slot.player.player_index)),
                          },
                        ]"
                      >
                        <template v-if="slot.player">
                          <strong class="end-result-seat__name" data-no-translate>{{ slot.player.username }}</strong>
                          <div class="end-result-seat__score">
                            <span>{{ slot.player.score }}</span>
                            <span
                              v-if="slot.player.change"
                              :class="slot.player.change > 0 ? 'is-plus' : 'is-minus'"
                            >
                              {{ slot.player.change > 0 ? '+' : '' }}{{ slot.player.change }}
                            </span>
                            <span v-else class="is-zero">0</span>
                          </div>
                        </template>
                      </article>
                    </div>

                    <button
                      v-if="showReadyButton"
                      type="button"
                      class="end-result-ready-button"
                      :disabled="!isMatchEndRoundResult && (voteSuspended || readySent || readyPending)"
                      @click="confirmRoundResult"
                    >
                      {{ readyButtonLabel }}
                    </button>
                  </section>
                </template>
              </div>
            </div>

            <!-- 桌布内侧右侧轨：在 stage-shell 边框内，占用桌布空间而非盖住牌面 -->
            <aside class="game-felt-rail">
              <div v-if="isCustomRoom && !finalResult" class="game-felt-rail__section game-vote-start">
                <button
                  type="button"
                  class="scene-appearance-toggle__button game-vote-start__button"
                  :disabled="voteIsBusy"
                  @click="sendVoteStart('pause')"
                >
                  投票暂停
                </button>
                <button
                  type="button"
                  class="scene-appearance-toggle__button game-vote-start__button is-danger"
                  :disabled="voteIsBusy"
                  @click="sendVoteStart('end')"
                >
                  投票结束
                </button>
              </div>

              <div class="game-felt-rail__section">
                <button
                  type="button"
                  class="scene-appearance-toggle__button"
                  :aria-expanded="scoreboardOpen"
                  @click="scoreboardOpen = !scoreboardOpen"
                >
                  {{ scoreboardOpen ? '关闭计分板' : '打开计分板' }}
                </button>
              </div>

              <div class="game-felt-rail__section">
                <button
                  type="button"
                  class="scene-appearance-toggle__button"
                  :aria-expanded="appearanceOpen"
                  @click="toggleAppearancePanel"
                >
                  游戏设置
                </button>
                <div v-if="appearanceOpen" class="game-felt-rail__panel">
                  <div class="scene-appearance-toggle__card">
                    <SceneAppearancePanel
                      :appearance="appearance"
                      :background-image-name="backgroundImage?.name ?? null"
                      :background-image-loading="backgroundImageLoading"
                      :volume="volume"
                      show-interface-theme
                      @volume="changeVolume"
                      @interface-theme="setAppearanceField('interfaceTheme', $event)"
                      @round-label-format="setAppearanceField('roundLabelFormat', $event)"
                      @table-color="setAppearanceField('backgroundColorTable', $event)"
                      @outside-color="setAppearanceField('backgroundColorOutside', $event)"
                      @image-enabled="setAppearanceField('backgroundImageEnabled', $event)"
                      @image-alpha="setAppearanceField('backgroundImageAlpha', $event)"
                      @image-selected="uploadBackgroundImage"
                      @image-cleared="clearBackgroundImage"
                      @cover-color="setTileCoverColor"
                      @add-cover-color="addTileCoverColor"
                      @remove-cover-color="removeTileCoverColor"
                      @reorder-cover-colors="reorderTileCoverColors"
                      @select-cover-index="selectTileCoverIndex"
                      @cover-rotate-mode="setAppearanceField('tileCoverRotateMode', $event)"
                      @flower-area-display="setAppearanceField('flowerAreaDisplay', $event)"
                      @flower-area-color="setAppearanceField('flowerAreaColor', $event)"
                      @flower-area-alpha="setAppearanceField('flowerAreaAlpha', $event)"
                      @flower-area-label-color="setAppearanceField('flowerAreaLabelColor', $event)"
                      @flower-area-count-color="setAppearanceField('flowerAreaCountColor', $event)"
                      @flower-area-label-scale="setAppearanceField('flowerAreaLabelScale', $event)"
                      @tile-face-theme="setAppearanceField('tileFaceTheme', $event)"
                      @tile-label-mode="setAppearanceField('tileLabelMode', $event)"
                      @flower-face-theme="setAppearanceField('flowerFaceTheme', $event)"
                      @font-theme="setAppearanceField('fontTheme', $event)"
                      @latin-font-theme="setAppearanceField('latinFontTheme', $event)"
                      @reset="resetAppearance"
                    />
                  </div>
                </div>
              </div>

              <div class="game-felt-rail__section">
                <button
                  type="button"
                  class="scene-appearance-toggle__button"
                  :aria-expanded="gameSettingsOpen"
                  @click="toggleGameSettingsPanel"
                >
                  快捷设置
                </button>
                <div v-if="gameSettingsOpen" class="game-felt-rail__panel">
                  <div class="scene-appearance-toggle__card">
                    <GamePlaySettingsPanel
                      :appearance="appearance"
                      :settings="assistSettings"
                      @moqie-shortcut="setAppearanceField('moqieShortcutMode', $event)"
                      @pass-shortcut="setAppearanceField('passShortcutMode', $event)"
                      @force-pass="setAppearanceField('forcePassEnabled', $event)"
                      @assist-update="patchAssistSettings"
                    />
                  </div>
                </div>
              </div>

              <div class="game-felt-rail__section">
                <button
                  v-if="sidebarPlayers.length"
                  type="button"
                  class="scene-appearance-toggle__button"
                  :aria-expanded="ratingsExpanded"
                  @click="toggleRatings"
                >
                  玩家信息
                </button>
                <div class="game-page__ratings-area" :class="{ 'is-expanded': ratingsExpanded }">
                  <div v-for="player in sidebarPlayers" :key="player.player_index" class="game-page__sidebar-card">
                    <div class="player-name" data-no-translate>{{ player.username || `#${player.user_id}` }}</div>
                    <div class="player-rating">{{ player.guobiao_rank }} · {{ player.guobiao_score.toFixed(2) }} PT</div>
                    <div class="player-rating">对局分 {{ player.score }}</div>
                    <div v-if="player.duplicate_remaining_tile_count !== undefined" class="player-rating">
                      {{ tr('牌山剩余 {count} 张', { count: player.duplicate_remaining_tile_count }) }}
                    </div>
                  </div>
                </div>
              </div>

              <div class="game-felt-rail__section game-fan-table-trigger">
                <GuobiaoFanTable :interface-theme="appearance.interfaceTheme" />
              </div>
              <template v-if="demo">
                <div class="game-felt-rail__section">
                  <button type="button" class="scene-appearance-toggle__button" :disabled="!sceneReady" @click="randomizeDemoTable">
                    随机牌桌
                  </button>
                </div>
                <div class="game-felt-rail__section">
                  <button type="button" class="scene-appearance-toggle__button game-demo-exit-button" @click="exitDemoTable">
                    退出牌桌
                  </button>
                </div>
              </template>
            </aside>
          </div>
        </div>
      </section>
    </div>

    <el-dialog
      :model-value="Boolean(finalResult)"
      :title="`${ruleTitle}排位结束`"
      :show-close="false"
      :close-on-click-modal="false"
      :close-on-press-escape="false"
      width="min(94vw, 620px)"
    >
      <el-table :data="finalRows">
        <el-table-column prop="rank" label="名次" width="80"><template #default="scope">第 {{ scope.row.rank }} 名</template></el-table-column>
        <el-table-column prop="username" label="玩家">
          <template #default="{ row }"><span data-no-translate>{{ row.username }}</span></template>
        </el-table-column>
        <el-table-column prop="score" label="总分" width="90" />
        <el-table-column label="PT 变化" width="100"><template #default="scope">{{ formatPtChange(scope.row.pt) }}</template></el-table-column>
        <el-table-column label="段位变化" width="160"><template #default="scope">{{ formatRankChange(scope.row) }}</template></el-table-column>
      </el-table>
      <template #footer><el-button type="primary" @click="router.push('/2d')">返回匹配大厅</el-button></template>
    </el-dialog>
  </div>
</template>

<script setup>
import { huahunFanPoints } from "../../utils/guobiaoHuahun.js"
import { computed, nextTick, onBeforeUnmount, onMounted, provide, ref, watch } from 'vue'
import { onBeforeRouteLeave, useRouter } from 'vue-router'
import { ElMessage, ElMessageBox } from 'element-plus'
import SceneAppearancePanel from './SceneAppearancePanel.vue'
import TileFaceImage from './TileFaceImage.vue'
import GameAssistPanel from './GameAssistPanel.vue'
import GamePlaySettingsPanel from './GamePlaySettingsPanel.vue'
import GameTileSkipPanel from './GameTileSkipPanel.vue'
import GameScoreboardPanel from './GameScoreboardPanel.vue'
import GameVotePanel from './GameVotePanel.vue'
import { useRoomVote } from '@/game2d/salasasa/roomVote'
import GuobiaoFanTable from '@/components/GuobiaoFanTable.vue'
import { useGame2dSessionStore } from '@/stores/game2dSession'
import { MahjongScene } from '@/game2d/game/scene/MahjongScene'
import { createDemoState, demoSnapshot, applyDemoInput, advanceDemoTurn, DEMO_PLAYERS } from '@/game2d/demo/tableDemo'
import { GAME_SOUND_ASSETS, getPreloadedSoundUrl } from '@/game2d/game/resources'
import { SalasasaGameAdapter } from '@/game2d/salasasa/gameAdapter'
import { SalasasaVariantSceneAdapter } from '@/game2d/salasasa/variantSceneAdapter'
import { tableRule } from '@/game2d/salasasa/rankedQueues'
import { salasasaClient } from '@/game2d/salasasa/client'
import { saveLocalGameRecord } from '@/utils/localGameRecordStore'
import {
  loadStoredSceneAppearance,
  loadStoredVolume,
  resetStoredSceneAppearance,
  saveStoredSceneAppearance,
  saveStoredVolume,
} from '@/game2d/lib/storage'
import {
  loadStoredAssistSettings,
  normalizeAssistSettings,
  resetRoundAssistSettings,
  saveStoredAssistSettings,
} from '@/game2d/lib/assistSettings'
import { DEFAULT_SCENE_APPEARANCE, MAX_TILE_COVER_COLORS, normalizeSceneAppearanceSettings } from '@/game2d/lib/sceneAppearance'
import { formatFanField, resolveFanLabel } from '@/constants/guessFanCatalog'
import { lanshiFanPoints } from '@/game2d/calc/guobiao/lanshiV4'
import { formatFanCount, formatFanUnit, translateFanName, translateRuleText } from '@/i18n/fanNames'
import { locale, tr } from '@/i18n'
import {
  buildSettlementMeldGroups,
  salasasaSettlementSortKey,
  splitSettlementHand,
} from '@/game2d/lib/settlementHand'
import { mmcrFaceId, salasasaFaceId, tileFaceAssetUrl } from '@/game2d/lib/tileFaceAsset'
import { shouldShowTileLabels } from '@/game2d/lib/tileLabels'
import { relativeSeat } from '@/game2d/lib/seatLayout.js'
import {
  clearStoredSceneBackgroundImage,
  loadStoredSceneBackgroundImage,
  saveStoredSceneBackgroundImage,
} from '@/game2d/lib/sceneBackgroundImage'

// Align with Unity RoundEndTiming / HepaiRevealTiming.
const RESULT_HAND_REVEAL_MS = 1700
const HU_FAN_REVEAL_INTERVAL_MS = 500
const HU_BEFORE_TOTAL_MS = 500
const HU_CONFIRM_COUNTDOWN_SEC = 8

const props = defineProps({ demo: Boolean, demoScenario: { type: String, default: 'random' } })
const router = useRouter()
const session = useGame2dSessionStore()
const stageElement = ref(null)
const sceneReady = ref(false)
const hasSnapshot = ref(false)
const roundResult = ref(null)
const exchangeSelection = ref([])
const exchangeSelectionActive = ref(false)
const discardThree = ref(false)
const readySent = ref(false)
const readyPending = ref(false)
const readyStatus = ref({})
const resultContentVisible = ref(true)
const finalResult = ref(null)
const appearanceOpen = ref(false)
const gameSettingsOpen = ref(false)
const assistExpandOpen = ref(false)
const tileSkipOpen = ref(false)
const ratingsExpanded = ref(false)
const scoreboardOpen = ref(false)
const scoreboardSettlements = ref([])
const roomType = ref('')
const sidebarPlayers = ref([])
const volume = ref(loadStoredVolume())
const appearance = ref(loadStoredSceneAppearance())
provide('game2d.tileLabelsEnabled', computed(() => shouldShowTileLabels(appearance.value.tileLabelMode, locale.value)))
const assistSettings = ref(loadStoredAssistSettings())
const backgroundImage = ref(null)
const reconnectPromptOpen = ref(false)
let reconnectApproved = false
let leavingActiveGame = false
const backgroundImageLoading = ref(true)
const ruleTitle = computed(() => ({
  guobiao: '国标', riichi: '立直', qingque: '青雀', hongque: '虹雀', sichuan: '川麻',
}[session.liveRule] ?? '麻将'))

/** Staged win reveal: how many fan rows are visible. */
const revealedFanCount = ref(0)
const showResultTotal = ref(false)
const showReadyButton = ref(false)
const readyCountdown = ref(0)

let scene = null
let demoState = props.demo ? createDemoState(props.demoScenario === 'claim' ? 'claim' : props.demoScenario === 'discard' ? 'discard' : 'random') : null
let demoTurnTimer = null
let adapter = null
let unsubscribe = null
let mounted = false
let matchStartDefaultsApplied = false
let lastAssistRoundKey = null
let consecutiveSelfTimeoutCuts = 0
let pendingGameResponses = []
/** @type {number[]} */
let resultTimers = []
/** Invalidates pending reveal/countdown timers without relying on reactive Proxy identity. */
let resultRevealToken = 0

/** 国标局中错和：结算 ready 后服务端不回发新局快照，而是直接续打。 */
let pendingCuoheResume = null

/**
 * Unity keeps the final game_end message pending while the last winning-hand
 * settlement is visible. Otherwise the final ranking replaces the settlement
 * panel before the player can confirm it.
 */
let awaitingMatchEndConfirmation = false
let matchEndConfirmed = false
let pendingGameEnd = null

function isMatchEndWinResult(result) {
  return result?.next_status === 'match_end'
    && typeof result?.hepai_player_index === 'number'
}

function resetMatchEndConfirmation() {
  awaitingMatchEndConfirmation = false
  matchEndConfirmed = false
  pendingGameEnd = null
}

function clearResultTimers() {
  for (const id of resultTimers) window.clearTimeout(id)
  resultTimers = []
}

function scheduleResultTimer(fn, delayMs) {
  const id = window.setTimeout(() => {
    resultTimers = resultTimers.filter((timerId) => timerId !== id)
    fn()
  }, delayMs)
  resultTimers.push(id)
  return id
}

function resetWinRevealState() {
  revealedFanCount.value = 0
  showResultTotal.value = false
  showReadyButton.value = false
  readyCountdown.value = 0
}

function clearRoundResultUi() {
  resultRevealToken += 1
  clearResultTimers()
  roundResult.value = null
  resetWinRevealState()
  resultContentVisible.value = true
  readySent.value = false
  readyPending.value = false
  pendingCuoheResume = null
}

/**
 * 错和 ready 结束、服务端恢复本局后：关闭结算层并还原牌桌。
 * 与 3D 客户端 NormalGameStateManager.TryResumeAfterCuoheContinue 对齐。
 */
function resumeAfterCuoheIfPending(targetScene) {
  if (!pendingCuoheResume) return
  const { winnerSeat, isSelfDraw } = pendingCuoheResume
  pendingCuoheResume = null
  clearRoundResultUi()
  targetScene?.resumeAfterMidRoundResult(winnerSeat, isSelfDraw)
}

/**
 * @param {object} result
 * @param {import('@/game2d/game/scene/MahjongScene').MahjongScene} targetScene
 */
function revealRoundResultAfterHand(result, targetScene, restoring = false) {
  clearResultTimers()
  roundResult.value = null
  resetWinRevealState()
  resultContentVisible.value = true
  const token = ++resultRevealToken

  const isDraw = result?.hepai_player_index == null
  if (restoring) {
    roundResult.value = result
    revealedFanCount.value = result.hu_fan?.length ?? 0
    showResultTotal.value = true
    if (!isDraw) beginReadyCountdown(token)
    return
  }
  if (isDraw) {
    if (!mounted || scene !== targetScene || finalResult.value || token !== resultRevealToken) return
    roundResult.value = result
    return
  }

  // 1. 展示手牌 → 2. 弹出面板 → 3. 逐条番种 → 4. 倒计时准备
  // 不在弹面板时播 hu / 锣：国标 hu 已在 show_result 事件里播过（对局和牌路径）。
  scheduleResultTimer(() => {
    if (!mounted || scene !== targetScene || finalResult.value || token !== resultRevealToken) return
    roundResult.value = result
    startWinFanRevealSequence(result, token, targetScene)
  }, RESULT_HAND_REVEAL_MS)
}

/**
 * @param {object} result
 * @param {number} token
 * @param {import('@/game2d/game/scene/MahjongScene').MahjongScene} targetScene
 */
function startWinFanRevealSequence(result, token, targetScene) {
  const fans = Array.isArray(result?.hu_fan) ? result.hu_fan : []
  let delay = 0
  for (let index = 0; index < fans.length; index += 1) {
    delay += HU_FAN_REVEAL_INTERVAL_MS
    const count = index + 1
    scheduleResultTimer(() => {
      if (!mounted || token !== resultRevealToken) return
      revealedFanCount.value = count
      targetScene.playUiSound('fan-reveal')
    }, delay)
  }
  delay += HU_BEFORE_TOTAL_MS
  scheduleResultTimer(() => {
    if (!mounted || token !== resultRevealToken) return
    showResultTotal.value = true
    // 高番锣与 3D 总分出现时机对齐，不在弹面板瞬间播。
    targetScene.playResultGong(result.hu_fan ?? [], Number(result.hu_score ?? 0))
    if (isMatchEndWinResult(result)) {
      // Match Unity: the final hand has a plain Confirm button and never readies.
      showReadyButton.value = true
      readyCountdown.value = 0
    } else {
      beginReadyCountdown(token)
    }
  }, Math.max(delay, HU_BEFORE_TOTAL_MS))
}

/**
 * @param {number} token
 */
function beginReadyCountdown(token) {
  showReadyButton.value = true
  const legacyDeadline = performance.now() + HU_CONFIRM_COUNTDOWN_SEC * 1000
  const tick = () => {
    if (!mounted || token !== resultRevealToken) return
    readyCountdown.value = adapter?.settlement.remainingSeconds()
      ?? Math.max(0, Math.ceil((legacyDeadline - performance.now()) / 1000))
    if (readyCountdown.value > 0) scheduleResultTimer(tick, 100)
  }
  tick()
}

const voteSeat = computed(() => sidebarPlayers.value.find(
  (player) => Number(player.user_id) === Number(session.player?.user_id),
)?.player_index ?? -1)
const selfSeat = computed(() => Math.max(0, voteSeat.value))

const isCustomRoom = computed(() => roomType.value === 'custom')
const { voteInfo, voteCountdown, voteIsBusy, voteSuspended, pending: votePending, available: voteAvailable,
  clearVoteState, applyVoteUpdate, sendVoteStart, sendVoteResponse, sendVoteResume } = useRoomVote({
  gameId: () => adapter?.gamestateId, custom: () => isCustomRoom.value && !finalResult.value,
  seat: () => voteSeat.value, online: () => session.status === 'online', unlimited: () => false,
  send: message => salasasaClient.send(message), suspend: () => scene?.suspendForVote(),
  notice: message => ElMessage.info(message),
})

const isDrawResult = computed(() => roundResult.value?.hepai_player_index == null)
const isMatchEndRoundResult = computed(() => isMatchEndWinResult(roundResult.value))

const resultPlayers = computed(() => sidebarPlayers.value
  .map((player) => {
    const seat = player.player_index
    const score = Number(roundResult.value?.player_to_score?.[String(seat)] ?? player.score ?? 0)
    const changeKey = String(player.original_player_index ?? seat)
    const change = Number(roundResult.value?.score_changes?.[changeKey] ?? 0)
    const relative = relativeSeat(seat, selfSeat.value, sidebarPlayers.value.length || 4)
    return {
      ...player,
      duplicate_remaining_tile_count: adapter?.snapshot?.seats
        .find((seat) => seat.seat_index === player.player_index)?.duplicate_remaining_tile_count,
      score,
      change,
      ready: Boolean(readyStatus.value[String(seat)]),
      position: tr(['自家', '下家', '对家', '上家'][relative]),
      relative,
    }
  })
  .sort((left, right) => left.relative - right.relative))

const drawSeatDeltas = computed(() => resultPlayers.value)

/** 棱形：对家上(2)、下家右(1)、自家下(0)、上家左(3) */
const diamondSlots = computed(() => {
  const byRelative = new Map(resultPlayers.value.map((player) => [player.relative, player]))
  return [
    { relative: 2, player: byRelative.get(2) ?? null },
    { relative: 3, player: byRelative.get(3) ?? null },
    { relative: 1, player: byRelative.get(1) ?? null },
    { relative: 0, player: byRelative.get(0) ?? null },
  ]
})

const resultRawHand = computed(() => roundResult.value?.hepai_player_hand ?? [])
const resultWinTile = computed(() => roundResult.value?.hepai_tile ?? resultRawHand.value.at(-1) ?? 0)
function settlementTileSortKey(tile) {
  return resultRule.value.startsWith('hongque/')
    ? Number(tile) - 0x20000
    : salasasaSettlementSortKey(tile)
}
const resultClosedTiles = computed(() => splitSettlementHand(
  resultRawHand.value,
  resultWinTile.value,
  roundResult.value?.hepai_player_combination_mask?.length ?? 0,
  settlementTileSortKey,
))
const resultMeldGroups = computed(() => buildSettlementMeldGroups(
  roundResult.value?.hepai_player_combination_mask ?? [],
))
const resultTileCoverColor = computed(() => {
  const colors = appearance.value.tileCoverColors ?? []
  const index = Math.max(0, Math.min(colors.length - 1, appearance.value.lastTileCoverIndex ?? 0))
  return colors[index] ?? '#f6bc1e'
})
const resultFlowerTiles = computed(() => roundResult.value?.hepai_player_huapai ?? [])

function scrollSettlementHand(event) {
  const hand = event.currentTarget
  if (!hand || hand.scrollWidth <= hand.clientWidth) return

  const delta = Math.abs(event.deltaX) > 0 ? event.deltaX : event.deltaY
  if (!delta) return

  const maxScrollLeft = hand.scrollWidth - hand.clientWidth
  const nextScrollLeft = Math.max(0, Math.min(maxScrollLeft, hand.scrollLeft + delta))
  if (nextScrollLeft === hand.scrollLeft) return

  event.preventDefault()
  hand.scrollLeft = nextScrollLeft
}

const resultRule = computed(() => roundResult.value?.rule || adapter?.gameInfo?.sub_rule || 'guobiao')
const resultFans = computed(() => {
  if (Array.isArray(roundResult.value?.fan_entries)) {
    return roundResult.value.fan_entries.map((fan) => ({
      name: translateFanName(fan.name, locale.value, resultRule.value),
      value: fan.value === '' ? '' : String(fan.value),
    }))
  }
  return (roundResult.value?.hu_fan ?? []).map((name) => {
  if (adapter?.gameInfo?.sub_rule === "guobiao/huahun" && huahunFanPoints(name) != null) return { name: translateFanName(name, locale.value, resultRule.value), value: formatFanCount(huahunFanPoints(name), locale.value, resultRule.value) }
  if (adapter?.gameInfo?.sub_rule === 'guobiao/lanshi') {
    const points = lanshiFanPoints(name)
    return { name: translateFanName(name, locale.value, resultRule.value), value: points == null ? '' : translateRuleText(`${points}分`, locale.value, resultRule.value) }
  }
  const { definition, totalValue } = resolveFanLabel(name, ['guobiao'])
  return {
    name: translateFanName(name, locale.value, resultRule.value),
    value: definition
      ? formatFanCount(totalValue ?? formatFanField(definition.fan), locale.value, resultRule.value)
      : '',
  }
  })
})
function fanNameFontSize(value) {
  const units = Array.from(String(value || '')).reduce(
    (total, character) => total + (/^[\x00-\xff]$/.test(character) ? 0.55 : 1),
    0,
  )
  if (units <= 7) return 20
  return Math.max(12, Math.round((20 * 7 / units) * 10) / 10)
}
const winMethodLabel = computed(() => (
  tr(roundResult.value?.hu_class === 'hu_self' ? '自摸' : '点和')
))
/** Reserve fan rows up front so the diamond does not jump as fans appear. */
const fanGridMinHeight = computed(() => {
  const rows = Math.max(1, Math.ceil((resultFans.value.length || 1) / 2))
  return `${rows * 36}px`
})

const readyButtonLabel = computed(() => {
  if (isMatchEndRoundResult.value) return '确定'
  if (readySent.value) return '已准备，等待其他玩家'
  if (readyPending.value) return '正在确认…'
  if (readyCountdown.value > 0) return `确定(${readyCountdown.value})`
  return '确定(0)'
})

const finalRows = computed(() => Object.entries(finalResult.value?.player_final_data ?? {})
  .map(([seat, value]) => ({ seat, ...value }))
  .sort((a, b) => (a.rank ?? 99) - (b.rank ?? 99)))

function formatPtChange(value) {
  const pt = Number(value)
  if (!Number.isFinite(pt)) return '—'
  return `${pt > 0 ? '+' : ''}${pt.toFixed(2)}`
}

function formatRankChange(row) {
  const before = typeof row?.rank_before === 'string' ? row.rank_before.trim() : ''
  const after = typeof row?.rank_after === 'string' ? row.rank_after.trim() : ''
  return before && after && before !== after ? `${before} → ${after}` : '—'
}

function updateSidebarPlayers() {
  roomType.value = String(adapter?.gameInfo?.room_type ?? '')
  sidebarPlayers.value = [...(adapter?.gameInfo?.players_info ?? [])]
    .sort((left, right) => left.player_index - right.player_index)
    .map((player) => ({
      ...player,
      guobiao_rank: player.guobiao_rank || '10级',
      guobiao_score: Number(player.guobiao_score ?? 0),
      score_history: [...(player.score_history ?? [])],
      round_number_history: [...(player.round_number_history ?? [])],
    }))
  exchangeSelection.value = []
  exchangeSelectionActive.value = false
}

function playerName(seat) {
  return sidebarPlayers.value.find(player => player.player_index === seat)?.username ?? ''
}

function pickScoreboardMainFan(fans) {
  if (fans.includes('错和')) return '错和'
  const fan = [...fans]
    .filter((fan) => !String(fan).startsWith('花牌'))
    .sort((left, right) => {
      const leftValue = adapter?.gameInfo?.sub_rule === 'guobiao/lanshi' ? lanshiFanPoints(left) ?? 0 : (adapter?.gameInfo?.sub_rule === 'guobiao/huahun' ? huahunFanPoints(left) : null) ?? resolveFanLabel(left, ['guobiao']).totalValue ?? 0
      const rightValue = adapter?.gameInfo?.sub_rule === 'guobiao/lanshi' ? lanshiFanPoints(right) ?? 0 : (adapter?.gameInfo?.sub_rule === 'guobiao/huahun' ? huahunFanPoints(right) : null) ?? resolveFanLabel(right, ['guobiao']).totalValue ?? 0
      return rightValue - leftValue
    })[0]
  return fan || '—'
}

function appendScoreboardResult(result) {
  const rowIndex = sidebarPlayers.value.reduce(
    (count, player) => Math.max(count, player.score_history?.length ?? 0),
    0,
  )
  const roundNumber = Number(adapter?.gameInfo?.current_round ?? rowIndex + 1)
  sidebarPlayers.value = sidebarPlayers.value.map((player) => {
    const changeKey = String(player.original_player_index ?? player.player_index)
    const change = Number(result?.score_changes?.[changeKey] ?? 0)
    const scoreHistory = [...(player.score_history ?? [])]
    const roundHistory = [...(player.round_number_history ?? [])]
    scoreHistory[rowIndex] = change > 0 ? `+${change}` : String(change)
    roundHistory[rowIndex] = roundNumber
    return {
      ...player,
      score_history: scoreHistory,
      round_number_history: roundHistory,
    }
  })

  const fans = Array.isArray(result?.hu_fan) ? result.hu_fan : []
  const mainFan = result?.hepai_player_index == null
    ? tr('流局')
    : pickScoreboardMainFan(fans)
  const settlements = [...scoreboardSettlements.value]
  settlements[rowIndex] = mainFan
  scoreboardSettlements.value = settlements
}

function resetTimeoutAutoDiscardTracking() {
  consecutiveSelfTimeoutCuts = 0
}

function resetRoundAssistUi(targetScene = scene) {
  resetTimeoutAutoDiscardTracking()
  assistSettings.value = resetRoundAssistSettings(assistSettings.value)
  saveStoredAssistSettings(assistSettings.value)
  targetScene?.setAssistSettings(assistSettings.value)
  assistExpandOpen.value = false
  tileSkipOpen.value = false
}

let serverAuthoritativeTimeoutHosting = false

function applyServerTimeoutAutoMoqie(active) {
  serverAuthoritativeTimeoutHosting = true
  resetTimeoutAutoDiscardTracking()
  const next = Boolean(active)
  if (Boolean(assistSettings.value.autoDiscard) !== next) {
    assistSettings.value = normalizeAssistSettings({ ...assistSettings.value, autoDiscard: next })
    saveStoredAssistSettings(assistSettings.value)
    scene?.setAssistSettings(assistSettings.value)
  }
}

function registerSelfCutResponse(response, targetAdapter) {
  if (serverAuthoritativeTimeoutHosting) return
  const info = response?.do_action_info
  if (
    !Array.isArray(info?.action_list)
    || !info.action_list.includes('cut')
    || Number(info.action_player) !== Number(targetAdapter.snapshot?.viewer?.seat_index)
  ) return
  if (!info.is_timeout_action) {
    consecutiveSelfTimeoutCuts = 0
    return
  }
  consecutiveSelfTimeoutCuts += 1
  if (consecutiveSelfTimeoutCuts < 3) return
  consecutiveSelfTimeoutCuts = 0
  if (!assistSettings.value.autoDiscard) patchAssistSettings({ autoDiscard: true })
}

function applyMessage(response, targetAdapter = adapter, targetScene = scene) {
  if (!targetAdapter || !targetScene) return
  if (response?.type === 'gamestate/timeout_auto_moqie') {
    applyServerTimeoutAutoMoqie(response.timeout_auto_moqie ?? response.active ?? false)
    return
  }
  try {
    const update = targetAdapter.accept(response)
    if (!update) return
    targetScene.setRuleProfile(targetAdapter.gameInfo?.sub_rule ?? targetAdapter.gameInfo?.room_rule ?? session.liveRule ?? 'guobiao')
    const deferGameEnd = Boolean(
      update.ended && awaitingMatchEndConfirmation && !matchEndConfirmed,
    )
    if (deferGameEnd) {
      pendingGameEnd = {
        event: update.event ?? null,
        events: update.events ?? null,
        ended: update.ended,
      }
    }
    registerSelfCutResponse(response, targetAdapter)
    if (update.snapshot) {
      const roundKey = `${update.snapshot.session_id}:${Number(update.snapshot.state.round_counter ?? 0)}`
      if (roundKey !== lastAssistRoundKey) {
        lastAssistRoundKey = roundKey
        resetRoundAssistUi(targetScene)
      }
      if (typeof response?.timeout_auto_moqie === 'boolean') {
        applyServerTimeoutAutoMoqie(response.timeout_auto_moqie)
      }
      if (!matchStartDefaultsApplied) {
        matchStartDefaultsApplied = true
        const isFirstRound = Number(update.snapshot.state.round_counter ?? 0) <= 1
        if (
          isFirstRound
          && assistSettings.value.autoFlower !== assistSettings.value.autoFlowerOnMatchStart
        ) {
          patchAssistSettings({ autoFlower: assistSettings.value.autoFlowerOnMatchStart })
        }
      }
      resetMatchEndConfirmation()
      clearRoundResultUi()
      targetScene.flushFromSnapshot(update.snapshot)
      hasSnapshot.value = true
      updateSidebarPlayers()
    }
    if (update.event && !deferGameEnd) {
      resumeAfterCuoheIfPending(targetScene)
      targetScene.handleEvent(update.event)
    }
    if (update.events && !deferGameEnd) {
      resumeAfterCuoheIfPending(targetScene)
      update.events.forEach((event) => targetScene.handleEvent(event))
    }
    if (update.event || update.events) {
      sidebarPlayers.value = sidebarPlayers.value.map((player) => ({
        ...player,
        duplicate_remaining_tile_count: targetAdapter.snapshot?.seats
          .find((seat) => seat.seat_index === player.player_index)?.duplicate_remaining_tile_count,
      }))
    }
    if (update.result) {
      // Unity initializes AutoAction for every hand. Reset immediately at hand
      // end too, rather than carrying temporary choices through settlement.
      resetRoundAssistUi(targetScene)
      awaitingMatchEndConfirmation = isMatchEndWinResult(update.result)
      matchEndConfirmed = false
      pendingGameEnd = null
      readySent.value = false
      resultContentVisible.value = true
      readyStatus.value = Object.fromEntries(sidebarPlayers.value.map((player) => [
        String(player.player_index), Number(player.user_id) <= 10,
      ]))
      if (update.result.player_to_score) {
        sidebarPlayers.value = sidebarPlayers.value.map((player) => ({
          ...player,
          score: update.result.player_to_score[String(player.player_index)] ?? player.score,
        }))
      }
      if (!update.restored) appendScoreboardResult(update.result)
      const resultHuFan = Array.isArray(update.result?.hu_fan) ? update.result.hu_fan : []
      pendingCuoheResume = typeof update.result.hepai_player_index === 'number'
        && resultHuFan.includes('错和')
        ? {
          winnerSeat: Number(update.result.hepai_player_index),
          isSelfDraw: update.result.hu_class === 'hu_self',
        }
        : null
      revealRoundResultAfterHand(update.result, targetScene, update.restored)
    }
    if (update.sync) {
      readyPending.value = false
      readyStatus.value = { ...update.sync.player_to_ready }
      readySent.value = Boolean(readyStatus.value[String(selfSeat.value)])
      const seconds = targetAdapter.settlement.remainingSeconds()
      if (seconds != null) readyCountdown.value = seconds
    } else if (update.ready) {
      readyStatus.value = { ...readyStatus.value, ...update.ready.player_to_ready }
      readySent.value = Boolean(readyStatus.value[String(selfSeat.value)])
    }
    if (update.ended && !deferGameEnd) {
      resetRoundAssistUi(targetScene)
      clearResultTimers()
      finalResult.value = update.ended
    }
  } catch (error) {
    ElMessage.error(error instanceof Error ? error.message : '2D 牌桌数据转换失败')
  }
}

function handleResponse(response) {
  if (response.type === 'message' && response.message === 'login_kickout') {
    void ElMessageBox.alert(
      response.message_info?.content || '当前 2D 对局连接已失效，该账号刚刚在另一个 2D 或 3D 客户端登录。',
      response.message_info?.title || '账号已在其他客户端登录',
      {
        type: 'warning',
        confirmButtonText: '返回 2D 大厅',
        closeOnClickModal: false,
        closeOnPressEscape: false,
      },
    ).finally(() => router.push('/2d'))
    return
  }
  if (response.type === 'message' && response.message === 'reconnect_ask') {
    if (reconnectApproved) {
      reconnectApproved = false
      salasasaClient.acceptReconnect()
      return
    }
    if (reconnectPromptOpen.value) return
    reconnectPromptOpen.value = true
    void ElMessageBox.confirm(
      tr('您有一场正在对局的游戏，是否重连？'),
      tr('对局重连'),
      {
        confirmButtonText: tr('重新连接'),
        cancelButtonText: tr('暂不重连'),
        type: 'warning',
        closeOnClickModal: false,
      },
    ).then(() => {
      salasasaClient.acceptReconnect()
    }).catch(() => {
      // The player remains offline until they explicitly reconnect.
    }).finally(() => {
      reconnectPromptOpen.value = false
    })
    return
  }
  if (response.type === 'gamestate/vote_update') {
    applyVoteUpdate(response)
    return
  }
  if (response.type === 'gamestate/closed' || response.type === 'gamestate/vote_end') {
    if (adapter?.gamestateId && response.gamestate_id && response.gamestate_id !== adapter.gamestateId) return
    clearVoteState()
    // 服务端投票结束属于已完成的对局退出，不再弹出主动离桌确认。
    leavingActiveGame = true
    void router.push('/2d')
    return
  }
  if (tableRule(response.type) && response.type.endsWith('/game_end')) {
    clearVoteState()
    void saveLocalGameRecord(response.game_end_info?.record_detail)
  }
  if (tableRule(response.type)) {
    if (!sceneReady.value || !adapter || !scene) {
      pendingGameResponses.push(response)
    } else {
      applyMessage(response)
    }
  }
  if (['tips', 'error_message'].includes(response.type) && response.message) {
    if (response.type === 'error_message') votePending.value = false
    response.success === false ? ElMessage.error(response.message) : ElMessage.info(response.message)
  }
}

function flushPendingGameResponses(currentAdapter, currentScene) {
  const buffered = salasasaClient.drainGuobiaoBuffer()
  const queued = buffered.length > 0 ? buffered : pendingGameResponses.splice(0)
  pendingGameResponses = []
  if (!queued.length && salasasaClient.lastGameStart) {
    queued.push(salasasaClient.lastGameStart)
  }
  for (const response of queued) applyMessage(response, currentAdapter, currentScene)
}

function randomizeDemoTable() {
  if (!props.demo || !scene || !sceneReady.value) return
  window.clearTimeout(demoTurnTimer)
  demoState = createDemoState('random')
  scene.flushFromSnapshot(demoSnapshot(demoState))
}

function exitDemoTable() {
  if (!props.demo) return
  window.clearTimeout(demoTurnTimer)
  router.push('/2d')
}

function scheduleDemoTurn() {
  window.clearTimeout(demoTurnTimer)
  if (demoState?.phase !== 'opponents') return
  demoTurnTimer = window.setTimeout(() => {
    if (!mounted || !scene || !demoState) return
    advanceDemoTurn(demoState)
    scene.flushFromSnapshot(demoSnapshot(demoState))
    scheduleDemoTurn()
  }, 650)
}

async function mountScene() {
  if (!mounted || scene || (!props.demo && !session.player) || !stageElement.value) return
  const startRule = props.demo ? 'guobiao'
    : tableRule(salasasaClient.lastGameStart?.type) ?? session.liveRule ?? 'guobiao'
  const currentAdapter = props.demo ? null : startRule === 'guobiao'
    ? new SalasasaGameAdapter(session.player.user_id)
    : new SalasasaVariantSceneAdapter(session.player.user_id)
  adapter = currentAdapter
  const currentScene = new MahjongScene((type, payload) => {
    if (type === 'appearance.lastTileCoverIndex' && typeof payload?.index === 'number') {
      onTileCoverIndexChosen(payload.index)
      return
    }
    if (type === 'game.selection') {
      if (payload?.kind === 'exchange_three') {
        exchangeSelection.value = Array.from({ length: Math.max(0, Number(payload.count) || 0) })
        discardThree.value = payload.server_action === 'xueliu_throw_three'
        exchangeSelectionActive.value = payload.active !== false
      }
      return
    }
    if (type === 'ping' || type !== 'game.input') return
    if (demoState) {
      if (applyDemoInput(demoState, payload)) {
        currentScene.flushFromSnapshot(demoSnapshot(demoState))
        scheduleDemoTurn()
      }
      return
    }
    if (voteSuspended.value) return
    const outgoing = currentAdapter.encodeSceneInput(payload)
    if (!outgoing || !salasasaClient.send(outgoing)) ElMessage.error('操作未发送，请等待连接恢复')
    else if (payload?.kind === 'exchange_three') {
      exchangeSelection.value = []
      exchangeSelectionActive.value = false
    }
  })
  scene = currentScene
  currentScene.setRuleProfile(startRule)
  const mountedScene = await currentScene.mount(stageElement.value)
  if (!mountedScene || !mounted || scene !== currentScene) return
  currentScene.setVolume(volume.value)
  currentScene.setAppearance(appearance.value)
  currentScene.setBackgroundImage(backgroundImage.value?.dataUrl ?? null)
  currentScene.setAssistSettings(assistSettings.value)
  for (const sound of GAME_SOUND_ASSETS) {
    const audio = new Audio(getPreloadedSoundUrl(sound.file))
    audio.preload = 'auto'
    audio.load()
    currentScene.loadSound(sound.alias, audio)
  }
  sceneReady.value = true
  if (demoState) {
    sidebarPlayers.value = DEMO_PLAYERS.map((player, seat) => ({
      player_index: seat, user_id: -(seat + 1), username: player.name,
      guobiao_rank: '—', guobiao_score: 0, score: player.score,
    }))
    currentScene.flushFromSnapshot(demoSnapshot(demoState))
    hasSnapshot.value = true
    return
  }
  flushPendingGameResponses(currentAdapter, currentScene)
  if (salasasaClient.lastVoteUpdate?.vote_info) {
    applyVoteUpdate(salasasaClient.lastVoteUpdate)
  }
}

function destroyScene() {
  window.clearTimeout(demoTurnTimer)
  resetMatchEndConfirmation()
  clearRoundResultUi()
  clearVoteState()
  sceneReady.value = false
  hasSnapshot.value = false
  sidebarPlayers.value = []
  scoreboardOpen.value = false
  scoreboardSettlements.value = []
  roomType.value = ''
  lastAssistRoundKey = null
  resetTimeoutAutoDiscardTracking()
  pendingGameResponses = []
  scene?.destroy()
  scene = null
  adapter = null
}

function persistAppearance(next) {
  appearance.value = normalizeSceneAppearanceSettings(next)
  saveStoredSceneAppearance(appearance.value)
  scene?.setAppearance(appearance.value)
}

function setAppearanceField(field, value) {
  persistAppearance({ ...appearance.value, [field]: value })
}

function setTileCoverColor(index, color) {
  const colors = [...appearance.value.tileCoverColors]
  colors[index] = color
  persistAppearance({ ...appearance.value, tileCoverColors: colors })
}

function addTileCoverColor() {
  const colors = appearance.value.tileCoverColors
  if (colors.length >= MAX_TILE_COVER_COLORS) return
  persistAppearance({
    ...appearance.value,
    tileCoverColors: [...colors, colors.at(-1) ?? '#f6bc1e'],
  })
}

function removeTileCoverColor(index) {
  if (appearance.value.tileCoverColors.length <= 1) return
  const currentIndex = appearance.value.lastTileCoverIndex
  const colors = appearance.value.tileCoverColors.filter((_, colorIndex) => colorIndex !== index)
  const nextIndex = index < currentIndex
    ? currentIndex - 1
    : index === currentIndex
      ? Math.min(index, colors.length - 1)
      : currentIndex
  persistAppearance({
    ...appearance.value,
    tileCoverColors: colors,
    lastTileCoverIndex: nextIndex,
  })
}

function reorderTileCoverColors(colors, activeIndex) {
  persistAppearance({
    ...appearance.value,
    tileCoverColors: colors,
    lastTileCoverIndex: activeIndex,
  })
}

function selectTileCoverIndex(index) {
  persistAppearance({
    ...appearance.value,
    lastTileCoverIndex: index,
  })
  scene?.setActiveTileCoverIndex(index)
}

function onTileCoverIndexChosen(index) {
  persistAppearance({
    ...appearance.value,
    lastTileCoverIndex: index,
  })
}

async function uploadBackgroundImage(file) {
  try {
    backgroundImage.value = await saveStoredSceneBackgroundImage(file)
    persistAppearance({ ...appearance.value, backgroundImageEnabled: true })
    scene?.setBackgroundImage(backgroundImage.value.dataUrl)
  } catch {
    ElMessage.error('背景图片保存失败')
  }
}

async function clearBackgroundImage() {
  try {
    await clearStoredSceneBackgroundImage()
    backgroundImage.value = null
    persistAppearance({ ...appearance.value, backgroundImageEnabled: false })
    scene?.setBackgroundImage(null)
  } catch {
    ElMessage.error('背景图片移除失败')
  }
}

async function resetAppearance() {
  resetStoredSceneAppearance()
  try { await clearStoredSceneBackgroundImage() } catch { /* IndexedDB 不可用时仍重置颜色 */ }
  appearance.value = { ...DEFAULT_SCENE_APPEARANCE, tileCoverColors: [...DEFAULT_SCENE_APPEARANCE.tileCoverColors] }
  backgroundImage.value = null
  scene?.setAppearance(appearance.value)
  scene?.setBackgroundImage(null)
}

function changeVolume(next) {
  volume.value = Number(next)
  saveStoredVolume(volume.value)
  scene?.setVolume(volume.value)
}

function toggleRatings() {
  ratingsExpanded.value = !ratingsExpanded.value
  scheduleFeltResize()
}

function confirmRoundResult() {
  if (!isMatchEndRoundResult.value) {
    sendReady()
    return
  }

  matchEndConfirmed = true
  awaitingMatchEndConfirmation = false
  const deferred = pendingGameEnd
  pendingGameEnd = null
  clearRoundResultUi()

  if (deferred?.event) scene?.handleEvent(deferred.event)
  if (deferred?.events) deferred.events.forEach((event) => scene?.handleEvent(event))
  if (deferred?.ended) {
    resetRoundAssistUi(scene)
    clearResultTimers()
    finalResult.value = deferred.ended
  }
}

function sendReady() {
  if (voteSuspended.value || readySent.value || readyPending.value) return
  const outgoing = adapter?.readyMessage()
  if (!outgoing || !salasasaClient.send(outgoing)) {
    ElMessage.error('暂时无法发送准备状态')
    return
  }
  readyPending.value = true
}

function scheduleFeltResize() {
  if (window.matchMedia('(min-width: 901px)').matches) return
  window.setTimeout(() => scene?.forceResize(), 100)
}

function closeFeltPanels() {
  tileSkipOpen.value = false
  appearanceOpen.value = false
  gameSettingsOpen.value = false
  assistExpandOpen.value = false
}

function toggleAssistExpand() {
  const next = !assistExpandOpen.value
  closeFeltPanels()
  assistExpandOpen.value = next
  scheduleFeltResize()
}

function toggleTileSkipPanel() {
  const next = !tileSkipOpen.value
  closeFeltPanels()
  tileSkipOpen.value = next
  scheduleFeltResize()
}

function toggleAppearancePanel() {
  const next = !appearanceOpen.value
  closeFeltPanels()
  appearanceOpen.value = next
  scheduleFeltResize()
}

function toggleGameSettingsPanel() {
  const next = !gameSettingsOpen.value
  closeFeltPanels()
  gameSettingsOpen.value = next
  scheduleFeltResize()
}

function patchAssistSettings(partial) {
  if (partial?.autoDiscard === false) {
    resetTimeoutAutoDiscardTracking()
    const gid = adapter?.snapshot?.session_id
    if (gid && !props.demo) {
      salasasaClient.send({ type: 'cancel_timeout_auto_moqie', gamestate_id: gid })
    }
  }
  assistSettings.value = normalizeAssistSettings({ ...assistSettings.value, ...partial })
  saveStoredAssistSettings(assistSettings.value)
  scene?.setAssistSettings(assistSettings.value)
}

function faceAssetOptions(faceId) {
  return {
    baseUrl: import.meta.env.BASE_URL,
    black: appearance.value.tileFaceTheme === 'black',
    guobiao: appearance.value.tileFaceTheme === 'guobiao',
    unityFlower: appearance.value.flowerFaceTheme === 'unity' && faceId >= 51 && faceId <= 58,
  }
}

function mmcrTileAsset(tid) {
  const faceId = mmcrFaceId(tid)
  return tileFaceAssetUrl(faceId, faceAssetOptions(faceId))
}

function tileAsset(tile) {
  const faceId = salasasaFaceId(tile)
  return tileFaceAssetUrl(faceId, faceAssetOptions(faceId))
}

watch(() => session.player?.user_id, async (userId) => {
  if (!mounted || props.demo) return
  if (!userId) {
    destroyScene()
    return
  }
  await nextTick()
  await mountScene()
}, { flush: 'post' })

watch(() => session.status, (status, previousStatus) => {
  if (status !== 'online') clearVoteState()
  if (
    props.demo
    || status !== 'offline'
    || previousStatus === 'offline'
    || leavingActiveGame
    || finalResult.value
    || reconnectPromptOpen.value
  ) return
  reconnectPromptOpen.value = true
  void ElMessageBox.confirm(
    tr('与游戏服务器的连接已断开，是否重连？'),
    tr('连接中断'),
    {
      confirmButtonText: tr('重新连接'),
      cancelButtonText: tr('暂不重连'),
      type: 'warning',
      closeOnClickModal: false,
    },
  ).then(async () => {
    reconnectApproved = true
    try {
      await session.reconnect()
    } catch (error) {
      reconnectApproved = false
      ElMessage.error(error instanceof Error ? error.message : tr('重新连接失败'))
    }
  }).catch(() => {
    reconnectApproved = false
  }).finally(() => {
    reconnectPromptOpen.value = false
  })
})

watch(locale, () => {
  scene?.setAppearance(appearance.value)
})

onBeforeRouteLeave(async () => {
  if (props.demo || !hasSnapshot.value || finalResult.value || leavingActiveGame) return true
  try {
    await ElMessageBox.confirm(
      tr('游戏正在对局中，您确定要退出吗？'),
      tr('退出对局'),
      {
        confirmButtonText: tr('确定退出'),
        cancelButtonText: tr('继续对局'),
        type: 'warning',
        closeOnClickModal: false,
      },
    )
    leavingActiveGame = true
    session.disconnectForGameExit()
    return true
  } catch {
    return false
  }
})

onMounted(async () => {
  mounted = true
  if (!props.demo) unsubscribe = salasasaClient.subscribe(handleResponse)
  try {
    backgroundImage.value = await loadStoredSceneBackgroundImage()
  } catch {
    backgroundImage.value = null
  } finally {
    backgroundImageLoading.value = false
  }
  if (!props.demo) await session.init()
  await nextTick()
  await mountScene()
})

onBeforeUnmount(() => {
  mounted = false
  unsubscribe?.()
  destroyScene()
})
</script>

<style src="./Game.css"></style>
