package cn.salasasa.gate;

import java.util.UUID;
import net.minecraft.network.FriendlyByteBuf;
import net.minecraft.network.codec.StreamCodec;
import net.minecraft.network.protocol.common.custom.CustomPacketPayload;
import net.minecraft.resources.ResourceLocation;

// Configuration protocol v1. Account credentials and Salasasa tokens never cross this channel.
final class GatePackets {
    record Prompt(UUID player, String state, String code) implements CustomPacketPayload {
        static final Type<Prompt> TYPE = new Type<>(ResourceLocation.fromNamespaceAndPath("salasasa_gate", "prompt_v1"));
        static final StreamCodec<FriendlyByteBuf, Prompt> CODEC = StreamCodec.of(
                (b,p) -> b.writeUUID(p.player).writeUtf(p.state, 32).writeUtf(p.code, 12),
                b -> new Prompt(b.readUUID(), b.readUtf(32), b.readUtf(12)));
        @Override public Type<Prompt> type() { return TYPE; }
        @Override public String toString() { return "Gate prompt " + state; }
    }

    record Recheck() implements CustomPacketPayload {
        static final Type<Recheck> TYPE = new Type<>(ResourceLocation.fromNamespaceAndPath("salasasa_gate", "recheck_v1"));
        static final StreamCodec<FriendlyByteBuf, Recheck> CODEC = StreamCodec.unit(new Recheck());
        @Override public Type<Recheck> type() { return TYPE; }
    }
}
