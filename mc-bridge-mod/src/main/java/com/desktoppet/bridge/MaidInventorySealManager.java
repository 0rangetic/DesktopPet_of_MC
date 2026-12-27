package com.desktoppet.bridge;

import com.mojang.datafixers.util.Pair;
import net.minecraft.advancements.Advancement;
import net.minecraft.nbt.CompoundTag;
import net.minecraft.nbt.ListTag;
import net.minecraft.nbt.Tag;
import net.minecraft.network.chat.Component;
import net.minecraft.resources.ResourceLocation;
import net.minecraft.server.MinecraftServer;
import net.minecraft.server.level.ServerLevel;
import net.minecraft.server.level.ServerPlayer;
import net.minecraft.world.entity.Entity;
import net.minecraft.world.entity.EquipmentSlot;
import net.minecraft.world.entity.LivingEntity;
import net.minecraft.world.entity.item.ItemEntity;
import net.minecraft.world.entity.player.Inventory;
import net.minecraft.world.entity.player.Player;
import net.minecraft.world.inventory.AbstractContainerMenu;
import net.minecraft.world.inventory.Slot;
import net.minecraft.world.item.ItemStack;
import net.minecraftforge.items.IItemHandler;
import net.minecraftforge.items.IItemHandlerModifiable;
import net.minecraftforge.items.ItemHandlerHelper;

import javax.annotation.Nullable;
import java.util.ArrayList;
import java.util.HashMap;
import java.util.List;
import java.util.Map;
import java.util.Optional;
import java.util.UUID;

/**
 * 跨次元魂符「新手期行李封印」核心管理器。
 * 职责：双成就永久解封判定、物品/女仆NBT打标与剥离、GUI槽位代理、
 * 异常掉落/背包回收、幂等暂存返还与延迟补解封。
 */
public final class MaidInventorySealManager {
    public static final String TAG_SEAL = "DeskCraftSeal";
    public static final String TAG_SEAL_OWNER = "owner";
    public static final String TAG_SEAL_MAID = "maid";

    public static final String ENTITY_TAG_SEAL_OWNER = "DeskCraftSealOwner";
    public static final String ENTITY_TAG_SEAL_MAID_ID = "DeskCraftSealMaidId";

    public static final ResourceLocation ADV_INTO_FIRE = new ResourceLocation("minecraft", "nether/obtain_blaze_rod");
    public static final ResourceLocation ADV_SPAWN_MAID = new ResourceLocation("touhou_little_maid", "base/spawn_maid");

    private static final long RECLAIM_NOTIFY_COOLDOWN_MS = 2000L;
    private static final Map<UUID, Long> LAST_RECLAIM_NOTIFY = new HashMap<>();

    private MaidInventorySealManager() {}

    public static boolean isUnlockAdvancement(ResourceLocation id) {
        return ADV_INTO_FIRE.equals(id) || ADV_SPAWN_MAID.equals(id);
    }

    public static boolean isSealedItem(@Nullable ItemStack stack) {
        return stack != null && !stack.isEmpty() && stack.hasTag()
                && stack.getTag().contains(TAG_SEAL, Tag.TAG_COMPOUND);
    }

    @Nullable
    public static UUID getSealOwner(@Nullable ItemStack stack) {
        if (!isSealedItem(stack)) return null;
        String raw = stack.getTag().getCompound(TAG_SEAL).getString(TAG_SEAL_OWNER);
        if (raw == null || raw.isBlank()) return null;
        try {
            return UUID.fromString(raw);
        } catch (IllegalArgumentException e) {
            return null;
        }
    }

    public static String getSealMaidId(@Nullable ItemStack stack) {
        if (!isSealedItem(stack)) return "";
        return stack.getTag().getCompound(TAG_SEAL).getString(TAG_SEAL_MAID);
    }

    public static boolean stripSeal(@Nullable ItemStack stack) {
        if (!isSealedItem(stack)) return false;
        CompoundTag tag = stack.getTag();
        tag.remove(TAG_SEAL);
        if (tag.isEmpty()) {
            stack.setTag(null);
        }
        return true;
    }

    public static boolean isSealedMaid(@Nullable Entity maid) {
        if (!MaidReflectionHelper.isMaid(maid)) return false;
        CompoundTag pd = maid.getPersistentData();
        return pd.contains(ENTITY_TAG_SEAL_OWNER, Tag.TAG_STRING)
                && !pd.getString(ENTITY_TAG_SEAL_OWNER).isBlank();
    }

