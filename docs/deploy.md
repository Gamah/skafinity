# Deploy and packaging

The container, the two handout artifacts `make dist` builds, and the Pages site.

## Deploy (`make up`) — loopback only, Caddy fronts it

Mirrors the rotaliate/gambit/splitclicker convention: `docker/docker-compose.yml` pins the
compose project (`name: skafinity`, container `skafinity-1`) so it can't collide with the
other repos whose compose file also lives under `docker/`, and publishes

```
127.0.0.1:6970:80
```

**Never bind `0.0.0.0` and never `ufw allow 6970`.** Docker writes its own iptables chains
which are evaluated *before* ufw, so a bare `6970:80` publish is internet-reachable even
with ufw denying the port. Loopback binding + a host-side reverse proxy is the entire
mechanism; the host Caddyfile (unversioned, not in this repo) does TLS and the http→https
redirect. 6970 is skafinity's allocation on that host — `1337`, `5432`–`5436`, `6969`,
`8080`, `8081` belong to sibling services; check the host's Caddyfile before taking a new one.

**Two ways in, same container.** `web/_framework` is committed, so the bundle usually
already exists on disk and there is nothing to compile:

- **`make fast`** (`docker-compose.fast.yml`) — stock `nginx:1.27-alpine` bind-mounting
  `web/` read-only. No build stage, up in a second, and host-side edits to the page/glue are
  live on reload. **The everyday target.**
- **`make up`** (`docker-compose.yml`) — builds the wasm bundle from source in the image
  first (~2 min). For when `MusicGen.cs` / `VibeCodec.cs` / `Exports.cs` changed, or to prove
  the build still works.

They share the compose project, container name, port and `nginx.conf`, so they are
alternatives rather than a pair — starting one replaces the other, and `down`/`logs`/`ps`
act on whichever is running. `fast` guards on `web/_framework/dotnet.js` and fails with an
instruction rather than serving a 404 page if the bundle was never built.

