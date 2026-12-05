# Testing

The engine harness, its diagnostics, the node tests, and what each can and cannot prove.

**`make test-engine` is the one that runs here.** It compiles `Code/Engine/` alone into a
plain `net10.0` console app — no s&box, no `wasm-tools` workload, no browser — and asserts on
composition: PRNG determinism, `ScaleMidi` across the octave wrap, every progression degree
resolving, song structure, the vibe codec round-trip (including junk and truncated input), and
the WAV container. Because the tests compile into the SAME assembly as the engine, `internal`
types are directly reachable; that is why the engine's types are namespace-level `internal`
rather than nested private, and why a new one should stay that way.

It also carries a **render digest** over a 10-seed matrix (`test/engine/digests.txt`). That is
a tripwire for refactors that are *meant* to be pure, not a golden-audio contract: run
`make test-engine-bless` before a mechanical change, `make test-engine` after, and expect
silence. **Any deliberate audible change re-blesses in the same commit** — a digest diff is
information, never a failure to be argued with. The matrix renders at 22.05 kHz
(`Program.MatrixRate`), so **changing that constant invalidates every recorded hash** — the
file's header says so too.

**The harness is render-bound, so keep it that way deliberately.** Four rules keep a new check
from slowing it:

- **Render at the lowest rate the check can answer at.** Nothing here listens. Determinism, the
  digest tripwire, "does this knob change the song", the WAV header — none of them get a truer
  answer at 44.1 kHz, and the rate is a straight multiplier on the cost.
- **Render once and ask several questions.** One song per genre carries the length, level,
  clipping and dynamic-range checks. Two checks wanting "a song for genre g" is not a reason to
  render two.
- **Fan out over renders, assert on the main thread.** Renders are independent and every `Rng` is
  per-instance, so the expensive sections build a work list of individual renders and hand it to
  `Parallel.ForEach`. `Check()` writes shared counters and prints a line, so it must NOT run on a
  worker — collect numbers in parallel, assert in order afterwards. Fan out per RENDER, not per
  genre: a genre's measurements are wildly uneven and a per-genre loop idles the machine on the
  slowest one.
- **Soloing a voice costs one voice.** The mix mutes by amplitude, so a soloed render still
  *carries* every other voice's events; `RenderPitchedRange` skips the silent ones and the kit
  voices return early when `_drumGain` is 0. That is what makes the solo renders behind the
  mix-balance checks affordable — don't reintroduce a path that renders them at zero gain.

The per-section wall clock prints at the end of every run; read it rather than guess where the
time goes.

**Four diagnostics answer "why does this song sound wrong".**

- `-- --seed tag:n[:genre][:vibe]` prints what the composer decided for that seed: the decoded knobs, the
  tempo and swing (flagging a shuffle), key, changes, voicing, groove, figure lengths, tune
  lengths, ending style, and the form with each section's energy/feel/key **and which cymbal its
  hand is on**. That last column exists because a note about a cymbal is ambiguous three ways and
  the repairs differ: the ride's level, the crash's level, and a section on the hats where neither
  applies. It is drawn per SECTION against the song's ride preference, so nothing about the genre
  or the knobs predicts it.
- `-- --grid [genre]` prints, per voice, how often it lands on a bar line and how far its onsets
  sit from the song's own sixteenth grid (swing and tempo curve included). **A gesture written in
  TICKS scales with tempo**, so anything physical rather than musical (a strum spread, the kit's
  push/lay-back) belongs in milliseconds/samples; the suite asserts every voice stays on the grid.
- `-- --score tag:n[:genre][:vibe] [fromBar] [toBar]` prints the SCORE: every voice's onsets over a range of
  bars, at `bar.beat`, with their MIDI pitches and the section + chord each bar is on. The other
  two answer whole-song questions; this one reads a moment ("it goes wrong on the 48th beat").
  Double-tracking emits two takes a few ms apart, so adjacent near-identical rows are one note.

- `-- --stats [N]` is the only one that asks about a GENRE rather than a song: it sweeps N songs
  per genre (default 500) and prints how many distinct rhythm sections the genre can produce, how
  many forms, how hard each pair of voices agrees about where the beat is, and what shape every
  tune has. It is a DIAGNOSTIC — not in the section list, not in CI, not in blessing — because the
  questions it answers are only visible across hundreds of songs. **Run it before a change and
  after it, and diff.**

  **The kit has two counts and only one of them is a state.** `--stats` prints *planned* kits (the
  kick/snare/cymbal patterns the composer handed the bar loop) and *played* kits (the onsets that
  came out). The per-bar ghost roll and the fill handover sit between the two, so played varies
  even under a constant groove — a stochastic ghost is not a state. Planned is the number that
  measures groove variety. The same trap applies to anything else measured "as played": ask
  whether the variation is a decision or a die.

  **It records rather than re-derives, and that is load-bearing.** Every onset it counts was
  written down by the voice that played it (`Engine/PlanTrace.cs`, attached with
  `MusicGen.BeginPlan( tag, cfg, trace )` and null in every ordinary render). A sweep that walked
  the structure and re-sliced the patterns would be a second implementation of every precedence
  rule in the composer — which figure a bar plays, whether the bass reads the riff, whether a
  section sings a tune, how a sparse section thins its cymbal — and two implementations of that
  drift, at which point the tool lies with a straight face. `_compOrn` cannot be re-derived outside
  a render at all: it is rolled off the rhythm stream interleaved with that voice's own note draws.
  The cost is that a song genuinely composes, so the sweep runs at 8 kHz — every number is a tick
  or a count, so the rate is a straight multiplier on cost and reaches nothing else.

