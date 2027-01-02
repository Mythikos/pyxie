# Card media

Cards accept files as context and retain files published by their agents. Media appears above History in the card dialog. Context can be added or removed only while the card is in Queue. Uploads are staged until Save; Cancel discards the editor session. Save applies fields and the complete context selection in one version-checked transaction. A changed selection restarts stopped work at Work. An upload failure must be dismissed before saving without that file.

Images, videos, and audio with recognized signatures can be previewed; other files download. Outputs are grouped by producing round, newest first. Earlier output is available on demand. Removing context retains it when a historical round used it. Complete and closed cards keep their media; the Card link in Repository history opens the owning card. A link never switches the open project automatically.

Requests such as “attach a screenshot” or “record the console output” belong in the Description. They are ordinary work instructions. There is no media-required flag or separate completion gate. Pyxie neither installs capture tools nor supplies a display server. The project's Dockerfile and agent configuration determine which tools are available, including any browser, terminal recorder, desktop environment, virtual display, or encoder.

## Sandbox exchange

Agent rounds (Work, Review, Challenge, Proof check, Resolve) receive an immutable snapshot at:

```
/pyxie/in/media/manifest.json
/pyxie/in/media/files/<object-id>
```

The input mount is read-only. Under `files`, the manifest lists each supplied file's original filename, caption, source (the person's context, or the round that produced the file, numbered as in the card's history), byte length, SHA-256 digest, and path relative to `/pyxie/in/media`. Every file listed there is in the folder, complete and verified.

The selection is made and recorded when the round opens (`MediaStore.InputsFor`):

- The card's active user context, always.
- The files of the latest output-producing round of Work, of Review, and of Resolve. A review therefore receives the worker's output; another work attempt also receives the latest review evidence. Files of earlier rounds of these stages are superseded: they stay on the card and are not handed on.
- The evidence: files of challenges and proof checks. A finding, its proof, or a ruling can name a file that an earlier round attached, so files of all those rounds are candidates, but together they are held to 50 files and 1 GiB. Every file of the latest proven finding comes first, whatever followed it. Then come the other rounds' files, newest round first, while they fit; when one does not fit, a smaller older one still may. What a round receives is therefore bounded, however often the card was challenged.

The round records each chosen file (`RoundMediaInput`), at most 250, and whether it ran without it. Of the evidence that did not fit it records only how many files and bytes there were (`CardRound.OmittedEvidenceFiles` and `OmittedEvidenceBytes`), so the record does not grow with the card's history either. Every file stays on the card and is listed there.

A challenge round gets no file that a review or proof check produced, and its numbers leave them out, because the challenger is not told what the reviewer thought.

### Files that are not supplied

`notSupplied` in the same manifest lists the chosen files that are not in the folder, each with its `name`, `caption`, `source`, and `reason`:

```json
{ "name": "repro.sh", "caption": null, "source": "Agent output from round 4", "reason": "unavailable" }
```

`unavailable` is agent output whose stored bytes are missing or no longer match their digest. Pyxie finds this when it verifies the files at hand-in. The round runs without the file, and its report names it, up to ten files, however the round ends. A work or resolve round's report leaves out files the reviewer produced, because the challenger is shown that report. A challenge round's list never mentions them. The round's record marks every such file (`RoundMediaInput.IsUnavailable`), a reviewer's too, and the card's history shows people all of them under **Files not supplied**; no briefing is made from that.

`omittedEvidence` says how much older evidence did not fit, as the round recorded it when it opened. It is `null` when nothing was left out:

```json
{ "fileCount": 12, "totalBytes": 48300, "reason": "over the limit" }
```

Missing or altered user context stops the round instead, with an error that names the file, because a person can restore it or remove it from the card. Anything that cannot be written into the sandbox, for example because the disk is full, also stops the round, and no partial copy is left. That error names no file and no path, whoever produced the file: it becomes the round's note, which the challenger is shown, and a file name there could tell it what the reviewer produced.

### When a proof file is unavailable

A proof check does not dismiss a finding because its file is gone. It judges from what is left, and blocks the card, naming the file, when it cannot. The same holds for a file the finding names that the manifest does not mention at all, because it was refused or could not be collected from the challenger's round; that round's report says what went wrong. When a stored file is gone, a person has three ways on; a file that was never stored leaves the last two:

- Restore the file and retry the card. The bytes belong at `<project>/media/objects/<object-id>` and must be the original ones; the object id is the file's id, as in its download link and in `list_card_media`, without the hyphens. The retry opens the proof check again, with the file.
- Edit the card's name, task, category, context, or agents. That starts the card again at work, and the worker's briefing carries the finding and its proof.
- Remove the reviewer. That also starts the card at work with the finding, and no proof check follows a later finding.

Setting the card's challenge to Never does not skip a proof check that is waiting.

To attach an existing file, an agent runs:

```
pyxie-attach /work/repo/screenshot.png --caption "Updated settings dialog"
```

This helper only copies a file and publishes its metadata. An agent may instead write files under `/pyxie/out/media/files/` and atomically replace `/pyxie/out/media/manifest.json`:

```json
{
  "version": 1,
  "files": [
    {
      "path": "files/screenshot.png",
      "name": "screenshot.png",
      "caption": "Updated settings dialog"
    }
  ]
}
```

