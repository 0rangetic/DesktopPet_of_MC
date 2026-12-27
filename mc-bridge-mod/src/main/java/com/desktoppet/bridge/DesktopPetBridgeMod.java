package com.desktoppet.bridge;

import com.mojang.logging.LogUtils;
import net.minecraft.client.gui.screens.MenuScreens;
import net.minecraft.world.effect.MobEffect;
import net.minecraft.world.effect.MobEffectCategory;
import net.minecraft.world.inventory.MenuType;
import net.minecraft.world.item.BlockItem;
import net.minecraft.world.item.CreativeModeTabs;
import net.minecraft.world.item.Item;
import net.minecraft.world.level.block.Block;
import net.minecraft.world.level.block.SoundType;
import net.minecraft.world.level.block.entity.BlockEntityType;
import net.minecraft.world.level.block.state.BlockBehaviour;
import net.minecraft.world.level.material.MapColor;
import net.minecraft.ChatFormatting;
import net.minecraft.commands.Commands;
import net.minecraft.network.chat.Component;
import net.minecraft.server.level.ServerPlayer;
import net.minecraftforge.api.distmarker.Dist;
import net.minecraftforge.common.MinecraftForge;
import net.minecraftforge.common.extensions.IForgeMenuType;
import net.minecraftforge.event.BuildCreativeModeTabContentsEvent;
import net.minecraftforge.event.RegisterCommandsEvent;
import net.minecraftforge.event.entity.player.ItemTooltipEvent;
import net.minecraftforge.event.server.ServerStartedEvent;
import net.minecraftforge.event.server.ServerStoppingEvent;
import net.minecraftforge.eventbus.api.IEventBus;
import net.minecraftforge.eventbus.api.SubscribeEvent;
import net.minecraftforge.fml.common.Mod;
import net.minecraftforge.fml.event.lifecycle.FMLClientSetupEvent;
import net.minecraftforge.fml.event.lifecycle.FMLCommonSetupEvent;
import net.minecraftforge.fml.javafmlmod.FMLJavaModLoadingContext;
import net.minecraftforge.registries.DeferredRegister;
import net.minecraftforge.registries.ForgeRegistries;
import net.minecraftforge.registries.RegistryObject;
import org.slf4j.Logger;

@Mod(DesktopPetBridgeMod.MODID)
public class DesktopPetBridgeMod {
    public static final String MODID = "desktoppet_bridge";
    public static final Logger LOGGER = LogUtils.getLogger();

    public static final DeferredRegister<Block> BLOCKS = DeferredRegister.create(ForgeRegistries.BLOCKS, MODID);
    public static final DeferredRegister<Item> ITEMS = DeferredRegister.create(ForgeRegistries.ITEMS, MODID);
    public static final DeferredRegister<BlockEntityType<?>> BLOCK_ENTITIES = DeferredRegister.create(ForgeRegistries.BLOCK_ENTITY_TYPES, MODID);
    public static final DeferredRegister<MenuType<?>> MENUS = DeferredRegister.create(ForgeRegistries.MENU_TYPES, MODID);
    public static final DeferredRegister<MobEffect> MOB_EFFECTS = DeferredRegister.create(ForgeRegistries.MOB_EFFECTS, MODID);

    public static final RegistryObject<MobEffect> HOMEWARD_BOUND = MOB_EFFECTS.register("homeward_bound",
            () -> new SimpleBlessingEffect(MobEffectCategory.BENEFICIAL, 0xFFB7D5));

    public static final RegistryObject<MobEffect> MAID_BLESSING = MOB_EFFECTS.register("maid_blessing",
            () -> new SimpleBlessingEffect(MobEffectCategory.BENEFICIAL, 0x7CE8FF));

    private static class SimpleBlessingEffect extends MobEffect {
        protected SimpleBlessingEffect(MobEffectCategory category, int color) {
            super(category, color);
        }
    }

    public static final RegistryObject<Block> SNACK_BOX_BLOCK = BLOCKS.register("snack_box",
            () -> new SnackBoxBlock(BlockBehaviour.Properties.of()
                    .mapColor(MapColor.WOOD)
                    .strength(2.0f, 3.0f)
                    .sound(SoundType.WOOD)));

    public static final RegistryObject<Item> SNACK_BOX_ITEM = ITEMS.register("snack_box",
            () -> new BlockItem(SNACK_BOX_BLOCK.get(), new Item.Properties()));