**The convergence rule governs any work on how the parts fit together.** The failure mode of a fix
here is the opposite of the defect: parts that ignore each other are bad, and **parts that all play
the same rhythm is worse**, and it will not read as a regression on any single listen. Same for
the tune — a wider vocabulary, overdone, makes every tune reach the same average. So the acceptance
rule is always **the distinctness numbers go up and the agreement numbers do not move much**, both
off `--stats`, before and after. Ska's comp-on-snare rate is the sharpest tell: if the skank starts
landing on the backbeat, something has overridden the genre.

**A suite check that costs a composed song is a budget decision, not a free assertion.** The
harness is render-bound and the structural checks are not, yet plan-only checks over hundreds of
songs still cost real time for assertions that render nothing. `MusicGen.DrawForm` is static and
takes its profile for exactly this reason. Prefer arithmetic over the tables; where a check
genuinely needs a composed song, one plan per song and never two (the second is re-testing
determinism, which its own section owns).

**`--tone` is the pitched half of `--audition`.** `dotnet run --project test/engine -c Release --
--tone [voice]` writes `~/tone.wav`, `.txt` and `.tsv`: nine instruments, each playing one short
figure once per candidate timbre, dry — no master bus, no reverb, no per-line normalize, and
double-tracking off, with ONE gain over the whole file so levels between lines still mean
something. Same doctrine as the kit's audition (no baseline: a default is only there as a candidate
in its own right), and the same voice filter, which is what makes a second round cheap.

A candidate is stated as an EDIT to the voice's real `Patch`, applied through
`MusicGen.AuditionPatch` on its way into the queue. That matters more than it looks: every voice
builds its patch inline, so the alternative is nine copies of nine patches in the harness drifting
away from the nine in the engine — and an approved line then lands as that same edit inside the
voice. The `.tsv` carries each line's start and length in SAMPLES, because anything that A/Bs two
candidates (a player page, a DFT pointed at one onset, ffmpeg cutting the lines apart) needs the
boundaries exactly and a printed `m:ss.s` is a rounding error per line.

**The `synth models` suite section asserts what listening cannot hear.** A delay-line string is
tuned by its own length, so every term inside the loop is part of the pitch — the fractional read,
the loop filter's phase delay, and the size of the ring buffer the read is clamped to. Get one
wrong and the instrument is not broken, it is a few cents off across its whole range, under a drive
stage and inside a chord. Three real bugs lived in exactly that gap (a buffer sized to the nominal
period, so the clamp truncated its fractional part; the loop filter's phase delay not subtracted;
then subtracted at DC instead of at the note's own frequency, which is 60 cents at the top of the
register and invisible at the bottom because the error scales with the correction). So the section
measures tuning across the register AND the damping range, and asserts the model's whole reason for
existing: that high partials decay faster than low ones, in both directions, since "the 8th partial
dies first" is also true of a patch that has no 8th partial.

**Measuring a decaying tone is where that check will mislead you.** A peak-picked DFT has one bin
of resolution, which is tens of cents at the bottom of the bass. Autocorrelation is worse and
quieter about it: the decay envelope makes later lags smaller and drags the correlation peak toward
shorter lags, so every note reads SHARP by an amount proportional to how fast it decays — which
looks exactly like a tuning bug that gets worse with damping. The suite instead correlates against
the expected frequency in two windows a known distance apart and reads the frequency off the
residual phase drift, which no envelope can bias. **Correlate against a GLOBAL time origin**: restart
the reference at each window's own t = 0 and the difference measures the note's whole accumulated
phase instead of its drift, which reads as a large constant error at every pitch. Validate an
estimator on a synthetic tone of known detuning before believing what it says about the engine.

