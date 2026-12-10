# How `main` is protected, and how merges are approved

`main` is owner-controlled. The ruleset **`protect-main`** (Settings → Rules → Rulesets) applies to
`refs/heads/main` only, with enforcement **Active**, and it blocks *everyone who is not the owner*.
This page records the configuration and the reasoning, so a future change is a visible edit rather
than a mystery.

## Verified state

Read from the GitHub API on 2026-12-10, not from memory:

| Setting | Value |
| --- | --- |
| Ruleset | `protect-main`, target **branch**, enforcement **Active** |
| Target | `refs/heads/main` only |
| Bypass actors | **Repository admin** role, plus three apps: `repository-settings`, Cloudflare Workers and Pages, Arena AI Coding Agent |
| Rules | `deletion`, `non_fast_forward`, `required_linear_history`, `pull_request`, `required_status_checks` |
| Pull request rule | approvals **0**, last-push approval **off**, stale-review dismissal **on**, code-owner review **on**, thread resolution **off** |
| Status checks | `Core checks (Revit-free)`, `C# syntax`, `Browser lab` — strict (up to date) **on** |

Consequence: the owner merges with a **plain** `gh pr merge <n> --squash`; `--admin` is not needed.
A PR was landed this way right after `require_last_push_approval` was turned off.

## Split the work into two layers

The mistake to avoid is one ruleset that has to serve both "keep strangers out" and "let me land a
green PR from a chat message". Those pull in opposite directions: if the rules bind the owner, the
owner needs a second human to approve their own PR — which a solo repository cannot provide.

**In use today: one ruleset, `protect-main`, with the owner in its bypass list.** That is the
simplest arrangement and it already does the job — the owner can land a green PR, and nobody else
can land anything. The second ruleset described below is an optional alternative for when the
bypass list starts to feel like a pile of exceptions.

| Ruleset | Bypass | Applies to | Purpose |
| --- | --- | --- | --- |
| **`protect-main`** (in use) | Repository admin; `repository-settings`, Cloudflare Workers and Pages, Arena AI Coding Agent | everyone | the real gate: PR required, checks green, up to date, linear history, no force-push, no deletion |
| **`owner-direct-merge`** (optional, not created) | the owner | the owner | pre-authorises merges by the owner so a green PR can land without a self-approval that GitHub forbids |

Rulesets are additive: everything the first one enforces keeps applying, and a second one would
only remove the *bypass* friction for the owner. Only add it if `protect-main`'s bypass list is
being edited often; one object with one bypass entry is easier to audit.

## Step 1 — make the owner a bypass actor

Settings → Rules → Rulesets → **protect-main** → *Edit* → **Bypass list** → **Add bypass**:

- **Actors** tab → **Repository admin** → *Add* — covers whoever holds the admin role, so it
  survives a rename and a second admin.
- Or **Users** tab → `Heidron-Rognar` — only that account, even if other admins are added later.

**Configured today:** a single `RepositoryRole` entry shown as **Repository admin**, so the bypass
follows the admin role rather than a named account. That is the intended shape: it survives a rename
and it does not have to be re-pointed if the account name changes. It also means anyone later given
the **admin** role inherits the bypass — keep the admin list to people you would trust to merge
without review. A **Users → `Heidron-Rognar`** entry is the tighter alternative if that ever matters,
at the cost of being tied to a name.

**The three app entries, and what each one is:**

| App | Why it is in the list | Assessment |
| --- | --- | --- |
| `repository-settings` | This session's tooling; it edits repository configuration | keep while it is in use, remove when it is not |
| **Cloudflare Workers and Pages** | Git integration for a Pages/Workers project | **does not need bypass** — Pages builds from its own copy of the repo and never pushes to `main`. Nothing in this repository references Cloudflare, so this entry looks stale. Check whether a Pages project is actually connected; if not, remove it. |
| **Arena AI Coding Agent** | An agent session can create branches and open PRs on this repo | a real bypass grant to an automation account. Keep only if you want agent sessions to be able to land merges; otherwise remove it and let agent work arrive as a normal PR that you merge. |

