package com.desktoppet.bridge;

import com.google.gson.Gson;
import com.google.gson.GsonBuilder;
import com.google.gson.JsonObject;
import com.google.gson.JsonParser;
import net.minecraft.nbt.CompoundTag;
import net.minecraft.nbt.ListTag;
import net.minecraft.nbt.Tag;
import net.minecraft.nbt.TagParser;
import net.minecraft.network.chat.Component;
import net.minecraft.resources.ResourceLocation;
import net.minecraft.server.MinecraftServer;
import net.minecraft.server.level.ServerPlayer;
import net.minecraft.world.InteractionHand;
import net.minecraft.world.item.Item;
import net.minecraft.world.item.ItemStack;
import net.minecraft.world.item.Items;
import net.minecraftforge.fml.ModList;
import net.minecraftforge.registries.ForgeRegistries;

import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.Paths;
import java.nio.file.StandardCopyOption;
import java.time.Instant;
import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.UUID;

/**
 * 跨次元魂符 / 女仆护照存储（%LOCALAPPDATA%\DeskCraft\maid-passport.json）。
 * 复用车万女仆原版 smart_slab 的 MaidInfo NBT，负责“魂符 ⇄ 桌面 JSON”的原子转出与安全转入。
 */
public final class PassportStorage {
    private static final Gson GSON = new GsonBuilder().setPrettyPrinting().create();
    private static final String MC_VERSION = "1.20.1";
    private static final ResourceLocation SLAB_HAS_MAID_ID = ResourceLocation.tryParse("touhou_little_maid:smart_slab_has_maid");
    private static final ResourceLocation SLAB_EMPTY_ID = ResourceLocation.tryParse("touhou_little_maid:smart_slab_empty");

    public static final class PassportData {
        public int version = 1;
        public String status = ""; // "stored" | "consumed"
        public String maidName = "";
        public String modelId = "";
        public boolean isYsm;
        public String ysmModelId = "";
        public int favorability;
        public int experience;
        public String sourceWorld = "";
        public String exportedAt = "";
        public String consumedAt = "";
        public String targetWorld = "";
        public String mcVersion = MC_VERSION;
        public String tlmVersion = "";
        public String maidInfoSnbt = "";
    }

    public static final class Result {
        public final boolean ok;
        public final String message;
        public final List<String> blockers;

        private Result(boolean ok, String message, List<String> blockers) {
            this.ok = ok;
            this.message = message;
            this.blockers = blockers == null ? List.of() : blockers;
        }

        public static Result success(String message) {
            return new Result(true, message, List.of());
        }

        public static Result fail(String message, List<String> blockers) {
            return new Result(false, message, blockers);
        }

        public Map<String, Object> toApiMap() {
            Map<String, Object> map = new LinkedHashMap<>();
            map.put("ok", ok);
            if (ok) {
                map.put("message", message);
            } else {
                map.put("error", message);
            }
            if (!blockers.isEmpty()) {
                map.put("blockers", blockers);
            }
            return map;
        }
    }

    private PassportStorage() {}

    public static Path getPassportPath() {
        String localAppData = System.getenv("LOCALAPPDATA");
        if (localAppData == null || localAppData.isBlank()) {
            localAppData = System.getProperty("user.home");
        }
        return Paths.get(localAppData, "DeskCraft", "maid-passport.json");
    }

    private static String getCurrentTlmVersion() {
        return ModList.get()
                .getModContainerById("touhou_little_maid")
                .map(c -> c.getModInfo().getVersion().toString())
                .orElse("unknown");
    }