    public static final RegistryObject<BlockEntityType<SnackBoxBlockEntity>> SNACK_BOX_BE = BLOCK_ENTITIES.register("snack_box",
            () -> BlockEntityType.Builder.of(SnackBoxBlockEntity::new, SNACK_BOX_BLOCK.get()).build(null));

    public static final RegistryObject<MenuType<SnackBoxMenu>> SNACK_BOX_MENU = MENUS.register("snack_box",
            () -> IForgeMenuType.create(SnackBoxMenu::new));

    private BridgeHttpServer httpServer;

    public DesktopPetBridgeMod() {
        IEventBus modBus = FMLJavaModLoadingContext.get().getModEventBus();
        BLOCKS.register(modBus);
        ITEMS.register(modBus);
        BLOCK_ENTITIES.register(modBus);
        MENUS.register(modBus);
        MOB_EFFECTS.register(modBus);

        modBus.addListener(this::commonSetup);
        modBus.addListener(this::addCreative);
        MinecraftForge.EVENT_BUS.register(this);
        MinecraftForge.EVENT_BUS.register(CrossDimEvents.class);
    }

    private void commonSetup(final FMLCommonSetupEvent event) {
        event.enqueueWork(NetworkHandler::register);
    }

    private void addCreative(BuildCreativeModeTabContentsEvent event) {
        if (event.getTabKey() == CreativeModeTabs.FUNCTIONAL_BLOCKS) {
            event.accept(SNACK_BOX_ITEM);
        }
    }

    @SubscribeEvent
    public void onServerStarted(ServerStartedEvent event) {
        if (httpServer != null) {
            httpServer.stop();
        }
        httpServer = new BridgeHttpServer(event.getServer());
        httpServer.start();
    }

    @SubscribeEvent
    public void onServerStopping(ServerStoppingEvent event) {
        if (httpServer != null) {
            httpServer.stop();
            httpServer = null;
        }
    }

