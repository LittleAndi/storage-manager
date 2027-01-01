import { entityImageIds, imageIdsAfter } from "@/lib/imageRefs";
import type { SpacesBackend } from "../types";
import { supabase } from "./client";
import type { Database } from "./database.types";
import { confirmImages, deleteImages } from "./images";
import { dbSpaceToAppSpace, newSpaceToDbSpace } from "./mappers";

type SpaceUpdate = Database["public"]["Tables"]["spaces"]["Update"];

export const spaces: SpacesBackend = {
  async list() {
    const { data, error } = await supabase.from("spaces").select(`*, boxes(count)`);
    if (error) throw new Error(error.message);

    const members = await memberships();
    return (data ?? []).map((space) => ({
      ...dbSpaceToAppSpace(space),
      boxCount: space.boxes?.[0]?.count ?? 0,
      memberCount: members.counts[space.id] ?? 0,
      role: members.roles[space.id],
    }));
  },

  async create(space) {
    const now = new Date().toISOString();
    const { data, error } = await supabase.from("spaces").insert(newSpaceToDbSpace(space, now)).select();
    const id = data?.[0]?.id;
    if (error || !id) throw new Error(error?.message || "Failed to create space");
    void confirmImages(entityImageIds(space), { metadataKey: "space_id", metadataValue: id });
    return { ...space, id, created_at: now, modified_at: now };
  },

  async update(space, change) {
    const { error } = await supabase.from("spaces").update(change as SpaceUpdate).eq("id", space.id);
    if (error) throw new Error(error.message);
    const kept = imageIdsAfter(space, change);
    void deleteImages(entityImageIds(space).filter((id) => !kept.includes(id)));
  },

  async remove(id, imageIds) {
    // Members first, since the foreign key or access rules can stop the deletion of a shared space
    const { error: memberError } = await supabase.from("space_members").delete().eq("space_id", id);
    if (memberError) throw new Error(memberError.message);

    const { error } = await supabase.from("spaces").delete().eq("id", id);
    if (error) throw new Error(error.message);
    void deleteImages(imageIds);
  },

  async members(spaceId) {
    const { data, error } = await supabase.rpc("get_space_members", { p_space: spaceId });
    if (error) throw new Error(error.message);
    return (data ?? []).map((m) => ({
      user_id: m.user_id,
      role: m.role,
      display_name: m.display_name ?? null,
      avatar_url: m.avatar_url ?? null,
    }));
  },

  async share(spaceId, email, role) {
    const { data, error } = await supabase.rpc("add_space_member", {
      p_member_role: role,
      p_space_id: spaceId,
      p_user_email: email,
    });
    if (error) {
      const message = error.message.toLowerCase();
      if (message.includes("duplicate") || error.code === "23505") return "already_member";
      if (message.includes("not found")) return "no_user";
      if (message.includes("permission")) return "not_allowed";
      throw new Error(error.message);
    }
    if (!data) throw new Error("unexpected response");
    return "shared";
  },
};

/** Number of members and a role per space. The list of spaces works without them. */
async function memberships() {
  const counts: Record<string, number> = {};
  const roles: Record<string, string> = {};
  try {
    const { data } = await supabase.from("space_members").select("space_id, role");
    for (const { space_id, role } of data ?? []) {
      if (!space_id) continue;
      counts[space_id] = (counts[space_id] ?? 0) + 1;
      if (role) roles[space_id] = role;
    }
  } catch {
    // ignore
  }
  return { counts, roles };
}
