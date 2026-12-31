# Contributing

Each packable project tracks its public surface in `PublicAPI.Shipped.txt` and `PublicAPI.Unshipped.txt`. Shipped entries describe approved released API; add proposed public members to Unshipped, and record changes/removals using the PublicApiAnalyzers baseline format rather than silently rewriting released contracts. Include nullable annotations and keep declarations consistent with the source.

The ordinary build runs PublicApiAnalyzers. Missing, stale or duplicate baseline declarations are build errors (`RS0016`, `RS0017`, `RS0022`, `RS0024`). Review public API changes for compatibility as well as analyzer correctness. When an API is approved for a release, promote its entries from Unshipped to Shipped and reconcile removal entries with the released baseline.

Validate changes from the repository root:

```shell
dotnet build TSharpVision.slnx -c Release
dotnet test TSharpVision.slnx -c Release --no-build --results-directory TestResults/<run-id>
```

CI uses `scripts/run-tests.ps1`, which also fails when a test project did not report or ran on another runtime than asked for. It works locally too. `net11.0` needs the .NET 11 SDK and the .NET 10 runtime; it changes only the tests and samples, never the libraries:

```shell
pwsh ./scripts/run-tests.ps1 -Framework net10.0
pwsh ./scripts/run-tests.ps1 -Framework net11.0 -BuildDirectory artifacts/build-net11
```

`aot-smoke.ps1`, `aot-styled-smoke.ps1`, `aot-automation-smoke.ps1` and `portable-consumer-smoke.ps1` take the same `-Framework`.

`portable-consumer-smoke.ps1 -PackageDirectory <folder>` also takes the signed packages of a release, downloaded from nuget.org. It compares the content hash that NuGet resolved, which leaves the signature out, and checks the signature with `dotnet nuget verify`. `scripts/package-identity-tests.ps1` tests that comparison.

`scripts/validate-doc-snippets.ps1` compiles the C# examples of the README files and of `docs`. A block that starts with a `using` directive counts as a complete example and must compile; other blocks are listed as skipped. By default the examples use the projects; `-PackageDirectory <folder>` uses packages.

## Tests

`tests/TSharpVision.Tests` covers the framework. It references only the framework, the extensions and
`TSharpVision.TestSupport`. The drivers, the other extensions and the tools have test projects of their own beside it. The tests that open
real GPU windows are skipped unless `TSV_NATIVE_GPU_TESTS` is `1`.

macOS allows windows on the main thread only, and xUnit runs tests on others, so `dotnet test` skips these tests there in any case. A
console program runs the same tests one after another on its main thread, in the density of the display:

```shell
dotnet run --project tests/TSharpVision.Drivers.SDL.NativeRunner -c Release
dotnet run --project tests/TSharpVision.Drivers.SDL.NativeRunner -c Release -- --filter IdleWindow --repeat 5
```

It needs a signed-in desktop, opens windows, and ends with exit code 1 when a test failed. `--list` names the tests.

```shell
dotnet test tests/TSharpVision.Tests/TSharpVision.Tests.csproj -c Release --results-directory TestResults/framework/<run-id>
```

Use a fresh result directory for each run.

## Packages

There are nine library packages and six .NET tool packages, listed in `Directory.Build.props`. All fifteen share the one
`<Version>` there. A development version such as `2.0.0-dev` cannot be published: a release needs `X.Y.Z`, or `X.Y.Z-preview.N`
(also `alpha`, `beta`, `rc`).

* **Libraries.** The drivers and extensions depend on the core. Those that use internals of the core set
  `TSharpVisionExactCore` in their project, and their package then depends on exactly the version of the same build, for
  the core and for `TSharpVision.Graphics`.
  Package validation compares every library with the release named by `PackageValidationBaselineVersion`. Each library
  has a symbol package.
* **Tools.** `svrc`, `svhc`, `svres`, `svdlgdsn`, `svtd` and `svfd` carry the TSharpVision assemblies they need and have no NuGet
  dependencies, no API baseline and no symbol package.
  The Theme Designer (`svtd`) and the Font Designer (`svfd`) also carry SDL3-CS and the native libraries of all its
  platforms, unchanged from the SDL3 packages of `Directory.Packages.props` but without vkd3d, and `NATIVE-NOTICES.md`.

`scripts/pack-local-packages.ps1` packs and checks the packages: the exact set, IDs, versions, dependencies, target
frameworks, metadata and symbols. For local feeds it adds a unique suffix to the version; `-UseRepositoryVersion` packs the
version as it is and also checks the content. With `-ValidateOnly` it checks packages that exist already.

A package or TVDemo archive must have exactly the expected files. After an intended change, update the list that reports it:

* `scripts/verify-release-package.ps1`: the packages of a release and the files of each.
* `scripts/distribution-guard.ps1`: the embedded resources of each assembly, the files of the TVDemo archives beside those
  named in `deps.json`, and the font and archive files that the repository may have.

