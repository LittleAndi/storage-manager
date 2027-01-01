import { entityImageIds } from "@/lib/imageRefs";
import type { Box, Space } from "@/types/entities";
import type { Backend, BoxChange, ListedSpace, SpaceMember } from "../types";
import { auth } from "./auth";
import { api, ApiError } from "./http";

interface ApiSpace {
  id: string;
  name: string;
  location: string | null;
  owner_id: string;
  owner: string | null;
  role: string;
  box_count: number;
  member_count: number;
  image_ids: string[];
  created_at: string;
  modified_at: string;
}

interface ApiBox {
  id: string;
  space_id: string;
  name: string;
  location: string | null;
  content: string | null;
  image_ids: string[];
  created_at: string;
  modified_at: string;
}

const toSpace = (s: ApiSpace): Space => ({
  id: s.id,
  name: s.name,
  location: s.location ?? undefined,
  owner_id: s.owner_id,
  owner: s.owner,
  image_id: s.image_ids[0],
  image_ids: s.image_ids,
  created_at: s.created_at,
  modified_at: s.modified_at,
  boxCount: s.box_count,
});

const toBox = (b: ApiBox): Box => ({
  ...b,
  location: b.location ?? undefined,
  image_id: b.image_ids[0],
});

// The first image is the primary one, so the API has no separate field for it
function toApi({ image_id, image_ids, ...fields }: BoxChange) {
  return image_id === undefined && image_ids === undefined
    ? fields
    : { ...fields, image_ids: entityImageIds({ image_id, image_ids }) };
}

const imageUrl = (id: string, variant: "thumbnail" | "original") =>
  `/api/images/${encodeURIComponent(id)}/${variant}`;

/** The API in server/. It deletes images that are no longer used by itself. */
export const backend: Backend = {
  auth,

  spaces: {
    async list() {
      const spaces = await api<ApiSpace[]>("GET", "/spaces");
      return spaces.map((s): ListedSpace => ({
        ...toSpace(s),
        boxCount: s.box_count,
        memberCount: s.member_count,
        role: s.role,
      }));
    },
    create: async ({ name, location, image_id, image_ids }) =>
      toSpace(await api<ApiSpace>("POST", "/spaces", toApi({ name, location, image_id, image_ids: image_ids ?? [] }))),
    update: (space, change) => api("PATCH", `/spaces/${space.id}`, toApi(change)),
    remove: (id) => api("DELETE", `/spaces/${id}`),
    members: (spaceId) => api<SpaceMember[]>("GET", `/spaces/${spaceId}/members`),
    async share(spaceId, email, role) {
      try {
        await api("POST", `/spaces/${spaceId}/members`, { email, role });
        return "shared";
      } catch (e) {
        if (e instanceof ApiError && e.status === 422) return "no_user";
        if (e instanceof ApiError && e.status === 403) return "not_allowed";
        throw e;
      }
    },
  },

  boxes: {
    list: async (spaceId) => (await api<ApiBox[]>("GET", `/spaces/${spaceId}/boxes`)).map(toBox),
    create: async ({ space_id, name, location, content, image_id, image_ids }) =>
      toBox(await api<ApiBox>("POST", `/spaces/${space_id}/boxes`,
        toApi({ name, location, content: content ?? undefined, image_id, image_ids: image_ids ?? [] }))),
    update: (box, change) => api("PATCH", `/boxes/${box.id}`, toApi(change)),
    remove: (id) => api("DELETE", `/boxes/${id}`),
  },

  images: {
    async upload(file) {
      const form = new FormData();
      form.append("file", file);
      const { id } = await api<{ id: string }>("POST", "/images", form);
      return { imageId: id, previewUrl: imageUrl(id, "thumbnail") };
    },
    // Saving the space or box does it
    keep: async () => undefined,
    // The addresses never change, and the cookie gives access to them
    urls: async (ids) => Object.fromEntries(ids.map((id) =>
      [id, { thumbnail: imageUrl(id, "thumbnail"), original: imageUrl(id, "original") }])),
  },
};
