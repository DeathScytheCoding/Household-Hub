// Shows reminder notifications and, on devices where a member asked for it, keeps a copy to read with no connection.
// Household data stays on a device only in that copy. It is erased on sign-out, when the sign-in page is shown (which
// is what a rejected session leads to), and after 30 days without reaching the server.
const COPY = "hh-offline-v1";
const META = "/offline/meta";
const MAX_AGE_MS = 30 * 24 * 60 * 60 * 1000;
// A server that does not answer at all must not leave a member looking at a blank screen.
const SLOW_MS = 8000;
// Saved images and styles are used after this, when the server has not answered.
const ASSET_SLOW_MS = 3000;
const REFRESH_AFTER_MS = 10 * 60 * 1000;
const PARALLEL_DOWNLOADS = 4;
// A proxy answers like this while the app is down, and the app answers 503 while its database is.
const DOWN = [502, 503, 504];
// The app explains a 503 itself. These two come from the proxy and explain nothing.
const PROXY_DOWN = [502, 504];
const PAGE_PATH = /^\/(dashboard|lists|calendar|pages|routines)(\/|$)/;
const FORM_PATH = /\/(new|edit)$/;
const FILE_PATH = /^\/pages\/[0-9a-f-]{36}\/files\/[0-9a-f-]{36}$/;
const STATIC_PATH = /^\/(app\.css|manifest\.webmanifest|icon[^/]*\.(svg|png))$/;
const SIGNED_OUT_PATH = /^\/(login|setup|invite\/claim)$/;
const RECORD_PATH = /[0-9a-f]{8}-[0-9a-f-]{27}/;

// Counts erasures, so that a download that started before one cannot put anything back.
let erased = 0;
let refreshing = null;

async function forget() {
  erased++;
  await caches.delete(COPY);
}

async function readMeta() {
  if (!(await caches.has(COPY))) return null;
  const stored = await (await caches.open(COPY)).match(META);
  return stored ? stored.json() : {};
}

async function writeMeta(changes, started) {
  const meta = await readMeta();
  if (meta === null || started !== erased) return;
  await (await caches.open(COPY)).put(META, new Response(JSON.stringify({ ...meta, ...changes })));
}

// Stores an answer, if this device keeps a copy and nothing was erased since the request began.
async function keep(path, response, started) {
  if (!response.ok || response.status !== 200 || !(await caches.has(COPY)) || started !== erased) return;
  const headers = new Headers(response.headers);
  headers.set("x-saved-at", new Date().toISOString());
  const body = await response.blob();
  if (started !== erased) return;
  await (await caches.open(COPY)).put(path, new Response(body, { status: 200, headers }));
  await writeMeta({ contact: Date.now() }, started);
}

function isPage(path) {
  return PAGE_PATH.test(path) && !FORM_PATH.test(path) && !FILE_PATH.test(path);
}

async function saved(url) {
  const meta = await readMeta();
  if (meta === null) return null;
  if (meta.contact && Date.now() - meta.contact > MAX_AGE_MS) {
    await forget();
    return null;
  }
  const copy = await caches.open(COPY);
  // A record is the same page whatever its query says. A month or a search is not.
  return (await copy.match(url.pathname + url.search))
    || (await copy.match(url.pathname, { ignoreSearch: RECORD_PATH.test(url.pathname) || STATIC_PATH.test(url.pathname) }))
    || null;
}