    public static synchronized PassportData load() {
        Path file = getPassportPath();
        if (!Files.exists(file)) return null;
        try {
            String raw = Files.readString(file, StandardCharsets.UTF_8);
            JsonObject obj = JsonParser.parseString(raw).getAsJsonObject();
            PassportData d = new PassportData();
            d.version = obj.has("version") ? obj.get("version").getAsInt() : 1;
            d.status = getStr(obj, "status");
            d.maidName = getStr(obj, "maidName");
            d.modelId = getStr(obj, "modelId");
            d.isYsm = obj.has("isYsm") && obj.get("isYsm").getAsBoolean();
            d.ysmModelId = getStr(obj, "ysmModelId");
            d.favorability = obj.has("favorability") ? obj.get("favorability").getAsInt() : 0;
            d.experience = obj.has("experience") ? obj.get("experience").getAsInt() : 0;
            d.sourceWorld = getStr(obj, "sourceWorld");
            d.exportedAt = getStr(obj, "exportedAt");
            d.consumedAt = getStr(obj, "consumedAt");
            d.targetWorld = getStr(obj, "targetWorld");
            d.mcVersion = getStr(obj, "mcVersion");
            d.tlmVersion = getStr(obj, "tlmVersion");
            d.maidInfoSnbt = getStr(obj, "maidInfoSnbt");
            return d;
        } catch (Exception e) {
            DesktopPetBridgeMod.LOGGER.warn("Failed to read maid-passport.json: {}", e.getMessage());
            return null;
        }
    }

    private static synchronized void saveAtomic(PassportData data) throws IOException {
        Path file = getPassportPath();
        Files.createDirectories(file.getParent());
        Path tmp = file.resolveSibling("maid-passport.json.tmp");
        Files.writeString(tmp, GSON.toJson(data), StandardCharsets.UTF_8);
        try {
            Files.move(tmp, file, StandardCopyOption.REPLACE_EXISTING, StandardCopyOption.ATOMIC_MOVE);
        } catch (IOException atomicEx) {
            Files.move(tmp, file, StandardCopyOption.REPLACE_EXISTING);
        }
    }

    public static synchronized Result exportHeld(ServerPlayer player) {
        if (player == null) {
            return Result.fail("没有在线玩家。", List.of());
        }
        ItemStack held = player.getMainHandItem();
        if (held.isEmpty()) {
            return Result.fail("请先在主手拿着装着女仆的「魂符」。", List.of());
        }
        ResourceLocation itemKey = ForgeRegistries.ITEMS.getKey(held.getItem());
        if (SLAB_HAS_MAID_ID == null || !SLAB_HAS_MAID_ID.equals(itemKey)
                || held.getTag() == null || !held.getTag().contains("MaidInfo", Tag.TAG_COMPOUND)) {
            return Result.fail("主手物品不是装着女仆的车万女仆魂符（smart_slab_has_maid）。", List.of());
        }

        PassportData existing = load();
        if (existing != null && "stored".equalsIgnoreCase(existing.status)) {
            return Result.fail("跨次元魂符槽位中已住着「" + existing.maidName + "」，请先在新存档转入或消耗后再转出。", List.of());
        }

        CompoundTag maidInfo = held.getTag().getCompound("MaidInfo").copy();
        if (!maidInfo.hasUUID("Owner")) {
            return Result.fail("魂符内的女仆缺少主人信息，无法转出。", List.of());
        }
        UUID ownerUuid = maidInfo.getUUID("Owner");
        if (!player.getUUID().equals(ownerUuid)) {
            return Result.fail("这只女仆的主人不是你，无法转出。", List.of());
        }

        Item emptySlabItem = SLAB_EMPTY_ID != null ? ForgeRegistries.ITEMS.getValue(SLAB_EMPTY_ID) : null;
        if (emptySlabItem == null || emptySlabItem == Items.AIR) {
            return Result.fail("未能找到车万女仆空魂符注册项，无法转出。", List.of());
        }

        String maidName = extractMaidName(maidInfo);
        MinecraftServer server = player.getServer();
        String worldName = server != null ? server.getWorldData().getLevelName() : "";

        PassportData data = new PassportData();
        data.version = 1;
        data.status = "stored";
        data.maidName = maidName;
        data.modelId = maidInfo.getString("ModelId");
        data.isYsm = maidInfo.getBoolean("IsYsmModel");
        data.ysmModelId = maidInfo.getString("YsmModelId");
        data.favorability = maidInfo.getInt("MaidFavorability");
        data.experience = maidInfo.getInt("MaidExperience");
        data.sourceWorld = worldName;
        data.exportedAt = Instant.now().toString();
        data.consumedAt = "";
        data.targetWorld = "";
        data.mcVersion = MC_VERSION;
        data.tlmVersion = getCurrentTlmVersion();
        data.maidInfoSnbt = maidInfo.toString();

        try {
            saveAtomic(data);
            PassportData verify = load();
            if (verify == null || verify.maidInfoSnbt == null || verify.maidInfoSnbt.isBlank()) {
                throw new IOException("写后读回为空");
            }
            CompoundTag parsed = TagParser.parseTag(verify.maidInfoSnbt);
            if (!parsed.equals(maidInfo)) {
                throw new IOException("SNBT 校验不一致");
            }
        } catch (Exception e) {
            try {
                Files.deleteIfExists(getPassportPath());
            } catch (IOException ignored) {}
            return Result.fail("写入或校验护照文件失败，原魂符未作任何改动：" + e.getMessage(), List.of());
        }

        player.setItemInHand(InteractionHand.MAIN_HAND, new ItemStack(emptySlabItem));
        CrossDimDiaryStorage.appendFootprint("home", "把" + maidName + "收进了跨次元魂符");
        CrossDimDiaryStorage.spawnHeartRing(player);
        return Result.success("已将「" + maidName + "」安全收进跨次元魂符！现在可以在新存档转入她啦~");
    }

