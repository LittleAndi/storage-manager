export function normalizeImageIds(
    imageIds?: Array<string | null | undefined> | null,
    legacyImageId?: string | null,
): string[] {
    const normalized = (imageIds ?? []).filter(
        (id): id is string => typeof id === "string" && id.length > 0,
    );
    if (legacyImageId && !normalized.includes(legacyImageId)) {
        return [legacyImageId, ...normalized];
    }
    return normalized;
}

export function getPrimaryImageId(entity?: {
    image_id?: string | null;
    image_ids?: Array<string | null | undefined> | null;
}): string | undefined {
    if (!entity) return undefined;
    const normalized = normalizeImageIds(entity.image_ids, entity.image_id);
    return normalized[0];
}

interface HasImages {
    image_id?: string | null;
    image_ids?: Array<string | null | undefined> | null;
}

/** All images of a space or box, the primary one first. */
export function entityImageIds(entity: HasImages | undefined): string[] {
    return normalizeImageIds(entity?.image_ids, entity?.image_id);
}

/** The images that a space or box has after a change, which may not be about images. */
export function imageIdsAfter(entity: HasImages, change: HasImages): string[] {
    return "image_ids" in change || "image_id" in change
        ? entityImageIds(change)
        : entityImageIds(entity);
}
