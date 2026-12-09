# CLAUDE.md — skafinity

**skafinity** (*ska* + *infinity*) streams an endless, deterministic song (ska-punk, rock,
country, metal, punk or pop) composed and synthesised in the browser from a short shareable
seed. There is no server and there are no audio assets. The same C# engine ships as an s&box
library.

---

## The code is the truth; prose is a claim about it

Docs, comments and docstrings are read by the next session as fact. A false or stale sentence
costs more than a missing one, so:

- **When prose and code disagree, the code wins.** Fix or delete the prose in the same change
  that notices it. Never reason from prose you have not checked against the code it describes.
- **`Code/Engine/` is the canonical contract** for both targets, this file included: the seed
  format, the vibe grid and every musical rule are whatever it does.
- **Third-party behaviour we observed rather than read in a published contract is `[SOURCE]`**:
  the s&box whitelist, the .NET wasm runtime's internals, a browser's WebCodecs support. It is
  inferred from an implementation or an experiment and can change with any release, so re-derive
  it rather than trusting the sentence. A published spec (an RFC, MDN) is cited by link instead.

## Writing docs, comments and docstrings

A sentence stays only if all three hold:

1. **It is true of the code as it stands**, and checkable against the code beside it.
2. **The code cannot say it**: the constraint a value or a shape is built around, a behaviour
   outside the repo (s&box, the browser, the .NET runtime, a container format), the musical reason
   behind a rule, or an interface other code depends on.
3. **It does not go stale on its own.**

Point 1 is a question of *when*, not only of wording: a recipe or a tuning is described only once
it has been run and listened to. Notes while you work belong in a scratch file.

That rules out:

- **History.** No "used to", "was N", "now", earlier attempts, reversed decisions, dates, or
  branch names. `git log` holds it.
