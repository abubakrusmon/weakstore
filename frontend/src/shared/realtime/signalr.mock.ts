/** Подмена @microsoft/signalr для тестов. */
export class FakeHub {
  url = ''
  started = false
  stopped = false
  handlers: Record<string, (payload?: unknown) => void> = {}
  closed: (error?: Error) => void = () => {}
  on(event: string, handler: (payload?: unknown) => void) { this.handlers[event] = handler }
  onclose(handler: (error?: Error) => void) { this.closed = handler }
  async start() { this.started = true }
  async stop() { this.stopped = true }
}

export const hubs: FakeHub[] = []

export class HubConnectionBuilder {
  private hub = new FakeHub()
  withUrl(url: string) { this.hub.url = url; return this }
  withAutomaticReconnect() { return this }
  configureLogging() { return this }
  build() { hubs.push(this.hub); return this.hub }
}

export const LogLevel = { None: 6 }
