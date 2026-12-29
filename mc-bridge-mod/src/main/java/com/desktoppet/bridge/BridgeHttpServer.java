package com.desktoppet.bridge;

import com.google.gson.Gson;
import com.google.gson.GsonBuilder;
import com.google.gson.JsonObject;
import com.google.gson.JsonParser;
import com.sun.net.httpserver.HttpExchange;
import com.sun.net.httpserver.HttpServer;
import net.minecraft.network.chat.Component;
import net.minecraft.server.MinecraftServer;
import net.minecraft.server.level.ServerLevel;
import net.minecraft.server.level.ServerPlayer;
import net.minecraft.world.entity.Entity;

import java.io.IOException;
import java.io.InputStreamReader;
import java.io.OutputStream;
import java.net.InetAddress;
import java.net.InetSocketAddress;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.UUID;
import java.util.concurrent.CompletableFuture;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.TimeUnit;

/**
 * 仅监听 127.0.0.1:28945 的本地 HTTP 桥接服务。
 */
public class BridgeHttpServer {
    public static final int PORT = 28945;
    private static final Gson GSON = new GsonBuilder().create();

    private final MinecraftServer mcServer;
    private HttpServer httpServer;
    private ExecutorService executor;

    public BridgeHttpServer(MinecraftServer mcServer) {
        this.mcServer = mcServer;
    }

    public void start() {
        try {
            InetSocketAddress addr = new InetSocketAddress(InetAddress.getByName("127.0.0.1"), PORT);
            httpServer = HttpServer.create(addr, 8);
            executor = Executors.newFixedThreadPool(2, r -> {
                Thread t = new Thread(r, "DeskCraft-Bridge-HTTP");
                t.setDaemon(true);
                return t;
            });
            httpServer.setExecutor(executor);
            httpServer.createContext("/status", this::handleStatus);
            httpServer.createContext("/maids", this::handleMaids);
            httpServer.createContext("/maid/favorability", this::handleFavorability);
            httpServer.createContext("/maid/feed", this::handleFeed);
            httpServer.createContext("/bless", this::handleBless);
            httpServer.createContext("/diary", this::handleDiary);
            httpServer.createContext("/passport", this::handlePassport);
            httpServer.createContext("/passport/export", this::handlePassportExport);
            httpServer.createContext("/passport/import", this::handlePassportImport);
            httpServer.createContext("/home/snapshot", this::handleHomeSnapshot);
            httpServer.createContext("/letters", this::handleLetters);
            httpServer.createContext("/letters/send", this::handleLettersSend);
            httpServer.start();
            DesktopPetBridgeMod.LOGGER.info("DesktopPet Bridge HTTP listening on 127.0.0.1:{}", PORT);
        } catch (IOException e) {
            DesktopPetBridgeMod.LOGGER.error("Failed to start BridgeHttpServer on port {}", PORT, e);
        }
    }

    public void stop() {
        if (httpServer != null) {
            httpServer.stop(0);
            httpServer = null;
            DesktopPetBridgeMod.LOGGER.info("DesktopPet Bridge HTTP stopped.");
        }
        if (executor != null) {
            executor.shutdownNow();
            executor = null;
        }
    }

    private void handleStatus(HttpExchange ex) throws IOException {
        if (!"GET".equalsIgnoreCase(ex.getRequestMethod())) {
            sendJson(ex, 405, Map.of("error", "Method not allowed"));
            return;
        }
        Map<String, Object> resp = new LinkedHashMap<>();
        resp.put("online", true);
        resp.put("world", mcServer.getWorldData().getLevelName());
        resp.put("version", "1.3.0");
        sendJson(ex, 200, resp);
    }