    @SubscribeEvent
    public void onRegisterCommands(RegisterCommandsEvent event) {
        event.getDispatcher().register(
                Commands.literal("deskcraft")
                        .then(Commands.literal("passport")
                                .then(Commands.literal("export").executes(ctx -> {
                                    if (!(ctx.getSource().getEntity() instanceof ServerPlayer player)) {
                                        ctx.getSource().sendFailure(Component.literal("该指令只能由在线玩家执行。"));
                                        return 0;
                                    }
                                    PassportStorage.Result res = PassportStorage.exportHeld(player);
                                    sendPassportResult(player, res);
                                    return res.ok ? 1 : 0;
                                }))
                                .then(Commands.literal("import").executes(ctx -> {
                                    if (!(ctx.getSource().getEntity() instanceof ServerPlayer player)) {
                                        ctx.getSource().sendFailure(Component.literal("该指令只能由在线玩家执行。"));
                                        return 0;
                                    }
                                    PassportStorage.Result res = PassportStorage.importTo(player);
                                    sendPassportResult(player, res);
                                    return res.ok ? 1 : 0;
                                }))
                                .then(Commands.literal("status").executes(ctx -> {
                                    var map = PassportStorage.statusMap();
                                    boolean exists = Boolean.TRUE.equals(map.get("exists"));
                                    if (!exists) {
                                        ctx.getSource().sendSuccess(() -> Component.literal("§7[DeskCraft] 跨次元魂符槽位当前为空。"), false);
                                    } else {
                                        String msg = String.format("§b[DeskCraft] 护照状态: %s | 女仆: %s | 好感: %s | 来源: %s",
                                                map.get("status"), map.get("maidName"), map.get("favorability"), map.get("sourceWorld"));
                                        ctx.getSource().sendSuccess(() -> Component.literal(msg), false);
                                    }
                                    return 1;
                                })))
                        .then(Commands.literal("claim").executes(ctx -> {
                            if (!(ctx.getSource().getEntity() instanceof ServerPlayer player)) {
                                ctx.getSource().sendFailure(Component.literal("该指令只能由在线玩家执行。"));
                                return 0;
                            }
                            int count = MaidInventorySealManager.claimVault(player, true);
                            return count > 0 ? 1 : 0;
                        }))
                        .then(Commands.literal("snapshot").executes(ctx -> {
                            HomeSnapshotStorage.CaptureResult res = HomeSnapshotStorage.capture(ctx.getSource().getServer(), "", 4);
                            if (res.ok) {
                                ctx.getSource().sendSuccess(() -> Component.literal("§a[DeskCraft] " + res.message), false);
                                return 1;
                            } else {
                                ctx.getSource().sendFailure(Component.literal("§c[DeskCraft] " + res.message));
                                return 0;
                            }
                        }))
                        .then(Commands.literal("letter")
                                .then(Commands.literal("send").executes(ctx -> {
                                    if (!(ctx.getSource().getEntity() instanceof ServerPlayer player)) {
                                        ctx.getSource().sendFailure(Component.literal("该指令只能由在线玩家执行。"));
                                        return 0;
                                    }
                                    boolean ok = CrossDimLetterStorage.exportBookFromMcToDesktop(player.getMainHandItem(), player.getName().getString());
                                    if (ok) {
                                        player.sendSystemMessage(Component.literal("§d[DeskCraft] §f已将主手的书信内容抄送寄往桌面~"));
                                        return 1;
                                    }
                                    player.sendSystemMessage(Component.literal("§c[DeskCraft] 主手请拿着写有文字的《书与笔》或《成书》。"));
                                    return 0;
                                })))
                        .then(Commands.literal("debug")
                                .then(Commands.literal("claim").executes(ctx -> {
                            if (!(ctx.getSource().getEntity() instanceof ServerPlayer player)) {
                                ctx.getSource().sendFailure(Component.literal("该指令只能由在线玩家执行。"));
                                return 0;
                            }
                            int count = MaidInventorySealManager.claimVault(player, true);
                            return count > 0 ? 1 : 0;
                        }))
                        .then(Commands.literal("snapshot").executes(ctx -> {
                                    HomeSnapshotStorage.CaptureResult res = HomeSnapshotStorage.capture(ctx.getSource().getServer(), "", 4);
                                    ctx.getSource().sendSuccess(() -> Component.literal("§b[DeskCraft Debug] ok=" + res.ok + " | blocks=" + res.blockCount + " | " + res.elapsedMs + "ms | " + res.message), false);
                                    return res.ok ? 1 : 0;
                                }))
                                .then(Commands.literal("letter").executes(ctx -> {
                                    if (!(ctx.getSource().getEntity() instanceof ServerPlayer player)) {
                                        ctx.getSource().sendFailure(Component.literal("该指令只能由在线玩家执行。"));
                                        return 0;
                                    }
                                    java.util.List<String> pages = java.util.List.of(
                                            "【DeskCraft 测试手信】\n\n这是一封用于测试原版《成书》讲台与雕纹书架兼容性的调试信件。",
                                            "如果能顺利放进讲台翻阅和插进雕纹书架，就说明 NBT 结构完全正常！");
                                    CrossDimLetterStorage.queueLetterToMc("debug-" + System.currentTimeMillis(), "测试手信", "调试女仆", pages, "debug");
                                    int n = CrossDimLetterStorage.deliverPendingToPlayer(player);
                                    player.sendSystemMessage(Component.literal("§b[DeskCraft Debug] 已发放测试《成书》数量: " + n));
                                    return 1;
                                })))
        );
    }

    private static void sendPassportResult(ServerPlayer player, PassportStorage.Result res) {
        if (res.ok) {
            player.sendSystemMessage(Component.literal("§a[DeskCraft] " + res.message));
        } else {
            player.sendSystemMessage(Component.literal("§c[DeskCraft] " + res.message));
            for (String blocker : res.blockers) {
                player.sendSystemMessage(Component.literal("§c  - " + blocker));
            }
        }
    }

    @Mod.EventBusSubscriber(modid = MODID, bus = Mod.EventBusSubscriber.Bus.MOD, value = Dist.CLIENT)
    public static class ClientEvents {
        @SubscribeEvent
        public static void onClientSetup(FMLClientSetupEvent event) {
            event.enqueueWork(() -> MenuScreens.register(SNACK_BOX_MENU.get(), SnackBoxScreen::new));
        }
    }

    @Mod.EventBusSubscriber(modid = MODID, bus = Mod.EventBusSubscriber.Bus.FORGE, value = Dist.CLIENT)
    public static class ClientForgeEvents {
        @SubscribeEvent
        public static void onItemTooltip(ItemTooltipEvent event) {
            if (MaidInventorySealManager.isSealedItem(event.getItemStack())) {
                event.getToolTip().add(Component.translatable("tooltip.desktoppet_bridge.sealed_item")
                        .withStyle(ChatFormatting.LIGHT_PURPLE));
            }
        }
    }
}
