# CLAUDE.md

@AGENTS.md

AGENTS.md is the canonical guide. This file only adds what is specific to Claude.

- Prefer the smallest change that fully solves the task. Do not add dependencies or abstractions nobody asked for.
- If `graphify-out/graph.json` exists, start code questions with `graphify query "<question>"`, and run `graphify update .` after changing code. The folder is local and ignored by Git.
- Before editing `docs/web/`, load the available design skills (`impeccable`, `design-taste-frontend`, `ui-ux-pro-max`). Then check the rendered page at 1440, 768, 390 and 320 px.
- Do not merge pull requests or run the Release workflow unless the user asks: both can publish a version.
- Never add `Co-Authored-By: Claude` or "Generated with Claude Code" to commits or pull requests in this repository.
