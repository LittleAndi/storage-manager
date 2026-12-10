import React from "react";
import { describe, it, expect, vi, beforeEach } from "vitest";
import { render, screen, fireEvent } from "@testing-library/react";
import { BoxForm } from "@/components/BoxForm";
import EditSpaceModal from "@/components/EditSpaceModal";
import type { Space } from "@/types/entities";

// Submitting invalid forms must show the Zod schema messages through zodResolver.

vi.mock("@/lib/imageUrls", () => ({
  resolveImageUrl: vi.fn().mockResolvedValue(undefined),
  getCachedImageUrl: vi.fn().mockReturnValue(undefined),
  prefetchImageUrls: vi.fn().mockResolvedValue({}),
}));

const mutateSpy = vi.fn();
vi.mock("@/hooks/useEntityUpdate", () => ({
  useEntityUpdate: () => ({ mutate: mutateSpy, loading: false }),
}));

vi.mock("@/supabaseClient", () => ({
  supabase: {
    from: () => ({ update: () => ({ eq: () => ({ error: null }) }) }),
    auth: { onAuthStateChange: () => ({ data: { subscription: { unsubscribe: () => {} } } }) },
  },
}));

vi.mock("@/components/ui/alert-dialog", () => {
  const W: React.FC<React.PropsWithChildren> = ({ children }) => <div>{children}</div>;
  return {
    AlertDialog: W,
    AlertDialogContent: W,
    AlertDialogHeader: W,
    AlertDialogTitle: W,
    AlertDialogFooter: W,
    AlertDialogDescription: W,
  };
});
vi.mock("sonner", () => ({ toast: { success: () => {}, error: () => {} } }));

describe("form validation messages", () => {
  beforeEach(() => {
    mutateSpy.mockClear();
  });

  it("BoxForm shows the name error and does not submit", async () => {
    const onSubmit = vi.fn();
    render(<BoxForm mode="create" open={true} onSubmit={onSubmit} onCancel={() => {}} />);

    fireEvent.click(screen.getByRole("button", { name: /create/i }));

    expect(await screen.findByText("Name is required")).toBeTruthy();
    expect(onSubmit).not.toHaveBeenCalled();
  });

  it("BoxForm shows the max-length error for content", async () => {
    const onSubmit = vi.fn();
    render(
      <BoxForm
        mode="edit"
        open={true}
        initialValues={{ name: "Box", content: "x".repeat(5001) }}
        onSubmit={onSubmit}
        onCancel={() => {}}
      />,
    );

    fireEvent.click(screen.getByRole("button", { name: /save/i }));

    expect(await screen.findByText("Content too long")).toBeTruthy();
    expect(onSubmit).not.toHaveBeenCalled();
  });

  it("EditSpaceModal shows name and location errors and does not save", async () => {
    const space: Space = { id: "space1", name: "", owner_id: "u1", location: "" };
    render(<EditSpaceModal open={true} onClose={() => {}} space={space} />);

    fireEvent.click(screen.getByRole("button", { name: /save/i }));

    expect(await screen.findByText("Name is required")).toBeTruthy();
    expect(await screen.findByText("Location is required")).toBeTruthy();
    expect(mutateSpy).not.toHaveBeenCalled();
  });
});
