using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public static class DuocaiTableIndicators {
    public static DuocaiInfo DisplayedInfo {get;private set;}
    public static PlayerInfo[] Players {get;private set;}
    private static int handVersion;
    private static bool lastSheenRiichi;
    private static int[] lastSheenIndicators = Array.Empty<int>();
    private static readonly HashSet<int> pendingWallDraws=new HashSet<int>();
    private static readonly Dictionary<string,Queue<int>> wallDraws=new Dictionary<string,Queue<int>>();
    internal static void ResetPendingWallDraws(){handVersion++;pendingWallDraws.Clear();wallDraws.Clear();}
    internal static bool WallDrawPending(int position)=>pendingWallDraws.Contains(position);
    public static void QueueWallDraw(string seat,int position) {
        if(seat==null||position<0)return;
        if(!wallDraws.TryGetValue(seat,out var queue))wallDraws[seat]=queue=new Queue<int>();
        if(pendingWallDraws.Add(position))queue.Enqueue(position);
    }
    internal static Action CaptureVisibleDraw(string seat) {
        if(seat==null||!wallDraws.TryGetValue(seat,out var queue)||queue.Count==0)return null;
        int position=queue.Dequeue(),version=handVersion;
        return ()=>{if(version==handVersion&&pendingWallDraws.Remove(position))Refresh(DisplayedInfo);};
    }
    public static string SeatOf(int index) {
        var record=GameRecordManager.Instance;
        return record!=null&&record.gameObject.activeSelf&&record.gameRecord!=null
            ? record.indexToPosition.TryGetValue(index,out var seat)?seat:null : TableMirror.Current.SeatOf(index);
    }
    public static int WallOrderIndex(DuocaiInfo info,int position) {
        if(info.wall_layout_version<2)return (position-info.opening+144)%144;
        return (WallRingIndex(position)-WallRingIndex(info.opening)+144)%144;
    }
    private static int WallRingIndex(int position)=>((4-position/36)%4)*36+(position%36/2)*2+(position%2==1?0:1);
    public static RoundIndicatorDisplay FieldState(DuocaiInfo info, string subRule) {
        bool riichi = info?.variant == "riichi" || (string.IsNullOrEmpty(info?.variant) && subRule == "duocai/riichi");
        string status = info == null ? "" : $"第{info.hand_number}副 · {(info.deck == 0 ? "红" : "蓝")}牌组";
        if (riichi)
            return RoundIndicatorDisplay.Riichi(info?.honba ?? 0, info?.riichi_sticks ?? 0, info?.indicators, status: status);
        if (info?.reserves?.Length == 2) status += $"\n待选赖子 红背{info.reserves[1]} · 蓝背{info.reserves[0]}";
        return new RoundIndicatorDisplay(Array.Empty<RoundIndicatorTile>(), status);
    }
    public static int[] CaptureHandBackState(string seat)=>Players?.FirstOrDefault(p=>SeatOf(p.player_index)==seat)?.duocai_hand_backs?.ToArray();
    public static Action CaptureHandBacks(string seat) {
        var info=DisplayedInfo;
        var player=Players?.FirstOrDefault(p=>SeatOf(p.player_index)==seat);
        if(info==null||player?.duocai_hand_backs==null)return null;
        int deck=info.deck,hand=info.hand_number;
        int version=handVersion;
        var backs=(int[])player.duocai_hand_backs.Clone();
        return ()=> {
            if(version==handVersion&&DisplayedInfo?.deck==deck&&DisplayedInfo.hand_number==hand)
                Game3DManager.Instance?.ApplyDuocaiHandBacks(seat,deck,backs);
        };
    }
    public static void Refresh(DuocaiInfo info,PlayerInfo[] players=null) {
        if(info==null||DisplayedInfo==null||info.deck!=DisplayedInfo.deck||info.hand_number!=DisplayedInfo.hand_number) {
            handVersion++;pendingWallDraws.Clear();wallDraws.Clear();
        }
        DisplayedInfo=info;if(players!=null||info==null)Players=players;
        bool isRiichi = info != null && (info.variant == "riichi"
            || (string.IsNullOrEmpty(info.variant) && RuleRegistry.CurrentSubRule == "duocai/riichi"));
        string subRule = isRiichi ? "duocai/riichi" : DuocaiGameState.SubRule;
        int[] indicators = isRiichi && info.indicators != null ? info.indicators : Array.Empty<int>();
        if (lastSheenRiichi != isRiichi || !lastSheenIndicators.SequenceEqual(indicators)) {
            lastSheenRiichi = isRiichi;
            lastSheenIndicators = (int[])indicators.Clone();
            DoraTileSheen.RefreshAll();
        }
        RoundPanel.Instance?.RefreshIndicators(subRule, FieldState(info, subRule));
        var manager=Game3DManager.Instance;if(manager==null)return;
        var host=manager.GetComponent<DuocaiTableOverlay>()??manager.gameObject.AddComponent<DuocaiTableOverlay>();
        host.Dirty=true;
    }
}

