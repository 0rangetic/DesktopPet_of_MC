package com.desktoppet.bridge;

import net.minecraft.core.BlockPos;
import net.minecraft.core.Direction;
import net.minecraft.core.NonNullList;
import net.minecraft.nbt.CompoundTag;
import net.minecraft.network.chat.Component;
import net.minecraft.resources.ResourceLocation;
import net.minecraft.server.level.ServerPlayer;
import net.minecraft.sounds.SoundEvents;
import net.minecraft.sounds.SoundSource;
import net.minecraft.world.ContainerHelper;
import net.minecraft.world.MenuProvider;
import net.minecraft.world.WorldlyContainer;
import net.minecraft.world.entity.player.Inventory;
import net.minecraft.world.entity.player.Player;
import net.minecraft.world.food.FoodProperties;
import net.minecraft.world.inventory.AbstractContainerMenu;
import net.minecraft.world.item.ItemStack;
import net.minecraft.world.item.Items;
import net.minecraft.world.level.block.entity.BlockEntity;
import net.minecraft.world.level.block.state.BlockState;
import net.minecraftforge.common.capabilities.Capability;
import net.minecraftforge.common.capabilities.ForgeCapabilities;
import net.minecraftforge.common.util.LazyOptional;
import net.minecraftforge.items.IItemHandler;
import net.minecraftforge.items.wrapper.SidedInvWrapper;
import net.minecraftforge.registries.ForgeRegistries;

import javax.annotation.Nullable;
import java.util.ArrayList;
import java.util.List;

public class SnackBoxBlockEntity extends BlockEntity implements WorldlyContainer, MenuProvider {
    public static final int SIZE = 9;
    private static final int[] ALL_SLOTS = new int[]{0, 1, 2, 3, 4, 5, 6, 7, 8};

    private NonNullList<ItemStack> items = NonNullList.withSize(SIZE, ItemStack.EMPTY);
    private LazyOptional<IItemHandler> itemHandler = LazyOptional.of(() -> new SidedInvWrapper(this, Direction.UP));

    public SnackBoxBlockEntity(BlockPos pos, BlockState state) {
        super(DesktopPetBridgeMod.SNACK_BOX_BE.get(), pos, state);
    }

    public int transferFoodToDesktop(@Nullable ServerPlayer triggerPlayer) {
        if (level == null || level.isClientSide) return 0;

        List<SnackPantryStorage.SnackEntry> batch = new ArrayList<>();
        int totalCount = 0;
        int letterCount = 0;

        for (int i = 0; i < SIZE; i++) {
            ItemStack stack = items.get(i);
            if (stack.isEmpty()) continue;

            if (stack.is(Items.WRITABLE_BOOK) || stack.is(Items.WRITTEN_BOOK)) {
                String fallbackAuthor = triggerPlayer != null ? triggerPlayer.getName().getString() : "玩家";
                if (CrossDimLetterStorage.exportBookFromMcToDesktop(stack, fallbackAuthor)) {
                    letterCount++;
                }
                continue;
            }

            FoodProperties food = stack.getFoodProperties(null);
            if (food == null) continue;

            ResourceLocation key = ForgeRegistries.ITEMS.getKey(stack.getItem());
            if (key == null) continue;

            int count = stack.getCount();
            String displayName = stack.getHoverName().getString();
            batch.add(new SnackPantryStorage.SnackEntry(
                    key.toString(),
                    displayName,
                    count,
                    food.getNutrition(),
                    food.getSaturationModifier()
            ));
            totalCount += count;
            items.set(i, ItemStack.EMPTY);
        }

        if (totalCount > 0) {
            SnackPantryStorage.addSnacks(batch);
            setChanged();
            level.playSound(null, worldPosition, SoundEvents.ENDERMAN_TELEPORT, SoundSource.BLOCKS, 0.6f, 1.3f);
            if (triggerPlayer != null) {
                triggerPlayer.displayClientMessage(
                        Component.translatable("message.desktoppet_bridge.transferred", totalCount), true);
            }
        } else if (letterCount > 0) {
            level.playSound(null, worldPosition, SoundEvents.BOOK_PAGE_TURN, SoundSource.BLOCKS, 0.7f, 1.1f);
            if (triggerPlayer != null) {
                triggerPlayer.displayClientMessage(
                        Component.literal("§d[DeskCraft] 已将 " + letterCount + " 封信件内容抄送寄往桌面！"), true);
            }
        } else if (triggerPlayer != null) {
            triggerPlayer.displayClientMessage(
                    Component.translatable("message.desktoppet_bridge.empty"), true);
        }

        if (totalCount > 0 && letterCount > 0 && triggerPlayer != null) {
            triggerPlayer.sendSystemMessage(Component.literal("§d[DeskCraft] §f同时已将 " + letterCount + " 封信件内容抄送寄往桌面~"));
        }

        return totalCount;
    }

