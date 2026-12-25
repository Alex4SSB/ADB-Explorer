<p align="center">
  <img alt="ADB Explorer Logo" src="icons/Store_icon_2023.png" width="150px" />
  <h1 align="center">ADB Explorer</h1>
</p>


<p align="center">
	<a href="https://hosted.weblate.org/engage/adb-explorer/">
		<img src="https://hosted.weblate.org/widget/adb-explorer/resources/287x66-grey.png" alt="Translation status" /></a>
	<br></br>
	<a title="Platform" target="_blank">
		<img src="https://img.shields.io/badge/Platform-Windows%20%7C%20Linux-blue" alt="Platform" /></a>
 	<br></br>
	<a href="https://github.com/Alex4SSB/ADB-Explorer/issues">
		<img alt="Issues" src="https://img.shields.io/github/issues/Alex4SSB/ADB-Explorer" /></a>
	<a href="https://github.com/Alex4SSB/ADB-Explorer/releases">
		<img alt="Downloads" src="https://img.shields.io/github/downloads/Alex4SSB/ADB-Explorer/total" /></a>
	<a href="https://github.com/Alex4SSB/ADB-Explorer/commits">
  		<img alt="GitHub last commit" src="https://img.shields.io/github/last-commit/Alex4SSB/ADB-Explorer?label=Last%20commit"></a>
</p>

An interface to ADB that allows browsing, transferring, and editing of files with ease, in a modern and fluent app for Windows (built in WPF) and Linux (beta, built in Avalonia).



<p>
<a href="https://www.microsoft.com/store/apps/9PPGN2WM50QB"><picture>
  <source media="(prefers-color-scheme: dark)" srcset="https://get.microsoft.com/images/en-us%20dark.svg" />
  <img alt="Get it from Microsoft" width="300" src="https://get.microsoft.com/images/en-us%20light.svg" /></picture></a>
<a href="https://snapcraft.io/adb-explorer"><picture>
  <source media="(prefers-color-scheme: dark)" srcset="https://snapcraft.io/en/dark/install.svg" />
  <img alt="Get it from the Snap Store" width="266" src="https://snapcraft.io/en/light/install.svg" /></picture></a>
</p>

Portable Windows builds, `.deb` packages and Linux archives are on the [releases page](https://github.com/Alex4SSB/ADB-Explorer/releases).

<h2 align="left"/>Linux (beta)</h2>

**Snap** - currently in the `edge` channel, with `adb` included:

```bash
sudo snap install adb-explorer --edge
```

To let it find phones connected by USB:

```bash
sudo snap connect adb-explorer:adb-support
sudo snap connect adb-explorer:raw-usb
```

To copy to and from USB drives and other mounted disks:

```bash
sudo snap connect adb-explorer:removable-media
```

**Debian, Ubuntu and Linux Mint** - install and update with `apt` from the [APT repository](https://alex4ssb.github.io/ADB-Explorer/).

**Other distributions** - extract the `.tar.gz` from the releases page and run `adb-explorer` inside the folder. It requires `adb`, but not .NET.

<h2 align="left"/>ADB Platform-Tools</h2>

For a comprehensive list of all official ADB platform-tools versions from Google with download URLs and checksums, see [OFFICIAL_ADB_VERSIONS.md](OFFICIAL_ADB_VERSIONS.md).

<h2 align="left"/>Security</h2>

For information on reporting security vulnerabilities, please see our [Security Policy](SECURITY.md).

<h2 align="left"/>Translation</h2>
Help with translation is most welcome - please visit our translation project on Weblate: https://hosted.weblate.org/engage/adb-explorer/

<br></br>
<h2 align="left"/>App Files</h2>

* Windows (portable installs): `%LocalAppData%\AdbExplorer`
* Linux: `~/.config/adb-explorer`
* Linux (snap): `~/snap/adb-explorer/current/.config/adb-explorer`

The Microsoft Store version uses a package-private folder by default. You can keep using that location or choose a custom folder that remains on your PC after uninstall.

* settings.json - persistent settings file.

The settings file contains user app settings as well as other settings not directly accessible.
The file can be edited, but the format must be preserved.
An unrecognized entry will be overwritten.
The file can be deleted to restore app settings to their defaults.
