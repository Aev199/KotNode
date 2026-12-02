"""Fail CI if a registered command has no labelled UI button, or a button is stale."""
from pathlib import Path
import re
root=Path(__file__).resolve().parents[1]
registered=set()
registrations=[]
for path in (root/'src/AutoCAD').glob('*.cs'):
    registrations.extend(re.findall(r'\[CommandMethod\("([A-Z0-9]+)"',path.read_text(encoding='utf-8')))
registered=set(registrations)
assert len(registrations)==len(registered),'Duplicate registered command names'
text=(root/'src/AutoCAD/ToolCatalog.cs').read_text(encoding='utf-8')
entries=re.findall(r'new ToolAction\("([A-Z0-9]+)","([^"]+)","([^"]+)",(true|false)\)',text)
buttons={row[0] for row in entries}
assert len(entries)==len(buttons),'Duplicate tool buttons'
assert buttons==registered,f'Missing UI buttons: {registered-buttons}; stale UI commands: {buttons-registered}'
assert all(title.strip() and group.strip() for _,group,title,_ in entries),'Unlabelled tool'
print(f'PASS UI command coverage: {len(buttons)} registered commands have labelled buttons')

panels=(root/'src/AutoCAD/ToolPanels.cs').read_text(encoding='utf-8')
groups=re.findall(r'new Definition\("([^"]+)","([0-9a-f-]+)","([^"]+)","([^"]+)"\)',panels)
assert len(groups)==7 and len({g[1] for g in groups})==7, 'Panel definitions or stable IDs invalid'
by_group={group:{cmd for cmd,g,_,_ in entries if g==group} for _,group,_,_ in entries}
covered=[]
for name,_,categories,primary in groups:
    cats=categories.split('|')
    assert all(cat in by_group for cat in cats),f'Unknown categories in {name}'
    covered.extend(cats)
    available=set().union(*(by_group[cat] for cat in cats))
    commands=primary.split()
    assert len(commands)==len(set(commands)) and set(commands)<=available,f'Invalid primary buttons in {name}'
assert len(covered)==len(set(covered)), 'Duplicate panel categories'
assert set(covered)==set(by_group)-{'Совместимость','Диагностика'}, 'Missing working panel category'
print('PASS independent panel layout')

icons=(root/'src/AutoCAD/ToolbarIcons.cs').read_text(encoding='utf-8')
icon_commands=re.findall(r'case "([A-Z0-9]+)":',icons)
primary_commands=[cmd for _,_,_,primary in groups for cmd in primary.split()]
assert len(icon_commands)==len(set(icon_commands)), 'Duplicate icon identifiers'
assert set(primary_commands)==set(icon_commands), f'Missing icons: {set(primary_commands)-set(icon_commands)}; unused icons: {set(icon_commands)-set(primary_commands)}'
declared=re.search(r'Commands=\{([\s\S]*?)\};',icons)
assert declared, 'Missing render command enumeration'
assert re.findall(r'"([A-Z0-9]+)"',declared.group(1))==primary_commands, 'Smoke test command enumeration must match toolbar order'
assert 'PaletteSet' not in '\n'.join(line for line in panels.splitlines() if not line.strip().startswith('//')), 'Toolbars must not use PaletteSet'
print('PASS classic toolbar icon coverage')
