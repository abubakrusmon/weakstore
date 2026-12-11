import '@testing-library/jest-dom/vitest'
import { configure } from '@testing-library/react'
import { afterEach, vi } from 'vitest'
import { maintenanceStore } from './shared/api/client'
import { hubs } from './shared/realtime/signalr.mock'

window.scrollTo = () => {}

// Живого соединения в тестах нет: хаб подменён, события можно вызвать через hubs.
vi.mock('@microsoft/signalr', () => import('./shared/realtime/signalr.mock'))
afterEach(() => { maintenanceStore.set(null); hubs.length = 0 })

// На загруженной машине секунды по умолчанию не хватает — тесты падали случайным образом.
configure({ asyncUtilTimeout: 5000 })
const waitFor = vi.waitFor.bind(vi)
vi.waitFor = ((fn, options) => waitFor(fn, typeof options === 'number' ? options : { timeout: 5000, ...options })) as typeof vi.waitFor
