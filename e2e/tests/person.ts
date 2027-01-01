import { randomUUID } from "node:crypto";
import { test as base, expect, type Browser, type Page } from "@playwright/test";

type Provider = "google" | "facebook";

/** Someone with a browser of their own, and an account at Google and at Facebook. */
export class Person {
  readonly page: Page;
  readonly name: string;
  readonly email: string;
  /** What happens at the provider's page. */
  atProvider: "sign in" | "cancel" = "sign in";
  /** What the browser refused because of the content security policy. */
  readonly blocked: string[] = [];
  private readonly id = randomUUID();

  constructor(page: Page, name: string) {
    this.page = page;
    this.name = name;
    this.email = `${this.id}@example.test`;
  }

  static async arrive(browser: Browser, options: object, name: string) {
    const context = await browser.newContext(options);
    const person = new Person(await context.newPage(), name);
    person.page.on("console", (message) => {
      if (message.text().includes("Content Security Policy")) person.blocked.push(message.text());
    });
    // Playwright doesn't see requests that come from a redirect, so the redirect to the provider is changed
    await context.route(/\/api\/auth\/(google|facebook)\?/, async (route) => {
      const response = await route.fetch({ maxRedirects: 0 });
      const headers = { ...response.headers(), location: person.answer(response.headers().location) };
      await route.fulfill({ response, headers });
    });
    // Adding a provider goes there without a redirect
    await context.route(/^https:\/\/(accounts\.google|www\.facebook)\.com\//, (route) =>
      route.fulfill({
        contentType: "text/html",
        body: `<script>location.replace(${JSON.stringify(person.answer(route.request().url()))})</script>`,
      }));
    return person;
  }

  /** The address that the provider sends the person back to. */
  private answer(address: string) {
    const url = new URL(address);
    const back = new URL(url.searchParams.get("redirect_uri")!);
    back.searchParams.set("state", url.searchParams.get("state")!);
    if (this.atProvider === "cancel") back.searchParams.set("error", "access_denied");
    else back.searchParams.set("code", this.code(url.hostname.includes("google") ? "google" : "facebook"));
    return back.href;
  }

  private code(provider: Provider) {
    return Buffer.from(JSON.stringify({ id: `${provider}-${this.id}`, email: this.email, name: this.name }))
      .toString("base64url");
  }

  /** From the sign-in page, which should already be open. */
  async signIn(provider: "Google" | "Facebook" = "Google") {
    await this.page.getByRole("button", { name: `Sign in with ${provider}` }).click();
    await this.page.waitForURL((url) => url.hostname === "localhost" && !url.pathname.startsWith("/auth"));
    // The app has started, and gone to the page that it remembered
    await this.page.waitForFunction(() => !localStorage.getItem("post_auth_redirect"));
  }

  async signOut() {
    await this.page.goto("/profile");
    await this.page.getByRole("button", { name: "Sign out" }).click();
    await this.page.getByRole("alertdialog").getByRole("button", { name: "Sign out" }).click();
    await expect(this.page.getByRole("heading", { name: "Welcome back" })).toBeVisible();
  }

  /** Returns the address of the space. */
  async createSpace(name: string) {
    await this.page.goto("/spaces/new");
    await this.page.getByLabel("Space name").fill(name);
    await this.page.getByLabel("Location").fill("Home");
    await this.page.getByRole("button", { name: "Create Space" }).click();
    await expect(this.page.getByRole("heading", { name })).toBeVisible();
    return new URL(this.page.url()).pathname;
  }

  /** From the page of the space. Returns the address of the box, which is what its label contains. */
  async createBox(name: string, photo?: Buffer) {
    await this.page.getByRole("button", { name: "+ Create Box" }).click();
    const dialog = this.page.getByRole("alertdialog");
    await dialog.getByLabel("Name").fill(name);
    if (photo) await this.addPhoto(photo);
    await dialog.getByRole("button", { name: /^Create/ }).click();
    await this.page.getByRole("button", { name: `Open box ${name}` }).click();
    await expect(this.page.getByRole("heading", { name })).toBeVisible();
    return new URL(this.page.url()).pathname;
  }

  async addPhoto(photo: Buffer) {
    await this.page.locator("input[type=file]").setInputFiles({ name: "photo.jpg", mimeType: "image/jpeg", buffer: photo });
    await expect(this.page.getByAltText(/^Selected image/).last()).toBeVisible();
  }

  async share(space: string, email: string, role: "Viewer" | "Editor") {
    await this.page.goto(space);
    await this.page.getByRole("button", { name: "Share Space" }).click();
    const dialog = this.page.getByRole("alertdialog");
    await dialog.getByLabel("Invite user email").fill(email);
    await dialog.getByRole("combobox").click();
    await this.page.getByRole("option", { name: role }).click();
    await dialog.getByRole("button", { name: "Share", exact: true }).click();
    await expect(this.page.getByText("Space shared.")).toBeVisible();
  }
}

export const test = base.extend<{ arrive: (name: string) => Promise<Person>; someone: (name: string) => Promise<Person> }>({
  /** A new person who has not signed in. */
  arrive: async ({ browser, contextOptions }, provide) => {
    const people: Person[] = [];
    await provide(async (name) => {
      const person = await Person.arrive(browser, contextOptions, name);
      people.push(person);
      return person;
    });
    await Promise.all(people.map((p) => p.page.context().close()));
    expect(people.flatMap((p) => p.blocked)).toEqual([]);
  },
  /** A new person who has signed in. */
  someone: async ({ arrive }, provide) => {
    await provide(async (name) => {
      const person = await arrive(name);
      await person.page.goto("/");
      await person.signIn();
      return person;
    });
  },
});

export { expect };
