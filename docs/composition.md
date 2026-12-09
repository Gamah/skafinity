# Composition

How a song is written: the rhythmic unit, the tune, the arranger that fits the parts together, and
the section state they all read.

## Patterns — the rhythmic unit (`Engine/Pattern.cs`)

**A rhythmic figure owns its own length.** `Pattern { LengthTicks, cells }` free-runs against the
bar line. That one mechanism covers a 1-bar loop, a 2-bar call-and-response (the ska horns, the
rock riff), a 4-bar phrase whose last bar varies (the punk and busy-ska bass), and a 3-eighth
hemiola that does *not* divide the bar (the cadential regrouping).

`Slice(from, to, anchor, feel)` is the only way to read one:

- **anchor** — the section's first tick, so a multi-bar figure restarts with the section rather
  than with wherever the song happens to be.
- **feel** — the section's half/double-time multiplier. Half time is a pattern rate, not a tempo:
  the grid is untouched and the song's length does not change.

There is deliberately **no displace argument**. A figure that pushes into the next bar says so in
its cells — the ska skank's stab on the "and of 4", the Charleston, the horn answer — which is one
gesture at a phrase seam.

Cell values are the *voice's* vocabulary, not the pattern's: bass cells are semitone offsets plus
`Harmony.Rest`/`Approach`, comp cells are `CompFigure.Ring/Stab/Mute/Tone(i)`, drum cells are hit
vs `Ghost`/`Open`. A `Hit` carries `SpanTicks` (ticks to the pattern's next onset — the legato
length) and `Vel`.

