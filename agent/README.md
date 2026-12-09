# agent/ — Miko agent-first assets

This directory holds only what is **specific to AI agents**. The reference content agents read
is the developer documentation in [`docs/`](../docs/), shipped alongside — there is one copy of
every page, maintained once.

- `.miko/llms.txt` — the agent's entry point: an index (in the [llms.txt](https://llmstxt.org)
  format) of the shipped docs, with the component list generated from `docs/components/ionic/`.
- `.miko/rules.md` — the rules every assistant gets; inlined into each entry file below.
- Each assistant has a project rules file and a configuration directory listed below.
- `.claude/settings.local.json` — a Claude Code permissions preset that enables and pre-approves
  the `miko` MCP server and nothing else (shell, edit and write permissions stay the user's
  decision); `.mcp.json` — points Claude Code at the Miko MCP debug server
  (`http://localhost:5800`, started by the simulator head via `AddMikoMcpServer()`).
  Both ship only with the multiplatform template, which has that head.
- `README.md` — this file (documents the source; **not** shipped).

## How it ships

[`templates/Miko.Templates.csproj`](../templates/Miko.Templates.csproj) injects, at pack time,
into both template content roots:

| Source | Lands in the generated app at |
| --- | --- |
| `agent/**` (except this README) | the app root (`CLAUDE.md`, `.miko/llms.txt`, …) |
| `docs/**/*.md` (except the root `index.md`) | `.miko/docs/` |

The mapping is mirrored by `tools/Miko.DocGen/AgentPackageLayout.cs`;
`tests/Miko.Docs.Demo.Tests` packs the templates, scaffolds an app from the package, and checks that
every file is there and every link in the shipped Markdown resolves inside the app.

When scaffolding, `--agent` selects what lands in the app (via the `.template.config`
modifiers):

```bash
dotnet new miko-multiplatform --layout=tabs --agent claude -o MyApp
dotnet new miko-razor --agent codex  -o MyApp
dotnet new miko-razor --agent cursor -o MyApp
```

Both templates support these values.

| `--agent` | Project rules | Configuration directory |
| --- | --- | --- |
| `claude` | `CLAUDE.md` | `.claude/` |
| `codex` | `AGENTS.md` | `.codex/` |
| `cursor` | `AGENTS.md` | `.cursor/` |
| `opencode` | `AGENTS.md` | `.opencode/` |
| `pi` | `AGENTS.md` | `.pi/` |
| `kimi` | `AGENTS.md` | `.kimi-code/` |
| `qwen` | `QWEN.md` | `.qwen/` |
| `gemini` | `GEMINI.md` | `.gemini/` |
| `grok` | `AGENTS.md` | `.grok/` |
| `copilot` | `AGENTS.md` | `.github/copilot-instructions.md` |

Every selection in the table includes `.miko/` with the index, rules, and docs.
The default value is `none`. With `miko-multiplatform --agent claude`, the template also
generates the Claude Code MCP client configuration for the simulator.

## Editing

- Agent-specific guidance goes here; everything else belongs in `docs/` so developers and agents
  read the same text.
- Links in these files are written **as they resolve in the generated app**: from `CLAUDE.md`,
  the shipped docs are at `.miko/docs/…`.
- `<!-- miko:… -->` regions are generated: run `dotnet run --project tools/Miko.DocGen` (building
  the solution does it too) — never edit between the markers by hand.
- Keep examples in the neutral `MyApp` namespace so they read correctly in any generated app.
