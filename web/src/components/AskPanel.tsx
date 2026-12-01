import { useMutation } from '@tanstack/react-query'
import { useEffect, useRef, useState, type FormEvent } from 'react'
import { api, ApiError } from '../api/client'
import type { AskResponse } from '../api/types'
import { describeCall, historyFrom, splitAnswer, suggestedQuestions } from '../lib/answer'

const MAX_QUESTION = 500

interface Turn {
  question: string
  answer?: string
  response?: AskResponse
  error?: string
}

function Answer({ response, onSelect }: { response: AskResponse; onSelect: (globalId: string) => void }) {
  return (
    <>
      <p className="ask-answer">
        {splitAnswer(response.answer, response.elements).map((part, i) =>
          'globalId' in part ? (
            <button key={i} type="button" className="link-button mono" title="Show in the table and 3D view" onClick={() => onSelect(part.globalId)}>
              {part.globalId}
            </button>
          ) : (
            <span key={i}>{part.text}</span>
          ),
        )}
      </p>
      <details className="ask-trace small">
        <summary>
          How I found this ({response.tools.length === 0 ? 'no lookups' : `${response.tools.length} lookup${response.tools.length > 1 ? 's' : ''}`})
        </summary>
        {response.tools.length > 0 && (
          <ol>
            {response.tools.map((t, i) => (
              <li key={i}>
                <code>{describeCall(t.name, t.arguments)}</code> <span className="muted">→ {t.summary}</span>
              </li>
            ))}
          </ol>
        )}
        <p className="muted">
          {response.model}
          {response.tokens != null && ` · ${response.tokens.toLocaleString('en-GB')} tokens`}
        </p>
      </details>
    </>
  )
}

/** "Ask the diff": questions answered by an AI model that can only call read-only tools on this diff (ADR 0004). */
export function AskPanel({ diffId, asksPerHour, onSelect }: { diffId: string; asksPerHour: number | null; onSelect: (globalId: string) => void }) {
  const [turns, setTurns] = useState<Turn[]>([])
  const [question, setQuestion] = useState('')
  const endRef = useRef<HTMLDivElement>(null)

  const ask = useMutation({
    mutationFn: (q: string) => api.ask(diffId, q, historyFrom(turns)),
    onMutate: (q) => setTurns((t) => [...t, { question: q }]),
    onSuccess: (response) =>
      setTurns((t) => t.map((turn, i) => (i === t.length - 1 ? { ...turn, answer: response.answer, response } : turn))),
    onError: (error, q) => {
      const message =
        error instanceof ApiError && error.status === 0 ? 'Network error: is the API running?' : error instanceof Error ? error.message : String(error)
      setTurns((t) => t.map((turn, i) => (i === t.length - 1 ? { ...turn, error: message } : turn)))
      setQuestion(q) // keep it, so a retry is one click
    },
  })

  useEffect(() => {
    if (turns.length > 0) endRef.current?.scrollIntoView?.({ block: 'nearest' })
  }, [turns])

  const submit = (q: string) => {
    const text = q.trim()
    if (!text || ask.isPending) return
    setQuestion('')
    ask.mutate(text)
  }

  const onSubmit = (e: FormEvent) => {
    e.preventDefault()
    submit(question)
  }

  return (
    <section className="ask box" aria-label="Ask the diff">
      <div className="ask-head">
        <h2>Ask the diff</h2>
        {turns.length > 0 && (
          <button type="button" className="link-button small" onClick={() => setTurns([])} disabled={ask.isPending}>
            New conversation
          </button>
        )}
      </div>

      {turns.length === 0 ? (
        <div className="ask-suggestions">
          {suggestedQuestions.map((s) => (
            <button key={s} type="button" className="chip" onClick={() => submit(s)} disabled={ask.isPending}>
              {s}
            </button>
          ))}
        </div>
      ) : (
        <div className="ask-log" aria-live="polite">
          {turns.map((t, i) => (
            <div key={i} className="ask-turn">
              <p className="ask-question">{t.question}</p>
              {t.response && <Answer response={t.response} onSelect={onSelect} />}
              {t.error && (
                <p className="error" role="alert">
                  {t.error}
                </p>
              )}
              {!t.response && !t.error && (
                <p className="muted small">
                  <span className="spinner" aria-hidden="true" /> Looking it up…
                </p>
              )}
            </div>
          ))}
          <div ref={endRef} />
        </div>
      )}

      <form className="ask-form" onSubmit={onSubmit}>
        <input
          type="text"
          aria-label="Question about this diff"
          placeholder="e.g. Which doors changed their fire rating?"
          maxLength={MAX_QUESTION}
          value={question}
          onChange={(e) => setQuestion(e.target.value)}
        />
        <button type="submit" className="primary" disabled={ask.isPending || !question.trim()}>
          Ask
        </button>
      </form>
      <p className="muted small ask-note">
        Answers come from an AI model (via Groq) that can only look up this diff's data, so check the linked elements. Questions and diff data are
        sent to the provider: don't type anything sensitive.
        {asksPerHour != null && ` Demo limit: ${asksPerHour} questions per hour.`}
      </p>
    </section>
  )
}
