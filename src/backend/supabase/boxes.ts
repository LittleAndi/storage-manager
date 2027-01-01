import { entityImageIds, imageIdsAfter } from "@/lib/imageRefs";
import type { BoxesBackend } from "../types";
import { supabase } from "./client";
import type { Database } from "./database.types";
import { confirmImages, deleteImages } from "./images";
import { dbBoxToAppBox, newBoxToDbBox } from "./mappers";

type BoxUpdate = Database["public"]["Tables"]["boxes"]["Update"];

export const boxes: BoxesBackend = {
  async list(spaceId) {
    const { data, error } = await supabase.from("boxes").select().eq("space_id", spaceId);
    if (error) throw new Error(error.message);
    return (data ?? []).map(dbBoxToAppBox);
  },

  async create(box) {
    const now = new Date().toISOString();
    const { data, error } = await supabase.from("boxes").insert(newBoxToDbBox(box, now)).select();
    if (error || !data?.[0]?.id) throw new Error(error?.message || "Failed to create box");
    const created = dbBoxToAppBox(data[0]);
    void confirmImages(entityImageIds(box), { metadataKey: "box_id", metadataValue: created.id });
    return { ...created, image_id: created.image_id || box.image_id };
  },

  async update(box, change) {
    const { error } = await supabase.from("boxes").update(change as BoxUpdate).eq("id", box.id);
    if (error) throw new Error(error.message);
    const kept = imageIdsAfter(box, change);
    void deleteImages(entityImageIds(box).filter((id) => !kept.includes(id)));
  },

  async remove(id, imageIds) {
    const { error } = await supabase.from("boxes").delete().eq("id", id);
    if (error) throw new Error(error.message);
    void deleteImages(imageIds);
  },
};
