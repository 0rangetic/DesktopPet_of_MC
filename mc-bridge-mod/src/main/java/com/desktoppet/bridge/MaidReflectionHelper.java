package com.desktoppet.bridge;

import net.minecraft.world.entity.Entity;
import net.minecraft.world.entity.LivingEntity;
import net.minecraft.world.entity.TamableAnimal;
import net.minecraft.world.inventory.AbstractContainerMenu;
import net.minecraftforge.items.IItemHandler;
import net.minecraftforge.items.IItemHandlerModifiable;

import java.lang.reflect.Method;
import java.util.ArrayList;
import java.util.Collections;
import java.util.IdentityHashMap;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.UUID;

/**
 * 反射访问车万女仆 (EntityMaid / FavorabilityManager)，避免硬编码编译期依赖。
 */
public final class MaidReflectionHelper {
    private static final String MAID_CLASS_NAME = "com.github.tartaricacid.touhoulittlemaid.entity.passive.EntityMaid";
    private static Class<?> maidClass;
    private static boolean initialized;

    private MaidReflectionHelper() {}

    public static boolean isMaid(Entity entity) {
        if (entity == null) return false;
        ensureInit();
        return maidClass != null && maidClass.isInstance(entity);
    }

    private static synchronized void ensureInit() {
        if (initialized) return;
        initialized = true;
        try {
            maidClass = Class.forName(MAID_CLASS_NAME);
        } catch (ClassNotFoundException e) {
            maidClass = null;
        }
    }

    public static Map<String, Object> readMaidInfo(Entity entity) {
        Map<String, Object> map = new LinkedHashMap<>();
        map.put("uuid", entity.getUUID().toString());
        map.put("name", entity.getDisplayName().getString());

        String modelId = invokeString(entity, "getModelId", "");
        boolean isYsm = invokeBoolean(entity, "isYsmModel", false);
        String ysmModelId = invokeString(entity, "getYsmModelId", "");
        String ysmTex = invokeString(entity, "getYsmModelTexture", "");
        int fav = invokeInt(entity, "getFavorability", 0);
        int hunger = invokeInt(entity, "getHunger", 0);
        int exp = invokeInt(entity, "getExperience", 0);
        boolean sitting = invokeBoolean(entity, "isMaidInSittingPose", false);
        boolean isHome = invokeBoolean(entity, "isHomeModeEnable", false);

        int favLevel = computeLevel(fav);
        Object favMgr = invokeObj(entity, "getFavorabilityManager");
        if (favMgr != null) {
            favLevel = invokeInt(favMgr, "getLevel", favLevel);
        }

        String taskUid = "";
        Object taskObj = invokeObj(entity, "getTask");
        if (taskObj != null) {
            Object uid = invokeObj(taskObj, "getUid");
            if (uid != null) {
                taskUid = uid.toString();
            }
        }

        float health = 20f;
        float maxHealth = 20f;
        if (entity instanceof LivingEntity living) {
            health = living.getHealth();
            maxHealth = living.getMaxHealth();
        }

        map.put("modelId", modelId);
        map.put("isYsm", isYsm);
        map.put("ysmModelId", ysmModelId);
        map.put("ysmModelTexture", ysmTex);
        map.put("favorability", fav);
        map.put("favorabilityLevel", favLevel);
        map.put("hunger", hunger);
        map.put("health", Math.round(health * 10f) / 10f);
        map.put("maxHealth", Math.round(maxHealth * 10f) / 10f);
        map.put("experience", exp);
        map.put("task", taskUid);
        map.put("sitting", sitting);
        map.put("isHome", isHome);
        return map;
    }

    public static int addFavorability(Entity entity, int delta) {
        if (!isMaid(entity)) return 0;
        Object favMgr = invokeObj(entity, "getFavorabilityManager");
        if (favMgr != null && delta != 0) {
            try {
                if (delta > 0) {
                    Method addM = favMgr.getClass().getMethod("add", int.class);
                    addM.invoke(favMgr, delta);
                } else {
                    Method redM = favMgr.getClass().getMethod("reduce", int.class);
                    redM.invoke(favMgr, -delta);
                }
            } catch (Exception e) {
                DesktopPetBridgeMod.LOGGER.warn("Failed to update maid favorability", e);
            }
        }
        return invokeInt(entity, "getFavorability", 0);
    }