    @Nullable
    public static UUID getSealedMaidOwner(@Nullable Entity maid) {
        if (!isSealedMaid(maid)) return null;
        try {
            return UUID.fromString(maid.getPersistentData().getString(ENTITY_TAG_SEAL_OWNER));
        } catch (IllegalArgumentException e) {
            return null;
        }
    }

    public static String getSealedMaidId(@Nullable Entity maid) {
        if (!isSealedMaid(maid)) return "";
        return maid.getPersistentData().getString(ENTITY_TAG_SEAL_MAID_ID);
    }

    /**
     * 检查玩家是否已永久解封；若尚未记录但已达成任一成就，则立即永久解封。
     */
    public static boolean isPlayerUnlocked(@Nullable ServerPlayer player) {
        if (player == null) return false;
        MinecraftServer server = player.getServer();
        if (server == null) return false;
        MaidSealSavedData data = MaidSealSavedData.get(server);
        if (data.isUnlocked(player.getUUID())) {
            return true;
        }
        if (hasAnyUnlockAdvancement(player)) {
            unlockPlayer(player, true);
            return true;
        }
        return false;
    }

    private static boolean hasAnyUnlockAdvancement(ServerPlayer player) {
        MinecraftServer server = player.getServer();
        if (server == null) return false;
        return isAdvancementDone(server, player, ADV_INTO_FIRE)
                || isAdvancementDone(server, player, ADV_SPAWN_MAID);
    }

    private static boolean isAdvancementDone(MinecraftServer server, ServerPlayer player, ResourceLocation id) {
        Advancement adv = server.getAdvancements().getAdvancement(id);
        return adv != null && player.getAdvancements().getOrStartProgress(adv).isDone();
    }

    /**
     * 在魂符转入前给 MaidInfo NBT 内所有非空老档物品打上封印标记，并写入女仆 ForgeData。
     */
    public static void sealMaidInfoNbt(CompoundTag maidInfo, UUID ownerUuid) {
        if (maidInfo == null || ownerUuid == null) return;
        String sealMaidId = UUID.randomUUID().toString();
        String ownerStr = ownerUuid.toString();

        CompoundTag forgeData = maidInfo.contains("ForgeData", Tag.TAG_COMPOUND)
                ? maidInfo.getCompound("ForgeData")
                : new CompoundTag();
        forgeData.putString(ENTITY_TAG_SEAL_OWNER, ownerStr);
        forgeData.putString(ENTITY_TAG_SEAL_MAID_ID, sealMaidId);
        maidInfo.put("ForgeData", forgeData);

        sealItemListNbt(maidInfo.getList("ArmorItems", Tag.TAG_COMPOUND), ownerStr, sealMaidId);
        sealItemListNbt(maidInfo.getList("HandItems", Tag.TAG_COMPOUND), ownerStr, sealMaidId);
        sealInvCompoundNbt(maidInfo, "MaidBaubleInventory", ownerStr, sealMaidId);
        sealInvCompoundNbt(maidInfo, "MaidInventory", ownerStr, sealMaidId);
        sealInvCompoundNbt(maidInfo, "MaidHideInventory", ownerStr, sealMaidId);
        sealInvCompoundNbt(maidInfo, "MaidTaskInventory", ownerStr, sealMaidId);
        if (maidInfo.contains("MaidBackpackData")) {
            sealRecursiveItemsNbt(maidInfo.get("MaidBackpackData"), ownerStr, sealMaidId);
        }
    }

    private static void sealInvCompoundNbt(CompoundTag maidInfo, String key, String ownerStr, String sealMaidId) {
        if (!maidInfo.contains(key, Tag.TAG_COMPOUND)) return;
        CompoundTag inv = maidInfo.getCompound(key);
        if (inv.contains("Items", Tag.TAG_LIST)) {
            sealItemListNbt(inv.getList("Items", Tag.TAG_COMPOUND), ownerStr, sealMaidId);
        }
    }

    private static void sealItemListNbt(ListTag list, String ownerStr, String sealMaidId) {
        if (list == null) return;
        for (int i = 0; i < list.size(); i++) {
            CompoundTag itemTag = list.getCompound(i);
            stampSealOnItemNbt(itemTag, ownerStr, sealMaidId);
        }
    }

