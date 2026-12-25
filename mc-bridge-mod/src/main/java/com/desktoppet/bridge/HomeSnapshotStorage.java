package com.desktoppet.bridge;

import com.google.gson.Gson;
import com.google.gson.GsonBuilder;
import com.google.gson.JsonArray;
import com.google.gson.JsonObject;
import com.google.gson.JsonParser;
import net.minecraft.core.BlockPos;
import net.minecraft.resources.ResourceLocation;
import net.minecraft.server.MinecraftServer;
import net.minecraft.server.level.ServerLevel;
import net.minecraft.server.level.ServerPlayer;
import net.minecraft.world.entity.Entity;
import net.minecraft.world.level.block.state.BlockState;
import net.minecraft.world.level.block.state.properties.Property;
import net.minecraftforge.registries.ForgeRegistries;

import javax.annotation.Nullable;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.Paths;
import java.nio.file.StandardCopyOption;
import java.time.Instant;
import java.util.LinkedHashMap;
import java.util.Map;

/**
 * 存档家园微缩拓印（%LOCALAPPDATA%\DeskCraft\home-snapshot.json）：
 * 免装 Litematica，直接以绑定女仆为中心扫描周围 9x7x9 方块与属性并导出为桌面投影快照。
 */
public final class HomeSnapshotStorage {
    private static final Gson GSON = new GsonBuilder().create();

    public static final class CaptureResult {
        public final boolean ok;
        public final String message;
        public final int blockCount;
        public final long elapsedMs;
        public final String maidName;
        public final String sizeLabel;
        public final String filePath;

        public CaptureResult(boolean ok, String message, int blockCount, long elapsedMs, String maidName, String sizeLabel, String filePath) {
            this.ok = ok;
            this.message = message;
            this.blockCount = blockCount;
            this.elapsedMs = elapsedMs;
            this.maidName = maidName == null ? "" : maidName;
            this.sizeLabel = sizeLabel == null ? "" : sizeLabel;
            this.filePath = filePath == null ? "" : filePath;
        }

        public Map<String, Object> toMap() {
            Map<String, Object> m = new LinkedHashMap<>();
            m.put("ok", ok);
            m.put("message", message);
            m.put("blockCount", blockCount);
            m.put("elapsedMs", elapsedMs);
            m.put("maidName", maidName);
            m.put("size", sizeLabel);
            m.put("path", filePath);
            return m;
        }
    }

    private HomeSnapshotStorage() {}

    public static Path getSnapshotPath() {
        String localAppData = System.getenv("LOCALAPPDATA");
        if (localAppData == null || localAppData.isBlank()) {
            localAppData = System.getProperty("user.home");
        }
        return Paths.get(localAppData, "DeskCraft", "home-snapshot.json");
    }