    public static Map<String, Object> feedMaid(Entity entity, int nutrition, float saturation, int favDelta) {
        if (isMaid(entity)) {
            int curHunger = invokeInt(entity, "getHunger", 0);
            int nextHunger = Math.min(20, Math.max(0, curHunger + Math.max(1, nutrition)));
            invokeVoidInt(entity, "setHunger", nextHunger);

            if (entity instanceof LivingEntity living) {
                float heal = Math.max(1.0f, nutrition * 0.5f + saturation);
                if (living.getHealth() < living.getMaxHealth()) {
                    living.heal(heal);
                }
            }
            if (favDelta != 0) {
                addFavorability(entity, favDelta);
            }
        }
        return readMaidInfo(entity);
    }

    public static Entity getContainerMaid(AbstractContainerMenu menu) {
        if (menu == null) return null;
        String clsName = menu.getClass().getName();
        if (!clsName.startsWith("com.github.tartaricacid.touhoulittlemaid.inventory.container.")) {
            return null;
        }
        Object res = invokeObj(menu, "getMaid");
        if (res instanceof Entity entity && isMaid(entity)) {
            return entity;
        }
        return null;
    }

    public static List<IItemHandlerModifiable> getMaidItemHandlers(Entity maid) {
        if (!isMaid(maid)) return List.of();
        List<IItemHandlerModifiable> handlers = new ArrayList<>();
        Set<Object> seen = Collections.newSetFromMap(new IdentityHashMap<>());
        String[] methods = {"getMaidInv", "getMaidBauble", "getHideInv", "getTaskInv", "getAvailableBackpackInv"};
        for (String name : methods) {
            Object obj = invokeObj(maid, name);
            if (obj instanceof IItemHandlerModifiable mod && seen.add(mod)) {
                handlers.add(mod);
            }
        }
        return handlers;
    }

    public static IItemHandler getMaidInsertHandler(Entity maid) {
        if (!isMaid(maid)) return null;
        Object backpack = invokeObj(maid, "getAvailableBackpackInv");
        if (backpack instanceof IItemHandler handler) {
            return handler;
        }
        Object inv = invokeObj(maid, "getMaidInv");
        if (inv instanceof IItemHandler handler) {
            return handler;
        }
        return null;
    }

    public static UUID getMaidOwnerUuid(Entity maid) {
        if (maid instanceof TamableAnimal tamable) {
            return tamable.getOwnerUUID();
        }
        return null;
    }

    private static int computeLevel(int fav) {
        if (fav >= 384) return 3;
        if (fav >= 192) return 2;
        if (fav >= 64) return 1;
        return 0;
    }

    private static Object invokeObj(Object target, String method) {
        try {
            Method m = target.getClass().getMethod(method);
            return m.invoke(target);
        } catch (Exception e) {
            return null;
        }
    }

    private static String invokeString(Object target, String method, String fallback) {
        Object res = invokeObj(target, method);
        return res != null ? res.toString() : fallback;
    }

    private static int invokeInt(Object target, String method, int fallback) {
        Object res = invokeObj(target, method);
        return res instanceof Number n ? n.intValue() : fallback;
    }

    private static boolean invokeBoolean(Object target, String method, boolean fallback) {
        Object res = invokeObj(target, method);
        return res instanceof Boolean b ? b : fallback;
    }

    private static void invokeVoidInt(Object target, String method, int arg) {
        try {
            Method m = target.getClass().getMethod(method, int.class);
            m.invoke(target, arg);
        } catch (Exception e) {
            DesktopPetBridgeMod.LOGGER.warn("Failed to invoke {}({})", method, arg, e);
        }
    }
}
