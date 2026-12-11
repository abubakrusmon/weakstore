import type { ReactNode } from 'react'

// Текст страниц сервер не очищает, поэтому разбираем его сами и строим только React-элементы:
// любые теги выводятся как обычные символы, dangerouslySetInnerHTML не используется.

const safeHref = (url: string) => /^(https?:\/\/|mailto:|tel:|\/(?!\/))/i.test(url)

function inline(text: string): ReactNode[] {
  const out: ReactNode[] = []
  const re = /\*\*([^*]+)\*\*|\[([^\]]+)\]\(([^)\s]+)\)/g
  let last = 0
  for (let m = re.exec(text); m; m = re.exec(text)) {
    if (m.index > last) out.push(text.slice(last, m.index))
    if (m[1]) out.push(<strong key={m.index}>{m[1]}</strong>)
    else if (safeHref(m[3])) out.push(<a key={m.index} href={m[3]} rel="noopener noreferrer">{m[2]}</a>)
    else out.push(m[2])
    last = re.lastIndex
  }
  if (last < text.length) out.push(text.slice(last))
  return out
}

export function SafeText({ text }: { text: string }) {
  const blocks: ReactNode[] = []
  let list: string[] = []
  let paragraph: string[] = []
  const flush = () => {
    if (list.length) blocks.push(<ul key={blocks.length}>{list.map((x, i) => <li key={i}>{inline(x)}</li>)}</ul>)
    if (paragraph.length) blocks.push(<p key={blocks.length}>{inline(paragraph.join(' '))}</p>)
    list = []; paragraph = []
  }
  for (const line of text.replace(/\r/g, '').split('\n')) {
    const heading = /^(#{1,3})\s+(.*)$/.exec(line)
    const item = /^\s*[-*]\s+(.*)$/.exec(line)
    if (!line.trim()) flush()
    else if (heading) {
      flush()
      const H = heading[1].length === 1 ? 'h2' : 'h3'
      blocks.push(<H key={blocks.length}>{inline(heading[2])}</H>)
    } else if (item) { if (paragraph.length) flush(); list.push(item[1]) }
    else { if (list.length) flush(); paragraph.push(line.trim()) }
  }
  flush()
  return <>{blocks}</>
}
