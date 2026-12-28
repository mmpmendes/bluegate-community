#!/usr/bin/env python3
"""Inspect the genuine final Linux/amd64 catalog-only image, not restore cache.

Never pushes/saves a distribution artifact: docker save is temporary and used
only to examine every layer, including deleted/hidden paths. Technical PASS is
deliberately NOT authorisation to redistribute (owner terms/base obligations).
"""
from __future__ import annotations
import argparse, base64, hashlib, json, pathlib, re, secrets, subprocess, tempfile, tarfile

ROOT=pathlib.Path(__file__).resolve().parents[1]
BASE="mcr.microsoft.com/dotnet/aspnet:10.0@sha256:482bca7e7729e4a3231f67968b91a9ae167943e8d9f1c9b3e8f4ec0216c3afeb"
FORBIDDEN=("dacfx","microsoft.sqlserver.dac","sqlserver.types","nativeinterop","microsoft.identity.client","msalruntime","msal","sqlclient.sni","sni.runtime","azure.identity")
def prohibited(path):return any(x in path.lower() for x in FORBIDDEN)
def cmd(*args):return subprocess.check_output(args,text=True)
def sha(p):
    with p.open("rb") as f:return hashlib.file_digest(f,"sha256").hexdigest()
def hashstream(f):
    h=hashlib.sha256()
    for b in iter(lambda:f.read(1024*1024),b""):h.update(b)
    return h.hexdigest()
def image(ref):return json.loads(cmd("docker","image","inspect",ref))[0]
def run_text(ref,script):
    return cmd("docker","run","--rm","--network","none","--read-only","--cap-drop=ALL","--security-opt","no-new-privileges",
               "--entrypoint","/bin/sh",ref,"-c",script)
def safe_name(s):
    return re.sub(r"[^A-Za-z0-9._-]","_",s)
def check(ok,msg):
    if not ok:raise RuntimeError(msg)
    print("PASS",msg,flush=True)