Apps always bypass rulesets in practice, so their presence is not unusual — but each entry is a
permanent "may land code without review" grant, and stale ones are the usual way a protected branch
quietly stops being protected. Re-audit this table whenever a tool is added or dropped.

## Step 2 — drop the rules that only make sense with two humans

Still on **protect-main** → *Require a pull request before merging*:

- **Required approvals → 0** while the owner is the only reviewer. (Set it back to 1 the day a
  trusted second reviewer exists.)
- **Require approval of the most recent reviewable push → off — done.** This is the rule that
  produced *"New changes require approval from someone other than the last pusher"*, and it was
  the reason the `Write`-level bypass entry could not merge. With it off, a plain merge succeeds
  for the owner.
- **Dismiss stale approvals → keep on**; it costs nothing at 0 approvals and starts working the
  moment approvals return.
- **Require review from Code Owners → keep on.** With 0 approvals it prints a note instead of
  blocking, and it makes ownership explicit.

Keep everything else exactly as it is: `Restrict deletions`, `Block force pushes`,
`Require linear history`, the three required status checks (`Core checks (Revit-free)`,
`C# syntax`, `Browser lab`) and **Require branches to be up to date before merging**.

## What this gives you, concretely

| Actor | Effect |
| --- | --- |
| Anyone with no write access (a contributor in a fork) | must open a PR; cannot push `main` at all |
| A contributor with **Write** access | can push a *branch*, cannot push `main`; their PR needs 0 approvals but must pass all three checks and be up to date — and the owner is the only one who can press merge |
| The owner, via a chat instruction | opens/lands the merge with `gh pr merge <n> --squash`; the ruleset's bypass makes that legal, and the status checks still have to be green |
| A direct push to `main` by the owner | possible only through the bypass; still blocked from force-push and deletion |
| An admin merge (`--admin`) | unnecessary, and should stay unnecessary — if it becomes routine, the ruleset is wrong |

The important property: **the checks and the "no force-push / no delete / linear history" rules are
never bypassed**, because a merge commit still lands through the normal merge path. What the bypass
removes is the human-approval requirement, which the owner cannot satisfy alone anyway. A stranger
still cannot get a commit into `main` without the owner's merge action.

## Step 3 — make the owner's merges visible

A bypass that is invisible is how a protected branch quietly stops being protected. Cheap
guardrails:

- **Merge through PRs only**, even with the bypass. Never `git push origin main`.
- Keep **Require linear history** on: every landing is one squashable commit with the PR number in
  the subject, so `git log --oneline main` stays an audit trail.
- Enable **Automatically delete head branches** (Settings → General → Pull requests) so merged
  branches do not accumulate.
- Leave the **Actions → Fork pull request workflows** approval requirement on, so a first-time
  contributor's workflow edits cannot run before the owner has seen them.

## What still genuinely protects the repository

Worth stating plainly, because a solo bypass weakens the review story:

1. **Nobody else can merge.** The owner's account is the only one that can satisfy a merge.
2. **CI is mandatory** for every PR, from forks included, on a read-only token.
3. **Force-push and deletion stay blocked** for everyone, including the owner.
4. **Linear history** keeps the audit trail intact.
5. **The bypass list is the security boundary.** Every entry in it is a standing "may land code
   without review" grant. Here it holds the admin role and three automation apps — no individual
   beyond the owner, and no team. Audit it whenever a ruleset is edited: Settings → Rules →
   `protect-main` → Bypass list.

## If the project gains a second trusted reviewer

Revert step 2: **Required approvals → 1**, **Require approval of the most recent reviewable push
→ on**, and remove the owner from the bypass list. At that point the original strict configuration
works as intended, because there is finally a second person who can approve.
