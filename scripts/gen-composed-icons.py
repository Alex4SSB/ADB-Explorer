"""Generates ADB Explorer.Core/Models/Icons/ComposedIcons.cs from the Windows app's ScaledPathIcon XAML icons.

The XAML icons (Controls/Icons/*.xaml) stay the source; this copies their layers into Core so every UI draws
the same shapes. Run it after adding or changing one:  python scripts/gen-composed-icons.py
"""
import math
import os
import re
import sys
import xml.etree.ElementTree as ET

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ICONS = os.path.join(ROOT, "ADB Explorer", "Controls", "Icons")
GEOMETRIES = os.path.join(ICONS, "FluentPathGeometries.cs")
VECTORS = os.path.join(ROOT, "ADB Explorer.Core", "Models", "Icons", "VectorIcons.cs")
OUT = os.path.join(ROOT, "ADB Explorer.Core", "Models", "Icons", "ComposedIcons.cs")

ROLES = {
    "MonochromeIconPathStyle": "Mono",
    "IconAccentPathStyle": "Accent",
    "IconCriticalPathStyle": "Critical",
    "IconCautionPathStyle": "Caution",
}


def local(tag):
    return tag.rsplit("}", 1)[-1]


def numbers(text):
    return [float(n) for n in re.split(r"[ ,]+", text.strip()) if n]


def fmt(value):
    return ("%g" % value).replace("e", "E")


def margin(text):
    parts = numbers(text or "0")
    if len(parts) == 1:
        parts *= 4
    elif len(parts) == 2:
        parts = [parts[0], parts[1], parts[0], parts[1]]

    return parts


def shape(element):
    """A RectangleGeometry or EllipseGeometry as path data."""
    kind = local(element.tag)
    if kind == "RectangleGeometry":
        x, y, w, h = numbers(element.get("Rect"))
        return "M%s %sH%sV%sH%sZ" % (fmt(x), fmt(y), fmt(x + w), fmt(y + h), fmt(x))

    if kind == "EllipseGeometry":
        cx, cy = numbers(element.get("Center"))
        rx, ry = float(element.get("RadiusX")), float(element.get("RadiusY"))
        return "M%s %sA%s %s 0 1 0 %s %sA%s %s 0 1 0 %s %sZ" % (
            fmt(cx - rx), fmt(cy), fmt(rx), fmt(ry), fmt(cx + rx), fmt(cy),
            fmt(rx), fmt(ry), fmt(cx - rx), fmt(cy))

    raise ValueError("unsupported clip shape " + kind)


def clip_of(path):
    """(keep, exclude) path data from a Path.Clip; an Exclude over the whole artboard keeps only its cut-out."""
    clip = next((c for c in path if local(c.tag) == "Path.Clip"), None)
    if clip is None:
        return None, None

    geometry = clip[0]
    if local(geometry.tag) == "CombinedGeometry" and geometry.get("GeometryCombineMode") == "Exclude":
        first = next(c for c in geometry if local(c.tag) == "CombinedGeometry.Geometry1")[0]
        second = next(c for c in geometry if local(c.tag) == "CombinedGeometry.Geometry2")[0]
        return shape(first), shape(second)

    return shape(geometry), None


def named_geometry(name):
    """Path data of a FluentPathGeometries field, which may itself read a Core VectorIcons entry."""
    source = open(GEOMETRIES, encoding="utf-8-sig").read()
    match = re.search(r"Geometry %s = (?:Geometry\.)?Parse\(\s*(?:\"([^\"]+)\"|VectorIcons\.(\w+)\.Data)" % name, source)
    if match is None:
        raise ValueError("unknown geometry " + name)

    if match.group(1):
        return match.group(1)

    vectors = open(VECTORS, encoding="utf-8-sig").read()
    vector = re.search(r"VectorIcon %s = new\(nameof\(%s\),\s*\"([^\"]+)\"" % (match.group(2), match.group(2)), vectors)

    return vector.group(1)


def data_of(path):
    data = path.get("Data")
    reference = re.match(r"\{x:Static \w+:FluentPathGeometries\.(\w+)\}", data or "")

    return named_geometry(reference.group(1)) if reference else data


def multiply(a, b):
    """WPF matrices (m11, m12, m21, m22, dx, dy): a then b."""
    return [
        a[0] * b[0] + a[1] * b[2], a[0] * b[1] + a[1] * b[3],
        a[2] * b[0] + a[3] * b[2], a[2] * b[1] + a[3] * b[3],
        a[4] * b[0] + a[5] * b[2] + b[4], a[4] * b[1] + a[5] * b[3] + b[5],
    ]


def matrix_of(element):
    kind = local(element.tag)
    if kind == "MatrixTransform":
        return numbers(element.get("Matrix"))

    if kind == "TranslateTransform":
        return [1, 0, 0, 1, float(element.get("X") or 0), float(element.get("Y") or 0)]

    if kind == "ScaleTransform":
        sx, sy = float(element.get("ScaleX") or 1), float(element.get("ScaleY") or 1)
        cx, cy = float(element.get("CenterX") or 0), float(element.get("CenterY") or 0)
        return [sx, 0, 0, sy, cx - sx * cx, cy - sy * cy]

    if kind == "RotateTransform":
        angle = math.radians(float(element.get("Angle") or 0))
        cos, sin = math.cos(angle), math.sin(angle)
        cx, cy = float(element.get("CenterX") or 0), float(element.get("CenterY") or 0)
        return [cos, sin, -sin, cos, cx - cos * cx + sin * cy, cy - sin * cx - cos * cy]

    if kind == "TransformGroup":
        result = [1, 0, 0, 1, 0, 0]
        for child in element:
            result = multiply(result, matrix_of(child))

        return result

    raise ValueError("unsupported transform " + kind)


