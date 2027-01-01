import { describe, expect, it } from "vitest";
import { pageInApp } from "@/lib/returnTo";

describe("pageInApp", () => {
    it.each(["/", "/spaces/1/boxes/2", "/spaces?a=b#c", "/authors"])("keeps %s", (path) => {
        expect(pageInApp(path)).toBe(path);
    });

    it.each([null, "", "spaces", "https://other.test", "//other.test", "/\\other.test", "/auth", "/auth?redirect=/"])(
        "replaces %s with the start page",
        (path) => expect(pageInApp(path)).toBe("/"),
    );
});
