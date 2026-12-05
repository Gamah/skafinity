# Playback — the web transport

How `web/player.js` turns rendered songs into continuous audio: the queue, the look-ahead
workers, crossfades and the two restart paths.

## Audio scheduling (replaces s&box SoundStream)

`web/player.js` keeps the controller's model over Web Audio. **It is a class, not a page** — the
transport was pulled out of `app.js` so a second copy of it can exist, which is what
`<skafinity-player>` (`web/skafinity-element.js`, see `docs/embedding.md`) is built on and what the
toy page itself now consumes. Anything that reaches for the document, the URL or an un-namespaced
storage key belongs above it, not in it, and `test/player.mjs` asserts exactly that.

- `engine.js`'s `generateSong(seed, cfg)` renders **one full structured song** (stereo) —
  intro → chorus → verse(0) → chorus → verse(1) → chorus → ending (see `BuildStructure` in
  `MusicGen.cs`). PCM stays in wasm memory and comes back as a MemoryView the worker copies
  into two `Float32Array`s (valid only synchronously — copy immediately).
- JS wraps each song in an `AudioBuffer`. Because the song has an intro/ending it **plays
  once** (`LoopsPerSong` = 1, `src.loop = false`), then **equal-power crossfades** into the
  pre-rendered next song (seed `tag:(n+1)`).
- **Look-ahead:** keep `AheadCount` songs pre-rendered in a **Web Worker** (its own runtime
  instance) so a render never janks the UI.
- Persist `n` in `localStorage` so playback resumes.

**A song is CLAIMED before it is rendered, and dropping the claim is what dropping the work means.**
`web/queue.js` holds the one rule the scheduler cannot get wrong: `claimed === queued ∪ in-flight`.
A claim is released only when a render lands, so any code path that discards queued work has to
release its claims with it (`dropQueued`) — a claim with no queue entry and no worker behind it is
permanent, and `want()` will then refuse that index forever. The timeline is walked in order, so one
stranded index stops playback for the rest of the session rather than skipping a song. That is why
the queue is a DOM-free object with its own node test (`test/queue.mjs`, in `make test`) instead of
two collections inline in the scheduler: everything else in it needs a browser, and this does
not. The same asymmetry applies to workers — `seekTo` terminates only renders that fall outside the
cache window (a Prev/Next is still rendering songs the timeline wants, and a terminate costs a
runtime reboot), while `startSequence` abandons everything. And `activeNodes` is what is still
*playing*: a finished source removes itself in `onended`, because it holds its `AudioBuffer` — a
whole song's PCM — for as long as the list does.

Browsers require a user gesture before audio — `AudioContext.resume()` is gated on the play
button.

**There are two restart paths and picking the wrong one is silent.** `startSequence` is the HARD
one — it drops the PCM cache, the frozen-vibe ledger and every in-flight render, because the cfg
behind every index may have changed. `seekTo` is the SOFT one: it keeps all of that and only
re-schedules. Web Audio nodes cannot be rewound, so a pause, a resume and a scrub inside a song are
all "tear the nodes down and start the same buffer at an offset" — i.e. all SOFT. A resume routed
through the hard path still *works*, which is why it is worth naming: it just answers ▶ with a
several-second re-render of a song already in memory and a playlist full of progress bars. What
decides is `dirty`, set by the knob/genre/seed paths when they cannot restart because nothing is
playing, and cleared by `startSequence`.

`position()` is arithmetic on the audio clock (`ctx.currentTime - startTime + offset`), not
something the engine is asked for, and `duration` is 0 until the song is rendered — an unknown
length is reported as unknown rather than assumed, because songs differ in length.

**A fade UP FROM SILENCE is not a crossfade, and must not borrow its length.** A crossfade is long
because two songs have to trade places without either being heard to stop; nothing is being traded
at the start of a session. `SkafinityPlayer` used one number for both, and what a multi-second linear
ramp does to a drum kit is specific rather than merely quiet: it crushes the STRIKE and lets the RING
arrive at full level a second later, so every cymbal in the opening bars sounds like it was hit
before the song started. That is the diagnosis for "the song starts with a cymbal already ringing" —
and the tell that it is a HOST bug rather than an engine one is that the engine's own render of the
same seed starts on a clean attack (check it with `--render` and look at the first few milliseconds,
not at a block envelope, which cannot tell an attack from a mid-decay start).

