// Stands in for Google and Facebook on the server side, so that the tests can sign in to the
// real API. Nothing in the API knows about it: it is a proxy that the API's outgoing calls are
// sent through with HTTPS_PROXY, and a certificate that is trusted with SSL_CERT_FILE.
import { execFileSync } from "node:child_process";
import { mkdirSync, readFileSync } from "node:fs";
import http from "node:http";
import https from "node:https";
import path from "node:path";

const hosts = ["oauth2.googleapis.com", "www.googleapis.com", "openidconnect.googleapis.com", "graph.facebook.com"];

/** Starts the proxy. Returns the certificate that the API has to trust. */
export async function startFakeProviders({ port, folder }) {
  mkdirSync(folder, { recursive: true });
  const key = path.join(folder, "key.pem");
  const cert = path.join(folder, "cert.pem");
  execFileSync("openssl", ["req", "-x509", "-newkey", "rsa:2048", "-nodes", "-days", "2", "-subj", "/CN=fake providers",
    "-addext", `subjectAltName=${hosts.map((h) => `DNS:${h}`).join(",")}`, "-keyout", key, "-out", cert], { stdio: "ignore" });

  const providers = https.createServer({ key: readFileSync(key), cert: readFileSync(cert) }, answer);
  const proxy = http.createServer((_, response) => response.writeHead(405).end());
  proxy.on("connect", (request, socket) => {
    if (!hosts.includes(request.url.split(":")[0])) return socket.end("HTTP/1.1 403 Forbidden\r\n\r\n");
    socket.write("HTTP/1.1 200 OK\r\n\r\n");
    providers.emit("connection", socket);
  });
  await new Promise((done) => proxy.listen(port, done));
  return cert;
}

// The account travels inside the code and the access token, so nothing is set up in advance
async function answer(request, response) {
  const url = new URL(request.url, `https://${request.headers.host}`);
  let body = "";
  for await (const part of request) body += part;
  const isToken = /\/(token|access_token)$/.test(url.pathname);
  const form = new URLSearchParams(body || url.search);

  let json;
  if (isToken) {
    json = { access_token: form.get("code"), token_type: "bearer", expires_in: 3600 };
  } else {
    const token = request.headers.authorization?.replace(/^Bearer /i, "") ?? url.searchParams.get("access_token");
    const { id, email, name } = JSON.parse(Buffer.from(token, "base64url").toString());
    json = url.hostname === "graph.facebook.com"
      ? { id, email, name }
      : { sub: id, email, email_verified: true, name };
  }
  response.writeHead(200, { "Content-Type": "application/json" }).end(JSON.stringify(json));
}
