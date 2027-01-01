import { expect, test } from "./person";

// What nginx adds. Without the containers it isn't there.
test.skip(process.env.E2E_CONTAINERS !== "1", "needs the containers");

test("pages are checked for a new version, and their files are kept", async ({ request }) => {
  const page = await request.get("/spaces/1/boxes/2");
  expect(page.headers()).toMatchObject({
    "cache-control": "no-cache",
    "content-security-policy": expect.stringContaining("script-src 'self';"),
    "x-content-type-options": "nosniff",
  });
  const script = (await page.text()).match(/\/assets\/[^"]+\.js/)![0];
  const file = await request.get(script);
  expect(file.headers()).toMatchObject({
    "cache-control": expect.stringContaining("immutable"),
    "content-security-policy": expect.any(String),
  });

  const missing = await request.get("/assets/old.js");
  expect(missing.status()).toBe(404);
  expect(missing.headers()["cache-control"]).toBeUndefined();
});

test("a photo can be as large as the API allows", async ({ someone }) => {
  const { page } = await someone("Anna");
  const upload = async (megabytes: number) => {
    const file = { name: "a.jpg", mimeType: "image/jpeg", buffer: Buffer.alloc(megabytes * 1024 * 1024) };
    const response = await page.request.post("/api/images", { multipart: { file } });
    return response.status();
  };
  // Not a photo, but it gets all the way to the conversion
  expect(await upload(30)).toBe(400);
  expect(await upload(32)).toBe(413);
});