def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument("--image",required=True);p.add_argument("--output",type=pathlib.Path,required=True)
    a=p.parse_args();out=a.output.resolve();out.mkdir(parents=True,exist_ok=False)
    img=image(a.image);base=image(BASE)
    check(img["Os"]=="linux" and img["Architecture"]=="amd64","Final image linux/amd64")
    il=img["RootFS"]["Layers"];bl=base["RootFS"]["Layers"]
    check(il[:len(bl)]==bl,"Final root filesystem starts with exact pinned ASP.NET runtime base layers")
    check(img["Config"]["User"]=="1654:1654","Non-root image user")
    check("DBCOMPARE_WEB_LOCAL_LAB=0" in img["Config"]["Env"],"Default lab disabled")
    check(not any(re.match(r"^DBCOMPARE_(SOURCE|TARGET|WRITER)=",x) for x in img["Config"]["Env"]),"No prefilled database credential env")
    report={"technicalProfile":"docker-linux-x64-catalog-only","technicalStatus":"pending",
            "distributionAuthorized":False,"distributionStatus":"THIRD_PARTY_BASE_REVIEW_AND_AUTHORIZATION_PENDING","imageId":img["Id"],"imageSize":img["Size"],
            "baseRef":BASE,"baseId":base["Id"],"baseLayerCount":len(bl),"finalLayerCount":len(il),"layers":[]}
    # Save only for temporary audit; examine every layer (not merely the final rootfs).
    with tempfile.TemporaryDirectory(prefix="inspect-not-for-distribution-",dir=out.parent) as td:
        tarpath=pathlib.Path(td)/"local-image-inspection.tar"
        subprocess.run(["docker","save","-o",str(tarpath),a.image],check=True)
        with tarfile.open(tarpath,"r:*") as image_tar:
            manifest=json.load(image_tar.extractfile("manifest.json"))
            item=next((x for x in manifest if a.image in (x.get("RepoTags") or [])),None) or (manifest[0] if len(manifest)==1 else None)
            check(item is not None and len(item["Layers"])==len(il),"Image save manifest matches final rootfs layer count")
            bad=[]
            for i,layer in enumerate(item["Layers"]):
                with image_tar.extractfile(layer) as f:digest=hashstream(f)
                count=0;hits=[]
                with image_tar.extractfile(layer) as f:
                    with tarfile.open(fileobj=f,mode="r|*") as layer_tar:
                        for member in layer_tar:
                            if not member.isfile() and not member.issym() and not member.islnk():continue
                            count+=1
                            if prohibited(member.name) or (member.linkname and prohibited(member.linkname)):hits.append(member.name)
                report["layers"].append({"index":i,"kind":"pinned-runtime-base" if i<len(bl) else "application/final","diffId":il[i],"tarSha256":digest,"paths":count,"prohibitedPaths":hits})
                bad.extend(hits)
            check(not bad,"No DacFx/Types/NativeInterop/Broker/MSAL/Azure.Identity/SNI paths in ANY final image layer")
        check(tarpath.exists(),"Temporary layer inspection completed (not distribution artifact)")
    check(not list(out.parent.glob("inspect-not-for-distribution-*")) or not pathlib.Path(td).exists(),"Temporary image archive removed")
    # Copy ONLY text dependency manifest/notices from a named, stopped inspection container.
    name="bluegate-catalog-inventory-"+secrets.token_hex(5)
    subprocess.run(["docker","create","--name",name,"--network","none","--read-only",a.image],check=True,stdout=subprocess.DEVNULL)
    try:
        subprocess.run(["docker","cp",name+":/app/DbCompare.Web.deps.json",str(out/"app.deps.json")],check=True)
        subprocess.run(["docker","cp",name+":/app/THIRD-PARTY",str(out/"app-notices")],check=True)
    finally:
        subprocess.run(["docker","rm",name],check=True,stdout=subprocess.DEVNULL)
    d=json.loads((out/"app.deps.json").read_text())
    pkgs={k:v for k,v in d["libraries"].items() if v["type"]=="package"}
    check(d["runtimeTarget"]["name"].endswith("/linux-x64"),"Actual deployed .deps.json is linux-x64 RID, not generic")
    check(not any(prohibited(k) for k in d["libraries"]),"No prohibited package in actual deployed .deps.json")
    inventory=json.loads((out/"app-notices/INVENTORY.json").read_text())
    profile=json.loads((out/"app-notices/PROFILE.json").read_text())
    check(profile["profile"]=="docker-linux-x64-catalog-only" and profile["portableZip"] is False and profile["externalRelease"] is False,"Restricted image profile")
    check(profile.get("ownCodeLicense")=="0BSD" and profile.get("publicSource") is True and run_text(a.image,"sha256sum /app/LICENSE").split()[0]==sha(ROOT/"LICENSE"),"Public-source 0BSD license text exact inside image; not image redistribution authorization")
    report["publicSourceLicense"]="0BSD"
    check(set(pkgs)=={e["package"] for e in inventory["packages"]} and not inventory["redistributionHold"],"Embedded app inventory exactly covers deployed dependency set with no known restricted package-version HOLD")
    listing=run_text(a.image,"find /app -type f | sort").splitlines()
    check(not any(prohibited(x) for x in listing),"No prohibited filename in actual final app filesystem")
    expected=set()
    for e in inventory["packages"]:
        for n in e["notices"]:
            file=out/"app-notices"/n["file"]
            checkpath=file.resolve().is_relative_to((out/"app-notices").resolve())
            if not checkpath or not file.is_file() or sha(file)!=n["sha256"]:raise RuntimeError("Embedded notice hash/path mismatch")
        for asset in e["publishedAssets"]:
            deployed="/app/"+asset.removeprefix("web/")
            if deployed not in listing:raise RuntimeError("Inventoried asset absent in image: "+deployed)
            expected.add(deployed)
    actual=[x for x in listing if not x.startswith("/app/THIRD-PARTY/") and re.search(r"\.(dll|so(?:\.\d+)*|dylib|exe)$",x,re.I) and not pathlib.PurePosixPath(x).name.startswith("DbCompare.")]
    check(set(actual).issubset(expected),"All non-Bluegate runtime/native app files represented by locked dependency inventory")
    check(True,f"Embedded app notice hashes verified ({len(pkgs)} RID packages, {sum(len(e['notices']) for e in inventory['packages'])} text files)")
    report["application"]={"runtimeTarget":d["runtimeTarget"]["name"],"packages":len(pkgs),"nonProjectRuntimeAssets":len(actual),"inventoryAssetCount":len(expected),"noticeFiles":sum(len(e["notices"]) for e in inventory["packages"]),"fileCount":len(listing)}
    # Separate actual base OS/runtime inventory, not guesses from the tag.
    (out/"os-release.txt").write_text(run_text(a.image,"cat /etc/os-release"))
    (out/"runtime-versions.txt").write_text(run_text(a.image,"dotnet --list-runtimes; uname -m"))
    (out/"runtime-files.sha256").write_text(run_text(a.image,"find /usr/share/dotnet/shared -type f -print0 | sort -z | xargs -0 sha256sum"))
    ostext=run_text(a.image,"dpkg-query -W -f='${binary:Package}\t${Version}\t${Architecture}\n'")
    (out/"os-packages.tsv").write_text(ostext)
    packages=[x.split("\t")[0] for x in ostext.splitlines() if x]
    line_text=run_text(a.image,r'''for p in $(dpkg-query -W -f='${binary:Package}\n'); do n=${p%%:*}; f=/usr/share/doc/$n/copyright; printf '%s\t' "$p"; if [ -r "$f" ]; then base64 -w0 "$f"; else printf 'MISSING'; fi; printf '\n'; done''')
    notices=out/"base-os-notices";notices.mkdir()
    osrows=[]
    for line in line_text.splitlines():
        pkg,b=line.split("\t",1)
        if b=="MISSING":osrows.append({"package":pkg,"notice":"not present in runtime image"});continue
        data=base64.b64decode(b,validate=True);path=notices/(safe_name(pkg)+"-copyright.txt");path.write_bytes(data)
        osrows.append({"package":pkg,"notice":str(path.relative_to(out)),"sha256":sha(path)})
    check(set(packages)=={r["package"] for r in osrows},"OS package list matched to actual per-package copyright availability")
    runt=out/"runtime-notices";runt.mkdir()
    raw=run_text(a.image,r'''find /usr/share/dotnet -maxdepth 4 -type f \( -iname '*license*' -o -iname '*notice*' \) | sort | while IFS= read -r f; do printf '%s\t' "$f"; base64 -w0 "$f"; printf '\n'; done''')
    rr=[]
    for line in raw.splitlines():
        path,b=line.split("\t",1);f=runt/safe_name(path);f.write_bytes(base64.b64decode(b,validate=True));rr.append({"pathInImage":path,"file":str(f.relative_to(out)),"sha256":sha(f)})
    missing=[r["package"] for r in osrows if "sha256" not in r]
    report["base"]={"osPackageCount":len(packages),"osNoticeCount":len(packages)-len(missing),"osNoticeMissing":missing,"osNotices":osrows,"runtimeNotices":rr,"runtimeFileCount":len((out/"runtime-files.sha256").read_text().splitlines())}
    check(True,f"Actual base inventory: {len(packages)} OS packages, {len(packages)-len(missing)} copyright files present, {len(missing)} omitted from base, {len(rr)} runtime notices")
    report["technicalStatus"]="pass"
    (out/"image-preflight.json").write_text(json.dumps(report,indent=2,ensure_ascii=False)+"\n")
    print("TECHNICAL_SCOPE_PASS — own code 0BSD; remaining third-party terms, base/OS redistribution obligations and external authorization pending. No external distribution authorised.",flush=True)
if __name__=="__main__":main()
