# Release Process

Reusable runbook for cutting a Masterwork release: Windows build, signed Android build, and the
GitHub Releases on both this repo and the companion `Masterwork-Modules` repo. The sections are in the order
things are prepared; "Publishing order" gives the order they go out in.

## 0. Version bump

The display version is `VersionPrefix` in the root `Directory.Build.props`; Android's build number is in
`src/Masterwork.App/Masterwork.App.csproj`:

```xml
<!-- Directory.Build.props -->
<VersionPrefix>0.1.1</VersionPrefix>
<!-- src/Masterwork.App/Masterwork.App.csproj -->
<ApplicationVersion>1</ApplicationVersion>
```

- `VersionPrefix` is the user-facing semver (`X.Y.Z`) — bump on every release. It is stamped on every
  assembly, shown in the app (main menu, help, web splash) and becomes the MAUI head's
  `ApplicationDisplayVersion`. Numbers only: a Windows package version can't carry a pre-release suffix.
- `ApplicationVersion` is Android's `versionCode` — a plain incrementing integer, independent of the
  display version. Bump it on every release that changes the Android build, even between releases
  that share the same display version — Android treats `versionCode` as the sole
  update/downgrade signal, so a repeat value means the Play Store / sideload install will refuse to
  treat the new APK as an update.
  `release.ps1` refuses to build a version code the last release tag already used.

Commit the version bump with (or ahead of) whatever change is driving the release.

## 0.5. Signing identities

Three separate keys, with separate lifecycles. Don't conflate them:

