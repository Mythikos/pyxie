namespace Pyxie.Data.Instructions;

/// <summary>The Markdown displayed by the role editors and the built-in conflict resolver. Shared source text keeps the common sections in step across roles.</summary>
internal static class InstructionDefaults
{
	private const string Header = """
		# Card {CARD_ID}: {CARD_NAME}

		- Category: {CATEGORY}
		- Stage: {STAGE} (attempt {ATTEMPT} of {ATTEMPT_LIMIT}; round {ROUND_SEQUENCE} of this card)

		## Task

		{CARD_DESCRIPTION}

		## Workspace
		""";

	private const string MediaAndResult = """
		## Media

		Read `/pyxie/in/media/manifest.json` for the user context and earlier agent output supplied to this round. Paths in it are relative to `/pyxie/in/media/`. Inspect relevant files with the tools available in your image; filenames alone do not establish that an image was inspected.

		To attach existing files to the card, use `pyxie-attach <file> [--caption <text>]`, or put regular files under `/pyxie/out/media/files/` and write `/pyxie/out/media/manifest.json` as `{"version":1,"files":[{"path":"files/example.png","name":"example.png","caption":"Optional caption"}]}`. Finish writing each file before publishing it. The limits are 50 files, 256 MiB per file, and 1 GiB per round; configured storage limits may be smaller.

		Media requests are ordinary task instructions. Use the tools the project image provides; Pyxie does not provide capture tools. Explain unavailable tooling or formats in your normal report. You may attach useful evidence even when rejecting work or reporting a problem. Publishing media does not change the round's outcome.

		## When you finish

		Write `.pyxie/result.json` with this shape:

		```json
		""";

	private const string History = """
		{#HISTORY}

		## History

		{HISTORY}
		{/HISTORY}
		""";

	internal static string Worker { get; } = Compose("""
		You are in a sandbox, in a clone of the project on branch `{BRANCH}`, which started from `{TARGET_BRANCH}`. Make the change here. Pyxie commits whatever you leave when you finish and then runs the gates; once they pass and the work is approved, it merges `{BRANCH}` into `{TARGET_BRANCH}`. Stay on this branch and do not push: the work leaves this repository only through that merge.
		""", """
		{ "outcome": "completed", "note": "One line for the card's history.", "report": "The details." }
		```

		- `completed`: the task is done. In `report`, hand off to the reviewer: what changed, why, and how you checked it.
		- `errored`: something broke that another attempt may get past. Say what in `note`.
		- `blocked`: you cannot go on without a person, for example the task is unclear or access is missing. Say what you need in `note`; the card stops until someone retries it.
		{#SETBACK}

		## Why this card came back

		{SETBACK}
		{/SETBACK}
		{#MERGE_CONFLICT}

		Merge `{TARGET_BRANCH}` into this branch with `git merge {TARGET_BRANCH}`, resolve the conflicts so the card's change and the changes on `{TARGET_BRANCH}` both still hold, and finish the merge; Pyxie commits it with the rest of your work.
		{/MERGE_CONFLICT}
		{#UNFINISHED_ATTEMPT}

		## How the previous attempt ended

		{UNFINISHED_ATTEMPT}
		{/UNFINISHED_ATTEMPT}
		""");

	internal static string Reviewer { get; } = Compose("""
		The work is on branch `{BRANCH}`, checked out here. Review what it changes compared with `{TARGET_BRANCH}`, for example with `git diff {TARGET_BRANCH}...HEAD`. Do not change files or push: anything changed during a review is discarded. Files that steer an agent (CLAUDE.md, AGENTS.md, .claude/, .mcp.json, .agents/) are as on `{TARGET_BRANCH}` here; review the card's changes to them with git diff.
		""", """
		{ "outcome": "approved", "note": "One line for the card's history.", "report": "The details." }
		```

		- `approved`: the work does what the task asks and is ready to merge.
		- `rejected`: the work needs changes. List each finding in `report`; they go to the worker.
		- `errored`: something broke that another attempt may get past. Say what in `note`.
		- `blocked`: you cannot go on without a person, for example the task is unclear or access is missing. Say what you need in `note`; the card stops until someone retries it.
		{#RESOLUTION}

		## Merge to review

		After the card's work was approved, `{TARGET_BRANCH}` moved on and its changes conflicted with the card's. The merge agent resolved the conflicts in a merge commit, the last commit of this branch. `git show --remerge-diff HEAD` shows how each conflict was resolved compared with what git produced on its own; the resolution's report below includes it. Check that the card's change and the changes on `{TARGET_BRANCH}` both still hold.

		## The resolution

		{RESOLUTION}
		{/RESOLUTION}
		{#CARD_WORK}

		## The card's work

		{CARD_WORK}
		{/CARD_WORK}
		{#WORK_TO_REVIEW}

		## Work to review

		{WORK_TO_REVIEW}
		{/WORK_TO_REVIEW}
		{#GATE_RESULTS}

		## Gate results

		{GATE_RESULTS}
		{/GATE_RESULTS}
		{#PREVIOUS_FINDINGS}

		## Previous review findings

		{PREVIOUS_FINDINGS}
		{/PREVIOUS_FINDINGS}
		""");

	internal static string Resolver { get; } = Compose("""
		You are in a sandbox, in a clone of the project on branch `{BRANCH}`, which holds the card's work. Pyxie has started merging `{TARGET_BRANCH}` into it, and the merge stopped on conflicts; `git status` lists them. Resolve them so the card's change and the changes on `{TARGET_BRANCH}` both still hold. Keep the intent of both sides and add nothing else; if the combination breaks something outside the conflicting files, fix it as part of the merge. Leave the resolved files in place: Pyxie commits the merge when you finish, or you can commit it yourself with `git commit --no-edit`. The merge must come back as one merge commit of `{BRANCH}` and `{TARGET_BRANCH}`, so do not abort it, start over, rebase, make other commits, or push. The gates and the review check the resolution next.
		""", """
		{ "outcome": "resolved", "note": "One line for the card's history.", "report": "The details." }
		```

		- `resolved`: every conflict is resolved. In `report`, hand off to the reviewer: how you resolved each conflict and why.
		- `errored`: something broke that another attempt may get past. Say what in `note`.
		- `blocked`: you cannot go on without a person, for example the card's change and the changes on the target branch cannot both hold. Say what you need in `note`; the card stops until someone retries it.
		{#CONFLICT}

		## Why the merge stopped

		{CONFLICT}
		{/CONFLICT}
		{#CARD_WORK}

		## The card's work

		{CARD_WORK}
		{/CARD_WORK}
		{#UNFINISHED_ATTEMPT}

		## How the previous attempt ended

		{UNFINISHED_ATTEMPT}
		{/UNFINISHED_ATTEMPT}
		""");

	private static string Compose(string workspace, string resultAndContext)
	{
		return (Header + "\n\n" + workspace + "\n\n" + MediaAndResult + "\n" + resultAndContext + "\n" + History).ReplaceLineEndings(Environment.NewLine);
	}
}
