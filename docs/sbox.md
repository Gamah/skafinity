# s&box

The s&box-only half of the library: `SkafinityPlayer`, the console commands, the painted board,
and what the whitelist and the static usings do to `Code/Engine/` on a build that cannot be run here.

**Keep the engine surface the s&box side uses stable.** That surface is `MusicGen.{Config, Channels,
GenerateSamples, BeginPlan, WavFromSamples}`, the plan's `Explain`, plus `VibeCodec` and
`SeedCodec`. When changing engine internals,
grep `Code/SkafinityPlayer.cs`, `Code/SkafinityCommands.cs` and `Code/UI/` for what they reference.

**`Code/SkafinityCommands.cs` is how the s&box side gets tried at all.** The board ships no launcher
(`skafinity_panel` opens it), and the accent is a static a game sets at startup (`skafinity_theme
#hex`, `clear` to go neutral). `skafinity_spawn` builds a player, its own `ScreenPanel` and the board
on a `NotSaved` / `NetworkMode.Never` GameObject, so the library can be tried in a scene that has
nothing wired up; `skafinity_panel` calls it when there is no board, so one command works from cold,
and `skafinity_despawn` removes only what it built. It never makes a SECOND of anything: an existing
board (a previous rig or the game's own UI) is what it hands back, and an existing player is what
the board drives. A debug command that quietly duplicates the game's own UI over the top of it is
worse than one that does nothing. The rest drive the seed (`_seed _next _prev _genre _reroll
_station _shuffle _pause _save`) and read it back: `skafinity_status` for the player's state,
including whether `skafinity.config.json` mounted, which nothing else reports; `skafinity_explain`
for the composer's decisions, the harness's `--seed` read-out from inside the game. A public entry
point for a diagnostic is worth adding: on this target the alternative is guessing by ear.

**What the s&box side CAN be checked for mechanically is drift against the engine's own
defaults.** `SkafinityPlayer`'s `[Property]` knobs are a second copy of a `MusicGen.Config` default
— the inspector value wins for every song that has no vibe — so a knob retuned in `Config` leaves
the game playing the old number while the web plays the new one, with nothing to notice it. A
`[Range]` drifts the same way and costs the inspector its reach (`Genre` must span every genre). So:
**a player property that isn't equal to its `Config` default is this host disagreeing with the
shipped song, and it has to say why** — `SampleRate` is the one that legitimately does. Diff the two
lists after any `Config` retune; it is a grep, and it is the only check this target gets.

**The board's palette is runtime.** A consuming game vendors this library and must not patch the
vendored copy, so a compile-time colour could never be its own. `SkafinityTheme` derives the whole
palette from one `Accent` (unset = neutral gray/black) and the board reads it every frame it draws.
Fills and text are themed; borders are neutral white alphas, so hover feedback is a border.

**s&box compiles `Engine/` against an API WHITELIST, and that is a second way the shared source
can fail on a build we cannot run.** `(int[])a.Clone()` — the obvious way to copy an array — is
`SB1000: … is not allowed when whitelist is enabled` in the game and compiles here and in the wasm
build. `MusicGen.CopyOf` is the spelled-out replacement.

**The list is a public source file, and it is per-MEMBER** [SOURCE, read 2026-12-10]:
`sbox-public/engine/Sandbox.Compiling/Compiler/Access/Rules/Types.cs` allows `"System.Array*"` and then denies
`"!System.Private.CoreLib/System.Array.Clone*"` on the very next line — a leading `!` is a
blacklist entry that `AccessRules.IsInWhitelist` checks *before* the whitelist, so it wins. So
`Array.Sort`, `Array.Empty` and `Array.Copy` are all allowed; the rule is not "avoid
`System.Array`", and guessing which member is blocked from the shape of the error gets that wrong.
The list changes without notice — re-read the file, don't trust this paragraph, after an engine
update.

Two things generalise past the one member. **"It compiles here" is not evidence about the s&box
target at all** — not for the whitelist, not for the `GlobalGameNamespace` ambiguity below. And
when a convenience method on a BCL type is the only reason to reach for it, prefer the loop; the
engine is small, hot, and already written that way.

**Be sparing with `using static` in `Engine/`.** The s&box build adds a project-wide
`GlobalGameNamespace` static using, so importing a collision-prone bare name (`Rest`, `Approach`,
…) risks an ambiguity that only shows up in a build we cannot run here. `Osc` is imported that way
because `Midi`/`StereoGains` are distinctive; `Harmony` is qualified explicitly because its members
are not.

---

## The board

`SkafinityPlayer.cs` is the s&box playback driver: `SoundStream`, the infinite `tag:n` timeline,
look-ahead and crossfade. Its web counterpart is `web/player.js`.

**It schedules renders as the web does** (`docs/playback.md`): the song wanted next started alone
while nothing is audible, a soft restart keeping renders in flight, and a song that lands late
starting when it lands. It renders them differently: one song at a time, nearest first, as the
plan, then `RenderThreads` windows of `RenderPitchedRange`, then `FinishStereo`, each its own job.
The workers are s&box's own pool (`ProcessorCount − 2` threads, shared with the game) [SOURCE:
`Sandbox.Engine/Systems/Threads/WorkerThread.cs`, read 2026-12-10], and the whitelist has no
`Task.Run` or `Thread`, so there is no other way off the main thread. Short jobs matter there: the
worker context logs a warning for a job past 1000 ms, and a hotload or shutdown waits up to a second
for the workers to stop before going ahead without them. A job cannot be stopped, so an abandoned
render runs until it lands.