| Key | Signs | Where | Rotation cost |
|---|---|---|---|
| `masterwork-release.keystore` | The side-load APK (step 2), and every APK Google Play delivers (it's the Play app signing key, step 7) | App repo root, gitignored | Android won't update an install signed by a different key — effectively unrotatable once published |
| `masterwork-upload.keystore` | The AAB uploaded to Play Console (step 2) | App repo root, gitignored | Low: Play Console can register a new upload key |
| `masterwork-signing.pfx` | Module/asset-pack bundles (step 4) and the catalog (step 5) | `Masterwork-Modules`, gitignored | New certificate + new pinned thumbprint + an app update |

The Microsoft Store package needs no key of ours: Partner Center signs what it distributes.

All are gitignored (`*.keystore`, `*.jks`, `*.pfx`, `*.p12`) in their respective repos and must never
be committed. All need a backup **outside** any working tree: losing the content-signing key doesn't
invalidate already-signed packages, but nothing new can ever be signed as the same publisher, which
means every existing install starts seeing an unrecognized-publisher prompt after the next release.

## 1. Pre-flight

```powershell
dotnet build src/Masterwork.slnx
dotnet test src/Masterwork.Tests/Masterwork.Tests.csproj
```

All tests must pass. Confirm `git status` is clean in both repos, and everything intended for the release is
committed and pushed. Build from the branch being released, and don't merge app code to `main` yet: that push
deploys the web app (see "Publishing order"). `main` must end up with exactly the tree the artifacts were
built from.

Then check what only a real build shows:

- Look through captures of any screens that changed, in both languages ([passage-captures.md](passage-captures.md)).
- In the web app, install a scenario on a clean profile, start it with narration, and play past the player
  setup, in English and in French. Update one that was installed from the live catalog.
- After step 2, start the Windows zip's app and install the APK on a device, before anything is published.

## 2. Build the release artifacts

**Run this yourself, in a terminal Claude Code doesn't share**: it asks for the signing passwords.
Claude Code can prepare everything else and check the results afterwards.

```powershell
# The app and the content together:
./scripts/release.ps1 -ContentTag v<MODULES-VERSION>
# The app alone:
./scripts/release.ps1
```

It asks for every password at the start and tries each one on its key, so a mistyped one is asked for again
at once and the rest runs unattended. It publishes nothing. With `-ContentTag`, step 4's packages and step
5's catalog are built and signed too, into `artifacts\modules-<TAG>\`.

It runs the tests, then builds every target into `artifacts\<VERSION>\`, with a `SHA256SUMS.txt` that lists
the two files the GitHub release carries:

| File | What it is | Goes to |
|---|---|---|
| `Masterwork-<VERSION>-win-x64.zip` | Portable Windows build, self-contained, unpackaged | GitHub release |
| `Masterwork-<VERSION>.msixupload` | Microsoft Store bundle (x64 + arm64), unsigned | Partner Center (step 6) |
| `Masterwork-<VERSION>.msixbundle` | The same bundle, unzipped from the upload | Local checks only |
| `Masterwork-<VERSION>-android.apk` | Side-load APK, signed with the release key | GitHub release |
| `Masterwork-<VERSION>-android.aab` | Play bundle, signed with the upload key | Play Console (step 7) |

`-Targets Windows,Store,Apk,Aab` picks a subset and `-SkipTests` skips the tests (for a rerun). Each
target is the same `dotnet publish` a human would type; the script exists so the release-specific
flags can't be forgotten:

- **Every build names its flavor** (`-p:WhiteLabelFlavor=MyFathersWork`), even though it's also the
  default, so a release never depends on what the default happens to be. See
  `src/WhiteLabel/WhiteLabel.props`.
- **Close any running `Masterwork.App` first** — it locks the files the Windows publish writes, and the
  publish would otherwise produce a stale output. The script refuses to start while it's running.
- **The portable build** needs the `RuntimeIdentifierOverride` workaround already in
  `Masterwork.App.csproj` for [WindowsAppSDK#3337](https://github.com/microsoft/WindowsAppSDK/issues/3337);
  don't remove it. `PublishSingleFile=true` doesn't work for MAUI Windows apps.
- **The Store build** is `-p:StorePackage=true`, once per architecture, bundled with `makeappx` from the
  `Microsoft.Windows.SDK.BuildTools` package NuGet already restored. It builds into `bin\Store\` and
  `obj\Store\` so its package identity never reaches the portable build. The identity comes from the
  flavor's `Store*` properties (step 6); the build stops with an error if they're empty.
- **Android signing**: the APK is signed with `masterwork-release.keystore` and the AAB with
  `masterwork-upload.keystore`. The script reads each password without echoing it, passes the APK's and the
  content's as an environment variable and the AAB's as a temporary file (an AAB can't take `env:`), and
  deletes them afterwards. It also clears the Android `bin`/`obj` Release folders first, because an incremental
  build once skipped re-signing and still produced a plausible-looking file.
- **Every Android artifact is checked** against the certificate in the keystore it was meant for. A
  build missing `AndroidKeyStore=true` silently signs with the debug key (`CN=Android Debug`) instead;
  the script fails rather than hand that over.
- **R8** shrinks and obfuscates the Java bytecode in Android Release builds (`Masterwork.App.csproj`),
  which Google Play expects of apps with more than 10 MB of it. A Release APK must be tested on
  a real device before publishing, because R8 can remove something that's only reached by reflection.

**After a flavor's `ApplicationId` changes, delete `src\Masterwork.App\obj` before building.** The
Windows package identity, and with it the local data folder, is generated into a cached
`Package.appxmanifest`. An incremental build doesn't regenerate it, because that step only reruns
when the manifest file itself changes.

### One-time setup: the Play upload key

The release key stays the app signing key, so side-loaded and Play installs can update each other.
Play Console needs a separate upload key, which authenticates uploads only and can be reset if lost:

Run this from the repository root. It takes the JDK path from `Directory.Build.local.props`, the same
file the build uses:

```powershell
[xml] $local = Get-Content Directory.Build.local.props
$keytool = Join-Path $local.Project.PropertyGroup.JavaSdkDirectory 'bin\keytool.exe'
& $keytool -genkeypair -v -keystore masterwork-upload.keystore -alias upload -keyalg RSA -keysize 2048 -validity 10000
```

keytool asks for a new password and then for the certificate's name fields. The name fields
aren't shown to players, so a name and country are enough. Use a different password from the
release key's.

This creates `masterwork-upload.keystore` in the repository root, beside `masterwork-release.keystore`.
That's where `release.ps1` looks for both. `*.keystore` is gitignored. Back up both keystores and
their passwords outside the working tree.

## Publishing order

Publishing the app and the content together, for a content release that needs the new app:

1. **Modules GitHub release** (step 4), from its `main`, pushed. Nothing points at it yet, so players see no
   change.
2. **Merge the release branch into `main`.** The push deploys the web app. Wait for `Deploy web app`. GitHub
   deletes the merged branch, so if Masterwork-Modules' `modules.yml` names it in `TOOLS_REF`, change that to
   `main`, or every pull request's checks there fail.
3. **App GitHub release** (step 3), tagged on that merge.
4. **Catalog** (step 5). The push redeploys the site with the new content. From here on, an app older than
   the catalog needs can't list scenarios until it's updated.
5. **Stores** (steps 6 and 7), last, so a reviewer who installs a scenario gets the new content.

## 3. GitHub Release — Masterwork

Tag format: `v<VERSION>` (e.g. `v0.1.1`), matching `VersionPrefix`.

The release carries the two side-load artifacts and their checksums, never the Store or Play
packages. Draft the notes first and get them approved before running this.

```powershell
$a = "artifacts\<VERSION>"
gh release create v<VERSION> `
  "$a\Masterwork-<VERSION>-win-x64.zip" `
  "$a\Masterwork-<VERSION>-android.apk" `
  "$a\SHA256SUMS.txt" `
  --repo GameGhost/Masterwork `
  --title "v<VERSION>" `
  --notes-file <approved notes file>
```

Release notes template (see `v0.1.0`'s release for a full example):

```markdown
<One paragraph: what changed in this release and why, from a player's perspective.>

**Installing:**
- **Microsoft Store / Google Play**: <store links, once listed>.
- **Web**: <the flavor's web app address>, nothing to install.
- **Windows (portable)**: download `Masterwork-<VERSION>-win-x64.zip`, unzip anywhere, run
  `Masterwork.App.exe`. No separate .NET install needed (self-contained build).
- **Android (side-load)**: download the `.apk`, enable "install from unknown sources" for your
  browser/file manager, then open the file to install. It updates, and is updated by, the Google
  Play version: both are signed with the same key.

Scenarios download from inside the app (**New Game**).
```

## 4. Companion release — Masterwork-Modules

Only needed if module content changed since the last module release.

Check, pack and sign everything. `release.ps1 -ContentTag` (step 2) does this; to do it alone, run this from `Masterwork-Modules`, in your own terminal (it asks for the signing password):

```powershell
.\scripts\release.ps1 v<VERSION>
```

It runs the play check on every module ([passage-tests.md](passage-tests.md#the-play-check)), packs every
module, asset pack and voice pack, signs them, builds and signs the catalog, and fails unless
each file verifies as signed by the publisher the app pins. It refuses to run with uncommitted changes. To
publish the packages:

```powershell
$c = "..\Masterwork\artifacts\modules-v<VERSION>"
gh release create v<VERSION> `
  (Get-ChildItem $c -File | ForEach-Object FullName) `
  --repo GameGhost/Masterwork-Modules `
  --target main `
  --title "v<VERSION>" `
  --notes-file <approved notes file>
```

The thumbprint every bundle reports must match the flavor's pinned `PublisherThumbprint` in the app
repo (`MyFathersWorkTheme.cs` in `src/Masterwork.App.Theme.MyFathersWork/`). A mismatch means the app
will treat this release as coming from an unrecognized publisher and prompt on every install — the
two are one decision, so they move together or not at all.

> **If the signature format itself changed, everything must be re-signed.** A signature is only
> readable by builds that understand the envelope that produced it; an older one reads as
> `Invalid`, not as "unsupported". `ModulePacker verify` on a bundle built by the previous release
> is the check — if it reports anything other than `Valid`, re-run the signing above before
> publishing, and re-publish the catalog too. The app discards a cached catalog that fails to
> verify and refetches, so players don't need to do anything, but nothing will install until the
> published artifacts are re-signed.

The catalog that makes these installable from inside the app is published separately, in step 5 —
after this step, never before.

The voice packs ship here too. All four module bundles ship together even though `my-fathers-work-template` isn't a playable
scenario (it's a design/reference module) — since v0.2.0, every Modules release includes it
alongside the three scenarios rather than treating it as a separate, unbundled artifact.
`mwf-common-assets.mwassets` ships alongside them too — all four modules declare it as a
`dependencies:` entry in their own `manifest.yaml`, and load without the app's `missing_dependency`
warning only once it's installed.

The Modules repo's own release version doesn't need to track the app's version lockstep — only cut
one when module content actually changed. Each module bundle has its own `version` in its own
`manifest.yaml` (bumped via `scripts/repack.ps1 -Module <name> -IncrementVersion patch|minor|major`)
independent of the shared Modules-repo release tag — mention each bundle's own version in the
release notes (see the v0.2.0 release for the format) since they don't move in lockstep either.

## 5. Publish the download catalog

This is what makes the release installable from inside the app. It runs **after** step 4 — entries
are named by release tag, so publishing the catalog first would point players at files that aren't
uploaded yet.

Step 4 already built and signed the catalog, from the same files it packed. Upload those files, not repacked
ones: the catalog lists their exact hashes. From `Masterwork-Modules`, on an up-to-date `main`:

```powershell
$c = "..\Masterwork\artifacts\modules-v<VERSION>\catalog"
Remove-Item .catalog\* -Recurse
Copy-Item $c\* .catalog -Recurse
dotnet run --project ..\Masterwork\src\Masterwork.ModulePacker -- verifyfile .catalog\catalog.json   # Valid

git add .catalog/
git commit -m "catalog: v<VERSION>"
git push
```

Everything published here lives under `.catalog/` — `catalog.json`, its signature, and
`thumbnails/`. Grouping them keeps the repo root to module sources and build artifacts, and matches
the `.source/` convention already used for content that isn't itself a module.

Browse thumbnails are extracted from each module package (the image its manifest's `thumbnail.image`
names) and written to `.catalog/thumbnails/` — entries reference them by a path relative to the
catalog's own directory, so they must be committed along with it. Asset packs get none: they're never
browsed or installed directly, only pulled in as a module's dependency. The command also deletes any
other image in `.catalog/thumbnails/` (a retired module's art, or a `.png` replaced by a `.webp`), so
`git add .catalog/` stages those deletions and nothing the catalog no longer references stays published.

The catalog lists one
version of each package, so passing several versions of one pack (or module) keeps only the latest.

**Pushing the catalog publishes it.** Players never read it from GitHub: each flavor's site serves its
content from a copy deployed beside it (`https://myfatherswork.masterworkapp.com/api/content/...`).
The push runs Masterwork-Modules' `content-published` workflow, which sends a repository dispatch
that runs this repo's `Deploy web app` workflow. That stages the catalog, its signature, the
thumbnails and every package the catalog lists (downloaded from the releases and checked against the
catalog's hashes), and deploys. Allow a few minutes. The deploy fails, and the site keeps its previous
content, if a package is missing, doesn't match, or the total exceeds the Static Web Apps size limit;
check that run.

> **`.catalog/thumbnails/` is deliberately excluded from Git LFS** (see the modules repo's
> `.gitattributes`). The deploy reads them from a plain checkout, which holds an LFS *pointer file*
> rather than the object, so an LFS-tracked thumbnail would fail its hash check. Don't add these
> patterns back to LFS. Every other image in that repo (`*.webp`, and any remaining `*.png`) stays on LFS.

Each entry also carries a `thumbnail_sha256`. The app caches thumbnails by that hash, so a catalog
refresh that doesn't change the art re-downloads nothing — which matters, since the thumbnails are
by far the largest thing a browse view fetches.

**The order of the entries is the order players see.** It's the `$scenarios` list in
`Masterwork-Modules/scripts/release.ps1`: arrange it deliberately rather than alphabetically, and add a new
scenario there. Asset and voice packs come after; they're never listed on their own.

Each entry's hash and size are measured from the bundle bytes themselves, and its browse metadata
(title, description, languages, player count, playtime, dependencies) is read from that package's own
`manifest.yaml` — so nothing here is retyped by hand and nothing can drift from the content it
describes.

Two properties worth knowing:

- **Only republished entries need to move.** Entry paths start with the release tag, so a module that
  didn't change this cycle can keep pointing at the tag it was last published under. The
  script lists every package under the new tag; a partial release means building the catalog by hand
  (`ModulePacker catalog`, then `signfile`) and carrying the unchanged entries forward.
- **Rolling back is reverting the catalog commit.** The releases themselves stay put, so a rollback
  never removes content anyone already installed — it just stops offering the newer version. The
  revert's push redeploys the site like any other catalog push.
- **To redeploy without a catalog change**, run `Deploy web app` by hand from this repo's Actions tab.

## 6. Microsoft Store (Partner Center)

### One-time setup

1. In Partner Center, create the app and **reserve its store name exactly as the flavor's
   `StoreDisplayName`** (`Masterwork: My Father's Work`). Partner Center rejects a package whose
   `Properties/DisplayName` isn't one of the app's reserved names.
2. From **Product management → Product identity**, copy `Package/Identity/Name`,
   `Package/Identity/Publisher` and `Package/Properties/PublisherDisplayName` into the flavor's
   `StoreIdentityName`, `StorePublisher` and `StorePublisherDisplayName`
   (`src/WhiteLabel/MyFathersWork.props`), and commit them. They're identifiers, not secrets.
3. The first submission fixes the listing to bundles, which is what the script produces. Keep it that
   way: a listing can't switch between a single package and a bundle afterwards.

### Each release

Partner Center is <https://partner.microsoft.com/dashboard>. Its labels move around; the order below doesn't.

1. Open **Apps and games › Masterwork: My Father's Work** and choose **Start update** (or **Update**) on the
   product's overview. This makes a new submission that starts as a copy of the last one, so the age rating,
   pricing and privacy policy carry over.
2. **Packages**: drag in `artifacts\<VERSION>\Masterwork-<VERSION>.msixupload` and wait for it to validate.
   It lists x64 and arm64, version `<VERSION>.0`. Remove the old version's package if the page still shows it.
   - Each submission's version must be higher than the last, and the Store reserves the fourth part, so a
     resubmission with a changed package needs a version bump.
   - A warning about the restricted capability `runFullTrust` is expected.
3. **Store listings › English**: paste "What's new in this version", and bring the description into line with
   `docs/store-listing.md` if it changed. Replace screenshots that no longer look like the app.
4. **Submission options**: if it asks why the app declares `runFullTrust`: it's a desktop app (.NET MAUI on
   the Windows App SDK) that runs as an ordinary full-trust process. Leave publishing on "as soon as it
   passes certification".
5. **Submit for certification** ("Submit to the Store"). It usually takes from a few hours to three business
   days, and Partner Center emails the result.
6. When it's live, update the app from the Store on one machine, and check that the main menu shows
   `<VERSION>` and New Game lists the scenarios.

To check the package before uploading, run the Windows App Certification Kit (`appcert.exe`, from the full
Windows SDK). Partner Center runs the same certification on upload.

A Store install keeps its data in its package folder, `%LOCALAPPDATA%\Packages\<package family
name>\LocalState\` (log under `logs\`), separate from the portable build's. The two never share
saves, settings or modules.

## 7. Google Play

### One-time setup

Google's identity and device verification must finish before anything can be published.

1. **Create the app** in Play Console, titled `Masterwork: My Father's Work` (the listing title is a
   Console field; the installed name stays `ApplicationTitle`).
2. **Make the release key Play's app signing key**, so Play installs and side-loaded APKs carry the
   same signature and can update each other. Play has two keys:

   | Play Console name | Our key | SHA-256 fingerprint starts |
   |---|---|---|
   | App signing key (Google signs what it delivers with it) | `masterwork-release.keystore` | `E3:72:CA:28` |
   | Upload key (signs the AAB you upload) | `masterwork-upload.keystore` | `0C:FF:88:69` |

   Open **Protected with Play › Play Store protection › Manage Play app signing** (named "App
   signing" in older Console layouts). The page always shows an app signing key certificate: if no
   key was chosen, Play generated one. Compare its SHA-256 with the table:

   - **It matches `E3:72:CA:28`**: already done.
   - **It doesn't**: Play generated its own key. That can be changed until a release reaches open
     testing or production; closed testing doesn't lock it. Choose **Change key**, then the option to
     use your own key from a Java keystore. Download the `pepk.jar` and
     `encryption_public_key.pem` the dialog offers, then run this in your own terminal from the
     repository root (it asks for the release keystore's password, then the key's password, which
     is usually the same):

     ```powershell
     [xml] $local = Get-Content Directory.Build.local.props
     $java = Join-Path $local.Project.PropertyGroup.JavaSdkDirectory 'bin\java.exe'
     $downloads = "$env:USERPROFILE\Downloads"
     & $java -jar "$downloads\pepk.jar" --keystore=masterwork-release.keystore --alias=masterwork --output=release-key-export.zip --include-cert --rsa-aes-encryption --encryption-key-path="$downloads\encryption_public_key.pem"
     ```

     Upload `release-key-export.zip` in the same dialog, then delete it: it's the release key,
     encrypted so only Google can read it. **Register the upload key's certificate in that same
     dialog** (exported below). If you don't, Play makes the release key the upload key too.

   Then check the **Upload key certificate** on the same page. It must start `0C:FF:88:69`. If it
   shows the release key's `E3:72:CA:28` instead, choose **Request upload key reset** there and
   attach the upload certificate. Until the reset takes effect, Play accepts only bundles signed with
   the release key, which the script can produce:
   `./scripts/release.ps1 -Targets Aab -SkipTests -UploadKeyStore masterwork-release.keystore -UploadKeyAlias masterwork`.

   To export the upload certificate (it asks for the upload keystore's password):

   ```powershell
   [xml] $local = Get-Content Directory.Build.local.props
   $keytool = Join-Path $local.Project.PropertyGroup.JavaSdkDirectory 'bin\keytool.exe'
   & $keytool -export -rfc -keystore masterwork-upload.keystore -alias upload -file upload_certificate.pem
   ```

   To read a fingerprint from a signed file without any password:
   `& $keytool -printcert -jarfile artifacts\<VERSION>\Masterwork-<VERSION>-android.apk` (or `.aab`).
3. **App content**: privacy policy URL, no ads, all functionality available without an account, the
   content rating questionnaire, target audience, and the Data safety form, all from
   `docs/store-listing.md`.
4. **Closed test, required for a new personal account before production**: at least 12 testers opted
   in for 14 continuous days. Create a closed testing track, add testers (an email list or a Google
   Group), upload the AAB, share the opt-in link, then apply for production access from the
   Dashboard once the 14 days are up. Google asks how testers were recruited and what feedback
   changed.

### Each release

Play Console is <https://play.google.com/console>. Its labels move around; the order below doesn't.

1. Open the app, then **Test and release › Testing › Closed testing**, and **Manage track** on the track the
   testers are in. (Once the app has production access, use **Production** instead.)
2. **Create new release**, and upload `artifacts\<VERSION>\Masterwork-<VERSION>-android.aab`. Its version
   code (`ApplicationVersion`, step 0) must be higher than any already uploaded, to any track.
   - "Signed with the wrong key" means the upload key isn't the one Play has: see One-time setup, step 2.
3. **Release name**: `<VERSION>`. **Release notes**: the "What's new" text, at most 500 characters, between
   the language tags the box already holds.
4. **Next**, read the warnings (a missing deobfuscation file is only advice), then **Save**.
5. **Publishing overview › Send changes for review**. Nothing reaches testers until this is done.
6. In **App bundle explorer**, check the DEX optimization, shrinking and obfuscation percentages
   (Google Play expects at least 25% of each for an app this size).
7. When it's approved, update on a tester's device through the opt-in link, and check that the main menu shows
   `<VERSION>`.

A new release to the same closed track doesn't restart the 14 days: they count how long testers have been
opted in.

## 8. Post-release checklist

- Verify the Windows zip actually launches on a clean machine (or at minimum, unzip-and-run
  locally) — don't rely on the publish succeeding as proof it works.
- Verify the Android APK's signature (step 2) before it's linked from the release.
- Verify every content bundle's signature (step 4) — `ModulePacker verify` on each, expecting
  `Valid` and the pinned thumbprint. An unsigned or wrong-signer bundle isn't broken, but it makes
  every player acknowledge a prompt to install it.
- Verify the published catalog (step 5) — `ModulePacker verifyfile .catalog\catalog.json` must report `Valid`,
  the `Deploy web app` run it triggered must succeed, and
  `https://myfatherswork.masterworkapp.com/api/content/catalog.json` must serve the new catalog.
- If the release fixes a bug reported by a specific user, follow up with them once the real
  (non-debug, non-test-build) release artifact is out.
- Check `README.md` and any other docs for hardcoded version numbers or stale "latest release"
  claims that should now point at the new version.
