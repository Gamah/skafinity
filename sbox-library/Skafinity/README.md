# Skafinity — procedural music for s&box

A self-contained **s&box code library** that streams an endless, deterministic song
(**ska-punk, rock, country, metal, punk or pop**) composed and synthesised from a short shareable
seed. There are no audio assets; the music is rendered in code and played over a `SoundStream`.
The same engine runs the web toy at [skafinity](https://github.com/Gamah/skafinity).

Two pieces:

- **`SkafinityPlayer`**, a `Component` you drop on a `GameObject`. It renders and streams the music
  (optionally onto a named mixer channel) and exposes the knob set. This is all you need.
- **`SkafinityMusicPanel`**, an optional `PanelComponent` that finds a `SkafinityPlayer` and
  draws the whole transport as in-game UI: the same board as the web widget.

## Install

s&box has no library system: Skafinity is compiled as part of your game. Copy `Code/`, less
`Skafinity.csproj`, into your game's code folder as `Skafinity/`, and `skafinity.config.json` into its `Assets/`:

```
<your-project>/
  Assets/
    skafinity.config.json   # the house mix, read at runtime (see below)
  Code/
    Skafinity/
      Engine/               # the composer and synthesiser; framework-free. MusicGen.cs is the entry point
      SkafinityPlayer.cs    # the component: streaming, look-ahead, crossfade, export
      SkafinityCommands.cs  # console commands (see below)
      UI/
        SkafinityMusicPanel.cs  # the optional board
        SkafinityBoard.cs       # its wording and formatting (no s&box types)
        SkafinityTheme.cs       # its palette, derived from one accent colour
        Paint/                  # the board's painted widgets
```

The player, the board and the theme are in the `Skafinity` namespace; the board's widgets are in
`Skafinity.Paint`, so nothing of the board's lands in a namespace your game imports.

## The player

Add a **`SkafinityPlayer`** to a GameObject; with `AutoPlay` on it starts by itself. It
plays on the `"Music"` mixer, heard at the listener as the engine's own music is; set `MixerName`
for another, and empty is the default mixer.

```csharp
var music = gameObject.Components.Get<SkafinityPlayer>();

// A shareable seed, "tag:n[:genre][:vibe]". A bare tag is song 0. False (and nothing changes) if it is not a seed.
music.PlaySeed( "bd44ac2a:23", out string error );

// The line
music.NextSong();          // the next song now
music.PrevSong();
music.SetN( 100 );         // jump to timeline position 100
music.RerollStation();     // a fresh station at song 0; anything pinned stays pinned
music.SetShuffle( true );  // NEXT jumps to a new station rather than the next song of this one

// Transport
music.TogglePlay();        // pause / resume, keeping the place in the song
music.SeekWithin( 30 );    // 30 s into the playing song
var at = music.Playhead(); // { Position, Time, Duration, Ratio, Playing }; Duration 0 = not rendered yet

// Genre and vibe
music.SetGenre( 1 );       // pin a genre, keeping the vibe that is playing
music.RollGenre();         // unpin: every song rolls its own again
music.RerollVibe();        // pin a new random vibe, keeping genre and volumes
music.RerollVibe( includeVolumes: true, includeGenre: true );
music.SetVibe( 0, 0.5f );  // field 0 of VibeCodec.Fields( genre ), from a 0..1 fraction; pins the vibe
music.RollVibe();          // unpin the vibe

string seed = music.CurrentSeed;       // everything resolved: share this and they hear this song
string line = music.StationSeed;       // only what is pinned: the station keeps rolling the rest
var cfg     = music.EffectiveConfig(); // the MusicGen.Config of the playing song
string why  = music.ExplainCurrent();  // what the composer decided for it

string file = music.SaveCurrentToFile();            // the playing song as a WAV under FileSystem.Data
string row  = await music.SaveToFileAsync( 12 );    // any timeline position, rendered if needed
```

What a seed pins and what it leaves rolling is in
[docs/seed-format.md](https://github.com/Gamah/skafinity/blob/master/docs/seed-format.md).

Without the component, the engine renders a song directly:

```csharp
// The composer's PRNG stream for song n of a station. Build it with SeedCodec.SongSeed:
// it owns the fallback station an empty tag means, and every host must agree on it.
string tag = SeedCodec.SongSeed( "mytag", 0 );   // "mytag:0"

byte[]  wav = MusicGen.Generate( tag, new MusicGen.Config() );
short[] pcm = MusicGen.GenerateSamples( tag, new MusicGen.Config(), out int sampleRate ); // interleaved stereo 16-bit
```

To render a full seed string, parse it with `SeedCodec.TryParse`, put its genre and vibe onto a
`Config` with `SeedCodec.Apply`, and render `SeedCodec.SongSeed( seed.Tag, seed.N )`.

### Inspector settings

| Group | |
|---|---|
| **Music** | `Enabled`, `Volume`, `LiveReload` (re-render on a knob change), `MixerName`, `AutoPlay`, `RandomGenreEverySong` / `RandomVibeEverySong` (what rolls per song), `Shuffle` |
| **Seed** | `Tag`, `StartN`, `Vibe`, `PersistProgress` + `SaveSlot` (resume across sessions) |
| **Output** | `SampleRate` (32 kHz; the engine's default is 44.1 kHz), `RenderThreads` |
| **Crossfade** | `Crossfade`, `CrossfadeOverlap`, `AheadCount` (look-ahead depth), `PcmCacheRadius` |
| **Genre** | `Genre`: 0 Ska-Punk, 1 Rock, 2 Country, 3 Metal, 4 Punk, 5 Pop. Used only while `RandomGenreEverySong` is off; prefer `SetGenre()` at runtime. |
| Mix / Tone / Feel / Instrument / Horns / Guitars / Keys | The rest of the generator's knobs; see `MusicGen.Config`. |

Each knob mirrors a `MusicGen.Config` default and wins for any song without a vibe, so **a value
that differs from the engine's default overrides the shipped mix**. `SampleRate` is the only one
meant to. The **Mix** levels are `1.0` because the balance between voices is set in
`skafinity.config.json`, and a trim here rides on top of it.

## The board

1. A GameObject with a **`ScreenPanel`**.
2. A child GameObject with **`SkafinityMusicPanel`**.

The panel finds a `SkafinityPlayer` in the scene, or set its `Player` property. It ships no
launcher: show it by setting `IsOpen` or calling `Toggle()` from your own hotkey, menu or button.
Open, it offers prev/play/next over a scrubbable seek bar, volume, the seed box with this-song and
this-station copy buttons, a genre picker with a Random entry, reroll, shuffle, the
per-instrument vibe mixer behind a **tinker** button, and a playlist that jumps and exports a row
at a time. Every control calls the player's public API, so you can build your own UI instead.

**Theming is one colour.** The board is neutral gray/black until you give it an accent, and the
whole palette derives from it:

```csharp
SkafinityTheme.Accent = Color.Parse( "#ff8a3d" );   // null = neutral
```

Set it at startup or whenever your theme changes; the board draws with it from the next frame.
There is nothing else to override, so a vendored copy never needs patching.

The board has no markup and no stylesheet: every panel is built in code and drawn with the engine's
`Painter`, so there is no `.scss` to ship to joining clients. See
[docs/sbox.md](https://github.com/Gamah/skafinity/blob/master/docs/sbox.md).

## Console commands

`SkafinityCommands.cs` lets you try everything from the editor without wiring code. They are
client-side, like the player. Delete the file if you don't want them shipped.

| Command | |
|---|---|
| `skafinity_spawn` | Build a player and board on a runtime GameObject, in any scene. Reuses an existing board or player rather than making a second. |
| `skafinity_despawn` | Remove what `skafinity_spawn` built, and nothing else. |
| `skafinity_panel` | Open/close the board, spawning one if the scene has none. |
| `skafinity_theme <hex\|clear>` | Set `SkafinityTheme.Accent` live. |
| `skafinity_seed <seed>` | Play `tag:n[:genre][:vibe]` or a bare `tag`; `default` returns to the default station. |
| `skafinity_next` / `skafinity_prev` | Step the line. |
| `skafinity_genre <n>` | Pin a genre; an out-of-range index prints the roster. |
| `skafinity_reroll` | Pin a new random vibe, keeping genre and volumes. |
| `skafinity_station` | A fresh station at song 0; anything pinned stays pinned. |
| `skafinity_shuffle` | Toggle shuffle. |
| `skafinity_pause` | Pause / resume. |
| `skafinity_save` | Write the playing song to a `.wav` in the data folder. |
| `skafinity_status` | Seed, transport, theme, and whether `skafinity.config.json` mounted. |
| `skafinity_explain` | What the composer decided for the playing song. |

## House-mix config

`skafinity.config.json` (in the game's `Assets/`) sets the **baseline mix** under every song:
kit presence, per-voice balances, stereo width and double-tracking, reverb scale, and how far each
genre's own mix profile is pushed. `SkafinityPlayer` reads it from `FileSystem.Mounted` at startup
and overlays its `advanced` block onto every config, so the mix retunes without a recompile:

```json
{ "advanced": { "KitPresence": 2.35, "HatBalance": 0.288, "PanAmount": 1.0, "WidthBacking": 0.5 } }
```

Keys are `MusicGen.Config` field names, and the accepted set is `VibeCodec.AdvancedFields`;
unknown keys are ignored and values are clamped per field. These are not vibe knobs: they never
appear in the seed or on the board. A missing or invalid file leaves the engine's defaults.
`skafinity_status` reports whether it loaded. The web toy uses the same file.

## Determinism

The same seed renders the same song on every machine running the same build of the library.
Across versions the audio a seed renders can change. The seed format and the vibe grid are in
[docs/seed-format.md](https://github.com/Gamah/skafinity/blob/master/docs/seed-format.md).

## License

The repository license: [LICENSE](https://github.com/Gamah/skafinity/blob/master/LICENSE).
