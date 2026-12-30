-- Times are UTC milliseconds since the Unix epoch, durations are milliseconds, and enum values are stored by name.
-- Job IDs are 32 lowercase hexadecimal digits. JSON columns hold the shared compact contract.

-- Single values: the cutover time and the verifier rotation counter.
CREATE TABLE app_state (
    name  TEXT NOT NULL PRIMARY KEY,
    value INTEGER NOT NULL
) STRICT;

-- Every accepted delivery, including ones that needed no inbox entry of their own.
CREATE TABLE inbox_deliveries (
    instance_key TEXT NOT NULL,
    project_id   INTEGER NOT NULL,
    delivery_key TEXT NOT NULL,
    received_at  INTEGER NOT NULL,
    PRIMARY KEY (instance_key, project_id, delivery_key)
) STRICT;

-- Comments that were accepted once. Never pruned, so an old comment cannot be processed again.
CREATE TABLE command_keys (
    instance_key TEXT NOT NULL,
    project_id   INTEGER NOT NULL,
    note_id      INTEGER NOT NULL,
    accepted_at  INTEGER NOT NULL,
    PRIMARY KEY (instance_key, project_id, note_id)
) STRICT;

CREATE TABLE inbox_entries (
    id                INTEGER PRIMARY KEY AUTOINCREMENT,
    instance_key      TEXT NOT NULL,
    project_id        INTEGER NOT NULL,
    delivery_key      TEXT NOT NULL,
    kind              TEXT NOT NULL CHECK (kind IN ('Command', 'Refresh')),
    merge_request_iid INTEGER,
    note_id           INTEGER,
    author_id         INTEGER,
    pipeline_id       INTEGER,
    commit_sha        TEXT,
    occurred_at       INTEGER NOT NULL,
    received_at       INTEGER NOT NULL,
    state             TEXT NOT NULL CHECK (state IN ('Pending', 'Leased', 'Completed', 'Failed')),
    holds_order       INTEGER NOT NULL DEFAULT 1 CHECK (holds_order IN (0, 1)),
    attempts          INTEGER NOT NULL DEFAULT 0,
    not_before        INTEGER NOT NULL,
    lease_owner       TEXT,
    lease_expires_at  INTEGER,
    finished_at       INTEGER,
    detail            TEXT,
    CHECK (kind = 'Refresh' OR (merge_request_iid IS NOT NULL AND note_id IS NOT NULL AND author_id IS NOT NULL)),
    CHECK ((state = 'Leased') = (lease_owner IS NOT NULL)),
    CHECK ((state = 'Leased') = (lease_expires_at IS NOT NULL)),
    CHECK ((state IN ('Completed', 'Failed')) = (finished_at IS NOT NULL))
) STRICT;

CREATE INDEX inbox_entries_unfinished
    ON inbox_entries (instance_key, project_id, merge_request_iid, id)
    WHERE state IN ('Pending', 'Leased');

CREATE TABLE review_jobs (
    sequence             INTEGER PRIMARY KEY AUTOINCREMENT,
    id                   TEXT NOT NULL UNIQUE,
    instance_key         TEXT NOT NULL,
    project_id           INTEGER NOT NULL,
    merge_request_iid    INTEGER NOT NULL,
    note_id              INTEGER NOT NULL,
    discussion_id        TEXT NOT NULL,
    requester_id         INTEGER NOT NULL,
    requester_username   TEXT NOT NULL,
    request              TEXT NOT NULL,
    state                TEXT NOT NULL CHECK (state IN (
                             'Admitting', 'Queued', 'Running',
                             'Completed', 'Partial', 'Failed', 'Cancelled', 'Superseded', 'Declined')),
    stage                TEXT NOT NULL CHECK (stage IN (
                             'Pending', 'Preparing', 'Reviewing', 'Verifying', 'Publishing', 'Finished')),
    revision             TEXT,
    effective_scope      TEXT CHECK (effective_scope IN ('Full', 'Focused', 'Incremental', 'Recheck')),
    scope_note           TEXT,
    incremental_from_sha TEXT,
    prompt_version       TEXT,
    primary_verifier     TEXT,
    fresh_note_id        INTEGER,
    replaces_job_id      TEXT REFERENCES review_jobs (id) ON DELETE SET NULL,
    replacement_ordinal  INTEGER NOT NULL DEFAULT 0 CHECK (replacement_ordinal >= 0),
    attempt              INTEGER NOT NULL DEFAULT 0,
    cancel_requested     INTEGER NOT NULL DEFAULT 0 CHECK (cancel_requested IN (0, 1)),
    created_at           INTEGER NOT NULL,
    admission_started_at INTEGER NOT NULL,
    started_at           INTEGER,
    finished_at          INTEGER,
    deadline_at          INTEGER,
    lease_owner          TEXT,
    lease_expires_at     INTEGER,
    detail               TEXT,
    CHECK ((state = 'Running') = (lease_owner IS NOT NULL)),
    CHECK ((state = 'Running') = (lease_expires_at IS NOT NULL)),
    CHECK ((state IN ('Admitting', 'Queued', 'Running')) = (finished_at IS NULL))
) STRICT;

