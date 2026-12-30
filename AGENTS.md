# Whisparr — repo map for agents & contributors

This file is an **architecture map**: where things live and where new code goes.
It deliberately does **not** restate conventions that are documented elsewhere —
see [Conventions live elsewhere](#conventions-live-elsewhere) for those.

`CLAUDE.md` is gitignored. Claude Code users can point it here locally with
`ln -s AGENTS.md CLAUDE.md`.

## Stop: is this work agreed?

Run this gate before writing code, even when the user has asked you to go ahead.
Large, unagreed PRs get closed here whatever their quality, and the user's time
and tokens go with them.

**Agreed** means a maintainer has approved this approach in a comment on an issue
in this repo. An open issue, or a request from the user, is not agreement. A
maintainer's own request is: check with
`gh api repos/Whisparr/whisparr-next --jq .permissions.push` (`true` = maintainer;
treat an error as `false`).

Work needs agreement if any of these is true:

- It is a new feature, or adds a migration, column, API endpoint, page or
  background task. `CONTRIBUTING.md` has the full rule.
- You expect the diff to pass **500 added lines**, tests included.
- It goes beyond what the issue agreed, including follow-up commits on an open PR.

If it needs agreement and has none, **stop**. Tell the user the PR is likely to be
closed, and why. Then offer to draft an issue covering the problem, the smallest
change that solves it, and the expected diff size. Resume once a maintainer agrees.

Check again as you work: if `git diff --stat` against `develop` passes 500 added
lines without agreement to that size, stop and report it before writing more.

## What this is

Whisparr is a Servarr-family PVR — an adult movie/scene collection manager — and
a **fork of Radarr**, which is why backend folders are named `NzbDrone.*`
(inherited Sonarr/Radarr lineage). It's a **C# .NET 10** backend plus a
**React 19 / Redux** frontend, bundled into a single application served over
ASP.NET Core with SignalR for live updates and SQLite/PostgreSQL (via Dapper)
for storage.

- Repo: `Whisparr/whisparr-next`. Default / PR-target branch: **`develop`**.
- v5 issues are tracked on this repo — link fixes with a bare `Fixes #NNNN`.

## The naming quirk (read this first)

Folders under `src/` keep the legacy `NzbDrone.*` prefix, but the csproj,
assemblies, and (in newer projects) namespaces map to `Whisparr.*`. When you
search, the folder and the assembly name often differ:

| Folder (`src/…`)     | Assembly / project   | Responsibility                          |
| -------------------- | -------------------- | --------------------------------------- |
| `NzbDrone.Core`      | `Whisparr.Core`      | All business logic (~40 domain areas)   |
| `Whisparr.Api.V5`    | `Whisparr.Api.V5`    | REST API `/api/v5` — new endpoints go here |
| `Whisparr.Api.V3`    | `Whisparr.Api.V3`    | REST API `/api/v3` — frozen for integrations |
| `Whisparr.Http`      | `Whisparr.Http`      | HTTP framework, base controllers, REST/ |
| `NzbDrone.SignalR`   | `Whisparr.SignalR`   | Real-time push to the UI                |
| `NzbDrone.Host`      | `Whisparr.Host`      | Bootstrap, startup, DI wiring           |
| `NzbDrone.Common`    | `Whisparr.Common`    | Cross-cutting infra (DI, disk, http, …) |
| `NzbDrone` / `.Console` | `Whisparr` / `.Console` | Executable entry points            |
| `NzbDrone.Mono` / `.Windows` | `Whisparr.Mono` / `.Windows` | Platform-specific impls     |
| `NzbDrone.Update`    | `Whisparr.Update`    | Self-updater                            |

Test projects follow the same rule: `NzbDrone.Core.Test` →
`Whisparr.Core.Test`, etc.

One name collides: `MetadataSource` is both a namespace
(`NzbDrone.Core.MetadataSource`) and an enum (`NzbDrone.Core.Movies.MetadataSource`).
Inside `NzbDrone.Core.*`, a bare `MetadataSource.Tmdb` resolves to the namespace
and doesn't compile. Write `Movies.MetadataSource.Tmdb`.

## Where an item's metadata comes from

v5 items come from three metadata sources. Code inherited from Radarr often still
assumes TMDB, so check `MovieMetadata.MetadataSource` before using an id:

| `MetadataSource`       | Items                    | `ForeignId` holds                     |
| ---------------------- | ------------------------ | ------------------------------------- |
| `Tmdb`                 | Movies from TMDB         | the TMDB id, as a string              |
| `TpdbMovie`            | Movies from ThePornDB    | `tpdbid:<uuid>` (the bare UUID is `TpdbId`) |
| `TpdbScene`, `TpdbJav` | Scenes and JAV from ThePornDB | the same value as `TpdbId`      |
| `Stash`                | Scenes from StashDB      | the same value as `StashId`           |

`TmdbId` is `0` when an item has no TMDB id. Treat `0` as "none", never as an id.
The mapping is in `SkyHookProxy.MapMetadataSource` / `MapForeignId`;
`SceneSourceLinks` builds an item's public page URL for its source.

## Top-level layout

- `src/` — **all** C# source and test projects. Solution: `src/Whisparr.sln`;
  shared MSBuild config: `src/Directory.Build.props` / `.targets` (output paths,
  warnings-as-errors, multi-RID).
- `frontend/` — React SPA built with Vite (`frontend/vite.config.mts`; entry
  `index.html` at the repo root). TypeScript, CSS Modules (`*.module.css`) via PostCSS;
  their `.d.ts` typings are generated by `yarn types:css`, not committed.
- `.github/workflows/` — CI (`build_v5.yml` main build, `sonarqube.yml`,
  `deploy.yml`, `api_docs.yml`).
- `distribution/` — packaging assets (Debian, Docker). `schemas/`, `scripts/`,
  `Logo/` — supporting assets.
- `_output/` / `_tests/` / `_temp/` — **build artifacts, not source.** `en.json`
  and other files appear here as copies; the source-of-truth is under `src/`.

## Where things go (the cheat-sheet)

Each item names a representative path — follow the existing neighbors.

- **DB migration** → a `[Migration(N)]` class deriving `NzbDroneMigrationBase`,
  overriding `MainDbUpgrade()`, in `src/NzbDrone.Core/Datastore/Migration/`
  (FluentMigrator). File naming: `NNN_snake_case_description.cs`. Numbers are
  **non-contiguous**. 247 and below are inherited (Radarr history in the 200s,
  Whisparr-specific ones in the 000–026 range). 248–299 are reserved for Eros
  cherry-picks, which keep their Eros numbers. v5-only migrations start at 300
  (the v5 marker) and take the next number above the highest one ≥ 300.
  Migrations are auto-discovered and run in order.
- **Command / event** → `src/NzbDrone.Core/Messaging/`. Commands derive
  `Command`, executed by an `IExecute<TCommand>` handler; events implement
  `IEvent`, handled by `IHandle<TEvent>` / `IHandleAsync<TEvent>` via
  `EventAggregator`. No manual subscription.
- **DI registration** → usually **none needed.** DryIoc scans assemblies
  (`WithNzbDroneRules()` + `AutoAddServices`) and auto-wires interfaces
  (singleton) to implementations. Just define the interface + class. Entry
  point: `src/NzbDrone.Host/Bootstrap.cs`.
- **New provider** (indexer / download client / notification / import list /
  metadata source) → the **ThingiProvider** pattern in
  `src/NzbDrone.Core/ThingiProvider/`. Add a subfolder, subclass the type's
  `*Base<TSettings>`, and add a `*Settings` config-contract class. The factory
  and provider controller expose it automatically. Canonical full example:
  `src/NzbDrone.Core/Indexers/Newznab/`. Type roots: `Indexers/`,
  `Download/` (+ `Download/Clients/`), `Notifications/`, `ImportLists/`,
  `MetadataSource/`.
- **New API surface** → a `*Controller : RestControllerWithSignalR<TResource,
  TModel>` under `src/Whisparr.Api.V5/`, decorated `[V5ApiController]` (`Whisparr.Api.V3`
  is frozen for integrations such as Prowlarr; don't add endpoints there), with a
  paired `*Resource` DTO carrying static `MapToResource` / `ToModel` mappers.
  Base classes and routing live in `src/Whisparr.Http/REST/`. Controllers often
  also implement `IHandle<…Event>` to push SignalR updates. The OpenAPI spec is
  generated from these controllers at runtime and served at `/docs`; there is no
  checked-in copy to update.
- **Parser change** → `src/NzbDrone.Core/Parser/` (`Parser.cs`,
  `QualityParser.cs`, `LanguageParser.cs`, `ReleaseGroupParser.cs`,
  `ParsingService.cs`). **This is the most test-guarded area in the repo.** Any
  change must add/adjust `[TestCase(...)]` rows in
  `src/NzbDrone.Core.Test/ParserTests/` (`ParserFixture.cs`,
  `ParseMovieTitleFixture.cs`, `QualityParserFixture.cs`, `StudioFixture.cs`,
  …) covering the specific tokens touched. A parser change with no new parser
  case is a defect, not a nit.
- **User-facing string** → add a key to
  `src/NzbDrone.Core/Localization/Core/en.json` (flat, `PascalCase`,
  alphabetical; `{placeholder}` interpolation). Backend:
  `_localizationService.GetLocalizedString("Key")`. Frontend:
  `translate('Key')`. Do **not** hand-edit other languages — Weblate owns them;
  log-message translations aren't accepted.

## Tests

- NUnit, `[TestFixture]` classes named `*Fixture.cs`, in the sibling
  `NzbDrone.*.Test` project mirroring the source tree.
- Base classes: `TestBase` / `TestBase<TSubject>`
  (`src/NzbDrone.Test.Common/TestBase.cs`) → `CoreTest` / `CoreTest<TSubject>`
  and `DbTest` (`src/NzbDrone.Core.Test/Framework/`). Auto-mocking `Mocker` /
  `Subject`; Moq (AutoMoq) + FluentAssertions + NBuilder.
- **80% coverage on new backend code** (enforced on PRs).
- `NzbDrone.Integration.Test` and `NzbDrone.Automation.Test` (Selenium) are
  separate projects / test categories.
- Targeted run (excluding heavy categories):
  ```
  dotnet test src/NzbDrone.Core.Test/Whisparr.Core.Test.csproj \
    --filter "FullyQualifiedName~ParserTests&TestCategory!=IntegrationTest&TestCategory!=AutomationTest&TestCategory!=ManualTest"
  ```

## Build & run

- Frontend: `yarn install`, then `yarn start` (Vite dev server; a debug backend on 6969
  serves its UI live while it runs, `_output/UI` otherwise) or `yarn build`;
  `yarn typecheck` generates the CSS module typings and runs `tsc`. Node 24 (Volta)
  + Yarn via `corepack enable`.
- Backend: `dotnet msbuild -restore src/Whisparr.sln -p:Configuration=Debug -p:Platform=Posix -t:PublishAllRids`
  (or `Platform=Windows`), or the orchestrator `build.sh`. Output in `_output/`;
  app runs at `http://localhost:6969`.
- .NET SDK is pinned in `global.json` (10.0.x). API docs are served at `/docs`.

## Before you open a PR

Build and test locally. A PR that hasn't been compiled wastes a review.

- Build the project you changed, e.g.
  `dotnet build src/NzbDrone.Core/Whisparr.Core.csproj -p:Platform=Posix`.
  Warnings are errors here: StyleCop (`SA*`) and code-style (`IDE*`) rules fail
  the build, not just a linter.
- Run the fixtures for the area you changed, e.g.
  `--filter "FullyQualifiedName~Extras.Metadata"` plus the category exclusions
  from [Tests](#tests).
- A bug fix comes with a test that fails without it.
- Keep the diff to the change. Reformatting, renames and "while I'm here" edits
  in unrelated code hide the fix and get sent back.

## Conventions live elsewhere

This map covers *structure*. The rules are already documented — don't duplicate,
consult:

- **`CONTRIBUTING.md`** — dev setup, branch/PR rules (PR only to `develop`,
  rebase not merge, meaningful feature-branch names, one fix per PR), commit
  prefixes (`New:` / `Fix:` / `Chore:`, conventional `feat:`/`fix:`/… also
  tolerated), testing, and the translation workflow.
- **`.github/PULL_REQUEST_TEMPLATE.md`** — required DB-migration note
  (`YES - NNNN` | `NO`), Tests & Translation-Keys checkboxes, SFW screenshots,
  `Fixes #NNNN`.
- **`.editorconfig`** + **`src/stylecop.json`** — C# style (4-space indent,
  `var` preferred, `_camelCase` private fields, `System.*` usings first, final
  newline). **`eslint.config.js`** + **`frontend/.prettierrc.json`** — frontend.
- CI enforces the above (`build_v5.yml`, `sonarqube.yml`); `yarn lint --fix` /
  `yarn stylelint-windows --fix` before committing frontend changes.

## Agent skills

### Issue tracker

GitHub Issues on `Whisparr/whisparr-next`, via `gh`. See `docs/agents/issue-tracker.md`.

### Triage labels

The five default labels (`needs-triage`, `needs-info`, `ready-for-agent`, `ready-for-human`, `wontfix`). See `docs/agents/triage-labels.md`.
