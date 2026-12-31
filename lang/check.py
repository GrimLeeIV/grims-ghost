"""Checks lang/strings.txt against the source: python lang/check.py [--keys]
Lists English texts with no entry, entries nothing uses any more, missing languages and broken {0} placeholders.
--keys prints every English text found in the source, in order."""
import re, sys, pathlib
sys.stdout.reconfigure(encoding="utf-8")
root = pathlib.Path(__file__).resolve().parent.parent
LANGS = re.findall(r'\("([a-z]{2})", "', (root / "src/L.cs").read_text("utf-8"))[1:]
STR = r'"((?:[^"\\]|\\.)*)"'
unesc = lambda s: re.sub(r"\\(.)", lambda m: "\n" if m[1] == "n" else m[1], s)
keys = {}
SAME = {"en", "Twitch", ".NET Framework 4.7.2+", "Mbps"}   # not wording, or the same everywhere
def add(s):
    s = unesc(s)
    if s not in SAME and re.search(r"[A-Za-z]{2}|^\{0\} [a-z]$", s): keys.setdefault(s)

# Calls whose text gets translated: L.T/L.F themselves, and the window helpers that pass theirs through L.T.
CALLS = {"*": ["L.T", "L.F"], "SettingsForm.cs": ["Header", "Check", "Note", "Combo", "NewPage", "Row"], "Setup.cs": ["H", "N", "C"]}
def args(src, i):                      # everything inside the brackets that open at i
    depth, j, quoted = 0, i, False
    while True:
        c = src[j]
        if quoted:
            if c == "\\": j += 1
            elif c == '"': quoted = False
        elif c == '"': quoted = True
        elif c in "([{": depth += 1
        elif c in ")]}":
            depth -= 1
            if not depth: return src[i + 1:j]
        j += 1
for f in sorted(root.glob("src/*.cs")) + [root / "setup/Setup.cs"]:
    if f.name == "L.cs": continue
    src = re.sub(r"(?m)^\s*//.*$", "", f.read_text("utf-8-sig"))
    names = CALLS["*"] + CALLS.get(f.name, [])
    for m in re.finditer(r"(?<![\w.])(?:\w+\.)?(" + "|".join(map(re.escape, names)) + r")\(", src):
        a = args(src, m.end() - 1)
        if m[1] in ("L.F", "Row", "NewPage", "Check", "Header", "C", "H", "N"):   # only the first text is wording
            a = re.match(r'[^"]*?' + STR, a)
            a = a[0] if a else ""
        for s in re.findall(r'(?<!\$)' + STR, a): add(s)
    if f.name == "SettingsForm.cs":
        for s in ["Same as Windows", "Screenshot", "Start", "Saved"]: add(s)
    if f.name == "WasapiCapture.cs":
        for m in re.finditer(r"\(MicCleanup\.\w+, " + STR + ", " + STR + r"\)", src): add(m[1]); add(m[2])
for f in ["src/editor.html", "src/player.html"]:
    src = (root / f).read_text("utf-8")
    body, js = src[src.index("<body>"):].split("<script>")
    for m in re.finditer(r'(?:title|placeholder)="([^"]+)"|>([^<>]+)<', body):
        s = (m[1] or m[2]).strip()
        if "{{" not in s and s != "Grim's" and s != "Ghost": add(s.replace("\\", "\\\\"))
    for m in re.finditer(r"\bT\(", js):
        for s in re.findall(STR, args(js, m.end() - 1)):
            if s not in ("brush",): add(s)
if "--keys" in sys.argv:
    print("\n".join(k.replace("\n", "\\n") for k in keys)); sys.exit()

bad = 0
def say(*a):
    global bad; bad += 1; print(*a)
have = {}
for block in re.split(r"\n\n+", (root / "lang/strings.txt").read_text("utf-8").strip("\n")):
    key, *rows = block.split("\n")
    key = key.replace("\\n", "\n")
    if key in have: say("twice:", key)
    tr = have[key] = {}
    for r in rows:
        code, _, text = r.partition("\t")
        if not text: say("bad line:", r)
        tr[code] = text.replace("\\n", "\n")
for k in keys:
    if k not in have: say("no entry:", k)
for k, tr in have.items():
    if k not in keys: say("unused:", k)
    for c in LANGS:
        if c not in tr: say(f"{c} missing:", k); continue
        t = tr[c]
        if sorted(re.findall(r"\{\d[^}]*\}", t)) != sorted(re.findall(r"\{\d[^}]*\}", k)): say(f"{c} placeholders:", k, "->", t)
        if t.count("\n") != k.count("\n"): say(f"{c} line breaks:", k)
        if t.count("&") > k.count("&"): say(f"{c} has an &, which Windows turns into an underline:", t)
        if t.strip() != t: say(f"{c} stray spaces:", repr(t))
print(f"{len(have)} texts, {len(LANGS)} languages, {bad} problems")
sys.exit(bad > 0)