Only listed files are imported. Finish writing the bytes before publishing the manifest. Paths are relative, begin with `files/`, and cannot contain traversal, links, device files, or ambiguous path syntax. Entries have unique paths; `name` is a printable filename of at most 240 characters and `caption` is optional, at most 1,000 characters. The manifest is at most 128 KiB and uses version 1. Pyxie derives the card, round, time, content type, size, hash, and accepted commit itself; agent-supplied provenance is not authoritative.

Pyxie ends agent processes before collecting output and imports finalized publications on successful, rejected, errored, blocked, and interrupted agent rounds. An attachment problem is included in the round report with the file's name, also when the round fails or is interrupted, and does not overturn an accepted code result. Files from unfinished work carry no claim that they depict a committed revision. Rounds store their files one after another. A round waits for its turn as long as it takes, and only then starts the five minutes its own import has. When that time runs out, or the sandbox's processes cannot be ended within 30 seconds (Docker does not answer, for example), the round is recorded with what was stored, and its report says that files which are not attached to it are lost: the round is over, and the next sandbox of that role empties the folder.

A round's receipt holds what was not supplied to it, which entries were examined, what was imported, and what went wrong, until its result is recorded, so an import that Pyxie's own end interrupted resumes without duplicate objects or repeated problems, and a round Pyxie did not live to record keeps its lines. A receipt that cannot be opened when a round ends, for example because another program holds it, is left as it is and never replaces the agent's result; the report then says that files may be lost. A damaged receipt can never be used: the import starts over from the output folder and replaces it, and the report says that some files may be missing. A receipt is damaged when it is not what Pyxie writes for that round:

- It cannot be parsed, its content does not match its seal (the SHA-256 digest Pyxie writes with it), or it has a file that cannot be recorded for that round.
- Its counts cannot be right: every entry it says was examined is a file or has its own problem (lines about the round as a whole are not one), and there are at most 50.
- While the output folder still holds that round's manifest, and the manifest can be read: it counts more entries than the manifest has, or has a file that is not among those it examined. A complete receipt, whose import had ended, is compared too when Pyxie starts, once the round's containers are gone. Without a manifest to compare it with, a receipt stands as it is.

Pyxie 1.0.0 wrote receipts without a seal and without the number of entries examined. A round it left open keeps the files its receipt has, and the import goes over the whole manifest again for the rest, so a problem can be reported twice. Since nothing vouches for such a receipt, every file in it also has to be in the store with the length and digest the receipt gives, and a complete one has to account for every entry of the manifest.

On startup, each round left running is recovered by itself, in this order:

1. A complete receipt with its seal has everything the round published. It is used as it is, and Docker is not needed.
2. Otherwise a host-owned round marker, written before the round's agent could start, tells whose files the output folder holds. When it names another round, the files are that round's and the receipt stands as it is, so old output is never attributed to a newer round.
3. The round's containers are removed before recovery looks into the output folder at all, because one that survived could still be writing there; workspace volumes are retained.
4. The import runs over the folder, with the five minutes every import has.

Rounds that run no agent, gates and merges, publish nothing and skip all of this. When a round's receipt or marker cannot be read, its marker is missing or damaged while the folder has a manifest, its containers cannot be removed, or its files cannot be imported, the round is marked interrupted with what was stored, and its report says that files may be lost. Only when Docker does not answer or the database fails does recovery leave the rounds open and try again. A pipeline that was started meanwhile stops and shows Docker's reason, like one that finds Docker gone later.

Before a round starts, whatever still runs in the container of the same role is ended, and only then is its output folder emptied, so nothing from an earlier round can reach the next one.

## Storage and limits

Metadata lives in the project's SQLite database; bytes live outside the repository and web root:

```
<project>/media/objects/<object-id>
<project>/media/staging/<temporary-file-or-round-receipt>
```

Objects are immutable and identified independently of display filenames. Uploads and imports stream to bounded temporary files, calculate their hashes, and atomically publish complete objects. Files are never loaded wholesale into a Blazor circuit. Downloads require the current project and the matching card or unexpired upload session. Responses disable caching and content sniffing. HTML, SVG, PDF, and unrecognized types download as opaque files. Audio and video previews use native controls without autoplay and support byte-range requests. Pyxie does not transcode or generate thumbnails on the server.

The contract permits 50 context files per card and 50 outputs per round, at most 256 MiB per file and 1 GiB per context selection or output batch. Upload sessions expire after 24 hours. Host configuration can lower transfer budgets and set the project storage quota:

```json
{
  "Media": {
    "MaxFileBytes": 268435456,
    "MaxBatchBytes": 1073741824,
    "MaxProjectBytes": 10737418240
  }
}
```

`MaxBatchBytes` bounds an upload session or output collection. Active uploads reserve their allowed byte budget until receiving ends; completed files count by actual size. The project quota includes unpublished objects until cleanup reclaims them. Maintenance runs on startup and every five minutes for the open project, removing expired sessions, abandoned temporary files, completed receipts, and objects without metadata or a pending receipt. While the receipt of an open round cannot be read, it removes no objects, because nobody knows which are that round's. Historical input snapshots protect removed context. Closing or switching projects cancels uploads; removing a closed project waits for storage writes before deleting its folder.

Media and upload sessions are excluded from settings import/export. There is no settings-file version change. Opening a project copies its database, but not its media, before an update ([updating a project](settings-file.md#updating-a-project)).
