/** An answer from the API that isn't a success. The message can be shown. */
export class ApiError extends Error {
  readonly status: number;

  constructor(status: number, message: string) {
    super(message);
    this.status = status;
  }
}

let signedOut: () => void = () => undefined;

/** Called when the API says that the session has ended. */
export function onSessionEnded(listener: () => void) {
  signedOut = listener;
}

/** Calls the API. The session is a cookie, which the browser sends by itself. */
export async function api<T = void>(method: string, path: string, body?: unknown): Promise<T> {
  const isForm = body instanceof FormData;
  const response = await fetch(`/api${path}`, {
    method,
    headers: body === undefined || isForm ? undefined : { "Content-Type": "application/json" },
    body: body === undefined ? undefined : isForm ? body : JSON.stringify(body),
  });
  if (response.status === 401) signedOut();
  if (!response.ok) throw new ApiError(response.status, await reason(response));
  const text = await response.text();
  return (text ? JSON.parse(text) : undefined) as T;
}

async function reason(response: Response): Promise<string> {
  try {
    const problem = await response.json();
    return problem.detail || problem.title || `Error ${response.status}`;
  } catch {
    // Not from the API itself, for example from the web server in front of it
    return response.status === 413 ? "The file is too large" : `Error ${response.status}`;
  }
}
