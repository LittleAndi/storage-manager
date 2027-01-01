import { useState } from "react";
import { backend, type BoxChange, type SpaceChange } from "@/backend";
import { useSpacesStore } from "@/state/spacesStore";
import { useBoxesStore } from "@/state/boxesStore";
import type { Box, Space } from "@/types/entities";
import { imageIdsAfter } from "@/lib/imageRefs";

type UseEntityUpdateArgs =
    & ({ kind: "space"; entity: Space } | { kind: "box"; entity: Box })
    & {
        onSuccess?: () => void;
        onError?: (err: unknown) => void;
    };

/** The space or box as it is after a change. */
function changed<T extends Space | Box>(entity: T, change: BoxChange): T {
    const updated = { ...entity, ...change } as T;
    if ("image_ids" in change || "image_id" in change) {
        updated.image_ids = imageIdsAfter(entity, change);
        updated.image_id = updated.image_ids[0];
    }
    return updated;
}

export function useEntityUpdate<TChange extends SpaceChange | BoxChange>(
    args: UseEntityUpdateArgs,
) {
    const updateSpace = useSpacesStore((s) => s.updateSpace);
    const updateBox = useBoxesStore((s) => s.updateBox);
    const [loading, setLoading] = useState(false);
    const [error, setError] = useState<unknown>(null);

    async function mutate(change: TChange) {
        setLoading(true);
        setError(null);
        try {
            if (args.kind === "space") {
                await backend.spaces.update(args.entity, change);
                updateSpace(changed(args.entity, change));
            } else {
                await backend.boxes.update(args.entity, change);
                updateBox(changed(args.entity, change));
            }
            args.onSuccess?.();
        } catch (e) {
            setError(e);
            args.onError?.(e);
            throw e;
        } finally {
            setLoading(false);
        }
    }

    return { mutate, loading, error };
}
