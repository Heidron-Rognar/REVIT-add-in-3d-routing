# How `main` is protected, and how merges are approved

`main` is owner-controlled. The ruleset **`protect-main`** (Settings → Rules → Rulesets) applies to
`refs/heads/main` only, with enforcement **Active**, and it blocks *everyone who is not the owner*.
This page records the configuration and the reasoning, so a future change is a visible edit rather
than a mystery.

## Split the work into two layers

The mistake to avoid is one ruleset that has to serve both "keep strangers out" and "let me land a
green PR from a chat message". Those pull in opposite directions: if the rules bind the owner, the
owner needs a second human to approve their own PR — which a solo repository cannot provide.

So use two rulesets, both Active, both targeting `main`:

| Ruleset | Bypass | Applies to | Purpose |
| --- | --- | --- | --- |
| **`protect-main`** (existing) | owner; the three GitHub Apps | everyone | the real gate: PR required, checks green, up to date, linear history, no force-push, no deletion |
| **`owner-direct-merge`** (new, optional) | the owner | the owner | pre-authorises merges by the owner so a green PR can land without a self-approval that GitHub forbids |

Rulesets are additive: everything the first one enforces keeps applying, and the second one only
removes the *bypass* friction for the owner. Alternatively, skip the second ruleset and put the
owner directly in `protect-main`'s bypass list — same effect, one less object to explain. The split
is easier to reason about and to undo.

## Step 1 — make the owner a bypass actor

Settings → Rules → Rulesets → **protect-main** → *Edit* → **Bypass list** → **Add bypass**:

- **Actors** tab → **Repository admin** → *Add* — covers whoever holds the admin role, so it
  survives a rename and a second admin.
- Or **Users** tab → `Heidron-Rognar` — only that account, even if other admins are added later.

Leave the existing GitHub App integrations in place; Apps always need bypass for pushes and merges
to function, and none of them is a *person* who could open a rogue PR.

## Step 2 — drop the rules that only make sense with two humans

Still on **protect-main** → *Require a pull request before merging*:

- **Required approvals → 0** while the owner is the only reviewer. (Set it back to 1 the day a
  trusted second reviewer exists.)
- **Require approval of the most recent reviewable push → off.** This is the rule that produced
  *"New changes require approval from someone other than the last pusher"* and made even an admin
  merge impossible.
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
   without review" grant. It should hold the owner and GitHub Apps — nothing else. Audit it
   whenever a ruleset is edited: Settings → Rules → protect-main → Bypass list.

## If the project gains a second trusted reviewer

Revert step 2: **Required approvals → 1**, **Require approval of the most recent reviewable push
→ on**, and remove the owner from the bypass list. At that point the original strict configuration
works as intended, because there is finally a second person who can approve.
