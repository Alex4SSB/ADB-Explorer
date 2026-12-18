# Draft comment for AvaloniaUI/Avalonia#23252

Reply to: "AFAIK, this API can only be implemented on Windows".
Sources checked 2026-12-18. Not posted.

---

The high contrast colours (and the high contrast state itself) can be read on Linux, too. Today Avalonia doesn't read either: `DBusPlatformSettings` only reads `color-scheme` and `accent-color`, so `ContrastPreference` is never `High` on X11/Wayland.

**Detecting high contrast**

- **GNOME 45+:** the Settings portal has `org.freedesktop.appearance` / `contrast` (`1` = high). Avalonia's `DBusPlatformSettings` already reads the neighbouring `color-scheme` and `accent-color` keys from the same portal.
- **Cinnamon, Xfce, MATE:** high contrast is a GTK theme (`HighContrast`, `HighContrastInverse`). On Linux Mint 22.3 the portal reports `contrast = 0` while that theme is active, so only the theme name tells you.
- **Firefox does both.** `widget/gtk/nsLookAndFeel.cpp` treats the system as high contrast when the portal `contrast` is 1 **or** the GTK theme name contains `HighContrast`: `mDBusSettings.mPrefersContrast || mSystemTheme.mHighContrast`.
- **KDE Plasma has no high contrast mode to detect.** There is no switch for it. High contrast means picking a colour scheme, and Breeze ships none (`KDE/breeze` `colors/`: BreezeClassic, BreezeDark, BreezeLight). xdg-desktop-portal-kde doesn't implement `contrast` (`src/settings.cpp`, which has `color-scheme`, `accent-color` and `reduced-motion`; no contrast change in its history). The `kdeglobals` `[KDE] contrast` key (0-10, default 7) is a frame-shading setting, not an accessibility preference (`plasma-workspace` `kcms/colors/colorsapplicator.cpp`). Qt agrees: since 6.10 it reports `Qt::ContrastPreference`, but only from GNOME/XDG sources. `QKdeTheme` just logs a contrast change, and `qdbuslistener.cpp` maps only the XDG `contrast` and GNOME `high-contrast` keys. On KDE, therefore, `NoPreference` is the correct answer, and the colours are still available (below).

**Reading the colours**

- **GTK 3:** every theme, the built-in `HighContrast` included, defines public named colours (`gtk/theme/*/_colors-public.scss`). They map onto the eight members proposed here:

  | Proposed member | GTK named colour |
  |---|---|
  | Window | `theme_base_color` / `theme_bg_color` |
  | WindowText | `theme_text_color` / `theme_fg_color` |
  | Highlight | `theme_selected_bg_color` |
  | HighlightText | `theme_selected_fg_color` |
  | GrayText | `insensitive_fg_color` |
  | HotLight | a label's `:link` state colour (there is no `link_color` named colour) |
  | ButtonFace / ButtonText | `theme_bg_color` / button foreground (a GTK button paints its face with a `background-image`, so `background-color` is transparent) |

  Firefox already resolves the CSS system colours `Window`, `WindowText`, `Highlight`, `HighlightText` and `GrayText` from GTK style contexts this way (`nsLookAndFeel.cpp`, `NativeGetColor`). That is how `forced-colors` gets real values on Linux. Avalonia.X11 already loads GTK 3 optionally for native dialogs (`src/Avalonia.X11/NativeDialogs/Gtk.cs`), so no new dependency is needed.
- **KDE:** the colour scheme is available **through the same Settings portal** Avalonia already uses. xdg-desktop-portal-kde exposes every `kdeglobals` group as `org.kde.kdeglobals.<group>` (`src/settings.cpp`, `KDEGlobalsSettings`), for example `org.kde.kdeglobals.Colors:Window` / `BackgroundNormal`, `ForegroundNormal`, `ForegroundInactive`, `ForegroundLink`, plus `Colors:Selection` and `Colors:Button`. That covers all eight members. Values arrive as the config strings (`"r,g,b"`). When the palette changes, the portal emits a single `SettingChanged` for `org.kde.kdeglobals.General` / `ColorScheme`, and the consumer then re-reads the `Colors:*` groups. KDE's own Qt integration does the same (`globalSettingChanged`, `PaletteChanged`). The portal's autotests cover reading `org.kde.kdeglobals.*` groups (`autotests/settingsportaltest.cpp`).
- **macOS / browser** (for the follow-up mentioned in the issue): AppKit's semantic `NSColor`s (`windowBackgroundColor`, `textColor`, `selectedContentBackgroundColor`, `linkColor`, `disabledControlTextColor`, `controlColor`, `controlTextColor`) follow "Increase contrast". In the browser, CSS system colours (`Canvas`, `CanvasText`, `Highlight`, `HighlightText`, `GrayText`, `LinkText`, `ButtonFace`, `ButtonText`) hold the forced colours while `forced-colors: active` matches.

