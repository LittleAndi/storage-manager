import { create } from "zustand";
import { backend } from "@/backend";
import type { Box, NewBox } from "@/types/entities";
import { entityImageIds } from "@/lib/imageRefs";

interface BoxesState {
    boxes: Box[];
    loading: boolean;
    error: string | null;
    /** map of boxId -> resolved signed image URL */
    imageUrls: Record<string, string>;
    fetchBoxes: (spaceId: string) => Promise<void>;
    addBox: (box: NewBox) => Promise<string | null>;
    updateBox: (box: Box) => void;
    removeBox: (id: string) => void;
    setBoxImageUrl: (boxId: string, url: string) => void;
}

export const useBoxesStore = create<BoxesState>((set, get) => ({
    boxes: [],
    loading: false,
    error: null,
    imageUrls: {},
    fetchBoxes: async (spaceId) => {
        set({ loading: true, error: null });
        try {
            const boxes = await backend.boxes.list(spaceId);
            // Rehydrate any persisted image URLs (box specific)
            const savedRaw = localStorage.getItem("boxImageUrls");
            const saved: Record<string, string> = savedRaw
                ? JSON.parse(savedRaw)
                : {};
            set({ boxes, loading: false, imageUrls: saved });
            localStorage.setItem(
                `boxes_${spaceId}`,
                JSON.stringify(boxes),
            );
        } catch (e: unknown) {
            const message = e instanceof Error ? e.message : String(e);
            set({ error: message, loading: false });
        }
    },
    addBox: async (box) => {
        const raw = localStorage.getItem(`boxes_${box.space_id}`);
        const existingBoxes: Box[] = raw ? JSON.parse(raw) : [];
        let newBox: Box;
        try {
            newBox = await backend.boxes.create(box);
        } catch (e: unknown) {
            const message = e instanceof Error ? e.message : String(e);
            set({ error: message });
            console.error(message);
            return null;
        }
        const updated = [...existingBoxes, newBox];
        set({ boxes: updated });
        localStorage.setItem(`boxes_${box.space_id}`, JSON.stringify(updated));
        return newBox.id;
    },
    updateBox: (box) =>
        set({
            boxes: get().boxes.map((b) =>
                b.id === box.id
                    ? {
                        ...box,
                        modified_at: new Date(Date.now()).toISOString(),
                    }
                    : b
            ),
        }),
    removeBox: async (id) => {
        const target = get().boxes.find((b) => b.id === id);
        try {
            await backend.boxes.remove(id, entityImageIds(target));
        } catch (e: unknown) {
            const message = e instanceof Error ? e.message : String(e);
            set({ error: message });
            console.error(message);
            return;
        }
        set({ boxes: get().boxes.filter((b) => b.id !== id) });
    },
    setBoxImageUrl: (boxId, url) => {
        set((state) => {
            const imageUrls = { ...(state.imageUrls || {}), [boxId]: url };
            try {
                localStorage.setItem("boxImageUrls", JSON.stringify(imageUrls));
            } catch {
                // ignore
            }
            // Also update in-memory box object if present (for immediate UI update if it stores temp field)
            const boxes = state.boxes.map((b) =>
                b.id === boxId
                    ? { ...b /* maintain backward compat field if needed */ }
                    : b
            );
            return { imageUrls, boxes } as Partial<BoxesState>;
        });
    },
}));
