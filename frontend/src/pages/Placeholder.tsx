export function Placeholder({ title }: { title: string }) {
  return (
    <section className="container" style={{ paddingTop: 64 }}>
      <h1 style={{ fontSize: 48, margin: 0 }}>{title}</h1>
      <p style={{ color: 'var(--text-3)' }}>Раздел будет реализован в следующих частях плана.</p>
    </section>
  )
}
