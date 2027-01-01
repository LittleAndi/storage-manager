import React from "react";
import { Link } from "react-router-dom";

/** Facebook requires a public page that explains how to delete your data. */
const DataDeletion: React.FC = () => (
  <main className="min-h-screen bg-background px-4 py-10">
    <div className="mx-auto w-full max-w-xl bg-card rounded-2xl border border-border p-8 space-y-4 text-sm">
      <p className="text-xs font-semibold uppercase tracking-widest text-primary">Storage Manager</p>
      <h1 className="text-2xl font-semibold">Delete your data</h1>
      <p>You can delete your account and your data yourself:</p>
      <ol className="list-decimal pl-5 space-y-1">
        <li><Link className="underline" to="/profile">Sign in and open your profile</Link>.</li>
        <li>Choose Delete account and confirm.</li>
      </ol>
      <p>
        This deletes your name, email address, profile picture address, your link to Google or Facebook,
        and the spaces you own with their boxes. Their photos are removed within two days.
      </p>
      <p>
        If you share a space that you own, remove it first. Spaces that others have shared with you stay with them,
        including what you added there.
      </p>
      <p>Copies in backups are deleted when the backups expire.</p>
      <p>If you can no longer sign in, ask the person who runs this Storage Manager to delete your account.</p>
    </div>
  </main>
);

export default DataDeletion;
