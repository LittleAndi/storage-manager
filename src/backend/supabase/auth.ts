import type { AuthBackend } from "../types";
import { supabase, supabaseUrl } from "./client";
import { supabaseUserToUserProfile } from "./mappers";

// Earlier versions of the app saved Google's and Facebook's own tokens here
const OLD_TOKENS = ["oauth_provider_token", "oauth_provider_refresh_token"];

export const auth: AuthBackend = {
  signInNote: {
    title: "Note on OAuth redirect",
    text: `We use Supabase for auth (${supabaseUrl}). On the free plan, OAuth redirects show a Supabase domain. This is expected and safe.`,
  },

  providers: async () => ["google", "facebook"],

  async currentUser() {
    for (const key of OLD_TOKENS) window.localStorage.removeItem(key);
    const { data } = await supabase.auth.getSession();
    const user = data?.session?.user;
    return user ? supabaseUserToUserProfile(user) : null;
  },

  async signIn(provider) {
    const { error } = await supabase.auth.signInWithOAuth({
      provider,
      options: { redirectTo: window.location.origin },
    });
    if (error) throw new Error(error.message);
  },

  async signOut() {
    await supabase.auth.signOut();
  },
};
