const phones = ['/img/phone-pair.jpg', '/img/phones-duo.jpg', '/img/phones-trio.jpg']

/** Витринное фото, пока у товара или категории нет собственного снимка. */
export function stockImage(name: string): string {
  const n = name.toLowerCase()
  if (/часы|браслет|watch|band/.test(n)) return '/img/watches.jpg'
  if (/наушник|buds|airpods/.test(n)) return '/img/audio.jpg'
  if (/чехол|стекл|кабель|заряд|аккумулятор|аксессуар/.test(n)) return '/img/accessories.jpg'
  let h = 0
  for (const ch of n) h = (h * 31 + ch.charCodeAt(0)) >>> 0
  return phones[h % phones.length]
}
