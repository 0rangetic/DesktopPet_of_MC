package com.desktoppet.bridge;

import net.minecraft.client.gui.GuiGraphics;
import net.minecraft.client.gui.components.Button;
import net.minecraft.client.gui.screens.inventory.AbstractContainerScreen;
import net.minecraft.network.chat.Component;
import net.minecraft.resources.ResourceLocation;
import net.minecraft.world.entity.player.Inventory;

public class SnackBoxScreen extends AbstractContainerScreen<SnackBoxMenu> {
    private static final ResourceLocation CONTAINER_LOCATION = new ResourceLocation("minecraft", "textures/gui/container/dispenser.png");

    public SnackBoxScreen(SnackBoxMenu menu, Inventory playerInv, Component title) {
        super(menu, playerInv, title);
    }

    @Override
    protected void init() {
        super.init();
        this.titleLabelX = (this.imageWidth - this.font.width(this.title)) / 2;
        this.addRenderableWidget(Button.builder(
                        Component.translatable("gui.desktoppet_bridge.transfer"),
                        btn -> NetworkHandler.sendToServer(new TransferSnacksPacket(this.menu.getBlockPos())))
                .bounds(this.leftPos + 120, this.topPos + 34, 52, 20)
                .build());
    }

    @Override
    public void render(GuiGraphics guiGraphics, int mouseX, int mouseY, float partialTick) {
        this.renderBackground(guiGraphics);
        super.render(guiGraphics, mouseX, mouseY, partialTick);
        this.renderTooltip(guiGraphics, mouseX, mouseY);
    }

    @Override
    protected void renderBg(GuiGraphics guiGraphics, float partialTick, int mouseX, int mouseY) {
        int x = (this.width - this.imageWidth) / 2;
        int y = (this.height - this.imageHeight) / 2;
        guiGraphics.blit(CONTAINER_LOCATION, x, y, 0, 0, this.imageWidth, this.imageHeight);
    }
}
