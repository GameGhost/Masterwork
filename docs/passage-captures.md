# Passage captures

`scripts/capture-passages.cs` opens chosen passages of a module in the real web app and saves screenshots
of them, with one page that shows them side by side. It's for looking through a module's screens after a
change, in every locale and at a phone and a desktop size. It checks nothing about how they look.

## Running it

```powershell
dotnet run scripts/capture-passages.cs -- <module-directory> [asset-pack-directory ...] [--out <directory>] [--browser <channel>]
```

For the template, with the two repos side by side:

```powershell
dotnet run scripts/capture-passages.cs -- ../Masterwork-Modules/my-fathers-work-template ../Masterwork-Modules/mwf-common-assets
```

Pass the asset packs the module depends on. The script builds and starts the web app itself, and packs the
module from its source as it is now, so nothing needs building or packing first. It uses the installed
Microsoft Edge, or Chrome with `--browser chrome`.

The images and `index.html` go in `artifacts/captures/<module id>/`, which git ignores, or in the `--out`
directory. Never commit them. A new run writes over the last one, so give `--out` to keep both and compare. It
doesn't delete images, so those of passages no longer listed stay in the directory, off the page.

| Exit code | Meaning |
|---|---|
| 0 | Every passage was captured |
| 1 | A capture failed twice. It's reported, on the page too, and the rest are still captured |
| 2 | Bad arguments, or a file that can't be read, a list with a mistake in it included |

## The list

Each module keeps its own list, in a `*.mwcaptures.yaml` file anywhere in its directory, by convention
`<module>.mwcaptures.yaml` beside its project file. It's never packed.

```yaml
format: 'mwcaptures/0.1'
captures:
- name: 'Hub, late years'
  start: Showcase_Hub_Late
  vars: { demoRound: 9 }
- name: 'Setup popup'
  start: Example_Entry
  popup: { key: Showcase_Popups_OkayCancel, layout: 'setup' }
```

| Field | Required | Description |
|---|---|---|
| `name` | yes | What the capture shows, unique in its file |
| `start` | yes | The passage to open. One that goes on to another passage (`goto`) from the listed state is a failure |
| `vars` | no | Variables to set before the passage renders, as in a passage test ([Values](passage-tests.md#values)). Any other starts at its declared default |
| `popup` | no | A popup to open first, by the restext key of its label |

- **A popup that displays by itself is captured open**, with nothing to say in the list. To see the passage
  without it, set the variable that holds it back.
- **`popup:` opens one that has a label.** When several have the same label, add the `layout:` of the one
  meant, as above. A popup inside another popup can't be named.
- **Random draws can't be pinned**, because a save doesn't hold their results. They come from a fixed seed,
  so they're the same in every run and locale until the passage's draws change.
- **`rename` renames the passages and restext keys in a list**, but not its variables, as with passage tests
  ([renames.md](renames.md)).

## What is captured

| Size | Viewport | Pixel ratio |
|---|---|---|
| Phone | 390×844, touch | 2 |
| Desktop | 1280×720 | 1 |

The app scrolls a long passage or popup inside its frame, so one that doesn't fit gives several images, each
scrolled further down. Animations are captured finished.

## What fails a capture

- The passage or its popup doesn't open, or the app shows an error or a warning instead.
- An image or a font on the screen is missing or doesn't load. The report names each one: an image by its title
  or asset, a font by its family, weight and style. Images that CSS draws, such as backgrounds, aren't checked.

A capture that fails is tried once more, in a new tab, and is reported as failed only if that fails too. The
first failure is printed as `retrying`, with its reason. One whose passage can't be played from its listed state
isn't tried again, since it would fail the same way.

## How a passage is opened

As a player would resume it. The script uploads the packed module on Manage Modules. For each capture it plays
the passage in the engine from the listed state, puts the resulting save in the browser's storage through the
app's own save store, and resumes it on Continue. The app has no route or setting for this. The interface is in
the capture's locale when the app has it.

Starting the app and installing the module takes most of a minute, then each capture a few seconds: the
template's 15 passages, 60 captures, take about three and a half minutes.
