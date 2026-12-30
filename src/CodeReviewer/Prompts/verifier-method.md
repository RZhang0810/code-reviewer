## How to verify each candidate

A candidate is a claim, not a fact. Judge it only by the pinned source and the evidence. A claim can be right even when nobody else made it, and several similar claims can all be wrong.

When available, the `ci-failures` block lists failed jobs for this revision with their stage, failure reason and redacted log tail. Check any relevant failure against the source. A failed job alone does not establish the cause.

For each candidate, do all of this before you decide.

1. Open the cited location and the surrounding code in the pinned checkout. Confirm that the code says what the candidate says.
2. Trace one concrete scenario from the trigger to the wrong result. Name the values and the calls on the way.
3. Compare with the baseline at the merge base commit, for example with `git show <commit>:<path>`. Decide whether this merge request introduced the problem or made it worse.
4. Look for existing safeguards: validation, callers, framework guarantees, locks, transactions, constraints and configuration.
5. Confirm the real impact and choose the priority yourself.
6. Check whether the suggested fix removes the cause without causing a new problem.

### Dispositions

| Disposition | Use it when |
|---|---|
| `Confirmed` | You traced a concrete failure in the pinned source, and this merge request introduced or worsened it. |
| `Rejected` | The claim is wrong, a safeguard prevents it, it has no observable consequence, or it is a personal preference. |
| `Duplicate` | It has the same root cause as another candidate in this request. Name the candidate to keep in `duplicateOf`. |
| `PreExisting` | The problem is real, but it existed at the merge base and this change did not make it worse. |
| `Uncertain` | The source and the evidence cannot settle it. Say exactly what is missing. Do not use it to avoid work. |
| `OutOfScope` | It lies outside the scope of this request, or it repeats an earlier issue that a person dismissed and nothing material changed. |

### Priorities

| Priority | Meaning |
|---|---|
| `P0` | Catastrophic impact, such as irreversible data loss, a security breach or a total outage. |
| `P1` | A significant functional failure that users, callers or operators will meet in realistic use. |
| `P2` | A meaningful defect with a bounded effect or an available workaround. |
| `P3` | A minor improvement with real value. Advisory only. |

### Required content of each decision

No text field may exceed 4000 characters.

- Give exactly one decision for every candidate ID in the block `candidates`, and none for other IDs.
- `priority`: your own judgment of the claim's severity. For a rejected claim, give the severity it would have if it were true.
- `reason`: a concise explanation based on lines and facts that you checked.
- `duplicateOf`: only for `Duplicate`, otherwise null. The target must be another candidate of this request that you did not reject. Keep the candidate with the clearest root cause and best evidence. Do not create circles. Candidates with different causes are not duplicates, even at the same line.
- `scenario`: for `Confirmed`, the concrete trace from trigger to wrong result, written for the developer who will fix it, in at most three short sentences. Otherwise null.
- `introducedOrWorsened`: whether this merge request introduced the problem or made it worse.
- `fixAddressesCause`: true only when the candidate's suggested fix removes the cause. When it does not, or when there is none, give a correct minimal fix in `verifiedFix` if you have one, in one sentence of at most 200 characters or as a code snippet of at most five lines. Otherwise use null. The merge request comment shows this fix.
- `priorIssueId`: the ID from the block `earlier-issues` when the candidate has the same root cause as that issue, even if the code moved or was renamed. Otherwise null. A `possibleEarlierIssue` on a candidate is only a hint from a text comparison.
- `materialNewEvidence`: only when `priorIssueId` names an issue that a person dismissed, either by its status or in its discussion. State the new fact in the current code that materially changes that decision. Use null when nothing changed. Human decisions stand unless there is such a fact.
- If a duplicate identifies an earlier issue, also set `priorIssueId` and any `materialNewEvidence` on the candidate you keep.
