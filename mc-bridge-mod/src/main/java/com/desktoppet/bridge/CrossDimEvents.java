package com.desktoppet.bridge;

import net.minecraft.server.MinecraftServer;
import net.minecraft.server.level.ServerLevel;
import net.minecraft.server.level.ServerPlayer;
import net.minecraft.world.effect.MobEffectInstance;
import net.minecraft.world.effect.MobEffects;
import net.minecraft.world.entity.Entity;
import net.minecraft.world.entity.ai.goal.AvoidEntityGoal;
import net.minecraft.world.entity.item.ItemEntity;
import net.minecraft.world.entity.monster.Creeper;
import net.minecraft.world.entity.player.Player;
import net.minecraft.world.phys.AABB;
import net.minecraft.world.phys.Vec3;
import net.minecraftforge.event.TickEvent;
import net.minecraftforge.event.entity.EntityJoinLevelEvent;
import net.minecraftforge.event.entity.living.LivingDeathEvent;
import net.minecraftforge.event.entity.player.AdvancementEvent;
import net.minecraftforge.event.entity.player.EntityItemPickupEvent;
import net.minecraftforge.event.entity.player.PlayerContainerEvent;
import net.minecraftforge.event.entity.player.PlayerEvent;
import net.minecraftforge.eventbus.api.SubscribeEvent;

import java.util.List;

/**
 * 跨次元Buff与旅行酒狐双轨足迹事件监听。
 */
public final class CrossDimEvents {
    private CrossDimEvents() {}

    /**
     * 女仆的祝福：苦力怕像躲避猫/女仆一样躲开持有该Buff的玩家。
     */
    @SubscribeEvent
    public static void onEntityJoinLevel(EntityJoinLevelEvent event) {
        if (event.getLevel().isClientSide()) return;
        Entity entity = event.getEntity();
        if (entity instanceof Creeper creeper) {
            creeper.goalSelector.addGoal(1, new AvoidEntityGoal<>(
                    creeper,
                    Player.class,
                    8.0F,
                    1.0D,
                    1.3D,
                    player -> player.hasEffect(DesktopPetBridgeMod.MAID_BLESSING.get())
            ));
        } else if (entity instanceof ItemEntity itemEntity) {
            if (MaidInventorySealManager.handleDroppedItemJoin(itemEntity)) {
                event.setCanceled(true);
            }
        } else if (MaidReflectionHelper.isMaid(entity)) {
            MaidInventorySealManager.onMaidLoaded(entity);
        }
    }

    @SubscribeEvent
    public static void onItemPickup(EntityItemPickupEvent event) {
        if (!(event.getEntity() instanceof ServerPlayer player)) return;
        if (MaidInventorySealManager.handleItemPickup(player, event.getItem())) {
            event.setCanceled(true);
        }
    }

    @SubscribeEvent
    public static void onContainerOpen(PlayerContainerEvent.Open event) {
        if (!(event.getEntity() instanceof ServerPlayer player)) return;
        MaidInventorySealManager.handleContainerOpen(player, event.getContainer());
    }

    @SubscribeEvent
    public static void onContainerClose(PlayerContainerEvent.Close event) {
        if (!(event.getEntity() instanceof ServerPlayer player)) return;
        MinecraftServer server = player.getServer();
        if (server != null && !MaidSealSavedData.get(server).isUnlocked(player.getUUID())) {
            MaidInventorySealManager.reclaimFromPlayer(player, true);
        }
    }

    @SubscribeEvent
    public static void onAdvancementEarn(AdvancementEvent.AdvancementEarnEvent event) {
        if (!(event.getEntity() instanceof ServerPlayer player)) return;
        if (MaidInventorySealManager.isUnlockAdvancement(event.getAdvancement().getId())) {
            MaidInventorySealManager.unlockPlayer(player, true);
        }
    }

