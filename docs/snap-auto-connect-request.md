# Snap Store request: auto-connect the USB interfaces

Post as a new topic in the forum's [privileged-interfaces](https://forum.snapcraft.io/c/store-requests/privileged-interfaces/27)
category, in its template (requests elsewhere, or in another format, aren't reviewed).

Post it only once a snap with the "No access to USB" card is in the store: the text mentions it.

**Title:** Auto-connect adb-support and raw-usb for adb-explorer

## Post

```
name: adb-explorer
description: A graphical file manager for Android devices, connected by USB or Wi-Fi through
  ADB. It browses, copies, renames and deletes files on the device, and manages its apps.
snapcraft: https://github.com/Alex4SSB/ADB-Explorer/blob/master/snap/snapcraft.yaml
upstream: https://github.com/Alex4SSB/ADB-Explorer
upstream-relation: author and maintainer
plugs:
  adb-support:
    request-type: auto-connection
    reasoning: The snap ships Ubuntu's adb and runs its server, which opens the phone's USB
      device. Working with a phone over USB is the core function of the app. The interface
      also sets the udev permissions for the phone vendors it knows.
  raw-usb:
    request-type: auto-connection
    reasoning: adb-support covers a fixed list of USB vendor IDs, and some Android vendors
      aren't in it, for example vivo (2d95), Nokia/HMD (2e04) and Meta Quest (2833). For their
      devices, raw-usb is the only interface that gives adb access. The app only reaches USB
      through adb, which uses only devices that offer an ADB interface.
```

Store page: https://snapcraft.io/adb-explorer (strict confinement, currently in edge, amd64 and arm64).

Without these interfaces, a phone plugged in by USB doesn't show up until the user runs
`sudo snap connect` for each. The app checks `snapctl is-connected` and shows those commands on its
Devices page until they're connected. A phone also has to have USB debugging turned on, and asks its owner to
approve the computer, before adb can read anything from it.

The project has been on GitHub since June 2021, with over 1,000 stars and about 64,000 downloads of
its releases. The Linux version is new and in beta. Snaps are built and uploaded by GitHub Actions
with every release.

The review criteria list `*-support` interfaces as never granted. Does that include adb-support? It was
auto-connected for similar snaps before: android-platform-tools (t/43277), ubports-flasher (t/29267),
clickable (t/43366) and scrcpy (t/11219). If it does, please consider raw-usb by itself:
on Ubuntu 26.04, a phone was found with only raw-usb connected, since systemd's own udev rules already give the
logged-in user access to devices with an ADB interface. Distributions without such a rule still need adb-support's.

`removable-media` isn't part of this request; users can connect it by hand.
