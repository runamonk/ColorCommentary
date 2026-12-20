# Default themes

Each file in this folder is one of the app's default themes. It holds the palette's 16 Base16 colors
(`colors`), the color scheme (`scheme`), and the UI theme for Sublime Text (`text`) and Sublime Merge
(`merge`). File names match the theme's `name`.

The app embeds these files in the build and writes them into a `ColorCommentary` package in each
program's `Packages` folder, so installed copies get the defaults from the version they have.
Themes you save yourself live in `Packages\User` and stay separate.

When running from a repository build, **Save as… ▾ → Save default** writes an edited default theme back
to its own JSON file here. Preview the result, then commit the file.

## Adding one

Add a JSON file with a unique `name`, `author`, `variant` (`dark` or `light`), `base00`-`base0F` colors,
and the `scheme`, `text` and `merge` objects. Palette colors are referred to by name so changing one
recolors everything that uses it.

No `Dracula`: that one is hand-made and lives in Merge's own Packages folder.

## Credit

Default themes built from [tinted-theming/schemes](https://github.com/tinted-theming/schemes) keep their
authors in `author`. That repository is MIT licensed, Copyright (c) 2022 Tinted Theming
(https://github.com/tinted-theming). Autobiography, Carbon, Xanth and Cobalt are this app's own, built
from its window themes.
