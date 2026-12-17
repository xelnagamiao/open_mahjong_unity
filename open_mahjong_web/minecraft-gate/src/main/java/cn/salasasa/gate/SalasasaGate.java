package cn.salasasa.gate;

import com.mojang.authlib.GameProfile;
import java.util.HashMap;
import java.util.IdentityHashMap;
import java.util.Map;
import net.fabricmc.fabric.api.networking.v1.PayloadTypeRegistry;
import net.fabricmc.fabric.api.networking.v1.ServerConfigurationNetworking;
import java.util.List;
import java.util.UUID;
import java.util.function.Consumer;
import net.fabricmc.api.DedicatedServerModInitializer;
import net.fabricmc.fabric.api.event.lifecycle.v1.ServerTickEvents;
import net.fabricmc.fabric.api.event.lifecycle.v1.ServerLifecycleEvents;
import net.fabricmc.fabric.api.networking.v1.ServerConfigurationConnectionEvents;
import net.minecraft.network.chat.Component;
import net.minecraft.network.protocol.Packet;
import net.minecraft.server.MinecraftServer;
import net.minecraft.server.level.ServerPlayer;
import net.minecraft.server.network.ConfigurationTask;
import net.minecraft.server.network.ServerConfigurationPacketListenerImpl;
import org.slf4j.Logger;
import org.slf4j.LoggerFactory;

public final class SalasasaGate implements DedicatedServerModInitializer {
    private static final Logger LOG = LoggerFactory.getLogger("salasasa-gate");
    private static final String HOME = "mc.salasasa.cn";
    // Access only from the server thread. A reconnect creates a different handler.
    private final Map<ServerConfigurationPacketListenerImpl, Permit> sessions = new IdentityHashMap<>();
    private GateApi api;
    private int ticks;
    private boolean pending;
    private boolean unavailable;

    @Override public void onInitializeServer() {
        api = GateApi.configured();
        PayloadTypeRegistry.configurationS2C().register(GatePackets.Prompt.TYPE, GatePackets.Prompt.CODEC);
        PayloadTypeRegistry.configurationC2S().register(GatePackets.Recheck.TYPE, GatePackets.Recheck.CODEC);
        ServerConfigurationNetworking.registerGlobalReceiver(GatePackets.Recheck.TYPE, (packet, context) -> {
            var handler = context.networkHandler();
            context.server().execute(() -> {
                Permit permit = sessions.get(handler);
                if (permit != null) permit.check();
            });
        });
        ServerConfigurationConnectionEvents.DISCONNECT.register((handler, server) ->
                server.execute(() -> sessions.remove(handler)));
        ServerLifecycleEvents.SERVER_STOPPED.register(server -> sessions.clear());
        ServerConfigurationConnectionEvents.BEFORE_CONFIGURE.register((handler, server) ->
            handler.addTask(new Permit(handler, server)));
        ServerTickEvents.END_SERVER_TICK.register(this::tick);
        LOG.info("Salasasa Gate enabled for authenticated Java profiles");
    }

    private void tick(MinecraftServer server) {
        if (ticks++ % 20 != 0) return;
        for (Permit permit : List.copyOf(sessions.values())) permit.maintain();
        if ((ticks - 1) % 600 != 0 || pending || !server.usesAuthentication()) return;
        var snapshot = new HashMap<UUID, ServerPlayer>();
        for (var player : server.getPlayerList().getPlayers()) snapshot.put(player.getUUID(), player);
        pending = true;
        api.heartbeat(List.copyOf(snapshot.keySet())).whenComplete((revoked, error) -> server.execute(() -> {
            pending = false;
            if (error != null) {
                if (!unavailable) LOG.warn("Gate heartbeat failed; existing connections retained");
                unavailable = true;
                return;
            }
            if (unavailable) LOG.info("Gate heartbeat recovered");
            unavailable = false;
            revoked.forEach((id, reason) -> {
                var player = snapshot.get(id);
                // An answer for an old session must never kick the same player's new session.
                if (player != null && server.getPlayerList().getPlayer(id) == player)
                    player.connection.disconnect(message(new GateApi.Decision(reason)));
            });
        }));
    }

    static Component message(GateApi.Decision result) {
        String text = switch (result.state()) {
            case BIND -> "请更新 Salasasa for Minecraft，在游戏内登录或注册。";
            case NOT_REGISTERED -> "QQ 号尚未登记官服资格。\n请加入玩家群 1136412504，联系管理员登记后重新连接。";
            case QQ_REQUIRED -> "请先在「我的账号」绑定 QQ 号，再向群管理员申请登记。";
            case BANNED -> "官服资格已被封禁。\n如需申诉，请联系玩家群 1136412504 的管理员。";
            case PLATFORM_RESTRICTED -> "Salasasa 账号目前无法进服。\n请登录主站查看账号状态或联系平台管理员。";
            case REVOKED -> "官服资格已失效，请在「我的账号」核对绑定和登记状态。";
            case UNAVAILABLE -> "官服验证服务暂时不可用，请稍后重新连接。";
            default -> throw new IllegalArgumentException("Not a rejection");
        };
        return Component.literal(text + "\n" + HOME);
    }

    private final class Permit implements ConfigurationTask {
        private static final Type TYPE = new Type("salasasa_gate:permit");
        private final ServerConfigurationPacketListenerImpl handler;
        private final MinecraftServer server;
        Permit(ServerConfigurationPacketListenerImpl handler, MinecraftServer server) {
            this.handler = handler;
            this.server = server;
        }
        @Override public Type type() { return TYPE; }
        private boolean busy;
        private boolean retry;
        private long next;
        private long deadline;
        @Override public void start(Consumer<Packet<?>> sender) {
            server.execute(this::begin);
        }
        private void begin() {
            GameProfile profile = handler.getOwner();
            if (!handler.isAcceptingMessages()) return;
            if (!server.usesAuthentication() || profile == null || profile.getId() == null) {
                handler.disconnect(Component.literal("官服需要正版 Java 版身份验证，请联系服主检查正版认证。"));
                return;
            }
            sessions.put(handler, this);
            deadline = System.nanoTime() + 900_000_000_000L;
            check();
        }

        private boolean current() {
            return sessions.get(handler) == this && handler.isAcceptingMessages();
        }

        void maintain() {
            if (!current()) {
                sessions.remove(handler, this);
            } else if (System.nanoTime() - deadline >= 0) {
                sessions.remove(handler);
                handler.disconnect(Component.literal("登录等待已超时，请重新连接 mc.salasasa.cn。"));
            } else if (retry) check();
        }

        void check() {
            if (!current() || busy) return;
            // Coalesce repeated clicks without leaving a legitimate client waiting.
            retry = next != 0 && System.nanoTime() - next < 0;
            if (retry) return;
            busy = true;
            next = System.nanoTime() + 1_000_000_000L;
            GameProfile profile = handler.getOwner();
            api.join(profile.getId(), profile.getName()).whenComplete((answer, error) ->
                server.execute(() -> {
                    if (!current()) return;
                    busy = false;
                    var result = error == null && answer != null ? answer
                            : new GateApi.Decision(GateApi.State.UNAVAILABLE);
                    if (result.state() == GateApi.State.ALLOW) {
                        sessions.remove(handler);
                        handler.completeTask(TYPE);
                    } else if (ServerConfigurationNetworking.canSend(handler, GatePackets.Prompt.TYPE)) {
                        ServerConfigurationNetworking.send(handler, new GatePackets.Prompt(
                                profile.getId(), result.state().name(), result.code()));
                    } else {
                        sessions.remove(handler);
                        handler.disconnect(message(result));
                    }
                }));
        }
    }
}
