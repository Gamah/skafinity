# Playback — the web transport

How `web/player.js` turns rendered songs into continuous audio: the queue, the look-ahead
workers, crossfades and the two restart paths.

## Audio scheduling

`web/player.js` is a class, not a page, so more than one copy of it can exist: `<skafinity-player>`
(`docs/embedding.md`) is built on it. Anything that reaches for the document, the URL or an
un-namespaced storage key belongs above it, not in it, and `test/player.mjs` asserts exactly that.

- `engine.js`'s `generateSong(seed, cfg)` renders **one full song** (stereo), intro through ending
  (the form is `SongForm`, `docs/composition.md`). PCM stays in wasm memory and comes back as a
  MemoryView that is valid only synchronously, so it is copied into two `Float32Array`s at once.
- Each song becomes an `AudioBuffer` that **plays once** (`LOOPS_PER_SONG` = 1, `src.loop = false`),
  then **equal-power crossfades** into the pre-rendered next song on the timeline. The PCM is
  **copied into it in time-budgeted slices** (`_onRender`), because one whole-song
  `copyToChannel` stalls the host page at every song boundary. While it copies, the claim is
  already released and `landing` is what keeps the index from re-rendering.
- **Look-ahead:** `AHEAD_COUNT` songs are kept pre-rendered by a pool of **Web Workers**, each its
  own runtime instance, so a render never janks the UI. **While nothing is audible none of it is
  dispatched** (`_takeJob`): the song wanted next is the only work, so it has the machine to itself,
  and the look-ahead starts when it lands.
- **A song that lands after it was due starts when it lands**, fading up from silence (`pump`).
  `position()` and every crossfade are arithmetic on the start time, so a start in the past puts
  them all that far into the song while Web Audio plays it from the top.
- **A render reports its progress** while it runs: the engine calls `GenerateSamples`' progress
  callback per bar of the plan and through the room, `wasm/Exports.cs` hands it to a
  `[JSImport]`, and the worker posts each fraction straight on, because `postMessage` does not
  wait for the worker's own event loop. The pool keeps a `progress` message off the path that
  frees a slot; the player emits it as `render` and puts it on each timeline row.
- `n` is persisted in the namespaced store so playback resumes.

**A song is CLAIMED before it is rendered, and dropping the claim is what dropping the work means.**
`web/queue.js` holds the one rule the scheduler cannot get wrong: `claimed === queued ∪ in-flight`.
A claim is released only when a render lands, so any code path that discards queued work has to
release its claims with it (`dropQueued`) — a claim with no queue entry and no worker behind it is
permanent, and `want()` will then refuse that index forever. The timeline is walked in order, so one
stranded index stops playback for the rest of the session rather than skipping a song. That is why
the queue is a DOM-free object with its own node test (`test/queue.mjs`, in `make test`): everything
else in the scheduler needs a browser, and this does not. The same asymmetry applies to workers —
`seekTo` terminates only renders that fall outside the cache window (a Prev/Next is still rendering
songs the timeline wants, and a terminate costs a runtime reboot), while `startSequence` abandons
everything. **A player with nothing to play takes a slot from look-ahead** (`preemptFor`): another
player's first, then its own, a song behind the one asked for before the render with the least
done; otherwise the song asked for waits behind the others and lands last. And `activeNodes` is what is still *playing*: a finished source removes itself in
`onended`, because it holds its `AudioBuffer` — a whole song's PCM — for as long as the list does.

Browsers require a user gesture before audio — `AudioContext.resume()` is gated on the play
button.

**There are two restart paths and picking the wrong one is silent.** `startSequence` is the HARD
one — it drops the PCM cache, the frozen-vibe ledger and every in-flight render, because the cfg
behind every index may have changed. `seekTo` is the SOFT one: it keeps all of that and only
re-schedules. Web Audio nodes cannot be rewound, so a pause, a resume and a scrub inside a song are
all "tear the nodes down and start the same buffer at an offset" — i.e. all SOFT. A resume routed
through the hard path still *works*, which is why it is worth naming: it just answers ▶ with a
re-render of a song already in memory. What decides is `dirty`, set by the knob/genre/seed paths
when they cannot restart because nothing is playing, and cleared by `startSequence`.

`position()` is arithmetic on the audio clock (`ctx.currentTime - startTime + offset`), not
something the engine is asked for, and `duration` is 0 until the song is rendered — an unknown
length is reported as unknown rather than assumed, because songs differ in length.

**A fade UP FROM SILENCE is not a crossfade, and must not borrow its length** (`START_FADE` against
`CROSSFADE`; `SkafinityPlayer` keeps the same split). A crossfade is long because two songs have to
trade places without either being heard to stop; nothing is being traded at the start of a session.
A multi-second linear ramp crushes a drum kit's STRIKE and lets the RING arrive at full level, so
every cymbal in the opening bars sounds as if it was hit before the song started. A cymbal ringing
at the start is therefore a host fade, not the engine: the engine's own render (`--render`) starts
on a clean attack, which shows in the first few milliseconds and not in a block envelope.