public sealed class DuocaiTableOverlay : MonoBehaviour {
    public bool Dirty;
    private bool backsPending;
    private void LateUpdate() {
        var manager=Game3DManager.Instance;if(manager==null)return;
        if(Dirty) {
            manager.RefreshDuocaiWall(DuocaiTableIndicators.DisplayedInfo);
            if(GameCanvas.Instance?.HandCardsContainer!=null)
                foreach(var card in GameCanvas.Instance.HandCardsContainer.GetComponentsInChildren<TileCard>(false))card.RefreshRuleBack();
        }
        if(Dirty||backsPending)backsPending=manager.RefreshDuocaiBacks(DuocaiTableIndicators.DisplayedInfo,DuocaiTableIndicators.Players);
        Dirty=false;
    }
    private void OnDestroy(){if(Game3DManager.Instance!=null)Game3DManager.Instance.RefreshDuocaiWall(null);}
}

public partial class Game3DManager {
    private readonly Dictionary<int,GameObject> duocaiWall=new Dictionary<int,GameObject>();
    private readonly Dictionary<int,(int face,int back,string seat,int stack,int layer,bool pair)> duocaiWallViews=new Dictionary<int,(int,int,string,int,int,bool)>();
    private Transform duocaiWallRoot;
    private string duocaiWallGame;
    private int duocaiWallHand=-1,duocaiWallDeck=-1,duocaiWallLayout;
    internal void ClearDuocaiWall() {
        foreach(var obj in duocaiWall.Values)if(obj!=null) {
            SetWallTileScale(obj.transform,1f);
            MahjongObjectPool.Instance?.Return(-1,obj);
        }
        duocaiWall.Clear();duocaiWallViews.Clear();duocaiWallHand=-1;duocaiWallDeck=-1;duocaiWallGame=null;
    }
    internal void RefreshDuocaiWall(DuocaiInfo info) {
        if(MahjongObjectPool.Instance==null)return;
        string game=GameSession.Current.GamestateId;
        if(info==null) {ClearDuocaiWall();return;}
        if(duocaiWallHand!=info.hand_number||duocaiWallDeck!=info.deck||duocaiWallGame!=game||duocaiWallLayout!=info.wall_layout_version) {
            ClearDuocaiWall();duocaiWallHand=info.hand_number;duocaiWallDeck=info.deck;duocaiWallGame=game;duocaiWallLayout=info.wall_layout_version;
        }
        var visible=info.wall?.Where(v=>!v.removed||DuocaiTableIndicators.WallDrawPending(v.position)).ToArray()??Array.Empty<DuocaiWallTile>();
        var active=new HashSet<int>(visible.Select(v=>v.position));
        foreach(int position in duocaiWall.Keys.Where(k=>!active.Contains(k)).ToArray()) {
            if(duocaiWall[position]!=null) {
                SetWallTileScale(duocaiWall[position].transform,1f);
                MahjongObjectPool.Instance.Return(-1,duocaiWall[position]);
            }
            duocaiWall.Remove(position);duocaiWallViews.Remove(position);
        }
        if(duocaiWallRoot==null){duocaiWallRoot=new GameObject("DuocaiWall").transform;duocaiWallRoot.SetParent(transform,false);}
        var positions=visible.ToDictionary(v=>v.position);
        foreach(var tile in visible) {
            string seat=DuocaiTableIndicators.SeatOf(tile.side);var panel=GetPosPanel(seat);if(panel?.cardsPosition==null||panel.discardsPosition==null)continue;
            bool created=!duocaiWall.TryGetValue(tile.position,out var obj)||obj==null;
            bool known=duocaiWallViews.TryGetValue(tile.position,out var previous);
            int face=tile.tile??0;
            bool pair=tile.dead&&tile.tile.HasValue&&positions.TryGetValue(tile.position^1,out var paired)&&paired.tile.HasValue;
            bool moved=created||!known||previous.seat!=seat||previous.stack!=tile.stack||previous.layer!=tile.layer||previous.pair!=pair;
            bool faceChanged=created||!known||previous.face!=face;
            float stack=info.wall_layout_version>=2?8.5f-tile.stack:tile.stack-8.5f;
            var rotation=RiverTileWorldRotation(seat);
            if(created) {
                obj=MahjongObjectPool.Instance.SpawnPresentationTile(face,WallSlotPosition(seat,stack),rotation);
                if(obj==null)continue;obj.name="DuocaiWall_"+tile.position;TableWorldObjectMount.AttachPreservingWorld(obj.transform,duocaiWallRoot);duocaiWall[tile.position]=obj;
            } else if(faceChanged)MahjongObjectPool.Instance.SetPresentationFace(obj,face);
            var state=MahjongObjectPool.GetTile3D(obj);
            if(moved||faceChanged) {
                state.ResetConcealedState();
                SetWallTileScale(obj.transform,TableWallScale);
                Vector3 position=WallSlotPosition(seat,stack);
                bool upper=info.wall_layout_version>=2?tile.layer==1:tile.layer==0;
                if(pair&&!upper) {
                    GetTileSurface(out Vector3 center,out _);
                    position += (center - position).normalized
                        * (cardHeight * TableWallScale + ScaledTileSurfaceClearance);
                }
                obj.transform.SetPositionAndRotation(position,rotation);
                state.SetConcealedFaceDown(!tile.tile.HasValue);
                obj.transform.position=KeepMovingTileAboveTable(obj.transform,position,obj.transform.rotation);
                var renderer=obj.GetComponentInChildren<Renderer>();
                if (upper && !pair && renderer != null) obj.transform.position += Vector3.up
                    * (renderer.bounds.size.y + ScaledTileSurfaceClearance);
            }
            if(created||!known||previous.back!=tile.back||faceChanged)state.SetRuleBackColor(DuocaiTileVisual.BackColor(tile.back));
            if(moved||faceChanged) {
                state.SetHoverPeekAllowed(false);
                foreach(var collider in obj.GetComponentsInChildren<Collider>())collider.enabled=false;
            }
            duocaiWallViews[tile.position]=(face,tile.back,seat,tile.stack,tile.layer,pair);
        }
    }
    internal void ApplyDuocaiHandBacks(string seat,int deck,int[] backs) {
        var panel=GetPosPanel(seat);if(panel==null)return;
        var cards=panel.cardsPosition?.GetComponentsInChildren<Tile3D>(true)??Array.Empty<Tile3D>();
        bool mapped=backs?.Length==cards.Length;
        var remaining=new int[2];
        if(mapped)foreach(int back in backs)if(back>=0&&back<2)remaining[back]++;
        for(int i=0;i<cards.Length;i++) {
            int id=cards[i].GetTileId();
            if(id>=10)cards[i].SetRuleBackColor(DuocaiTileVisual.BackColor((deck+(DuocaiTiles.UnusualBack(id)?1:0))%2));
            if(mapped&&cards[i].RuleBackColor.HasValue)remaining[DuocaiBackOf(cards[i])]--;
        }
        if(mapped)for(int i=0;i<cards.Length;i++)if(!cards[i].RuleBackColor.HasValue) {
            int back=remaining[backs[i]]>0?backs[i]:remaining[0]>0?0:1;
            cards[i].SetRuleBackColor(DuocaiTileVisual.BackColor(back));remaining[back]--;
        }
        if(panel.ShowCardsPosition!=null)
            foreach(var tile in panel.ShowCardsPosition.GetComponentsInChildren<Tile3D>(false))
                tile.SetRuleBackColor(DuocaiTileVisual.BackColor((deck+(DuocaiTiles.UnusualBack(tile.GetTileId())?1:0))%2));
    }
    private static int DuocaiBackOf(Tile3D tile)=>tile.RuleBackColor.Value.r>tile.RuleBackColor.Value.b?0:1;