**The thirty-second is available to every genre and every voice, and nothing gates it.**
`Pattern.ThirtySeconds` sits beside `Sixteenths`; at `TicksPerBeat = 48` a 32nd is exactly 6
ticks. It is ordinary ornament vocabulary in every genre (a roll, a drag, a grace note, a
chicken-pickin' lick, a gospel run), not a metal feature. It is not gated on tempo: a player hammers
on, pulls off, sweeps and buzzes so a fast passage costs the hand less than its note count, and
"how fast a genre is" is a different question from "how fine it may play".

**What keeps it playable is the gesture, not a limit.** 32nds are authored as *bursts* — a handful
of notes accelerating out of a coarser line and resolving into the next beat. A bar of unbroken
32nds is the thing to avoid, as an authoring judgement rather than an engine rule. **An ornament
replaces a note rather than joining it** — a figure that adds four notes to a bar is louder as well
as busier, and the comp is the bed. A fill's `Pickup` shape flurries its last beat at 32nds,
`RenderShredPhrase` breaks its sixteenth run into flurries, and every genre's chordal table has one
figure carrying the gesture in its own idiom. `Expression.cs` is a different axis — a bend or
vibrato is continuous pitch across one note, not a rhythmic position — so the two are additive.

**A doubling bass stops at the sixteenth.** Under a riff finer than that, `RenderBassFromRiff`
plays the `Ring` accents only — four low notes to a beat is mud, and a bassist under a tremolo riff
plays the chord statements.

---


## The tune (`Engine/Melody.cs`)

**A song is a melody, not a backing track.** Every genre draws two tunes per song, off their own
streams (`{tag}:tune:{genre}:chorus` / `:verse`), and a section sings its tune rather than inventing
a line:

- A tune is a `Pattern` whose cell values are **scale degrees relative to the key's tonic**, not to
  the current chord — that is what lets the line keep its shape while the harmony moves under it.
  `RenderTune` resolves a degree to the nearest chord tone **on the strong beats only**; snapping
  every note would rewrite the tune chord by chord.
- `Melody.Draw` writes **call and answer**: the answering phrase repeats the call's rhythm exactly
  and lands the line. The rhythm is drawn before the pitches for that reason — a fresh random phrase
  never sounds composed however good its notes are. Two of those pairs make a period (below).
- The chorus tune is the hook: **identical every chorus**. Verses get their own, sparser tune.
  `TuneFor(section)` returns null where a section is not a place for one — a solo is where the
  genre's `LeadStyle` grammar improvises, an intro is a build-in, the ending has resolved.
- The genre's hand shows in ornament, not in a different melody: country punctuates the tune with
  double-stops, metal runs between its notes. **Ornament means occasional, and it means
  underneath.** `EmitDoubleStop` puts the third *below* the melody, dry (a fretting hand bends one
  string) and shorter, at `DoubleStopChance`. A second voice that fires on every note is not an
  ornament, it is the instrument.

The ska skank is one comp style among six, not the model for the others — the chordal voice is the
bed under the tune in every genre. Ska is the one genre whose comp changes figure with energy
(`GenreProfile.LoudComp`): its chorus skank doubles some chops on the sixteenth.

**A tune is a period, built from call/answer pairs.** `Melody.Draw` writes four phrases: an
**antecedent** (call, answer) that leaves the line open, and a **consequent** (call, answer) that
closes it.

- **The half cadence is what makes the consequent necessary.** The antecedent lands on a chord tone
  that is *not* the tonic (`Melody.HalfCadence` — the fifth mostly, the third otherwise). Resolve it
  home and the period becomes two short tunes end to end.
- **A new rhythm enters a tune at the consequent's call or nowhere.** An answer repeats its own
  call's rhythm, so `Melody.PeriodShape` is the entire variation budget: `Parallel` restates the
  call and varies only how it is answered, `Varied` keeps its rhythm and sings a fresh contour,
  `Contrasting` brings a phrase of its own. **The weights are authored, not measured** (there is no
  melodic corpus here), and they are not per genre. They split on phrase length: at `MinPhraseBars`
  only `Contrasting` puts a second rhythm into a tune, so `Melody.ShortShapeWeights` leans a
  floor-length tune toward `Contrasting` without forbidding a parallel period.
- **A parallel period varies only how it answers, so the answer has to actually vary.** The
  consequent's `AnswerOp` is drawn without replacement against the antecedent's (by zeroing a
  weight, so it stays one draw and the stream does not shift). The same operator over the same call
  is the same phrase but for its last note.
- **The tune is a whole number of harmonic cycles, capped at 8 bars.** A tune's statements must land
  over the chords they were drawn against, and two cycles do, bar for bar — so punk and pop
  (`ChordBars` 1 × a four-chord progression) double a 4-bar cycle into an 8-bar period. Eight is the
  ceiling because a section is eight bars, and a tune longer than its section never finishes.
- **A phrase is at least two bars** (`Melody.MinPhraseBars`), so a tune shorter than four of them is
  a plain call and answer. Four one-bar "phrases" is a tune restating itself every bar.

**A verse is sparser than its chorus without a mechanism of its own** — `move` (1 for the chorus,
0.8 for the verse) leans the length draw toward the long end, which is what the `LongFrom` split in
`Melody.Lengths` is for.

**A section shorter than the tune sings the tune's end, not its beginning.** `RenderTune` pulls the
anchor back by the difference, so the section's last bar lands on the tune's resolution rather than
cutting the call off before its answer.

**A tune's rhythm is built beat by beat, and the accumulator must re-anchor.** The note lengths are
a weighted menu (16th, 8th, dotted 8th, quarter, dotted quarter, half — all exact at
`TicksPerBeat = 48`). Run as a free `t += len` accumulator, a dotted eighth or a sixteenth shifts
every remaining note of the phrase by a non-beat amount, permanently — the line rotates against the
bar. The rule is the one a player reads off a stave: **inside a beat you may only play what fits the
rest of it**, so a dotted eighth is followed by a sixteenth and the next beat starts on the beat.
Notes still land on the "and" and on sixteenths; they cannot drift. `--grid` cannot catch a drifting
line, because a drifting line is still on the tick grid.

**The contour is not a random walk; three things keep it from being one.** **Post-skip reversal**
(a melody that leaps comes back, which is what makes a leap read as a gesture), the **melodic arch**
(phrases rise then fall on average), and **tessitura**, a pull toward the middle of the range. The
centre pull is what keeps a tune off the range ends; reflection at the boundary is only a backstop
that stops a line parking there. They are different jobs — one decides where the line lives, the
other what happens when it reaches an edge anyway.

**The genre's tune vocabulary is `GenreProfile.Tune`, and every number in it is authored**, not
measured: note lengths, how often it rests, how often it leaps, how it answers its own call. A rest
is an **omitted onset** rather than a cell: the previous note's span grows and `RenderTune`'s
two-beat cap turns the remainder into silence. A `Melody.Rest` cell would be read as a degree and
sung.

**A range and an ambitus are two bounds.** `Melody.DegreeMin/DegreeMax` (`-2..9`) is the ambitus —
how far a whole tune reaches. `Melody.PhraseSpan` (eight degrees, an octave) is drawn per phrase as
a window around the note that phrase opens on; inside a phrase the walk reflects off the window and
the tessitura pull centres on it. A tune's wider reach comes from its phrases sitting in different
registers rather than from any one of them wandering. Both numbers are authored; published pop
figures (range on a rolling two-bar window) justify the shape, not the values. The window is a
ceiling on the tail, not a re-centring — the arch and the centre pull already hold the average well
inside the ambitus.

**The window bounds where a line wanders, not where it may be put** — `Answer` transposes a call
bodily (`SequenceUp2` takes it up two degrees) and reflects off the ambitus, because folding a
sequence back into its call's window would flatten the one gesture whose point is that it goes
somewhere else. The window is drawn around the opening note, so `Opens`' weighting toward the tonic
and the fifth survives.

**Two genres landing on a similar tune at one seed is a feature.** The genre is in the tune's
streams so that they are not *reliably* identical, and it is in no other stream: the song stream
carries none, so "the same song, in another genre" — same key, same kit, same pan — still works.
There is deliberately no suite check that two genres differ; `--stats` reports the collision rate.

**A register is a number of octaves, and only ever that.** `ScaleMidi` and `VoicedTone` treat their
base as **the tonic** and add the scale offset on top, so a base of `_rootMidi + 31` does not raise
a part by a fifth — it spells that part **in the key a fifth up**, which disagrees with the band
about one note of the scale. Every voice takes its base through **`Register(octaves)`** so a
non-octave base cannot be written at all. Transposing an actual *pitch* by an octave
(`ChordRoot(c) + 12`) is a different thing and is fine — the scale is already spelled by then.

The registers: rhythm guitar `Register(1)` (metal `Register(0)`), skank and keys `Register(2)`, the
sung lead `Register(3)`. Three octaves for the lead because a full comp voicing over `Register(2)`
reaches about `+31`, so a melody at two octaves sings inside it and no amount of gain brings it out.
Metal's shred ranges far wider than a tune and its comp sits at the root, so `Register(2)` clears
it; punk's unison is the riff an octave over the guitar, so it is `Register(2)` by definition.
Register is quantised: if a part is too high, narrow what it plays (a melody's degree range) rather
than reaching for a base between two octaves.

The lead's level target is **+2 dB over the genre's drums**, not level with them (`LeadLevel`).

**A melody resolves to what the chord sounds, not to what its degrees say.** `ChordDegrees` is
diatonic; the sounding chord is not, because `VoicedTone` forces the fourth and the fifth perfect.
On the one degree of every scale whose diatonic fourth is augmented the two disagree by a semitone.
`NearestChordTone` chooses *which* chord tone in degree space; `NearestSoundingTone(midi, chord,
tick)` then puts the note on the pitch that is actually playing, preserving the octave. Because
`ChordMidis` is tick-aware, the melody follows a suspension to its resolution too. The one strong
beat it must not touch is the horn answer's deliberate step off the chord tone
(`RenderSungPhrase`) — that dissonance is the gesture.

**A player bends to a note, not by an interval.** The string lands on the next tone of the scale,
which is a whole step in some places and a semitone in others, so a fixed-depth bend lands off the
key on every degree whose step is the other size — worst on a held bend. `Harmony.BendSemis(scale,
pc, depth)` picks the note; `Expression.BendDepth` stays the instrument's *preference* — how far the
hand reaches. For the same reason a bend is **mostly released**: a held one replaces the composed
note, and the tune's pitch was chosen against its chord.

**How often is a weighting, never a floor.** A flat per-note chance cannot say *where* a player
bends. `MusicGen.BendBias(spanTicks, phraseU)` multiplies note length by phrase position, read over
each **half** of the phrase: call and answer land twice, so the end of the call is as much a landing
as the end of the answer. Every voice that can bend passes it.

**Not every lead that routes to `"LEAD GTR"` is a guitar.** `Expr` picks that case for everything
that is not the ska horn section, so pop's plucky synth lands there by elimination — and a synth
does not bend a string. Pop's vibe knob is labelled `GLIDE`, not `BENDINESS`. Check the genre's own
row in `VibeCodec` before adding a gesture to that case's `_ =>` default.

---

## One authority arranges the section (`Engine/Arrange.cs`)

A `Skeleton` per section, on the sixteenth grid, **derived and never drawn**: the accent grid comes
off the groove's kick and snare and the genre's measured accent weights, plus the phrase seams, the
tune's occupancy, and an occupancy layer that fills in as each part is placed — bass first (its job
is to agree with the kick), then the comp (which can see the bass and the tune), then the keys. That
order is the design; arranging voices independently against a fixed grid gives every voice the same
answer.

**The authored figures are seed material, not a ceiling.** Drop an onset that fights what is there,
add one on an accented free cell, displace one by a cell, recombine a bar from another figure in
the same genre's table, or quote. **Every mutation stays inside the genre's allowed `CellClass`** —
it is what keeps ska's skank offbeat by rule and punk's downstrokes on the beat, and the reason the
arranger cannot simply write onsets wherever the accent grid is loud. A genre's identity is where it
plays; its arrangement is which of those places it uses this time.

**The chorus is arranged once and cached as the song's part**; every later chorus replays that
line. It does not quote the table. **The loud figure is arranged too**, against `LoudCompRole` where
a genre sets one and `CompRole` otherwise.

**The voices are not clients of the skeleton.** The arranger replaces the section's figures with
arranged versions of themselves and every voice goes on slicing the figure it was handed. Putting
the arranger's rules in six renderers would let all six disagree about what the section is. For the
same reason `_riffOnsets` stays: the bass must read the *played* comp line, which differs from the
planned one once the per-bar precedence (hemiola, then loud, then the flourish) has run.

**An arranged figure still has to ascend.** `Pattern` computes each onset's span from the next
onset, so one out-of-order tick gives a negative span clamped to 1 — every note in that figure
becomes a one-tick blip, silently. `Recombine` must not map a two-bar source's second bar back onto
its first. The suite checks ordering over the kit's patterns as well as the band's.

**Who writes first is a per-song draw, and the sign of the kick's `Complement` is the whole
difference.** Seams, metre and the tune do not need the kit, which is what makes both orderings one
mechanism: a **leading** kit arranges against those three and the band then answers its accents; a
**following** kit arranges last, against what the band actually took. `Score` reads `Complement` as
a push *away*, which is right for every melodic voice and for a leading kick. A following kick lands
*with* the riff, so `MusicGen.KickRole()` negates it. `--stats` reports cohesion split by which mode
the song drew; one mutation a section cannot move a whole-song percentage much, so the difference
does not show there.

**Energy reaches what the kit plays through `KitBias`, which shifts weight between drop and add
without changing what the draw costs** — a quiet section is likelier to lose an onset and a loud one
to gain one, and `DrumBusy`/`DrumTone` feed that decision rather than multiplying its output. A
quiet section **in normal time** thins to the spine alone (`KitSpineFrom`); half time is excluded
because it is already a pattern rate, and thinning twice would leave a hole. Every `Breakdown` in
every form is half time, so this fires on the intro — one threshold away from being unreachable,
which is why the suite asserts that it fires at all.

**Count arranged states by content, not by figure identity.** Every arranged figure is a fresh
object whether or not it differs, so `--stats` hashes content.

---

## Sections carry state (`Engine/Structure.cs`, `SongForm`)

Each genre has its own form. A `Part` carries `Energy`, `Feel`, `TempoMul`, `KeyShift`, `Hemiola`
and `BarBeats`, and `RenderSection` publishes them as `_energy`/`_feel`/`_keyShift` before rendering
a bar.

**There is no `Displace` field.** A constant per-section tick offset shifts late where real
syncopation anticipates, moves the chords but not the bass (a flam on every chord), and never
re-converges. `Hemiola` is the metric device instead — a figure whose length does not divide the bar
genuinely drifts and comes back.

- **`Feel` is the rhythm section's pattern rate, and the tune is exempt from it.** Half and double
  time are a contrast *between* the band and the melody — the kit and the comp change gear while
  the vocal holds its ground, which is what makes a double-time chorus lift instead of sounding
  like the tape sped up. `RenderTune` slices at the nominal rate whatever the section says; every
  other voice (comp, keys, bass, horns, kit) reads `_feel`. A form that only changes feel on a
  section with no tune (`MusicGen.SectionSingsTune`) is not using the mechanism — the suite checks
  that some genre does.
- **Voices read the state; they never ask "am I in a verse?"** Density and level come from
  `NoteGain(vel)` = the cell's velocity × `EnergyGain(depth)`. Do not scale a patch's `Amp` by
  hand — route it through `NoteGain`.
- **The metric accent is a drums thing, and `NoteGain` takes no tick so that it stays one.** The
  genre's `AccentDown`/`AccentBack`/`AccentOff` were measured off drum-hit velocities. A melody on
  the eighth grid alternates on-beat and off-beat continuously, so a metric accent on it is a
  drummer's dynamic worn by a singer. `KitGain(tick, vel, depth)` is the only door out of
  `MetricGain`, and a pitched voice cannot open it.
- `BarBeats` is the anomalous-measure hook (a 2/4 bar inside a 4/4 section). Bars are laid out per
  section before anything renders, so a short bar is a length, not a special case. **No form uses
  one**: dropping a beat out of a bar under a melody reads as the song jumping to a downbeat early,
  because the tune is a phrase and the beat comes out of the middle of it. A short bar needs a tune
  that knows the bar is short. The engine test asserts the mechanism (`SectionTicks` honours the
  beat counts), not that some form uses it. Sections are multiples of 4 bars, the ending included —
  a 2-bar ending breaks the hypermeasure exactly where a clean landing is wanted.
- **Fills are planned per section, in ticks, not "the last beat of the bar".** Length is a weighted
  draw (a beat ≈ 55% … two bars ≈ 5%) and the ≥1-bar options are gated to boundaries that earn them
  (into a chorus, out of a breakdown). The kit stops where the fill starts; the melodic voices play
  through it, the way a band does.
- **A fill is a shape, a density and a set of dynamics.** **Shape** (`FillShape` — a ramp that
  empties and accelerates, a roll, a pickup that waits and then flurries, a gesture that is three
  hits and air; weighted per genre, and a fill longer than a bar takes a ramp or a roll whatever it
  drew, because the kit has handed over and nothing else is keeping the time). **Density**
  (`GenreProfile.FillHits`, in hits per bar across the whole kit, against a measured rock fill's
  13.2; the per-cell occupancy grid is eighths at 1.0 with sixteenth ornament at 0.62, from the
  dataset's histogram, and a target becomes chances by a **water-fill rather than a scale** — the
  beats reach certainty first and what a busier drummer adds is ornament). The grid sits on the
  **counted** beat (`GenreProfile.FillPulse`): ska's engine tempo is the double-time reading, so
  its counted beat is two engine beats, and its fills would otherwise run in 32nds. **Dynamics**: it goes
  through `NoteGain` like every other voice. `FillCells` fixes the per-beat draw count across all
  three grids so the TRIPLET knob cannot change how much of the stream a fill spends.
- **Short songs are the point.** This is a game, not a record: the toy streams endlessly while
  somebody plays, so the song boundary is where the variety arrives — more songs is more keys,
  tempos, grooves and tunes, and less decoded PCM held by the web player. Published genre averages
  (punk ~2:46, pop 3:00–3:30, country 3:13–4:00, thrash ~5:00) put every genre here well under its
  own figure **deliberately**. So the drawn details shorten — a dropped optional section, a cut
  final verse — and the verse is one fixed length. The only detail that lengthens is the repeated
  final chorus, kept because it is idiomatic and rare for this reason. Should length grow,
  `{ 8, 16 }` is the musically correct verse set (12 is the blues form; a 4-bar verse is not a
  verse).
- **A genre's form is a family, and the song's form is drawn once into `_form`.**
  `GenreProfile.Forms` holds 2 authored variants per genre with weights; `MusicGen.DrawForm` picks
  one and draws the details over it (verse length, whether each optional section appears, whether
  the key lift happens, a repeated final chorus, a truncated last verse). Authored variants are
  what keeps them all punk — **randomising a form is the wrong fix**: a form is genre identity, and
  punk with a 16-bar solo is not punk. **Everything reads `_form`**, the diagnostics included —
  re-deriving it from the genre gives `--score` and `--grid` the bar ruler of a different song.
  **A doubled final chorus is a repeated section, never a longer one**, because every chorus must
  agree about its length; and a truncated verse still lands on a multiple of four. The suite asserts
  that over drawn forms.
- **Figures are drawn per section, not per song — the groove included.** A chorus plays the song's
  own figure (`_songComp` / `_songKeys` / `_songBass` — the song's identity, and every chorus must
  agree); other sections draw their own off a stream keyed by section type, so a verse contrasts
  while both verses still match.
- **Comp notes do not ring to the next onset.** `CompLen(span, ring)` caps a chord at two beats and
  a stab at an eighth, so a figure with uneven gaps does not produce an uneven note every bar.
- **Render order is a feature.** Where the bass follows the riff (`RiffBassChance` — metal's pedal
  vs doubling, punk's unison), the chordal voice renders first and the bass reads `_riffOnsets`.
  Both real metal-bass modes are relational, so no table can express them.

---
