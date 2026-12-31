"""Brings src/AcClient.Core/Servers/tethana-spells.tsv in step with Tethana's NinthCircle mod.

    python tools/tethana-spells.py            writes the list again from NinthCircle on GitHub
    python tools/tethana-spells.py --check    only says whether it is in step (exit code 1 when not)

Options: --branch <name> (NinthCircle's branch, "main" unless given), --file <ClientPatcher/Program.cs on this PC>,
--fewer (take a list with fewer spells than Virindi has).

The list and its three settings come from ClientPatcher/Program.cs; the spells' numbers from ACE's SpellId.cs.
"""
import argparse, pathlib, re, sys, urllib.request

OUT = pathlib.Path(__file__).resolve().parent.parent / "src/AcClient.Core/Servers/tethana-spells.tsv"
PATCHER = "https://raw.githubusercontent.com/nestea2004/NinthCircle/{}/ClientPatcher/Program.cs"
SPELL_IDS = "https://raw.githubusercontent.com/ACEmulator/ACE/master/Source/ACE.Entity/Enum/SpellId.cs"


def fetch(url):
    with urllib.request.urlopen(url, timeout=60) as r:
        return r.read().decode("utf-8-sig")


def spell_ids(source):
    """The members of ACE's SpellId enum: each is one more than the last unless it says otherwise."""
    body = re.sub(r"//[^\n]*|/\*.*?\*/", "", source, flags=re.S)
    body = body[body.index("{", body.index("enum SpellId")) + 1:]
    body = body[:body.index("}")]
    ids, at = {}, 0
    for member in filter(None, (m.strip() for m in body.split(","))):
        name, _, value = (p.strip() for p in member.partition("="))
        if value:
            at = 0
            for part in value.split("|"):  # "0x8000 | 1"
                part = part.strip()
                at |= ids[part] if part in ids else int(part.rstrip("uU"), 0)
        ids[name] = at
        at += 1
    return ids


def setting(source, name):
    m = re.search(rf"^const \w+ {name} = ([^;]+);", source, re.M)
    if not m:
        sys.exit(f"{name} is not in the patcher: has it changed shape?")
    return m[1].strip().strip('"')


def build(source, ids):
    lines = [
        "# Tethana's own spells (the NinthCircle mod). Written by tools/tethana-spells.py: don't edit by hand.",
        "\t".join(["suffix", setting(source, "NameSuffix")]),
        "\t".join(["min-duration", setting(source, "MinDuration")]),
        "\t".join(["effect-scale", setting(source, "EffectScale")]),
        "# id, level VII spell, level VIII spell, value shown, fellowship, name, description",
    ]
    string = r'"((?:[^"\\]|\\.)*)"'
    found = re.findall(r"^\s*new\((.*)\),?\s*$", source, re.M)
    for args in found:
        m = re.match(r"SpellId\.(\w+), SpellId\.(\w+), (\d+)(.*)$", args)
        if not m:
            sys.exit(f"Not understood: new({args})")
        rest, shows, fellowship, text = m[4], "", "", {"Text": "", "Name": ""}
        for part in re.findall(rf', ((?:\w+: )?(?:{string[0]}(?:[^"\\]|\\.)*"|[\w.]+))', rest):
            rest = rest.replace(", " + part, "", 1)
            key, _, value = part.partition(": ") if re.match(r"\w+: ", part) else ("Shows", "", part)
            if key in text:
                text[key] = value[1:-1].replace('\\"', '"').replace("\\\\", "\\")
            elif key == "Shows":
                shows = value
            elif key == "Fellowship":
                fellowship = "fellowship" if value == "true" else ""
            elif key != "Transfer":  # the patcher takes Transfer but does nothing with it
                sys.exit(f"Not understood: {part} in new({args})")
        if rest:
            sys.exit(f"Not understood: {rest} in new({args})")
        lines.append("\t".join([m[3], str(ids[m[1]]), str(ids[m[2]]), shows, fellowship, text["Name"], text["Text"]]).rstrip("\t"))
    if not found:
        sys.exit("No spells in the patcher: has it changed shape?")
    return "\n".join(lines) + "\n", len(found)


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("--check", action="store_true")
    p.add_argument("--fewer", action="store_true")
    p.add_argument("--branch", default="main")
    p.add_argument("--file", type=pathlib.Path)
    a = p.parse_args()
    source = a.file.read_text("utf-8-sig") if a.file else fetch(PATCHER.format(a.branch))
    new, count = build(source, spell_ids(fetch(SPELL_IDS)))
    old = OUT.read_text("utf-8") if OUT.exists() else ""
    had = sum(line[:1].isdigit() for line in old.splitlines())
    if new == old:
        print(f"In step: {count} spells.")
    elif a.check:
        sys.exit(f"Out of step with NinthCircle ({count} spells there). Run tools/tethana-spells.py to bring it up to date.")
    elif count < had and not a.fewer:
        sys.exit(f"That one has {count} spells and Virindi has {had}: is it the right branch? --fewer takes it anyway.")
    else:
        OUT.write_text(new, "utf-8", newline="\n")
        print(f"Wrote {count} spells to {OUT}")


if __name__ == "__main__":
    main()
