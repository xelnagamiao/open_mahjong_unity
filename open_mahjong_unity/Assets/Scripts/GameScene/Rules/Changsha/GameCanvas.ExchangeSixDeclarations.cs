using System.Collections;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public partial class GameCanvas {
    private readonly Dictionary<string, Queue<(string caption, int[] tiles, string owner, TableActionCatalog.Action action)>> changshaDeclarations
        = new Dictionary<string, Queue<(string, int[], string, TableActionCatalog.Action)>>();
    private readonly Dictionary<string, Coroutine> changshaDeclarationPlayers = new Dictionary<string, Coroutine>();
    private readonly Dictionary<string, GameObject> changshaDeclarationViews = new Dictionary<string, GameObject>();

    public void ShowChangshaDeclarationEvent(int seatIndex, string action) {
        if (!TableMirror.Current.IndexToPosition.TryGetValue(seatIndex, out string seatPos)) return;
        if (action == "changsha_open_hand_ready")
            QueueChangshaDeclaration(seatPos, "明牌 + 报听", actionId: "changsha_open_hand_ready");
        else if (action == "changsha_open_hand")
            QueueChangshaDeclaration(seatPos, "明牌", actionId: "changsha_open_hand");
        else if (action == "changsha_report_ready")
            QueueChangshaDeclaration(seatPos, "报听", actionId: "report_ready");
    }

    public void ShowChangshaBlindKongEvent(int seatIndex) {
        if (!TableMirror.Current.IndexToPosition.TryGetValue(seatIndex, out string opener)) return;
        QueueChangshaDeclaration(opener, "闷杠", actionId: "changsha_blind_kong");
    }

    public void ShowChangshaDeclarationChanges(ChangshaExchangeSixState previous, ChangshaExchangeSixState current) {
        // 首份快照可能来自重连，恢复玩家状态栏即可，不补播已经发生的声明。
        if (previous == null || current.restoring) return;
        foreach (var seat in TableMirror.Current.IndexToPosition) {
            bool opened = (current.public_state.open_hand_seats ?? new int[0]).Contains(seat.Key)
                && !(previous.public_state.open_hand_seats ?? new int[0]).Contains(seat.Key);
            bool ready = (current.public_state.reported_ready_seats ?? new int[0]).Contains(seat.Key)
                && !(previous.public_state.reported_ready_seats ?? new int[0]).Contains(seat.Key);
            if (opened || ready) QueueChangshaDeclaration(seat.Value, opened && ready ? "明牌 + 报听" : opened ? "明牌" : "报听",
                actionId:opened && ready ? "changsha_open_hand_ready" : opened ? "changsha_open_hand" : "report_ready");
        }
        if (current.phase == "blind_kong_declared" && previous.phase != current.phase
            && TableMirror.Current.IndexToPosition.TryGetValue(current.public_state.current_player_index, out string opener))
            QueueChangshaDeclaration(opener, "闷杠", actionId:"changsha_blind_kong");
    }

    public void QueueChangshaDeclaration(string seat, string caption, int[] tiles = null, string username = null, string actionId = null) {
        if (GetActionDisplayPos(seat) == null) return;
        // 起手胡亮牌使用全桌共用的队列，多家声明时依次展示。
        string key = tiles != null && tiles.Length > 0 ? "four_joy" : seat;
        if (key == "four_joy") {
            // 入队时保存用户名，后续排队展示不受换局或牌谱座位映射刷新影响。
            username = username ?? TableMirror.Current.Info(seat)?.username;
            caption = (string.IsNullOrEmpty(username) ? "玩家" : username) + "：" + caption;
        }
        if (!changshaDeclarations.TryGetValue(key, out var queue)) {
            queue = new Queue<(string, int[], string, TableActionCatalog.Action)>();
            changshaDeclarations[key] = queue;
        }
        queue.Enqueue((caption, tiles == null ? new int[0] : (int[])tiles.Clone(), seat, TableActionCatalog.Find(actionId)));
        if (!changshaDeclarationPlayers.TryGetValue(key, out var player) || player == null)
            changshaDeclarationPlayers[key] = StartCoroutine(PlayChangshaDeclarations(key));
    }

    private IEnumerator PlayChangshaDeclarations(string seat) {
        // 确保返回的协程句柄先赋值，空队列结束时才能可靠清理。
        yield return null;
        var queue = changshaDeclarations[seat];
        while (queue.Count > 0) {
            var declaration = queue.Dequeue();
            if (TryRenderAnnouncement(declaration.owner, declaration.action, declaration.action?.Announcement, "changsha")
                && declaration.tiles.Length == 0) {
                yield return new WaitForSecondsRealtime(2.4f);
                continue;
            }
            var anchor = GetActionDisplayPos(declaration.owner);
            var view = Instantiate(ActionDisplayText, anchor);
            view.name = "ChangshaDeclaration";
            changshaDeclarationViews[seat] = view;
            var text = view.GetComponent<TMP_Text>();
            text.text = declaration.caption;
            text.raycastTarget = false;
            // 吃碰杠会清同一锚点的文字；专用提示作为相邻节点，保留相同屏幕位置和字体。
            view.transform.SetParent(anchor.parent, worldPositionStays: true);
            // 与紧随的吃碰杠错开一行；对家的提示向内移动，避免越过屏幕上沿。
            view.transform.localPosition += new Vector3(0, seat == "top" ? -100 : 100, 0);
            if (declaration.tiles.Length > 0) {
                // 起手胡亮牌放在桌面内侧，整手亮牌时每行最多摆七张。
                var popup = (RectTransform)view.transform;
                popup.SetParent(GetRuleHintOverlayRoot(), false);
                popup.anchorMin = popup.anchorMax = new Vector2(.5f, .5f);
                popup.pivot = new Vector2(.5f, .5f);
                popup.anchoredPosition = new Vector2(-100, 200);
                popup.sizeDelta = new Vector2(760, 64);
                text.fontSize = 42;
                text.enableAutoSizing = true;
                text.fontSizeMin = 18;
                text.fontSizeMax = 42;
                text.enableWordWrapping = false;
                text.richText = false;
                text.alignment = TextAlignmentOptions.Center;
                var row = new GameObject("InitialHuCards", typeof(RectTransform), typeof(GridLayoutGroup));
                text.textWrappingMode = TextWrappingModes.NoWrap;
                row.transform.SetParent(view.transform, false);
                var rect = (RectTransform)row.transform;
                rect.anchorMin = rect.anchorMax = new Vector2(.5f, 0);
                rect.pivot = new Vector2(.5f, 1);
                rect.anchoredPosition = new Vector2(0, -8);
                int columns = Mathf.Min(7, declaration.tiles.Length);
                int rows = (declaration.tiles.Length + columns - 1) / columns;
                var layout = row.GetComponent<GridLayoutGroup>();
                layout.cellSize = columns <= 4 ? new Vector2(96, 140) : new Vector2(56, 82);
                layout.spacing = columns <= 4 ? new Vector2(8, 8) : new Vector2(4, 4);
                layout.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
                layout.constraintCount = columns;
                layout.childAlignment = TextAnchor.UpperCenter;
                rect.sizeDelta = new Vector2(columns * layout.cellSize.x + (columns - 1) * layout.spacing.x,
                    rows * layout.cellSize.y + (rows - 1) * layout.spacing.y);
                foreach (int tile in declaration.tiles) {
                    var card = Instantiate(StaticCardPrefab, row.transform);
                    card.GetComponent<StaticCard>().SetTileOnlyImage(tile);
                    foreach (var image in card.GetComponentsInChildren<Image>()) image.raycastTarget = false;
                }
            }
            // 仅延长展示，不延后权威动作和倒计时；同家多项声明依次完整显示。
            yield return new WaitForSecondsRealtime(declaration.tiles.Length > 0 ? 4f : 2f);
            float elapsed = 0;
            var original = text.color;
            while (view != null && elapsed < .4f) {
                elapsed += Time.unscaledDeltaTime;
                text.color = new Color(original.r, original.g, original.b, 1 - Mathf.Clamp01(elapsed / .4f));
                yield return null;
            }
            if (view != null) Destroy(view);
            changshaDeclarationViews.Remove(seat);
        }
        changshaDeclarationPlayers[seat] = null;
    }

    internal void ClearChangshaDeclarations() {
        foreach (var player in changshaDeclarationPlayers.Values) if (player != null) StopCoroutine(player);
        foreach (var view in changshaDeclarationViews.Values) if (view != null) Destroy(view);
        changshaDeclarationPlayers.Clear();
        changshaDeclarationViews.Clear();
        changshaDeclarations.Clear();
    }
}
