-- The latest final check and merge attempt of a merge request. It is saved before GitLab is asked to merge.
CREATE TABLE reviewer_merges (
    instance_key      TEXT NOT NULL,
    project_id        INTEGER NOT NULL,
    merge_request_iid INTEGER NOT NULL,
    record            TEXT NOT NULL,
    PRIMARY KEY (instance_key, project_id, merge_request_iid)
) STRICT;