`scripts/verify-distribution.ps1` checks the content of the repository. Themes and fonts are not added to it except as test
fixtures and as the samples of the Font Designer. CI runs the check.

`scripts/theme-consumer-smoke.ps1 -PackageDirectory <folder>` builds an application from the packages, deploys themes with it
and shows each one. It needs a desktop with a GPU.

The assemblies are not signed. `InternalsVisibleTo` entries go by name and are no protection, and what they reach may change
in any version.

## Releases

Merging or pushing a branch never publishes anything. A release starts with a version tag:

1. **Prepare.** Set the version in `Directory.Build.props`, add the `## <version>` section to `CHANGELOG.md`, and settle the
   public API. For a stable version, move the entries of `PublicAPI.Unshipped.txt` to `PublicAPI.Shipped.txt`. Check that
   the version is not on NuGet.org yet. Run what CI does not: the GPU tests, the package consumer tests
   (`TSV_RUN_PACKAGE_CONSUMER_TESTS=1`), `scripts/validate-doc-snippets.ps1`, and the checks on the real supported systems.
2. **Pull request into `main`.** Merge it when CI is green.
3. **CI on `main`.** Wait for the green run of the commit to be released.
4. **Tag.** Create `v<version>` on that commit and push it. Never move a published tag.

   ```shell
   git tag -a v<version> <commit> -m "TSharpVision <version>"
   git push origin v<version>
   ```

5. **GitHub Release.** The tag starts this workflow, which publishes the release when it succeeds.
6. **Review.** Look at the notes, the four TVDemo archives, `SHA256SUMS.txt`, the pre-release mark and the results of the
   workflow. The links to NuGet.org do not work yet.
7. **Publish NuGet.** Start it by hand on the tag (**Actions > Publish NuGet > Run workflow**, then choose the tag). If the
   `release` environment has reviewers, approve it when the job **Validate the release tag** is green.
8. **Check.** All packages are on NuGet.org, the libraries with symbols, and a tool can be installed from there.
9. After a stable release, set `PackageValidationBaselineVersion` in `Directory.Build.props` to that version.

### Publish NuGet

`.github/workflows/publish-nuget.yml` runs only when a maintainer starts it. Its first job has no access to the release
environment. It refuses anything but a version tag, a version that may not be published, a tag that differs from the version
of the packages, a missing changelog section, and content that must not be distributed. Only then does the second job build,
test, pack and check the packages, install and run the packed tools, and push.

The packages are pushed in dependency order. A duplicate version is an error. Publication is not transactional: after a
failure some packages may be published already, and a new run then stops at the first of them. Push the missing packages by
hand from the artifact `nuget-<version>` of the run, or publish the next version.

The workflow uses [trusted publishing](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing) and stores no
API key. It needs this setup once:

1. In GitHub under **Settings > Environments**, create the environment `release`. Under **Deployment branches and tags**
   choose **Selected branches and tags** and add only the tag rule `v*`. A workflow is read from the branch or tag it is
   started on, so this rule is what stops a changed workflow on another branch. Add required reviewers.
2. Add the environment variable `NUGET_USER` with the NuGet.org profile name (not the email address).
3. On NuGet.org under **Trusted Publishing**, create a policy for the repository owner, the repository `TSharpVision`, the
   workflow file `publish-nuget.yml` and the environment `release`. It must allow new versions, and new packages when a
   release adds a package ID. The account must own every package ID.

### GitHub Release

`.github/workflows/release.yml` runs when a `v*` tag is pushed. It checks the tag in the same way, builds, tests and validates the packages, and publishes
TVDemo as a self-contained application for `win-x64`, `linux-x64`, `osx-x64` and `osx-arm64`. It creates a draft, uploads the
four archives and `SHA256SUMS.txt`, compares their digests and then publishes the release. A version with a suffix becomes a
pre-release. Packages are not attached. An existing release or draft for the tag is an error; look at it before you try again.

The binaries are unsigned, so Gatekeeper and SmartScreen may warn. To check a download, use `sha256sum -c SHA256SUMS.txt` on
Linux, `shasum -a 256 -c SHA256SUMS.txt` on macOS, or `Get-FileHash <archive> -Algorithm SHA256` on Windows.

The scripts also work locally: `scripts/prepare-github-release.ps1 -Tag v<version>` checks versions and changelog and writes
the notes, `scripts/publish-tvdemo-release.ps1 -Version <version> -RuntimeIdentifier <rid>` builds one archive, and
`scripts/complete-github-release.ps1 -Version <version>` writes the checksums. Its `-Publish` switch is for the workflow only.

For the current framework structure and extension boundaries, see [the architecture overview](architecture/overview.md).