    public static synchronized Result importTo(ServerPlayer player) {
        if (player == null) {
            return Result.fail("没有在线玩家。", List.of());
        }
        PassportData data = load();
        if (data == null || !"stored".equalsIgnoreCase(data.status) || data.maidInfoSnbt == null || data.maidInfoSnbt.isBlank()) {
            return Result.fail("跨次元魂符槽位为空或已被消耗，没有可转入的女仆。", List.of());
        }

        Item hasMaidItem = SLAB_HAS_MAID_ID != null ? ForgeRegistries.ITEMS.getValue(SLAB_HAS_MAID_ID) : null;
        if (hasMaidItem == null || hasMaidItem == Items.AIR) {
            return Result.fail("当前整合包未加载车万女仆魂符物品，无法转入。", List.of());
        }

        CompoundTag maidInfo;
        try {
            maidInfo = TagParser.parseTag(data.maidInfoSnbt);
        } catch (Exception e) {
            return Result.fail("护照中的女仆数据损坏，无法解析：" + e.getMessage(), List.of());
        }

        List<String> missingItems = new ArrayList<>();
        checkRegistryExists(maidInfo.getList("ArmorItems", Tag.TAG_COMPOUND), "盔甲栏", missingItems);
        checkRegistryExists(maidInfo.getList("HandItems", Tag.TAG_COMPOUND), "主副手", missingItems);
        if (maidInfo.contains("MaidBaubleInventory", Tag.TAG_COMPOUND)) {
            checkRegistryExists(maidInfo.getCompound("MaidBaubleInventory").getList("Items", Tag.TAG_COMPOUND), "饰品栏", missingItems);
        }
        checkRegistryExistsInv(maidInfo, "MaidInventory", "女仆物品栏", missingItems);
        checkRegistryExistsInv(maidInfo, "MaidHideInventory", "女仆隐藏物品栏", missingItems);
        checkRegistryExistsInv(maidInfo, "MaidTaskInventory", "女仆任务物品栏", missingItems);
        if (maidInfo.contains("MaidBackpackData")) {
            checkRecursiveRegistryExists(maidInfo.get("MaidBackpackData"), "女仆背包", missingItems);
        }
        if (!missingItems.isEmpty()) {
            return Result.fail("转入被拒绝：当前环境缺少以下物品注册项", missingItems);
        }

        maidInfo.putUUID("Owner", player.getUUID());
        maidInfo.remove("UUID");
        maidInfo.remove("MaidRestrictCenter");
        maidInfo.remove("Leash");
        maidInfo.remove("Passengers");

        boolean sealed = !MaidInventorySealManager.isPlayerUnlocked(player);
        if (sealed) {
            MaidInventorySealManager.sealMaidInfoNbt(maidInfo, player.getUUID());
        }

        ItemStack slab = new ItemStack(hasMaidItem);
        slab.getOrCreateTag().put("MaidInfo", maidInfo);
        if (!player.getInventory().add(slab)) {
            player.drop(slab, false);
        }

        MinecraftServer server = player.getServer();
        String targetWorld = server != null ? server.getWorldData().getLevelName() : "";
        data.status = "consumed";
        data.consumedAt = Instant.now().toString();
        data.targetWorld = targetWorld;
        try {
            saveAtomic(data);
        } catch (IOException e) {
            DesktopPetBridgeMod.LOGGER.warn("Failed to mark passport consumed: {}", e.getMessage());
        }

        String currentTlm = getCurrentTlmVersion();
        if ((data.mcVersion != null && !data.mcVersion.isBlank() && !MC_VERSION.equals(data.mcVersion))
                || (data.tlmVersion != null && !data.tlmVersion.isBlank() && !currentTlm.equals(data.tlmVersion))) {
            player.sendSystemMessage(Component.literal(
                    "§e[DeskCraft] 提示：源存档版本(MC " + data.mcVersion + " / TLM " + data.tlmVersion
                            + ")与当前(MC " + MC_VERSION + " / TLM " + currentTlm + ")不同，若新整合包缺少她的模型会显示默认外观。"));
        }

        String maidName = (data.maidName == null || data.maidName.isBlank()) ? "女仆" : data.maidName;
        player.sendSystemMessage(Component.literal(
                "§d[DeskCraft] §f" + maidName + "回来啦，右键地面把她从魂符里放出来吧~（若新整合包缺少她的模型会显示默认外观）"));
        if (sealed) {
            player.sendSystemMessage(Component.literal(
                    "§d[DeskCraft] §7新手期次元行李封印已生效：她仍会穿老档装备全力战斗，你也可以自由塞入和取回新补给；达成「与火共舞」或「召唤女仆」后老档行李自动解封。"));
        }
        CrossDimDiaryStorage.spawnHeartRing(player);
        CrossDimDiaryStorage.appendFootprint("home", "在新世界迎回了" + maidName);
        return Result.success("已将「" + maidName + "」的魂符发放到你的背包，右键地面即可放出~");
    }

