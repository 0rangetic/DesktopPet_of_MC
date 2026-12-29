package com.desktoppet.bridge;

import com.google.gson.Gson;
import com.google.gson.GsonBuilder;
import com.google.gson.JsonArray;
import com.google.gson.JsonElement;
import com.google.gson.JsonObject;
import com.google.gson.JsonParser;
import net.minecraft.core.particles.ParticleTypes;
import net.minecraft.network.chat.Component;
import net.minecraft.server.level.ServerLevel;
import net.minecraft.server.level.ServerPlayer;
import net.minecraft.world.effect.MobEffect;
import net.minecraft.world.effect.MobEffectInstance;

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

/**
 * 跨次元日记与祝福共享存储（%LOCALAPPDATA%\DeskCraft\mc-cross-diary.json）。
 */
public final class CrossDimDiaryStorage {
    private static final Gson GSON = new GsonBuilder().setPrettyPrinting().create();
    private static final int MAX_FOOTPRINTS = 12;
    private static final int MAX_DESKTOP_NOTES = 5;

    public record PendingBlessing(String type, int durationSec, String reason) {}
    public record HomePos(String dimension, double x, double y, double z, String maidName) {}
    public record Footprint(String time, String track, String summary) {}

    public static final class DiarySnapshot {
        public final List<PendingBlessing> pendingBlessings = new ArrayList<>();
        public final List<String> desktopNotes = new ArrayList<>();
        public final List<Footprint> mcFootprints = new ArrayList<>();
        public HomePos homePos;
    }

    private CrossDimDiaryStorage() {}

    public static Path getDiaryPath() {
        String localAppData = System.getenv("LOCALAPPDATA");
        if (localAppData == null || localAppData.isBlank()) {
            localAppData = System.getProperty("user.home");
        }
        return Paths.get(localAppData, "DeskCraft", "mc-cross-diary.json");
    }

    public static synchronized DiarySnapshot load() {
        DiarySnapshot snap = new DiarySnapshot();
        Path file = getDiaryPath();
        if (!Files.exists(file)) return snap;
        try {
            String raw = Files.readString(file, StandardCharsets.UTF_8);
            if (raw.startsWith("\uFEFF")) raw = raw.substring(1);
            JsonObject root = JsonParser.parseString(raw).getAsJsonObject();
            if (root.has("pendingBlessings") && root.get("pendingBlessings").isJsonArray()) {
                for (JsonElement el : root.getAsJsonArray("pendingBlessings")) {
                    if (!el.isJsonObject()) continue;
                    JsonObject obj = el.getAsJsonObject();
                    String type = obj.has("type") ? obj.get("type").getAsString() : "";
                    int dur = obj.has("durationSec") ? obj.get("durationSec").getAsInt() : 600;
                    String reason = obj.has("reason") ? obj.get("reason").getAsString() : "";
                    if (!type.isBlank() && dur > 0) {
                        snap.pendingBlessings.add(new PendingBlessing(type, dur, reason));
                    }
                }
            }
            if (root.has("desktopNotes") && root.get("desktopNotes").isJsonArray()) {
                for (JsonElement el : root.getAsJsonArray("desktopNotes")) {
                    if (el.isJsonPrimitive()) {
                        String note = el.getAsString();
                        if (!note.isBlank()) snap.desktopNotes.add(note);
                    }
                }
            }
            if (root.has("mcFootprints") && root.get("mcFootprints").isJsonArray()) {
                for (JsonElement el : root.getAsJsonArray("mcFootprints")) {
                    if (!el.isJsonObject()) continue;
                    JsonObject obj = el.getAsJsonObject();
                    String time = obj.has("time") ? obj.get("time").getAsString() : "";
                    String track = obj.has("track") ? obj.get("track").getAsString() : "home";
                    String summary = obj.has("summary") ? obj.get("summary").getAsString() : "";
                    if (!summary.isBlank()) {
                        snap.mcFootprints.add(new Footprint(time, track, summary));
                    }
                }
            }
            if (root.has("homePos") && root.get("homePos").isJsonObject()) {
                JsonObject h = root.getAsJsonObject("homePos");
                String dim = h.has("dimension") ? h.get("dimension").getAsString() : "";
                double x = h.has("x") ? h.get("x").getAsDouble() : 0;
                double y = h.has("y") ? h.get("y").getAsDouble() : 64;
                double z = h.has("z") ? h.get("z").getAsDouble() : 0;
                String maid = h.has("maidName") ? h.get("maidName").getAsString() : "";
                if (!dim.isBlank()) {
                    snap.homePos = new HomePos(dim, x, y, z, maid);
                }
            }
        } catch (Exception e) {
            DesktopPetBridgeMod.LOGGER.warn("Failed to read mc-cross-diary.json: {}", e.getMessage());
        }
        return snap;
    }

