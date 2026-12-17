using System.Collections.Generic;
using UnityEngine;

public partial class Game3DManager {
    [Header("牌与桌布的接触面")]
    [Tooltip("可选：位置是接触面，上方向是法线。留空时自动读取 Desktop 的桌布子网格，不使用旧手牌/弃牌锚点的高度。")]
    [SerializeField] private Transform tileSurfacePlane;
    [Tooltip("没有指定平面时读取桌布网格的这个子网格；默认 0 对应桌布，排除桌框。")]
    [SerializeField, Min(0)] private int tileSurfaceSubMesh;
    [Tooltip("世界单位。保留极小间隙避免数值穿插；牌宽约 12，默认间隙为 0.02。")]
    [SerializeField, Min(0f)] private float tileSurfaceClearance = 0.02f;
    private float ScaledTileSurfaceClearance => TableWorldScaleProfile.Length(tileSurfaceClearance);

    private MeshFilter tileBodyMesh;
    private Bounds tileBodyBounds;
    private Matrix4x4 tileBodyFromRoot;
    private Vector3 tileWorldScale;
    private MeshFilter tableSurfaceMesh;
    private int tableSurfaceLookupFrame = -1;
    private bool placementInitialized;

    private sealed class RevealingHandPlacement {
        public PosPanel3D panel;
        public readonly List<Transform> tiles = new List<Transform>();
        public readonly List<Tile3D> tileStates = new List<Tile3D>();
        public readonly List<uint> leases = new List<uint>();
        public readonly List<Vector3> initialLocalPositions = new List<Vector3>();
        public bool active;
        public bool enteredExpand;
    }
    private readonly List<RevealingHandPlacement> revealingHandPlacements = new List<RevealingHandPlacement>(4);

    private void InitializeTilePlacement() {
        if (placementInitialized) return;
        tileBodyMesh = tile3DPrefab.GetComponent<MeshFilter>() ?? tile3DPrefab.GetComponentInChildren<MeshFilter>(true);
        if (tileBodyMesh == null || tileBodyMesh.sharedMesh == null) {
            Debug.LogError("Game3DManager: 卡牌缺少主体 MeshFilter，无法按模型计算接触位置。", this);
            return;
        }
        tileBodyBounds = tileBodyMesh.sharedMesh.bounds;
        tileBodyFromRoot = tile3DPrefab.transform.worldToLocalMatrix * tileBodyMesh.transform.localToWorldMatrix;
        tileWorldScale = TableWorldScaleProfile.RuntimeAssetScale(tile3DPrefab.transform.lossyScale);
        ResolveTableSurfaceMesh();
        placementInitialized = true;
    }

    private void ResolveTableSurfaceMesh() {
        if (tableSurfaceMesh != null || tableSurfaceLookupFrame == Time.frameCount) return;
        tableSurfaceLookupFrame = Time.frameCount;
        Desktop desktop = Desktop.Instance != null ? Desktop.Instance
            : FindFirstObjectByType<Desktop>(FindObjectsInactive.Include);
        if (desktop != null) tableSurfaceMesh = desktop.GetComponent<MeshFilter>();
    }

    private void GetTileSurface(out Vector3 point, out Vector3 normal) {
        if (tileSurfacePlane != null) {
            point = tileSurfacePlane.position;
            normal = tileSurfacePlane.up;
            return;
        }
        // 桌面可以稍后激活/载入；一次初始化没找到时，不永久锁死在世界零平面。
        ResolveTableSurfaceMesh();
        if (tableSurfaceMesh != null && tableSurfaceMesh.sharedMesh != null && tableSurfaceMesh.sharedMesh.subMeshCount > 0) {
            Mesh mesh = tableSurfaceMesh.sharedMesh;
            int subMesh = Mathf.Clamp(tileSurfaceSubMesh, 0, mesh.subMeshCount - 1);
            Bounds bounds = mesh.GetSubMesh(subMesh).bounds;
            TileSurfacePlacement.PlaneFromSurfaceBounds(bounds, tableSurfaceMesh.transform.localToWorldMatrix, out point, out normal);
            return;
        }
        // 老场景/无桌布验证场景的桌面基准是世界 Y=0；可用上面的显式平面覆盖。
        point = Vector3.zero;
        normal = Vector3.up;
    }

    // Each wall uses the same table-centered radius, tile scale and stack spacing.
    private const float AuthoredTableWallRadius = 120f;
    private float TableWallRadius => TableWorldScaleProfile.Length(AuthoredTableWallRadius);
    private const float TableWallScale = .82f;

