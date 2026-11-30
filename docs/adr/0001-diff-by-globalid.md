# ADR 0001: Match elements by IFC GlobalId

**Status:** accepted · 30 Nov 2026

## Context
To diff two model versions, each element in v1 has to be paired with "the same" element in v2. The options were:
1. **GlobalId**: the IFC-mandated persistent identifier (22-char compressed GUID).
2. **Geometric/semantic matching**: pair elements by class + location + properties (fuzzy).
3. **Authoring-tool IDs**: e.g. Revit ElementId kept in a property set.

## Decision
Match on **GlobalId only**, using an ordinal (case-sensitive) comparison.

## Consequences
- ✅ Simple, fast (O(n) with a dictionary) and deterministic. It is also what IFC intends: authoring tools (Revit, Archicad, Tekla) keep GlobalIds stable across exports of the same element.
- ✅ Easy to explain in the UI: "same GlobalId = same element".
- ❌ If a tool regenerates GlobalIds (some exporters do, e.g. after copy/paste or with certain export settings), the element shows as removed + added rather than modified. This is documented as a limitation; fuzzy matching is a possible future option.
- ❌ Duplicate GlobalIds (invalid IFC) can't be paired reliably. The engine keeps the first occurrence and returns a warning instead of failing.
- Case-sensitive on purpose: the IFC GUID alphabet is base64-like, so `abc` and `ABC` are different IDs.
