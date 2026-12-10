# Genres and the mix

What makes a genre a genre (`Engine/GenreProfile.cs`), how harmony and the kit are drawn from it,
and the house-mix config that sets the baseline balance outside the seed.

## Genre character vs. knobs (`Engine/GenreProfile.cs`)

**The era lean is the 90s and 00s.** A genre is one music *at a moment*, and every genre here is a
broad umbrella that gets tuned to some era whether or not anyone chooses one. **When a genre or a
split has a real choice of era, take the 90s/00s one**, so the roster reads as one radio station
rather than a compilation across decades. It is a lean, not a law — some genres ARE their era
(two-tone is 1979, roots reggae the 70s) — and it applies to retunes as much as to new genres.
Every genre's profile comment block names its era; a genre added or retuned without one is not
finished.

**Genre 0 is `Ska-Punk`, and "Ska" is deliberately not taken.** Genre 0 is the third wave —
straight, fast, a skank that climbs into the chorus — and calling it the umbrella would block
two-tone or a first-wave/rocksteady genre from being added under an honest name. The seed's genre
is an INDEX, so the display name is display-only and renaming one breaks no seed; the C# identifiers
match it (`VibeCodec.SkaPunk()`, `Harmony.SkaPunk*`, `CompFigure.SkaPunk`/`SkaPunkLoud`,
`DrumGroove.SkaPunk`, `SongForm.SkaPunk`). The repo stays *skafinity*: the toy is still a ska toy.

Not everything per-genre is a *preference*. Some things a genre simply **is**, and exposing them as
knobs lets a reroll produce nonsense (a global swing slider could hand metal a 40% shuffle).
`GenreProfile` holds that kind of value and draws it per song from the seed.

It carries the **swing chance** and swing band, the **shuffle chance** (a 2:1 triplet shuffle is a
different feel, not a wider band — widening country's band to reach it would only make its ordinary
songs sloppy), the **tempo band and uptempo band** and `FastChance`, `ChordBars` (2 bars/chord, or 1
for punk/pop so the four-chord loop *is* the hypermeasure), the ride-vs-hats lean, whether the lead
is the ska horn or a guitar, **what the chordal voice becomes when a section is loud**
(`LoudComp`), and **which tables the genre draws from for everything else**: harmony (scales +
weights, progressions, voicings), the `Form` (its section map), the `CompFigures`/`KeysFigures` its
chordal voices play, its `Grooves`, its `BassPatterns`, its `LeadStyle`, its accent weights, how
busy and how shaped its drum fills are (`FillHits`/`FillShapes`), and its `Mix`.
`Harmony` is just the tables — read `GenreProfile.For(g).Progressions`.

**Swing is a decision before it is a depth.** `SwingChance` says whether a song swings at all and
the band says how deep it swings *given that it does*; a genre that never swings declares 0 and
needs no band. One band alone cannot express "straight", because its floor would be a swing too
shallow to hear. **The uptempo roll halves the CHANCE, never the depth**: scaling the depth pushes
the shallow end of the band under audibility exactly where the eighth is already shortest. A song
either swings at a depth its genre means or it does not swing.

**Tempo and swing are not independent, because they are not independent in the music.** The slow
end of a lineage shuffles and the fast end goes straight — first-wave ska (110–135, out of the
American R&B shuffle) against 2 Tone and the third wave (fast, straight, punk-sharpened); slow
reggae swings its hats and fast reggae does not. That is why the uptempo roll suppresses swing, and
it is also the trap: **a genre's tempo band and its swing chance together pick an ERA**, so changing
one without the other describes two different musics at once.

