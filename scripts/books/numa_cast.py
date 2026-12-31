"""Build the two canonical cast registers from a private author project.

The source is read-only. Source IDs remain stable. Markdown navigation changes
in the copy, while photographs and approved prompts retain their original bytes.
"""
from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path, PurePosixPath
import posixpath
import re
import shutil
from urllib.parse import unquote, urlsplit

# Paths are resolved relative to the project root for the JSON importer,
# and relative to each containing file for Markdown.
# A clickable thumbnail contains two adjacent destinations. Preserve the
# leading "[" of the outer link when rebasing the inner image destination.
LINK = re.compile(r'(?:\[([^\[\]\n]*)|(?<=\)))\]\((?:<([^>\n]+)>|([^\s)\n]+))(\s+"[^"\n]*")?\)')
CHAPTER = re.compile(r'artwork/chapter-(\d+)(-inset-[^.]*)?(\.prompt\.txt|\.\w+)')
CATEGORIES = ("Main", "Others")


def pascal(name: str) -> str:
    return "".join(piece[0].upper() + piece[1:] for piece in re.findall(r"[A-Za-z0-9]+", name))


def digest(path: Path) -> str:
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def read_json(path: Path) -> dict:
    return json.loads(path.read_text(encoding="utf-8-sig"))


def json_bytes(data: dict) -> bytes:
    return (json.dumps(data, ensure_ascii=False, indent=2) + "\n").encode()


def category(group_id: str) -> str:
    return "Main" if group_id in ("main", "clinicians") else "Others"


def cast_paths(master: Path) -> dict[str, str]:
    """Return original book-relative to canonical book-relative paths."""
    paths = {}
    seen = set()
    for path in sorted((master / "cast").rglob("*")):
        if path.is_symlink() or path.is_junction():
            raise ValueError(f"Unexpected linked cast path {path}")
        if not path.is_file():
            continue
        rel = path.relative_to(master)
        if len(rel.parts) == 2:
            dest = f"Cast/{path.name}"
        elif len(rel.parts) == 3:
            group_id = rel.parts[1]
            filename = pascal(group_id) + ".md" if path.name == "README.md" else path.name
            dest = f"Cast/{category(group_id)}/{filename}"
        elif len(rel.parts) == 4:
            _, group_id, person, filename = rel.parts
            folder = f"Cast/{category(group_id)}/{pascal(person)}"
            dest = (f"{folder}/Profile.md" if filename == "profile.md"
                    else f"{folder}/Mugshots/{filename}")
            if dest.casefold() in seen:
                raise ValueError(f"Overlapping output paths for {dest}")
            seen.add(dest.casefold())
        else:
            raise ValueError(f"Unexpected cast directory depth {rel}")
        paths[rel.as_posix()] = dest
    return paths


def book_path(path: str, paths: dict[str, str]) -> str:
    if path in paths:
        return paths[path]
    if path == "AGENTS.md":
        return "AuthorGuidance.md"
    if path.startswith("output/") and path.endswith(" - Master Manuscript.md"):
        return "manuscript.md"
    match = CHAPTER.fullmatch(path)
    if match:
        name = f"Insets/{PurePosixPath(path).name}" if match[2] else f"Cover{match[3]}"
        return f"Artwork/Covers/Chapter{int(match[1]):03}/{name}"
    parts = PurePosixPath(path).parts
    return "/".join([*(pascal(p) for p in parts[:-1]), parts[-1]])


def markdown(text: str, old: str, new: str, paths: dict[str, str], missing: set[str]) -> str:
    def rebase(match):
        label, full, bare, title = match.groups()
        url = urlsplit(full or bare)
        if not url.path or url.scheme or url.netloc:
            return match.group(0)
        source = posixpath.normpath(posixpath.join(posixpath.dirname(old), unquote(url.path)))
        if source in missing:
            return f"{label} (original absent from source)"
        if source.startswith('../'):
            raise ValueError(f"Reference leaves project {source}")
        target = book_path(source, paths)
        relative = posixpath.relpath(target, posixpath.dirname(new) or ".")
        if url.fragment:
            relative += "#" + url.fragment
        elif source in paths and source.count("/") == 2 and source.endswith("/index.md"):
            relative += "#group-" + source.split("/")[1]
        if " " in relative:
            relative = f"<{relative}>"
        prefix = "[" + label if label is not None else ""
        return f"{prefix}]({relative}{title or ''})"
    return LINK.sub(rebase, text)


