// Shows reminder notifications. It has no fetch handler and caches nothing, so household data never stays in the browser.
self.addEventListener("message", event => { if (event.data === "ACTIVATE") self.skipWaiting(); });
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