    public static CaptureResult capture(MinecraftServer server, @Nullable String maidUuid, int radiusXZ) {
        if (server == null) {
            return new CaptureResult(false, "MinecraftServer 未就绪", 0, 0, "", "", getSnapshotPath().toString());
        }
        long startNs = System.nanoTime();
        int r = Math.max(2, Math.min(5, radiusXZ));
        int minDy = -2;
        int maxDy = 4;
        int sizeX = r * 2 + 1;
        int sizeY = maxDy - minDy + 1;
        int sizeZ = r * 2 + 1;

        Entity targetEntity = findTargetMaid(server, maidUuid);
        String maidName = "";
        String resolvedUuid = maidUuid == null ? "" : maidUuid;
        if (targetEntity != null) {
            Map<String, Object> info = MaidReflectionHelper.readMaidInfo(targetEntity);
            Object n = info.get("name");
            maidName = n != null ? n.toString() : "";
            resolvedUuid = targetEntity.getUUID().toString();
        } else {
            ServerPlayer fallbackPlayer = server.getPlayerList().getPlayers().isEmpty() ? null : server.getPlayerList().getPlayers().get(0);
            if (fallbackPlayer == null) {
                return new CaptureResult(false, "未找到已加载的绑定女仆或在线玩家", 0, 0, "", "", getSnapshotPath().toString());
            }
            targetEntity = fallbackPlayer;
            maidName = fallbackPlayer.getName().getString();
        }

        if (!(targetEntity.level() instanceof ServerLevel level)) {
            return new CaptureResult(false, "目标实体不在有效服务端维度中", 0, 0, maidName, "", getSnapshotPath().toString());
        }

        BlockPos center = targetEntity.blockPosition();
        int minX = center.getX() - r;
        int minY = Math.max(level.getMinBuildHeight(), center.getY() + minDy);
        int minZ = center.getZ() - r;
        int maxY = Math.min(level.getMaxBuildHeight() - 1, center.getY() + maxDy);
        int actualSizeY = Math.max(1, maxY - minY + 1);

        JsonArray blocksArr = new JsonArray();
        BlockPos.MutableBlockPos cursor = new BlockPos.MutableBlockPos();
        for (int y = minY; y <= maxY; y++) {
            for (int z = minZ; z <= center.getZ() + r; z++) {
                for (int x = minX; x <= center.getX() + r; x++) {
                    cursor.set(x, y, z);
                    BlockState state = level.getBlockState(cursor);
                    if (state.isAir()) continue;
                    ResourceLocation key = ForgeRegistries.BLOCKS.getKey(state.getBlock());
                    if (key == null) continue;

                    JsonObject b = new JsonObject();
                    b.addProperty("x", x - minX);
                    b.addProperty("y", y - minY);
                    b.addProperty("z", z - minZ);
                    b.addProperty("name", key.toString());

                    if (!state.getValues().isEmpty()) {
                        JsonObject propsObj = new JsonObject();
                        for (Map.Entry<Property<?>, Comparable<?>> entry : state.getValues().entrySet()) {
                            Property<?> prop = entry.getKey();
                            propsObj.addProperty(prop.getName(), getPropertyValueName(prop, entry.getValue()));
                        }
                        b.add("props", propsObj);
                    }
                    blocksArr.add(b);
                }
            }
        }

        JsonObject root = new JsonObject();
        root.addProperty("version", 1);
        root.addProperty("world", server.getWorldData().getLevelName());
        root.addProperty("dimension", level.dimension().location().toString());
        root.addProperty("maidUuid", resolvedUuid);
        root.addProperty("maidName", maidName);
        root.addProperty("sizeX", sizeX);
        root.addProperty("sizeY", actualSizeY);
        root.addProperty("sizeZ", sizeZ);
        root.addProperty("capturedAt", Instant.now().toString());

        JsonObject anchor = new JsonObject();
        anchor.addProperty("x", targetEntity.getX() - minX);
        anchor.addProperty("y", targetEntity.getY() - minY);
        anchor.addProperty("z", targetEntity.getZ() - minZ);
        anchor.addProperty("yawDeg", targetEntity.getYRot());
        anchor.addProperty("name", maidName);
        root.add("anchor", anchor);
        root.add("blocks", blocksArr);

        Path path = getSnapshotPath();
        try {
            Files.createDirectories(path.getParent());
            Path tmp = path.resolveSibling("home-snapshot.json.tmp");
            Files.writeString(tmp, GSON.toJson(root), StandardCharsets.UTF_8);
            Files.move(tmp, path, StandardCopyOption.REPLACE_EXISTING, StandardCopyOption.ATOMIC_MOVE);
        } catch (IOException e) {
            try {
                Files.writeString(path, GSON.toJson(root), StandardCharsets.UTF_8);
            } catch (IOException ex) {
                return new CaptureResult(false, "写入快照文件失败: " + ex.getMessage(), 0, 0, maidName, "", path.toString());
            }
        }

        long elapsedMs = Math.max(1L, (System.nanoTime() - startNs) / 1_000_000L);
        String sizeLabel = sizeX + "×" + actualSizeY + "×" + sizeZ;
        return new CaptureResult(true,
                "已拓印「" + (maidName.isBlank() ? "家园" : maidName) + "」周围 " + sizeLabel + "（" + blocksArr.size() + " 块方块，耗时 " + elapsedMs + " ms）",
                blocksArr.size(), elapsedMs, maidName, sizeLabel, path.toString());
    }

    public static Map<String, Object> getStatusMap() {
        Map<String, Object> m = new LinkedHashMap<>();
        Path path = getSnapshotPath();
        m.put("path", path.toString());
        if (!Files.exists(path)) {
            m.put("exists", false);
            return m;
        }
        try {
            String raw = Files.readString(path, StandardCharsets.UTF_8);
            JsonObject root = JsonParser.parseString(raw).getAsJsonObject();
            m.put("exists", true);
            m.put("world", root.has("world") ? root.get("world").getAsString() : "");
            m.put("maidName", root.has("maidName") ? root.get("maidName").getAsString() : "");
            m.put("capturedAt", root.has("capturedAt") ? root.get("capturedAt").getAsString() : "");
            int sx = root.has("sizeX") ? root.get("sizeX").getAsInt() : 0;
            int sy = root.has("sizeY") ? root.get("sizeY").getAsInt() : 0;
            int sz = root.has("sizeZ") ? root.get("sizeZ").getAsInt() : 0;
            m.put("size", sx + "×" + sy + "×" + sz);
            m.put("blockCount", root.has("blocks") && root.get("blocks").isJsonArray() ? root.getAsJsonArray("blocks").size() : 0);
        } catch (Exception e) {
            m.put("exists", true);
            m.put("error", e.getMessage());
        }
        return m;
    }

    @Nullable
    private static Entity findTargetMaid(MinecraftServer server, @Nullable String maidUuid) {
        Entity firstMaid = null;
        for (ServerLevel level : server.getAllLevels()) {
            for (Entity e : level.getAllEntities()) {
                if (!MaidReflectionHelper.isMaid(e)) continue;
                if (firstMaid == null) firstMaid = e;
                if (maidUuid != null && !maidUuid.isBlank() && maidUuid.equalsIgnoreCase(e.getUUID().toString())) {
                    return e;
                }
            }
        }
        return firstMaid;
    }

    @SuppressWarnings("unchecked")
    private static <T extends Comparable<T>> String getPropertyValueName(Property<T> prop, Comparable<?> value) {
        return prop.getName((T) value);
    }
}
