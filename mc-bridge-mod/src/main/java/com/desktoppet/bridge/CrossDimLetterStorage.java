package com.desktoppet.bridge;

import com.google.gson.Gson;
import com.google.gson.GsonBuilder;
import com.google.gson.JsonArray;
import com.google.gson.JsonElement;
import com.google.gson.JsonObject;
import com.google.gson.JsonParser;
import net.minecraft.core.BlockPos;
import net.minecraft.nbt.CompoundTag;
import net.minecraft.nbt.ListTag;
import net.minecraft.nbt.StringTag;
import net.minecraft.nbt.Tag;
import net.minecraft.network.chat.Component;
import net.minecraft.server.MinecraftServer;
import net.minecraft.server.level.ServerLevel;
import net.minecraft.server.level.ServerPlayer;
import net.minecraft.sounds.SoundEvents;
import net.minecraft.sounds.SoundSource;
import net.minecraft.world.item.ItemStack;
import net.minecraft.world.item.Items;
import net.minecraft.world.level.block.entity.BlockEntity;

import javax.annotation.Nullable;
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
 * 双端《成书》手信共享存储（%LOCALAPPDATA%\DeskCraft\mc-letters.json）。
 * 使用原版 minecraft:written_book（无新增 Mod 物品，天然兼容讲台与雕纹书架，永不坏档）。
 */
public final class CrossDimLetterStorage {
    private static final Gson GSON = new GsonBuilder().setPrettyPrinting().create();
    private static final int MAX_HISTORY = 40;

    public static final class LetterEntry {
        public String id = "";
        public String title = "";
        public String author = "";
        public List<String> pages = new ArrayList<>();
        public String createdAt = "";
        public String deliveredAt = "";
        public String reason = "";
        public boolean readByDesktop = false;
    }

    public static final class LettersData {
        public final List<LetterEntry> pendingToMc = new ArrayList<>();
        public final List<LetterEntry> deliveredToMc = new ArrayList<>();
        public final List<LetterEntry> fromMcToDesktop = new ArrayList<>();
    }

    private CrossDimLetterStorage() {}

    public static Path getLettersPath() {
        String localAppData = System.getenv("LOCALAPPDATA");
        if (localAppData == null || localAppData.isBlank()) {
            localAppData = System.getProperty("user.home");
        }
        return Paths.get(localAppData, "DeskCraft", "mc-letters.json");
    }

    public static synchronized LettersData load() {
        LettersData data = new LettersData();
        Path file = getLettersPath();
        if (!Files.exists(file)) return data;
        try {
            String raw = Files.readString(file, StandardCharsets.UTF_8);
            if (raw.startsWith("\uFEFF")) raw = raw.substring(1);
            JsonObject root = JsonParser.parseString(raw).getAsJsonObject();
            readArray(root, "pendingToMc", data.pendingToMc);
            readArray(root, "deliveredToMc", data.deliveredToMc);
            readArray(root, "fromMcToDesktop", data.fromMcToDesktop);
        } catch (Exception e) {
            DesktopPetBridgeMod.LOGGER.warn("Failed to read mc-letters.json: {}", e.getMessage());
        }
        return data;
    }

    private static void readArray(JsonObject root, String key, List<LetterEntry> out) {
        if (!root.has(key) || !root.get(key).isJsonArray()) return;
        for (JsonElement el : root.getAsJsonArray(key)) {
            if (!el.isJsonObject()) continue;
            JsonObject o = el.getAsJsonObject();
            LetterEntry entry = new LetterEntry();
            entry.id = o.has("id") ? o.get("id").getAsString() : "";
            entry.title = o.has("title") ? o.get("title").getAsString() : "";
            entry.author = o.has("author") ? o.get("author").getAsString() : "";
            entry.createdAt = o.has("createdAt") ? o.get("createdAt").getAsString() : "";
            entry.deliveredAt = o.has("deliveredAt") ? o.get("deliveredAt").getAsString() : "";
            entry.reason = o.has("reason") ? o.get("reason").getAsString() : "";
            entry.readByDesktop = o.has("readByDesktop") && o.get("readByDesktop").getAsBoolean();
            if (o.has("pages") && o.get("pages").isJsonArray()) {
                for (JsonElement pe : o.getAsJsonArray("pages")) {
                    if (pe.isJsonPrimitive()) entry.pages.add(pe.getAsString());
                }
            }
            if (!entry.id.isBlank() || !entry.title.isBlank()) {
                out.add(entry);
            }
        }
    }