    private static bool ValidWallSeats(IDictionary<int, string> seats) {
        if (seats == null || seats.Count != 4) return false;
        var unique = new HashSet<string>();
        for (int seat = 0; seat < 4; seat++) {
            if (!seats.TryGetValue(seat, out string position)
                || (position != "self" && position != "right" && position != "top" && position != "left")
                || !unique.Add(position)) return false;
        }
        return true;
    }

    private Vector3 WallSlotPosition(string seat, float centeredStack) {
        GetTileSurface(out Vector3 tableCenter, out _);
        Vector3 direction = seat == "self" ? RightDirection : seat == "right" ? FrontDirection
            : seat == "top" ? LeftDirection : BackDirection;
        Vector3 outward = Vector3.Cross(Vector3.up, direction);
        return tableCenter + outward * TableWallRadius + direction * (centeredStack * cardWidth * TableWallScale);
    }

    private void SetWallTileScale(Transform tile, float scale) {
        Vector3 parent = tile.parent == null ? Vector3.one : tile.parent.lossyScale;
        tile.localScale = new Vector3(tileWorldScale.x / parent.x, tileWorldScale.y / parent.y,
            tileWorldScale.z / parent.z) * scale;
    }

    private GameObject CreateWallTile(Transform root, string tileName, string seat, Vector3 candidate,
        bool upper, int publicFace) {
        GameObject tile = MahjongObjectPool.Instance.CreatePresentationTile(publicFace == 0 ? 2 : publicFace, root);
        if (tile == null) return null;
        tile.name = tileName;
        SetWallTileScale(tile.transform, TableWallScale);
        Quaternion rotation = RiverTileWorldRotation(seat);
        tile.transform.rotation = rotation;
        Tile3D state = MahjongObjectPool.GetTile3D(tile);
        Card3DHoverManager.Instance?.ResetAndUnregisterCard(tile);
        state.SetConcealedFaceDown(publicFace == 0);
        state.SetHoverPeekAllowed(false);
        foreach (Collider collider in tile.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
        GetTileSurface(out Vector3 plane, out Vector3 normal);
        Matrix4x4 body = Matrix4x4.TRS(Vector3.zero, rotation, tileWorldScale * TableWallScale) * tileBodyFromRoot;
        if (upper) {
            float thickness = TileSurfacePlacement.MaximumProjection(tileBodyBounds, body, normal)
                - TileSurfacePlacement.MinimumProjection(tileBodyBounds, body, normal);
            plane += normal * (thickness + ScaledTileSurfaceClearance);
        }
        tile.transform.position = TileSurfacePlacement.PlaceOnPlane(candidate, tileBodyBounds,
            Matrix4x4.Translate(candidate) * body, plane, normal, ScaledTileSurfaceClearance);
        return tile;
    }

    private Matrix4x4 TileBodyAt(Vector3 rootPosition, Quaternion worldRotation) {
        return Matrix4x4.TRS(rootPosition, worldRotation, tileWorldScale) * tileBodyFromRoot;
    }

    /// <summary>布局锚点只提供沿桌面的槽位置，中心高度由当前模型和最终姿态决定。</summary>
    private Vector3 PlaceTileOnTable(Vector3 candidate, Quaternion worldRotation) {
        InitializeTilePlacement();
        if (!placementInitialized) return candidate;
        GetTileSurface(out Vector3 point, out Vector3 normal);
        return TileSurfacePlacement.PlaceOnPlane(candidate, tileBodyBounds, TileBodyAt(candidate, worldRotation),
            point, normal, ScaledTileSurfaceClearance);
    }

    private Vector3 KeepMovingTileAboveTable(Transform tile, Vector3 candidate, Quaternion worldRotation) {
        if (!placementInitialized) return candidate;
        GetTileSurface(out Vector3 point, out Vector3 normal);
        // 保留完整父级矩阵，不能以 lossyScale 重建带非均匀缩放的层级（会丢失剪切）。
        Transform parent = tile.parent;
        Matrix4x4 rootMatrix = parent == null
            ? Matrix4x4.TRS(candidate, worldRotation, tile.localScale)
            : parent.localToWorldMatrix * Matrix4x4.TRS(parent.InverseTransformPoint(candidate),
                Quaternion.Inverse(parent.rotation) * worldRotation, tile.localScale);
        Matrix4x4 matrix = rootMatrix * tileBodyFromRoot;
        return TileSurfacePlacement.KeepAbovePlane(candidate, tileBodyBounds, matrix, point, normal, ScaledTileSurfaceClearance);
    }

    private void BeginHandSurfacePlacement(PosPanel3D panel) {
        ResetHandSurfacePlacement(panel);
        var placement = new RevealingHandPlacement { panel = panel, active = true };
        for (int i = 0; i < panel.cardsPosition.childCount; i++) {
            Transform tile = panel.cardsPosition.GetChild(i);
            Tile3D state = tile.GetComponent<Tile3D>();
            if (state == null) continue;
            placement.tiles.Add(tile);
            placement.tileStates.Add(state);
            placement.leases.Add(state.PoolLeaseVersion);
            placement.initialLocalPositions.Add(tile.localPosition);
        }
        revealingHandPlacements.Add(placement);
    }

    private void ResetHandSurfacePlacement(PosPanel3D panel) {
        for (int i = revealingHandPlacements.Count - 1; i >= 0; i--) {
            RevealingHandPlacement placement = revealingHandPlacements[i];
            if (placement.panel != panel) continue;
            for (int j = 0; j < placement.tiles.Count; j++) {
                Transform tile = placement.tiles[j];
                Tile3D state = placement.tileStates[j];
                if (tile != null && panel != null && tile.parent == panel.cardsPosition && tile.gameObject.activeSelf
                    && state != null && state.PoolLeaseVersion == placement.leases[j])
                    tile.localPosition = placement.initialLocalPositions[j];
            }
            revealingHandPlacements.RemoveAt(i);
        }
    }

    // Animator 在 Update 后采样，这里仅处理正在倒牌的组。静止牌没有每帧放置开销。
    private void OnTilePlacementLateTick() {
        RefreshPendingMeldSpacing();
        RefreshWashizuPresentation();
        RefreshTileLightingFrame();
        bool anyActive = false;
        foreach (RevealingHandPlacement placement in revealingHandPlacements) {
            if (placement.active) { anyActive = true; break; }
        }
        if (!anyActive) return;
        GetTileSurface(out Vector3 point, out Vector3 normal);
        for (int i = 0; i < revealingHandPlacements.Count; i++) {
            RevealingHandPlacement placement = revealingHandPlacements[i];
            if (!placement.active) continue;
            PosPanel3D panel = placement.panel;
            if (panel == null || panel.cardsPosition == null || panel.handRevealAnimator == null
                || !panel.handRevealAnimator.isActiveAndEnabled) {
                placement.active = false;
                continue;
            }
            Animator anim = panel.handRevealAnimator;
            AnimatorStateInfo state = anim.GetCurrentAnimatorStateInfo(0);
            bool isExpand = state.IsName("Expand");
            bool transitioning = anim.IsInTransition(0);
            if (isExpand || (transitioning && anim.GetNextAnimatorStateInfo(0).IsName("Expand")))
                placement.enteredExpand = true;
            bool canceled = placement.enteredExpand && !isExpand && !transitioning;

            bool hasSupport = false;
            float support = 0f;
            for (int j = 0; j < placement.tiles.Count; j++) {
                Transform tile = placement.tiles[j];
                Tile3D stateForTile = placement.tileStates[j];
                if (!IsCardDrivable(tile, panel.cardsPosition) || stateForTile == null
                    || stateForTile.PoolLeaseVersion != placement.leases[j]) continue;
                // 每帧从无补偿的局部位置重新计算，防止上一帧高度修正被父级旋转累积到水平轴。
                tile.localPosition = placement.initialLocalPositions[j];
                if (!hasSupport) {
                    Matrix4x4 matrix = tile.localToWorldMatrix * tileBodyFromRoot;
                    support = Vector3.Dot(normal, tile.position)
                        - TileSurfacePlacement.MinimumProjection(tileBodyBounds, matrix, normal);
                    hasSupport = true;
                }
                float delta = Vector3.Dot(normal, point) + ScaledTileSurfaceClearance + support - Vector3.Dot(normal, tile.position);
                tile.position += normal * delta;
            }
            // 先投影实际末帧再停止；Animator只写Cube，不会覆盖子牌最终局部位置。
            if (canceled || !hasSupport || (isExpand && state.normalizedTime >= 1f && !transitioning)) placement.active = false;
        }
    }

    private void OnTilePlacementDisabled() {
        ResetTileLightingFrame();
        // 组件被禁用也视为取消倒牌，Animator与补偿一起复位，不能让Cube继续播到错误落点。
        while (revealingHandPlacements.Count > 0) {
            PosPanel3D panel = revealingHandPlacements[revealingHandPlacements.Count - 1].panel;
            if (panel != null && panel.handRevealAnimator != null) ForceHandRevealIdle(panel);
            else revealingHandPlacements.RemoveAt(revealingHandPlacements.Count - 1);
        }
    }

    internal void GetDiceTablePlane(out Vector3 point, out Vector3 normal) {
        InitializeTilePlacement();
        GetTileSurface(out point, out normal);
    }

    internal float SbrWorldWidth(Camera camera, Vector2 screen, float pixels) {
        InitializeTilePlacement();
        GetTileSurface(out Vector3 origin, out Vector3 normal);
        var plane = new Plane(normal, origin);
        var a = camera.ScreenPointToRay(screen);
        var b = camera.ScreenPointToRay(screen + Vector2.right * pixels);
        return plane.Raycast(a, out float da) && plane.Raycast(b, out float db)
            ? Vector3.Distance(a.GetPoint(da), b.GetPoint(db)) : cardWidth;
    }

    internal void PlaceSbrPacket(Transform[] tiles, Camera camera, Vector2 screen, float width, float angle,
            float roll, bool viewerPacket, float stretch) {
        if (!placementInitialized || width <= 0) return;
        Quaternion facing = Quaternion.AngleAxis(angle, Vector3.up);
        Quaternion standing = viewerPacket ? SelfHandStandingRotation() : Quaternion.identity;
        Quaternion rotation = facing * Quaternion.Euler(-90f * roll, 0, 0) * standing;
        GetTileSurface(out Vector3 origin, out Vector3 normal);
        Matrix4x4 baseBody = TileBodyAt(Vector3.zero, Quaternion.identity);
        float nativeWidth = TileSurfacePlacement.MaximumProjection(tileBodyBounds, baseBody, Vector3.right)
            - TileSurfacePlacement.MinimumProjection(tileBodyBounds, baseBody, Vector3.right);
        if (nativeWidth <= .001f) return;
        float scale = width / nativeWidth;
        Vector3 dimensions = Vector3.Scale(tileWorldScale * scale, new Vector3(stretch, .957f, .64f));
        Matrix4x4 body = Matrix4x4.TRS(Vector3.zero, rotation, dimensions) * tileBodyFromRoot;
        Vector3 foldOffset = Vector3.zero;
        if (roll < 1f) {
            Quaternion flat = facing * Quaternion.Euler(-90f, 0f, 0f) * standing;
            Quaternion halfFold = facing * Quaternion.Euler(-45f, 0f, 0f) * standing;
            var midway = Matrix4x4.TRS(Vector3.zero, halfFold, dimensions) * tileBodyFromRoot;
            var flatBody = Matrix4x4.TRS(Vector3.zero, flat, dimensions) * tileBodyFromRoot;
            Vector3 up = midway.transpose.MultiplyVector(normal).normalized;
            Vector3 hinge = tileBodyBounds.center;
            for (int axis = 0; axis < 3; axis++)
                if (Mathf.Abs(up[axis]) > .0001f) hinge[axis] -= Mathf.Sign(up[axis]) * tileBodyBounds.extents[axis];
            foldOffset = flatBody.MultiplyPoint3x4(hinge) - body.MultiplyPoint3x4(hinge);
            body = flatBody;
        }
        float halfHeight = (TileSurfacePlacement.MaximumProjection(tileBodyBounds, body, normal)
            - TileSurfacePlacement.MinimumProjection(tileBodyBounds, body, normal)) * .5f;
        Ray ray = camera.ScreenPointToRay(screen);
        if (!new Plane(normal, origin + normal * (halfHeight + ScaledTileSurfaceClearance)).Raycast(ray, out float distance)) return;
        Vector3 center = ray.GetPoint(distance) - body.MultiplyPoint3x4(tileBodyBounds.center);
        // 按当前翻倒姿态检查牌底，保留绕牌边转动产生的离桌高度。
        Vector3 pivot = center + foldOffset;
        var currentBody = Matrix4x4.TRS(pivot, rotation, dimensions) * tileBodyFromRoot;
        pivot = TileSurfacePlacement.KeepAbovePlane(pivot, tileBodyBounds, currentBody, origin, normal, ScaledTileSurfaceClearance);
        Vector3 across = facing * Vector3.right * (width * stretch * 1.025f);
        for (int i = 0; i < tiles.Length; i++) {
            if (!tiles[i]) continue;
            Vector3 parent = tiles[i].parent.lossyScale;
            tiles[i].localScale = new Vector3(dimensions.x / parent.x, dimensions.y / parent.y, dimensions.z / parent.z);
            tiles[i].SetPositionAndRotation(pivot + (i - (tiles.Length - 1) * .5f) * across, rotation);
        }
    }
}