`UI/SkafinityMusicPanel.cs` is an optional drop-in `PanelComponent` that finds a `SkafinityPlayer`
and draws the whole transport as in-game UI. It is drawn against `<skafinity-player>` as its design,
so it is the same product: prev/play/next with a scrubbable seek bar, the seed box with
this-song/this-station copy, a genre picker with a Random entry, reroll, shuffle, the per-instrument
vibe mixer behind a TINKER button, and a playlist that jumps and exports per row.

**The board has no markup, no stylesheet and no stock `Sandbox.UI` control.** A library's panels
are not reached by the base addon's stylesheet, so a stock control (`SliderControl`, `TextEntry`,
`DropDown`, a tooltip) lays out, takes input and draws nothing, with no error anywhere; and a
library `.scss` is not shipped to a client that joins a game. So every panel is built in C# with its
`Style` set in code, and draws itself with the engine's `Painter` (`UI/Paint/`, namespace
`Skafinity.Paint`). The engine still does layout and hit-testing.

What the painted layer is built around:

- **Drawing contributes nothing to layout.** A widget whose size follows its content measures it
  (`Look.Measure`) in `Sync`, which the board calls on every painted panel each frame, and writes
  the size into its `Style`. A text rect narrower than its text ellipsises; one shorter than a line
  box draws nothing.
- **Layout pixels, not device pixels.** `PaintPanel.OnDraw` scales the painter by `ScaleToScreen`
  so a `Paint` override works in the unit its `Style` is written in. Text is laid out at device
  scale regardless [SOURCE], so it goes through `PaintPanel.DrawText`.
- **The tree is built once and reads state as it draws**, so there is no `BuildHash`. Only the knob
  grid is rebuilt, when the genre it lays out changes, and never while a press is held inside it:
  a click is a press and a release on the same panel, and a rebuild between them swallows it.
- **Typed input is the engine's focus route** [SOURCE: `Panel.Input.cs`, `InputEventQueue.cs`]. A
  `PaintTextBox` accepts focus; the input queue hands the focused panel characters, keys, and on
  Ctrl+V the OS clipboard through `OnPaste`. Ctrl+C asks `GetClipboardValue`. Game code has no
  other clipboard read, so the board has copy buttons and no paste button.
- **`PaintChoice` is a row of buttons when they fit and a dropdown when they do not.** It takes its
  row's slack and never sizes itself from its mode, so its width cannot flip the mode it draws in.
  The open list and the tooltips are drawn by `PaintOverlay`, the board's last child.
- **Only the board claims the pointer, and only while open.** The engine shows the cursor, and
  takes mouselook away, while any visible panel has `PointerEvents.All`.

`UI/SkafinityBoard.cs` holds the board's presentation rules with no widget toolkit in them: every
user-visible string, the m:ss formatting, the playlist row's state word, and the vibe
field → grid layout. The web keeps its own copy of these rules. The file stays free of `Sandbox.*`
so it can move under `Engine/` without a rewrite. Layout is not shared: the painted board and the DOM lay out
differently enough that a common row description would be the worse of both.

`UI/SkafinityTheme.cs` is the panel's palette, derived at runtime from one `Accent` colour so a
consuming game can retint a vendored copy without editing it.
