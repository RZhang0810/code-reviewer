-- Cache successful base builds without retaining source paths or raw compiler messages.
CREATE TABLE build_baselines (
    cache_key   TEXT NOT NULL PRIMARY KEY,
    counts      TEXT NOT NULL,
    built_at    INTEGER NOT NULL
) STRICT;

CREATE INDEX build_baselines_by_age ON build_baselines (built_at);