def transform_of(path):
    if path.get("RenderTransform"):
        return numbers(path.get("RenderTransform"))

    holder = next((c for c in path if local(c.tag) == "Path.RenderTransform"), None)

    return None if holder is None else [round(v, 6) for v in matrix_of(holder[0])]


def style_of(path):
    """(role, fixed color) from the Path's Style attribute or a Path.Style based on a role style."""
    attribute = re.search(r"StaticResource (\w+)", path.get("Style") or "")
    if attribute:
        return ROLES.get(attribute.group(1)), None

    holder = next((c for c in path if local(c.tag) == "Path.Style"), None)
    if holder is None:
        return None, None

    style = holder[0]
    based = re.search(r"StaticResource (\w+)", style.get("BasedOn") or "")
    color = None
    for setter in style.iter():
        if local(setter.tag) == "Setter" and setter.get("Property") == "Fill" and (setter.get("Value") or "").startswith("#"):
            color = setter.get("Value")

    return (ROLES.get(based.group(1)) if based else None), color


def parse(file):
    tree = ET.parse(file)
    root = tree.getroot()
    if local(root.tag) != "ScaledPathIcon":
        return None

    artboard = float(root.get("ArtboardSize") or 16)
    grid = next(e for e in root.iter() if local(e.tag) == "Grid")
    left, top, right, bottom = margin(grid.get("Margin"))

    # A negative margin crops the artboard: the Viewbox scales the remaining window
    viewport = [-left, -top, artboard + left + right, artboard + top + bottom]

    layers = []
    letter = None
    for path in grid.iter():
        if local(path.tag) != "Path":
            continue

        if (path.get("Data") or "").startswith("{Binding AlphabetGlyph"):
            letter = letter_box(grid, path, artboard)
            continue

        role, color = style_of(path)
        if role is None:
            raise ValueError("unsupported style")

        keep, exclude = clip_of(path)
        layers.append((role, data_of(path), transform_of(path), keep, exclude, color))

    return artboard, viewport, layers, letter


def letter_box(grid, path, artboard):
    """The letter's box: a fixed-size Viewbox in the Auto column between two star columns, minus the Path's margin."""
    parents = {child: parent for parent in grid.iter() for child in parent}
    viewbox = parents[path]
    inner = parents[viewbox]
    columns = [c.get("Width") for c in inner.iter() if local(c.tag) == "ColumnDefinition"]
    stars = [float(w[:-1] or 1) for w in columns if w.endswith("*")]
    width, height = float(viewbox.get("Width")), float(viewbox.get("Height"))
    left_star = float(columns[0][:-1] or 1)
    x = (artboard - width) * left_star / sum(stars)
    y = (artboard - height) / 2
    left, top, right, bottom = margin(path.get("Margin"))

    return [x + left, y + top, width - left - right, height - top - bottom]


def rect_code(values):
    return "new(%s)" % ", ".join(fmt(v) for v in values) if values else "null"


def color_code(text):
    """#RRGGBB or #AARRGGBB as an ARGB literal."""
    hex_digits = text.lstrip("#")
    if len(hex_digits) == 6:
        hex_digits = "FF" + hex_digits

    return "0x%s" % hex_digits.upper()


def main():
    entries, skipped = [], []
    for file in sorted(os.listdir(ICONS)):
        if not file.endswith(".xaml"):
            continue

        try:
            parsed = parse(os.path.join(ICONS, file))
        except (ValueError, StopIteration) as e:
            skipped.append("%s (%s)" % (file, e))
            continue

        if parsed is None:
            continue

        name = file[:-len(".xaml")]
        if name.endswith("Icon"):
            name = name[:-len("Icon")]

        entries.append((name, file, parsed))

    lines = [
        "// Generated by scripts/gen-composed-icons.py from the Windows app's Controls/Icons XAML; do not edit by hand.",
        "namespace ADB_Explorer.Models.Icons;",
        "",
        "/// <summary>Multi-shape Fluent icons both apps draw: the Windows app's ScaledPathIcon controls, as data.</summary>",
        "public static class ComposedIcons",
        "{",
    ]
    for i, (name, file, (artboard, viewport, layers, letter)) in enumerate(entries):
        if i:
            lines.append("")

        lines.append("    /// <summary>From <c>%s</c>.</summary>" % file)
        lines.append("    public static readonly ComposedIcon %s = new(nameof(%s), %s, %s,"
                     % (name, name, fmt(artboard), rect_code(viewport)))
        tail_args = ", LetterBox: %s" % rect_code([round(v, 4) for v in letter]) if letter else ""
        lines.append("    [")
        for role, data, transform, keep, exclude, color in layers:
            extras = []
            if transform:
                extras.append("Transform: [%s]" % ", ".join(fmt(v) for v in transform))
            if keep:
                extras.append('Clip: "%s"' % keep)
            if exclude:
                extras.append('Exclude: "%s"' % exclude)
            if color:
                extras.append("Color: %s" % color_code(color))

            tail = "".join(", " + e for e in extras)
            lines.append('        new(ComposedLayerRole.%s, "%s"%s),' % (role, data, tail))
        lines.append("    ]%s);" % tail_args)
    lines.append("}")

    with open(OUT, "w", encoding="utf-8", newline="\r\n") as out:
        out.write("\n".join(lines) + "\n")

    print("%d icons written to %s" % (len(entries), os.path.relpath(OUT, ROOT)))
    for item in skipped:
        print("skipped: " + item, file=sys.stderr)


if __name__ == "__main__":
    main()