**Measured on Linux Mint 22.3 Cinnamon** (xdg-desktop-portal 1.20, settings backends xapp and gtk, portal version 2), after switching the theme to HighContrast in System Settings:

- `org.freedesktop.appearance` `contrast` stays `0`, and `color-scheme` stays `0`.
- The portal does expose `org.gnome.desktop.interface` `gtk-theme`, which mirrors Cinnamon's setting. It changed to `'HighContrast'` and emitted `SettingChanged` both on the switch and on the switch back. So Avalonia can detect high contrast on Cinnamon over the D-Bus connection it already has, with no GTK and no gsettings.
- While HighContrast is active, `accent-color` is reported as `(-1, -1, -1)`, which means unset.
- GTK 3 returned real values from the active theme (`/usr/share/themes/HighContrast`), for example `theme_text_color #000000`, `theme_base_color #ffffff`, `theme_selected_bg_color #1b6acb`, `theme_selected_fg_color #ffffff`, `insensitive_fg_color #929495`, link `#1b6acb`. The built-in `HighContrastInverse` returns its own set (`theme_text_color #ffffff`, `theme_base_color #2d2d2d`, …).

**Measured on Ubuntu with GNOME Shell 50.1** (Wayland, xdg-desktop-portal-gnome 50.0), after turning on Accessibility → High Contrast with dark style on:

- `org.freedesktop.appearance` `contrast` changed `0 → 1` and back, emitting `SettingChanged` each time.
- The portal's `org.gnome.desktop.interface` `gtk-theme` changed to `'HighContrast'` (from `'Yaru-dark'`) and emitted `SettingChanged`, even though the gsettings key itself stayed `'Yaru-dark'`. So the theme-name check gives the same answer on GNOME as the `contrast` key.
- `color-scheme` stayed `1` (prefer dark) and the accent colour was unchanged, yet GTK 3 drew the light `HighContrast` theme: text `#000000` on `#ffffff`, selection `#1b6acb`, the same values as Mint. With high contrast on, `color-scheme` doesn't tell you whether the high contrast colours are light or dark; the colours themselves do. This is the same problem as the Win32 `"White"` name check, and reading the colours solves it.

So the data exists on Windows, Linux (GTK and KDE) and macOS, and in the browser. Putting it in `PlatformColorValues` saves each theme library from reimplementing GTK/portal/kdeglobals parsing, which is harder to do well than one `GetSysColor` call on Windows. A minimal first step would be setting `ContrastPreference = High` on Linux from the portal `contrast` key (with Firefox's theme-name fallback). I'm happy to open that as a PR.

---

## References (for the poster, not the comment)

- Avalonia `src/Avalonia.FreeDesktop/DBusPlatformSettings.cs` @12.2.2, lines 41-120
- Firefox `widget/gtk/nsLookAndFeel.cpp` (mozilla-firefox/firefox main): contrast DBus key ~L197, `UseAccessibilityTheme` ~L1141, `HighContrast` name check ~L2196, colour mapping ~L680-L900
- KDE/xdg-desktop-portal-kde `src/settings.cpp`: `FdoAppearanceSettings` ~L205-L310 (no contrast), `KDEGlobalsSettings` ~L312-L491
- GNOME/gtk `gtk-3-24` `gtk/theme/HighContrast/`, `gtk/theme/Adwaita/_colors-public.scss`
- Mint checks done 2026-12-18 (scratchpad scripts hc_probe.sh, hc_toggle.sh, hc_colors.py). The theme was switched to HighContrast for a few seconds and restored to its original value.
- Still unverified:
- Ubuntu/GNOME 50 checks done 2026-12-18 (hc_gnome.sh). High contrast was turned on and then restored to off. The laptop's Ubuntu host key is pinned in `~/.ssh/known_hosts_ubuntu_laptop` (fingerprint confirmed by the user).
  - KDE (no live system; researched only). A high contrast colour scheme from KDE Store would still appear only as ordinary Colors:* values, which is fine. Still unverified: high contrast colour scheme ("Breeze High Contrast") shows up in `Colors:*` through the portal