- **Symptoms and incidents.** State the constraint in the present tense ("the ride has its own
  balance because a hat and a ride are mixed differently"), not the listening note that taught it.
- **Measurements as story.** One number may stand where a constant would otherwise look
  arbitrary, and a measured table cites its method. No before/after figures, run timings,
  hardware, or seeds used as evidence.
- **Pointers to things that get deleted or reused**: `PLAN.md` rows or ranks, issue numbers,
  sessions, branches.
- **Closed questions and negative results.** Code that does not exist needs no explanation. Keep
  one only if a reader would otherwise rebuild it, and then as one line.
- **Future-shaping** ("later", "for now", "COMING SOON"). State boundaries as present facts;
  intentions are `PLAN.md` rows.

Mechanism goes in a comment beside the code. A file in `docs/` holds what spans files:
contracts, invariants, how the pieces fit, how to operate them. When cutting, delete rather than
reword; do not append what you just learned to the end of a doc, edit the section that owns the
fact.

---

## Where things are written down

| file | what is in it |
| --- | --- |
| `docs/engine.md` | The time base (`Timing.cs`): ticks, swing, the tempo accumulator, spans. |
| `docs/composition.md` | Patterns, the tune, the arranger, section state. `Pattern.cs`, `Melody.cs`, `Arrange.cs`, `Structure.cs`. |
| `docs/genre-profile.md` | What a genre is (`GenreProfile.cs`): era, swing, tempo bands, harmony and voicing, the kit and the cymbals, the anti-overlap rules, and the house-mix config. |
| `docs/seed-format.md` | `tag:n[:genre][:vibe]`, rolled against pinned, the vibe grid, shuffle. Canonical for the string. |
| `docs/playback.md` | The web transport: rendering, the claim queue, look-ahead workers, crossfades, the two restart paths. `web/player.js`, `web/queue.js`. |
| `docs/embedding.md` | `<skafinity-player>`: attributes, theming, lazy boot, the toy page as its host, the save codec. |
| `docs/testing.md` | The engine harness and its diagnostics, the mix measurements, the node tests, the AOT build. |
| `docs/deploy.md` | The container, `make dist`'s two artifacts, the Pages site and the stale-bundle gate. |
| `docs/sbox.md` | `SkafinityPlayer`, the console commands, the board, and what s&box does to the shared source. |
| `PLAN.md` | The ranked table of work to start. Nothing else in the repo may cite it. |

---

## Repo shape

| path | what it is |
| --- | --- |
| `sbox-library/Skafinity/Code/Engine/` | **The engine, and the spec.** Composer and synthesiser, one file per concern; `MusicGen` is a `partial class` across the folder, `MusicGen.cs` is the place to start. Both targets compile exactly this folder. |
| `sbox-library/Skafinity/Code/` (rest) | s&box only: `SkafinityPlayer.cs`, `SkafinityCommands.cs`, `UI/`. Outside the wasm glob. |
| `sbox-library/Skafinity/skafinity.config.json` | The house-mix config, canonical for both targets; `make` copies it to `web/config.json`. |
| `wasm/` | The browser-wasm project. `Exports.cs` is the `[JSExport]` boundary and the only web-specific C#. |
| `web/` | The served page: the element, the transport, the worker, the toy page, and the committed `_framework` bundle. |
| `test/engine/` | The engine-only C# harness and its diagnostics. Runs on a plain dev host. |
| `test/*.mjs` | Node tests: the wasm boundary, the page surface, and the DOM-free transport, queue, element and palette. |
| `tools/` | `bundle-single.mjs` (the one-file artifact), `bundle-stamp.sh` (the stale-bundle gate), `spectool/` (spectral analysis of audition WAVs). |
| `docker/` | Image and compose files for `make fast` / `make up`. |
| `reference/` | The original copies of the engine, read-only context. Nothing compiles them. |

**Both targets compile `Code/Engine/**` and nothing else of the engine.** `wasm/Skafinity.Wasm.csproj`
globs it and s&box globs it implicitly, so adding a file there ships it to both. Everything in it
is framework-free: `System`, `System.Collections.Generic` and `System.Text` only, no `Sandbox.*`
and no Emscripten-isms. Web-specific code goes in `wasm/Exports.cs`; s&box-specific code goes in
`Code/SkafinityPlayer.cs` or `Code/UI/`.

**Same seed ⇒ same song holds within one build**, because both targets compile the same files.
Across commits the audio a seed renders is expected to change; there is no golden-audio contract,
no back-compat for old seeds, and a changed render is not a regression. Parity within a build
breaks in three places:

- **A forked engine file.** Edit `Code/Engine/` once; never copy a file into `wasm/`.
- **The config round-trip.** `Config` crosses into JS as a flat `double[]` (`Cfg.To`/`Cfg.From` in
  `Exports.cs`). A `Config` field the vibe or a song depends on goes into both, and bumps
  `Cfg.Size`, or edits to it do not survive the boundary.
- **`float` against `double`.** The wasm runtime keeps .NET semantics; leave the engine's types as
  they are.

**s&box cannot be built here.** `SkafinityPlayer.cs` and `Code/UI/` are checked by review and
grep, and "it compiles here" says nothing about the s&box whitelist (`docs/sbox.md`).

## Building and testing

| target | what it does |
| --- | --- |
| `make` | AOT publish, stage `web/_framework` and write `web/.bundle-stamp`. |
| `make dev` | The same without AOT: fast to build, slow to play, and fails `check-bundle`. |
| `make test-engine` | The engine harness. The check for any engine change. |
| `make test-engine-bless` | Re-record the render digests (`docs/testing.md`). |
| `make test` | The node tests. Only `smoke.mjs` and `page.mjs` need the bundle. |
| `make check-bundle` | Whether the committed bundle was staged from these sources. |
| `make serve` | `python3 -m http.server` rooted at `web/`. |
| `make fast` / `up` / `down` / `logs` | The container (`docs/deploy.md`). |
| `make dist` / `test-dist` | The Pages tree and the one-file page, and booting the latter under node. |

**The AOT publish (`make`) runs once, when a piece of work is ready to ship:** the last commit
before it merges re-publishes and re-stages `web/_framework`. Intermediate commits on a branch
leave the bundle stale; iterate with `make dev` and do not commit its bundle. The Pages deploy
packages the committed bundle rather than compiling it, so `check-bundle` on the PR is what holds
`master` to a current bundle (`docs/deploy.md`).

The page must be served over http, the one-file artifact included; `file://` cannot load it.
Every path in `web/` is relative, so it can be served from any subpath.

## Scope

- No server and no audio assets: every sound is synthesised in `Code/Engine/`.
- The song is its seed. The address bar is read once at boot and cleared, never written
  (`docs/embedding.md`).
- The web page is a consumer of `<skafinity-player>`, not a second implementation of it.
- The web export encodes FLAC or Opus in the browser; s&box writes WAV through `Wav.cs`.
- The container binds `127.0.0.1:6970` only, behind the host's reverse proxy (`docs/deploy.md`).

## History is public

The repo is public, and so is every commit ever pushed to it.

- **Never commit a secret**, a token, or a private address.
- **Commit messages are for strangers.** Explain the change, not the session it came from.
- **Provenance stays clean.** Third-party code and data are recorded with their licence;
  datasets the engine was fitted against are cited, never vendored.
