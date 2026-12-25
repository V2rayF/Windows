"""Rebuild the V2rayF Beta 2 r9 advertising rules using Python 3 and sing-box 1.14.3.

Pass the matching v2rayN-windows-64.zip, dlc.dat and sing-box.exe. The final
argument is a fresh working directory. No network access is needed.
The normalized, editable suffix list is the GPL-3.0 source for this conversion.
Supply --easylist to audit its extraction from the original combined filter.
"""
from pathlib import Path
import argparse
import hashlib
import json
import re
import subprocess
import zipfile


def checked(data, expected):
    if hashlib.sha256(data).hexdigest() != expected.lower():
        raise ValueError("Unexpected input digest")
    return data


def varint(value):
    out = bytearray()
    while value >= 128:
        out.append((value & 127) | 128)
        value >>= 7
    out.append(value)
    return bytes(out)


def blob(field, data):
    return varint(field * 8 + 2) + varint(len(data)) + data


def read_int(data, pos):
    value = 0
    for shift in range(0, 70, 7):
        x = data[pos]
        pos += 1
        value |= (x & 127) << shift
        if not x & 128:
            return value, pos
    raise ValueError("Invalid varint")


def fields(data):
    pos = 0
    while pos < len(data):
        start = pos
        key, pos = read_int(data, pos)
        if key & 7 == 2:
            size, pos = read_int(data, pos)
            end = pos + size
            if end > len(data):
                raise ValueError("Truncated message")
            yield key >> 3, data[pos:end], start, end
            pos = end
        elif key & 7 == 0:
            value, pos = read_int(data, pos)
            yield key >> 3, value, start, pos
        else:
            raise ValueError("Unexpected protobuf field")


def groups(data):
    result = {}
    for key, group, start, end in fields(data):
        tag, name, _, _ = next(fields(group))
        if key != 1 or tag != 1 or name in result:
            raise ValueError("Unexpected GeoSite structure")
        result[name] = (group, start, end)
    return result


def entries(group):
    for key, item, _, _ in fields(group):
        if key == 2:
            cols = {k: v for k, v, _, _ in fields(item)}
            yield cols.get(1, 0), cols[2].decode("utf-8")


def extract_easylist(data):
    # Only unqualified host suffix rules. No exception, path or modifier rules.
    matches = re.findall(rb"^\|\|([a-zA-Z0-9_-]+(?:\.[a-zA-Z0-9_-]+)+)\^\r?$", data, re.M)
    return sorted({x.decode("ascii").lower() for x in matches if len(x) <= 253})


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("bundle", "dlc", "sing_box", "output"):
        parser.add_argument(name, type=Path)
    parser.add_argument("--easylist", type=Path)
    args = parser.parse_args()
    base = Path(__file__).parent
    with zipfile.ZipFile(args.bundle) as z:
        old = checked(z.read("v2rayN-windows-64/bin/geosite.dat"),
                      "31d02d843e26c8d2cd99ddd914211b1c78bf70ebfac88ff77d27134ac8685602")
    dlc = checked(args.dlc.read_bytes(), "618b981e18d85caeeadc52c2d85b1bfc52af34698859807c122baa38719db520")
    checked(args.sing_box.read_bytes(), "5c19bb3f8c12d4e85b3d47fe63123a7624b314b58dd7a8e32f51004f1c4d2faf")
    ads = b"CATEGORY-ADS-ALL"
    before = groups(old)
    _, start, end = before[ads]
    new_group = groups(dlc)[ads][0]
    suffixes = (base / "EasyList-domains.txt").read_text(encoding="ascii").splitlines()
    if args.easylist:
        raw = checked(args.easylist.read_bytes(), "f38f782fe44015c71d7a3083c4cee4b7b09d4eb75411ee880d2d02e92df419cb")
        if suffixes != extract_easylist(raw):
            raise ValueError("The normalized source has changed")
    existing = {v for kind, v in entries(new_group) if kind == 2}
    new_group += b"".join(blob(2, b"\x08\x02" + blob(2, host.encode("ascii")))
                          for host in suffixes if host not in existing)
    replacement = blob(1, new_group)
    merged = old[:start] + replacement + old[end:]
    after = groups(merged)
    if before.keys() != after.keys() or any(before[k][0] != after[k][0] for k in before if k != ads):
        raise ValueError("Unexpected change outside the ads category")

    target = args.output.resolve()
    target.mkdir(parents=True, exist_ok=False)
    (target / "ads.group").write_bytes(replacement)
    (target / "geosite.dat").write_bytes(merged)
    by_type = {}
    for kind, value in entries(new_group):
        key = ("domain_keyword", "domain_regex", "domain_suffix", "domain")[kind]
        by_type.setdefault(key, set()).add(value)
    body = {"version": 3, "rules": [{k: sorted(v) for k, v in sorted(by_type.items())}]}
    (target / "ads.json").write_text(json.dumps(body, ensure_ascii=False), encoding="utf-8")
    subprocess.run([str(args.sing_box.resolve()), "rule-set", "compile", "ads.json",
                    "--output", "ads.srs"], cwd=target, check=True)
    for name in ("ads.group", "ads.srs", "geosite.dat"):
        print(hashlib.sha256((target / name).read_bytes()).hexdigest(), name)
    print("Original span", start, end, "new records", len(list(entries(new_group))))
    print("Groups", len(after), "unchanged", len(after) - 1)


if __name__ == "__main__":
    main()