-- The review slot: one active job per merge request, whichever process creates it.
CREATE UNIQUE INDEX review_jobs_active_slot
    ON review_jobs (instance_key, project_id, merge_request_iid)
    WHERE state IN ('Admitting', 'Queued', 'Running');

CREATE UNIQUE INDEX review_jobs_command
    ON review_jobs (instance_key, project_id, note_id, replacement_ordinal);

CREATE INDEX review_jobs_merge_request
    ON review_jobs (instance_key, project_id, merge_request_iid, sequence);

CREATE INDEX review_jobs_replaces
    ON review_jobs (replaces_job_id)
    WHERE replaces_job_id IS NOT NULL;

CREATE TABLE review_reviewers (
    job_id    TEXT NOT NULL REFERENCES review_jobs (id) ON DELETE CASCADE,
    agent_key TEXT NOT NULL,
    record    TEXT NOT NULL,
    saved_at  INTEGER NOT NULL,
    PRIMARY KEY (job_id, agent_key)
) STRICT;

CREATE TABLE review_verifications (
    job_id       TEXT NOT NULL REFERENCES review_jobs (id) ON DELETE CASCADE,
    is_alternate INTEGER NOT NULL CHECK (is_alternate IN (0, 1)),
    agent_key    TEXT NOT NULL,
    record       TEXT NOT NULL,
    saved_at     INTEGER NOT NULL,
    PRIMARY KEY (job_id, is_alternate, agent_key)
) STRICT;

CREATE TABLE review_diagnostics (
    job_id   TEXT NOT NULL PRIMARY KEY REFERENCES review_jobs (id) ON DELETE CASCADE,
    report   TEXT NOT NULL,
    saved_at INTEGER NOT NULL
) STRICT;

CREATE TABLE review_outcomes (
    job_id            TEXT NOT NULL PRIMARY KEY REFERENCES review_jobs (id) ON DELETE CASCADE,
    instance_key      TEXT NOT NULL,
    project_id        INTEGER NOT NULL,
    merge_request_iid INTEGER NOT NULL,
    effective_scope   TEXT NOT NULL CHECK (effective_scope IN ('Full', 'Focused', 'Incremental', 'Recheck')),
    state             TEXT NOT NULL CHECK (state IN ('Completed', 'Partial')),
    outcome           TEXT NOT NULL,
    saved_at          INTEGER NOT NULL
) STRICT;

CREATE INDEX review_outcomes_merge_request
    ON review_outcomes (instance_key, project_id, merge_request_iid);

-- The newest eligible review for each depth. A referenced job cannot be deleted.
CREATE TABLE review_baselines (
    instance_key      TEXT NOT NULL,
    project_id        INTEGER NOT NULL,
    merge_request_iid INTEGER NOT NULL,
    depth             TEXT NOT NULL CHECK (depth IN ('General', 'InDepth')),
    job_id            TEXT NOT NULL REFERENCES review_jobs (id),
    revision          TEXT NOT NULL,
    completed_at      INTEGER NOT NULL,
    PRIMARY KEY (instance_key, project_id, merge_request_iid, depth)
) STRICT;

CREATE INDEX review_baselines_job ON review_baselines (job_id);

-- Findings outlive their jobs, so the job IDs are plain values without a foreign key.
CREATE TABLE findings (
    instance_key      TEXT NOT NULL,
    project_id        INTEGER NOT NULL,
    merge_request_iid INTEGER NOT NULL,
    issue_id          TEXT NOT NULL,
    status            TEXT NOT NULL CHECK (status IN ('Open', 'Fixed', 'Dismissed', 'Uncertain')),
    first_job_id      TEXT NOT NULL,
    last_job_id       TEXT NOT NULL,
    finding           TEXT NOT NULL,
    created_at        INTEGER NOT NULL,
    updated_at        INTEGER NOT NULL,
    PRIMARY KEY (instance_key, project_id, merge_request_iid, issue_id)
) STRICT;

