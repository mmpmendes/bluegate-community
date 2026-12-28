"""Inventory published .deps.json and preserve locked package licences/notices.

No network access during packaging: pinned upstream texts necessary for
expression-only packages are in third-party-upstream with provenance/SHA-256.
This is a technical inventory, not a legal clearance or grant of Bluegate rights.
"""
from __future__ import annotations
import hashlib
import json
import os
from pathlib import Path, PurePosixPath
import re
import shutil
import subprocess
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parent
UPSTREAM = ROOT / "third-party-upstream"
NOTICE = re.compile(r"^(licen[cs]e|copyright|copying|notice|third[-_ ]?party[-_ ]?notices?)(?:[._-].*)?$", re.I)

# Known package-specific legal holds from the exact locked terms. This is not
# an exhaustive legal check; removal of these versions only clears this
# mechanical hold, not the obligation to confirm all redistribution rights.
RESTRICTED_HOLDS = {
    "Microsoft.SqlServer.Types/170.1000.7",
    "Microsoft.Identity.Client.NativeInterop/0.20.6",
}

def locked_redistribution_holds(source_root: Path) -> list[str]:
    resolved = set()
    for lock in sorted((source_root / "src").rglob("packages.lock.json")):
        data = json.loads(lock.read_text(encoding="utf-8"))
        for target in data.get("dependencies", {}).values():
            for pkg, details in target.items():
                if resolved_version := details.get("resolved"):
                    resolved.add(f"{pkg}/{resolved_version}".lower())
    return sorted(x for x in RESTRICTED_HOLDS if x.lower() in resolved)


def digest(path: Path) -> str:
    with path.open("rb") as f:
        return hashlib.file_digest(f, "sha256").hexdigest()

def checked_relative(raw: str) -> Path:
    p = PurePosixPath(raw)
    if p.is_absolute() or any(x in ("..", ".", "") or ":" in x or "\\" in x for x in p.parts):
        raise ValueError(f"Unsafe relative path: {raw}")
    return Path(*p.parts)

def exact_copy(src: Path, dst: Path, boundary: Path) -> str:
    src.resolve().relative_to(boundary.resolve())
    if not src.is_file() or src.is_symlink():
        raise ValueError("Missing/nonstandard license or notice file: " + str(src))
    dst.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(src, dst)
    expected = digest(src)
    if digest(dst) != expected:
        raise AssertionError("Notice changed during copy")
    return expected

def nuget_root(dotnet: str) -> Path:
    if os.getenv("NUGET_PACKAGES"):
        return Path(os.environ["NUGET_PACKAGES"]).expanduser().resolve()
    line = subprocess.check_output([dotnet, "nuget", "locals", "global-packages", "--list"], text=True).strip()
    key, sep, value = line.partition(":")
    if not sep or not Path(value.strip()).is_dir():
        raise RuntimeError("Cannot locate locked NuGet global-packages directory")
    return Path(value.strip()).resolve()

def get_asset_matches(component: Path, declared: str) -> list[str]:
    p = checked_relative(declared)
    direct = [component / p, component / p.name]
    if len(p.parts) >= 2:
        direct.append(component / p.parent.name / p.name)
    return sorted({x.relative_to(component).as_posix() for x in direct if x.is_file()})

def all_packages(root: Path, components=("web", "cli")) -> dict:
    result = {}
    for component, project in (("web", "DbCompare.Web"), ("cli", "DbCompare.Cli")):
        if component not in components:
            continue
        location = root / component
        d = json.loads((location / (project + ".deps.json")).read_text(encoding="utf-8"))
        target = d["targets"][d["runtimeTarget"]["name"]]
        for name, item in d["libraries"].items():
            if item.get("type") != "package":
                continue
            path = item["path"]
            checked_relative(path)
            entry = result.setdefault(name, {"package": name, "packagePath": path, "nugetSha512": item.get("sha512"), "components": [], "publishedAssets": []})
            if entry["packagePath"] != path or entry["nugetSha512"] != item.get("sha512"):
                raise AssertionError("Dependency identity differs between published components")
            entry["components"].append(component)
            for group in ("runtime", "runtimeTargets", "native", "resources"):
                for declared in target.get(name, {}).get(group, {}):
                    for match in get_asset_matches(location, declared):
                        asset = component + "/" + match
                        if asset not in entry["publishedAssets"]:
                            entry["publishedAssets"].append(asset)
    return result

