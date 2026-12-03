self.addEventListener("install", event => { event.waitUntil(Promise.resolve()); });
self.addEventListener("message", event => { if (event.data === "ACTIVATE") self.skipWaiting(); });
self.addEventListener("activate", event => {
  event.waitUntil(self.clients.claim());
});
self.addEventListener("push", event => {
  let data = {};
  try { data = event.data ? event.data.json() : {}; } catch {}
  const title = data.count > 1 ? "Household Hub" : "Task reminder";
  const body = data.count > 1 ? `You have ${data.count} task reminders.` : "A task reminder is due.";
  event.waitUntil(self.registration.showNotification(title, {
    body, tag: data.tag || "task-reminder", data: { url: data.url || "/dashboard" }, renotify: false
  }));
});
self.addEventListener("notificationclick", event => {
  event.notification.close();
  const url = new URL(event.notification.data?.url || "/dashboard", self.location.origin).href;
  event.waitUntil((async () => {
    const windows = await self.clients.matchAll({ type: "window", includeUncontrolled: true });
    for (const client of windows) if (client.url.startsWith(self.location.origin) && "focus" in client) { await client.navigate(url); return client.focus(); }
    return self.clients.openWindow(url);
  })());
});