    private static synchronized void save(LettersData data) {
        Path file = getLettersPath();
        JsonObject root = new JsonObject();
        root.add("pendingToMc", toJsonArray(data.pendingToMc, false));
        root.add("deliveredToMc", toJsonArray(trimTail(data.deliveredToMc, MAX_HISTORY), false));
        root.add("fromMcToDesktop", toJsonArray(trimTail(data.fromMcToDesktop, MAX_HISTORY), true));
        root.addProperty("updatedAt", Instant.now().toString());

        try {
            Files.createDirectories(file.getParent());
            Path tmp = file.resolveSibling("mc-letters.json.tmp");
            Files.writeString(tmp, GSON.toJson(root), StandardCharsets.UTF_8);
            Files.move(tmp, file, StandardCopyOption.REPLACE_EXISTING, StandardCopyOption.ATOMIC_MOVE);
        } catch (IOException e) {
            try {
                Files.writeString(file, GSON.toJson(root), StandardCharsets.UTF_8);
            } catch (IOException ignored) {}
        }
    }

    private static List<LetterEntry> trimTail(List<LetterEntry> list, int max) {
        if (list.size() <= max) return list;
        return list.subList(list.size() - max, list.size());
    }

    private static JsonArray toJsonArray(List<LetterEntry> list, boolean includeReadFlag) {
        JsonArray arr = new JsonArray();
        for (LetterEntry e : list) {
            JsonObject o = new JsonObject();
            o.addProperty("id", e.id == null ? "" : e.id);
            o.addProperty("title", e.title == null ? "" : e.title);
            o.addProperty("author", e.author == null ? "" : e.author);
            o.addProperty("createdAt", e.createdAt == null ? "" : e.createdAt);
            if (e.deliveredAt != null && !e.deliveredAt.isBlank()) o.addProperty("deliveredAt", e.deliveredAt);
            if (e.reason != null && !e.reason.isBlank()) o.addProperty("reason", e.reason);
            if (includeReadFlag) o.addProperty("readByDesktop", e.readByDesktop);
            JsonArray pArr = new JsonArray();
            if (e.pages != null) {
                for (String p : e.pages) pArr.add(p == null ? "" : p);
            }
            o.add("pages", pArr);
            arr.add(o);
        }
        return arr;
    }

    public static synchronized boolean queueLetterToMc(String id, String title, String author, List<String> pages, String reason) {
        LettersData data = load();
        String normId = (id == null || id.isBlank()) ? UUID.randomUUID().toString() : id;
        for (LetterEntry e : data.pendingToMc) {
            if (normId.equals(e.id)) return false;
        }
        for (LetterEntry e : data.deliveredToMc) {
            if (normId.equals(e.id)) return false;
        }
        LetterEntry entry = new LetterEntry();
        entry.id = normId;
        entry.title = (title == null || title.isBlank()) ? "跨次元手信" : title;
        entry.author = (author == null || author.isBlank()) ? "桌面伴侣" : author;
        entry.pages = paginateIfNeeded(pages);
        entry.createdAt = Instant.now().toString();
        entry.reason = reason == null ? "" : reason;
        data.pendingToMc.add(entry);
        save(data);
        return true;
    }

    public static synchronized int deliverPendingToPlayer(ServerPlayer player) {
        if (player == null) return 0;
        LettersData data = load();
        if (data.pendingToMc.isEmpty()) return 0;

        List<LetterEntry> toDeliver = new ArrayList<>(data.pendingToMc);
        data.pendingToMc.clear();
        int deliveredToSnackBox = 0;
        int deliveredToPlayer = 0;

        for (LetterEntry entry : toDeliver) {
            ItemStack book = buildWrittenBook(entry.title, entry.author, entry.pages);
            boolean placedInBox = tryInsertIntoNearbySnackBox(player, book);
            if (placedInBox) {
                deliveredToSnackBox++;
            } else {
                if (!player.getInventory().add(book)) {
                    player.drop(book, false);
                }
                deliveredToPlayer++;
            }
            entry.deliveredAt = Instant.now().toString();
            data.deliveredToMc.add(entry);
        }
        save(data);

        player.level().playSound(null, player.blockPosition(), SoundEvents.BOOK_PAGE_TURN, SoundSource.PLAYERS, 0.8f, 1.05f);
        CrossDimDiaryStorage.spawnHeartRing(player);

        if (deliveredToSnackBox > 0 && deliveredToPlayer > 0) {
            player.sendSystemMessage(Component.literal("§d[DeskCraft] §f收到 " + (deliveredToSnackBox + deliveredToPlayer) + " 封跨次元《成书》手信（已分别放入次元零食箱与你的背包），可摆上讲台或雕纹书架珍藏~"));
        } else if (deliveredToSnackBox > 0) {
            player.sendSystemMessage(Component.literal("§d[DeskCraft] §f次元零食箱里多出了 " + deliveredToSnackBox + " 本来自桌面的《成书》手信！"));
        } else if (deliveredToPlayer > 0) {
            player.sendSystemMessage(Component.literal("§d[DeskCraft] §f收到 " + deliveredToPlayer + " 本来自桌面的《成书》手信，快打开看看吧~"));
        }
        return toDeliver.size();
    }