    private static void sealRecursiveItemsNbt(Tag tag, String ownerStr, String sealMaidId) {
        if (tag instanceof CompoundTag compound) {
            for (String key : compound.getAllKeys()) {
                Tag child = compound.get(key);
                if ("Items".equals(key) && child instanceof ListTag list) {
                    for (int i = 0; i < list.size(); i++) {
                        Tag el = list.get(i);
                        if (el instanceof CompoundTag itemTag) {
                            stampSealOnItemNbt(itemTag, ownerStr, sealMaidId);
                        }
                    }
                } else if (child != null) {
                    sealRecursiveItemsNbt(child, ownerStr, sealMaidId);
                }
            }
        } else if (tag instanceof ListTag list) {
            for (int i = 0; i < list.size(); i++) {
                sealRecursiveItemsNbt(list.get(i), ownerStr, sealMaidId);
            }
        }
    }

    private static void stampSealOnItemNbt(CompoundTag itemTag, String ownerStr, String sealMaidId) {
        if (itemTag == null || itemTag.isEmpty()) return;
        String id = itemTag.getString("id");
        if (id.isEmpty() || "minecraft:air".equals(id)) return;

        CompoundTag subTag = itemTag.contains("tag", Tag.TAG_COMPOUND)
                ? itemTag.getCompound("tag")
                : new CompoundTag();
        CompoundTag sealTag = new CompoundTag();
        sealTag.putString(TAG_SEAL_OWNER, ownerStr);
        sealTag.putString(TAG_SEAL_MAID, sealMaidId);
        subTag.put(TAG_SEAL, sealTag);
        itemTag.put("tag", subTag);
    }

    /**
     * 永久解封玩家：写入 SavedData、解封所有已加载女仆、剥离玩家身上封印标签、返还暂存区物品。
     */
    public static void unlockPlayer(ServerPlayer player, boolean announce) {
        if (player == null) return;
        MinecraftServer server = player.getServer();
        if (server == null) return;
        MaidSealSavedData data = MaidSealSavedData.get(server);
        boolean newlyUnlocked = data.markUnlocked(player.getUUID());
        UUID playerUuid = player.getUUID();

        int unsealedMaids = 0;
        for (ServerLevel level : server.getAllLevels()) {
            for (Entity entity : level.getAllEntities()) {
                if (isSealedMaid(entity) && playerUuid.equals(getSealedMaidOwner(entity))) {
                    if (unsealMaidEntity(entity)) {
                        unsealedMaids++;
                    }
                }
            }
        }

        // 顺手剥离玩家背包/光标中可能残留的该玩家封印物品
        boolean strippedAny = stripSealedItemsFromPlayer(player, playerUuid);
        if (strippedAny) {
            player.inventoryMenu.broadcastChanges();
        }

        int claimed = 0;
        if (data.hasVaultItems(playerUuid)) {
            claimed = claimVault(player, false);
        }

        if (announce && (newlyUnlocked || unsealedMaids > 0)) {
            player.sendSystemMessage(Component.translatable("message.desktoppet_bridge.seal_unlocked"));
            if (claimed > 0) {
                player.sendSystemMessage(Component.translatable("message.desktoppet_bridge.vault_claimed", claimed));
            }
        }
    }

    private static boolean stripSealedItemsFromPlayer(ServerPlayer player, UUID targetOwner) {
        boolean changed = false;
        Inventory inv = player.getInventory();
        for (int i = 0; i < inv.getContainerSize(); i++) {
            ItemStack stack = inv.getItem(i);
            if (isSealedItem(stack) && targetOwner.equals(getSealOwner(stack))) {
                if (stripSeal(stack)) {
                    inv.setChanged();
                    changed = true;
                }
            }
        }
        ItemStack carried = player.containerMenu.getCarried();
        if (isSealedItem(carried) && targetOwner.equals(getSealOwner(carried))) {
            if (stripSeal(carried)) {
                changed = true;
            }
        }
        return changed;
    }

    /**
     * 解封单个女仆实体及其所有装备/饰品/背包槽位。
     */
    public static boolean unsealMaidEntity(Entity maid) {
        if (!MaidReflectionHelper.isMaid(maid)) return false;
        boolean changed = false;
        CompoundTag pd = maid.getPersistentData();
        if (pd.contains(ENTITY_TAG_SEAL_OWNER)) {
            pd.remove(ENTITY_TAG_SEAL_OWNER);
            changed = true;
        }
        if (pd.contains(ENTITY_TAG_SEAL_MAID_ID)) {
            pd.remove(ENTITY_TAG_SEAL_MAID_ID);
            changed = true;
        }

        if (maid instanceof LivingEntity living) {
            for (EquipmentSlot slot : EquipmentSlot.values()) {
                ItemStack stack = living.getItemBySlot(slot);
                if (stripSeal(stack)) {
                    living.setItemSlot(slot, stack);
                    changed = true;
                }
            }
        }

        for (IItemHandlerModifiable handler : MaidReflectionHelper.getMaidItemHandlers(maid)) {
            for (int i = 0; i < handler.getSlots(); i++) {
                ItemStack stack = handler.getStackInSlot(i);
                if (isSealedItem(stack)) {
                    ItemStack copy = stack.copy();
                    if (stripSeal(copy)) {
                        handler.setStackInSlot(i, copy);
                        changed = true;
                    }
                }
            }
        }
        return changed;
    }

