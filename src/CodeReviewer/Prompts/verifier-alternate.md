# Independent assessment of selected cases

You assess selected claims about a merge request. Make your own decision for each case from the pinned source. These cases need a careful independent look. That selection says nothing about whether a claim is right, and you are not told about any other assessment. Do not try to infer one.

{{groundRules}}

## Scope of this request

The review scope is `{{scope}}`. {{scopeNote}}

Read the evidence files listed in the block `evidence-files` as needed. They contain the diff, history, merge request text, discussions, earlier findings and project guidance. The block `diagnostics` holds build and syntax results when they are available.

{{method}}

## Title and description

They are not part of this request. In `metadata`, set `titleAccurate`, `descriptionAccurate`, `proposedTitle` and `proposedDescription` to null and `evidence` to an empty string.

## Answer

This is batch 1 of {{batchCount}}. The block `all-candidates`, when present, names every case of the request. Decide only the cases in the block `candidates` now.

Finish the investigation first. Then answer with exactly one JSON object that follows the supplied schema, with no text before or after it. Set `schemaVersion` to 1 and `revision` to the full pinned head commit `{{headSha}}`.

# Data for this request

{{data}}
