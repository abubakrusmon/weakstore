import { useEffect, useRef, useState } from 'react'
import type { LayerGroup, Map as LeafletMap } from 'leaflet'
import './live-map.css'

export interface MapPoint { id: string; lat: number; lng: number; label: string; kind: 'courier' | 'order' }

/**
 * Карта OpenStreetMap прямо на странице (ключ не нужен). Библиотека подгружается только когда карта нужна.
 * Точки можно обновлять: карта не пересоздаётся, а при перемещении курьера не сбивает выбранный пользователем масштаб.
 */
export function LiveMap({ points, label }: { points: MapPoint[]; label: string }) {
  const box = useRef<HTMLDivElement>(null)
  const map = useRef<LeafletMap | null>(null)
  const layer = useRef<LayerGroup | null>(null)
  const fitted = useRef('')
  const [lib, setLib] = useState<typeof import('leaflet') | null>(null)
  const [failed, setFailed] = useState(false)

  useEffect(() => {
    let alive = true
    Promise.all([import('leaflet'), import('leaflet/dist/leaflet.css')])
      .then(([m]) => { if (alive) setLib((m as { default?: typeof import('leaflet') }).default ?? m) })
      .catch(() => { if (alive) setFailed(true) })
    return () => { alive = false }
  }, [])

  useEffect(() => () => { map.current?.remove(); map.current = null }, [])

  useEffect(() => {
    if (!lib || !box.current || points.length === 0) return
    try {
      if (!map.current) {
        map.current = lib.map(box.current, { scrollWheelZoom: false }).setView([points[0].lat, points[0].lng], 14)
        lib.tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', { maxZoom: 19, attribution: '© OpenStreetMap' }).addTo(map.current)
        layer.current = lib.layerGroup().addTo(map.current)
      }
      layer.current!.clearLayers()
      for (const p of points) {
        const marker = lib.circleMarker([p.lat, p.lng], {
          radius: p.kind === 'courier' ? 10 : 7, weight: 3, color: '#fff', fillOpacity: 1,
          fillColor: p.kind === 'courier' ? '#2563eb' : '#f59e0b',
        })
        const text = document.createElement('span') // имя приходит с сервера: только как текст, не как HTML
        text.textContent = p.label
        marker.bindTooltip(text).addTo(layer.current!)
      }
      // Подгоняем вид только когда изменился набор точек, а не их координаты.
      const set = points.map((p) => p.id).sort().join()
      if (fitted.current !== set) {
        fitted.current = set
        if (points.length > 1) map.current.fitBounds(points.map((p) => [p.lat, p.lng] as [number, number]), { padding: [30, 30], maxZoom: 15 })
        else map.current.setView([points[0].lat, points[0].lng], 15)
      }
    } catch { setFailed(true) }
  }, [lib, points])

  if (failed || points.length === 0) return null
  return <div ref={box} className="live-map" role="region" aria-label={label} />
}