function escapeHtml(text) {
  return text.replace(/[&<>"']/g, character => `&#${character.charCodeAt(0)};`);
}

async function asOfflinePage(response) {
  const savedAt = response.headers.get("x-saved-at");
  const when = new Date(savedAt).toLocaleString(undefined, { dateStyle: "medium", timeStyle: "short" });
  const note = `<p class='offline-note' role='status'>Saved copy, last updated ${escapeHtml(when)}.</p>`;
  // The server leaves an empty, hidden line for this. See OfflinePages.cs.
  const page = (await response.text())
    .replace("<body>", `<body data-offline="${escapeHtml(savedAt)}">`)
    .replace("<p id='offline-when' class='offline-note' role='status' hidden></p>", note);
  return new Response(page, { status: 200, headers: response.headers });
}

function plainPage(title, message) {
  const page = `<!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>${title} · Household Hub</title><style>body{font-family:system-ui,sans-serif;background:#f5f4ee;color:#23332e;margin:0;padding:1.5rem;line-height:1.5}h1{color:#183d36}.banner{margin:-1.5rem -1.5rem 1.5rem;padding:.5rem;background:#8d342e;color:#fff;text-align:center;font-weight:700}</style></head><body><p class="banner" role="alert">Offline</p><h1>${title}</h1><p>${message}</p><p><a href="/dashboard">Go to the dashboard</a></p></body></html>`;
  return new Response(page, { status: 200, headers: { "Content-Type": "text/html; charset=utf-8", "Cache-Control": "no-store" } });
}

function notSavedPage() {
  return plainPage("You are offline", "This page is not saved on this device. Connect to open it.");
}

function timeout(ms) {
  return new Promise((_, reject) => setTimeout(() => reject(new Error("The server did not answer")), ms));
}

async function openPage(event, url) {
  const started = erased;
  const network = fetch(event.request).then(response => {
    if (isPage(url.pathname)) event.waitUntil(keep(url.pathname + url.search, response.clone(), started));
    return response;
  });
  const copy = isPage(url.pathname) ? await saved(url) : null;
  try {
    const response = await (copy ? Promise.race([network, timeout(SLOW_MS)]) : network);
    if (copy && DOWN.includes(response.status)) return asOfflinePage(copy);
    if (PROXY_DOWN.includes(response.status)) return notSavedPage();
    return response;
  } catch {
    network.catch(() => {});
    return copy ? asOfflinePage(copy) : notSavedPage();
  }
}

// Files and styles: the server when it can be reached, and otherwise what was opened here before. A server that
// accepts a connection but never answers is given a few seconds; the saved copy is used in the meantime.
async function openAsset(event, url) {
  const started = erased;
  const network = fetch(event.request).then(response => {
    if (!DOWN.includes(response.status)) event.waitUntil(keep(url.pathname + url.search, response.clone(), started));
    return response;
  });
  network.catch(() => {});
  const copy = await saved(url);
  // A stylesheet is named by its content, so a saved copy under the same name is the same file and loads at once.
  if (copy && STATIC_PATH.test(url.pathname) && url.search && (await readMeta()) !== null) {
    const exact = await (await caches.open(COPY)).match(url.pathname + url.search);
    if (exact) return exact;
  }
  try {
    const response = await (copy ? Promise.race([network, timeout(ASSET_SLOW_MS)]) : network);
    if (DOWN.includes(response.status)) return copy || response;
    return response;
  } catch (error) {
    if (copy) return copy;
    throw error;
  }
}

async function change(event, url) {
  if (url.pathname === "/logout") {
    await forget();
  }
  const started = erased;
  try {
    const response = await fetch(event.request);
    if (event.request.mode === "navigate" && PROXY_DOWN.includes(response.status)) return notSentPage(url);
    // A change sent without leaving the page answers with the new page, which replaces the saved one.
    const after = response.redirected ? new URL(response.url) : null;
    if (after && isPage(after.pathname)) event.waitUntil(keep(after.pathname, response.clone(), started));
    return response;
  } catch (error) {
    if (event.request.mode !== "navigate") throw error;
    return notSentPage(url);
  }
}

function notSentPage(url) {
  return url.pathname === "/logout"
    ? plainPage("You are offline", "The saved copy on this device was erased. Sign out again when you are connected.")
    : plainPage("Not saved", "There is no connection, so it may not have been saved. Go back and check when connected.");
}

// Only a session the server accepts gets an answer here. Anything else erases the copy.
async function download(path, started) {
  const response = await fetch(path, { redirect: "manual" });
  if (response.type === "opaqueredirect") {
    await forget();
    return false;
  }
  await keep(path, response.clone(), started);
  return response;
}

async function refresh(force) {
  const meta = await readMeta();
  if (meta === null || (!force && meta.synced && Date.now() - meta.synced < REFRESH_AFTER_MS)) return 0;
  const started = erased;
  const answer = await fetch("/offline/pages", { redirect: "manual" });
  if (answer.type === "opaqueredirect") {
    await forget();
    return 0;
  }
  if (!answer.ok) throw new Error("The list of pages was refused");
  const { pages } = await answer.json();
  const queue = [...pages];
  const styles = new Set(["/icon.svg", "/manifest.webmanifest"]);
  let count = 0;
  await Promise.all(Array.from({ length: PARALLEL_DOWNLOADS }, async () => {
    while (queue.length > 0 && started === erased) {
      const response = await download(queue.shift(), started);
      if (!response || !response.ok) continue;
      count++;
      const style = /href='(\/app\.css\?v=[0-9a-f]+)'/.exec(await response.text());
      if (style) styles.add(style[1]);
    }
  }));
  for (const path of styles) {
    if (started === erased) await download(path, started);
  }
  await prune(new Set([...pages, ...styles, META]), started);
  await writeMeta({ synced: Date.now(), contact: Date.now() }, started);
  return count;
}

// Removes what the member can no longer see: deleted pages, and files of pages that are no longer listed.
async function prune(listed, started) {
  if (started !== erased || !(await caches.has(COPY))) return;
  const copy = await caches.open(COPY);
  for (const request of await copy.keys()) {
    const url = new URL(request.url);
    const owner = FILE_PATH.test(url.pathname) ? url.pathname.split("/files/")[0] : url.pathname;
    if (!listed.has(url.pathname + url.search) && !listed.has(owner)) await copy.delete(request);
  }
}

function refreshOnce(force) {
  refreshing = refreshing || refresh(force).finally(() => { refreshing = null; });
  return refreshing;
}

async function answerSetting(type, port) {
  if (type === "FORGET") {
    await forget();
    port.postMessage({ kept: false, message: "The copy was removed from this device." });
    return;
  }
  await caches.open(COPY);
  try {
    const count = await refreshOnce(true);
    const kept = await caches.has(COPY);
    port.postMessage({ kept, message: kept ? `Saved ${count} pages.` : "Sign in again to save a copy." });
  } catch {
    port.postMessage({ kept: true, message: "The copy is not complete yet. It will be finished when you are connected." });
  }
}

self.addEventListener("fetch", event => {
  const url = new URL(event.request.url);
  if (url.origin !== self.location.origin) return;
  if (event.request.method === "POST") {
    event.respondWith(change(event, url));
  } else if (event.request.method !== "GET") {
    return;
  } else if (SIGNED_OUT_PATH.test(url.pathname)) {
    event.respondWith(forget().then(() => fetch(event.request))
      .catch(() => plainPage("You are offline", "Connect to sign in.")));
  } else if (STATIC_PATH.test(url.pathname) || FILE_PATH.test(url.pathname)) {
    // A request for part of a file is left alone, so that a half file is never stored.
    if (!event.request.headers.has("range")) event.respondWith(openAsset(event, url));
  } else if (event.request.mode === "navigate") {
    event.respondWith(openPage(event, url));
  }
});
self.addEventListener("message", event => {
  if (event.data === "ACTIVATE") self.skipWaiting();
  else if (event.data?.type === "SYNC") event.waitUntil(refreshOnce(false).catch(() => {}));
  else if (event.data?.type === "KEEP" || event.data?.type === "FORGET") {
    event.waitUntil(answerSetting(event.data.type, event.ports[0]));
  }
});
self.addEventListener("activate", event => event.waitUntil(self.clients.claim()));
self.addEventListener("push", event => {
  let data = {};
  try { data = event.data ? event.data.json() : {}; } catch { /* Browsers require a notification for every push, so show the default one. */ }
  event.waitUntil(self.registration.showNotification(data.title || "Household Hub", {
    body: data.body || "Open Household Hub to see your reminders.",
    icon: "/icon-192.png",
    tag: data.tag || "household-hub",
    data: { url: data.url || "/dashboard" }
  }));
});
self.addEventListener("notificationclick", event => {
  event.notification.close();
  // Only addresses inside the app are opened. A new window keeps any half-filled form in an open one.
  const url = new URL(event.notification.data?.url || "/dashboard", self.location.origin);
  event.waitUntil(self.clients.openWindow(url.origin === self.location.origin ? url.href : "/dashboard"));
});