CREATE TABLE publication_intents (
    instance_key      TEXT NOT NULL,
    project_id        INTEGER NOT NULL,
    merge_request_iid INTEGER NOT NULL,
    intent_key        TEXT NOT NULL,
    kind              TEXT NOT NULL CHECK (kind IN ('Summary', 'Finding', 'FindingReply', 'CommandReply')),
    marker            TEXT NOT NULL,
    body_hash         TEXT,
    attempts          INTEGER NOT NULL DEFAULT 0,
    delivered         INTEGER NOT NULL DEFAULT 0 CHECK (delivered IN (0, 1)),
    discussion_id     TEXT,
    note_id           INTEGER,
    created_at        INTEGER NOT NULL,
    updated_at        INTEGER NOT NULL,
    PRIMARY KEY (instance_key, project_id, merge_request_iid, intent_key),
    CHECK (delivered = 0 OR note_id IS NOT NULL)
) STRICT;

-- Windows paths ignore case, so two spellings of one profile are the same session key.
CREATE TABLE agent_sessions (
    id                 INTEGER PRIMARY KEY AUTOINCREMENT,
    instance_key       TEXT NOT NULL,
    project_id         INTEGER NOT NULL,
    merge_request_iid  INTEGER NOT NULL,
    agent_key          TEXT NOT NULL,
    profile_directory  TEXT NOT NULL COLLATE NOCASE,
    role               TEXT NOT NULL CHECK (role IN ('Dispatcher', 'Reviewer', 'Verifier')),
    cli                TEXT NOT NULL CHECK (cli IN ('Agy', 'Claude', 'Codex')),
    native_session_id  TEXT NOT NULL,
    working_directory  TEXT NOT NULL,
    created_at         INTEGER NOT NULL,
    retired_at         INTEGER,
    retired_by_note_id INTEGER,
    CHECK (retired_at IS NOT NULL OR retired_by_note_id IS NULL)
) STRICT;

CREATE UNIQUE INDEX agent_sessions_active
    ON agent_sessions (instance_key, project_id, merge_request_iid, agent_key, profile_directory, role)
    WHERE retired_at IS NULL;

CREATE INDEX agent_sessions_merge_request
    ON agent_sessions (instance_key, project_id, merge_request_iid);

-- Usage of single model turns. Turns outside a job, such as dispatching, have no job ID.
CREATE TABLE agent_turns (
    id                  INTEGER PRIMARY KEY AUTOINCREMENT,
    job_id              TEXT REFERENCES review_jobs (id) ON DELETE CASCADE,
    instance_key        TEXT NOT NULL,
    project_id          INTEGER NOT NULL,
    merge_request_iid   INTEGER NOT NULL,
    agent_key           TEXT NOT NULL,
    role                TEXT NOT NULL,
    status              TEXT NOT NULL,
    requested           TEXT NOT NULL,
    effective           TEXT,
    input_tokens        INTEGER,
    cached_input_tokens INTEGER,
    output_tokens       INTEGER,
    started_at          INTEGER NOT NULL,
    duration            INTEGER NOT NULL,
    problem             TEXT
) STRICT;

CREATE INDEX agent_turns_job ON agent_turns (job_id);

CREATE TABLE tracked_merge_requests (
    instance_key      TEXT NOT NULL,
    project_id        INTEGER NOT NULL,
    merge_request_iid INTEGER NOT NULL,
    closed            INTEGER NOT NULL DEFAULT 0 CHECK (closed IN (0, 1)),
    checkout_present  INTEGER NOT NULL DEFAULT 0 CHECK (checkout_present IN (0, 1)),
    checkout_problem  TEXT,
    snapshot          TEXT,
    gitlab_updated_at INTEGER,
    created_at        INTEGER NOT NULL,
    PRIMARY KEY (instance_key, project_id, merge_request_iid)
) STRICT;

CREATE TABLE sync_cursors (
    instance_key TEXT NOT NULL,
    project_id   INTEGER NOT NULL,
    cutover_at   INTEGER NOT NULL,
    position     INTEGER NOT NULL,
    PRIMARY KEY (instance_key, project_id)
) STRICT;
