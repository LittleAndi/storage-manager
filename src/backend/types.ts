import type { Box, NewBox, NewSpace, Space, UserProfile } from "@/types/entities";

/**
 * Everything the app needs from a server. Components and stores use only this, so
 * that what is behind it can be replaced. Failed calls throw an Error with a message
 * that can be shown.
 */
export interface Backend {
  auth: AuthBackend;
  spaces: SpacesBackend;
  boxes: BoxesBackend;
  images: ImagesBackend;
}

export type Provider = "google" | "facebook";

export interface AuthBackend {
  /** Another address that people see while they sign in, which the sign-in page explains. */
  signInHost?: string;
  /** Null when nobody is signed in. */
  currentUser(): Promise<UserProfile | null>;
  /** Leaves the app for the provider's page. */
  signIn(provider: Provider): Promise<void>;
  signOut(): Promise<void>;
}

/** A space in the list. Members don't include the owner. */
export interface ListedSpace extends Space {
  boxCount: number;
  memberCount: number;
  role?: string;
}

export interface SpaceMember {
  user_id: string;
  role: string | null;
  display_name: string | null;
  avatar_url: string | null;
}

export type ShareResult = "shared" | "already_member" | "no_user" | "not_allowed";

/** Fields that are left out keep their value. */
export interface SpaceChange {
  name?: string;
  location?: string;
  image_id?: string | null;
  image_ids?: string[];
}

export interface BoxChange extends SpaceChange {
  content?: string;
}

/**
 * Creating and updating also takes care of the images: new ones are kept, and the
 * ones that were removed are deleted.
 */
export interface SpacesBackend {
  list(): Promise<ListedSpace[]>;
  create(space: NewSpace): Promise<Space>;
  update(space: Space, change: SpaceChange): Promise<void>;
  /** Also deletes its images. */
  remove(id: string, imageIds: string[]): Promise<void>;
  members(spaceId: string): Promise<SpaceMember[]>;
  share(spaceId: string, email: string, role: string): Promise<ShareResult>;
}

export interface BoxesBackend {
  list(spaceId: string): Promise<Box[]>;
  create(box: NewBox): Promise<Box>;
  update(box: Box, change: BoxChange): Promise<void>;
  /** Also deletes its images. */
  remove(id: string, imageIds: string[]): Promise<void>;
}

export interface UploadResult {
  imageId: string;
  /** Can be shown at once. */
  previewUrl?: string;
}

export interface ImageUrlSet {
  /** Small, for cards and lists. */
  thumbnail?: string;
  /** Full size. */
  original?: string;
}

export interface ImagesBackend {
  upload(file: File): Promise<UploadResult>;
  /** Keeps images that were uploaded for a space or box that already exists. */
  keep(imageIds: string[], owner: { kind: "space" | "box"; id: string }): Promise<void>;
  /** Images that don't exist are left out. */
  urls(imageIds: string[]): Promise<Record<string, ImageUrlSet>>;
}
