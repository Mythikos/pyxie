# Pyxie

Pyxie is a local kanban board for coding agents. Queue a card, choose its worker and optional reviewer, and start the pipeline. Pyxie runs the work in Docker, checks the resulting commit, can have another agent try to break it, and merges it into the project's target branch.

![The board, with cards in the Queue, In Progress, Gates, Review, Challenge, and Complete lanes](docs/images/board.png)

## How the agent loop works

```mermaid
flowchart LR
    Q[Queue] --> W[In Progress]
    W --> G[Gates]
    G -->|Checks fail| W
    G -->|Checks pass| R[Review]
    G -->|Checks pass, no reviewer| H[Challenge]
    R -->|Changes requested| W
    R -->|Approved| H
    H -->|Finding with proof| P[Proof check]
    H -->|Finding with proof, no reviewer| W
    H -->|Never, declined, nothing found, or no proof| M[Merge]
    P -->|Proof is valid| W
    P -->|Proof is invalid| M
    M -->|Merged| C[Complete]
```

The worker implements the card on its branch. If a gate fails, Pyxie sends the card back to **In Progress** with the failing output in the worker’s next briefing. If the gates pass but the reviewer requests changes, the reviewer’s findings go back to the worker the same way.

Each revision goes through the gates again. On the next review, the reviewer gets the worker’s handoff, the new gate results, and the previous findings so it can check whether the revision addressed them. Pyxie merges once the same commit clears all required checks. If the card uses its last attempt, it returns to the **Queue** in error for a person to retry.

### The challenge

A reviewer checks that the work does what the card asks. A project can also have a **challenger**, an agent that then tries to break the approved work. It must prove what it finds with a script, data, a log, attached files, or an exact walk-through of the code. The challenge, the proof check, and the merge all run in the **Challenge** lane, and every outcome is noted in the card’s history.

| The challenger | What happens |
| --- | --- |
| Finds nothing, or declines because the change is not worth challenging | Pyxie merges the card |
| Reports a finding without proof | The finding is recorded and Pyxie merges the card |
| Reports a finding with proof | The card’s reviewer checks the proof, and decides whether to run a script that came with it. If the proof is valid, the card goes back to the worker. If it is not, Pyxie merges the card |

Choose the challenger in **Settings → Agents**. Each card is then set to **Never**, **Challenger’s choice**, or **Always**; on Always, declining is an error that uses an attempt. A new card starts on Challenger’s choice when the project has a challenger and on Never when it has none. That is saved with the card, so adding a challenger later does not change the cards you already have. If the project loses its challenger, unfinished cards on Challenger’s choice become Never; Pyxie refuses that while an unfinished card is on Always.

#### Cards without a reviewer

**On a card without a reviewer, a finding with proof goes straight back to the worker, and nobody checks the proof first.**

- **Why:** checking the proof is the reviewer’s job, and no other agent on the card can do it. Pyxie does not judge proof itself, and it does not merge over a finding that came with some.
- **What it costs:** the card uses an attempt, and the new work goes through the gates and the challenge again. The challenger can be wrong, so a mistaken finding can send good work back. If that happens on the last attempt, the card stops in error.
- **How to avoid it:** give the card a reviewer, or set its challenge to **Never**.

A finding without proof never sends a card back, with or without a reviewer.

## Features

