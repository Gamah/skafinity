# s&box

The s&box-only half of the library: `SkafinityPlayer`, the console commands, the Razor board,
and what the whitelist and the static usings do to `Code/Engine/` on a build that cannot be run here.

**The s&box side cannot.** There is no engine install here, so `Code/SkafinityPlayer.cs` and
`Code/UI/` are verified by review and grep only. When changing engine internals, check what
they actually reference — today that is just `MusicGen.{Config, Channels, GenerateSamples,
BeginPlan, Explain, WavFromSamples}` plus all of `VibeCodec` and `SeedCodec`. Keep that surface
stable and the
uncompilable target stays safe.

**`Code/SkafinityCommands.cs` is how the s&box side gets tried at all.** It cannot be built here,
so the editor is the only place it runs, and the two things most worth trying there were the two
that needed code written first: the board **ships no launcher** (`skafinity_panel`), and the
accent is a static a game sets at startup (`skafinity_theme #hex`, `clear` to go neutral). The
**`skafinity_spawn` is what makes any of that testable at all**: it builds a player + its own
`ScreenPanel` + the board on a `NotSaved` / `NetworkMode.Never` GameObject, so the library can be
tried in a scene that has nothing wired up — and `skafinity_panel` calls it when there is no board,
so one command works from cold. It never makes a SECOND of anything: an existing board (a previous
rig or the game's own UI) is what it hands back, and an existing player is what the board drives.
That is the rule to keep — a debug command that quietly duplicates the game's own UI over the top
of it is worse than one that does nothing. Shape copied from rotaliate-client's `LocalMusicSystem`,
which builds the same three components for real. The
rest drive the seed (`_seed _next _prev _genre _reroll _save`) and read it back — `skafinity_status`
for the player's state, including whether `skafinity.config.json` actually mounted, which nothing
else would ever say; `skafinity_explain` for the composer's decisions, i.e. the harness's `--seed`
read-out from inside the game. Adding a public entry point for a diagnostic is worth it: the
alternative on this target is guessing by ear, and there is no other way in.

**What the s&box side CAN be checked for mechanically is drift against the engine's own
defaults, and that is the failure this target actually has.** `SkafinityPlayer`'s `[Property]`
knobs are a second copy of a `MusicGen.Config` default — the inspector value wins for every song
that has no vibe — so a knob retuned in `Config` leaves the game playing the old number while the
web plays the new one, silently and with nothing to notice it. It had happened to the whole kit
(hats at 0.22 against a rebuilt, velocity-reading kit whose balance is measured in
`skafinity.config.json`), to `LeadGtrDrive` (3.6 under a knob whose floor is 5), and to
`PanAmount`. A `[Range]` drifts the same way and costs the inspector its reach — `Genre` was
capped at 1 with six genres shipping. So: **a player property that isn't equal to its `Config`
default is this host disagreeing with the shipped song, and it has to say why** — `SampleRate`
is the one that legitimately does. Diff the two lists after any `Config` retune; it is a grep,
and it is the only check this target gets.

**The panel's palette is runtime, not SCSS.** A consuming game vendors this library and must not
patch the vendored copy, so a compile-time `$accent` could never be its colour. `SkafinityTheme`
derives the whole palette from one `Accent` (unset = neutral gray/black) and the `.razor` binds
it as inline `style=` values — the pattern rotaliate/gambit's `WallTheme` already uses, and the
same factors, so a game passing its wall accent in gets the board it has elsewhere. The split
that keeps it working: **the razor sets fills and themed text, the stylesheet owns every border**,
because a `:hover` rule in a stylesheet cannot be relied on to beat an inline `background-color`.
That is why hover feedback is a border rather than a fill, and why the accent must be folded into
`BuildHash` — inline styles only re-render when the panel rebuilds.

**s&box compiles `Engine/` against an API WHITELIST, and that is a second way the shared source
can fail on a build we cannot run.** `(int[])a.Clone()` — the obvious way to copy an array — is
`SB1000: … is not allowed when whitelist is enabled` in the game and compiles perfectly here and
in the wasm build. `MusicGen.CopyOf` is the spelled-out replacement.

**The list is a public source file, and it is per-MEMBER** [SOURCE, read 2026-08-03]:
`sbox-public/engine/Sandbox.Access/Rules/Types.cs` allows `"System.Array*"` and then denies
`"!System.Private.CoreLib/System.Array.Clone*"` on the very next line — a leading `!` is a
blacklist entry that `AccessRules.IsInWhitelist` checks *before* the whitelist, so it wins. There
are only seven such entries in the whole ruleset. So `Array.Sort`, `Array.Empty` and `Array.Copy`
are all allowed and all fine to use; the rule is not "avoid `System.Array`", and guessing which
member is blocked from the shape of the error is how you'd get that wrong. The list changes
without notice — re-read the file, don't trust this paragraph, after an engine update.

Two things generalise past the one member. **"It compiles here" is not evidence about the s&box
target at all** — not for the whitelist, not for the `GlobalGameNamespace` ambiguity below. And
when a convenience method on a BCL type is the only reason to reach for it, prefer the loop; the
engine is small, hot, and already written that way.

**Be sparing with `using static` in `Engine/`.** The s&box build adds a project-wide
`GlobalGameNamespace` static using, so importing a collision-prone bare name (`Rest`,
`Approach`, …) risks an ambiguity that only shows up in a build we cannot run here. `Osc` is
imported that way because `Midi`/`StereoGains` are distinctive; `Harmony` is qualified
explicitly because its members are not.

---

## The board

**`sbox-library/Skafinity/Code/SkafinityPlayer.cs`.** The s&box playback driver (`SoundStream`, infinite `tag:n`, look-ahead, crossfade). Web equivalent is `web/app.js`; the s&box-only bits are not used on the web.

**`sbox-library/Skafinity/Code/UI/SkafinityMusicPanel.razor` (`.scss`).** Optional drop-in Razor `PanelComponent` — finds a `SkafinityPlayer` and draws the whole transport as in-game UI. **Drawn against `<skafinity-player>` as its design**, so it is the same product: prev/play/next with a scrubbable seek bar, the seed box with this-song/this-station copy, a genre dropdown with a Random entry, reroll, shuffle, the per-instrument vibe mixer behind a TINKER button, and a playlist that jumps and exports per row. s&box-only; not in the web build.

**`sbox-library/Skafinity/Code/UI/SkafinitySlider.cs`.** The board's slider, built and painted from C# because **a stock `Sandbox.UI` control cannot be drawn in this project.** `SliderControl` is built and takes the mouse, but every panel inside it sits at zero height: the base addon's stylesheet does not reach this UI, and neither a rule nor an inline style can cross into another component's insides to size them instead. Not slider-specific — a stock `SwitchControl` is equally invisible, and terryball's own settings screen, copied in whole, does not draw its sliders here either. **So do not reach for a stock `Sandbox.UI` component in this panel; it will lay out, accept input, and draw nothing, with no error anywhere.** Tracked in [Gamah/sbox-public#6](https://github.com/Gamah/sbox-public/issues/6).

**`sbox-library/Skafinity/Code/UI/SkafinityBoard.cs`.** The board's **presentation rules** with no widget toolkit in them — every user-visible string, the m:ss and percent formatting, the playlist row's state word, and the vibe field → grid layout. Framework-free on purpose: the web keeps its own copy today, and the file is written so it can move under `Engine/` the day the widget asks the wasm for it instead. What is NOT shared is layout — Razor and the DOM lay out differently enough that a common row description would be the worse of both.

**`sbox-library/Skafinity/Code/UI/SkafinityTheme.cs`.** The panel's palette, derived at RUNTIME from one `Accent` colour so a consuming game can retint a *vendored* copy without editing it. Unset = neutral gray/black.
