package com.desktoppet.bridge;

import net.minecraft.core.BlockPos;
import net.minecraft.network.FriendlyByteBuf;
import net.minecraft.server.level.ServerPlayer;
import net.minecraft.world.level.block.entity.BlockEntity;
import net.minecraftforge.network.NetworkEvent;

import java.util.function.Supplier;

public record TransferSnacksPacket(BlockPos pos) {
    public static void encode(TransferSnacksPacket pkt, FriendlyByteBuf buf) {
        buf.writeBlockPos(pkt.pos);
    }

    public static TransferSnacksPacket decode(FriendlyByteBuf buf) {
        return new TransferSnacksPacket(buf.readBlockPos());
    }

    public static void handle(TransferSnacksPacket pkt, Supplier<NetworkEvent.Context> ctxSupplier) {
        NetworkEvent.Context ctx = ctxSupplier.get();
        ctx.enqueueWork(() -> {
            ServerPlayer player = ctx.getSender();
            if (player == null) return;
            if (player.distanceToSqr(pkt.pos.getX() + 0.5, pkt.pos.getY() + 0.5, pkt.pos.getZ() + 0.5) > 64.0) {
                return;
            }
            BlockEntity be = player.level().getBlockEntity(pkt.pos);
            if (be instanceof SnackBoxBlockEntity snackBox) {
                snackBox.transferFoodToDesktop(player);
            }
        });
        ctx.setPacketHandled(true);
    }
}