    private bool TryRemoveDuocaiHandCards(Transform cards,int count,bool drawn,int tileId,int[] mask,string seat,int[] postBacks) {
        if(!DuocaiTileVisual.TryBack(tileId,out int back)||cards.childCount<count)return false;
        var requested=new List<int>();
        if(count==1&&tileId>=10)requested.Add(back);
        else if(mask!=null)for(int i=0;i+1<mask.Length;i+=2)
            if(mask[i]!=1&&!MeldStackLayout.IsStack(mask[i])&&mask[i+1]>=10) {
                DuocaiTileVisual.TryBack(mask[i+1],out int color);requested.Add(color);
            }
        if(requested.Count!=count&&postBacks?.Length==cards.childCount-count) {
            var removed=new int[2];bool complete=true;
            for(int i=0;i<cards.childCount;i++) {
                var state=MahjongObjectPool.GetTile3D(cards.GetChild(i).gameObject);
                if(state==null||!state.RuleBackColor.HasValue){complete=false;break;}
                removed[DuocaiBackOf(state)]++;
            }
            foreach(int color in postBacks)removed[color]--;
            if(complete&&removed[0]>=0&&removed[1]>=0) {
                requested.Clear();
                for(int color=0;color<2;color++)for(int i=0;i<removed[color];i++)requested.Add(color);
            }
        }
        if(requested.Count!=count)return false;
        var selected=new List<Transform>();
        for(int i=0;i<count;i++) {
            Transform chosen=null;
            if(drawn&&count==1)chosen=cards.GetChild(cards.childCount-1);
            else for(int j=0;j<cards.childCount;j++) {
                var child=cards.GetChild(j);var state=MahjongObjectPool.GetTile3D(child.gameObject);
                if(selected.Contains(child)||state==null||count==1&&state.isRecordDrawSlotPinned)continue;
                if(state.RuleBackColor.HasValue&&DuocaiBackOf(state)==requested[i]){chosen=child;break;}
            }
            if(chosen==null)for(int j=0;j<cards.childCount;j++) {
                var child=cards.GetChild(j);var state=MahjongObjectPool.GetTile3D(child.gameObject);
                if(!selected.Contains(child)&&state!=null&&!state.RuleBackColor.HasValue){chosen=child;break;}
            }
            if(chosen==null)return false;
            selected.Add(chosen);
        }
        foreach(var child in selected) {
            SetLastRemovePos(seat,child.position);
            MahjongObjectPool.Instance.Return(-1,child.gameObject);
        }
        return true;
    }
    internal bool RefreshDuocaiBacks(DuocaiInfo info,PlayerInfo[] players) {
        if(info==null||players==null)return false;
        bool pending=false;
        foreach(var player in players) {
            string seat=DuocaiTableIndicators.SeatOf(player.player_index);var panel=GetPosPanel(seat);if(panel==null)continue;
            if(HasPendingRecordStepAnimations(seat))pending=true;
            else ApplyDuocaiHandBacks(seat,info.deck,player.duocai_hand_backs);
            if(panel.combination3DObjects!=null)for(int i=0;i<panel.combination3DObjects.Length;i++) {
                var group=panel.combination3DObjects[i];if(group==null)continue;
                var tiles=group.GetComponentsInChildren<Tile3D>(false);
                for(int j=0;j<tiles.Length;j++) {
                    int id=tiles[j].GetTileId();
                    if(id>=10)tiles[j].SetRuleBackColor(DuocaiTileVisual.BackColor((info.deck+(DuocaiTiles.UnusualBack(id)?1:0))%2));
                    else if(player.duocai_meld_backs?.Length>i&&player.duocai_meld_backs[i].Length==tiles.Length)
                        tiles[j].SetRuleBackColor(DuocaiTileVisual.BackColor(player.duocai_meld_backs[i][tiles.Length-1-j]));
                }
            }
            var river=panel.discardsPosition?.GetComponentsInChildren<Tile3D>(false)??Array.Empty<Tile3D>();
            foreach(var tile in river)tile.SetRuleBackColor(DuocaiTileVisual.BackColor((info.deck+(DuocaiTiles.UnusualBack(tile.GetTileId())?1:0))%2));
        }
        return pending;
    }
}
