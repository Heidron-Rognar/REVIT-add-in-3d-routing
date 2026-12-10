# Contributing

Thanks for looking at SmoothRoute. This repository is **owner-controlled**: `main` is the only
shipped branch and every change lands through a reviewed pull request. Outside contributors
regain everything they need without ever holding write access to this repository.

**License first:** SmoothRoute is source-available under the
[PolyForm Noncommercial License 1.0.0](LICENSE) — free to read, fork, modify and distribute for
noncommercial purposes, but commercial use (including resale) is reserved to the copyright
holder. See [LICENSE-COMMERCIAL.md](LICENSE-COMMERCIAL.md). By opening a pull request you agree
to the inbound terms in [Licensing and sign-off](#licensing-and-sign-off) below.

## The rules, in one line

You keep the source of truth; contributors work in their own fork and send pull requests that
you merge (or close) by hand.

| Who | Can do |
| --- | --- |
| You (owner) | push, merge, revert, force-repair `main` |
| A contributor with no access | fork → push to the fork → open a PR against `main` |
| A contributor with **Write** access | push branches to this repo → open a PR (still cannot push `main`) |
| Anybody | open an issue, comment on a PR, run CI on their own branch |

Nobody outside the owner account needs **Admin** or **Maintain**. Do not hand out **Write**
unless you specifically want their branches to appear in this repository's branch list — a fork
is the better default because it costs you nothing and keeps their experiments out of your
remote namespace.

## For the contributor: the flow

1. **Fork** the repository (GitHub → *Fork* → *Create fork*). They now own
   `<their-name>/REVIT-add-in-3d-routing`.
2. **Branch** off `main` in the fork: `git switch -c fix/duct-takeoff-clearance`.
3. **Build and test locally** — the same three checks CI runs, no Revit required:

   ```bash
   npm ci
   npm run typecheck
   npm test
   dotnet run --project tests/SmoothRoute.CoreTests/SmoothRoute.CoreTests.csproj
   ```

   Anything touching `revit/**` additionally needs the in-host smoke tests listed in
   [`docs/testing.md`](docs/testing.md); CI cannot compile the add-in. A contribution that
   changes Revit API calls should say which smoke test the author ran, on which Revit build.
4. **Keep the diff narrow.** This is an experimental add-in where one commit per topic makes a
   rollback a single `git revert`. Unrelated reformatting or drive-by refactors will be asked
   to leave the PR.
5. **Open the PR** against `main`. The template asks for: what changed, why, which checks passed,
   and what still needs a Windows/Revit 2026 run.
6. **Update, don't overwrite.** If review asks for changes, push more commits to the same fork
   branch. The PR updates itself; nobody needs to force-push or re-open anything.

## Licensing and sign-off

Two separate things happen when you accept a patch. Reading them once avoids a rewrite later.

**What the license does.** Code here is under the PolyForm Noncommercial License 1.0.0 — anyone
may fork, change and redistribute it noncommercially, but nobody receives a commercial right,
including the right to sell it. Those rights stay with the copyright holder, who can issue a
separate commercial license.

**What a contributor must certify.** They keep their own copyright. By opening a PR they:

- license their contribution to this project under the same PolyForm Noncommercial terms, and
- grant the copyright holder a perpetual, worldwide, royalty-free, irrevocable right to
  relicense, sublicense and sell their contribution as part of this project, including under
  different or commercial terms — so the holder can issue a commercial license covering the
  whole combined work, not just their own original code, and
- confirm the contribution is their own work, or that they have permission to submit it under
  these terms.

**How they show it.** Add a `Signed-off-by:` line to every commit and post the short statement
below as a comment on the PR. The `Signed-off-by` line alone is a DCO certification (they wrote
it, or have the right to submit it) and does **not** include the relicensing grant, which is why
the PR comment is required too. The PR template has a checkbox for both.

```text
Signed-off-by: Full Name <email@example.com>
```

```text
I confirm I have the right to submit this contribution under the repository license
(PolyForm Noncommercial 1.0.0), and I grant the copyright holder a perpetual, worldwide,
royalty-free, irrevocable license to relicense and sublicense this contribution, including
under commercial terms, as part of this project. I keep my own copyright and am credited in
the PR history.
```

Make the line easy to enforce with a CI check later (a `Signed-off-by` grep over the PR commits);
the PR-comment statement is trust-based and needs a human read. If a contribution arrives without
it, ask for it before reviewing the code — accepting it silently leaves the relicensing path
legally unclear.

If the holder ever wants a stricter arrangement (assignment, or a CLA covering employer-owned
work), that is a process change, not a code change: record it here before the next PR arrives.

## For you (the owner): reviewing without losing control

You never edit their branch. You read it, and if it is good you press one button. The cheap
ways to *see* a contribution, in order of effort:

1. **Read the diff in the PR** — *Files changed*, then **Split** view. Nothing to install.
2. **Run their code in a CI sandbox** — every PR from a fork runs `ci.yml` (core checks, C#
   syntax, browser lab) with a read-only token. A red run means stop there.
3. **Try it locally without merging**, in this checkout:

   ```bash
   git fetch origin pull/<PR-number>/head:pr-<PR-number>
   git switch pr-<PR-number>          # detached review branch, own name, no remote
   npm ci && npm run typecheck && npm test
   git switch main && git branch -D pr-<PR-number>   # discard when done
   ```

   Or check out a *draft copy* first — `git switch -c review/pr-<number> pr-<number>` — so a
   quick `rm -rf` of the clone throws the whole experiment away.
4. **Read the rendered result** — for browser-lab changes, `npm run dev` and click through; for
   Revit changes, a disposable project copy on a Windows machine with Revit 2026.

Then, at merge time, choose deliberately:

- **Merge commit** (`gh pr merge <n> --merge`) keeps the contributor's commits and gives you one
  revertable point. This repository asks for **linear history**, so use this only if you intend
  to allow merge commits; otherwise:
- **Squash** (`gh pr merge <n> --squash --subject "…"`) collapses it into one commit on `main`
  with your summary — easiest to revert, hardest to hide anything in.
- **Close without merging** (`gh pr close <n>`) if it is not ready; the fork stays intact and can
  be revived later.
- **Rebase** (`gh pr merge <n> --rebase`) keeps individual commits on top of `main`.

Never merge from a contributor's fork branch with `--admin` just to skip CI, and never push their
commits to `main` by hand — merging through the PR is what preserves the review record.

## One-time settings that enforce this

These are repository settings, not files; a repository admin turns them on once. With them in
place, "100% control" does not depend on remembering to check anything.

**Settings → General → Pull Requests**

- [ ] Allow merge commits: your choice
- [x] Allow squash merging — set the default commit title to *Pull request title*
- [x] Allow auto-merge: **off** (you merge, not a queue)
- [x] Automatically delete head branches (harmless for forks, tidy for write-access branches)

**Settings → Branches → Add branch protection rule** for `main` (or a ruleset targeting `main`):

- [x] Require a pull request before merging — **1 approval**
- [x] Dismiss stale approvals when new commits are pushed
- [x] Require approval of the most recent reviewable push (blocks "approve, then silently add a
      commit")
- [x] Require status checks to pass — `Core checks (Revit-free)`, `C# syntax`, `Browser lab`
- [x] Require branches to be up to date before merging
- [x] Require conversation resolution before merging
- [x] Require linear history (optional — skip it if you want merge commits)
- [x] Do **not** allow force pushes, do **not** allow deletions
- [x] **Do not allow bypassing the above settings** → leave unchecked *only* if you want to be
      able to push to `main` yourself in an emergency. Checking it means even you go through a PR.
      This is the one switch that decides whether "100%" is literal.

**Settings → Actions → General** — *Fork pull request workflows* → require approval for first-time
contributors. Their PR then runs no CI until you press **Approve and run**, so a stranger's
`ci.yml` edit cannot burn your minutes or read anything before you look at it.

**CODEOWNERS** (`.github/CODEOWNERS`, present in this repo) makes you the required reviewer for
every path, so the *Request review* step is automatic rather than something contributors remember
to do.

## What is welcome, what needs a conversation first

Welcome: bug fixes with a failing check that now passes, new Revit-free geometry checks, docs
corrections, browser-lab usability fixes, and narrow additions that follow the existing
"experimental, host-test required" framing.

Open an issue first: new ribbon commands, new fitting/junction behaviour, anything that changes
file layout or the updater, anything that adds a dependency, and any change to `ci.yml` or the
release/install scripts. Those affect the update path for people who already installed the add-in,
so they need design agreement before code review.

Not accepted: removing the "experimental / not Revit-host verified" status without in-host
evidence, committing a precompiled DLL or Autodesk assemblies, or a green-CI claim standing in for
a Revit run.
