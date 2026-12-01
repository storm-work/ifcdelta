import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { AskResponse } from '../api/types'
import { describeCall, historyFrom, splitAnswer, suggestedQuestions } from '../lib/answer'
import { AskPanel } from './AskPanel'

const DOOR = '1hO$Fj2bv8Bv1kJ_9PCOgC'

describe('answer helpers', () => {
  it('links only the checked GlobalIds, including ids with $ and _', () => {
    const parts = splitAnswer(`Door ${DOOR} and 0000000000000000000000 changed.`, [DOOR])
    expect(parts).toEqual([{ text: 'Door ' }, { globalId: DOOR }, { text: ' and 0000000000000000000000 changed.' }])
    expect(splitAnswer('Nothing.', [])).toEqual([{ text: 'Nothing.' }])
  })

  it('does not link an id inside a longer token', () => {
    expect(splitAnswer(`x${DOOR}`, [DOOR])).toEqual([{ text: `x${DOOR}` }])
  })

  it('sends only answered turns, newest last, capped', () => {
    const turns = [
      { question: 'q1', answer: 'a1' },
      { question: 'q2' }, // failed: not sent
      { question: 'q3', answer: 'a3' },
    ]
    expect(historyFrom(turns)).toEqual([
      { role: 'user', text: 'q1' },
      { role: 'assistant', text: 'a1' },
      { role: 'user', text: 'q3' },
      { role: 'assistant', text: 'a3' },
    ])
    expect(historyFrom(turns, 1)).toHaveLength(2)
  })

  it('describes a tool call readably', () => {
    expect(describeCall('find_changes', '{"changedField":"FireRating","limit":5}')).toBe('find_changes(changedField: FireRating, limit: 5)')
    expect(describeCall('get_diff_summary', '{}')).toBe('get_diff_summary()')
    expect(describeCall('x', 'not json')).toBe('x()')
  })
})

describe('AskPanel', () => {
  afterEach(() => vi.unstubAllGlobals())

  const renderPanel = (onSelect = vi.fn()) => {
    render(
      <QueryClientProvider client={new QueryClient({ defaultOptions: { mutations: { retry: false } } })}>
        <AskPanel diffId="d1" asksPerHour={20} onSelect={onSelect} />
      </QueryClientProvider>,
    )
    return onSelect
  }

  const reply = (status: number, body: unknown) =>
    new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

  it('asks a suggested question, links elements and shows the lookups', async () => {
    const response: AskResponse = {
      answer: `One door changed:\n- ${DOOR}: EI60 → EI30`,
      elements: [DOOR],
      tools: [{ name: 'find_changes', arguments: '{"changedField":"FireRating"}', summary: '1 element' }],
      model: 'groq/openai/gpt-oss-120b',
      tokens: 2577,
    }
    const fetchMock = vi.fn().mockResolvedValue(reply(200, response))
    vi.stubGlobal('fetch', fetchMock)
    const onSelect = renderPanel()

    expect(screen.getByText(/Demo limit: 20 questions per hour/)).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: suggestedQuestions[0] }))

    await userEvent.click(await screen.findByRole('button', { name: DOOR }))
    expect(onSelect).toHaveBeenCalledWith(DOOR)
    expect(screen.getByText('find_changes(changedField: FireRating)')).toBeInTheDocument()
    expect(screen.getByText(/2,577 tokens/)).toBeInTheDocument()

    const [url, init] = fetchMock.mock.calls[0] as [string, RequestInit]
    expect(url).toBe('/api/diffs/d1/ask')
    expect(JSON.parse(init.body as string)).toEqual({ question: suggestedQuestions[0], history: [] })
  })

  it('sends the previous turn as history', async () => {
    const ok = (answer: string): AskResponse => ({ answer, elements: [], tools: [], model: 'm', tokens: null })
    const fetchMock = vi.fn().mockResolvedValueOnce(reply(200, ok('Level 1.'))).mockResolvedValueOnce(reply(200, ok('Ten.')))
    vi.stubGlobal('fetch', fetchMock)
    renderPanel()

    const input = screen.getByLabelText('Question about this diff')
    await userEvent.type(input, 'Which storey changed most?{Enter}')
    await screen.findByText('Level 1.')
    await userEvent.type(input, 'How many changes?{Enter}')
    await screen.findByText('Ten.')

    const body = JSON.parse((fetchMock.mock.calls[1] as [string, RequestInit])[1].body as string)
    expect(body.history).toEqual([
      { role: 'user', text: 'Which storey changed most?' },
      { role: 'assistant', text: 'Level 1.' },
    ])
  })

  it('shows "busy" from the server and keeps the question for a retry', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(reply(503, { detail: 'The AI assistant is busy right now. Please try again in a minute.' })))
    renderPanel()

    const input = screen.getByLabelText('Question about this diff')
    await userEvent.type(input, 'Which windows moved?{Enter}')

    expect(await screen.findByRole('alert')).toHaveTextContent('busy right now')
    expect(input).toHaveValue('Which windows moved?')
  })
})
