# GitLab merge request reviewer

A local Windows application that reviews GitLab merge requests when a comment mentions a project's bot. Three models
review the same commit independently, a separate verifier checks every finding against the source, and the application
publishes confirmed findings as discussions and keeps one summary note current.

The bot approves a clean, fully reviewed revision in GitLab by default. Set `"autoApprove": false` on a project to
keep reviews advisory. With `"autoMerge": true` it also squashes and merges what it approved, after a final check. The
application never pushes, edits the MR title or description, or changes project settings.

> **Agents run with your Windows account's full access and read untrusted merge request content.** Read
> [Risks of full access](#risks-of-full-access) before you run it.

## Requirements

- Windows 11, the .NET 10 SDK to build and the ASP.NET Core 10 runtime to run
- Git 2.41 or later and PowerShell 7
- An ngrok account with a reserved domain, and `ngrok.exe` with support for configuration version 3
- GitLab with webhook signing tokens (19.0 or later). For an older version, set `"authentication": "LegacyToken"` on
  the project and store the webhook's secret token instead.
- The model CLIs, each signed in under the account that runs the reviewer. Check [session retention](#agent-sessions)
  for Claude Code.

| CLI | Profile | Used for |
|---|---|---|
| `agy` | `%USERPROFILE%\.gemini\antigravity-cli` | Gemini Neon |
| `claude` | `%USERPROFILE%\.claude-personal` through `CLAUDE_CONFIG_DIR` | Claude Opus 5.6, Claude Haiku 5.5 |
| `codex` | `%USERPROFILE%\.codex` | GPT-6.3 Astra, GPT-6.1 Terra |

- Docker Desktop with Linux containers, only for .NET build checks

## Build and publish

```powershell
dotnet build CodeReviewer.slnx -c Release
dotnet publish src/CodeReviewer -c Release -r win-x64 --self-contained false -o artifacts/CodeReviewer
```

The examples below call `CodeReviewer`. Use `.\artifacts\CodeReviewer\CodeReviewer.exe`, or add that folder to `PATH`.
Stop the reviewer before you publish again, because Windows locks a running executable.

## First-time setup

The data directory defaults to `%LOCALAPPDATA%\CodeReviewer`. To change it, set `CODE_REVIEWER_DATA` or put
`--data-dir <path>` before each command. Keep custom data and `workspaceRoot` folders private. Let the reviewer create
them when possible. It leaves existing permissions unchanged and warns about shared access in `run` and `doctor`.

1. Run `CodeReviewer tunnel configure` to create the data directory, set the ngrok domain and store the authtoken.
2. Copy the existing `ngrok.exe` to the tools folder. This is the only file taken from an older reviewer.
   Adjust `$data` if you chose a custom directory.

   ```powershell
   $data = "$env:LOCALAPPDATA\CodeReviewer"
   New-Item -ItemType Directory -Force "$data\tools" | Out-Null
   Copy-Item 'C:\path\to\ngrok.exe' "$data\tools\ngrok.exe"
   ```

3. Prepare each project in GitLab as described below.
4. Run `CodeReviewer projects add <alias>` for each project. Enter a short instance key such as `main` first. For a new
   key, enter the GitLab address next. Then enter the project ID, allowed user IDs, CI policy and both tokens.
5. Check everything: `CodeReviewer doctor`

Tokens are read only from hidden prompts and stored in the `secrets` folder, encrypted with DPAPI for your Windows
account. They are never printed or written to the settings.

### Settings

The commands above create `settings.json` in the data directory. [settings.example.json](settings.example.json) shows
two projects and the settings you are most likely to change. A missing setting uses its default, a misspelled one is an
error, and a list in the file replaces the default list. Restart the reviewer after a change.

| Setting | Meaning |
|---|---|
| `instances.<key>.baseUrl` | Full GitLab address with its port and subpath. Keep the key, because history and sessions use it. |
| `webhook.port`, `webhook.path` | Local listener on 127.0.0.1 and the public path. |
| `executables.<tool>` | Absolute path of `git`, `agy`, `claude`, `codex`, `ngrok`, `docker` or `pwsh` when it is not found. |
| `limits`, `retention`, `build` | Concurrency, time limits, how long records are kept, and the build container. |
| `build.cpus`, `build.memoryMegabytes` | Each build defaults to 6 CPUs and 4096 MiB, capped by Docker's available resources. |
| `build.compareBaseline` | Compare compiler messages with the base commit when the head has diagnostics. Enabled by default. |
| `models` | Agents, model IDs, efforts and roles. |
| `projectDefaults`, `projects[]` | Allowed user IDs, minimum role (40 is Maintainer) and CI policy. |
| `projects[].routeKey` | Extra path segment for this project's webhook: `/webhooks/gitlab/<routeKey>`. |
| `projects[].requireBuild` | A skipped .NET build makes a review partial. |
| `projects[].autoApprove` | Submit and manage the bot's own GitLab approval after a clean full review. On by default, including for existing projects. |
| `projects[].autoMerge` | Squash and merge a revision that the bot approved. Off by default, needs `autoApprove`. See [Automatic merge](#automatic-merge). |
| `projects[].deleteSourceBranch` | Delete the source branch with an automatic merge. On by default. Turn it off when you merge from long-lived branches. GitLab keeps protected branches. |
| `projects[].blockingP2Categories` | Map each blocking P2 category to its policy reason. Valid names are `correctness`, `regression`, `data-integrity`, `error-handling`, `concurrency`, `performance`, `security`, `compatibility`, `recovery`, `transactions`, `missing-coverage` and `convention`. |
| `projects[].resolveVerifiedFixes` | The bot resolves its own threads after a recheck confirms the fix. Off by default. |

### Project setup in GitLab

1. **Project access token** (Settings > Access tokens): select the scopes `api` and `read_repository`. Use the lowest
   role that works. Reporter can read and comment, Developer is needed for `resolveVerifiedFixes`, and only Maintainer
   lets `doctor` read the state of the webhook. Automatic approval requires an
   [eligible approver](https://docs.gitlab.com/api/merge_request_approvals/#approve-merge-request). Automatic merging
   requires a role that may merge into the target branch, which is often Maintainer for a protected branch.
   GitLab creates one bot user for each token. Its username is what
   you mention.
2. **Webhook** (Settings > Webhooks): enter the URL that `projects add` prints, such as
   `https://reviewer.example.com/webhooks/gitlab`. Generate a signing token and save it at once, because GitLab shows it
   only once. Select the trigger **Comments** and keep SSL verification on.

Comment events are enough. Summaries are refreshed by polling every five minutes. If you also select merge request and
pipeline events, summaries change sooner. No event other than a mention ever starts a review.

## Run and stop

Copy `Code Reviewer.cmd` from the published folder to the Desktop and double-click it. It opens a menu to start the
reviewer, set up projects and the tunnel, check the setup and look up agent sessions. On the Desktop it expects the
published folder at `Desktop\Personal\code-reviewer\artifacts\CodeReviewer`. Edit the path in the file if yours differs.

**Start reviewing** opens the live overview. It shows:

- each active review with its steps, agents and times, or in one line when several are active
- the last three completed reviews, also from before a restart
- the latest events in a few words, together with warnings and errors
- the projects with their state while nothing is running

The bar counts reviewers that ended. A model gives no progress while it works, so everything else shows only the elapsed
time. The window title tells how many reviews are running. The colors are made for a dark background.

Press `L` for the full log and `S` to stop. In the full log, `W` shows only warnings and errors. To start without the
menu:

```powershell
CodeReviewer run
```

Press `S` or Ctrl+C to stop. Running reviews go back to the queue and continue after the next start with a new time limit
but the same number of attempts. `run` also starts ngrok and stops it again. If another ngrok process is already running, the reviewer reports it and does not start a second one.

| Command | Purpose |
|---|---|
| `menu` | Open the interactive menu. |
| `run [--plain\|--verbose]` | Start the reviewer with the live overview, or print log lines instead. |
| `doctor [--offline]` | Check settings, secrets, database, stored checkout problems, tools, agents, builds, port, tunnel and projects. |
| `projects [list]` and `projects add\|configure\|enable\|disable\|remove <alias>` | Manage projects and their tokens. |
| `tunnel [status]` and `tunnel configure` | Show or set the public address. |
| `sessions <alias> <mr-iid>` | List agent sessions with the commands that resume them. |
| `service instructions` | Print the commands for the optional Windows service. |
| `help` | List all commands. |

Exit codes: 0 for success, 1 for a problem, 2 for wrong arguments.

### Optional Windows service

`CodeReviewer service instructions` prints the exact commands for your account. Nothing is installed for you. The
service must run under your own account with its user profile loaded, which is the Windows default for such a service,
because DPAPI and the CLI sign-ins belong to that profile. Start and stop it with:

```powershell
Start-Service CodeReviewer
Stop-Service CodeReviewer
```

The service writes to `logs` in the data directory. The Windows event log receives only warnings and errors.

## Bot commands

Start a new merge request comment with the bot's mention. `@bot` stands for the real bot username.

| Comment | Result |
|---|---|
| `@bot` or `@bot review` | General review of the full merge request |
| `@bot in-depth` | In-depth review of the full merge request |
| `@bot focus <area>` | Review of the named paths, component or behavior |
| `@bot incremental` | Review of the changes since the last complete review |
| `@bot recheck` | Checks all earlier findings, including open, fixed and dismissed ones, against the current commit |
| `@bot fresh` | New agent sessions, then a general review |
| `@bot fresh in-depth` | New agent sessions, then an in-depth review |
| `@bot fresh focus <area>` | New agent sessions, then a focused review |
| `@bot <question>` | Answers in the same discussion |
| `@bot status`, `@bot help` | Shows the progress or the commands |
| `@bot cancel` | Stops the active review, or the automatic merge after it |

Only the configured users with the minimum role are accepted. Edited comments, quotes and code blocks are ignored. Each
merge request has one active review. A pending question does not hold up a later `@bot cancel` or `@bot status`.
The reviewer reuses saved sessions until `fresh` directly follows the mention. A reset preserves findings, history
and references to the old sessions.

When a new commit arrives during a review, the review starts again for the latest commit. After a finished review, an
ordinary request on a new commit only lists the bot's open discussions, if there are any. Use `recheck` to check them,
or `fresh` to review again.

## Earlier findings and automatic approval

Every accepted review rechecks resolved findings against the pinned source and human replies. This includes focused
and incremental reviews, even when an earlier finding is outside the current file list. Resolving a discussion alone
does not prove a fix. A documented dismissal stands unless the code supplies material new evidence. Closing a blocking
finding requires two verifiers to agree.

The bot leaves resolved discussions closed. It replies when an issue returns or becomes uncertain, without repeating
the same verdict on every revision. Use `@bot recheck` to include open discussions without running a new file review.

Automatic approval requires a complete published full review of the current diff, zero open findings at any priority,
no unsettled verification, and passing required checks. Drafts, conflicts, required unresolved discussions and missing
GitLab data prevent approval. A missing approval alone does not prevent the bot from voting, and the bot can approve
even when GitLab requires no votes. A limited review cannot supply the required full review.

If CI is pending, the next refresh after it passes can approve the same revision without rerunning the models.
The reviewer sends the reviewed commit SHA to GitLab and withdraws its own recorded approval if the diff changes or
a later review invalidates it. Other users' approvals are left alone. A failed approval does not discard the review.
After correcting a permissions problem, use `@bot fresh` to request another full review.

On upgrade, the reviewer adds local SQLite tables for recheck batches and bot approvals. Old advisory results never
trigger approval. Use `@bot fresh` to review an unchanged revision under the new rules.

## Automatic merge

With `autoMerge`, the bot merges after its own approval, without another comment. **If the project requires no approvals in
GitLab, nobody else has to look at the change.** Require at least one approval there when a person should decide.

1. **Fixed checks.** The bot's approval belongs to the current commit and no review is running. The merge request is open,
   not a draft and has no conflicts. All threads are resolved, also when the project does not require it. The pipeline
   passed, or there is none and `ci` is `NotRequired`. Required approvals exist, and GitLab reports `mergeable`.
2. **Final check.** An agent from `models.finalCheckers` reads the title, description, labels and comments in a new session.
   It sees no code. It looks for something that speaks against merging now, such as "not before Friday", another merge
   request that must come first, or an unanswered question. It can only stop the merge.
3. **Fixed checks again.** When a commit, comment, label or anything else changed in the meantime, step 2 starts over.
   Otherwise GitLab merges exactly the approved commit. It is always squashed.

The summary shows why a merge waits, for example "merge on hold: 2 threads are open". The bot looks again with every
refresh, and repeats a final check only after a change, after 6 hours for an objection, or after 30 minutes for a failure.

`@bot cancel` stops the merge of the reviewed commit and leaves the approval in place. A new review can lead to a merge
again. Reviews from before `autoMerge` was turned on never lead to a merge. Use `@bot fresh` to review them again.

The bot does not merge in projects that forbid squashing or use merge trains. `doctor` reports both.

## What the summary means

While a review runs, the comment is one status line that updates about every 30 seconds, with any earlier result folded.
With zero open findings, the final note shows just the verdict, reviewed commit, finding count and approval status
or a short reason for waiting. The reviewer keeps evidence and review history locally.

> **Mergeable** · `6b1d3b2a` · 0 open findings · ✅ Approved

When findings remain, the note includes the file count, reasons against a merge and a table of findings.
**Details** includes earlier findings, open questions, rechecks, reviewers, verification and build results.

A finding comment at the affected line shows only the title, the problem, the fix and the models that listed the finding
with their reasoning level. For the full evidence, ask the bot in that discussion.

| Verdict | Meaning |
|---|---|
| Not confirmed as mergeable | The merge request changed after the review, or part of the review, the verification or the GitLab data is missing. |
| Not mergeable | There is a confirmed blocker, a conflict or a failed required check. |
| Not mergeable yet | CI, approvals, discussions or the draft state are still open. |
| Mergeable | A complete full review of this commit exists and all checks pass. |

A second verifier judges the critical cases again without knowing the first verdict, for example everything that was
proposed as P0 or P1. When both confirm a problem, the higher priority counts. When they disagree on whether it is real,
it stays an open question and prevents an approval.

The merge verdict and the bot's approval have different thresholds. P0 and P1 findings block. P2 blocks only for a category in
`blockingP2Categories`, and P3 is advisory. A review is **Partial** when a reviewer, a file, a verification or a
required build is missing. Focused reviews and rechecks count only for their own scope. A project without a pipeline is
never **Mergeable** unless its `ci` setting is `NotRequired`. A failed pipeline that is not required does not count.

## Limits worth knowing

- One of the four model processes is reserved for reading requests, so a clear answer never waits behind long reviews.
- A reviewer returns at most ten findings per answer and continues only while more qualify. Problems that it marks as
  pre-existing are discarded without verification. The local log shows the turns, time and discarded findings.
- The verifier rechecks up to 15 earlier findings per batch and saves completed batches for retries.
- When a CI job of the reviewed commit failed, the verifier also gets a short, redacted part of its log.
- A comment that was edited after posting is ignored. If GitLab cannot confirm that the text is unchanged, the comment is
  ignored as well, and the local log says so. Post a new comment instead.
- When no model can interpret a request, the bot says so and does not try again on its own.

## Agent sessions

Sessions stay in the normal CLI profiles. Claude Code deletes transcripts after 30 days of inactivity by default.
In `%USERPROFILE%\.claude-personal\settings.json`, set `"cleanupPeriodDays": 365` or another whole number of days
longer than your merge requests usually stay open. The minimum is 1. This affects all conversations in that profile.
If a transcript expires, use `@bot fresh`.

To continue a session yourself, look it up and run the printed commands:

```powershell
CodeReviewer sessions web-app 42
CodeReviewer sessions main 101 42     # instance, project ID, merge request
```

The output shows each agent, role, state and directory with commands such as:

```powershell
Set-Location -LiteralPath 'C:\...\CodeReviewer\workspaces\main\101\mr-42'
claude-personal --resume <id>
agy --resume <id>
codex resume <id>
```

Run them from the merge request directory, because the CLIs group sessions by directory. `claude-personal` is the
PowerShell function from your own profile. The list of `codex resume` hides automated sessions. To browse them, run this
in the same directory:

```powershell
codex resume --include-non-interactive
```

The reviewed source is in the `source` folder of that directory. Do not edit it. If it contains changes or new files, the
reviewer keeps them, stops refreshing the checkout and reports the conflict. Do not write to a session while a review
uses it.

## Docker setup for build checks

.NET builds run only in a throwaway container without a network, credentials or write access to the source. Nothing is
built on the host, no image is pulled automatically and no tests run. If Docker, the image or a package is missing, the
build is skipped and the summary says so.

1. Start Docker Desktop with Linux containers.
2. Pull the SDK image: `docker pull mcr.microsoft.com/dotnet/sdk:10.0`. For another SDK, set `build.dotNetImage`.
3. Fill the NuGet cache by restoring the solution on the host yourself, in your own clone and on a branch you trust,
   because a restore can run code from the repository: `dotnet restore <solution>`. Repeat it when package versions
   change. The Windows SDK bundles `Microsoft.WindowsDesktop.App.Ref`, so a host restore usually leaves it out of
   the cache. Without the matching pack, the container skips .NET 10 WPF and Windows Forms builds.

The reviewer checks the active Docker context and pins the local SDK image ID for both commits. The SDK image needs
`tar` to unpack the source in memory. The reviewer checks the archive against the pinned tree and falls back to a
plain file export for links or mismatched entries. Each target runs one MSBuild process for restore and compilation.
The log shows queue time, Docker checks, source preparation and transfer, SDK setup, restore and compilation, and shutdown.

The head always gets a fresh build. Reviews can reuse a complete, successful base build for the same project, commit,
targets, SDK image, reviewer build, settings and NuGet package inventory. SQLite stores counts of diagnostic fingerprints.
Entries expire after `retention.evidenceDays` (14 days by default). Install or remove whole NuGet package versions
when refreshing the cache. The inventory checks version directories and their timestamps and assumes installed files
are immutable.

The source and build outputs share a temporary filesystem capped at half the memory limit. If a large solution runs
out of memory or temporary space, set `build.memoryMegabytes` to `6144` and restart the reviewer.

## Move from an older reviewer

Two reviewers must never listen at the same time, because they share the port, the ngrok domain and the bots.

1. Stop requesting reviews and let the running ones finish. Then stop the old reviewer and its ngrok process.
2. Set up this application as described above, with the same domain, port, path and bots. It uses its own database.
   - **Signing token not saved:** GitLab cannot show it again. Generate a new signing token in the existing webhook and
     store it with `projects configure <alias>`.
   - **Access token lost:** rotate the existing project access token in GitLab and store the new value. Do not create
     another token, because that creates a new bot user with another name.
3. Run `CodeReviewer doctor` and fix what fails.
4. Run `CodeReviewer run`. The first start records the cutover time. Comments from before it are ignored, so repeat any
   request that is still needed. A project added later ignores comments made before its own first start.
   Comments of the old reviewer are left alone.

## Data and retention

| Location in the data directory | Content |
|---|---|
| `settings.json` | Settings with the names of secrets, never their values |
| `secrets\` | DPAPI-encrypted tokens. They cannot be read by another account or on another computer. |
| `reviewer.db` | Requests, jobs, findings, results and session references |
| `workspaces\<instance>\<project-id>\mr-<iid>\` | Agent launch directory with the Git clone in `source` and review files in `evidence`. Set `workspaceRoot` to move the workspace tree. |
| `git\`, `temp\`, `tools\`, `logs\` | Isolated Git configuration, temporary files, `ngrok.exe`, and logs of the service and the live overview |

Received events are kept for 30 days, finished jobs for 180 days and evidence files for 14 days. Change this in
`retention`. The checkout of an open merge request stays. After the merge request is merged or closed, its `source`
folder is removed as soon as no work uses it, unless it holds your own changes. The reviewer never deletes the launch
directory or native CLI conversations. Reopening reuses the directory and saved session IDs, subject to the
[CLI's retention settings](#agent-sessions).

## Risks of full access

Agents run unattended with full tool, file and network access under your Windows account. They read titles, comments and
code that other people wrote. A successful prompt injection could read or change your files, use your signed-in tools and
network, or send data elsewhere. It could also decrypt the stored tokens, because DPAPI protects them only against other
accounts.

The application keeps its tokens out of prompts, arguments and the environment of agents. Agents inherit the account's
other environment variables and can read credentials stored there. The application starts agents outside the
checkout so that hooks, plugins and settings from the repository are not loaded, checks that the source was not changed,
and publishes only through its own code. These measures reduce the risk. They do not isolate your computer. Allow only
people you trust to request reviews, and do not request one for a merge request whose content you would not open on this
computer. A separate Windows account or computer gives real isolation.

With `autoMerge`, text in a merge request that misleads the reviewers could also get a bad change merged. The fixed checks
do not judge code. Require an approval by a person in GitLab for projects where that matters.

## Troubleshooting

Start with `CodeReviewer doctor`. It names the setting to fix and never shows a secret.

| Problem | What to do |
|---|---|
| The port is in use | Stop the program that `doctor` names. Usually it is the old reviewer. |
| Another reviewer already runs | Stop the other console or the service. One data directory has one host. |
| The tunnel reports another ngrok process | Stop that process. The reviewer checks again every minute. |
| GitLab shows 401 for a delivery | The signing token or project ID does not match. Run `projects configure <alias>`. |
| GitLab disabled the webhook | Start the reviewer, then send a test request from the webhook's page. Mentions are still found by polling. |
| No answer to a mention | Check that the comment is new, starts with the bot's username and comes from an allowed user. |
| An agent is signed out | Open that CLI with the listed profile and sign in. |
| A saved conversation could not be continued after a long pause | Use `@bot fresh` to start new sessions and review [session retention](#agent-sessions). |
| A secret cannot be decrypted | It was stored by another Windows account. Store it again with the command that `doctor` prints. |
| The build was skipped | See [Docker setup for build checks](#docker-setup-for-build-checks). |
| The service does not start | Read `logs` in the data directory and the Application event log, then try `run` in a console. |