    private void handleMaids(HttpExchange ex) throws IOException {
        if (!"GET".equalsIgnoreCase(ex.getRequestMethod())) {
            sendJson(ex, 405, Map.of("error", "Method not allowed"));
            return;
        }
        try {
            CompletableFuture<List<Map<String, Object>>> fut = new CompletableFuture<>();
            mcServer.execute(() -> {
                try {
                    List<Map<String, Object>> list = new ArrayList<>();
                    boolean homeUpdated = false;
                    for (ServerLevel level : mcServer.getAllLevels()) {
                        for (Entity entity : level.getAllEntities()) {
                            if (MaidReflectionHelper.isMaid(entity)) {
                                Map<String, Object> info = MaidReflectionHelper.readMaidInfo(entity);
                                String dim = level.dimension().location().toString();
                                info.put("dimension", dim);
                                list.add(info);
                                if (!homeUpdated) {
                                    String maidName = info.get("name") != null ? info.get("name").toString() : "";
                                    CrossDimDiaryStorage.updateHomePos(dim, entity.getX(), entity.getY(), entity.getZ(), maidName);
                                    homeUpdated = true;
                                }
                            }
                        }
                    }
                    fut.complete(list);
                } catch (Throwable t) {
                    fut.completeExceptionally(t);
                }
            });
            List<Map<String, Object>> maids = fut.get(3, TimeUnit.SECONDS);
            Map<String, Object> resp = new LinkedHashMap<>();
            resp.put("online", true);
            resp.put("world", mcServer.getWorldData().getLevelName());
            resp.put("maids", maids);
            sendJson(ex, 200, resp);
        } catch (Exception e) {
            sendJson(ex, 500, Map.of("error", e.getMessage() == null ? "internal error" : e.getMessage()));
        }
    }

    private void handleFavorability(HttpExchange ex) throws IOException {
        if (!"POST".equalsIgnoreCase(ex.getRequestMethod())) {
            sendJson(ex, 405, Map.of("error", "Method not allowed"));
            return;
        }
        JsonObject body = readJsonBody(ex);
        if (body == null || !body.has("uuid")) {
            sendJson(ex, 400, Map.of("error", "Missing uuid"));
            return;
        }
        String uuidStr = body.get("uuid").getAsString();
        int delta = body.has("delta") ? body.get("delta").getAsInt() : 0;

        try {
            CompletableFuture<Map<String, Object>> fut = new CompletableFuture<>();
            mcServer.execute(() -> {
                try {
                    Entity target = findMaidByUuid(uuidStr);
                    if (target == null) {
                        fut.complete(null);
                        return;
                    }
                    MaidReflectionHelper.addFavorability(target, delta);
                    fut.complete(MaidReflectionHelper.readMaidInfo(target));
                } catch (Throwable t) {
                    fut.completeExceptionally(t);
                }
            });
            Map<String, Object> info = fut.get(3, TimeUnit.SECONDS);
            if (info == null) {
                sendJson(ex, 404, Map.of("error", "Maid not loaded or not found"));
            } else {
                sendJson(ex, 200, Map.of("ok", true, "maid", info));
            }
        } catch (Exception e) {
            sendJson(ex, 500, Map.of("error", e.getMessage() == null ? "internal error" : e.getMessage()));
        }
    }

    private void handleFeed(HttpExchange ex) throws IOException {
        if (!"POST".equalsIgnoreCase(ex.getRequestMethod())) {
            sendJson(ex, 405, Map.of("error", "Method not allowed"));
            return;
        }
        JsonObject body = readJsonBody(ex);
        if (body == null || !body.has("uuid")) {
            sendJson(ex, 400, Map.of("error", "Missing uuid"));
            return;
        }
        String uuidStr = body.get("uuid").getAsString();
        int nutrition = body.has("nutrition") ? body.get("nutrition").getAsInt() : 4;
        float saturation = body.has("saturation") ? body.get("saturation").getAsFloat() : 0.4f;
        int favDelta = body.has("favorabilityDelta") ? body.get("favorabilityDelta").getAsInt() : 2;

        try {
            CompletableFuture<Map<String, Object>> fut = new CompletableFuture<>();
            mcServer.execute(() -> {
                try {
                    Entity target = findMaidByUuid(uuidStr);
                    if (target == null) {
                        fut.complete(null);
                        return;
                    }
                    fut.complete(MaidReflectionHelper.feedMaid(target, nutrition, saturation, favDelta));
                } catch (Throwable t) {
                    fut.completeExceptionally(t);
                }
            });
            Map<String, Object> info = fut.get(3, TimeUnit.SECONDS);
            if (info == null) {
                sendJson(ex, 404, Map.of("error", "Maid not loaded or not found"));
            } else {
                sendJson(ex, 200, Map.of("ok", true, "maid", info));
            }
        } catch (Exception e) {
            sendJson(ex, 500, Map.of("error", e.getMessage() == null ? "internal error" : e.getMessage()));
        }
    }

