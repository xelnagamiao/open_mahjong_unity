using UnityEngine;
using System;
using System.Collections.Generic;

public static class NanchangTableIndicators {
    public static NanchangInfo DisplayedInfo { get; private set; }
    public static RoundIndicatorDisplay FieldState(NanchangInfo value) {
        if (value == null || value.new_rule) return new RoundIndicatorDisplay(Array.Empty<RoundIndicatorTile>());
        var tiles = new List<RoundIndicatorTile> {
            new RoundIndicatorTile(value.indicator, "正"), new RoundIndicatorTile(value.secondary, "副")
        };
        if (value.lower_indicator.HasValue) tiles.Add(new RoundIndicatorTile(value.lower_indicator, "下"));
        return new RoundIndicatorDisplay(tiles,
            value.rule_version == NanchangGameState.StandardVersion ? null : "四人单打 · 六番封顶");
    }
    public static void Refresh(NanchangInfo value, IReadOnlyDictionary<int, string> positions = null) {
        DisplayedInfo = value;
        if (Application.exitCancellationToken.IsCancellationRequested) return;
        RoundPanel.Instance?.RefreshIndicators(NanchangGameState.RuleId, FieldState(value));
        positions ??= TableMirror.Current.IndexToPosition;
        SetDeclaredPlayers(GameCanvas.Instance, value, positions);
        var table = Game3DManager.Instance;
        if (table != null) {
            var view = table.GetComponent<NanchangReservedHandView>();
            if (view == null && value != null) view = table.gameObject.AddComponent<NanchangReservedHandView>();
            view?.Refresh(value, positions);
        }
    }
    public static void Clear() => Refresh(null);
    public static string Badge(int tile) => tile == DisplayedInfo?.indicator ? "正" : tile == DisplayedInfo?.secondary ? "副" : null;

    private static string DeclarationLabel(NanchangInfo info, int seat) {
        switch (info.declared_shapes?.Length == 4 ? info.declared_shapes[seat] : null) {
            case "standard": return "精吊平和";
            case "all_triplets": return "精吊大七对";
            case "seven_pairs": return "精吊小七对";
            default: return "已精吊";
        }
    }

    private static void SetDeclaredPlayers(GameCanvas canvas, NanchangInfo info, IReadOnlyDictionary<int, string> positions) {
        if (canvas == null) return;
        canvas.PlayerSelfPanel?.SetPlayerVariable(GamePlayerPanel.VariableDeclaredReady, null);
        canvas.PlayerRightPanel?.SetPlayerVariable(GamePlayerPanel.VariableDeclaredReady, null);
        canvas.PlayerTopPanel?.SetPlayerVariable(GamePlayerPanel.VariableDeclaredReady, null);
        canvas.PlayerLeftPanel?.SetPlayerVariable(GamePlayerPanel.VariableDeclaredReady, null);
        if (info?.declared_jingdiao?.Length != 4 || positions == null) return;
        foreach (var pair in positions)
            if (pair.Key >= 0 && pair.Key < 4 && info.declared_jingdiao[pair.Key])
                canvas.GetPlayerPanel(pair.Value)?.SetPlayerVariable(GamePlayerPanel.VariableDeclaredReady,
                    DeclarationLabel(info, pair.Key));
    }
}

// The covered tile remains in the physical hand. A replacement draw stays in its own slot.
public sealed class NanchangReservedHandView : MonoBehaviour {
    private readonly Dictionary<string, CoveredTile> covered = new Dictionary<string, CoveredTile>();
    private NanchangInfo info;
    private IReadOnlyDictionary<int, string> positions;
    private bool dirty;
    private bool pendingAnimation;

    private sealed class CoveredTile {
        public Tile3D tile;
        public uint lease;
        public Transform parent;
        public Quaternion standing;
        public float height;
        public bool wasFaceDown;

        public bool IsCurrent => tile != null && tile.PoolLeaseVersion == lease && tile.transform.parent == parent;
        public void Restore() {
            if (!IsCurrent) return;
            tile.SetConcealedFaceDown(wasFaceDown);
            tile.SetHoverPeekAllowed(true);
            tile.transform.localRotation = standing;
            Vector3 pos = tile.transform.localPosition;
            pos.y = height;
            tile.transform.localPosition = pos;
            tile.RefreshRuleBadge();
        }
    }

    public void Refresh(NanchangInfo next, IReadOnlyDictionary<int,string> seats) {
        info = next;
        positions = seats;
        dirty = true;
    }

    private void LateUpdate() {
        if (!dirty && !pendingAnimation) return;
        var table = Game3DManager.Instance;
        if (table == null) return;
        bool animating = table.HasPendingRecordTableAnimations;
        if (!dirty && animating) return;
        dirty = false;
        pendingAnimation = animating;
        var canvas = GameCanvas.Instance;
        bool showing = info?.declared_jingdiao?.Length == 4 && info.ledger == null &&
            info.phase != "END" && info.phase != "waiting_ready" && info.phase != "finished";
        int? selfJing = null;
        foreach (var seat in positions) {
            bool declared = showing && info.declared_jingdiao[seat.Key];
            int? jing = declared && info.reserved_jings?.Length == 4 ? info.reserved_jings[seat.Key] : null;
            if (seat.Value == "self") selfJing = jing = declared ? info.self_reserved_jing ?? jing : null;
            var row = table.GetPosPanel(seat.Value)?.cardsPosition;
            Tile3D chosen = null;
            if (declared && row != null) {
                foreach (Transform child in row) {
                    var tile = child.GetComponent<Tile3D>();
                    if (tile == null || tile.isRecordDrawSlotPinned) continue;
                    if (jing.HasValue && tile.GetTileId() == jing.Value) { chosen = tile; break; }
                    if (chosen == null && tile.GetTileId() <= ConfigManager.BlankFaceImageId) chosen = tile;
                }
            }
            if (covered.TryGetValue(seat.Value, out var old)) {
                if (old.IsCurrent && old.tile == chosen) continue;
                old.Restore();
                covered.Remove(seat.Value);
            }
            if (chosen == null) continue;
            var tr = chosen.transform;
            covered[seat.Value] = new CoveredTile {tile=chosen,lease=chosen.PoolLeaseVersion,parent=row,
                standing=tr.localRotation,height=tr.localPosition.y,wasFaceDown=chosen.IsConcealedFaceDown};
            var host = (ITable3DHost)table;
            Quaternion facing = host.RiverTileWorldRotation(seat.Value);
            tr.position = host.PlaceTileOnTable(tr.position, facing);
            tr.rotation = facing;
            chosen.SetHoverPeekAllowed(false);
            chosen.SetConcealedFaceDown(true);
            chosen.RefreshRuleBadge();
        }
        var hand = canvas?.HandCardsContainer;
        if (hand == null) return;
        bool found = false;
        foreach (Transform child in hand) {
            var card = child.GetComponent<TileCard>();
            if (card == null) continue;
            bool reserve = !found && !card.currentGetTile && card.tileId == selfJing;
            found |= reserve;
            card.SetHandFaceDown(reserve);
            RuleTileBadge.Apply(card, reserve ? ConfigManager.HandBackImageId : card.tileId);
        }
    }
}
