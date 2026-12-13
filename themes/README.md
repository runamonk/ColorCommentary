# Palettes

`palettes.json` is the list behind **New theme from palette**. Each palette is 16 Base16 colors;
the app turns one into a UI theme and a matching color scheme for Sublime Text or Sublime Merge.

The app ships with a copy, and checks this file on GitHub at most once a day when the picker opens,
so a palette added here shows up without a new release.

## Adding one

- From [tinted-theming/schemes](https://github.com/tinted-theming/schemes):
  `.\Import-Tinted.ps1 nord "gruvbox-dark-medium=Gruvbox Dark"` (upstream file name, then an optional name to show).
- By hand: add an entry with `name`, `author`, `variant` (`dark` or `light`) and `base00`–`base0F`.

Names must be unique. No `Dracula` here: that one's hand-made and lives in Merge's own Packages folder.

## Credit

Palettes imported from tinted-theming/schemes keep their authors in `author`. That repository is
MIT licensed, Copyright (c) 2022 Tinted Theming (https://github.com/tinted-theming).
Autobiography, Carbon, Xanth and Cobalt are this app's own, built from its window themes.
