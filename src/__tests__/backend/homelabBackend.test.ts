import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { backend } from "@/backend/homelab";
import type { Box, Space } from "@/types/entities";

const fetchMock = vi.fn<(url: string, init: RequestInit) => Promise<Response>>();

const answer = (status: number, body?: unknown) =>
    fetchMock.mockResolvedValueOnce(new Response(body === undefined ? null : JSON.stringify(body), { status }));

const sent = () => {
    const [url, init] = fetchMock.mock.lastCall!;
    return [init.method, url, init.body === undefined ? undefined : JSON.parse(init.body as string)];
};

const space: Space = { id: "s1", name: "Garage", owner_id: "u1", image_id: "i1", image_ids: ["i1", "i2"] };
const box: Box = { id: "b1", name: "Tools", space_id: "s1" };
const apiSpace = {
    id: "s1", name: "Garage", location: null, owner_id: "u1", owner: "Anna", role: "owner", box_count: 2,
    member_count: 1, image_ids: ["i1", "i2"], created_at: "2027-01-01T00:00:00Z", modified_at: "2027-01-01T00:00:00Z",
};
const apiBox = { id: "b1", space_id: "s1", name: "Tools", location: null, content: null, image_ids: [] };

beforeEach(() => {
    fetchMock.mockReset();
    vi.stubGlobal("fetch", fetchMock);
});
afterEach(() => vi.unstubAllGlobals());

describe("home lab backend", () => {
    it("lists spaces", async () => {
        answer(200, [apiSpace]);
        expect(await backend.spaces.list()).toMatchObject([
            { id: "s1", location: undefined, image_id: "i1", image_ids: ["i1", "i2"], boxCount: 2, memberCount: 1, role: "owner" },
        ]);
        expect(sent()).toEqual(["GET", "/api/spaces", undefined]);
    });

    it("sends the images as one list with the primary one first", async () => {
        answer(201, apiSpace);
        await backend.spaces.create({ name: "Garage", owner_id: "u1", image_id: "i1" });
        expect(sent()).toEqual(["POST", "/api/spaces", { name: "Garage", image_ids: ["i1"] }]);

        answer(200, apiSpace);
        await backend.spaces.update(space, { name: "New", image_id: "i2", image_ids: ["i2", "i1"] });
        expect(sent()).toEqual(["PATCH", "/api/spaces/s1", { name: "New", image_ids: ["i2", "i1"] }]);

        answer(200, apiBox);
        await backend.boxes.update(box, { image_id: null, image_ids: [] });
        expect(sent()).toEqual(["PATCH", "/api/boxes/b1", { image_ids: [] }]);
    });

    it("leaves the images alone when a change isn't about them", async () => {
        answer(200, apiSpace);
        await backend.spaces.update(space, { name: "New" });
        expect(sent()).toEqual(["PATCH", "/api/spaces/s1", { name: "New" }]);
    });

    it("creates a box in its space, and accepts an empty answer to a deletion", async () => {
        answer(201, apiBox);
        const created = await backend.boxes.create({ name: "Tools", space_id: "s1", content: "Hammer" });
        expect(created).toMatchObject({ id: "b1", space_id: "s1", image_id: undefined });
        expect(sent()).toEqual(["POST", "/api/spaces/s1/boxes", { name: "Tools", content: "Hammer", image_ids: [] }]);

        answer(204);
        await backend.boxes.remove("b1", []);
        expect(sent()).toEqual(["DELETE", "/api/boxes/b1", undefined]);
    });

    it("uploads a photo and leaves the content type to the browser", async () => {
        answer(201, { id: "i9" });
        const file = new File(["x"], "a.jpg");
        expect(await backend.images.upload(file)).toEqual({ imageId: "i9", previewUrl: "/api/images/i9/thumbnail" });
        const [url, init] = fetchMock.mock.lastCall!;
        expect(url).toBe("/api/images");
        expect(init.headers).toBeUndefined();
        expect((init.body as FormData).get("file")).toBeInstanceOf(File);
    });

    it("tells why a space could not be shared", async () => {
        const share = () => backend.spaces.share("s1", "a@example.test", "viewer");
        answer(200, []);
        expect(await share()).toBe("shared");
        answer(422, { detail: "Nobody" });
        expect(await share()).toBe("no_user");
        answer(403, { detail: "No" });
        expect(await share()).toBe("not_allowed");
        answer(400, { detail: "You already own this space" });
        await expect(share()).rejects.toThrow("You already own this space");
    });

    it("shows a message also when the answer isn't from the API", async () => {
        fetchMock.mockResolvedValueOnce(new Response("<html>", { status: 502 }));
        await expect(backend.spaces.list()).rejects.toThrow("Error 502");
        fetchMock.mockResolvedValueOnce(new Response("<html>", { status: 413 }));
        await expect(backend.images.upload(new File(["x"], "a.jpg"))).rejects.toThrow("too large");
    });

    it("tells when the session has ended", async () => {
        const ended = vi.fn();
        backend.auth.onSessionEnded!(ended);
        answer(403, {});
        await expect(backend.spaces.list()).rejects.toThrow();
        expect(ended).not.toHaveBeenCalled();
        answer(401, {});
        await expect(backend.spaces.list()).rejects.toThrow();
        expect(ended).toHaveBeenCalledTimes(1);
    });

    it("knows who is signed in, and tells nobody apart from an error", async () => {
        answer(200, { id: "u1", email: null, full_name: "Anna", avatar_url: null, providers: ["google"] });
        expect(await backend.auth.currentUser()).toEqual(
            { id: "u1", email: "", full_name: "Anna", avatar_url: undefined, roles: [] });
        answer(401, {});
        expect(await backend.auth.currentUser()).toBeNull();
        answer(503, {});
        await expect(backend.auth.currentUser()).rejects.toThrow();
    });
});