    public static synchronized Map<String, Object> statusMap() {
        Map<String, Object> map = new LinkedHashMap<>();
        PassportData data = load();
        if (data == null) {
            map.put("exists", false);
            map.put("status", "empty");
            return map;
        }
        map.put("exists", true);
        map.put("version", data.version);
        map.put("status", data.status);
        map.put("maidName", data.maidName);
        map.put("modelId", data.modelId);
        map.put("isYsm", data.isYsm);
        map.put("ysmModelId", data.ysmModelId);
        map.put("favorability", data.favorability);
        map.put("experience", data.experience);
        map.put("sourceWorld", data.sourceWorld);
        map.put("exportedAt", data.exportedAt);
        map.put("consumedAt", data.consumedAt);
        map.put("targetWorld", data.targetWorld);
        map.put("mcVersion", data.mcVersion);
        map.put("tlmVersion", data.tlmVersion);
        return map;
    }

    private static void checkAllowedItemList(ListTag list, String slotLabel, List<String> blockers) {
        if (list == null) return;
        for (int i = 0; i < list.size(); i++) {
            CompoundTag itemTag = list.getCompound(i);
            if (itemTag.isEmpty()) continue;
            String id = itemTag.getString("id");
            if (id.isEmpty() || "minecraft:air".equals(id)) continue;

            ResourceLocation rl = ResourceLocation.tryParse(id);
            String ns = rl != null ? rl.getNamespace() : "";
            boolean allowedNs = "minecraft".equals(ns) || "touhou_little_maid".equals(ns);
            if (!allowedNs || isContainerItem(id, itemTag)) {
                blockers.add(slotLabel + "#" + i + ": " + id);
            }
        }
    }

    private static boolean isContainerItem(String id, CompoundTag itemTag) {
        if (id.endsWith("shulker_box") || "minecraft:bundle".equals(id)) {
            return true;
        }
        if (itemTag.contains("tag", Tag.TAG_COMPOUND)) {
            CompoundTag sub = itemTag.getCompound("tag");
            if (sub.contains("Items") || sub.contains("Inventory")) {
                return true;
            }
            if (sub.contains("BlockEntityTag", Tag.TAG_COMPOUND)) {
                CompoundTag be = sub.getCompound("BlockEntityTag");
                if (be.contains("Items") || be.contains("Inventory")) {
                    return true;
                }
            }
        }
        return false;
    }

