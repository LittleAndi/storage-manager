import { create } from "zustand";
import { backend, type SpaceMember } from "@/backend";
import type { NewSpace, Space } from "@/types/entities";
import { entityImageIds } from "@/lib/imageRefs";

interface SpacesState {
  spaces: Space[];
  loading: boolean;
  error: string | null;
  membershipRoles: Record<string, string>;
  membershipCounts: Record<string, number>;
  fetchSpaces: () => Promise<void>;
  addSpace: (space: NewSpace) => Promise<string | null>;
  updateSpace: (space: Space) => void;
  removeSpace: (id: string) => void;
  membersBySpace: Record<string, SpaceMember[]>;
  memberLoading: Record<string, boolean>;
  memberErrors: Record<string, string | null>;
  fetchSpaceMembers: (spaceId: string) => Promise<void>;
}
export type { SpaceMember };

export const useSpacesStore = create<SpacesState>((set, get) => ({
  spaces: [],
  loading: false,
  error: null,
  membershipRoles: {},
  membershipCounts: {},
  membersBySpace: {},
  memberLoading: {},
  memberErrors: {},
  fetchSpaces: async () => {
    set({ loading: true, error: null });
    try {
      const spaces: Space[] = [];
      const membershipRoles: Record<string, string> = {};
      const membershipCounts: Record<string, number> = {};
      for (const { memberCount, role, ...space } of await backend.spaces.list()) {
        spaces.push(space);
        membershipCounts[space.id] = memberCount;
        if (role) membershipRoles[space.id] = role;
      }

      set({
        spaces,
        membershipRoles,
        membershipCounts,
        loading: false,
      });
      localStorage.setItem("spaces", JSON.stringify(spaces));
    } catch (e: unknown) {
      const message = e instanceof Error ? e.message : String(e);
      set({ error: message, loading: false });
    }
  },
  addSpace: async (space) => {
    const raw = localStorage.getItem("spaces");
    const existingSpaces: Space[] = raw ? JSON.parse(raw) : [];
    let newSpace: Space;
    try {
      newSpace = await backend.spaces.create(space);
    } catch (e: unknown) {
      const message = e instanceof Error ? e.message : String(e);
      set({ error: message });
      console.error(message);
      return null;
    }
    const updated = [...existingSpaces, newSpace];
    set({ spaces: updated });
    localStorage.setItem("spaces", JSON.stringify(updated));
    return newSpace.id;
  },
  updateSpace: (space) =>
    set({
      spaces: get().spaces.map((s) =>
        s.id === space.id
          ? { ...space, modified_at: new Date(Date.now()).toISOString() }
          : s
      ),
    }),
  removeSpace: async (id) => {
    const target = get().spaces.find((s) => s.id === id);
    try {
      await backend.spaces.remove(id, entityImageIds(target));
    } catch (e: unknown) {
      const message = e instanceof Error ? e.message : String(e);
      set({ error: message });
      console.error("Failed to delete space:", message);
      return;
    }

    const updated = get().spaces.filter((s) => s.id !== id);
    set((state) => {
      const { membershipCounts, membershipRoles, membersBySpace } = state;
      const newMembershipCounts = { ...membershipCounts };
      const newMembershipRoles = { ...membershipRoles };
      const newMembersBySpace = { ...membersBySpace };
      delete newMembershipCounts[id];
      delete newMembershipRoles[id];
      delete newMembersBySpace[id];
      try {
        localStorage.setItem("spaces", JSON.stringify(updated));
      } catch {
        // ignore storage failures
      }
      return {
        spaces: updated,
        membershipCounts: newMembershipCounts,
        membershipRoles: newMembershipRoles,
        membersBySpace: newMembersBySpace,
      } as Partial<SpacesState>;
    });
    // NOTE: If boxes are not cascading in DB, you may need a backend function to cascade delete boxes & their images.
  },
  fetchSpaceMembers: async (spaceId: string) => {
    const { memberLoading } = get();
    if (memberLoading[spaceId]) return; // avoid duplicate in-flight
    set((state) => ({
      memberLoading: { ...state.memberLoading, [spaceId]: true },
      memberErrors: { ...state.memberErrors, [spaceId]: null },
    }));
    let rows: SpaceMember[];
    try {
      rows = await backend.spaces.members(spaceId);
    } catch (e: unknown) {
      const message = e instanceof Error ? e.message : String(e);
      set((state) => ({
        memberLoading: { ...state.memberLoading, [spaceId]: false },
        memberErrors: { ...state.memberErrors, [spaceId]: message },
      }));
      return;
    }
    set((state) => ({
      membersBySpace: { ...state.membersBySpace, [spaceId]: rows },
      memberLoading: { ...state.memberLoading, [spaceId]: false },
    }));
  },
}));