    /**
     * 女仆加载进世界时补做延迟解封（处理当时在未加载区块/魂符/胶片中的女仆）。
     */
    public static void onMaidLoaded(Entity maid) {
        if (!isSealedMaid(maid)) return;
        MinecraftServer server = maid.getServer();
        if (server == null) return;
        UUID ownerUuid = getSealedMaidOwner(maid);
        if (ownerUuid != null && MaidSealSavedData.get(server).isUnlocked(ownerUuid)) {
            unsealMaidEntity(maid);
        }
    }

    /**
     * GUI 第一层防线：打开封印女仆界面时，仅包装女仆侧槽位，放行新物品与空格。
     */
    public static void handleContainerOpen(ServerPlayer player, AbstractContainerMenu menu) {
        Entity maid = MaidReflectionHelper.getContainerMaid(menu);
        if (maid == null || !isSealedMaid(maid)) return;

        MinecraftServer server = player.getServer();
        if (server == null) return;
        UUID ownerUuid = getSealedMaidOwner(maid);
        if (ownerUuid == null) return;

        boolean unlocked = player.getUUID().equals(ownerUuid)
                ? isPlayerUnlocked(player)
                : MaidSealSavedData.get(server).isUnlocked(ownerUuid);
        if (unlocked) {
            unsealMaidEntity(maid);
            return;
        }

        for (int i = 0; i < menu.slots.size(); i++) {
            Slot original = menu.slots.get(i);
            if (original instanceof SealedSlotWrapper) continue;
            if (original.container instanceof Inventory) continue;
            menu.slots.set(i, new SealedSlotWrapper(original));
        }
    }

    /**
     * 检查并收回混入玩家背包/光标的封印物品（先从玩家移除，再塞回女仆或 Vault）。
     */
    public static void reclaimFromPlayer(ServerPlayer player, boolean notify) {
        if (player == null) return;
        MinecraftServer server = player.getServer();
        if (server == null) return;
        MaidSealSavedData data = MaidSealSavedData.get(server);

        Inventory inv = player.getInventory();
        int reclaimed = 0;
        boolean changed = false;

        for (int i = 0; i < inv.getContainerSize(); i++) {
            ItemStack stack = inv.getItem(i);
            if (!isSealedItem(stack)) continue;
            UUID ownerUuid = getSealOwner(stack);
            if (ownerUuid != null && data.isUnlocked(ownerUuid)) {
                stripSeal(stack);
                inv.setChanged();
                changed = true;
                continue;
            }
            String sealMaidId = getSealMaidId(stack);
            ItemStack copy = stack.copy();
            // 先移除再入库，防止异常导致复制
            inv.setItem(i, ItemStack.EMPTY);
            inv.setChanged();
            returnSealedItemToMaidOrVault(server, ownerUuid, sealMaidId, copy);
            reclaimed++;
            changed = true;
        }

        ItemStack carried = player.containerMenu.getCarried();
        if (isSealedItem(carried)) {
            UUID ownerUuid = getSealOwner(carried);
            if (ownerUuid != null && data.isUnlocked(ownerUuid)) {
                stripSeal(carried);
                changed = true;
            } else {
                String sealMaidId = getSealMaidId(carried);
                ItemStack copy = carried.copy();
                player.containerMenu.setCarried(ItemStack.EMPTY);
                returnSealedItemToMaidOrVault(server, ownerUuid, sealMaidId, copy);
                reclaimed++;
                changed = true;
            }
        }

        if (changed) {
            player.inventoryMenu.broadcastChanges();
        }
        if (notify && reclaimed > 0) {
            sendReclaimNotice(player);
        }
    }

