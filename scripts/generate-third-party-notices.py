"""Writes THIRD-PARTY-NOTICES.txt for the Windows and the Linux app.

Reads the packages each app restores (obj/project.assets.json, so run a restore or build first),
their licence and copyright from the NuGet cache, and adds the components that don't come from NuGet.
Run it again after changing packages:  python scripts/generate-third-party-notices.py
"""
import glob
import hashlib
import json
import os
import re

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
LICENCES = os.path.join(ROOT, 'licences')
NUGET = os.environ.get('NUGET_PACKAGES') or os.path.join(os.path.expanduser('~'), '.nuget', 'packages')

# Licence id -> (heading, licence text file). Sections are written in this order.
LICENCE_INFO = {
    'MIT': ('MIT License', 'MIT.txt'),
    'Apache-2.0': ('Apache License 2.0', 'Apache License.txt'),
    'BSD-3-Clause': ('BSD 3-Clause License', 'BSD-3-Clause.txt'),
    'LGPL-3.0': ('GNU Lesser General Public License v3 (with the GNU GPL v3 it builds on)', ['LGPLv3.txt', 'GPLv3.txt']),
    'Unicode-3.0': ('Unicode License', 'Unicode license.txt'),
    'MS-PL': ('Microsoft Public License', 'MS-PL.txt'),
    'CodePack': ('Microsoft Windows API Code Pack License Terms', 'WindowsAPICodePack license.txt'),
    'CC-BY-3.0': ('Creative Commons Attribution 3.0', None),
    'Free-Attribution': ('Others', None),
    'File': ('Licences that come with the component', None),
}

# Packages whose nuspec has no licence expression.
LICENCE_OVERRIDES = {
    'Microsoft-WindowsAPICodePack-Core': 'CodePack',
    'Microsoft-WindowsAPICodePack-Shell': 'CodePack',
}

# Packages left out of the notices: their licence asks for nothing.
EXCLUDED = {'Stfu'}

# Components that don't come from NuGet. 'apps' says which app ships them.
MANUAL = [
    dict(name='AdvancedSharpAdbClient', licence='Apache-2.0', apps={'wpf', 'avalonia'},
         url='https://github.com/SharpAdb/AdvancedSharpAdbClient',
         copyright='Copyright (c) 2021 - 2026 SharpAdb',
         note='ADB Explorer ships a build of this library that includes changes not yet in a release.'),
    dict(name='FileToIcon', licence='LGPL-3.0', apps={'wpf'},
         url='https://www.codeproject.com/Articles/32059/WPF-Filename-To-Icon-Converter',
         copyright='Copyright (c) Leung Yat Chun',
         note='Modified; the source is in ADB Explorer\'s repository (FileIconProvider.cs, SysImageList.cs).'),
    dict(name='Emoji.Wpf', licence='Free-Attribution', apps={'wpf'},
         url='https://github.com/samhocevar/emoji.wpf', copyright='Copyright (c) Sam Hocevar'),
    dict(name='Typography (part of Emoji.Wpf)', licence='MIT', apps={'wpf'},
         url='https://github.com/LayoutFarm/Typography', copyright='Copyright (c) 2016-present WinterDev'),
    dict(name='Unicode CLDR data (part of Emoji.Wpf)', licence='Unicode-3.0', apps={'wpf'},
         url='https://cldr.unicode.org/', copyright='Copyright (c) Unicode, Inc.'),
    dict(name='PDFium', licence='BSD-3-Clause', apps={'avalonia'},
         url='https://pdfium.googlesource.com/pdfium/', copyright='Copyright 2014 The PDFium Authors',
         note='Built by https://github.com/bblanchon/pdfium-binaries (Apache 2.0); its release archives list '
              'the licences of the libraries PDFium includes.'),
    dict(name='Fluent System Icons', licence='MIT', apps={'wpf', 'avalonia'},
         url='https://github.com/microsoft/fluentui-system-icons', copyright='Copyright (c) 2020 Microsoft Corporation'),
    dict(name='APK format icon (2014-2019), from the Android Open Source Project', licence='Apache-2.0',
         apps={'wpf', 'avalonia'}, url='', copyright='Copyright (c) The Android Open Source Project'),
    dict(name='Android robot', licence='CC-BY-3.0', apps={'wpf', 'avalonia'},
         url='https://creativecommons.org/licenses/by/3.0/',
         copyright='The Android robot is reproduced or modified from work created and shared by Google '
                   'and used according to terms described in the Creative Commons 3.0 Attribution License.'),
    dict(name='Apk Vectors by Vecteezy', licence='Free-Attribution', apps={'wpf', 'avalonia'},
         url='https://www.vecteezy.com/free-vector/apk', copyright=''),
    dict(name='Icons by Icons8', licence='Free-Attribution', apps={'wpf', 'avalonia'},
         url='https://icons8.com', copyright=''),
]

APPS = {
    'wpf': ('ADB Explorer', 'ADB Explorer for Windows'),
    'avalonia': ('ADB Explorer.Avalonia', 'ADB Explorer for Linux'),
}


def read(path):
    with open(path, encoding='utf-8-sig', errors='replace') as f:
        return f.read().replace('\r\n', '\n')


