# Changelog

What changed for people who use Paddock. Newest first.

## 1.0.0

The first numbered release: everything Paddock already did, with the way it
is used day to day brought up to the same standard.

### Paddocks
- **Resize from any edge or corner**, not only the bottom-right grip. Edges
  snap to the screen and to neighbouring paddocks; hold **Alt** while moving
  or resizing to place a paddock freely.
- **Select icons** as on the desktop: click, Ctrl+click, Shift+click, Ctrl+A.
  The arrow keys move between icons, **Enter** opens what is selected, **Esc**
  lets go, and a whole selection can be dragged out at once.
- **F2** renames the paddock the pointer was last used in.
- **Titles "on hover" now work**: the title fades in while the pointer is on
  the paddock. (Paddocks that had this setting keep showing their title, as
  they always did in practice. New paddocks show it too.)
- **Rolled-up paddocks can open on hover** (Settings → Open rolled-up
  paddocks): rest the pointer on one and it opens until you move away.
- A locked paddock shows a small padlock and no longer offers to resize.
- A thin scroll bar that floats over the icons instead of taking a column.

### Around the paddocks
- **Settings is rebuilt**: one window, every change applies immediately,
  the hide/show shortcut is set by pressing it, and Settings says so when
  another program already owns that shortcut.
- **Quick Guide**: shown once the first time Paddock runs, and available from
  the tray menu and Settings.
- **Starting Paddock again** while it is running opens Settings (and brings
  hidden paddocks back) instead of doing nothing.
- Questions and notices appear in Paddock's own look rather than grey system
  boxes. Windows have dark title bars in the dark theme.
- **Theme → Match Windows** follows the light/dark setting of Windows.
- The tray menu is drawn in the theme, shows the hide/show shortcut, and
  gathers the folders and the log under **Troubleshooting**.
- Paddock has an icon of its own.

### Under the hood
- `settings.json` is at version 2; older files are upgraded when read.
- Releases are built from a version tag by `.github/workflows/release.yml`,
  after the same unit and desktop tests every push gets.