    private void handleBless(HttpExchange ex) throws IOException {
        if (!"POST".equalsIgnoreCase(ex.getRequestMethod())) {
            sendJson(ex, 405, Map.of("error", "Method not allowed"));
            return;
        }
        JsonObject body = readJsonBody(ex);
        if (body == null || !body.has("type")) {
            sendJson(ex, 400, Map.of("error", "Missing blessing type"));
            return;
        }
        String type = body.get("type").getAsString();
        int durationSec = body.has("durationSec") ? Math.max(30, Math.min(3600, body.get("durationSec").getAsInt())) : 600;
        String note = body.has("note") ? body.get("note").getAsString() : "";

        try {
            CompletableFuture<Boolean> fut = new CompletableFuture<>();
            mcServer.execute(() -> {
                try {
                    List<ServerPlayer> players = mcServer.getPlayerList().getPlayers();
                    if (players.isEmpty()) {
                        CrossDimDiaryStorage.queueBlessing(type, durationSec, note);
                        fut.complete(false);
                        return;
                    }
                    boolean anyApplied = false;
                    for (ServerPlayer player : players) {
                        if (CrossDimDiaryStorage.applyBlessingToPlayer(player, type, durationSec)) {
                            CrossDimDiaryStorage.spawnHeartRing(player);
                            anyApplied = true;
                        }
                    }
                    if (anyApplied && !note.isBlank()) {
                        for (ServerPlayer player : players) {
                            player.sendSystemMessage(Component.literal("§d[DeskCraft] §f" + note + "，已为你送上跨次元祝福~"));
                        }
                    }
                    fut.complete(anyApplied);
                } catch (Throwable t) {
                    fut.completeExceptionally(t);
                }
            });
            boolean immediate = fut.get(3, TimeUnit.SECONDS);
            sendJson(ex, 200, Map.of("ok", true, "immediate", immediate));
        } catch (Exception e) {
            sendJson(ex, 500, Map.of("error", e.getMessage() == null ? "internal error" : e.getMessage()));
        }
    }

    private void handleDiary(HttpExchange ex) throws IOException {
        if (!"GET".equalsIgnoreCase(ex.getRequestMethod())) {
            sendJson(ex, 405, Map.of("error", "Method not allowed"));
            return;
        }
        Map<String, Object> resp = CrossDimDiaryStorage.toApiMap();
        resp.put("ok", true);
        sendJson(ex, 200, resp);
    }

    private void handlePassport(HttpExchange ex) throws IOException {
        if (!"GET".equalsIgnoreCase(ex.getRequestMethod())) {
            sendJson(ex, 405, Map.of("error", "Method not allowed"));
            return;
        }
        Map<String, Object> resp = PassportStorage.statusMap();
        resp.put("ok", true);
        sendJson(ex, 200, resp);
    }

    private void handlePassportExport(HttpExchange ex) throws IOException {
        handlePassportAction(ex, true);
    }

    private void handlePassportImport(HttpExchange ex) throws IOException {
        handlePassportAction(ex, false);
    }

    private void handlePassportAction(HttpExchange ex, boolean isExport) throws IOException {
        if (!"POST".equalsIgnoreCase(ex.getRequestMethod())) {
            sendJson(ex, 405, Map.of("error", "Method not allowed"));
            return;
        }
        try {
            CompletableFuture<PassportStorage.Result> fut = new CompletableFuture<>();
            mcServer.execute(() -> {
                try {
                    List<ServerPlayer> players = mcServer.getPlayerList().getPlayers();
                    if (players.isEmpty()) {
                        fut.complete(PassportStorage.Result.fail("没有在线玩家。", List.of()));
                        return;
                    }
                    ServerPlayer player = players.get(0);
                    PassportStorage.Result res = isExport
                            ? PassportStorage.exportHeld(player)
                            : PassportStorage.importTo(player);
                    if (res.ok) {
                        player.sendSystemMessage(Component.literal("§a[DeskCraft] " + res.message));
                    } else {
                        player.sendSystemMessage(Component.literal("§c[DeskCraft] " + res.message));
                        for (String b : res.blockers) {
                            player.sendSystemMessage(Component.literal("§c  - " + b));
                        }
                    }
                    fut.complete(res);
                } catch (Throwable t) {
                    fut.completeExceptionally(t);
                }
            });
            PassportStorage.Result res = fut.get(3, TimeUnit.SECONDS);
            sendJson(ex, 200, res.toApiMap());
        } catch (Exception e) {
            sendJson(ex, 200, Map.of("ok", false, "error", e.getMessage() == null ? "internal error" : e.getMessage()));
        }
    }

