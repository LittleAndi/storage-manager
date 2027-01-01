import type { Backend } from "../types";
import { auth } from "./auth";
import { boxes } from "./boxes";
import { confirmImages, getImageUrls, uploadImage } from "./images";
import { spaces } from "./spaces";

/** Supabase for data and sign-in, and the Azure Functions in api/ for images. */
export const supabaseBackend: Backend = {
  auth,
  spaces,
  boxes,
  images: {
    upload: (file) => uploadImage(file),
    keep: (imageIds, owner) =>
      confirmImages(imageIds, { metadataKey: `${owner.kind}_id`, metadataValue: owner.id }),
    urls: getImageUrls,
  },
};
