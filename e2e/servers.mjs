// Starts the API and the built web app for the tests. Needs the Postgres from server/compose.yaml.
import { spawn, spawnSync } from "node:child_process";
import { mkdtempSync, rmSync } from "node:fs";
import { tmpdir } from "node:os";
import path from "node:path";
import { startFakeProviders } from "./fake-providers.mjs";

const root = path.resolve(import.meta.dirname, "..");
const folder = mkdtempSync(path.join(tmpdir(), "storage-manager-e2e-"));
const proxy = "http://localhost:5090";
const cert = await startFakeProviders({ port: 5090, folder });

const dll = path.join(root, "server/src/StorageManager.Api/bin/Release/net10.0/StorageManager.Api.dll");
const api = { cwd: path.join(root, "server/src/StorageManager.Api"), stdio: "inherit" };
const env = {
  ...process.env,
  ASPNETCORE_ENVIRONMENT: "Development",
  ASPNETCORE_URLS: "http://localhost:5080",
  App__KeysPath: path.join(folder, "keys"),
  App__ImagesPath: path.join(folder, "images"),
  Auth__Google__ClientId: "test",
  Auth__Google__ClientSecret: "test",
  Auth__Facebook__AppId: "test",
  Auth__Facebook__AppSecret: "test",
  HTTPS_PROXY: proxy,
  https_proxy: proxy,
  NO_PROXY: "localhost",
  no_proxy: "localhost",
  SSL_CERT_FILE: cert,
};

if (spawnSync("dotnet", [dll, "migrate"], { ...api, env }).status !== 0) process.exit(1);
const children = [
  spawn("dotnet", [dll], { ...api, env }),
  spawn(process.execPath, ["node_modules/vite/bin/vite.js", "preview", "--port", "5173", "--strictPort"],
    { cwd: root, stdio: "inherit", env: { ...process.env, VITE_BACKEND: "homelab" } }),
];

function stop(code) {
  for (const child of children) child.kill();
  rmSync(folder, { recursive: true, force: true });
  process.exit(code);
}
for (const child of children) child.on("exit", () => stop(1));
for (const signal of ["SIGINT", "SIGTERM"]) process.on(signal, () => stop(0));
