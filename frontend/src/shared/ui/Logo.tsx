/** Логотип магазина. Размер задаётся высотой через CSS, ширина подстраивается. */
export function Logo({ className }: { className?: string }) {
  return <img className={className ? `brand-logo ${className}` : 'brand-logo'} src="/img/logo.png" alt="WeakStore" width={480} height={293} />
}