def reference_values(value, paths, missing):
    if isinstance(value, dict):
        return {key: reference_values(child, paths, missing) for key, child in value.items()
                if not (isinstance(child, str) and child in missing)}
    if isinstance(value, list):
        return [reference_values(item, paths, missing) for item in value]
    if isinstance(value, str):
        path, marker, fragment = value.partition("#")
        if path.startswith(("cast/", "artwork/", "world-details/", "output/")):
            return book_path(path, paths) + marker + fragment
        if "](" in value:
            return markdown(value, "index.json", "index.json", paths, missing)
    return value


def synchronise(master: Path, book: Path, *, check=False):
    master, book = master.resolve(), book.resolve()
    if book.is_relative_to(master) or master.is_relative_to(book):
        raise ValueError("Source and destination must be separate projects.")
    paths = cast_paths(master)
    source = read_json(master / "cast/index.json")
    groups = {g["id"]: read_json(master / g["register"]) for g in source["groups"]}
    people = [(g, entry) for g, group in groups.items() for entry in group["characters"]]
    if not people or len({r["id"] for _, r in people}) != len(people):
        raise ValueError("Missing or duplicate cast IDs")
    missing = {r["authorReference"] for _, r in people
               if r.get("authorReference") and not (master / r["authorReference"]).is_file()}
    if {r["profile"] for _, r in people} != {p for p in paths if p.endswith("/profile.md")}:
        raise ValueError("The cast tree and character registers disagree.")
    outputs = {}
    folders = set()
    for old, new in paths.items():
        path = PurePosixPath(old)
        if path.name in ("index.md", "index.json"):
            continue
        if path.suffix == ".md":
            text = (master / old).read_text(encoding="utf-8-sig")
            # Repair misdecoded curly apostrophes in the navigation copy only.
            text = markdown(text, old, new, paths, missing).replace("\u00e2\u20ac\u2122","’")
            if old == "cast/README.md":
                text = text.replace("\x60profile.md\x60", "\x60Profile.md\x60")
                text = text.replace("To refresh both psychology and interaction sections, run",
                                    "In the author’s master project only, refresh both psychology and interaction sections with")
                text = re.sub(r"When an indexed name.*?(?=\n\n)",
                              "Update names, labels and mugshots in the author’s master project. "
                              "Rebuild this reading copy after the source has been reviewed.", text)
            outputs[new] = text.encode("utf-8")
        else:
            outputs[new] = master / old

    group_info, all_characters = [], []
    for tier in CATEGORIES:
        base = f"Cast/{tier}"
        sections = [f"# {tier if tier == 'Main' else 'Other'} cast\n",
                    "[Cast index](../index.md) · [Register](index.json) · [Navigation guide](../README.md)\n"]
        members, origins = [], []
        for g in source["groups"]:
            if category(g["id"]) != tier:
                continue
            group = groups[g["id"]]
            origin = {"id": g["id"], "name": g["name"], "scope": g.get("scope")}
            if "encounterGuide" in group:
                origin["encounterGuide"] = reference_values(group["encounterGuide"], paths, missing)
            origins.append(origin)
            old = g["markdownView"]
            text = markdown((master / old).read_text(encoding="utf-8-sig"), old,
                            f"{base}/index.md", paths, missing)
            sections += [f'<a id="group-{g["id"]}"></a>\n', "## " + g["name"] + "\n",
                         text.partition("\n")[2].strip() + "\n"]
            for original in group["characters"]:
                person = reference_values(original, paths, missing)
                profile = person["profile"]
                if outputs[profile].decode().splitlines()[0] != "# " + person["name"]:
                    raise ValueError(f"Display name differs in {profile}")
                folder = PurePosixPath(profile).parent.as_posix()
                folders.add(folder + "/Mugshots")
                person["sourceGroup"] = g["id"]
                person["profileSha256"] = hashlib.sha256(outputs[profile]).hexdigest()
                person["originalProfileSha256"] = digest(master / original["profile"])
                for shot in person["mugshots"]:
                    for key in ("path", "prompt", "wardrobeBrief"):
                        if key in shot:
                            sidecar = outputs[shot[key]]
                            shot["sha256" if key == "path" else key + "Sha256"] = digest(sidecar)
                person["mugshotStatus"] = "available" if person["mugshots"] else "no-approved-likeness"
                if original.get("authorReference") in missing:
                    person["authorReferenceStatus"] = "original absent from source"
                # Preserve ambiguous terms as chapter-scoped evidence only.
                # Numa chooses spoken aliases from eligible mentions at import.
                aliases = list(dict.fromkeys([*person.get("identityDisclosure", {}).get("editorialAliases", []),
                                   *(m["text"] for m in person["mentions"] if m.get("kind") == "linked")]))
                all_characters.append(dict(id=person["id"], name=person["name"], group=tier,
                                           sourceGroup=g["id"], profile=profile, profileSha256=person["profileSha256"],
                                           mugshots=person["mugshots"], mugshotStatus=person["mugshotStatus"],
                                           aliases=aliases))
                members.append(person)
        outputs[f"{base}/index.md"] = "\n".join(sections).encode()
        group = dict(schema="numa.cast-group", version=2, pathBase="project-root", access="author-only",
                     groupId=tier.lower(), label=tier, markdownView=f"{base}/index.md",
                     sourceIndex="WorldDetails/index.json", characters=members, sourceGroups=origins)
        outputs[f"{base}/index.json"] = json_bytes(group)
        group_info.append(dict(id=group["groupId"], name=tier, count=len(members),
                               register=f"{base}/index.json", markdownView=group["markdownView"]))

    index = reference_values(source, paths, missing)
    index.update(schema="numa.cast-index", version=2, groups=group_info, characters=all_characters,
                 sourceMap=paths, characterCount=len(all_characters),
                 mugshotCount=sum(len(c["mugshots"]) for c in all_characters),
                 unpictured=[r["id"] for r in all_characters if not r["mugshots"]],
                 unavailableSourceReferences=sorted(missing))
    index["sourceIndex"] = "WorldDetails/index.json"
    for alias in index["disambiguation"]:
        if alias.get("groupIds"):
            alias["sourceGroupIds"] = alias["groupIds"]
            alias["groupIds"] = sorted({category(s).lower() for s in alias["groupIds"]})
    index["sourceGroups"] = [dict(id=g["id"], groupId=category(g["id"]).lower(), name=g["name"])
                             for g in source["groups"]]
    guide = markdown((master / "cast/index.md").read_text(encoding="utf-8-sig"), "cast/index.md",
                     "Cast/index.md", paths, missing).replace("Current master manuscript", "Manuscript")
    note = [f'{len(all_characters)} profiles · {index["mugshotCount"]} available mugshots · Author-only',
            " · ".join(f'[{g["name"]}](../{g["markdownView"]}) ({g["count"]})' for g in group_info),
            "All clinicians are included in Main. Each character folder contains Profile.md and a "
            "Mugshots folder for the approved looks and corresponding prompts."]
    if index["unpictured"]:
        note.append("No approved likeness is available for " +
                    ", ".join(f'[{r["name"]}](../{r["profile"]})' for r in all_characters if not r["mugshots"]) + ".")
    for path in sorted(missing):
        person = next(r for _, r in people if r.get("authorReference") == path)
        note.append(f'[{person["name"]}](../{paths[person["profile"]]}) has no separate author reference file in the supplied project. '
                    "The available mugshot and its prompt are indexed independently.")
    outputs["Cast/index.md"] = (guide.replace("\n\n", "\n\n" + "\n\n".join(note) + "\n\n", 1)).encode()
    outputs["Cast/index.json"] = json_bytes(index)

    for name in sorted(folders | set(outputs)):
        target = book / name
        if not target.resolve().is_relative_to(book / "Cast"):
            raise ValueError(f"Invalid target path {target}")
        if name in folders:
            if not check:
                target.mkdir(parents=True, exist_ok=True)
            if not target.is_dir():
                raise ValueError(f"Missing mugshots directory {target}")
            continue
        payload = outputs[name]
        expected = digest(payload) if isinstance(payload, Path) else hashlib.sha256(payload).hexdigest()
        if not target.exists() and not check:
            target.parent.mkdir(parents=True, exist_ok=True)
            if isinstance(payload, Path):
                shutil.copy2(payload, target)
            else:
                target.write_bytes(payload)
        if not target.is_file() or digest(target) != expected:
            raise ValueError(f"Unexpected or missing output. Review {target}")
    return index


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("master", type=Path)
    parser.add_argument("book", type=Path)
    parser.add_argument("--check", action="store_true")
    args = parser.parse_args()
    idx = synchronise(args.master, args.book, check=args.check)
    print(f'{idx["characterCount"]} profiles, {idx["mugshotCount"]} mugshots, {len(idx["unpictured"])} without an approved likeness.')
    if idx["unavailableSourceReferences"]:
        print("Absent from the master", idx["unavailableSourceReferences"])


if __name__ == "__main__":
    main()
