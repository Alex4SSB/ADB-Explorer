#!/bin/bash
# Reads changed paths on stdin, one per line, and prints which jobs of tests.yml they affect, as
# "<job>=true|false" lines for $GITHUB_OUTPUT. A path no rule knows affects every job.
families=false shared=false wpf=false avalonia=false

while IFS= read -r path; do
  case "$path" in
    *.csproj | scripts/check-package-families.py) families=true ;;
  esac

  case "$path" in
    '' | *.md | */THIRD-PARTY-NOTICES.txt | LICENSE | FUNDING.yml | release-key.asc | .gitignore) ;;
    docs/* | icons/* | licences/* | packaging/* | snap/* | 'ADB Explorer.slnx') ;;
    .github/dependabot.yml | .github/workflows/release-linux.yml) ;;
    .github/workflows/snap.yml | .github/workflows/verify-release-visibility.yml) ;;
    scripts/check-package-families.py | scripts/Deploy.ps1 | scripts/fetch-grafana-crashes.ps1) ;;
    scripts/gen-composed-icons.py | scripts/generate-third-party-notices.py) ;;

    'ADB Explorer.Core/'* | 'ADB Explorer/Libs/'*) shared=true wpf=true avalonia=true ;;
    # The Linux app takes its icons, name and version from the Windows app and its package
    'ADB Explorer/Assets/'* | 'ADB Package/'* | PackageInfo.targets) wpf=true avalonia=true ;;
    'ADB Explorer/'* | ADB_Test.Wpf/* | scripts/mock-mdns.py) wpf=true ;;
    'ADB Explorer.Avalonia/'* | ADB_Test.Avalonia/*) avalonia=true ;;
    # Also compiled into ADB_Test.Wpf
    ADB_Test/ApkIconRenderTests.cs) shared=true wpf=true ;;
    ADB_Test/*) shared=true ;;

    *) families=true shared=true wpf=true avalonia=true ;;
  esac
done

printf '%s\n' "families=$families" "shared=$shared" "wpf=$wpf" "avalonia=$avalonia"