| Feature | What you can do |
| --- | --- |
| Local MCP server | Connect an external agent to browse code and diffs, queue cards, read round reports, and retrieve attachments. [MCP tools and examples](docs/mcp.md) |
| Workers, reviewers, and a challenger | Assign Claude Code, Codex, DeepSeek Harness, Antigravity, or a custom command per card, and choose one agent per project to [challenge](#the-challenge) approved work. Choose account or API-key authentication for each supported harness. |
| Project instructions | Edit the worker briefing and the reviewer and challenger criteria in **Settings → Instructions**. Preview each briefing with sample round data. [Round briefings](docs/pipeline.md#briefings) |
| Gates and merges | Require builds, tests, or linters to pass before review. If a merge conflicts, the merge agent or card's worker resolves it, then the resolution goes through the checks again. [Pipeline](docs/pipeline.md) |
| Card history and media | Attach reference files to a card and inspect reports, screenshots, or recordings from individual rounds, including failed attempts. Capture tools come from the project image. [Card media](docs/media.md) |
| Project repositories | Import a local folder or URL into a project-local bare Git repository called the hub. Clone, pull, or push to the hub, browse branches and history, or download a branch as a ZIP. |
| Sandboxes and settings | Customize the project Dockerfile and transfer agents, ordered gates, category colors, sandbox settings, and instructions between projects. [Sandboxes](docs/sandboxing.md) · [Settings files](docs/settings-file.md) |

![Settings, with agents, gates, categories, and the sandbox Dockerfile](docs/images/settings.png)

## Run locally

You need Git, and Docker with Linux containers: Docker Desktop on Windows or macOS, or Docker Engine on Linux (rootless Docker is not supported). On Linux your user must be able to run `docker` without `sudo`.

One command downloads Pyxie, builds it in Docker for your machine, starts it, and opens the board in your browser:

| System | Command |
| --- | --- |
| Linux, macOS | `git clone https://github.com/Mythikos/pyxie.git && ./pyxie/start.sh ./pyxie` |
| Windows (PowerShell) | `git clone https://github.com/Mythikos/pyxie.git; .\pyxie\start.cmd .\pyxie` |

The last word is the Git repository the board opens on. The command uses Pyxie's own as an example; give the folder of yours instead. It is imported the first time, and Pyxie works on a copy, never in your folder. The first build takes a few minutes. Press Ctrl+C to stop, and run `./pyxie/start.sh` or `.\pyxie\start.cmd` to start again; `git pull` first to update.

### Other ways to run it

**A release.** Download the ZIP for your operating system and processor from [GitHub Releases](https://github.com/Mythikos/pyxie/releases) and extract it; it includes the .NET runtime. In that folder, run `.\Pyxie.Web.exe` on Windows or `./Pyxie.Web` on macOS and Linux, and open the URL it prints.

**From source.** Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), then:

```shell
git clone https://github.com/Mythikos/pyxie.git
cd pyxie
dotnet run --project src/Pyxie.Web
```

Open the URL printed at startup, by default <http://localhost:5280>. The included launch profile runs in the Development environment.

### Updating

Pyxie updates each project's database when it opens the project, and first copies it to `backups` in the project's folder. Projects from v1.0.0 on keep their cards and history. See [updating a project](docs/settings-file.md#updating-a-project) to go back.

### First card

Import a repository on the Repository page, configure a worker in Settings, and add a card to the Queue. The pipeline starts stopped on each launch. Start it from the header. Blocked cards and cards that exhaust their attempts return to the top of the Queue for retry (five attempts by default).

### Agent setup

Agents run unattended in their sandbox, which is the boundary, so their arguments run the harness in print mode with every permission: `-p --dangerously-skip-permissions` for Claude Code and `exec --dangerously-bypass-approvals-and-sandbox --skip-git-repo-check` for Codex. Antigravity takes `--dangerously-skip-permissions` alone, because its `-p` expects the prompt as an argument. All harnesses receive the prompt on standard input.

In Settings → Agents, select **Account** or **API key** for Claude Code, Codex, DeepSeek, or Antigravity. For an account, save the token from `claude setup-token` in `secrets\claude-oauth-token`, sign into Codex with ChatGPT using `codex login` and file storage, sign into DeepSeek with `dsh web`, or [make an Antigravity sign-in](docs/sandboxing.md#antigravity-account). For an API key, save the provider key in `secrets\anthropic-api-key`, `secrets\openai-api-key`, `secrets\deepseek-api-key`, or `secrets\gemini-api-key` under the workspace root. Settings → Sandbox shows which credentials are present. If both are available, the agent uses the selected method. A missing selected credential blocks the round.

## Connect an MCP client

To connect a local external agent, open **Settings → Global**, enable MCP access, and copy the displayed Streamable HTTP endpoint into the client. This applies to all projects and works before opening one. See [external agent setup and workflows](docs/mcp.md).

## Configuration

Set in `src/Pyxie.Web/appsettings.json`, an environment-specific file, or environment variables (for example `Workspace__Root`).

| Key | Default | Purpose |
| --- | --- | --- |
| `Database:Provider` | `Sqlite` | Database provider. Unknown values fail at startup |
| `Pipeline:Workers` | `5` | Cards that run at once (1-32) |
| `Pipeline:RoundTimeoutMinutes` | `60` | How long an agent may run in one round (1-1440) |
| `Pipeline:PollIntervalSeconds` | `5` | How often idle workers look for work (1-300) |
| `Workspace:Root` | `%LOCALAPPDATA%\Pyxie` | Where Pyxie keeps its data: the machine database (`pyxie.db`, the list of projects), the sign-ins agents' sandboxes get (`secrets`), and one folder per project under `projects` (its database, hub, the host side of its card sandboxes, and round logs). Keep it outside every repository |
| `Workspace:Repository` | empty | The full path of a local Git repository whose project is open at startup, imported the first time |
| `AllowedHosts` | `localhost;127.0.0.1;[::1]` | Host names the app answers to. Pyxie has no sign-in and runs commands, so it only answers local names, which stops other web pages reaching it through DNS rebinding |

## Develop

```
dotnet build -warnaserror
dotnet test
dotnet format --verify-no-changes
```

Set `PYXIE_DOCKER_TESTS=1` to also run the tests that need Docker. See [AGENTS.md](AGENTS.md) and [docs/coding-standards.md](docs/coding-standards.md).

## License

[MIT](LICENSE)