    private static synchronized void save(DiarySnapshot snap) {
        Path file = getDiaryPath();
        JsonObject root = new JsonObject();

        JsonArray blessingsArr = new JsonArray();
        for (PendingBlessing b : snap.pendingBlessings) {
            JsonObject o = new JsonObject();
            o.addProperty("type", b.type());
            o.addProperty("durationSec", b.durationSec());
            o.addProperty("reason", b.reason() == null ? "" : b.reason());
            blessingsArr.add(o);
        }
        root.add("pendingBlessings", blessingsArr);

        JsonArray notesArr = new JsonArray();
        int noteStart = Math.max(0, snap.desktopNotes.size() - MAX_DESKTOP_NOTES);
        for (int i = noteStart; i < snap.desktopNotes.size(); i++) {
            notesArr.add(snap.desktopNotes.get(i));
        }
        root.add("desktopNotes", notesArr);

        JsonArray fpArr = new JsonArray();
        int fpStart = Math.max(0, snap.mcFootprints.size() - MAX_FOOTPRINTS);
        for (int i = fpStart; i < snap.mcFootprints.size(); i++) {
            Footprint fp = snap.mcFootprints.get(i);
            JsonObject o = new JsonObject();
            o.addProperty("time", fp.time());
            o.addProperty("track", fp.track());
            o.addProperty("summary", fp.summary());
            fpArr.add(o);
        }
        root.add("mcFootprints", fpArr);

        if (snap.homePos != null) {
            JsonObject h = new JsonObject();
            h.addProperty("dimension", snap.homePos.dimension());
            h.addProperty("x", snap.homePos.x());
            h.addProperty("y", snap.homePos.y());
            h.addProperty("z", snap.homePos.z());
            h.addProperty("maidName", snap.homePos.maidName() == null ? "" : snap.homePos.maidName());
            root.add("homePos", h);
        }

        root.addProperty("updatedAt", Instant.now().toString());

        try {
            Files.createDirectories(file.getParent());
            Path tmp = file.resolveSibling("mc-cross-diary.json.tmp");
            Files.writeString(tmp, GSON.toJson(root), StandardCharsets.UTF_8);
            Files.move(tmp, file, StandardCopyOption.REPLACE_EXISTING, StandardCopyOption.ATOMIC_MOVE);
        } catch (IOException e) {
            try {
                Files.writeString(file, GSON.toJson(root), StandardCharsets.UTF_8);
            } catch (IOException ignored) {}
        }
    }

    public static synchronized void updateHomePos(String dimension, double x, double y, double z, String maidName) {
        if (dimension == null || dimension.isBlank()) return;
        DiarySnapshot snap = load();
        snap.homePos = new HomePos(dimension, x, y, z, maidName == null ? "" : maidName);
        save(snap);
    }

    public static synchronized HomePos getHomePos() {
        return load().homePos;
    }

    public static synchronized void appendFootprint(String track, String summary) {
        if (summary == null || summary.isBlank()) return;
        DiarySnapshot snap = load();
        snap.mcFootprints.add(new Footprint(Instant.now().toString(), track == null ? "home" : track, summary));
        while (snap.mcFootprints.size() > MAX_FOOTPRINTS) {
            snap.mcFootprints.remove(0);
        }
        save(snap);
    }

