"""Static checks for WPF resource references (run in CI and locally).

* Every {StaticResource X} / {DynamicResource X} and every FindResource/TryFindResource/
  SetResourceReference("X") in C# must refer to a key defined somewhere in the app.
* Inside a resource dictionary file, a StaticResource must not reference a key that is
  only defined later in the same file (WPF can't resolve forward references).
* Every column key must have a matching "<key>Cell" template.
"""
import re, sys, pathlib

root = pathlib.Path(sys.argv[1] if len(sys.argv) > 1 else "src/GanttStudio.App")
xaml_files = sorted(root.rglob("*.xaml"))
cs_files = [p for p in root.rglob("*.cs") if "/obj/" not in str(p) and "/bin/" not in str(p)]

key_def = re.compile(r'x:Key="([^"]+)"')
ref = re.compile(r'\{(StaticResource|DynamicResource)\s+([^}\s]+)\s*\}')
defined = {}
for f in xaml_files:
    for m in key_def.finditer(f.read_text(encoding="utf-8")):
        defined.setdefault(m.group(1), []).append(f)

errors = []
# Order of merged dictionaries in App.xaml: a dictionary may use keys from dictionaries merged earlier.
app = (root / "App.xaml").read_text(encoding="utf-8")
merged = re.findall(r'Source="/Themes/([^"]+)"', app)
order = {name: i for i, name in enumerate(merged)}

for f in xaml_files:
    text = f.read_text(encoding="utf-8")
    local_keys = {m.group(1): m.start() for m in key_def.finditer(text)}
    for m in ref.finditer(text):
        kind, key = m.groups()
        if key.startswith("{x:Type") or key.startswith("{"):
            continue
        if key not in defined:
            line = text[:m.start()].count("\n") + 1
            errors.append(f"{f.relative_to(root)}:{line}: {kind} '{key}' is not defined")
            continue
        if kind == "StaticResource" and f.parent.name == "Themes":
            # forward reference within the same dictionary
            if key in local_keys and local_keys[key] > m.start():
                line = text[:m.start()].count("\n") + 1
                errors.append(f"{f.relative_to(root)}:{line}: StaticResource '{key}' is used before it is defined")
            elif key not in local_keys:
                # must come from a dictionary merged earlier
                sources = [p.name for p in defined[key] if p.parent.name == "Themes"]
                if sources and all(order.get(s, 99) >= order.get(f.name, 99) for s in sources):
                    line = text[:m.start()].count("\n") + 1
                    errors.append(f"{f.relative_to(root)}:{line}: StaticResource '{key}' comes from a dictionary merged later ({sources})")

# An element that sets DataContext="{Binding ...}" resolves its *other* bindings against that new
# context too, so a Visibility/IsEnabled binding meant for the outer context silently fails
# (the element stays visible with dead commands). Put such bindings on an outer element.
element = re.compile(r'<([A-Za-z_:.]+)\s([^<>]*?)/?>', re.S)
for f in xaml_files:
    text = f.read_text(encoding="utf-8")
    for m in element.finditer(text):
        attrs = m.group(2)
        if not re.search(r'\bDataContext="\{Binding', attrs):
            continue
        for prop in ("Visibility", "IsEnabled"):
            b = re.search(r'\b' + prop + r'="(\{Binding[^"]*)"', attrs)
            if b and "RelativeSource" not in b.group(1) and "ElementName" not in b.group(1) and "Source=" not in b.group(1):
                line = text[:m.start()].count("\n") + 1
                errors.append(f"{f.relative_to(root)}:{line}: {prop} binding on an element that also sets DataContext resolves against the new DataContext; move it to an outer element")

code_ref = re.compile(r'(?:FindResource|TryFindResource|SetResourceReference\([^,]+,)\s*\(?\s*"([^"]+)"')
for f in cs_files:
    text = f.read_text(encoding="utf-8")
    for m in code_ref.finditer(text):
        key = m.group(1)
        if key not in defined:
            line = text[:m.start()].count("\n") + 1
            errors.append(f"{f.relative_to(root)}:{line}: resource '{key}' is not defined")
    for m in re.finditer(r'new\("([^"]+)", "([A-Za-z.]+)"', text):  # MessageDialog button styles
        if m.group(2).startswith("Btn.") and m.group(2) not in defined:
            errors.append(f"{f.relative_to(root)}: button style '{m.group(2)}' is not defined")

columns = re.findall(r'public const string \w+ = "([^"]+)";', (root.parent / "GanttStudio.Core/Model/ChartSettings.cs").read_text())
for c in columns:
    if f"{c}Cell" not in defined:
        errors.append(f"column '{c}' has no '{c}Cell' template")

light = set(re.findall(r'x:Key="([^"]+)"', (root / "Themes/Colors.Light.xaml").read_text()))
dark = set(re.findall(r'x:Key="([^"]+)"', (root / "Themes/Colors.Dark.xaml").read_text()))
for k in sorted(light ^ dark):
    errors.append(f"colour key '{k}' exists in only one theme")

# Style setters can only target dependency properties; these Window properties are plain CLR properties.
for f in xaml_files:
    text = f.read_text(encoding="utf-8")
    for prop in ("WindowStartupLocation", "Owner", "DialogResult"):
        for m in re.finditer(rf'<Setter Property="{prop}"', text):
            errors.append(f"{f.relative_to(root)}:{text[:m.start()].count(chr(10)) + 1}: '{prop}' is not a dependency property and can't be set by a style")

# The same key in two dictionaries makes lookups ambiguous (e.g. a Style shadowing a Brush).
for k, files in defined.items():
    names = {p.name for p in files}
    if len(files) > 1 and names != {"Colors.Light.xaml", "Colors.Dark.xaml"} and all(p.parent.name == "Themes" for p in files):
        errors.append(f"key '{k}' is defined more than once: {sorted(names)}")
    if len(files) > 1 and {"Colors.Light.xaml"} <= names and len(names - {"Colors.Light.xaml", "Colors.Dark.xaml"}) > 0:
        errors.append(f"key '{k}' collides with a colour token: {sorted(names)}")

if errors:
    print("\n".join(errors))
    print(f"\n{len(errors)} problem(s)")
    sys.exit(1)
print(f"Resources OK: {len(defined)} keys, {len(xaml_files)} XAML files, {len(cs_files)} C# files checked.")
