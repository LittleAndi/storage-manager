import './style.css';

import { StrictMode, useEffect, useState } from 'react';
import { createRoot } from 'react-dom/client';
import App from './App';
import { BrowserRouter } from 'react-router-dom';
import { useAuthStore } from './state/authStore';
import { backend } from '@/backend';
import { Button } from '@/components/ui/button';

export function Root() {
  const [loading, setLoading] = useState(true);
  const [failed, setFailed] = useState(false);
  const setUser = useAuthStore((state) => state.setUser);

  useEffect(() => {
    // The app then shows the sign-in page, and comes back to the same page afterwards
    backend.auth.onSessionEnded?.(() => setUser(null));
    backend.auth.currentUser()
      .then(setUser)
      .catch((e) => {
        console.error(e);
        setFailed(true);
      })
      .finally(() => setLoading(false));
  }, [setUser]);

  if (loading) {
    return <div className="min-h-screen flex items-center justify-center text-xl">Loading...</div>;
  }
  if (failed) {
    return (
      <div className="min-h-screen flex flex-col items-center justify-center gap-4 px-4 text-center">
        <p>Storage Manager can't be reached right now.</p>
        <Button onClick={() => window.location.reload()}>Try again</Button>
      </div>
    );
  }
  return <App />;
}

// Earlier versions saved links to images, which stop working after a while
for (const key of ['spaceImageUrls', 'boxImageUrls']) window.localStorage.removeItem(key);

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <BrowserRouter>
      <Root />
    </BrowserRouter>
  </StrictMode>,
)