    /**
     * 掉落物进入世界时瞬间拦截，防止 5 分钟刷新丢失或被捡走。
     * 返回 true 表示已处理并需取消 EntityJoinLevelEvent。
     */
    public static boolean handleDroppedItemJoin(ItemEntity itemEntity) {
        if (itemEntity == null || itemEntity.level().isClientSide()) return false;
        ItemStack stack = itemEntity.getItem();
        if (!isSealedItem(stack)) return false;

        MinecraftServer server = itemEntity.getServer();
        if (server == null) return false;
        UUID ownerUuid = getSealOwner(stack);
        if (ownerUuid != null && MaidSealSavedData.get(server).isUnlocked(ownerUuid)) {
            stripSeal(stack);
            return false;
        }

        String sealMaidId = getSealMaidId(stack);
        ItemStack copy = stack.copy();
        // 先清空并销毁地面实体，再安全回收，杜绝复制
        itemEntity.setItem(ItemStack.EMPTY);
        itemEntity.discard();
        returnSealedItemToMaidOrVault(server, ownerUuid, sealMaidId, copy);
        return true;
    }

    /**
     * 拾取事件二次保险：若玩家碰到地上仍存在的封印物品，立即回收并阻止入包。
     */
    public static boolean handleItemPickup(ServerPlayer player, ItemEntity itemEntity) {
        if (player == null || itemEntity == null) return false;
        ItemStack stack = itemEntity.getItem();
        if (!isSealedItem(stack)) return false;

        MinecraftServer server = player.getServer();
        if (server == null) return false;
        UUID ownerUuid = getSealOwner(stack);
        if (ownerUuid != null && MaidSealSavedData.get(server).isUnlocked(ownerUuid)) {
            stripSeal(stack);
            return false;
        }

        String sealMaidId = getSealMaidId(stack);
        ItemStack copy = stack.copy();
        itemEntity.setItem(ItemStack.EMPTY);
        itemEntity.discard();
        returnSealedItemToMaidOrVault(server, ownerUuid, sealMaidId, copy);
        sendReclaimNotice(player);
        return true;
    }

    private static void returnSealedItemToMaidOrVault(MinecraftServer server, @Nullable UUID ownerUuid, String sealMaidId, ItemStack stack) {
        if (stack == null || stack.isEmpty()) return;
        ItemStack remaining = stack.copy();

        Entity targetMaid = findLoadedMaid(server, ownerUuid, sealMaidId);
        if (targetMaid != null) {
            IItemHandler handler = MaidReflectionHelper.getMaidInsertHandler(targetMaid);
            if (handler != null) {
                remaining = ItemHandlerHelper.insertItemStacked(handler, remaining, false);
            }
        }

        if (!remaining.isEmpty()) {
            UUID vaultOwner = ownerUuid;
            if (vaultOwner == null && targetMaid != null) {
                vaultOwner = MaidReflectionHelper.getMaidOwnerUuid(targetMaid);
            }
            if (vaultOwner != null) {
                MaidSealSavedData.get(server).addToVault(vaultOwner, remaining);
            } else {
                DesktopPetBridgeMod.LOGGER.warn("Sealed item lost owner UUID and could not be vaulted: {}", remaining);
            }
        }
    }

    @Nullable
    private static Entity findLoadedMaid(MinecraftServer server, @Nullable UUID ownerUuid, String sealMaidId) {
        Entity fallback = null;
        for (ServerLevel level : server.getAllLevels()) {
            for (Entity entity : level.getAllEntities()) {
                if (!isSealedMaid(entity)) continue;
                if (sealMaidId != null && !sealMaidId.isBlank() && sealMaidId.equals(getSealedMaidId(entity))) {
                    return entity;
                }
                if (fallback == null && ownerUuid != null && ownerUuid.equals(getSealedMaidOwner(entity))) {
                    fallback = entity;
                }
            }
        }
        return fallback;
    }

