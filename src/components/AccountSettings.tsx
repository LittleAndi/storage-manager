import React from "react";
import { useNavigate, useSearchParams } from "react-router-dom";
import { toast } from "sonner";
import { backend, type AccountBackend, type Provider } from "@/backend";
import { useAuthStore } from "@/state/authStore";
import { Button } from "@/components/ui/button";
import { buttonVariants } from "@/components/ui/button-variants";
import { AlertDialog, AlertDialogContent, AlertDialogHeader, AlertDialogTitle, AlertDialogDescription, AlertDialogFooter, AlertDialogCancel, AlertDialogAction, AlertDialogTrigger } from "@/components/ui/alert-dialog";
import { providerNames } from "@/lib/providerNames";

const message = (e: unknown) => (e instanceof Error ? e.message : String(e));

// What the API adds to the address when it comes back from the other provider
const linkResults: Record<string, { ok: boolean; text: string }> = {
  linked: { ok: true, text: "Sign-in added." },
  already_linked: { ok: true, text: "It was already added." },
  taken: { ok: false, text: "That account already belongs to another user here." },
  other_account: { ok: false, text: "You have already added another account from there." },
  cancelled: { ok: false, text: "Nothing was added." },
  failed: { ok: false, text: "It could not be added. Try again." },
};

/** Ways to sign in, and deleting the account. */
export const AccountSettings: React.FC<{ account: AccountBackend }> = ({ account }) => {
  const setUser = useAuthStore((s) => s.setUser);
  const navigate = useNavigate();
  const [params, setParams] = useSearchParams();
  const [linked, setLinked] = React.useState<Provider[]>([]);
  const [available, setAvailable] = React.useState<Provider[]>([]);

  React.useEffect(() => {
    Promise.all([account.linked(), backend.auth.providers()])
      .then(([mine, all]) => {
        setLinked(mine);
        setAvailable(all);
      })
      .catch((e) => toast.error(message(e)));
  }, [account]);

  const linkResult = params.get("link");
  React.useEffect(() => {
    if (!linkResult) return;
    const result = linkResults[linkResult] ?? linkResults.failed;
    toast[result.ok ? "success" : "error"](result.text, { id: "link" });
    setParams({}, { replace: true });
  }, [linkResult, setParams]);

  const handleDelete = async () => {
    try {
      await account.remove();
      setUser(null);
      toast.success("Your account is deleted");
      navigate("/auth");
    } catch (e) {
      toast.error(message(e));
    }
  };

  return (
    <>
      <div className="bg-card rounded-xl border border-border p-5">
        <p className="text-xs font-semibold uppercase tracking-wider text-muted-foreground mb-2">Ways to sign in</p>
        <ul className="flex flex-col gap-2 text-sm">
          {available.map((provider) => (
            <li key={provider} className="flex items-center justify-between min-h-8">
              {providerNames[provider]}
              {linked.includes(provider) ? (
                <span className="text-muted-foreground">Added</span>
              ) : (
                <Button
                  size="sm"
                  variant="outline"
                  aria-label={`Add ${providerNames[provider]}`}
                  onClick={() => account.link(provider).catch((e) => toast.error(message(e)))}
                >
                  Add
                </Button>
              )}
            </li>
          ))}
        </ul>
      </div>

      <AlertDialog>
        <AlertDialogTrigger asChild>
          <Button variant="ghost" className="w-full text-destructive">Delete account</Button>
        </AlertDialogTrigger>
        <AlertDialogContent>
          <AlertDialogHeader>
            <AlertDialogTitle>Delete your account?</AlertDialogTitle>
            <AlertDialogDescription>
              This cannot be undone. It deletes the spaces you own, with their boxes and photos.
            </AlertDialogDescription>
          </AlertDialogHeader>
          <AlertDialogFooter>
            <AlertDialogCancel>Cancel</AlertDialogCancel>
            <AlertDialogAction className={buttonVariants({ variant: "destructive" })} onClick={handleDelete}>
              Delete account
            </AlertDialogAction>
          </AlertDialogFooter>
        </AlertDialogContent>
      </AlertDialog>
    </>
  );
};