    @Override
    public int[] getSlotsForFace(Direction side) {
        return ALL_SLOTS;
    }

    @Override
    public boolean canPlaceItemThroughFace(int index, ItemStack stack, @Nullable Direction direction) {
        return stack.getFoodProperties(null) != null || stack.is(Items.WRITABLE_BOOK) || stack.is(Items.WRITTEN_BOOK);
    }

    @Override
    public boolean canTakeItemThroughFace(int index, ItemStack stack, Direction direction) {
        return true;
    }

    @Override
    public int getContainerSize() {
        return SIZE;
    }

    @Override
    public boolean isEmpty() {
        for (ItemStack stack : items) {
            if (!stack.isEmpty()) return false;
        }
        return true;
    }

    @Override
    public ItemStack getItem(int slot) {
        return items.get(slot);
    }

    @Override
    public ItemStack removeItem(int slot, int amount) {
        ItemStack res = ContainerHelper.removeItem(items, slot, amount);
        if (!res.isEmpty()) setChanged();
        return res;
    }

    @Override
    public ItemStack removeItemNoUpdate(int slot) {
        return ContainerHelper.takeItem(items, slot);
    }

    @Override
    public void setItem(int slot, ItemStack stack) {
        items.set(slot, stack);
        if (stack.getCount() > getMaxStackSize()) {
            stack.setCount(getMaxStackSize());
        }
        setChanged();
    }

    @Override
    public boolean stillValid(Player player) {
        if (level == null || level.getBlockEntity(worldPosition) != this) return false;
        return player.distanceToSqr(worldPosition.getX() + 0.5, worldPosition.getY() + 0.5, worldPosition.getZ() + 0.5) <= 64.0;
    }

    @Override
    public void clearContent() {
        items.clear();
    }

    @Override
    protected void saveAdditional(CompoundTag tag) {
        super.saveAdditional(tag);
        ContainerHelper.saveAllItems(tag, items);
    }

    @Override
    public void load(CompoundTag tag) {
        super.load(tag);
        items = NonNullList.withSize(SIZE, ItemStack.EMPTY);
        ContainerHelper.loadAllItems(tag, items);
    }

    @Override
    public Component getDisplayName() {
        return Component.translatable("container.desktoppet_bridge.snack_box");
    }

    @Nullable
    @Override
    public AbstractContainerMenu createMenu(int containerId, Inventory playerInv, Player player) {
        return new SnackBoxMenu(containerId, playerInv, this, worldPosition);
    }

    @Override
    public <T> LazyOptional<T> getCapability(Capability<T> cap, @Nullable Direction side) {
        if (!remove && cap == ForgeCapabilities.ITEM_HANDLER) {
            return itemHandler.cast();
        }
        return super.getCapability(cap, side);
    }

    @Override
    public void invalidateCaps() {
        super.invalidateCaps();
        itemHandler.invalidate();
    }
}
