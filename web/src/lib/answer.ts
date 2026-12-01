import type { AskTurn } from '../api/types'

/** Shown before the first question; they work on any diff. */
export const suggestedQuestions = [
  'Summarise what changed.',
  'Which storey has the most changes?',
  'Which elements moved, and by how much?',
  'Which properties changed most often?',
]

export type AnswerPart = { text: string } | { globalId: string }

/**
 * Splits an answer into text and element links. Only ids in `elements` (those the server
 * checked against tool results) become links; anything else stays plain text.
 */
export function splitAnswer(answer: string, elements: readonly string[]): AnswerPart[] {
  if (elements.length === 0) return [{ text: answer }]
  const escaped = elements.map((e) => e.replace(/[$]/g, (c) => `\\${c}`))
  const pattern = new RegExp(`(?<![0-9A-Za-z_$])(${escaped.join('|')})(?![0-9A-Za-z_$])`, 'g')
  const parts: AnswerPart[] = []
  let last = 0
  for (const m of answer.matchAll(pattern)) {
    if (m.index > last) parts.push({ text: answer.slice(last, m.index) })
    parts.push({ globalId: m[0] })
    last = m.index + m[0].length
  }
  if (last < answer.length) parts.push({ text: answer.slice(last) })
  return parts
}

/** Earlier turns sent with the next question (the server keeps no chats and uses at most 4 turns). */
export function historyFrom(turns: readonly { question: string; answer?: string }[], maxTurns = 4): AskTurn[] {
  return turns
    .filter((t) => t.answer)
    .slice(-maxTurns)
    .flatMap((t) => [
      { role: 'user' as const, text: t.question },
      { role: 'assistant' as const, text: t.answer! },
    ])
}

/** "find_changes" + {"changedField":"FireRating"} → "find_changes(changedField: FireRating)". */
export function describeCall(name: string, argsJson: string): string {
  let args: Record<string, unknown> = {}
  try {
    args = JSON.parse(argsJson) as Record<string, unknown>
  } catch {
    // shown without arguments
  }
  const list = Object.entries(args)
    .map(([k, v]) => `${k}: ${typeof v === 'string' ? v : JSON.stringify(v)}`)
    .join(', ')
  return `${name}(${list})`
}
