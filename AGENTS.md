# link-shortener — repository guidance

This .NET 10 application serves short redirects and one-time notes. Read the
[hosting and cutover guide](README.md), [SQL and proxy runbook](sql/README.md),
[route setup](src/Program.cs) and [data access](src/Data/LinkShortenerDb.cs).

## Preserve existing links and note privacy

- Exercise the bookmarklet, authenticated create and edit forms, confirmation
  and anonymous redirects through HTTP. Keep deployed identifiers working.
  Check HTTP and HTTPS normalization, invalid destinations and collisions.
  Enforce owner or Admin access on the server. Verify denied edits leave
  stored values unchanged. Check keyboard access and long URLs in narrow views.
- A preview, crawler or legacy display GET must never read or consume a note.
  Keep the confirmation step and antiforgery protection on consumption.
  Check no-store, no-referrer and indexing headers. Keep note bodies, share
  URLs, credentials, claims and cookies out of logs and test evidence.
- Race two valid consumption requests. Exactly one may return the content.
  Verify the delete and allowed audit rows commit together. Force an audit
  failure and check rollback using a fresh connection. Missing, used and
  expired notes must be indistinguishable. Preserve the 30-day SQL Server
  local-time cutoff even when the cleanup job has not run.
- Verify trusted proxy handling with direct and forwarded requests. Test
  client and application limits, including shared confirmation limits for
  legacy routes. A rejected request must not hit SQL. Ordinary redirects
  must remain usable when note limits are exhausted.

## Verification and operations

Use the .NET 10 SDK at the repository root.

    dotnet restore LinkShortener.sln
    dotnet build LinkShortener.sln --configuration Release --no-restore
    dotnet test LinkShortener.sln --configuration Release --no-build
    dotnet publish src/LinkShortener.csproj --configuration Release --no-build --output artifacts/publish

Follow [PR validation](.github/workflows/pr-validation.yml) for publish
exclusions. Keep only the example in published configuration. Never overwrite
real settings to simulate CI. Use isolated configuration, keys and synthetic
records. [SQL tests](tests/SqlIntegrationTests.cs) require `LINK_SHORTENER_TEST_SQL`
pointing to a disposable instance with database creation and deletion rights.
Report skips explicitly. SQL Agent job verification is separate.

During IIS adoption and upgrades, preserve bindings, pool identity and profile,
external settings and persistent user-scoped DPAPI keys. Verify sign-in and
form behavior across a recycle during authorized acceptance. Reverting
binaries cannot reverse visits or recover consumed notes.

## Design and proportionality

Choose the simplest complete solution. Distinguish required outcomes and
explicit constraints from examples and suggested approaches. Prefer existing
platform and library capabilities. Justify new abstractions, settings,
dependencies and restrictions with a concrete need or credible failure.
Check which supported uses a restriction would exclude.

Give each decision and its state one owner. If fixes keep creating exceptions,
revisit ownership and ordering. Simplify the affected path where useful.
Keep note authorization and consumption in the application. Reuse shared
configuration and deployment checks where they cover the same failure.

## Implementation and delivery

- Read the request, linked decisions, affected code, tests and CI. For substantial
  work, map each requirement to evidence and identify behavior to preserve.
  Resolve consequential conflicts first. Trace shared callers, fix the cause
  and keep unrelated changes intact. Use braces even for single statements.
- Fetch the latest remote `master` and start a short-lived branch at its tip.
  Never implement directly on the integration branch. Use
  `codex/i<issue-number>-<short-description>` for the primary issue or
  `codex/<short-description>` for unnumbered work. Continue follow-ups on
  the existing branch and PR without renaming them.
- Handle batches sequentially in one checkout and one PR in the requested
  or dependency order. Check interactions as you go. Use parallel agents or
  separate implementation worktrees only on explicit request.
- For defects, reproduce where feasible and test the fix, failure paths and
  a passing control. Review the full diff, verify the combined result, commit
  and push. Open or update the PR against `master`. Leave it open. Merge,
  tag, publish, deploy or change external systems only with explicit authorization.
- For documentation changes, check links, commands and claims against the
  current tree. Report what ran, passed, failed or was skipped and why.
  Keep required CI gates intact. Separate simulated evidence from live results.

## PR closure audits

For a closure audit, follow-up audit or merge-readiness review, the PR number
is enough. Stay read-only and keep feedback private unless directed otherwise.
Preserve the checkout and isolate temporary probes.

1. Fetch the published head and current target. Record both SHAs, the merge
   base and the tested revision. Read the PR, requirements, discussion and
   previous findings. Inspect every changed file against the agreed scope.
2. Trace affected callers, failures and side effects. Check fixture fidelity
   and weakened assertions. Repeat the full review on follow-ups, including
   prior findings, interactions and previously passing behavior. Reuse valid
   evidence and rerun missing or invalidated checks.
3. Give each material finding a severity, location, expected and observed
   behavior, baseline comparison, evidence, impact, cause and smallest fix.
   Tie it to a requirement, supported behavior or material risk. Check whether
   the change or proposed fix adds needless complexity or excludes valid uses.
   Separate baseline defects, optional hardening and design preferences.
4. Recheck both tips and reconcile changes. Report functional approval
   (GRANTED or WITHHELD), hosted CI and applicable checks (PASS, FAIL,
   NOT REQUIRED or UNVERIFIED),
   limitations and one READY or NOT READY verdict. Require the agreed behavior,
   no material regressions and all mandatory verification for READY. Separate
   post-deployment acceptance. Never count an unrun check as a pass.
   Stop when the agreed criteria are met and material issues are resolved.
5. For required corrections, supply one follow-up Codex task in a single
   fenced text block. Require verification, commit and push on the same PR
   branch and leave the PR open.
