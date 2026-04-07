# Product Requirements Document: AI Assistant Foundry

## TL;DR; 

AI assistant skill files disappear when GitHub repos get deleted or pruned. `ai-assistant-foundry` is a personal archive that pulls skills from a curated list of repos, groups similar ones together using fuzzy matching with your confirmation, and stores every author's original files under one organized, Obsidian-compatible vault that lives on GitHub.

---

## Problem

AI assistant skill files are scattered across GitHub repos maintained by independent contributors. These repos disappear, delete files, and drift over time. There's no central archive, no deduplication, and no easy way to compare how different authors approach the same skill.

---

## Goal

Build a personal archive of AI assistant skills that:

- survives source repo deletions
- groups similar skills from different authors in one place
- is browsable on GitHub.com and inside Obsidian
- stays up to date with minimal effort

---

## Solution

Two repos working together:

**`ai-assistant-foundry`** — the archive. A git repo at `C:\AI Assistant Foundry` that doubles as an Obsidian vault. Skills are organized into named groups, with one subfolder per source author. Pushed to GitHub via GitHub Desktop.

**`ai-assistant-foundry-loader`** — the tool. A C# console app that fetches skills from a list of GitHub repos, groups similar skills using fuzzy string matching with human confirmation, and writes the results into the archive.

---

## Users

This is a personal tool. The primary user is the repo owner. The archive itself (`ai-assistant-foundry`) is public and browsable by anyone on GitHub.

---

## How it works

### Archive structure

```
ai-assistant-foundry/
  README.md                         # written once by hand, never touched by the tool
  index.md                          # auto-generated skill registry
  DotNet-Principal-Engineer/
    README.md                       # auto-generated group landing page
    sickn33/
      SKILL.md
      references/
        dotnet-guidelines.md
    otherusername/
      SKILL.md
  Kubernetes-Expert/
    README.md
    repo3/
      SKILL.md
```

Each skill group is a folder. Each author's contribution lives in a subfolder named after their GitHub username, preserving the original file structure including any `references/`, `scripts/`, or other support folders.

### Loader workflow

1. Read `repos.json` — a hardcoded list of source GitHub repos.
2. Call the GitHub REST API to list top-level folders in each repo. A folder is treated as a skill if it contains a `SKILL.md`.
3. Check `_sources.json` in the vault root. Skip any skill already archived.
4. For each new skill, score it against existing vault group names using fuzzy string matching (FuzzySharp token-set ratio). Display the top 9 matches ranked by score.
5. The user picks a match or enters a new group name.
6. Fetch the full file tree for the skill folder using the GitHub Trees API. Download all files with allowed extensions.
7. Write files into `{groupName}/{owner}/`, preserving subfolder structure.
8. Record the source in `_sources.json` immediately so progress survives an interrupted run.
9. After all skills are processed, regenerate `index.md` and all group `README.md` files.

### File download rules

Only files with these extensions are downloaded: `.md` `.txt` `.ps1` `.sh` `.json` `.yaml` `.yml` `.cs` `.py` `.ts` `.js`

Binary files and anything else are skipped and logged to the console. The allowed list is configurable in `repos.json`.

---

## Auto-generated files

The loader writes three types of files. It never touches `README.md` at the vault root.

| File | Written by | When |
|---|---|---|
| `index.md` (root) | loader | every run that makes changes |
| `{group}/README.md` | loader | every run that makes changes |
| `README.md` (root) | you, by hand | once, at setup |
| `_sources.json` | loader | after each skill is archived |

---

## Tech stack

| Component | Choice |
|---|---|
| Language | C# (.NET 8) console app |
| GitHub API | Octokit NuGet package |
| Fuzzy matching | FuzzySharp NuGet package |
| Config | `repos.json` (System.Text.Json) |
| Archive format | Markdown files in a git repo |
| Obsidian | vault pointed at `C:\AI Assistant Foundry` |

No database. No background service. No installer.

---

## Idempotency

Re-running the loader is safe. `_sources.json` tracks every archived skill by owner, repo, and folder name. Processed skills are skipped without prompting. If a run is interrupted, the manifest is written after each individual skill, so only unprocessed skills appear on the next run.

---

## GitHub rate limits

The loader uses the GitHub REST API without authentication by default, which allows 60 requests per hour. For repos with many skills, an optional `gitHubToken` field in `repos.json` raises this to 5,000 per hour. The token only needs `public_repo` read scope.

---

## Out of scope

- Private GitHub repos
- Skills nested more than one level deep inside a repo
- Renaming or merging existing vault groups (done by hand)
- Refreshing an existing archived skill (delete the owner subfolder and re-run)
- GUI or web interface

---

## Success criteria

- Running the loader against a new repo produces correctly grouped skill files in the vault with no manual file manipulation.
- Re-running against the same repo produces no changes and no prompts.
- The vault is browsable on GitHub.com — every group folder renders a README, and the root `index.md` links to every skill variant.
- The vault opens in Obsidian as a functional vault with working internal links.