# Plan: Avalonia PR to detect high contrast on Linux

Status: plan only (nothing opened upstream). Researched against Avalonia tag `12.2.2`
and FluentAvalonia `master`, 2026-12-18.

## 1. Current state

### Avalonia

- `src/Avalonia.Base/Platform/PlatformColorValues.cs:17-21` — `enum ColorContrastPreference { NoPreference, High }`;
  `:39` — `PlatformColorValues.ContrastPreference { get; init; }`.
- `src/Avalonia.FreeDesktop/DBusPlatformSettings.cs` is the Linux `IPlatformSettings`, bound as a
  singleton by both `src/Avalonia.X11/X11Platform.cs:114` and `src/Avalonia.Wayland/WaylandPlatform.cs:86`.
  - `:24-26` — opens `org.freedesktop.portal.Settings` and watches `SettingChanged`.
  - `:41-76` — reads only `org.freedesktop.appearance` `color-scheme` and `accent-color`
    (with the v1 `Read` / v2 `ReadOne` split).
  - `:90-103` — `SettingsChangedHandler` handles only those two keys.
  - `:105-120` — `BuildPlatformColorValues` never sets `ContrastPreference`.
  - **Conclusion: `ContrastPreference` is always `NoPreference` on Linux.** A code search of the repo
    for `ContrastPreference` hits only Win32, macOS (Native), iOS, Android, Browser and the ControlCatalog sample.
- Reference behaviour: `src/Windows/Avalonia.Win32/Win32PlatformSettings.cs:61-78` sets `High` and picks
  `ThemeVariant` Light only for the "White"/Desert scheme, otherwise Dark.

### Signals on Linux desktops

| Desktop | Signal | Notes |
|---|---|---|
| GNOME 45+ (xdg-desktop-portal-gnome) | portal `org.freedesktop.appearance` `contrast` (uint: 0 none, 1 high) | Key added to the Settings portal spec in xdg-desktop-portal 1.17/1.18; backed by `org.gnome.desktop.a11y.interface high-contrast`. Emits `SettingChanged`. |
| KDE Plasma 6 (xdg-desktop-portal-kde) | **No** HC mode at all (no toggle, no Breeze HC scheme; Qt 6.10's `QKdeTheme` reports none either). **No** portal `contrast` (master `src/settings.cpp` has only `color-scheme`, `accent-color`, `reduced-motion`) | But all `kdeglobals` groups (incl. `Colors:*`) are exposed as `org.kde.kdeglobals.<group>` through the same portal. |
| Cinnamon / Linux Mint 22.3 (xdg-desktop-portal-xapp) | portal reports `contrast` = 0 even in HC (verified on Mint 22.3). HC = GTK theme `HighContrast` / `HighContrastInverse` (`org.cinnamon.desktop.interface gtk-theme`) | Only a theme-name heuristic works here. |
| Xfce / MATE (xapp or gtk portal backend) | No portal contrast; HC is a GTK theme (`HighContrast`, xsettings `Net/ThemeName`) | Same heuristic as Cinnamon. Unverified. |

### Existing upstream discussion

- No issue or PR asks for Linux high contrast. Searches: "high contrast linux", "ContrastPreference",
  "high contrast freedesktop".
- Related: #9913 (closed PR that added accent colour and dark mode platform settings, the origin of
  `DBusPlatformSettings`); #23252 (open, 2026-12-17, asks for HC system *colours* in `PlatformColorValues`;
  maxkatz6 replied that this is Windows-only and apps should call `GetSysColor`). This argues for keeping the
  Linux PR to the **boolean** contrast flag and not adding a colour palette.
- #22051 (open, Adwaita/GTK theme package): unrelated, but shows interest in GTK integration.

### FluentAvalonia

- `FluentAvaloniaTheme.axaml.cs:54` doc remark: the HC theme "will only resolve here on Windows".
- `:240-242` — `OnPlatformColorValuesChanged` already maps `ContrastPreference.High` → `HighContrastTheme`
  on every platform, so **live changes work as soon as Avalonia reports High**.
- `:296-330` — `ResolveLinuxSystemSettings` (startup) calls its own `LinuxThemeResolver.TryLoadSystemTheme()`
  first and only falls back to `GetThemeFromIPlatformSettings` (`:332`, which does check contrast) when that
  returns null. The resolver returns Light/Dark from theme names, so **at startup HC is masked** on Linux.
- `:173-177` / `FluentAvaloniaTheme.windows.cs:68-104` — `SystemColor*Color` resources are filled only on
  Windows (via WinRT `UISettings.UIElementColor`). On Linux the `HighContrastTheme` dictionary keeps its
  static defaults.
