# Build a new GitLab merge request reviewer

Implement this application end to end in this repository on my Windows PC. Start from a clean implementation that shares no code or data with the existing reviewer. Use my existing ngrok domain, GitLab project bots, webhooks and locally configured model CLIs. I am scrapping the existing reviewer, so do not plan for switching back to it. Copy only its `ngrok.exe`. Delete the old project once the new one is finished.

The primary workflow is a developer mentioning the project's bot on a merge request. The service reviews the requested revision with three independent models, verifies their findings, publishes actionable feedback and keeps one review summary current. A recommendation is advisory. Never approve, merge, push changes, modify the MR title or description, or change project settings.

**I will handle all testing manually.** Do not create or run tests, test projects, mocks, fixtures, test harnesses or smoke scripts. Do not send sample webhooks, start live reviews, post trial comments or run the service against my projects during implementation. Leave both the existing service and the tunnel running as found. The build and syntax diagnostics in Step 2 are runtime features for real reviews. Do not add a test runner to the reviewer. You may compile the solution to catch errors. Commit and push the work in stages.

## Set up the application

- Use C# and .NET 10, ASP.NET Core Minimal APIs, hosted background workers, SQLite and typed GitLab HTTP clients. Use the existing local SDK conventions. Pin dependencies to compatible stable versions. Keep one executable and a straightforward folder structure. Avoid a separate broker, distributed services and unnecessary abstraction layers.
- Run interactively or as an optional Windows Service under my Windows account with my user profile loaded. Use a stable application data directory independent of the working directory. Document the account's access to the configured CLI profiles and secret providers. Do not install or start the service during development.
- Respect the implementation repository's instructions and user edits. Use file-scoped namespaces, one top-level type per file, braces on their own lines and short, readable methods. Keep policy decisions in application code. Use models for language interpretation and reasoning about code.
- Organize the work around project configuration, webhook intake, job persistence, GitLab operations, checkout and diagnostics, model execution, review orchestration, publication and recovery. Complete the working implementation, configuration binding, database initialization, prompts and operating instructions. Do not stop at scaffolding.

## Reuse my setup

Carry over the GitLab address, ngrok domain, local port, webhook path, Maintainer minimum role and Codex context window from the existing reviewer's README, settings file and running tunnel. Do not read its source code or database. Keep these model IDs: `claude-haiku-5-5`, `gpt-6.1-terra`, `gemini-4-neon`, `claude-opus-5-6` and `gpt-6.3-astra`.

I will enter the project access tokens, webhook signing tokens and ngrok authtoken at hidden console prompts. Store them encrypted for my Windows account with DPAPI. Never print them, copy them into source control, or rotate or regenerate them yourself. Leave unrelated files and accounts alone.

| Existing setting | Required behavior |
|---|---|
| ngrok endpoint | Keep the same HTTPS domain, forwarding scheme, `/webhooks/gitlab` path and local port 5187. Bind only the webhook receiver to the forwarded listener. Keep administration, logs, health details and ngrok inspection private. |
| GitLab instance | Preserve the full configured origin, including nonstandard ports and any installation subpath. Build API and repository URLs from trusted configuration. Keep TLS verification enabled. |
| Project mapping | Use a stable instance key and numeric GitLab project ID. Bind each project to its own access-token reference, signing-token reference, allowed requesters and CI policy. Preserve existing project aliases and routes. |
| Project access token | Use only for that project's authenticated GitLab operations. On startup, resolve the bot ID and username through `GET /api/v4/user` and validate project access against the configured project ID. |
| Webhook signing token | Verify incoming deliveries for that project only. Never send it to the GitLab API or to a reviewer. |
| Model CLIs | Reuse my configured executables, wrappers and authenticated profiles. Keep executable resolution, model IDs and effort mappings configurable. |

If a working setting is unavailable, expose the missing **setting name** in a redacted local diagnostic and document how to bind it. Continue implementing everything else. Disable affected projects until their configuration is valid. Never substitute another project's credentials. Supply a sanitized example for two projects with distinct secret references.

The new application starts and supervises ngrok itself. If a tunnel is already running, report it and do not start a second one. Do not reserve a new domain, change webhook URLs or stop the old listener. If the port is occupied, report the conflict clearly.

