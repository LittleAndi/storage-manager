import { beforeEach, describe, expect, it, vi } from "vitest";
import { supabaseBackend as backend } from "@/backend/supabase";
import type { Box, Space } from "@/types/entities";

type Answer = { data?: unknown; error?: { message: string; code?: string } | null };

// Records each call to Supabase as text, such as "boxes.delete.eq(id,b1)", and answers by table or function
const { calls, answers, images } = vi.hoisted(() => ({
    calls: [] as string[],
    answers: {} as Record<string, Answer>,
    images: {
        confirmImages: vi.fn().mockResolvedValue(undefined),
        deleteImages: vi.fn().mockResolvedValue(undefined),
        getImageUrls: vi.fn(),
        uploadImage: vi.fn(),
    },
}));

vi.mock("@/backend/supabase/images", () => images);
vi.mock("@/backend/supabase/client", () => {
    const query = (table: string) => {
        const index = calls.push(table) - 1;
        const answer = () => answers[calls[index].split("(")[0]] ?? answers[table] ?? { data: [], error: null };
        const chain: Record<string, unknown> = {
            then: (done: (a: Answer) => unknown) => Promise.resolve(answer()).then(done),
        };
        for (const step of ["select", "insert", "update", "delete", "eq"]) {
            chain[step] = (...args: unknown[]) => {
                calls[index] += `.${step}(${args.map((a) => typeof a === "string" ? a : JSON.stringify(a)).join(",")})`;
                return chain;
            };
        }
        return chain;
    };
    return {
        supabaseUrl: "https://project.example",
        supabase: {
            from: query,
            rpc: async (name: string, args: unknown) => {
                calls.push(`${name} ${JSON.stringify(args)}`);
                return answers[name] ?? { data: [], error: null };
            },
        },
    };
});

const space: Space = { id: "s1", name: "Garage", owner_id: "u1", image_id: "i1", image_ids: ["i1", "i2"] };
const box: Box = { id: "b1", name: "Tools", space_id: "s1", image_id: "i1", image_ids: ["i1"] };

beforeEach(() => {
    calls.length = 0;
    for (const key of Object.keys(answers)) delete answers[key];
    vi.clearAllMocks();
});

describe("Supabase backend", () => {
    it("lists spaces with the number of boxes and members", async () => {
        answers.spaces = { data: [{ id: "s1", name: "Garage", owner_id: "u1", image_id: "i1", image_ids: null, boxes: [{ count: 4 }] }] };
        answers.space_members = { data: [{ space_id: "s1", role: "viewer" }, { space_id: "s1", role: "editor" }] };
        const [listed] = await backend.spaces.list();
        expect(listed).toMatchObject({ id: "s1", image_ids: ["i1"], boxCount: 4, memberCount: 2, role: "editor" });
        expect(listed).not.toHaveProperty("boxes");
    });

    it("lists spaces also when the members can't be read", async () => {
        answers.spaces = { data: [{ id: "s1", name: "Garage", owner_id: "u1" }] };
        answers.space_members = { data: null, error: { message: "no" } };
        expect(await backend.spaces.list()).toMatchObject([{ id: "s1", boxCount: 0, memberCount: 0 }]);
    });

    it("keeps the images of a new space and a new box", async () => {
        answers.spaces = { data: [{ id: "new" }] };
        expect((await backend.spaces.create({ name: "Attic", owner_id: "u1", image_ids: ["i9"] })).id).toBe("new");
        expect(images.confirmImages).toHaveBeenLastCalledWith(["i9"], { metadataKey: "space_id", metadataValue: "new" });

        answers.boxes = { data: [{ id: "newbox", name: "A", space_id: "s1" }] };
        await backend.boxes.create({ name: "A", space_id: "s1", image_id: "i8" });
        expect(images.confirmImages).toHaveBeenLastCalledWith(["i8"], { metadataKey: "box_id", metadataValue: "newbox" });
    });

    it("deletes only the images that a change removes", async () => {
        await backend.spaces.update(space, { name: "New" });
        expect(calls).toEqual(['spaces.update({"name":"New"}).eq(id,s1)']);
        expect(images.deleteImages).toHaveBeenLastCalledWith([]);

        await backend.spaces.update(space, { image_id: "i2", image_ids: ["i2", "i3"] });
        expect(images.deleteImages).toHaveBeenLastCalledWith(["i1"]);

        await backend.boxes.update(box, { image_id: null, image_ids: [] });
        expect(images.deleteImages).toHaveBeenLastCalledWith(["i1"]);
    });

    it("keeps the images when a change or deletion fails", async () => {
        answers.spaces = answers.boxes = { error: { message: "denied" } };
        await expect(backend.spaces.update(space, { image_ids: [] })).rejects.toThrow("denied");
        await expect(backend.boxes.update(box, { image_ids: [] })).rejects.toThrow("denied");
        await expect(backend.spaces.remove("s1", ["i1"])).rejects.toThrow("denied");
        await expect(backend.boxes.remove("b1", ["i1"])).rejects.toThrow("denied");
        expect(images.deleteImages).not.toHaveBeenCalled();
    });

    it("removes the members before the space, and stops if that fails", async () => {
        await backend.spaces.remove("s1", ["i1"]);
        expect(calls).toEqual(["space_members.delete().eq(space_id,s1)", "spaces.delete().eq(id,s1)"]);
        expect(images.deleteImages).toHaveBeenCalledWith(["i1"]);

        calls.length = 0;
        answers.space_members = { error: { message: "denied" } };
        await expect(backend.spaces.remove("s1", ["i1"])).rejects.toThrow("denied");
        expect(calls).toHaveLength(1);
    });

    it("tells why a space could not be shared", async () => {
        const share = (answer: Answer) => {
            answers.add_space_member = answer;
            return backend.spaces.share("s1", "a@example.test", "viewer");
        };
        expect(await share({ data: true })).toBe("shared");
        expect(await share({ error: { message: "x", code: "23505" } })).toBe("already_member");
        expect(await share({ error: { message: "User not found" } })).toBe("no_user");
        expect(await share({ error: { message: "Permission denied" } })).toBe("not_allowed");
        await expect(share({ error: { message: "offline" } })).rejects.toThrow("offline");
        await expect(share({ data: null })).rejects.toThrow();
    });
});
