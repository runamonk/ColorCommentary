# Color Commentary

Edits Sublime Text and Sublime Merge themes and color schemes without hand-editing JSON.

## What it does

- Finds Sublime Text and Sublime Merge, installed or portable, and lists every UI theme and color
  scheme they can see, including the built-in ones inside `.sublime-package` files.
- Shows each variable, global and rule with a swatch of the color it works out to. Sublime's color
  language is understood: hex, names, `rgb()`, `hsl()`, `hwb()`, `var()`, and `color()` with
  `alpha`, `lightness`, `saturation`, `blend`, `blenda` and `min-contrast`.
- Change a value by typing or with the color picker. Everything built on it updates, and so does the
  preview: a mock editor and diff, or a mock Merge window for Merge themes.
- A mistake marks the box red and says what's wrong; the rest keeps working.

## New themes

- **New…** makes a UI theme and a matching color scheme from a palette: Nord, Gruvbox, Tokyo Night,
  Catppuccin, Solarized and more. For Merge it also writes the settings that tie the scheme to the theme.
- Both refer to the palette's 16 colors by name (`base00`–`base0F`), so changing one later recolors
  everything that uses it.
- The UI theme extends Sublime's own Default or Merge theme, so it needs no images of its own.
- The palettes live in [themes/palettes.json](themes/palettes.json). The app ships with a copy and
  checks that file on GitHub at most once a day, so adding a palette there needs no new release.
- A name that's already taken anywhere is refused, so nobody's hand-made theme gets written over.

## Saving

- Built-in and installed themes are never changed. **Save as…** writes your own copy into the
  `Packages\User` folder:
  - a UI theme becomes a small file that `extends` the original with only the variables you changed;
  - a color scheme is saved as a full copy;
  - for Merge, the matching `<Area> - <theme>.sublime-settings` files are copied too, so the diff and
    commit colors come along.
- **Save** (Ctrl+S) updates a theme that's already yours. The first save keeps a `.bak` of the file.
- **Use it** switches Sublime to the theme or scheme. Sublime picks up the change on its own.
- **Revert** drops everything you haven't saved; the ↺ beside a row drops just that one.

## Keys

- Ctrl+S saves, Ctrl+F jumps to the filter, F5 reloads from disk.

## Settings

- Folder overrides for each program, if it lives somewhere unusual.
- Checks GitHub for updates once a day (or with the circle arrow) and installs them.
- Settings live in `%LOCALAPPDATA%\ColorCommentary`.

## Building

```
dotnet build ColorCommentary.slnx -c Release
dotnet test tests/ColorCommentary.Tests
publish.cmd
```

Releases are built by GitHub Actions when a `v*` tag is pushed.