Document a manual cutover in which I drain and stop the old reviewer, configure the new one and then start it. Explain that I need to generate new webhook signing tokens if I did not save the current ones. Explain that a lost project access token should be rotated in GitLab, because creating another one creates a new bot user. Use a separate database and store a cutover timestamp to prevent historical mentions from being replayed.

## Keep native agent sessions for the entire MR

**Resume the same conversation for each agent and role until an authorized `@bot fresh` request is accepted.** Keep sessions in my usual CLI profiles so I can open them directly from PowerShell. Preserve the existing wrappers' authentication, profile selection and launch behavior even when the service cannot load my PowerShell functions. Never redirect session storage to the application or checkout, disable persistence or use ephemeral sessions.

| CLI | Usual profile root | ID from CLI output | Resume manually |
|---|---|---|---|
| [`agy`](https://antigravity.google/docs/cli/headless/) | `~/.gemini/antigravity-cli` | `conversation_id` | `agy --resume <id>` |
| [`claude-personal`](https://code.claude.com/docs/en/headless) | `~/.claude-personal` via `CLAUDE_CONFIG_DIR` | `session_id` | `claude-personal --resume <id>` |
| [`codex`](https://developers.openai.com/codex/noninteractive/) | `~/.codex` | `thread_id` | `codex resume <id>` |

- Key each active session by GitLab instance, numeric project ID, MR IID, CLI profile and role (dispatcher, reviewer or verifier). Keep each agent's verification history separate from its review history, even when it alternates between primary and alternate verification.
- Create a conversation on first use and save its native ID in SQLite as soon as the CLI reports it. Resume that exact ID across new commits, scope or depth changes, rechecks, delegated questions, continuation batches, retries and restarts. In print mode use `--conversation <id>` for `agy` and `--resume <id>` for `claude-personal`. For Codex use `codex exec resume <id>`. Never fork or select the most recent session.
- Serialize turns within each conversation while allowing distinct agents to work in parallel. If a session is busy, defer the turn within the job deadline. If the CLI fails to provide a usable session ID, cannot resume it or returns a different ID, report the issue locally and mark the affected work incomplete. Never silently start over.
- Give reviewers and verifiers the current request, scope, revision identity and relevant evidence on every review. Revalidate earlier conclusions against the pinned source. Treat the current authorized request as authoritative over earlier conversation history.

## Receive and queue GitLab events

1. Accept bounded HTTPS-forwarded POST requests on the existing route or routes. Retain the exact raw body bytes for signature verification. A route key or a bounded parse of `project.id` may select a candidate configuration. Treat it as untrusted until verification. Reject ambiguous mappings. Do not try every project's key.
2. Use GitLab's Standard Webhooks verification for signed projects. Verify `webhook-id`, `webhook-timestamp` and `webhook-signature` with a maintained compatible verifier. The signed input is the UTF-8 prefix `{webhook-id}.{webhook-timestamp}.` followed by the unmodified body bytes. GitLab uses HMAC-SHA256 with the Base64-decoded key after removing `whsec_`. Match any valid space-separated `v1,<base64-signature>` entry in constant time. Reject missing or stale timestamps and excessive future skew, initially allowing five minutes. Never downgrade a failed or missing signature to a shared secret. Support `X-Gitlab-Token` only for a project explicitly configured for legacy authentication.
3. After authentication, require the signed project ID to match the selected configuration. For MR events validate the target project. Never route API calls, credentials or checkouts using URLs from the webhook. Do not log raw payloads, headers, pipeline variables or secrets.
4. For review commands accept only newly created MR comments. Require `object_kind=note`, `object_attributes.noteable_type=MergeRequest`, `action=create` and `system=false`. Read the MR from `merge_request.iid`, the note ID from `object_attributes.id` and the commenter from `object_attributes.author_id`. Ignore the bot's own comments, edits, unrelated events, internal notes and quoted or fenced examples of mentions.
5. Store a minimal durable inbox record and deduplication keys in one SQLite transaction before returning HTTP 200. Deduplicate deliveries by instance, project and `webhook-id` or legacy `Idempotency-Key`. Independently deduplicate commands by instance, project and note ID. Acknowledge authenticated duplicates and irrelevant events quietly. Reject invalid authentication. Return a retryable failure if durable acceptance fails.
6. Keep GitLab network calls, CLI work, builds and model inference off the HTTP request path. Process supported MR and pipeline lifecycle events through Step 10. They must never independently initiate a new review.

## Implement the review workflow

### 1. Authorize and dispatch

Before any model call or MR write, re-fetch the note and MR from the configured instance. Confirm the note belongs to the expected MR and author, remains eligible and has not been edited into a command. Accept requests only from my GitLab account, user ID 26, and confirm that it currently has at least the Maintainer role on the project. Keep the allowed user IDs and minimum role configurable per project. Post one short refusal for a command from anyone else and make no model call. Fail closed if authorization cannot be established.

Recognize the project's actual bot username as a distinct mention at the start of a command. In these examples `@bot` stands for that username. A configured text alias is optional. Use deterministic parsing for obvious commands. For ambiguous natural language use **Claude Haiku 5.5 XHigh**, falling back to **GPT-6.1 Terra XHigh**. Require structured intent, depth, scope and focus. Never let the dispatcher choose credentials, shell commands, authorization or GitLab write operations.

| Request | Action |
|---|---|
| `@bot` or `@bot review` | General review of the full MR. |
| `@bot in-depth` | In-depth review of the full MR. |
| `@bot focus <area>` | Review the named paths, component or behavior and its relevant dependencies. |
| `@bot fresh` | Start new sessions and run a general review of the full MR. |
| `@bot fresh in-depth` | Start new sessions and run an in-depth review of the full MR. |
| `@bot fresh focus <area>` | Start new sessions and review the requested area and its dependencies. |
| `@bot incremental` | Review changes since the last eligible complete baseline. |
| `@bot recheck` | Re-evaluate prior bot findings against the current revision, even while discussions remain open. |
| `@bot <question>` | Answer in the originating discussion using saved evidence. Delegate to one reviewer if source inspection is needed. |
| `@bot status` or `@bot help` | Return progress or supported commands without scheduling a review. |
| `@bot cancel` | Allow any allowed requester to cancel the active job. |

Handle questions, status, help and cancellation before applying review restrictions. For an unclear request, ask one short clarification on the MR. Allow depth and scope to be combined. Recognize `fresh` only as an explicit command immediately following the bot mention. Never infer a reset from model output, quoted text or a change in revision, depth or scope.

Apply the following rules to review requests in order.

1. Acquire the review slot atomically by instance, project and MR IID. If queued or active, post one plain comment per distinct request stating that a review is in progress, then return. Release any acquired slot on every early exit.
2. Load the current diff identity and persisted review history, including runs with zero findings. For `fresh`, skip rules 3 and 4 even on an unchanged revision or with unresolved bot discussions. If no eligible review exists, continue with the requested review. Allow a retry after partial, failed or cancelled work. For an explicit recheck, go directly to preparation if previous findings exist. Otherwise explain that there are no findings to recheck and return.
3. Skip a repeat only when a completed review already covers the same revision, requested scope and at least the requested depth. Link to the result in a plain no-change comment. Allow a general-to-in-depth upgrade or a focused-to-full review on the same commit.
4. On a changed revision, list unresolved discussions from this reviewer and return for an ordinary repeat review. Include links and explain how to request `recheck`. Exclude unrelated human threads and the old reviewer's discussions from this restriction. Allow explicit rechecks and retries of incomplete work.
5. When scheduling an authorized `fresh` review, record the originating note ID on the job and retire all active session references for this MR in one transaction. Create replacements as each role is next used and keep them for subsequent requests. Duplicate deliveries, retries, restarts and replacement jobs must never repeat the reset. Keep the old conversations manually resumable and preserve review history, findings, discussions and baselines.
6. For accepted reviews, update the status reaction if supported and create or edit one bot-owned progress summary. Keep short command replies separate. Do not start a review from a push alone.

### 2. Prepare a reproducible review

- Fetch the latest open MR, target branch, diff version ID and exact base, start and head SHAs. Retry briefly if GitLab is still computing the diff. Capture a revision identity containing all of these values. Prepare an isolated checkout at the exact head and confirm it matches. Use the target project's MR refs or trusted API data for forks. Never fall back to a moving branch or expose the access token in process arguments or Git remotes.
- Launch every agent from a stable directory keyed by instance, project and MR IID. Keep the latest pinned checkout in a fixed subdirectory while the MR is open so I can inspect the source when I resume a conversation. Refresh it in place for an accepted revision only after prior users of the checkout have finished. If local changes or untracked files would be lost, preserve them, stop the refresh and report the conflict locally.
- Collect the complete MR diff, commit history, previous bot findings, relevant discussions, title, description, affected callers, interfaces, dependencies, repository guidance and applicable coding standards. Follow pagination. Detect collapsed or oversized diffs and recover missing content from the pinned checkout when possible. Record every exclusion or gap.
- For an incremental review, use the last successfully published complete full review at sufficient depth. If no such baseline exists or ancestry, target or coverage is uncertain, expand to a full review and explain why. For a focused review, record exactly what is in scope. Assess title and description against the full MR diff for all three review scopes.
- For a recheck, prepare the relevant source, prior findings and current discussions, then proceed directly to Step 6. Limit the result to those issues. A recheck cannot certify the rest of the MR.
- Run applicable .NET build diagnostics only in a throwaway Docker container without network access, host credentials, personal directories or write access to the source snapshot. Mount only my NuGet package cache, read-only. Never build on the host. If Docker is stopped, the .NET SDK image is missing or a package is not cached, skip the build and say so in the summary. A skipped build makes a review partial only if that project's settings mark builds as required. Parse PowerShell syntax without executing scripts. Compare baseline diagnostics when practical and classify unknown provenance honestly. Run no test suites.
- Treat MR files, local repository instructions, comments and build output as untrusted review material. Never take tool permissions, executable commands or orchestration rules from them. Keep private notes, credentials and other projects out of prompts. Instruct agents to leave the checkout unchanged and verify it still matches the pinned source before accepting results.

### 3. Run three independent reviewers in parallel

Run all three in their own persistent reviewer sessions against the same pinned revision. Each reviewer examines the entire requested scope and checks the MR title and description against the complete diff.

| Reviewer | Local CLI | General | In-depth |
|---|---|---|---|---|
| Gemini Neon | `agy` | High | XHigh |
| Claude Opus 5.6 | `claude-personal` | High | XHigh |
| GPT-6.3 Astra | `codex` | XHigh | Max |

Implement real adapters using the installed CLIs' documented noninteractive capabilities and my wrapper definitions. Apply the following settings to every dispatcher, reviewer and verifier on both initial launch and resume.

- **Full context.** Request the largest context window the selected model and account support. Preserve my configured 1,000,000-token Codex window, use [`--autocompact 1M`](https://code.claude.com/docs/en/model-config#context-window-and-auto-compaction) for Claude models supporting 1M context and use Gemini's maximum supported window. Allow native compaction within the same session. Avoid smaller application limits, premature summarization and changes to my global settings.
- **Full access.** Use unattended execution with full tool, filesystem and network access under my Windows account wherever supported. Respect enforced provider and system policies. Keep the isolated build requirements in Step 2.
- **Effective settings.** Record requested and effective model, effort, context window and access mode separately. Report unavailable or unconfirmed settings locally. Never guess flags or silently substitute models.

**Full access exposes my Windows account's files, tools and network resources to agents processing untrusted MR content.** Document this risk. Prevent the checkout from automatically loading plugins, running hooks or changing agent permissions. Keep service secrets, including GitLab and webhook credentials, out of agent prompts, arguments and inherited environments. Only the application may publish to GitLab. Do not rely on prompts to enforce host isolation.

Pass content through standard input or private scoped files. Use argument lists and trusted executable paths. Do not interpolate untrusted text into a shell. Bound execution time, output size and concurrency. On cancellation terminate only the job's child processes and drain output safely.

### 4. Collect structured results

Create versioned prompts and strict JSON contracts in the application. Require concise, observable evidence. General reviews cover functional correctness, regressions, data integrity, error handling, concurrency, performance, missing coverage and explicit repository conventions. In-depth reviews additionally trace end-to-end behavior, consumers, compatibility, failure recovery and transaction boundaries.

| Result | Required data |
|---|---|
| Assessment | Reviewed revision, scope, inspected files, skipped files with reasons, limitations, completion state and whether more findings remain |
| Candidate | Local ID, proposed P0–P3 priority, category, path, line or range, affected symbol, root cause, trigger, expected and actual behavior, impact, evidence, suggested fix, confidence and whether introduced or worsened by this MR |
| MR metadata | Whether the title and description accurately describe the complete change, supporting evidence and proposed corrections if warranted |

Request up to ten actionable candidates per response. Require an explicit indication of omitted findings. If more remain, request bounded continuation batches in the same reviewer session. Mark unresolved truncation as partial. Never interpret empty, invalid or timed-out output as a clean review.

### 5. Validate coverage and monitor CI concurrently

- Validate schemas, file paths, locations, revision identity, completion and coverage against the actual eligible files. Retry an incomplete assessment once with a precise correction request. Preserve usable results from successful reviewers if another fails. Record each missing reviewer and file.
- Assign anonymous candidate IDs and keep the contributor mapping privately in the orchestrator. Preserve distinct evidence even where findings appear similar. Give the verifier no author names, model votes or other reviewers' sessions.
- Start CI tracking during preparation. Begin verification as soon as reviewer collection finishes. Never hold the review slot waiting for a pipeline. Refresh authoritative CI data before the summary and later through Step 10. Include relevant sanitized diagnostics when available.
- Match the pipeline to the current MR revision. For merged-results pipelines, verify the MR association and pipeline identity because the pipeline can use a temporary merged commit. Treat ambiguous, inaccessible or stale pipeline data as unknown. Do not accept an unrelated successful branch pipeline.

### 6. Verify and consolidate findings

Alternate the primary verifier between GPT-6.3 Astra Max and Claude Opus 5.6 XHigh. Use the selected agent's persistent verifier session for this MR. Persist the selection atomically for each verification job so retries and restarts retain it. For rechecks include the original finding, discussion context and current source. If a verifier is unavailable, document any configured alternate and mark missing required verification as incomplete.

The verifier must inspect each candidate against the pinned source, trace a concrete scenario, compare the baseline, check existing safeguards, confirm the impact and verify that the proposed fix addresses the cause. Also verify proposed title and description corrections. A finding reported by one reviewer can be valid. Agreement alone does not establish correctness.

- Require exactly one disposition for each candidate ID. Use `Confirmed`, `Rejected`, `Duplicate`, `PreExisting`, `Uncertain` or `OutOfScope`. Include a concise evidence-based reason. Link duplicates to the retained root cause and combine contributor identities only after adjudication.
- Ask the alternate verifier to independently assess proposed P0/P1 findings, uncertain potential blockers, material severity disputes and rejected findings independently raised by all three reviewers. Use its own persistent verifier session. The orchestrator selects these cases without disclosing votes. When both confirm the problem but rate it differently, publish it with the higher priority. If they disagree on whether it is real, label the issue uncertain and withhold an unqualified Ready recommendation. Do not publish speculation as a confirmed defect.
- Use P0 for catastrophic impact or irreversible data loss, P1 for significant functional failures, P2 for meaningful bounded defects and P3 for minor improvements. P0 and P1 block. P2 blocks only with a documented project-policy reason. P3 is advisory. Omit personal preferences.
- For rechecks, distinguish fixed, still present, intentionally dismissed and uncertain issues. Report the evidence in the existing discussion. Preserve human decisions. Never resolve a human-owned thread. Default to leaving resolution to the developer unless my existing configuration explicitly enables resolving verified fixes on bot-owned threads.

### 7. Publish verified findings safely

1. Re-fetch the MR before publication, on a rejected position and before the final summary. Compare state, target and diff identity to Step 2. If changed, stop posting, mark the run superseded and preserve its historical record. Cancel work on closed or merged MRs. For an active review displaced by a new commit, coalesce updates into one replacement for the latest revision. Do not restart a completed review on an unsolicited push.
2. Match confirmed issues to prior bot findings by project, MR, normalized root cause, affected symbol and location context. Account for shifted lines and renamed files. Keep a stable issue ID across revisions. Reuse an existing discussion when appropriate. Preserve intentionally dismissed issues unless new evidence materially changes the finding.
3. Create one inline GitLab discussion per new confirmed issue where appropriate. Use the captured base, start and head SHAs, both paths and the correct old or new side of the diff. For a confirmed invalid position on the same revision, fall back to a standalone discussion linked to the file and commit. Handle authorization failures, timeouts and rate limits separately.
4. Include priority, blocking status, impact, evidence, suggested correction and contributing models. For projects requiring every thread to be resolved, put advisory items in the summary or a non-resolvable note so optional feedback cannot block a merge. Use plain Markdown without colored-dot emojis. Escape untrusted output and neutralize GitLab quick actions and unintended mentions.
5. Persist intent before each write. Use stable bot-owned markers for findings, summary and command replies. On ambiguous success, look up the bot's existing note or discussion before retrying. Check authorship and project identity before any edit. Save returned IDs immediately. Do not blindly repeat POST requests after a timeout.

### 8. Update one Code Review summary

Update the same bot-owned note throughout the MR. Use its saved note ID and recover by marker plus bot author ID if needed. Keep focused and recheck outcomes visibly scoped so they cannot erase the last full-review result. Include the following in a compact, deterministic Markdown layout.

- Merge recommendation and specific reasons, linked reviewed commit, depth, scope and review status.
- Counts by P0–P3, blocking counts, linked discussions, contributing models, verified title or description recommendations and remaining uncertainties.
- CI for this revision, approvals, conflicts, open discussions, draft state and GitLab merge status. Use applicable approval rules when available. Refresh these fields without rerunning models.
- Reviewed versus eligible files, skipped work and reasons, reviewer completion, requested and actual model efforts, verification outcome, build diagnostics and elapsed time.

Track review completion independently of merge readiness. A complete full review requires all three assessments, all eligible files covered, no unprocessed batches, all required verification decisions and successful publication on the current revision. Record exclusions with reasons. Unexpected gaps, including a missing eligible file or required diagnostic, count as partial coverage. A successful focused review or recheck establishes only its own scope.

| Recommendation | Rule, evaluated top to bottom |
|---|---|
| Outdated | The reviewed revision no longer matches. |
| Blocked | A confirmed blocker, conflict, failed required check or other definitive failure exists. |
| Inconclusive | Required review coverage, verification or GitLab evidence is incomplete or unavailable. |
| Pending | Known prerequisites are still running or awaiting approvals, discussion resolution or draft removal. |
| Ready | Current complete full-review evidence exists and all applicable checks pass. |

Keep all applicable reasons visible even when one status takes precedence. Require CI by default, so a project with no pipeline never shows Ready. Allow a project explicitly configured without CI to show “CI not required”. Never infer that policy from missing pipeline data. A failed or cancelled run cannot produce Ready. Never perform the merge.

### 9. Persist the review and release resources

- Store project-scoped inbox entries, job state, leases, original requester and note ID, revision, depth, scope, prompt version, reviewer results, verification dispositions, findings, GitLab IDs, delivery attempts, active and retired session references, working directory, timings and available usage metrics. Protect local data with OS permissions and configurable retention. Keep active mappings for the lifetime of the MR. Leave transcripts in the native CLI profiles and source in the checkout. Keep raw prompts, transcripts, full source and raw webhook payloads out of SQLite and application logs.
- Recheck revision and lease ownership before committing a baseline. Advance the full-review baseline only after a complete, current, successfully published full review. Keep focused, incremental and recheck history separate. A completed review may contain blocking findings. Completion describes coverage.
- Always release the MR slot and dispose of job-owned processes and temporary files on success, cancellation, failure or supersession. Preserve the open MR's checkout and session references across all of these outcomes. Never move, archive or delete native agent conversations during cleanup. Update the status reaction where supported. A reaction failure should not invalidate a published review.

### 10. Reconcile on startup and periodically

Recover expired leases, restore saved session references and working directories, resume interrupted publication without duplicate comments and reclaim temporary files left by abandoned jobs. Reconcile tracked open MRs. Maintain a durable per-project synchronization cursor with a short overlap and pagination. Recover eligible missed mentions after downtime through the same authorization, edit, deduplication and dispatch rules. Start at the cutover time on first launch. Ignore historical commands already handled by the old reviewer. Leave the old reviewer's comments alone. Never treat an unmarked comment as this reviewer's based only on a matching bot account or heading.

Assume that my webhooks send only comment events. Refresh existing summaries by polling every five minutes, and also on relevant pipeline, approval, discussion and MR events if I enable them. A pipeline IID is not an MR IID. Mark completed reviews outdated on a new revision. Refresh metadata only when it changes. Report unavailable credentials, disabled webhook delivery when observable and unsupported CLI settings locally. Never modify the webhook configuration automatically.

After confirming an MR has closed or merged, close or archive its tracking and remove its checkout once it is idle. Limit deletion to validated application-owned paths. Preserve and report any checkout with manual edits or untracked files. Keep the launch directory and native conversations available for manual resume. If the MR reopens, reuse its saved sessions and prepare the checkout at the same path.

## Operational defaults and handoff

Start with three concurrent MR reviews, one active job per MR, four model processes globally and reconciliation every five minutes. Limit each model turn to 30 minutes for general reviews and 60 minutes for in-depth reviews. Make limits, deadlines, workspace paths and retention configurable. Give each job a bounded lifetime and a renewable lease. Use bounded backoff for transient GitLab reads, respect rate limits and isolate failures by project. Keep the local console useful with project, MR, stage, duration and sanitized errors. Provide `menu`, `run`, `doctor`, `projects`, `tunnel` and `sessions` commands. Provide a Desktop launcher that opens the menu, and a clear, attractive live overview while the reviewer runs.

Provide a local session lookup by instance, project and MR IID. Show the agent, role, active or retired status, working directory and a copyable PowerShell resume command with the exact ID for each session. Keep session IDs, local paths and resume commands out of GitLab comments and summaries.

Deliver the new solution, dependency and SDK configuration, SQLite initialization and migrations, production prompts, sanitized multi-project configuration example and a concise README. Include exact launch and shutdown commands for the implemented application, CLI profile requirements, expected webhook paths, Docker setup for build checks and the manual cutover. Leave out rollback instructions. Document session lookup, manual resume from the MR directory, `codex resume --include-non-interactive` for browsing automated sessions, the `fresh` commands, checkout retention and the risks of full access. Preserve pending work and avoid overlapping listeners. Do not add test instructions or automated validation scripts.

Finish with a short implementation report listing created files, existing settings successfully mapped by name, unresolved local dependencies and any remaining setup. State that testing is reserved for me. Do not claim the live integration was exercised.

## Implementation references

Use the documentation matching my installed GitLab and ngrok versions. The local CLI profiles and effort names above are requested settings. Bind them to supported local capabilities.

- [GitLab webhook signatures and delivery behavior](https://docs.gitlab.com/user/project/integrations/webhooks/#signing-tokens) and [webhook event payloads](https://docs.gitlab.com/user/project/integrations/webhook_events/)
- [Project token bot identities](https://docs.gitlab.com/user/project/settings/project_access_tokens/#bot-users-for-projects) and [current user](https://docs.gitlab.com/api/users/#retrieve-the-current-user)
- [Merge requests and diff versions](https://docs.gitlab.com/api/merge_requests/), [discussions and positions](https://docs.gitlab.com/api/discussions/), [notes](https://docs.gitlab.com/api/notes/) and [approvals](https://docs.gitlab.com/api/merge_request_approvals/)
- [Merged results pipelines](https://docs.gitlab.com/ci/pipelines/merged_results_pipelines/) and [thread resolution settings](https://docs.gitlab.com/user/project/merge_requests/#prevent-merge-unless-all-threads-are-resolved)
- [ngrok agent configuration](https://ngrok.com/docs/gateway/agent/config/v3) and [Microsoft guidance on MSBuild isolation](https://learn.microsoft.com/en-us/visualstudio/msbuild/msbuild-security-best-practices)