    public static synchronized boolean exportBookFromMcToDesktop(ItemStack stack, String authorFallback) {
        if (stack == null || stack.isEmpty()) return false;
        boolean isWritten = stack.is(Items.WRITTEN_BOOK);
        boolean isWritable = stack.is(Items.WRITABLE_BOOK);
        if (!isWritten && !isWritable) return false;

        CompoundTag tag = stack.getTag();
        if (tag == null || !tag.contains("pages", Tag.TAG_LIST)) return false;

        ListTag pagesTag = tag.getList("pages", Tag.TAG_STRING);
        List<String> pages = new ArrayList<>();
        for (int i = 0; i < pagesTag.size(); i++) {
            String raw = pagesTag.getString(i);
            String plain = raw;
            if (isWritten) {
                try {
                    Component comp = Component.Serializer.fromJson(raw);
                    if (comp != null) plain = comp.getString();
                } catch (Exception ignored) {}
            }
            if (plain != null && !plain.isBlank()) {
                pages.add(plain);
            }
        }
        if (pages.isEmpty()) return false;

        String title = tag.contains("title", Tag.TAG_STRING) ? tag.getString("title") : stack.getHoverName().getString();
        if (title.isBlank()) title = "来自MC的手信";
        String author = tag.contains("author", Tag.TAG_STRING) ? tag.getString("author") : authorFallback;
        if (author == null || author.isBlank()) author = "玩家";

        LettersData data = load();
        LetterEntry entry = new LetterEntry();
        entry.id = UUID.randomUUID().toString();
        entry.title = title;
        entry.author = author;
        entry.pages = pages;
        entry.createdAt = Instant.now().toString();
        entry.readByDesktop = false;
        data.fromMcToDesktop.add(entry);
        save(data);
        return true;
    }

    public static ItemStack buildWrittenBook(String title, String author, List<String> pages) {
        ItemStack stack = new ItemStack(Items.WRITTEN_BOOK);
        CompoundTag tag = stack.getOrCreateTag();
        String safeTitle = truncate(title == null || title.isBlank() ? "跨次元手信" : title, 32);
        String safeAuthor = truncate(author == null || author.isBlank() ? "桌面伴侣" : author, 16);
        tag.putString("title", safeTitle);
        tag.putString("author", safeAuthor);
        tag.putBoolean("resolved", true);

        ListTag pagesTag = new ListTag();
        List<String> normPages = paginateIfNeeded(pages);
        for (String p : normPages) {
            String json = Component.Serializer.toJson(Component.literal(p));
            pagesTag.add(StringTag.valueOf(json));
        }
        tag.put("pages", pagesTag);
        return stack;
    }

    public static Map<String, Object> getSummaryMap() {
        LettersData data = load();
        Map<String, Object> m = new LinkedHashMap<>();
        m.put("path", getLettersPath().toString());
        m.put("pendingToMcCount", data.pendingToMc.size());
        m.put("deliveredToMcCount", data.deliveredToMc.size());
        m.put("fromMcToDesktopCount", data.fromMcToDesktop.size());
        return m;
    }

    private static boolean tryInsertIntoNearbySnackBox(ServerPlayer player, ItemStack stack) {
        if (!(player.level() instanceof ServerLevel level)) return false;
        BlockPos center = player.blockPosition();
        int r = 12;
        for (int y = center.getY() - 4; y <= center.getY() + 4; y++) {
            for (int z = center.getZ() - r; z <= center.getZ() + r; z++) {
                for (int x = center.getX() - r; x <= center.getX() + r; x++) {
                    BlockPos pos = new BlockPos(x, y, z);
                    if (!level.isLoaded(pos)) continue;
                    BlockEntity be = level.getBlockEntity(pos);
                    if (be instanceof SnackBoxBlockEntity box) {
                        for (int slot = 0; slot < box.getContainerSize(); slot++) {
                            if (box.getItem(slot).isEmpty()) {
                                box.setItem(slot, stack);
                                return true;
                            }
                        }
                    }
                }
            }
        }
        return false;
    }

    private static List<String> paginateIfNeeded(@Nullable List<String> rawPages) {
        List<String> result = new ArrayList<>();
        if (rawPages != null) {
            for (String page : rawPages) {
                if (page == null || page.isBlank()) continue;
                String remaining = page.trim();
                while (remaining.length() > 210) {
                    int cut = remaining.lastIndexOf('\n', 210);
                    if (cut < 80) cut = 210;
                    result.add(remaining.substring(0, cut).trim());
                    remaining = remaining.substring(cut).trim();
                }
                if (!remaining.isEmpty()) result.add(remaining);
            }
        }
        if (result.isEmpty()) {
            result.add("见字如面。\n\n我在桌面这边一切安好，记得照顾好自己。");
        }
        return result;
    }

    private static String truncate(String s, int maxLen) {
        if (s == null) return "";
        return s.length() <= maxLen ? s : s.substring(0, maxLen);
    }
}
