# Contributing to V2rayF for Windows

Start with [open and closed issues](https://github.com/V2rayF/Windows/issues?q=is%3Aissue) and [pull requests](https://github.com/V2rayF/Windows/pulls). This project focuses on the Windows x64 Avalonia client.

**Keep reports safe.** Use fictional examples. Check commit names and email addresses before sharing. Omit real addresses, subscriptions, QR codes, credentials, private keys, raw logs, profile databases, configuration exports and application folders. Crop and inspect screenshots. Follow [SECURITY.md](SECURITY.md) for sensitive reports.

## Is the change a fit?

- **Bug** · [Report it](https://github.com/V2rayF/Windows/issues/new?template=bug.yml) with the app and Windows versions, mode, language, steps, expected and actual results. Include display scaling and theme for layout issues. If it also affects upstream, give the tested [v2rayN](https://github.com/2dust/v2rayN) version and any issue link.
- **Small, clear fix** · A focused PR with a reproduction or a documentation correction can go straight to review.
- **New behavior** · Use the [feature form](https://github.com/V2rayF/Windows/issues/new?template=feature.yml) or comment on an existing issue. Say if you want to implement it. Ask a V2rayF maintainer to weigh in on scope, overlap and the smallest useful test before investing time. Silence leaves the question open.

For example, “Could I add an optional **sort by exit** to the saved routes menu? Keep the default order, active route and stored bookmarks untouched. How should equal exits behave?”

A useful reply might narrow this to the menu only, ask for a tie case, or explain a conflict with existing work. This example is hypothetical. Agreement on scope still leaves the implementation open for review.

## Build and check one behavior

Fork [V2rayF/Windows](https://github.com/V2rayF/Windows), clone your fork and start from current `main`. Use a short writable path on Windows x64 with PowerShell 7 and the x64 .NET 10 SDK. Run these commands from the repository root. Save the base commit printed by Git for your PR.

```powershell
git switch -c route-menu-check
git rev-parse HEAD
dotnet build ./tests/RouteChecks -r win-x64 -p:V2rayFBeta=true --configfile ./src/NuGet.Config --disable-build-servers -m:1
if ($LASTEXITCODE) { throw 'Build failed' }
dotnet ./tests/RouteChecks/bin/Debug/net10.0/win-x64/RouteChecks.dll
if ($LASTEXITCODE) { throw 'Route check failed' }
```

The first build restores NuGet packages and compiles the Windows desktop project. No core ZIP, submodule setup, installation or administrator access is needed. The [check](tests/RouteChecks/Program.cs) exercises the real bookmark store in a temporary file. Expect `PASS: saved routes, hop order, remapping and exact removal`. It never starts the client.

For the example, trace `ShowRouteMenu` in [ProfilesView.Route.cs](src/v2rayN/v2rayN.Desktop/Views/ProfilesView.Route.cs) to `RouteBookmarks` in [RouteEditing.cs](src/v2rayN/v2rayN.Desktop/Common/RouteEditing.cs). The check covers storage, including swaps and duplicate hops. A sorting PR would also need to test the displayed rows.

| Original saved order | Example menu sorted by exit |
|---|---|
| Elm → West | Pine → Relay → East |
| Pine → Relay → East | Ash → East |
| Ash → East | Elm → West |

Both East routes keep their relative order. Verify that selecting Pine still uses Relay and that reopening the store preserves the original sequence.

Use the [release source guide](src/README.md) to reproduce a particular release. Its named source ZIP contains the contents of `src/` at that tag. The repository also has the tests and contribution files. For runtime checks use an [isolated test machine](docs/TESTING.md). A passing build says nothing about live proxy, DNS or TUN behavior.

## Review and follow-up

Repeat the build and check after editing. Review `git diff` and `git status --short`, commit only the intended files and push the branch to your fork. Open a PR to **V2rayF/Windows → main**. Preserve [license](LICENSE) and attribution notices. Explain the behavior, include a repeatable check and list gaps. Flag shared `ServiceLib` effects. For visible changes check English and Persian, including right-to-left layout.

Anyone can reproduce a result. V2rayF maintainers assess scope, regressions and whether someone else can maintain the change. Respond on the same PR. For reviewers, explain what needs revision or why a change is deferred or closed, and what would make it worth revisiting. There is no fixed review or release schedule.

The PR records your contribution. Mention a preferred public handle or request no extra mention. Public PR and commit metadata remain visible. Look for the merged commit in the history of a [release tag](https://github.com/V2rayF/Windows/releases) and run the same check on that tag to confirm the behavior shipped. If a later build loses it, link the original PR, last working tag and failing example in a bug report.
