package com.desktoppet.bridge;

import com.google.gson.Gson;
import com.google.gson.GsonBuilder;
import com.google.gson.JsonArray;
import com.google.gson.JsonElement;
import com.google.gson.JsonObject;
import com.google.gson.JsonParser;

import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.Paths;
import java.nio.file.StandardCopyOption;
import java.time.Instant;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

/**
 * 将次元零食箱的食物同步写入 %LOCALAPPDATA%\DesktopPet\mc-snack-pantry.json。
 */
public final class SnackPantryStorage {
    private static final Gson GSON = new GsonBuilder().setPrettyPrinting().create();

    public record SnackEntry(String itemId, String displayName, int count, int nutrition, float saturation) {}

    private SnackPantryStorage() {}

    public static Path getPantryPath() {
        String localAppData = System.getenv("LOCALAPPDATA");
        if (localAppData == null || localAppData.isBlank()) {
            localAppData = System.getProperty("user.home");
        }
        return Paths.get(localAppData, "DesktopPet", "mc-snack-pantry.json");
    }

    public static synchronized void addSnacks(List<SnackEntry> incoming) {
        if (incoming == null || incoming.isEmpty()) return;

        Path file = getPantryPath();
        Map<String, SnackEntry> merged = new LinkedHashMap<>();

        if (Files.exists(file)) {
            try {
                String raw = Files.readString(file, StandardCharsets.UTF_8);
                JsonObject root = JsonParser.parseString(raw).getAsJsonObject();
                if (root.has("items") && root.get("items").isJsonArray()) {
                    for (JsonElement el : root.getAsJsonArray("items")) {
                        JsonObject obj = el.getAsJsonObject();
                        String id = obj.get("itemId").getAsString();
                        String name = obj.has("displayName") ? obj.get("displayName").getAsString() : id;
                        int count = obj.has("count") ? obj.get("count").getAsInt() : 0;
                        int nutrition = obj.has("nutrition") ? obj.get("nutrition").getAsInt() : 2;
                        float sat = obj.has("saturation") ? obj.get("saturation").getAsFloat() : 0.3f;
                        if (count > 0) {
                            merged.put(id, new SnackEntry(id, name, count, nutrition, sat));
                        }
                    }
                }
            } catch (Exception e) {
                DesktopPetBridgeMod.LOGGER.warn("Failed to read existing mc-snack-pantry.json, recreating.", e);
            }
        }

        for (SnackEntry entry : incoming) {
            if (entry.count() <= 0) continue;
            SnackEntry prev = merged.get(entry.itemId());
            if (prev != null) {
                merged.put(entry.itemId(), new SnackEntry(
                        entry.itemId(),
                        entry.displayName(),
                        prev.count() + entry.count(),
                        entry.nutrition(),
                        entry.saturation()));
            } else {
                merged.put(entry.itemId(), entry);
            }
        }

        JsonObject out = new JsonObject();
        out.addProperty("updatedAtUtc", Instant.now().toString());
        JsonArray arr = new JsonArray();
        for (SnackEntry e : merged.values()) {
            JsonObject obj = new JsonObject();
            obj.addProperty("itemId", e.itemId());
            obj.addProperty("displayName", e.displayName());
            obj.addProperty("count", e.count());
            obj.addProperty("nutrition", e.nutrition());
            obj.addProperty("saturation", e.saturation());
            arr.add(obj);
        }
        out.add("items", arr);

        try {
            Files.createDirectories(file.getParent());
            Path tmp = file.resolveSibling(file.getFileName() + ".tmp");
            Files.writeString(tmp, GSON.toJson(out), StandardCharsets.UTF_8);
            try {
                Files.move(tmp, file, StandardCopyOption.REPLACE_EXISTING, StandardCopyOption.ATOMIC_MOVE);
            } catch (IOException atomicEx) {
                Files.move(tmp, file, StandardCopyOption.REPLACE_EXISTING);
            }
        } catch (IOException e) {
            DesktopPetBridgeMod.LOGGER.error("Failed to write mc-snack-pantry.json", e);
        }
    }
}
