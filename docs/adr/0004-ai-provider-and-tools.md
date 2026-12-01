# ADR 0004: "Ask the diff" on read-only tools, with an OpenAI-compatible provider list (Groq first)

**Status:** accepted · 1 Dec 2026

## Context
M4 adds a chat that answers questions about one comparison ("Which doors changed their fire rating?"). It must:
- give correct answers about the diff, not plausible guesses;
- be safe on a public demo, where anyone can type anything and uploaded IFC files may contain hostile text;
- cost $0 on the demo;
- keep the AI provider swappable (workspace rule).

Provider facts checked on 1 Dec 2026:

| Provider | Result |
|---|---|
| **Gemini** | New Google projects on Alex's account are refused with *"free tier not available for this project"* (403). The one key that still works is shared with another site, so the two would share a quota. |
| **OpenAI** | No free tier. |
| **Groq** | Free, no card. `openai/gpt-oss-120b` and `openai/gpt-oss-20b` both made correct tool calls in a test. Limits: 1,000 requests/day and 8,000 tokens/minute per model. `qwen/qwen3.8-27b` was rejected: 1,000 output tokens/minute is too low. |

## Decision
- **Tool calling, not text-to-SQL.** The model may only call a few read-only C# functions. Each runs a fixed, parameterised EF Core query, scoped on the server to the diff being viewed. The model never sees SQL, table names or other diffs. Tool arguments are checked against enums and limits before anything runs.
- **One protocol: OpenAI-compatible Chat Completions**, through `Microsoft.Extensions.AI` (`IChatClient`) and its OpenAI adapter. The base URL is configurable, so Groq, OpenAI and Gemini's OpenAI-compatible endpoint all use the same code.
- **An ordered provider list in config.** The default is Groq `gpt-oss-120b`, then Groq `gpt-oss-20b`. If a provider returns 429 or 5xx, the next one is tried. If all are busy, the user gets a polite *"busy, try again in a minute"* (503 + `Retry-After`).
- **Our own tool loop**, not `UseFunctionInvocation()`, for three reasons: a hard cap on rounds and tokens, a trace of the tool calls (shown in the UI and scored by the evals), and fallback to the next provider in the middle of a conversation.
- **Answers point to evidence.** Every GlobalId the answer mentions must have come from a tool result. The UI turns those into links that select the element in the table and the 3D view.

## Consequences
- ✅ No SQL injection and no reads across projects, whatever the prompt says. The worst a prompt injection hidden in an IFC file can do is change the wording of one answer.
- ✅ $0 on the demo, and switching to OpenAI or Gemini is a config change.
- ✅ Every answer can be checked: the eval set scores which tools were called and the facts in the answer, and the UI shows the tool calls.
- ❌ The tools cover only the questions they were designed for. Anything else is answered with "I can't see that in this diff" (by design, and covered by an eval question).
- ❌ The free tier allows a few questions a minute and a few hundred a day. The demo shows "busy" above that.
- ❌ Open-weight models via Groq can be weaker than the strongest commercial ones. The eval set measures this, and the README reports the numbers.
