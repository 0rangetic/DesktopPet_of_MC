package com.desktoppet.bridge;

import net.minecraft.nbt.CompoundTag;
import net.minecraft.nbt.ListTag;
import net.minecraft.nbt.StringTag;
import net.minecraft.nbt.Tag;
import net.minecraft.server.MinecraftServer;
import net.minecraft.world.item.ItemStack;
import net.minecraft.world.level.saveddata.SavedData;

import java.util.ArrayList;
import java.util.HashMap;
import java.util.HashSet;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.UUID;

/**
 * 存档级女仆封印状态与次元暂存区（挂在主世界 DimensionDataStorage）。
 * 死亡重生不丢失，随世界自动落盘。
 */
public class MaidSealSavedData extends SavedData {
    private static final String DATA_NAME = "desktoppet_bridge_maid_seal";
    private static final String KEY_UNLOCKED = "UnlockedPlayers";
    private static final String KEY_VAULT = "Vault";

    private final Set<UUID> unlockedPlayers = new HashSet<>();
    private final Map<UUID, List<ItemStack>> vaultByPlayer = new HashMap<>();

    public static MaidSealSavedData get(MinecraftServer server) {
        return server.overworld().getDataStorage().computeIfAbsent(
                MaidSealSavedData::load,
                MaidSealSavedData::new,
                DATA_NAME
        );
    }

    public boolean isUnlocked(UUID playerUuid) {
        return playerUuid != null && unlockedPlayers.contains(playerUuid);
    }

    public boolean markUnlocked(UUID playerUuid) {
        if (playerUuid == null) return false;
        boolean added = unlockedPlayers.add(playerUuid);
        if (added) {
            setDirty();
        }
        return added;
    }

    public void addToVault(UUID playerUuid, ItemStack stack) {
        if (playerUuid == null || stack == null || stack.isEmpty()) return;
        vaultByPlayer.computeIfAbsent(playerUuid, k -> new ArrayList<>()).add(stack.copy());
        setDirty();
    }

    public void addAllToVault(UUID playerUuid, List<ItemStack> stacks) {
        if (playerUuid == null || stacks == null || stacks.isEmpty()) return;
        List<ItemStack> list = vaultByPlayer.computeIfAbsent(playerUuid, k -> new ArrayList<>());
        boolean changed = false;
        for (ItemStack s : stacks) {
            if (s != null && !s.isEmpty()) {
                list.add(s.copy());
                changed = true;
            }
        }
        if (changed) {
            setDirty();
        }
    }

    public List<ItemStack> takeVault(UUID playerUuid) {
        if (playerUuid == null) return new ArrayList<>();
        List<ItemStack> removed = vaultByPlayer.remove(playerUuid);
        if (removed == null || removed.isEmpty()) {
            return new ArrayList<>();
        }
        setDirty();
        return removed;
    }

    public boolean hasVaultItems(UUID playerUuid) {
        if (playerUuid == null) return false;
        List<ItemStack> list = vaultByPlayer.get(playerUuid);
        return list != null && !list.isEmpty();
    }

    public int getVaultCount(UUID playerUuid) {
        if (playerUuid == null) return 0;
        List<ItemStack> list = vaultByPlayer.get(playerUuid);
        return list == null ? 0 : list.size();
    }

    public static MaidSealSavedData load(CompoundTag tag) {
        MaidSealSavedData data = new MaidSealSavedData();
        if (tag.contains(KEY_UNLOCKED, Tag.TAG_LIST)) {
            ListTag list = tag.getList(KEY_UNLOCKED, Tag.TAG_STRING);
            for (int i = 0; i < list.size(); i++) {
                try {
                    data.unlockedPlayers.add(UUID.fromString(list.getString(i)));
                } catch (IllegalArgumentException ignored) {}
            }
        }
        if (tag.contains(KEY_VAULT, Tag.TAG_COMPOUND)) {
            CompoundTag vaultTag = tag.getCompound(KEY_VAULT);
            for (String key : vaultTag.getAllKeys()) {
                UUID owner;
                try {
                    owner = UUID.fromString(key);
                } catch (IllegalArgumentException e) {
                    continue;
                }
                ListTag itemsTag = vaultTag.getList(key, Tag.TAG_COMPOUND);
                List<ItemStack> items = new ArrayList<>();
                for (int i = 0; i < itemsTag.size(); i++) {
                    ItemStack stack = ItemStack.of(itemsTag.getCompound(i));
                    if (!stack.isEmpty()) {
                        items.add(stack);
                    }
                }
                if (!items.isEmpty()) {
                    data.vaultByPlayer.put(owner, items);
                }
            }
        }
        return data;
    }

    @Override
    public CompoundTag save(CompoundTag tag) {
        ListTag unlockedTag = new ListTag();
        for (UUID uuid : unlockedPlayers) {
            unlockedTag.add(StringTag.valueOf(uuid.toString()));
        }
        tag.put(KEY_UNLOCKED, unlockedTag);

        CompoundTag vaultTag = new CompoundTag();
        for (Map.Entry<UUID, List<ItemStack>> entry : vaultByPlayer.entrySet()) {
            List<ItemStack> items = entry.getValue();
            if (items == null || items.isEmpty()) continue;
            ListTag itemsTag = new ListTag();
            for (ItemStack stack : items) {
                if (stack != null && !stack.isEmpty()) {
                    itemsTag.add(stack.save(new CompoundTag()));
                }
            }
            if (!itemsTag.isEmpty()) {
                vaultTag.put(entry.getKey().toString(), itemsTag);
            }
        }
        tag.put(KEY_VAULT, vaultTag);
        return tag;
    }
}