**A genre may change technique when a section gets loud** (`LoudComp` + `LoudCompFigures`, gated on
`LoudFrom` against the section's energy). This is a genre's DYNAMIC, not a second genre: same voice,
same chord, a different gesture or figure. Ska stays on `Skank` and switches to
`CompFigure.SkaPunkLoud`, which doubles some offbeat chops on the sixteenth. A driven guitar is not
the answer there: ska's 7th and 9th voicings cluster into a grind through distortion.
**The threshold is on energy, not on section type** — a genre wanting a loud bridge gives the bridge
energy rather than naming it here — and the loud figure is drawn ONCE PER SONG, because the loud
sections are the choruses and every chorus must agree. The hemiola still outranks it: that is a
metric device, and metre beats timbre.

**If you find yourself writing `if (_genre == …)` in a voice, the answer almost certainly belongs in
the profile's table instead** — the exception is timbre (below).

**The line the table draws:** it holds what the *composer* reads — harmony, tempo, feel, form,
figures, grooves, accents. Per-voice **timbre** stays next to the voice that renders it, because
that is the sound of one instrument rather than the identity of a genre: `BassTone()` in
`Bass.cs` (register/osc/sustain/filter), `RhythmGtrTone()` in `Guitar.cs`, `KeysDriveFor()` in
`Keys.cs`, the lead's per-genre distortion in `Lead.cs`, the expression propensities in
`Expression.cs`. Don't drag those in, and don't push a rhythm out.

**A voicing is a list of degree offsets, so turning it into NOTES is not `ScaleMidi(base, root +
offset)`.** That spelling is diatonic, which is right for the third, sixth, seventh and ninth
(major-or-minor by position IS diatonic harmony) and wrong for the fourth and the fifth. Every
seven-note scale has one degree whose diatonic fifth is **diminished** and one whose fourth is
**augmented**, so on those degrees a `Power` chord spells as a bare tritone and a `Sus4` as a root
with a flat five, with no third present to explain either; distortion makes it far worse. A
guitarist frets the same power-chord shape on every degree. `Harmony.VoicedTone` forces the fourth
and the fifth perfect and leaves everything else diatonic, and **every voice that SOUNDS a chord
goes through it** — `ChordMidis(baseMidi, chord, tick)` / `ChordToneMidi` /
`VoicedMidis(baseMidi, rootDegree, voicing)`. `ChordDegrees` is the MELODIC view (what tones a line
may land on); a chordal voice calling `ScaleMidi` over it is spelling its chords wrong. The engine
test asserts the invariant over every genre × scale × voicing × progression degree, and separately
asserts that the diatonic spelling really does break somewhere — otherwise the first check is
vacuous.

**Nothing may root a chord on the one degree whose fifth is a tritone.** Forcing the fifth perfect
there imports a pitch from **outside the scale**, so the chord arrives consonant, confident and in
another key — worse than the tritone — and `NearestSoundingTone` then snaps the tune onto it.
**The progression tables are roman numerals wearing degree numbers**: a row commented `I–IV–vi–V`
is that in the genre's home mode and something else in the mode beside it — lydian's degree 3 is the
♯4, not the 4th; major's degree 6 is the leading tone, not the ♭VII; aeolian's degree 1 is the ♮2,
not the ♭II. So the changes go through `Harmony.PlayableProgressions(scale, progs)` as they are
drawn, which moves each root back two degrees until its fifth is perfect.

**The substitute is the chord CONTAINING the degree it replaces**, and that holds for every scale
this engine draws: lydian's ♯4 is II's third, dorian's ♮6 is the major IV's, phrygian's 5th is
♭III's, major's leading tone is V's. A mode's characteristic note lives in a chord, and rooting a
chord on it is the mistake. So **a mode is a TRANSFORMATION of the progression table, not a filter
over it**: one table reads as a different playable loop under each of a genre's scales, and
per-mode tables would be more work and less variety. A row is dropped only where the move makes two
adjacent chords the same where the written row changed chord, or where it lands on an earlier row's
substitution. Adding a scale or a progression means re-reading the note above `Harmony.Rootable`;
the engine test asserts that no drawn chord sits on an unrootable degree, that the substitute
contains the degree it replaces, and that no substitution turns a changing loop into a pedal.

**A driven guitar does not play thirds.** Distortion is a non-linearity, so it generates sum and
difference tones between everything fed into it; a root and a fifth are a simple enough ratio to
survive that and a third is not, which is why guitarists play power chords through a driven amp and
full triads through a clean one. `DrivenVoicing()` in `Guitar.cs` drops the voicing's third
(`Harmony.Third`) once the effective drive passes `DirtyChord`; country's clean strum never reaches
it, punk and metal always do. **The song's `_voicing` is untouched** — every chordal voice must
still agree what the chord IS — this drops a note on the way out of ONE voice, so the keys keep the
third and the band still states the quality. Guitar on the fifths, keyboard on the colour.

**A suspension is a delayed third, not a chord quality — so it has to land.** `Sus4` and `Sus2` put
the fourth or the second where the third belongs, and the song's `_voicing` is drawn ONCE, so an
unresolved suspended voicing means no chordal voice states a third for the whole song, and an ear
with nothing to resolve to hears that ambiguity as dissonance. `Harmony.SuspendedVoice(voicing)`
names the voice that owes a third — **a voicing is suspended exactly when it REPLACES the third,
never when it omits it (`Power`) or colours it (`Sixth`, `Add9`)** — and `MusicGen.VoicingAt(tick)`
hands the chordal voices the resolved spelling over the back half of each chord's span. Four things
this rests on:

- **The resolve point is a TICK, not a bar.** `_susResolveTick` is half way through the current
  chord, whatever `ChordBars` is. A sus that only resolved on a bar line could never resolve in a
  genre where the chord *is* a bar.
- **The chord is re-articulated, not switched under a ringing note.** `ChordSegments(tick, ticks)`
  splits a held note at the resolution, because a suspension that resolves silently is not *heard*
  to resolve. It matters most for pop's pad, which sounds one chord a bar. The guitar and the keys
  read it; ska's skank and horns don't, because every ska voicing states its third.
- **The voice-leading table is not recomputed.** Resolving moves one voice a step inside the
  inversion the song already chose; rebuilding `_vlShift` for the resolved spelling would make the
  landing a jump.
- **The guitar and the keys divide the same way as ever.** Driven, the guitar plays the suspension
  whole and then drops the note it resolves to, so a rock sus4 lands as a power chord while the keys
  state the quality. The ending is always the resolved spelling.

The engine test asserts the classification, and that some genre actually draws a suspension so the
check is not vacuous.

**A chord change must not move the whole comp in parallel.** Built upward from its degree, a
chord's register is wherever that degree falls, so the same shape slides with no common tone.
`Harmony.PlanVoiceLeading` decides it once per song and `ChordMidis`/`ChordToneMidi` apply it — so
**every chordal voice inverts the same way** and the guitar and the keys agree on the inversion as
much as on the chord.

**It is two decisions and they compose: a ROTATION and an octave.** Octave-shifting alone leaves
voice *i* permanently on the *i*th offset of the voicing, so every voice still moves by the root's
interval. Rotation is what produces a common tone: voice *i* plays offset `(i + Rot[c]) mod n`, so
the voice that was on the fifth can take the next chord's root and simply not move. The two are
solved in sequence rather than jointly (jointly the state is a rotation plus an octave per voice and
stops being cheap): the rotation pass costs a voice's move as the interval folded into a tritone,
and the octave pass then answers that concretely, per voice.

**The array index is therefore a VOICE, not a voicing slot.** Anything that needs to know what a
pitch *is* — the driven guitar dropping the third — asks `ChordOffsets` for the offsets in the same
order rather than indexing `_voicing` alongside the pitches. For the same reason the country strum
spreads its pick **by pitch, not by array order**.

Two things it deliberately does not do: the **bass is not voice-led** (it plays roots, and an
inverted root is a different chord), and no voice is reassigned *within* a rotation, so a stepwise
root move still moves the shape a step — a guitarist barring the same shape. A progression is a
**cycle**, so the last chord back to the first is a change like any other, and both passes close
the loop; walking it greedily either parks every leap on that seam or oscillates. Ties go toward
root position — the octave nearer it, and rotation 0 — so the comp cannot walk itself out of
register over a few laps.

**The ending is led too.** `Harmony.LeadToward` picks the `EndingChord`'s inversion against what was
actually sounding (`_endingPrev`, read at the last tick of the previous bar so it is past any
suspension's landing), inside the same one octave every other change gets. The genre's own voicing
and register still choose the chord; a cadence is a change, and the ritard is not cover for a jump.

When adding per-genre behaviour, ask which side it falls on: a listener's taste (a knob) or the
genre's identity (`GenreProfile`). Getting it wrong is only obvious once shuffle is on.

**Tempo follows the same rule.** The band, the uptempo band and `FastChance` (how often a song takes
the uptempo band) are the genre's; `DrawBpm` draws from the band and nothing rides on top of it.

**A tempo band is anchored on records, and an anchor is worthless until its COUNT is decided.**
Every genre's profile records the tracks its band was set against; a reported bpm never says which
pulse it counted. The engine's skank fires once per beat, so genre 0 counts the double-time reading
and every ska tempo has to be converted (see the comment on genre 0). Every groove in genres 1–5
puts the snare on beats 2 and 4, so for those the engine's bpm is the ordinary backbeat count; pop's
half-time groove halves the pulse without touching the tempo. **Prefer a source that states its own
count over one that reports a number** — a backing track labelled at 50/90/100/105% has to be at the
pulse a player counts, and its arithmetic only closes at one reading. Published per-genre bpm tables
corroborate an anchor and never set a band on their own, because they average in every era and
subgenre. A genre whose anchors are ambiguous keeps the band it has and says so.

**The kit is arranged, so the groove tables are SEED MATERIAL and not what ships.** A section draws
its own groove and its kick and snare go through the same `Arrange` every other voice does. The
measured placements are why the tables look the way they do; the bar a listener hears is a mutation
of one. What bounds it is the **spine** (`DrumGroove.SpineOf`), a LAW rather than a per-groove list
of protected ticks: every struck snare, and **every kick on a beat**. **The cymbal is not arranged at
all** — it is the pulse, so it is preserved by construction. The accent weights are untouched and
remain measured.

**A kick on the beat is the pulse; a kick off it is the push, and only the push arranges.** The law
is read **both ways**: an onset on a beat may not be dropped or moved, *and* one may not be added or
displaced onto a beat. A groove's identity is partly where it does NOT play — the one drop IS the
hole on beat 1. The one route deliberately left open is `Recombine`, which substitutes a whole bar
of another groove from the *same genre's table*: vocabulary, not erosion. The suite asserts that an
arranged kick never loses a pulse, against the groove the SECTION drew. **Suspect PLACEMENT before
level when a part feels weaker and the mix did not change.**

**The grooves and the accent weights are measured off Google Magenta's Groove MIDI Dataset**, whose
every file is played to a metronome at a stated tempo and carries per-hit velocity. **One pass
answers two questions and they must not be confused** — VELOCITY is the accent weight
(`GenreProfile`'s accent block) and OCCUPANCY is the placement (`DrumGroove`'s header, and
`GenreProfile.FillHits` for how busy a fill is). Both blocks record the method precisely enough to
redo it, because **neither the dataset nor the tool that read it is in this repo and neither may
become a dependency**: what lands is derived numbers and a citation.

**The sample sizes are wildly uneven** (rock settles rock; country is an indication), so a thin row
says so. **Metal is not in the dataset**; its flat accents and its fill density are design calls and
are labelled as such. `FootOccupancy` in `Groove.cs` is the measured hi-hat pedal distribution under
a ride: 2 and 4 are its peaks, not its only hits. **This repo's comments state measurements, so a
sentence in that register is read as one; if it was not measured, say which it is** — the way
metal's `FillHits` does.

**A measurement is not a spelling.** The cymbal analysis is reduced to three laws (see
`CymbalBands`) and spent on thirteen components: seven filtered-noise bands whose ring times fall as
1/√f, one low beating pair, splash and wash. The rest of the kit is two or three sines and some
filtered noise, and a voice built to a far higher fidelity standard does not sit in that mix at any
level — a fidelity mismatch is not a level problem. **Uniform-decay noise reads as a hi-hat,
resolvable partials read as a church bell**, and per-band decay is the property between them.

**No tonal component survives in a cymbal at any level**, including a low beating pair kept as two
real sines: it reads as a tone sitting inside every cymbal. Where the bottom is wanted, the band set
reaches down and carries it as noise. `--cymbal` + `tools/spectool` is how to check: a healthy
cymbal here resolves NO sustained partials, which is also what the reference recordings measure.

**Two things about a ride are the PATTERN, not the voice.** Eight even strokes a bar separated only
by accent weight is a wall however good each stroke is (a drummer's "and" is a much lighter stroke —
`RideStroke`); and a stroke train ACCUMULATES unevenly, because ring time falls with frequency, so
the low ring runs away and reads as a drone. A flat level cut takes the attack down with the drone.
A stroke landing on a ringing cymbal excites it AND damps it, because the stick is on the metal, so
it is a shorter decay for as long as the cymbal is being played (`CymbalBands.RestrikeTau`).
**Suspect the pattern before the timbre.**

**A long-ringing voice is synthesised once and stamped, not rendered per hit.** A 2.5-second ring
struck eight times a bar overlaps itself twenty deep, so per-hit rendering pays for all of it.
Synthesise the object once per song into a lo/hi pair (split at 2.5 kHz, so a soft stroke can be
DARKER and not merely quieter) and add it per hit. Round robins are cheap at this complexity, so the
repeat-tell is cheap to break.

**A measured ring length is a cymbal in a ROOM, not a cymbal in this mix.** A crash lands at every
phrase end and section start here, and at that density the measured ring never clears before the
next one. `CrashRingScale` keeps that departure as one explicit number rather than a quietly
re-fitted constant, so the law stays legible and the mix decision stays a mix decision.

**A cymbal built on τ=k/√f always darkens as it rings; a hi-hat never does.** The hat is one
high-passed noise with one decay; the ride's low bands outlive its high ones by construction. Two
levers do different jobs: `RingTau`'s `knee` stops the low tail dominating, and the strike bump is
where the energy sits in the first place. **The bow's bump is a mix decision, not the
measurement** — a real ride sits ~1.2 kHz, darker than the hat and exactly where the guitars are, so
it sits at 4200 Hz instead. **Moving a voice OUT of a crowded band beats turning it down**, and the
two are easy to confuse because both make it less annoying.

**A ride and a crash differ by their tail, not by their spectrum** — their band weights are nearly
identical and look correct. A voice whose balance is a crash's and whose tail is much longer IS a
crash that will not stop, and reads as one wherever the arrangement is sparse. `RingTau`'s `knee` is
the in-model lever — it shortens the tail below a corner without touching the stick attack — and
the ride and the bright crash both carry one. **Compare a voice against its own family before reaching for
its level.**

**Measure a voice's dominance as LEVEL-IN-ITS-BAND plus DUTY CYCLE, never as whole-mix RMS.** RMS
is owned by the low end and says nothing about a broadband voice sitting on top. Band-limit to where
the voice lives (>2.5 kHz for a cymbal in a ska arrangement) and take two readings: level over the
rest of the mix ("is it too loud") and the fraction of time it holds that band within 12 dB of its
own peak ("does it ever stop"). Take both before touching a constant.

**A level set by ear against one balance cannot see the other one.** "Can I hear it?" and "is it now
the loudest thing in its band?" are both real questions, and ear-tuning one answers neither of the
other.

**`--cymbal [dir]` writes one dry hit per cymbal for `tools/spectool` to re-measure**, and a
spectrum fitted to a measurement is not fitted until the RESULT has been measured the same way.
**`--render tag:n[:genre][:vibe] [path]`** writes a whole song as a WAV — the mix as it ships,
master bus and all — and is the way to answer "is this voice too strong" without a browser.

**When something reads as too dense, suspect the tempo before you thin a part** — the genre's own
band first. Adding a gate is almost always the wrong repair: it makes a genre's identity out of a
number that belongs to the song.

**No two genres may share more than one progression — or more than one scale.** Overlapping tables
make genres sound alike, so the engine test asserts the cap on each; adding an entry means checking
it against the other five. The same rule is asserted structurally for bass patterns and grooves: no
two genres may share the object at all.

**Weights are real weights.** `rng.PickWeighted(table, weights)` separates "how likely" from "how
many entries" (and from the overlap cap) and costs exactly one value out of the stream.

**Every genre pulls the same number of values out of the song stream.** The lead-instrument pick,
the organ-bubble roll and the horn-section roll happen for *all* genres even though only ska reads
them, and `ForceInstrument` overrides the result without removing the draw. A knob decides *what*
plays, never *how many* values the composer pulls — otherwise setting one quietly rewrites the rest
of the song. `PickWeighted` is one draw whatever the weights say, and `PickOrNull` takes its draw
even for a genre whose table is `null` (pop has no second chordal voice; it still pays for the
slot).

The wire is ONE GLOBAL GRID: every voice in every genre, whether or not this genre plays it — see
the `VibeCodec` header and `docs/seed-format.md`. A vibe is therefore the same length in every
genre and is always longer than the genre's own knob count, so never assert a relationship between
the two. A genre chooses which cells it SHOWS; it never chooses what a cell means.

---


## House-mix config (runtime, NOT in the seed)

The peak-balance / kit-presence values that shape the *baseline mix* (`KickBalance`, `TomBalance`,
… `KitPresence`) are `MusicGen.Config` fields, but they are deliberately **not** vibe knobs:
they don't ride in the shareable seed and don't appear as sliders. They live in
`VibeCodec.AdvancedFields` — a separate registry, kept out of `Fields()` and out of the wire
format. Membership in `AdvancedFields` *is* the "config value, not a vibe slider" marker.

One JSON file tunes them for **both** targets without a rebuild:

- **Canonical:** `sbox-library/Skafinity/skafinity.config.json`, an `{ "advanced": { Name: value } }`
  map whose keys match the `Config` field names 1:1.
- **s&box:** `SkafinityPlayer` reads it (`FileSystem.Mounted`) in `OnStart` and overlays it in
  `BuildConfig` via `VibeCodec.ApplyAdvanced`.
- **Web:** `make` copies it to `web/config.json`; `web/app.js` fetches it at startup and overlays
  it onto the base cfg (the JS mirror of `ApplyAdvanced`, over the same field list).

To add a baseline-mix knob: add the `Config` field, add a row to `VibeCodec.AdvancedFields`, add
it to `Cfg.To`/`From` (+ bump `Cfg.Size`), and add a key to the JSON. To make something a *vibe*
knob instead, put it in a genre grid / `GlobalFields` (see above), not here.

**`RideBalance` is separate from `HatBalance`** because they are not one instrument to mix: a hat
is short, high and continuous, a ride rings. **When a voice is built as a variant of another one,
it inherits that one's bus by accident rather than by decision** — give it its own.

**`MasterLoudness` is the output level, set after everything else.** The master brings every song
to it (gated RMS, dBFS) and a lookahead limiter holds the peaks under `MasterPeak` (`Limiter.cs`),
so the level a listener hears does not depend on how spiky the song is. Raising it is louder and
more limited; this is the knob to turn when the music sits too quiet or too loud against other
audio on the same device.

**`GenreMix` is the one that is not a level.** Each genre carries its own mix profile
(`GenreProfile.Mix`: reverb, width, and low/mid/high trims — metal dry and mid-scooped, pop wide
and bright, country dry and centred), and `GenreMix` says how far that profile is taken: 1 = as
designed, 0 = every genre through one neutral mix, 2 = exaggerated. The SHAPE lives in the profile
because it is character; only the amount is house config. Voices apply it through `MixTrim(trim)` —
`_drumLowMul`/`_drumHighMul`/`_midMul` carry it for the kit and the body of the mix.

**The room is a send, not an insert on the mix.** Every voice writes through a `Bus` carrying its
own send level (`Master.cs`): the instrument's amount, scaled by its ROOM knob (column 4 of the vibe
grid, so it rolls with the vibe), the genre's `Mix.Reverb` and the house `MasterReverb`. The bass
and the kick never send, because low end in a room is mud. The room itself (`Reverb.cs`, a feedback
delay network) is drawn per song by `DrawRoom` (decay, brightness, pre-delay, size) and returns into
the mix before the master clipper.

**Double-tracking width has a ceiling, and it is not every voice's friend.** `WidthDetune` is
bounded at 20 cents: a few cents between two takes reads as two performances, tens of cents reads
as out of tune, and this is house config with no listener-facing undo. `Detune` (the unison spread
INSIDE one patch) is a half-spread applied symmetrically, so a 3-voice patch spans double it, and
double-tracking stacks on top of that. **The keys are not double-tracked** (`mono: true` in
`EmitKeys`): they already sound a whole voicing of held, detuned unisons at once. A part worth
doubling is one line or a strum, not a stack of held thirds. Dropping or adding a take moves a
voice's level (~2.5 dB), so its balance is re-measured with `--levels` in the same change — a
timbre fix must not smuggle a mix change in with it.

---
