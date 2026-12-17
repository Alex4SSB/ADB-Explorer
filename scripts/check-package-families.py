"""Fails if a package family resolves to more than one version across the solution.

Reads every project's obj/project.assets.json, so it needs a restore first and
also sees packages pulled in transitively (e.g. Vanara via VFDO).
"""
import glob, json, re, sys
from collections import defaultdict

# family: (match, exclude) - packages released in lockstep must resolve together.
# Excludes are packages with their own release cycle that share the prefix.
FAMILIES = {
    "Vanara": (r"^Vanara\.", None),
    "Avalonia": (r"^Avalonia(\.|$)",
                 r"^Avalonia\.(AvaloniaEdit|Angle\.|BuildServices|Controls\.(ColorPicker|DataGrid))"),
    "SkiaSharp": (r"^SkiaSharp(\.|$)", r"\.WebAssembly$"),
    "HarfBuzzSharp": (r"^HarfBuzzSharp(\.|$)", r"\.WebAssembly$"),
    "Svg.Skia": (r"^(Svg\.|ShimSkiaSharp$)", None),
    "PDFium": (r"^bblanchon\.PDFium\.", None),
    "CommunityToolkit": (r"^CommunityToolkit\.", None),
    "Microsoft.Extensions": (r"^Microsoft\.Extensions\.", None),
    "WindowsAPICodePack": (r"^Microsoft-WindowsAPICodePack-", None),
    "WPF-UI": (r"^WPF-UI(\.|$)", None),
    "QRCoder": (r"^QRCoder(\.|$)", None),
    "MSTest": (r"^MSTest\.", None),
}

assets = glob.glob("**/obj/project.assets.json", recursive=True)
if not assets:
    sys.exit("No project.assets.json found: run dotnet restore first")

# family -> version -> {package: [projects]}
found = defaultdict(lambda: defaultdict(lambda: defaultdict(list)))
for path in assets:
    data = json.load(open(path, encoding="utf-8"))
    project = data["project"]["restore"]["projectName"]
    for key, lib in data["libraries"].items():
        if lib["type"] != "package":
            continue
        name, version = key.split("/")
        for family, (match, exclude) in FAMILIES.items():
            if re.search(match, name) and not (exclude and re.search(exclude, name)):
                found[family][version][name].append(project)

failed = False
for family, versions in sorted(found.items()):
    if len(versions) == 1:
        print(f"ok   {family} {next(iter(versions))}")
        continue
    failed = True
    print(f"FAIL {family} resolves to {len(versions)} versions:")
    for version, packages in sorted(versions.items()):
        for name, projects in sorted(packages.items()):
            print(f"       {version}  {name}  ({', '.join(sorted(set(projects)))})")

sys.exit(1 if failed else 0)