def tag(nuspec, name):
    m = re.search(rf'<{name}\b([^>]*)>([^<]*)<', nuspec)
    return (m.group(1), m.group(2).strip()) if m else ('', '')


def package_info(pid, version):
    folder = os.path.join(NUGET, pid.lower(), version.lower())
    nuspec = read(glob.glob(os.path.join(folder, '*.nuspec'))[0])
    attrs, licence = tag(nuspec, 'license')
    if 'expression' not in attrs:
        licence = LICENCE_OVERRIDES.get(pid, '')

    licence_file = ''
    if not licence:
        files = glob.glob(os.path.join(folder, 'LICENSE*'))
        licence, licence_file = 'File', (read(files[0]) if files else '')

    repo = re.search(r'<repository\b[^>]*url="([^"]+)"', nuspec)
    url = repo.group(1) if repo and 'github.com' in repo.group(1) else tag(nuspec, 'projectUrl')[1]
    url = re.sub(r'(\.git)?/?$', '', url) or f'https://www.nuget.org/packages/{pid}'

    copyright_line = tag(nuspec, 'copyright')[1]
    for lic in glob.glob(os.path.join(folder, 'LICENSE*')):
        lines = [l.strip() for l in read(lic).split('\n') if re.match(r'\s*(//\s*)?copyright\b', l, re.I)]
        if lines and (not re.search(r'\w{3,}', re.sub(r'copyright|\(c\)|©|all rights reserved|[\d\-–]', '', copyright_line, flags=re.I))):
            copyright_line = '\n'.join(lines)
    if not copyright_line:
        copyright_line = tag(nuspec, 'authors')[1]

    if not re.search(r'copyright|\(c\)|©', copyright_line, re.I):
        copyright_line = 'Copyright (c) ' + copyright_line

    notices = [read(f) for f in glob.glob(os.path.join(folder, '*')) if re.search(r'third-?party-?notices', os.path.basename(f), re.I)]
    return dict(name=pid, licence=licence, url=url, copyright=copyright_line.replace('©', '(c)'),
                licence_file=licence_file, notices=notices)


def packages(project):
    assets = json.load(open(os.path.join(ROOT, project, 'obj', 'project.assets.json'), encoding='utf-8'))
    target = next(t for t in assets['targets'] if '/' not in t)
    for key, value in assets['targets'][target].items():
        if value.get('type') != 'package' or key.split('/')[0] in EXCLUDED:
            continue

        if not (value.get('runtime') or value.get('native') or value.get('runtimeTargets')):
            continue

        yield key.split('/')


def components(app):
    project = APPS[app][0]
    families = {}
    for pid, version in packages(project):
        info = package_info(pid, version)
        key = (info['url'].lower(), info['licence'])
        families.setdefault(key, []).append(info)

    result = []
    for infos in families.values():
        names = sorted(i['name'] for i in infos)
        first = min(infos, key=lambda i: len(i['name']))
        shown = first['name'] if len(names) == 1 else f"{first['name']} ({', '.join(n for n in names if n != first['name'])})"
        notices = [n for i in infos for n in i['notices']]
        result.append(dict(first, name=shown, notices=notices))

    result += [dict(m, licence_file='', notices=[]) for m in MANUAL if app in m['apps']]
    return result


def licence_text(file):
    files = file if isinstance(file, list) else [file]
    return '\n\n'.join(read(os.path.join(LICENCES, f)).strip() for f in files)


def write(app):
    items = components(app)
    out = [f'{APPS[app][1]} - third-party notices', '',
           'ADB Explorer includes the components below. Each section lists the components under one licence,',
           'with their copyright notices, followed by the licence text.', '']

    order = list(LICENCE_INFO) + sorted({i['licence'] for i in items} - set(LICENCE_INFO))
    for lic in order:
        group = sorted((i for i in items if i['licence'] == lic), key=lambda i: i['name'].lower())
        if not group:
            continue

        heading, text_file = LICENCE_INFO.get(lic, ('Other licences', None))
        out += ['=' * 80, heading, '=' * 80, '']
        for item in group:
            out.append(item['name'])
            if item['url']:
                out.append(item['url'])

            if item['copyright']:
                out.append(item['copyright'])

            if item.get('note'):
                out.append(item['note'])

            if item['licence_file']:
                out += ['', item['licence_file'].strip()]

            out.append('')

        if text_file:
            out += ['-' * 80, licence_text(text_file), '']

    seen = set()
    appendix = []
    for item in items:
        for notice in item['notices']:
            digest = hashlib.sha256(notice.strip().encode()).hexdigest()
            if digest in seen:
                continue

            seen.add(digest)
            appendix += ['-' * 80, f"Notices included with {item['name'].split(' (')[0]}", '-' * 80, notice.strip(), '']

    if appendix:
        out += ['=' * 80, 'Notices for software the packages above include', '=' * 80, ''] + appendix

    path = os.path.join(ROOT, APPS[app][0], 'THIRD-PARTY-NOTICES.txt')
    with open(path, 'w', encoding='utf-8', newline='\r\n') as f:
        f.write('\n'.join(out).rstrip() + '\n')
    print(f'{path}: {len(items)} components')


for name in APPS:
    write(name)