- FA changes needed (separate PR to amwx/FluentAvalonia):
  1. In `ResolveLinuxSystemSettings`, check `platformSettings.GetColorValues().ContrastPreference == High`
     before `LinuxThemeResolver`.
  2. Update the `:54` remark.
  3. Optional: fill `SystemColor*` on Linux. Out of scope upstream for now (no standard API; see #23252);
     apps like ADB Explorer keep doing it from GTK palettes (`ADB Explorer.Avalonia/Services/LinuxHighContrast.cs`).

## 2. Proposed change (Avalonia)

All in `src/Avalonia.FreeDesktop/DBusPlatformSettings.cs`; no public API change.

### Part A — portal `contrast` (core of the PR)

- New field `private ColorContrastPreference? _contrast;`
- `TryGetContrastAsync(Settings)` mirroring `TryGetAccentColorAsync`: read
  `("org.freedesktop.appearance", "contrast")` with the same v1/v2 handling, map `1` → `High`, anything else
  → `NoPreference`; `DBusExceptionBase` (key missing on old portals/backends) → `null`.
- `TryGetInitialValuesAsync`: await it alongside the other two.
- `SettingsChangedHandler`: add `case ("org.freedesktop.appearance", "contrast", var c)`.
- `BuildPlatformColorValues`: take the contrast; set `ContrastPreference`. Consider refactoring the 4-way
  tuple switch into a builder with `init` properties, since a third optional input makes the switch 8 cases.
- Theme variant while High: keep the portal's `color-scheme` (GNOME's HC is light unless dark style is set).
  No name heuristic needed, unlike Win32.

### Part B — GTK theme-name fallback (separate commit; ask maintainers first)

Covers Cinnamon/Mint, Xfce, MATE, where the portal says 0.

- Source: portal key `org.gnome.desktop.interface` `gtk-theme` is readable through the same Settings portal
  on most backends (xapp exposes the Cinnamon value under that namespace — **verify on Mint**; otherwise read
  `org.cinnamon.desktop.interface`). Avoid a GSettings/GTK dependency; stay on the existing DBus connection.
- Rule: theme name starts with `HighContrast` (case-insensitive) → `High`; `HighContrastInverse` → also set
  `ThemeVariant = Dark` when `color-scheme` is "no preference".
- Precedence: portal `contrast` == 1 wins; fallback only when the portal key is missing or 0.
- Watch `SettingChanged` for the theme key too, so switching themes updates live.
- Alternative if maintainers dislike heuristics: expose nothing and document it; apps keep their own detection.

### API surface touched

- None public. Behaviour change: `IPlatformSettings.GetColorValues().ContrastPreference` and
  `ColorValuesChanged` on X11/Wayland. Consumers that branch on `High` (FluentAvalonia, Semi.Avalonia,
  `SimpleTheme`/`FluentTheme` if any) will start switching on Linux — mention in release notes.
- ControlCatalog `PlatformSettingsPage` already shows `ContrastPreference`; no change needed.

## 3. Tests

- `DBusPlatformSettings` is `internal` and constructs its DBus connection itself; there are no unit tests for
  it today. Proposal: extract the pure mapping (`ToContrastPreference(uint)`, `IsHighContrastThemeName(string)`,
  `BuildPlatformColorValues`) as `internal static` and test them in `tests/Avalonia.FreeDesktop.UnitTests`
  (create if absent; check `InternalsVisibleTo`).
- Manual matrix for the PR description:
  - GNOME 46+ (Ubuntu 24.04): Settings → Accessibility → High Contrast on/off, live, ControlCatalog Platform
    Settings page shows High/NoPreference.
  - `gdbus call --session --dest org.freedesktop.portal.Desktop --object-path /org/freedesktop/portal/desktop
    --method org.freedesktop.portal.Settings.ReadOne org.freedesktop.appearance contrast` to show the raw value.
  - KDE Plasma 6, Mint 22.3 Cinnamon (Part B), Xfce (Part B).
  - Portal absent / old portal (v1): no exception, `NoPreference`.

## 4. Open questions for maintainers

1. Is a GTK theme-name heuristic acceptable in `DBusPlatformSettings`, or only the portal key?
2. If accepted: read `org.gnome.desktop.interface gtk-theme` via the portal only, or also DE-specific
   namespaces (`org.cinnamon.desktop.interface`, Xfce xsettings)?
3. When High is set and `color-scheme` is 0, should `ThemeVariant` stay Light (portal semantics) or be inferred?
4. Any appetite for Linux HC colours (follow-up to #23252), e.g. from GTK `@theme_bg_color` etc.? Expected
   answer: no; keep it out of this PR.
5. Target branch: `master` (12.x) only, or backport to 11.3?

## 5. Suggested order

1. Open a short issue ("Linux: ContrastPreference is never High") linking this analysis; ask Q1–Q2.
2. PR with Part A + unit tests.
3. Part B per the answer.
4. FluentAvalonia PR (startup check + doc remark), referencing the Avalonia PR.
5. In ADB Explorer: once both ship, `DesktopAppearance.cs` can drop the portal part of its own detection;
   the GTK palette fill in `LinuxHighContrast.cs` stays.