**Balancing the mix is a measurement, not a guess.** `dotnet run --project test/engine -c Release
-- --levels` renders every genre with one voice soloed and prints its level in dB relative to that
genre's drums. It reads `MusicGen.RawLevels()` — **pre-master**, because the master bus
peak-normalizes, so a soloed voice measured at the OUTPUT tells you nothing (every solo comes back
at the same peak). Re-measure after changing what a part plays: the `*Balance` values and the
per-genre `Level` entries in `BassTone`/`RhythmGtrTone`/`KeysLevel`/`LeadLevel` are measured
numbers and they go stale when the part they were tuned for is replaced. The suite asserts the
outcome — comp under the kit, lead not dominating, bass present, and silence when every voice is
muted.

**A per-song nuance band outranks the preset it varies, and editing the preset is a silent no-op.**
The kit draws `_hatTone`/`_footTone`/`_kickTone`/the cymbals per song out of `KitNuance` bands
(`Compose.cs`), overriding the `HatTone.Default`-style presets field by field. So "the open hat
rings too long" is `KitNuance.OpenHatDurMin/Max`, not `HatTone.Default.openDur` — a change to the
latter compiles, reads correctly, and moves nothing a listener hears. **The digests are what catch
it**: treat an unmoved digest after an intended timbre edit as a failed edit.

**Equal RMS is not equal peak.** `--levels` prints RMS, and that is what the per-genre `Level`
entries are matched on, but a plucked string has a far sharper transient than a filtered saw, so at
the same RMS its peak is higher. The master bus peak-normalizes, so a higher crest factor pulls the
whole mix down and works the soft-clip harder, a mix change that does not show in the dB column.
Read both numbers the tool prints, not just the one it sorts by.

**`--levels` is one seed per genre, and a single seed varies about 4 dB around its target** (the
suite's own ceiling allows for exactly that). So the tool answers "did this change move the mix",
not "is this voice at 2.0 dB" — a sub-dB gap between two runs is a different song, not a level.
Act on a *mechanism* — a voice that now rings four times longer, a part that plays twice as often
— and size the fix by that mechanism.

**Re-measuring is not licence to edit the voice that came out wrong.** These are levels relative to
the drums, so rebuilding the kit restates every one of them without a melodic voice being touched.
If the kit moved, fix the kit; the whole-kit lever is `KitPresence`, not the per-voice balances.

`make test` is the other half: it boots the *published wasm* runtime under node and checks the
JS↔wasm boundary (generation, vibe round-trip, WAV output). `test/smoke.mjs` and `test/page.mjs`
need `web/_framework`; **the rest touch no wasm and run on a bare checkout**, because what they
check is a state machine rather than a sound:

- `test/queue.mjs` — the generation queue's claims (see `docs/playback.md`).
- `test/player.mjs` — the headless transport, with the engine, the AudioContext and the workers all
  injected. It checks the properties that make the thing embeddable and that a browser would not
  report: the queue invariant across a seek, N widgets sharing ONE worker pool, storage namespaced
  per instance, and `destroy()` actually letting go.
- `test/element.mjs` — `<skafinity-player>` against a hand-rolled stub DOM. **It has no CSS engine**,
  so it proves the element builds its tree, wires its events, derives a palette and tears down —
  and proves nothing whatever about layout, cascade or how any of it looks. The demo pages are the
  only way to see that, and a person has to look at them.
- `test/palette.mjs` — the palette derivation, with the factors READ OUT of
  `Code/UI/SkafinityTheme.cs` rather than hardcoded. Two files implementing one colour rule is the
  classic silent fork; change either side and this fails.

`make test` cross-checks every export `engine.js` calls against the bundle, so a missing re-stage
fails there rather than in a browser. It is NOT evidence that a new export shipped unless something
actually calls it; the hand-written assertions only cover exports someone remembered to test.

**The AOT publish's cost is native codegen** (the emcc compile and link, `wasm-opt`, the Mono AOT
pass, the trimmer). Not worth chasing: `rm -rf $(PUBROOT)` in `all` (the AOT cache is in `obj/`),
the framework assemblies' AOT (skipped when unchanged), and `WasmNativeDebugSymbols=false` (slower,
not faster). Brotli/gzip pre-compression is off (`CompressionEnabled=false` in the csproj — see the
comment there). **`make dev` is the inner loop** — identical composition — and a full `make` is
what you owe `web/_framework` before committing it. The render digests do NOT cover build flags:
they run on the engine-only harness, so a flag change is proved by `make test` and a listen, never
by a hash.

**What can be built on a dev host.** `make` does a full AOT publish and stages `web/_framework`,
then `make test` exercises the real JS↔wasm boundary. It needs the `wasm-tools` workload
(`dotnet workload install wasm-tools`) and a modern node — the node bundled in the emscripten pack
is too old for the ESM `dotnet.js` and fails identically against a known-good bundle, so don't read
that failure as a broken build.

The Makefile resolves both toolchains itself, falling back to the shared
`~/.local/share/toolchains/` copies (`dotnet10/`, the last `node*/`) when the host has neither on
PATH. Override with `make test NODE=/path/to/node`.
