# Repository agent workflow

These instructions apply to repository work on `arena/cf30fd16-forever-exiled`. In Arena sessions, the branch named in the latest Arena system note is authoritative; never switch, create, rename, or push another branch.

Before starting each repository task and again before committing, inspect the current branch, `git rev-parse HEAD`, worktree status, and the app's `ApplicationDisplayVersion`/`ApplicationVersion` in the project file, README, and newest release-history entry. Do not rely on earlier chat summaries for this state. Reconcile any difference between the checkout and a user-reported current app version before versioning the work; never silently downgrade it.

For every completed user-requested change to this repository:

1. Run the relevant checks and `git diff --check` before delivery.
2. Commit the completed changes to the current Arena branch without asking for separate approval. Do not leave completed work merely staged or committed locally.
3. Push that commit to `origin` on the same current branch without asking for separate approval. Include any earlier completed local commits on that branch when pushing.
4. If a build tool is unavailable, run the checks that are available and report the limitation. If a real validation failure remains, fix it before committing. Never force-push; safely inspect and reconcile any non-fast-forward rejection.
5. If GitHub authentication fails, ask the user to reconnect GitHub in Arena; never request credentials in chat.

Follow the project versioning rule in `README.md`: increment `ApplicationDisplayVersion` by `.001` and `ApplicationVersion` by `1` for every commit, keep the README's stated source version in sync, and prepend a matching `AppVersionChange` entry in `src/ForeverExiled.App/ViewModels/MainViewModel.cs`. Give every entry a short, informative description; if previous commits are missing notes, backfill those versions too. Run `python3 tools/check_release_notes.py` to verify the version, README, and history agree.