    /**
     * 归心似箭：面朝家里（绑定女仆坐标）方向奔跑时获得移速与跳跃加成。
     * 同时对未解封玩家每 5 秒（100 ticks）做一次轻量兜底回收。
     */
    @SubscribeEvent
    public static void onPlayerTick(TickEvent.PlayerTickEvent event) {
        if (event.phase != TickEvent.Phase.END) return;
        if (!(event.player instanceof ServerPlayer player)) return;
        if (player.tickCount % 100 == 0) {
            MinecraftServer server = player.getServer();
            if (server != null && !MaidSealSavedData.get(server).isUnlocked(player.getUUID())) {
                MaidInventorySealManager.reclaimFromPlayer(player, true);
            }
        }
        if (player.tickCount % 4 != 0) return;
        if (!player.hasEffect(DesktopPetBridgeMod.HOMEWARD_BOUND.get())) return;

        CrossDimDiaryStorage.HomePos home = CrossDimDiaryStorage.getHomePos();
        if (home == null) return;
        String currentDim = player.level().dimension().location().toString();
        if (!currentDim.equalsIgnoreCase(home.dimension())) return;

        double dx = home.x() - player.getX();
        double dz = home.z() - player.getZ();
        double distSq = dx * dx + dz * dz;
        if (distSq < 36.0) return; // 离家 6 格以内不触发

        double dist = Math.sqrt(distSq);
        double dirX = dx / dist;
        double dirZ = dz / dist;

        Vec3 look = player.getLookAngle();
        double lookLen = Math.hypot(look.x, look.z);
        if (lookLen < 0.001) return;
        double dot = (look.x / lookLen) * dirX + (look.z / lookLen) * dirZ;

        Vec3 vel = player.getDeltaMovement();
        boolean moving = player.isSprinting() || (vel.x * vel.x + vel.z * vel.z) > 0.006;

        if (dot > 0.65 && moving) {
            player.addEffect(new MobEffectInstance(MobEffects.MOVEMENT_SPEED, 25, 1, true, false, false));
            player.addEffect(new MobEffectInstance(MobEffects.JUMP, 25, 0, true, false, false));
        }
    }

    /**
     * 玩家进服：发放桌面攒下的离线祝福并弹出跨次元迎回台词。
     */
    @SubscribeEvent
    public static void onPlayerLoggedIn(PlayerEvent.PlayerLoggedInEvent event) {
        if (event.getEntity() instanceof ServerPlayer player) {
            CrossDimDiaryStorage.consumePendingForPlayer(player);
            CrossDimLetterStorage.deliverPendingToPlayer(player);
            if (MaidInventorySealManager.isPlayerUnlocked(player)) {
                MinecraftServer server = player.getServer();
                if (server != null && MaidSealSavedData.get(server).hasVaultItems(player.getUUID())) {
                    MaidInventorySealManager.claimVault(player, true);
                }
            }
        }
    }

    /**
     * 跨维度足迹记录（兼顾宅家留守与同行出游双轨）。
     */
    @SubscribeEvent
    public static void onPlayerChangedDimension(PlayerEvent.PlayerChangedDimensionEvent event) {
        if (!(event.getEntity() instanceof ServerPlayer player)) return;
        String dim = event.getTo().location().toString();
        String dimLabel;
        if ("minecraft:the_nether".equals(dim)) {
            dimLabel = "下界";
        } else if ("minecraft:the_end".equals(dim)) {
            dimLabel = "末地";
        } else {
            return;
        }

        boolean maidNearby = hasMaidNearby(player, 16.0);
        if (maidNearby) {
            CrossDimDiaryStorage.appendFootprint("outing", "和女仆一起踏入了" + dimLabel + "探险");
        } else {
            CrossDimDiaryStorage.appendFootprint("home", "独自前往" + dimLabel + "探险，女仆在家里留守等你");
        }
    }

    /**
     * 玩家阵亡足迹记录。
     */
    @SubscribeEvent
    public static void onLivingDeath(LivingDeathEvent event) {
        if (!(event.getEntity() instanceof ServerPlayer player)) return;
        CrossDimDiaryStorage.appendFootprint("home", "在冒险中不小心阵亡了");
    }

    private static boolean hasMaidNearby(ServerPlayer player, double radius) {
        if (!(player.level() instanceof ServerLevel level)) return false;
        AABB box = player.getBoundingBox().inflate(radius);
        List<Entity> entities = level.getEntities(player, box, MaidReflectionHelper::isMaid);
        return !entities.isEmpty();
    }
}
