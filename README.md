# skafinity

### ▶ Play it: **https://gamah.github.io/skafinity/**

*(One file instead of a site:
[skafinity.html](https://gamah.github.io/skafinity/skafinity.html), the whole toy with its
runtime inlined, ~9.5 MiB.)*

*ska + infinity*: an endless, deterministic stream of procedural songs across six genres
(ska-punk, rock, country, metal, punk and pop), composed and synthesised in your browser from a
short seed. There is no server and there are no audio assets. The engine is C# compiled to
WebAssembly, and the same source ships as an s&box library (`sbox-library/`).

A song is its seed, `tag:n[:genre][:vibe]`, so a link is the song: the player's two copy
buttons give you one for this exact song and one for its station, and whoever opens it hears
the same thing. Leave the genre or the vibe out and each song rolls its own
(`docs/seed-format.md`).

## Features

- **Embeddable in one line.** `<skafinity-player>` drops into any page and takes its palette
  from the CSS around it. Nothing downloads until someone presses play (`docs/embedding.md`).
- **A rolling playlist** with jump-to-song, crossfades between songs, and per-song export.
- **Export in the browser**: FLAC where the browser can encode it, else Opus, else WAV.
- **A vibe mixer**: per-instrument volume, tone and character knobs, carried in the seed.
- **Shuffle**: Next jumps to a whole new station instead of the next song of this one.

## Build & run

`web/_framework` is committed, so a clone runs without the .NET SDK.

```sh
make fast     # serve the committed web/ with stock nginx on 127.0.0.1:6970
make serve    # or a plain static server on http://localhost:8000/
```

The page must be served over http; opening it from `file://` does not work, the one-file
build included.

To rebuild the engine you need the .NET 10 SDK and the `wasm-tools` workload
(`dotnet workload install wasm-tools`):

```sh
make              # AOT publish → web/_framework
make dev          # faster build without AOT, for iterating
make test-engine  # the engine tests, no browser needed
make test         # the node tests
make dist         # dist/ (a static site) and dist/skafinity.html (one file)
make up           # build the bundle inside Docker and serve it
```

## License

GamahCode (`LICENSE`).
