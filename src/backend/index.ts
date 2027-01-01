import { supabaseBackend } from "./supabase";
import type { Backend } from "./types";

export * from "./types";

export const backend: Backend = supabaseBackend;
