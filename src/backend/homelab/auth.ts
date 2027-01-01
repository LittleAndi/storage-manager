import type { AuthBackend, Provider } from "../types";
import { api, ApiError, onSessionEnded } from "./http";

interface Me {
  id: string;
  email: string | null;
  full_name: string | null;
  avatar_url: string | null;
  providers: Provider[];
}

const getMe = () => api<Me>("GET", "/me");

export const auth: AuthBackend = {
  providers: () => api<Provider[]>("GET", "/auth/providers"),

  async currentUser() {
    try {
      const me = await getMe();
      return {
        id: me.id,
        email: me.email ?? "",
        full_name: me.full_name ?? undefined,
        avatar_url: me.avatar_url ?? undefined,
        roles: [],
      };
    } catch (e) {
      if (e instanceof ApiError && e.status === 401) return null;
      throw e;
    }
  },

  async signIn(provider, returnTo) {
    window.location.assign(`/api/auth/${provider}?returnUrl=${encodeURIComponent(returnTo)}`);
  },

  signOut: () => api("POST", "/auth/logout"),
  onSessionEnded,

  account: {
    linked: async () => (await getMe()).providers,
    async link(provider) {
      const { url } = await api<{ url: string }>("POST", `/auth/${provider}/link?returnUrl=%2Fprofile`);
      window.location.assign(url);
    },
    remove: () => api("DELETE", "/me"),
  },
};