    private void handleHomeSnapshot(HttpExchange ex) throws IOException {
        if ("GET".equalsIgnoreCase(ex.getRequestMethod())) {
            sendJson(ex, 200, HomeSnapshotStorage.getStatusMap());
            return;
        }
        if (!"POST".equalsIgnoreCase(ex.getRequestMethod())) {
            sendJson(ex, 405, Map.of("error", "Method not allowed"));
            return;
        }
        JsonObject body = readJsonBody(ex);
        String maidUuid = body != null && body.has("maidUuid") ? body.get("maidUuid").getAsString() : "";
        int radius = body != null && body.has("radius") ? body.get("radius").getAsInt() : 4;
        try {
            CompletableFuture<HomeSnapshotStorage.CaptureResult> fut = new CompletableFuture<>();
            mcServer.execute(() -> {
                try {
                    fut.complete(HomeSnapshotStorage.capture(mcServer, maidUuid, radius));
                } catch (Throwable t) {
                    fut.completeExceptionally(t);
                }
            });
            HomeSnapshotStorage.CaptureResult res = fut.get(5, TimeUnit.SECONDS);
            sendJson(ex, 200, res.toMap());
        } catch (Exception e) {
            sendJson(ex, 200, Map.of("ok", false, "error", e.getMessage() == null ? "internal error" : e.getMessage()));
        }
    }

    private void handleLetters(HttpExchange ex) throws IOException {
        if (!"GET".equalsIgnoreCase(ex.getRequestMethod())) {
            sendJson(ex, 405, Map.of("error", "Method not allowed"));
            return;
        }
        sendJson(ex, 200, CrossDimLetterStorage.getSummaryMap());
    }

    private void handleLettersSend(HttpExchange ex) throws IOException {
        if (!"POST".equalsIgnoreCase(ex.getRequestMethod())) {
            sendJson(ex, 405, Map.of("error", "Method not allowed"));
            return;
        }
        JsonObject body = readJsonBody(ex);
        if (body == null) {
            sendJson(ex, 400, Map.of("ok", false, "error", "Invalid JSON"));
            return;
        }
        String id = body.has("id") ? body.get("id").getAsString() : "";
        String title = body.has("title") ? body.get("title").getAsString() : "跨次元手信";
        String author = body.has("author") ? body.get("author").getAsString() : "桌面伴侣";
        String reason = body.has("reason") ? body.get("reason").getAsString() : "";
        List<String> pages = new ArrayList<>();
        if (body.has("pages") && body.get("pages").isJsonArray()) {
            for (var el : body.getAsJsonArray("pages")) {
                if (el.isJsonPrimitive()) pages.add(el.getAsString());
            }
        }
        boolean queued = CrossDimLetterStorage.queueLetterToMc(id, title, author, pages, reason);
        if (!queued) {
            sendJson(ex, 200, Map.of("ok", true, "delivered", false, "duplicate", true));
            return;
        }
        try {
            CompletableFuture<Integer> fut = new CompletableFuture<>();
            mcServer.execute(() -> {
                int delivered = 0;
                List<ServerPlayer> players = mcServer.getPlayerList().getPlayers();
                if (!players.isEmpty()) {
                    delivered = CrossDimLetterStorage.deliverPendingToPlayer(players.get(0));
                }
                fut.complete(delivered);
            });
            int count = fut.get(3, TimeUnit.SECONDS);
            sendJson(ex, 200, Map.of("ok", true, "delivered", count > 0, "count", count));
        } catch (Exception e) {
            sendJson(ex, 200, Map.of("ok", true, "delivered", false));
        }
    }

    private Entity findMaidByUuid(String uuidStr) {
        UUID uuid;
        try {
            uuid = UUID.fromString(uuidStr);
        } catch (IllegalArgumentException e) {
            return null;
        }
        for (ServerLevel level : mcServer.getAllLevels()) {
            Entity e = level.getEntity(uuid);
            if (MaidReflectionHelper.isMaid(e)) {
                return e;
            }
        }
        return null;
    }

    private static JsonObject readJsonBody(HttpExchange ex) {
        try (InputStreamReader reader = new InputStreamReader(ex.getRequestBody(), StandardCharsets.UTF_8)) {
            return JsonParser.parseReader(reader).getAsJsonObject();
        } catch (Exception e) {
            return null;
        }
    }

    private static void sendJson(HttpExchange ex, int status, Object payload) throws IOException {
        byte[] bytes = GSON.toJson(payload).getBytes(StandardCharsets.UTF_8);
        ex.getResponseHeaders().set("Content-Type", "application/json; charset=utf-8");
        ex.sendResponseHeaders(status, bytes.length);
        try (OutputStream os = ex.getResponseBody()) {
            os.write(bytes);
        }
    }
}
