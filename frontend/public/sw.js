// Уведомления и копия самого приложения: без связи панель курьера должна открыться. Запросы к API не кэшируются.
const SHELL = 'wk-shell-v1'
const LIMIT = 80

self.addEventListener('install', () => self.skipWaiting())
self.addEventListener('activate', (event) => event.waitUntil(self.clients.claim()))

const wanted = (request) => {
  const url = new URL(request.url)
  if (request.method !== 'GET' || url.origin !== self.location.origin) return false
  return request.mode === 'navigate' || url.pathname.startsWith('/assets/') || url.pathname.startsWith('/icon-')
}

const keep = async (key, response) => {
  if (!response.ok) return
  const cache = await caches.open(SHELL)
  await cache.put(key, response)
  const keys = await cache.keys()
  // старые файлы прошлых сборок не копим
  await Promise.all(keys.slice(0, Math.max(0, keys.length - LIMIT)).map((k) => cache.delete(k)))
}

// Сначала сеть, копия — только когда сети нет: обновления сайта видны сразу.
self.addEventListener('fetch', (event) => {
  const { request } = event
  if (!wanted(request)) return
  const key = request.mode === 'navigate' ? '/' : request
  event.respondWith(fetch(request).then((response) => {
    event.waitUntil(keep(key, response.clone()))
    return response
  }).catch(async () => (await caches.match(key)) || Response.error()))
})

// Страница присылает файлы, загруженные до того, как service worker начал ей управлять.
self.addEventListener('message', (event) => {
  const urls = event.data && event.data.cache
  if (!Array.isArray(urls)) return
  event.waitUntil(Promise.all(urls.map((u) => fetch(u).then((r) => keep(u, r)).catch(() => undefined))))
})

self.addEventListener('push', (event) => {
  let data = {}
  try { data = event.data ? event.data.json() : {} } catch { data = { body: event.data && event.data.text() } }
  event.waitUntil(self.registration.showNotification(data.title || 'WeakStore', { body: data.body || '', icon: '/icon-192.png' }))
})

self.addEventListener('notificationclick', (event) => {
  event.notification.close()
  event.waitUntil(self.clients.matchAll({ type: 'window', includeUncontrolled: true }).then((list) => (list.length ? list[0].focus() : self.clients.openWindow('/'))))
})
