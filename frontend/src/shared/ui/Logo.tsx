/** Логотип магазина. Картинка зависит от темы (см. theme.css), размер задаётся высотой. */
export function Logo({ className }: { className?: string }) {
  return <span className={className ? `brand-logo ${className}` : 'brand-logo'} role="img" aria-label="WeakStore" />
}
