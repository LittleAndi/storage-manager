import { beforeEach, describe, expect, it, vi } from "vitest";
import { renderHook, act } from "@testing-library/react";
import { backend } from "@/backend";
import { useEntityUpdate } from "@/hooks/useEntityUpdate";
import { useBoxesStore } from "@/state/boxesStore";
import { useSpacesStore } from "@/state/spacesStore";

vi.mock("@/backend", () => {
    const calls = () => ({ list: vi.fn(), create: vi.fn(), update: vi.fn(), remove: vi.fn(), members: vi.fn() });
    return { backend: { spaces: calls(), boxes: calls() } };
});
const server = vi.mocked(backend, { deep: true });

const space = { id: "s1", name: "Garage", owner_id: "u1", image_id: "i1", image_ids: ["i1", "i2"] };
const box = { id: "b1", name: "Tools", space_id: "s1", image_id: "i1", image_ids: ["i1"] };

beforeEach(() => {
    vi.resetAllMocks();
    vi.spyOn(console, "error").mockImplementation(() => undefined);
    localStorage.clear();
    useSpacesStore.setState({ spaces: [space], error: null, memberErrors: {}, membersBySpace: {} });
    useBoxesStore.setState({ boxes: [box], error: null });
});

describe("stores", () => {
    it("splits the list of spaces into spaces, roles and counts", async () => {
        server.spaces.list.mockResolvedValue([{ ...space, boxCount: 2, memberCount: 3, role: "editor" }]);
        await useSpacesStore.getState().fetchSpaces();
        expect(useSpacesStore.getState()).toMatchObject({
            spaces: [{ ...space, boxCount: 2 }],
            membershipRoles: { s1: "editor" },
            membershipCounts: { s1: 3 },
            loading: false,
        });
    });

    it("removes a space or box with its images, and keeps it if that fails", async () => {
        server.spaces.remove.mockRejectedValueOnce(new Error("denied"));
        await useSpacesStore.getState().removeSpace("s1");
        expect(useSpacesStore.getState()).toMatchObject({ spaces: [space], error: "denied" });
        await useSpacesStore.getState().removeSpace("s1");
        expect(server.spaces.remove).toHaveBeenLastCalledWith("s1", ["i1", "i2"]);
        expect(useSpacesStore.getState().spaces).toEqual([]);

        server.boxes.remove.mockRejectedValueOnce(new Error("denied"));
        await useBoxesStore.getState().removeBox("b1");
        expect(useBoxesStore.getState()).toMatchObject({ boxes: [box], error: "denied" });
        await useBoxesStore.getState().removeBox("b1");
        expect(useBoxesStore.getState().boxes).toEqual([]);
    });

    it("adds a space or box, and returns null if that fails", async () => {
        server.spaces.create.mockResolvedValueOnce({ ...space, id: "s2" }).mockRejectedValueOnce(new Error("denied"));
        expect(await useSpacesStore.getState().addSpace(space)).toBe("s2");
        expect(await useSpacesStore.getState().addSpace(space)).toBeNull();
        expect(useSpacesStore.getState().error).toBe("denied");

        server.boxes.create.mockResolvedValueOnce({ ...box, id: "b2" }).mockRejectedValueOnce(new Error("denied"));
        expect(await useBoxesStore.getState().addBox(box)).toBe("b2");
        expect(await useBoxesStore.getState().addBox(box)).toBeNull();
    });

    it("shows why members can't be read", async () => {
        server.spaces.members.mockRejectedValue(new Error("denied"));
        await useSpacesStore.getState().fetchSpaceMembers("s1");
        expect(useSpacesStore.getState()).toMatchObject({ memberErrors: { s1: "denied" }, memberLoading: { s1: false } });
    });
});

describe("useEntityUpdate", () => {
    it("keeps the images when only the name changes", async () => {
        const { result } = renderHook(() => useEntityUpdate({ kind: "space", entity: space }));
        await act(() => result.current.mutate({ name: "Attic" }));
        expect(server.spaces.update).toHaveBeenCalledWith(space, { name: "Attic" });
        expect(useSpacesStore.getState().spaces[0]).toMatchObject({ ...space, name: "Attic" });
    });

    it("makes the first image the primary one, or none", async () => {
        const { result } = renderHook(() => useEntityUpdate({ kind: "box", entity: box }));
        await act(() => result.current.mutate({ image_id: "i3", image_ids: ["i3", "i1"] }));
        expect(useBoxesStore.getState().boxes[0]).toMatchObject({ image_id: "i3", image_ids: ["i3", "i1"] });
        await act(() => result.current.mutate({ image_id: null, image_ids: [] }));
        expect(useBoxesStore.getState().boxes[0]).toMatchObject({ image_id: undefined, image_ids: [] });
    });

    it("leaves the box as it was when the change fails", async () => {
        server.boxes.update.mockRejectedValue(new Error("denied"));
        const onError = vi.fn();
        const { result } = renderHook(() => useEntityUpdate({ kind: "box", entity: box, onError }));
        await act(() => expect(result.current.mutate({ name: "New" })).rejects.toThrow("denied"));
        expect(onError).toHaveBeenCalled();
        expect(useBoxesStore.getState().boxes).toEqual([box]);
    });
});
