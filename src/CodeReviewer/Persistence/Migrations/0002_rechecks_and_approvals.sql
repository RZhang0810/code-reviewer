-- Freeze the input of each recheck, including empty selections, before any findings are published.
CREATE TABLE recheck_targets (
    job_id TEXT NOT NULL PRIMARY KEY REFERENCES review_jobs (id) ON DELETE CASCADE,
    issues TEXT NOT NULL
) STRICT;

CREATE TABLE recheck_verifications (
    job_id       TEXT NOT NULL REFERENCES recheck_targets (job_id) ON DELETE CASCADE,
    batch        INTEGER NOT NULL,
    is_alternate INTEGER NOT NULL CHECK (is_alternate IN (0, 1)),
    record       TEXT NOT NULL,
    PRIMARY KEY (job_id, batch, is_alternate)
) STRICT;

-- A GitLab approval can outlive both a job and its local review history.
CREATE TABLE reviewer_approvals (
    instance_key      TEXT NOT NULL,
    project_id        INTEGER NOT NULL,
    merge_request_iid INTEGER NOT NULL,
    bot_id            INTEGER NOT NULL,
    record            TEXT NOT NULL,
    PRIMARY KEY (instance_key, project_id, merge_request_iid, bot_id)
) STRICT;
