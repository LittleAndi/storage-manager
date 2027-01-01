// Starts the API and the built web app for the tests. Needs the Postgres from server/compose.yaml.
// With E2E_CONTAINERS=1 it starts the container images instead, built with docker compose build,, with a Postgres of their own.
import { spawn, spawnSync } from "node:child_process";
import { chmodSync, mkdtempSync, rmSync } from "node:fs";
import { tmpdir } from "node:os";
import path from "node:path";
import { startFakeProviders } from "./fake-providers.mjs";

const root = path.resolve(import.meta.dirname, "..");
const folder = mkdtempSync(path.join(tmpdir(), "storage-manager-e2e-"));
const proxy = "http://localhost:5090";
const cert = await startFakeProviders({ port: 5090, folder });

function startPrograms() {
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
  return [
    spawn("dotnet", [dll], { ...api, env }),
    spawn(process.execPath, ["node_modules/vite/bin/vite.js", "preview", "--port", "5173", "--strictPort"],
      { cwd: root, stdio: "inherit", env: { ...process.env, VITE_BACKEND: "homelab" } }),
  ];
}

const compose = ["compose", "-f", path.join(import.meta.dirname, "compose.yaml")];
const composeOptions = { stdio: "inherit", env: { ...process.env, FAKE_PROVIDERS: folder } };

function startContainers() {
  // The API runs as another user, who also has to read the certificate
  chmodSync(folder, 0o755);
  return [spawn("docker", [...compose, "up"], composeOptions)];
}

const containers = process.env.E2E_CONTAINERS === "1";
const children = containers ? startContainers() : startPrograms();

function stop(code) {
  for (const child of children) child.kill();
  if (containers) spawnSync("docker", [...compose, "down", "--volumes"], composeOptions);
  rmSync(folder, { recursive: true, force: true });
  process.exit(code);
}
for (const child of children) child.on("exit", () => stop(1));
for (const signal of ["SIGINT", "SIGTERM"]) process.on(signal, () => stop(0));
