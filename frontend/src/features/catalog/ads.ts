/**
 * Рекламные блоки в ленте каталога. Сейчас это демонстрационные примеры:
 * перед запуском замените на объявления рекламодателей, с которыми есть договорённость
 * (их тексты, картинки и ссылки). Пустой массив отключает рекламу.
 */
export interface Ad { id: string; brand: string; title: string; text: string; color: string; href?: string; img?: string }

export const ads: Ad[] = [
  { id: 'kfc', brand: 'KFC', title: 'Проголодались?', text: 'Здесь может быть акция ресторана', color: '#ae121f', img: '/img/ad-kfc.jpg' },
  { id: 'vkusvill', brand: 'ВкусВилл', title: 'Свежее и натуральное', text: 'Доставим бесплатно за 1–2 часа', color: '#1e5a24', img: '/img/ad-vkusvill.jpg' },
]

/** Баннер после 4-го товара, дальше через каждые 8. */
export const adAfter = (index: number): Ad | null => {
  if (ads.length === 0 || index < 3 || (index - 3) % 8 !== 0) return null
  return ads[((index - 3) / 8) % ads.length]
}