    /**
     * 幂等领取暂存区物品：先整体取出并 markDirty，无法放入的剩余物原样放回 Vault。
     */
    public static int claimVault(ServerPlayer player, boolean sendFeedback) {
        if (player == null) return 0;
        MinecraftServer server = player.getServer();
        if (server == null) return 0;

        if (!isPlayerUnlocked(player)) {
            if (sendFeedback) {
                player.sendSystemMessage(Component.literal("§e[DeskCraft] 达成「与火共舞」或「召唤女仆」后即可领取暂存物品。"));
            }
            return 0;
        }

        MaidSealSavedData data = MaidSealSavedData.get(server);
        List<ItemStack> pending = data.takeVault(player.getUUID());
        if (pending.isEmpty()) {
            if (sendFeedback) {
                player.sendSystemMessage(Component.literal("§7[DeskCraft] 次元暂存区当前没有待领取物品。"));
            }
            return 0;
        }

        int delivered = 0;
        List<ItemStack> remaining = new ArrayList<>();
        for (ItemStack item : pending) {
            if (item == null || item.isEmpty()) continue;
            stripSeal(item);
            if (player.getInventory().add(item.copy())) {
                delivered++;
            } else {
                remaining.add(item.copy());
            }
        }

        if (!remaining.isEmpty()) {
            data.addAllToVault(player.getUUID(), remaining);
            player.sendSystemMessage(Component.translatable("message.desktoppet_bridge.vault_remaining", remaining.size()));
        }
        if (delivered > 0) {
            player.inventoryMenu.broadcastChanges();
            if (sendFeedback) {
                player.sendSystemMessage(Component.translatable("message.desktoppet_bridge.vault_claimed", delivered));
            }
        }
        return delivered;
    }

    private static void sendReclaimNotice(ServerPlayer player) {
        long now = System.currentTimeMillis();
        UUID uuid = player.getUUID();
        Long last = LAST_RECLAIM_NOTIFY.get(uuid);
        if (last != null && now - last < RECLAIM_NOTIFY_COOLDOWN_MS) return;
        LAST_RECLAIM_NOTIFY.put(uuid, now);
        player.sendSystemMessage(Component.translatable("message.desktoppet_bridge.sealed_reclaimed"));
    }

    /**
     * 轻量 Slot 包装：仅对含 DeskCraftSeal 标签的物品禁用拿取与顶换，新物品和空格完全放行。
     */
    private static final class SealedSlotWrapper extends Slot {
        private final Slot delegate;

        SealedSlotWrapper(Slot delegate) {
            super(delegate.container, delegate.getContainerSlot(), delegate.x, delegate.y);
            this.delegate = delegate;
            this.index = delegate.index;
        }

        @Override
        public boolean mayPickup(Player player) {
            if (isSealedItem(getItem())) {
                return false;
            }
            return delegate.mayPickup(player);
        }

        @Override
        public boolean mayPlace(ItemStack stack) {
            if (isSealedItem(getItem())) {
                return false;
            }
            return delegate.mayPlace(stack);
        }

        @Override
        public ItemStack getItem() {
            return delegate.getItem();
        }

        @Override
        public boolean hasItem() {
            return delegate.hasItem();
        }

        @Override
        public void set(ItemStack stack) {
            delegate.set(stack);
        }

        @Override
        public void setByPlayer(ItemStack stack) {
            delegate.setByPlayer(stack);
        }

        @Override
        public void setChanged() {
            delegate.setChanged();
        }

        @Override
        public int getMaxStackSize() {
            return delegate.getMaxStackSize();
        }

        @Override
        public int getMaxStackSize(ItemStack stack) {
            return delegate.getMaxStackSize(stack);
        }

        @Override
        public ItemStack remove(int amount) {
            if (isSealedItem(getItem())) {
                return ItemStack.EMPTY;
            }
            return delegate.remove(amount);
        }

        @Override
        public void onTake(Player player, ItemStack stack) {
            delegate.onTake(player, stack);
        }

        @Override
        public void onQuickCraft(ItemStack oldStack, ItemStack newStack) {
            delegate.onQuickCraft(oldStack, newStack);
        }

        @Override
        public boolean isActive() {
            return delegate.isActive();
        }

        @Override
        public boolean isHighlightable() {
            return delegate.isHighlightable();
        }

        @Override
        @Nullable
        public Pair<ResourceLocation, ResourceLocation> getNoItemIcon() {
            return delegate.getNoItemIcon();
        }

        @Override
        public boolean allowModification(Player player) {
            if (isSealedItem(getItem())) {
                return false;
            }
            return delegate.allowModification(player);
        }

        @Override
        public Optional<ItemStack> tryRemove(int count, int decrement, Player player) {
            if (isSealedItem(getItem())) {
                return Optional.empty();
            }
            return delegate.tryRemove(count, decrement, player);
        }

        @Override
        public ItemStack safeTake(int count, int decrement, Player player) {
            if (isSealedItem(getItem())) {
                return ItemStack.EMPTY;
            }
            return delegate.safeTake(count, decrement, player);
        }

        @Override
        public ItemStack safeInsert(ItemStack stack, int increment) {
            if (isSealedItem(getItem())) {
                return stack;
            }
            return delegate.safeInsert(stack, increment);
        }
    }
}
