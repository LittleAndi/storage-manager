const KEY = "post_auth_redirect";

/** The start page, unless this is a page in the app. */
export function pageInApp(path: string | null): string {
    return path && /^\/(?![/\\])/.test(path) && !/^\/auth(\/|\?|$)/.test(path) ? path : "/";
}

/** Remembers which page to show after sign-in, because the provider only sends people to the start page. */
export function rememberPage(path: string) {
    window.localStorage.setItem(KEY, path);
}

export function rememberedPage(): string | null {
    return window.localStorage.getItem(KEY);
}

export function forgetPage() {
    window.localStorage.removeItem(KEY);
}