    public static synchronized void queueBlessing(String type, int durationSec, String note) {
        DiarySnapshot snap = load();
        if (type != null && !type.isBlank() && durationSec > 0) {
            snap.pendingBlessings.add(new PendingBlessing(type, durationSec, note == null ? "" : note));
        }
        if (note != null && !note.isBlank()) {
            snap.desktopNotes.add(note);
            while (snap.desktopNotes.size() > MAX_DESKTOP_NOTES) {
                snap.desktopNotes.remove(0);
            }
        }
        save(snap);
    }

    public static synchronized void consumePendingForPlayer(ServerPlayer player) {
        if (player == null) return;
        DiarySnapshot snap = load();
        if (snap.pendingBlessings.isEmpty() && snap.desktopNotes.isEmpty()) return;

        List<PendingBlessing> blessings = new ArrayList<>(snap.pendingBlessings);
        List<String> notes = new ArrayList<>(snap.desktopNotes);
        snap.pendingBlessings.clear();
        snap.desktopNotes.clear();
        save(snap);

        boolean granted = false;
        for (PendingBlessing b : blessings) {
            if (applyBlessingToPlayer(player, b.type(), b.durationSec())) {
                granted = true;
            }
        }
        if (granted) {
            spawnHeartRing(player);
        }
        if (!notes.isEmpty()) {
            String latest = notes.get(notes.size() - 1);
            String maidPrefix = (snap.homePos != null && !snap.homePos.maidName().isBlank())
                    ? "§d[" + snap.homePos.maidName() + "] §f"
                    : "§d[桌面伴侣] §f";
            player.sendSystemMessage(Component.literal(maidPrefix + "欢迎回来！" + latest + "，我一直在这里陪着你呢~"));
        } else if (granted) {
            player.sendSystemMessage(Component.literal("§d[DeskCraft] §f已收到来自桌面的跨次元祝福！"));
        }
    }

    public static boolean applyBlessingToPlayer(ServerPlayer player, String type, int durationSec) {
        if (player == null || type == null || durationSec <= 0) return false;
        MobEffect effect = null;
        if ("homeward_bound".equalsIgnoreCase(type)) {
            effect = DesktopPetBridgeMod.HOMEWARD_BOUND.get();
        } else if ("maid_blessing".equalsIgnoreCase(type)) {
            effect = DesktopPetBridgeMod.MAID_BLESSING.get();
        }
        if (effect == null) return false;
        player.addEffect(new MobEffectInstance(effect, durationSec * 20, 0, false, true, true));
        return true;
    }

    public static void spawnHeartRing(ServerPlayer player) {
        if (player == null || !(player.level() instanceof ServerLevel serverLevel)) return;
        for (int i = 0; i < 10; i++) {
            double angle = (Math.PI * 2.0 * i) / 10.0;
            double px = player.getX() + Math.cos(angle) * 0.9;
            double py = player.getY() + 1.2;
            double pz = player.getZ() + Math.sin(angle) * 0.9;
            serverLevel.sendParticles(ParticleTypes.HEART, px, py, pz, 1, 0.05, 0.1, 0.05, 0.02);
        }
    }

    public static synchronized Map<String, Object> toApiMap() {
        DiarySnapshot snap = load();
        Map<String, Object> map = new LinkedHashMap<>();
        List<Map<String, Object>> fps = new ArrayList<>();
        for (Footprint fp : snap.mcFootprints) {
            Map<String, Object> item = new LinkedHashMap<>();
            item.put("time", fp.time());
            item.put("track", fp.track());
            item.put("summary", fp.summary());
            fps.add(item);
        }
        map.put("footprints", fps);
        if (snap.homePos != null) {
            Map<String, Object> h = new LinkedHashMap<>();
            h.put("dimension", snap.homePos.dimension());
            h.put("x", snap.homePos.x());
            h.put("y", snap.homePos.y());
            h.put("z", snap.homePos.z());
            h.put("maidName", snap.homePos.maidName());
            map.put("homePos", h);
        }
        return map;
    }
}