    private static void checkMustBeEmptyInv(CompoundTag maidInfo, String key, String label, List<String> blockers) {
        if (!maidInfo.contains(key, Tag.TAG_COMPOUND)) return;
        CompoundTag inv = maidInfo.getCompound(key);
        if (!inv.contains("Items", Tag.TAG_LIST)) return;
        ListTag items = inv.getList("Items", Tag.TAG_COMPOUND);
        for (int i = 0; i < items.size(); i++) {
            CompoundTag itemTag = items.getCompound(i);
            if (itemTag.isEmpty()) continue;
            String id = itemTag.getString("id");
            if (!id.isEmpty() && !"minecraft:air".equals(id)) {
                blockers.add(label + "#" + i + ": " + id);
            }
        }
    }

    private static void checkRecursiveItemsEmpty(Tag tag, String path, List<String> blockers) {
        if (tag instanceof CompoundTag compound) {
            for (String key : compound.getAllKeys()) {
                Tag child = compound.get(key);
                if ("Items".equals(key) && child instanceof ListTag list) {
                    for (int i = 0; i < list.size(); i++) {
                        Tag el = list.get(i);
                        if (el instanceof CompoundTag itemTag && !itemTag.isEmpty()) {
                            String id = itemTag.getString("id");
                            if (!id.isEmpty() && !"minecraft:air".equals(id)) {
                                blockers.add(path + "#" + i + ": " + id);
                            }
                        }
                    }
                } else if (child != null) {
                    checkRecursiveItemsEmpty(child, path + "." + key, blockers);
                }
            }
        } else if (tag instanceof ListTag list) {
            for (int i = 0; i < list.size(); i++) {
                checkRecursiveItemsEmpty(list.get(i), path + "[" + i + "]", blockers);
            }
        }
    }

    private static void checkRegistryExistsInv(CompoundTag maidInfo, String key, String label, List<String> missing) {
        if (!maidInfo.contains(key, Tag.TAG_COMPOUND)) return;
        CompoundTag inv = maidInfo.getCompound(key);
        if (inv.contains("Items", Tag.TAG_LIST)) {
            checkRegistryExists(inv.getList("Items", Tag.TAG_COMPOUND), label, missing);
        }
    }

    private static void checkRecursiveRegistryExists(Tag tag, String path, List<String> missing) {
        if (tag instanceof CompoundTag compound) {
            for (String key : compound.getAllKeys()) {
                Tag child = compound.get(key);
                if ("Items".equals(key) && child instanceof ListTag list) {
                    checkRegistryExists(list, path, missing);
                } else if (child != null) {
                    checkRecursiveRegistryExists(child, path + "." + key, missing);
                }
            }
        } else if (tag instanceof ListTag list) {
            for (int i = 0; i < list.size(); i++) {
                checkRecursiveRegistryExists(list.get(i), path + "[" + i + "]", missing);
            }
        }
    }

    private static void checkRegistryExists(ListTag list, String slotLabel, List<String> missing) {
        if (list == null) return;
        for (int i = 0; i < list.size(); i++) {
            CompoundTag itemTag = list.getCompound(i);
            if (itemTag.isEmpty()) continue;
            String id = itemTag.getString("id");
            if (id.isEmpty() || "minecraft:air".equals(id)) continue;
            ResourceLocation rl = ResourceLocation.tryParse(id);
            if (rl == null || !ForgeRegistries.ITEMS.containsKey(rl)) {
                missing.add(slotLabel + "#" + i + ": " + id);
            }
        }
    }

    private static String extractMaidName(CompoundTag maidInfo) {
        if (maidInfo.contains("CustomName", Tag.TAG_STRING)) {
            try {
                Component comp = Component.Serializer.fromJson(maidInfo.getString("CustomName"));
                if (comp != null && !comp.getString().isBlank()) {
                    return comp.getString();
                }
            } catch (Exception ignored) {}
        }
        if (maidInfo.getBoolean("IsYsmModel")) {
            String ysmName = maidInfo.getString("YsmModelName");
            if (!ysmName.isBlank()) return ysmName;
            String ysmId = maidInfo.getString("YsmModelId");
            if (!ysmId.isBlank()) return ysmId;
        }
        String modelId = maidInfo.getString("ModelId");
        if (!modelId.isBlank()) {
            int colon = modelId.indexOf(':');
            return colon >= 0 ? modelId.substring(colon + 1) : modelId;
        }
        return "女仆";
    }

    private static String getStr(JsonObject obj, String key) {
        return obj.has(key) && !obj.get(key).isJsonNull() ? obj.get(key).getAsString() : "";
    }
}
