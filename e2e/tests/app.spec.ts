import type { Locator } from "@playwright/test";
import { expect, test } from "./person";

const isLoaded = (image: Locator) =>
  expect.poll(() => image.evaluate((i: HTMLImageElement) => i.complete && i.naturalWidth > 0)).toBe(true);

test("create, change and delete a space and a box with a photo", async ({ someone }) => {
  const anna = await someone("Anna");
  const { page } = anna;
  const photo = await page.screenshot({ type: "jpeg" });
  const space = await anna.createSpace("Garage");
  await anna.createBox("Tools", photo);
  const picture = page.getByAltText("Tools images").first();
  await isLoaded(picture);
  const address = await picture.getAttribute("src");
  expect((await page.request.get(address!)).status()).toBe(200);

  await page.getByRole("button", { name: "Edit box" }).click();
  await page.getByRole("alertdialog").getByLabel("Name").fill("Old tools");
  await page.getByRole("button", { name: "Remove" }).click();
  await page.getByRole("button", { name: "Save" }).click();
  await expect(page.getByRole("alertdialog")).toHaveCount(0);
  await expect(page.getByRole("heading", { name: "Old tools" })).toBeVisible();
  await expect(page.getByText("No images yet.")).toBeVisible();
  expect((await page.request.get(address!)).status()).toBe(404);

  await page.reload();
  await expect(page.getByRole("heading", { name: "Old tools" })).toBeVisible();
  await page.getByRole("button", { name: "Delete box" }).click();
  await page.getByRole("button", { name: "Delete", exact: true }).click();
  await expect(page.getByText("No boxes yet.")).toBeVisible();

  await page.getByRole("button", { name: "Edit space" }).click();
  await anna.addPhoto(photo);
  await page.getByRole("button", { name: "Save" }).click();
  await isLoaded(page.getByAltText("Garage images").first());

  await page.getByRole("button", { name: "Delete space" }).click();
  await page.getByRole("button", { name: "Delete", exact: true }).click();
  await expect(page.getByText("No spaces yet.")).toBeVisible();
  await page.goto(space);
  await expect(page.getByText("Space not found")).toBeVisible();
});

test("a viewer can look and an editor can change", async ({ someone }) => {
  const [anna, vera, edgar] = await Promise.all([someone("Anna"), someone("Vera"), someone("Edgar")]);
  const space = await anna.createSpace("Garage");
  const box = await anna.createBox("Tools", await anna.page.screenshot({ type: "jpeg" }));
  await anna.share(space, vera.email, "Viewer");
  await anna.share(space, edgar.email, "Editor");

  await vera.page.goto("/spaces");
  await vera.page.getByText("Garage").click();
  await expect(vera.page.getByText("Edgar")).toBeVisible();
  for (const name of ["+ Create Box", "Share Space", "Edit space", "Delete space"]) {
    await expect(vera.page.getByRole("button", { name })).toHaveCount(0);
  }
  await vera.page.getByRole("button", { name: "Open box Tools" }).click();
  await isLoaded(vera.page.getByAltText("Tools images").first());
  await expect(vera.page.getByRole("button", { name: "Edit box" })).toHaveCount(0);

  // Straight from a label
  await edgar.page.goto(box);
  await edgar.page.getByTitle("Click to edit title").click();
  await edgar.page.getByRole("textbox").fill("Edgar's tools");
  await edgar.page.getByRole("button", { name: "Save" }).click();
  await expect(edgar.page.getByRole("heading", { name: "Edgar's tools" })).toBeVisible();
  await vera.page.reload();
  await expect(vera.page.getByRole("heading", { name: "Edgar's tools" })).toBeVisible();

  await edgar.page.goto(space);
  await expect(edgar.page.getByRole("button", { name: "+ Create Box" })).toBeVisible();
  await expect(edgar.page.getByRole("button", { name: "Share Space" })).toHaveCount(0);
});

test("a label leads to the box after sign-in", async ({ someone, arrive }) => {
  const anna = await someone("Anna");
  await anna.createSpace("Garage");
  const box = await anna.createBox("Tools");
  await anna.signOut();

  await anna.page.goto(box);
  anna.atProvider = "cancel";
  await anna.page.getByRole("button", { name: "Sign in with Google" }).click();
  await expect(anna.page.getByText("The sign-in was cancelled.")).toBeVisible();
  anna.atProvider = "sign in";
  await anna.signIn();
  await expect(anna.page.getByRole("heading", { name: "Tools" })).toBeVisible();
  expect(new URL(anna.page.url()).pathname).toBe(box);

  // The session ends while the page is open
  await anna.page.context().clearCookies();
  await anna.page.getByTitle("Click to edit title").click();
  await anna.page.getByRole("textbox").fill("New name");
  await anna.page.getByRole("button", { name: "Save" }).click();
  await anna.signIn();
  await expect(anna.page.getByRole("heading", { name: "Tools" })).toBeVisible();

  // Someone else who finds the label
  const stranger = await arrive("Stranger");
  let requests = 0;
  stranger.page.on("request", (r) => r.url().endsWith("/api/spaces") && requests++);
  await stranger.page.goto(box);
  await stranger.signIn();
  await expect(stranger.page.getByText("Box not found")).toBeVisible();
  await stranger.page.waitForTimeout(500);
  expect(requests).toBeLessThan(3);
});

test("add Facebook, sign in with it, and delete the account", async ({ someone }) => {
  const anna = await someone("Anna");
  const { page } = anna;
  await anna.createSpace("Garage");
  await page.goto("/profile");
  await page.getByRole("button", { name: "Add Facebook" }).click();
  await expect(page.getByText("Sign-in added.")).toBeVisible();
  await expect(page.getByText("Added", { exact: true })).toHaveCount(2);
  await anna.signOut();
  await anna.signIn("Facebook");
  await page.goto("/spaces");
  await expect(page.getByText("Garage")).toBeVisible();

  await page.goto("/data-deletion");
  await page.getByRole("link", { name: "open your profile" }).click();
  await page.getByRole("button", { name: "Delete account" }).click();
  await page.getByRole("alertdialog").getByRole("button", { name: "Delete account" }).click();
  await expect(page.getByRole("heading", { name: "Welcome back" })).toBeVisible();
  await anna.signIn();
  await page.goto("/spaces");
  await expect(page.getByText("No spaces yet.")).toBeVisible();
});
