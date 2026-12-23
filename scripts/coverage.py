#!/usr/bin/env python3
"""Une os relatórios Cobertura das suítes: uma linha conta como coberta se qualquer suíte a executou."""
import pathlib
import sys
import xml.etree.ElementTree as ET
from collections import defaultdict

lines = defaultdict(dict)
for report in pathlib.Path(sys.argv[1]).rglob("coverage.cobertura.xml"):
    for package in ET.parse(report).getroot().iter("package"):
        for cls in package.iter("class"):
            # O caminho pode ser relativo a raízes diferentes; o nome do arquivo basta dentro do pacote.
            name = pathlib.PurePath(cls.get("filename").replace("\\", "/")).name
            for line in cls.iter("line"):
                key = (name, int(line.get("number")))
                lines[package.get("name")][key] = max(lines[package.get("name")].get(key, 0), int(line.get("hits")))

if not lines:
    sys.exit("Nenhum relatório de cobertura encontrado.")

print("| Projeto | Linhas cobertas | Total | % |\n|---|---:|---:|---:|")
covered = total = 0
for package, entries in sorted(lines.items()):
    hit = sum(1 for hits in entries.values() if hits)
    covered, total = covered + hit, total + len(entries)
    print(f"| {package} | {hit} | {len(entries)} | {hit / len(entries):.1%} |")
print(f"| **Total** | **{covered}** | **{total}** | **{covered / total:.1%}** |")