def find_runtime_notices(dotnet: str, dest: Path) -> list[dict]:
    roots = []
    exe = shutil.which(dotnet) or dotnet
    if Path(exe).is_file():
        roots.append(Path(exe).resolve().parent)
    try:
        for line in subprocess.check_output([dotnet, "--list-sdks"], text=True).splitlines():
            if "[" in line and "]" in line:
                roots.append(Path(line.split("[", 1)[1].rsplit("]", 1)[0]).parent)
    except (subprocess.SubprocessError, OSError):
        pass
    seen = set()
    result = []
    for root in roots:
        if not root.is_dir() or root.resolve() in seen:
            continue
        seen.add(root.resolve())
        files = [p for p in root.iterdir() if p.is_file() and NOTICE.match(p.name)]
        if not files:
            continue
        for src in sorted(files):
            dst = dest / "dotnet-prerequisite" / src.name
            result.append({"file": dst.relative_to(dest).as_posix(), "sha256": exact_copy(src, dst, root), "scope": ".NET SDK/runtime prerequisite notice; runtime not bundled"})
        break
    return result

def collect(root: Path, dotnet: str, *, components=("web", "cli"), upstream_folder=UPSTREAM, profile="portable-zip", include_sdk_notices=True):
    dest = root / "THIRD-PARTY"
    dest.mkdir()
    cache = nuget_root(dotnet)
    upstream = json.loads((upstream_folder / "SOURCES.json").read_text(encoding="utf-8"))
    entries = all_packages(root, components)
    if set(entries) != set(upstream):
        raise RuntimeError("Published dependencies changed: refresh third-party source inventory before packaging")
    for name, entry in sorted(entries.items()):
        folder = cache / checked_relative(entry["packagePath"])
        folder.resolve().relative_to(cache)
        nuspecs = list(folder.glob("*.nuspec"))
        if len(nuspecs) != 1:
            raise RuntimeError("Missing locked NuGet metadata: " + name)
        ns = ET.parse(nuspecs[0])
        tags = {x.tag.split("}")[-1]: x for x in ns.iter()}
        licence = tags.get("license")
        entry["licenseType"] = licence.attrib.get("type") if licence is not None else "url-only"
        entry["license"] = licence.text if licence is not None else None
        for tag in ("licenseUrl", "copyright", "authors", "projectUrl"):
            entry[tag] = tags[tag].text if tag in tags else None
        entry["repository"] = tags["repository"].attrib if "repository" in tags else {}
        up = upstream[name]
        entry["upstreamSourceScope"] = up["sourceScope"]
        entry["upstreamTree"] = up.get("upstreamTree")
        if up.get("upstreamReleaseTag"):
            entry["upstreamReleaseTag"] = up["upstreamReleaseTag"]
            entry["upstreamReleaseCommit"] = up.get("upstreamTreeOrCommit")
        package_dest = dest / "packages" / checked_relative(entry["packagePath"])
        entry["notices"] = []
        target = package_dest / "package-metadata" / nuspecs[0].name
        entry["notices"].append({"file": target.relative_to(dest).as_posix(), "sha256": exact_copy(nuspecs[0], target, folder), "source": "locked NuGet .nuspec unchanged"})
        local = {x for x in folder.rglob("*") if x.is_file() and NOTICE.match(x.name) and x.suffix.lower() in ("", ".txt", ".md", ".html", ".rtf", ".rst")}
        if entry["licenseType"] == "file":
            license_path = folder / checked_relative(entry["license"])
            if not license_path.is_file():
                raise RuntimeError("Locked package-declared license file missing: " + name)
            local.add(license_path)
        for src in sorted(local):
            target = package_dest / "package" / src.relative_to(folder)
            if target.suffix.lower() == ".html":
                target = target.with_name(target.name + ".txt") # original bytes, inert text
            entry["notices"].append({"file": target.relative_to(dest).as_posix(), "sha256": exact_copy(src, target, folder), "source": "locked NuGet package unchanged"})
        for item in up["files"]:
            src = upstream_folder / checked_relative(item["file"])
            if digest(src) != item["sha256"]:
                raise RuntimeError("Upstream license provenance checksum mismatch: " + name)
            target = package_dest / "upstream" / src.name
            entry["notices"].append({"file": target.relative_to(dest).as_posix(), "sha256": exact_copy(src, target, upstream_folder), "source": item["source"]})
        attr = package_dest / "ATTRIBUTION.txt"
        attr.write_text(
            f"Package: {name}\nNuGet integrity: {entry['nugetSha512']}\n"
            f"Declared license: {entry['licenseType']} {entry['license'] or entry['licenseUrl']}\n"
            f"Copyright (package metadata): {entry['copyright'] or 'Not specified in .nuspec'}\n"
            f"Authors (package metadata): {entry['authors'] or 'Not specified'}\n"
            f"Upstream evidence scope: {entry['upstreamSourceScope']}\n"
            "Original package and upstream license/notice files are preserved separately; this attribution is not a new license grant.\n",
            encoding="utf-8")
        entry["notices"].append({"file": attr.relative_to(dest).as_posix(), "sha256": digest(attr), "source": "generated attribution from locked NuGet metadata"})
        has_license = any("licen" in Path(n["file"]).name.lower() or "spdx-" in Path(n["file"]).name.lower() or "copying" in Path(n["file"]).name.lower() for n in entry["notices"])
        if not has_license:
            raise RuntimeError("No license text recovered: " + name)
        entry["licenseTextPresent"] = has_license
        entry["publishedAssets"].sort()
        if name in RESTRICTED_HOLDS:
            entry["redistributionStatus"] = "HOLD: package license restricts transfer/distribution; rights-holder clarification or replacement required"
        elif name in ("Microsoft.SqlServer.DacFx/170.6.60", "Microsoft.Data.SqlClient.SNI.runtime/6.0.3"):
            entry["redistributionStatus"] = "CONDITIONAL: verify protective downstream terms and other distributable-code conditions"
        elif entry["licenseType"] == "url-only":
            entry["redistributionStatus"] = "REVIEW: historical binary terms not established by current license URL"
        else:
            entry["redistributionStatus"] = "Inventory only: confirm applicable conditions before distribution"
        entry["reviewRequired"] = (
            entry["licenseType"] == "url-only" or entry["licenseType"] == "file" or
            "SPDX expression" in entry["upstreamSourceScope"] or "historical terms review" in entry["upstreamSourceScope"]
        )
    runtime = find_runtime_notices(dotnet, dest) if include_sdk_notices else []
    inventory = {"schema": 1, "profile": profile, "frameworkDependent": True, "runtimeProvidedByDockerBase": profile=="docker-linux-x64-catalog-only", "dotnetRuntimeBundled": False, "packageCount": len(entries),
                 "packages": [entries[k] for k in sorted(entries)], "sdkRuntimePrerequisiteNotices": runtime,
                 "redistributionHold": [e["package"] for e in entries.values() if e["redistributionStatus"].startswith("HOLD")],
                 "rights": "Technical inventory only; binary distribution on hold, Bluegate redistribution terms not defined by owner; no acceptance of third-party license terms by this package assembly."}
    if profile == "docker-linux-x64-catalog-only":
        inventory["rights"] = "Technical inventory only; Bluegate original code 0BSD; remaining third-party/base conditions and external distribution authorization pending."
    (dest / "INVENTORY.json").write_text(json.dumps(inventory, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    scope = ("Web-only Linux-x64 RID .deps.json; runtime and OS base separately inventoried from the real image." if profile=="docker-linux-x64-catalog-only" else "Web and CLI .deps.json; runtime is a separate prerequisite.")
    rights = ("No known exact package-specific HOLD in these published app assets; owner terms, base-image obligations and review of remaining third-party conditions pending. This is not legal clearance or approval to distribute." if not inventory["redistributionHold"] else "External binary distribution is on HOLD due to package-specific terms.")
    if profile == "docker-linux-x64-catalog-only" and not inventory["redistributionHold"]:
        rights = "No known exact package-specific HOLD in the published app assets; Bluegate original code 0BSD; remaining third-party/base conditions and distribution authorization pending."
    lines = ["# Third-party license and notice inventory", "", "Published dependency inventory from "+scope+" Each entry includes locked identity/copyright, actual published assets when present, unchanged notices and SHA-256. Meta dependencies are also listed conservatively.", "",
             rights+" No acceptance of contract. See the candidate distribution report and owner rights pending before any external redistribution.", "", "| Package | License declaration | Text provenance | Published assets | Redistribution status |", "|---|---|---|---:|---|"]
    for k in sorted(entries):
        e = entries[k]; val = str(e["license"] or e["licenseUrl"]).replace("|", "\\|")
        lines.append(f"| {k} | {val} | {e['upstreamSourceScope']} | {len(e['publishedAssets'])} | {e['redistributionStatus']} |")
    (dest / "README.md").write_text("\n".join(lines) + "\n", encoding="utf-8")
    print("Third-party inventory:", len(entries), "locked packages; exact source/notice files", sum(len(x["notices"]) for x in entries.values()), flush=True)