The built image is two-stage: `mcr.microsoft.com/dotnet/sdk:10.0` installs `wasm-tools` and
publishes the bundle, then `nginx:1.27-alpine` serves `web/` plus the freshly-built
`_framework` — **no .NET at runtime**. `.dockerignore` excludes `web/_framework` so a stale
committed/local bundle can never leak into the image, and the Dockerfile re-copies the
canonical `skafinity.config.json` over `web/config.json` for the same reason (it is the
image's equivalent of `make stage`). Because everything is baked in, there are no volumes,
no `.env`, and no secrets.

## Packaging (`make dist`) — two artifacts, both served over http

`make dist` repackages the already-built `web/`; it never compiles anything. It guards on
`web/_framework/dotnet.js` the way `fast` does. **Both outputs are gitignored — commit the
target, never the artifacts.**

**`dist/` — the GitHub Pages payload.** It is deliberately not `cp -r web dist`, for three
reasons and no others:

- **`.nojekyll` — the trap.** GitHub Pages runs the published tree through Jekyll, which
  **excludes directories whose name starts with an underscore**. That is exactly `_framework/`.
  Without the zero-byte `.nojekyll` at the root, the entire runtime is silently missing from the
  deployed site and the page dies at boot on a 404 for `dotnet.js` — with nothing in the build
  log to say so. This is documented Jekyll behaviour, not something observed on a live deploy.
- It drops the `*.br`/`*.gz` duplicates, which a plain static host never serves.
- It re-copies `config.json` from the canonical `sbox-library/Skafinity/skafinity.config.json`,
  so a hand-edited `web/config.json` can never ship. It is the deploy-path `stage`.

**Every path in `web/` is relative** (`href="style.css"`, `fetch('./config.json')`,
`new URL('./worker.js', import.meta.url)`), so a project page's `/<repo>/` subpath needs no
rewriting. Keep it that way — an absolute path is what would break the Pages deploy.

**`dist/skafinity.html` — one file, ~9.5 MiB.** Built by `tools/bundle-single.mjs`. The runtime's
boot config is already embedded in `dotnet.js` (it ends in `withConfig({…resources…})`), so the
only question is where the bytes come from, and `dotnet.withResourceLoader(fn)` answers it. Three
facts that whole design rests on — all `[SOURCE]`, read out of the published `dotnet.js` on
2026-08-01, i.e. implementation detail rather than documented contract, so **re-read them if a
runtime bump breaks the build**:

- For the `dotnetjs` type the loader **must** return a URL *string* (it asserts, then `import()`s
  it) → the two runtime js modules become `data:text/javascript` URLs.
- For every other behaviour it may return a `Promise<Response>`, returned as-is → the five wasm
  assets come from a synthesized `Response` over the inlined bytes. That path skips `fetch`
  entirely, and SRI is only ever applied to *fetch options*, so **no hash check runs** and
  `disableIntegrityCheck` never has to be touched.
- The loader is minified to one- and two-letter top-level names and declares a top-level `var`,
  and `app.js` has top-level names of its own (`n` among them). Concatenating them into one
  module scope is a redeclaration `SyntaxError`, so the loader goes in an **IIFE** (a bare block
  would not contain the `var`) and returns the builder instead of exporting it.

**The workers are why this is not just "base64 everything into app.js".** Each `Worker` boots its
own runtime instance; re-parsing ~10 MB of base64 three times is not acceptable. The worker is a
**blob-URL module** carrying loader + engine + worker glue and *no* assets, and the main thread
posts it the decoded bytes **without a transfer list** — a structured-clone copy, so this realm
keeps its own runtime alive. The worker's boot awaits that init message.

**Every rewrite in the bundler is anchored on an exact source pattern and hard-fails if it stops
matching.** Renaming something in `app.js`/`engine.js`/`worker.js` should break `make dist` loudly
— a silently mis-rewritten bundle is a page that dies at boot for whoever was handed it, and there
is no server log to find it in.

**What `make test-dist` proves and what it can't.** It boots the artifact's own worker bundle
under node, on the real `loadBootResource` path, and renders a song — so the resource wiring, the
synthesized Responses, the concatenation and the asset handoff are genuinely exercised. Two
node-only substitutions are made and are stated in the test: the worker bundle and the two runtime
modules are hosted from `file:` rather than `data:`/`blob:` URLs, because emscripten's and the
loader's `ENVIRONMENT_IS_NODE` branches call `createRequire(import.meta.url)`, which node rejects
for a data: URL. A browser evaluates neither branch. **Untested without a browser:** the real
blob-URL `Worker`, `AudioContext` playback, the DOM wiring in `app.js` (the bundle is only
parse-checked), and any actual GitHub Pages deploy.

## Pages (`.github/workflows/pages.yml`) — the live site

`https://gamah.github.io/skafinity/`, deployed by Actions on every push to `master`. The workflow
runs `make dist` and `test/dist-single.mjs` on a stock runner and publishes `dist/`, so the live
tree cannot drift from what `make dist` builds on a dev box, and a single-file bundle that fails to
boot fails the job instead of being served.

**The job does not compile the engine, and that is the thing to remember.** A Pages runner has no
.NET and no `wasm-tools` workload; installing them would add ~2 min per deploy and would put audio
on the site that came from a build nobody listened to. It consumes the **committed**
`web/_framework`. So a change to `Code/Engine/**`, `wasm/Exports.cs` or `web/engine.js` is live only
once you have run a full local publish and committed the re-staged bundle — the same
bundle-matches-glue rule as ever, except Pages makes forgetting it *invisible* rather than loud:
the site keeps serving the old engine while `master` claims the new one. Page-only edits
(`index.html`, the embed demos, `app.js`, `player.js`, `palette.js`, `encode.js`, `skafinity-element.js`,
`style.css`, `config.json`) need no publish; push and the site follows.

**The stale-bundle gate.** Because the deploy packages rather than compiles, an engine commit
that forgets to re-stage `web/_framework` breaks nothing visibly — no 404, no failing test, just
the old engine playing under a `master` that claims otherwise. `make stage` therefore writes
`web/.bundle-stamp` (`<kind> <sha256>` over every `.cs` the wasm build compiles, plus the csproj
and `runtimeconfig.template.json`), and `make check-bundle` recomputes it. The CI workflow and
the Pages deploy both run that check first, so a stale bundle fails the merge and never reaches
the site.

**CI runs on PULL REQUESTS and `preview/*`, deliberately not on every branch push.** Re-staging
the bundle is a ~2-minute AOT publish that belongs at the end of a piece of work, so a feature
branch's intermediate commits are EXPECTED to carry a stale one — running the gate on them mails
the repo owner about a state that is not a defect, and a gate that cries wolf stops being read.
Nothing reaches master except through a PR and nothing reaches the live site except master or a
`preview/*` branch, so the gate still covers everything it was written to cover. If you want the
answer earlier on a WIP branch, run `sh tools/bundle-stamp.sh check` locally — it is the same
script CI calls. `kind` exists because `make dev` stages an interpreted runtime — fresh but slow in a
browser — so the check demands `aot` and a `dev` stamp fails too. **Both `stage` and
`check-bundle` call the same `tools/bundle-stamp.sh`**, which is the point: two implementations
of "what counts as a source" would drift and the gate would quietly stop gating. Add a compiled
input (a new `Engine/` subfolder, another glob in the csproj) and it goes in `compute()` there.
What the stamp proves is that the bundle was staged from these sources; it is a guard against
forgetting, not against tampering, since it sits beside the bundle rather than being derived
from its bytes.

**A branch can be previewed live, and while it is, the site is not `master`.** `pages.yml` carries
`workflow_dispatch`, so the Actions UI offers a ref picker; what decides whether the `deploy` job
may then run is the `github-pages` environment's deployment branch policy, and it admits `master`
and `preview/*` and nothing else. Push a branch named `preview/<something>`, dispatch the workflow
against it, and that build is the live site. **The prefix is the whole safety** — an unrestricted
policy would let any branch that ever acquires a Pages trigger replace the site, so a preview has
to be named as one.

**There is ONE Pages site per repo, so a preview REPLACES the live site rather than sitting beside
it**, and it keeps serving until `master` next deploys. `concurrency: group: pages` with
`cancel-in-progress: false` queues rather than cancels, so the next push to `master` restores the
site instead of racing the preview; nothing else has to be done to put it back. The consequence to
carry: **the live site can legitimately be a branch, so "the site does not match `master`" is not
by itself a stale-bundle bug.** Read the deployment log for the ref that last deployed before
reaching for `web/_framework` — a live preview and a forgotten re-stage look identical from the
outside.

Two properties are load-bearing and easy to undo by accident. The runner must stay
`ubuntu-latest`: standard runners are free on a public repo, **larger runners are billed even
there**. And Pages must stay on the *Actions* source rather than branch-deploy — with branch-deploy
GitHub only serves a branch's root or `/docs`, never `web/`, and it would run Jekyll over the tree
(see the `.nojekyll` trap above). `dist/` is generated and gitignored; nothing built is committed.

