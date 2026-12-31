# Asset provenance

This project packages a visual theme for the Masterwork app matching the look of the original
*My Father's Work* app, published by Renegade Game Studios.

The images under `AppIcon/` and `wwwroot/images/` are copied or modified from Renegade Game
Studios' own community-resources release for *My Father's Work*:

<https://renegadegamestudios.com/blog/my-fathers-work-app-update-community-resources/>

The release page names no licence. It says the files are released "so that interested community
members can continue companion app development efforts independently". Until Renegade Game Studios
states terms, this project treats the material as CC BY-NC-SA 4.0: credited, non-commercial and shared
alike. That is this project's own working assumption, not a licence Renegade Game Studios has given.

The reference source itself (the full asset/project archive) is not mirrored here — only the specific
files this theme actually uses, cherry-picked per screen. That is a deliberate, documented exception to
this repo's general rule against committing reference material (see this repo's own `CLAUDE.md`).

Some files under `wwwroot/images/ui/` (`button_brown.webp`, `button_green.webp`, `button_red.webp`,
`button_question.webp`, `slider_base.webp`, `slider_button.webp`, `checkbox_outline.webp`,
`checkbox_checkmark.webp`, `input_small.webp`, `input_large.webp`, `button_back_orange.webp`, `button_forward_orange.webp`,
`arrow_left.webp`, `arrow_right.webp`, `radio_selected.webp`, `radio_unselected.webp`),
`wwwroot/images/backgrounds/` (`border.webp`, `panel_general.webp`, `panel_general_small.webp`),
`wwwroot/images/module-select/` (`hub-section-border.webp`, `leather-background.webp`), and
`wwwroot/images/help/` (`popup-parchment-border.webp`) were copied from `my-fathers-work-template`'s (or, for `input_large.webp`, `radio_selected.webp` and
`radio_unselected.webp`, `mwf-common-assets`')
already-cropped/processed versions of the same underlying Renegade Game Studios source art
(`Masterwork-Modules` repo) rather than re-derived from `Reference/` directly — same provenance,
just via an already-processed copy.

`wwwroot/images/module-select/tile-border-inactive.webp` and `tile-border-active.webp` are a
different case: they were moved here from the `cost-of-disease` module's own `assets/images/`
(`Masterwork-Modules` repo), not from the RGS community release. These were
module-specific per-tile borders that became theme-owned defaults instead (any module can still
supply its own via `ModuleThumbnail.BorderInactive`/`BorderActive`, just not consumed by the app's
default rendering yet).

Every image under `wwwroot/images/` except `myfatherswork-logo-1024x1024.png` was re-encoded as
WebP from the PNG of the same name (the files named above were PNGs when copied), with nothing
else changed: lossy at quality 90 for
the photographic art (`backgrounds/` `manor-combined`, `mountain`, `sky-dome`, `village`,
`panel_general`, `panel_general_small`; `help/popup-parchment-border`;
`module-select/leather-background`), lossless for the rest (`backgrounds/border`,
`backgrounds/vignette`, the three `module-select/` borders, and everything in `ui/`).
`myfatherswork-logo-1024x1024.png`, `logo.png` and `logo-192.png` stay PNG.

`wwwroot/fonts/germania-one-v21-latin-regular.woff2` and
`wwwroot/fonts/averia-libre-v16-latin-regular.woff2` are Google Fonts (SIL Open Font License) — an
unrelated, separately-licensed source, copied here (also via `my-fathers-work-template`, which
bundles the full family) purely for visual consistency between in-game chrome and the app's own
shell, not part of the RGS asset exception above. Their licences, with the copyright notices, are beside
them: `OFL-GermaniaOne.txt` and `OFL-Averia.txt`.

## Audio assets

`wwwroot/audio/main-menu-theme.ogg`, `wwwroot/audio/shell-transition.ogg`, and
`wwwroot/audio/click.ogg` are copied unmodified from the same Renegade Game Studios
community-resources release cited above:

- `main-menu-theme.ogg` ← `Assets/SFX/Fathers work Title theme.ogg`
- `shell-transition.ogg` ← `Assets/SFX/New_8_April/welcome to my fathers work-window.ogg`
- `click.ogg` ← `Assets/New SFX/click-to-continue.ogg` — same source file as
  `my-fathers-work-template`'s own `assets/audio/sfx/click.ogg` (`Masterwork-Modules` repo), copied
  separately here since module `audio://` resolution never reaches into the app theme project's own
  assets (see that module's own `NOTICE.md`). Used for app-chrome button clicks (Options dialog,
  confirm dialogs, New Game/Continue pages, pause bar) — a currently-loaded module's own
  `audio.sfx.click` bucket overrides this where app chrome sits on top of an active module.

Same provenance and licensing posture as the images above — individual files copied/modified as
needed from the community release, not the reference archive itself.

CSS and any other original content in this project are Masterwork's own work.
